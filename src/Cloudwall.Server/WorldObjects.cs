using System.Numerics;
using System.Runtime.InteropServices;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What the physics did to one object in the last step.</summary>
public readonly record struct ObjectReport(uint Id, ObjectPose Pose, float Speed, float Spin);

/// <summary>Moves loose objects around. The engine provides the real one, tests a simple one.</summary>
public interface IObjectPhysics
{
    /// <summary>Resting objects are solid to players and cost nothing until something disturbs them.</summary>
    void Add(uint id, in ObjectPose pose, bool resting);
    void Remove(uint id);
    /// <summary>Lets an object react again, such as after the ground below it changed.</summary>
    void Wake(uint id);
    /// <summary>Adds to an object's movement.</summary>
    void Push(uint id, Vector3 velocity, Vector3 spin);
    /// <summary>Players pass through moving objects, because each computer sees those at a slightly different moment.</summary>
    void SetMoving(uint id);
    void SetResting(uint id, in ObjectPose pose);
    /// <summary>Lists every object that isn't asleep.</summary>
    void Collect(List<ObjectReport> reports);
}

/// <summary>
/// Loose objects. Lying ones are sent once, exactly. Only moving ones are sent repeatedly, in their own
/// packets so they never take room from players.
/// </summary>
public sealed class WorldObjects
{
    private const float Enter = 100f, Leave = 120f;
    /// <summary>Arriving in a busy place spreads the news over a few seconds, nearest first.</summary>
    private const int MaxEnterAtOnce = 150;
    private const int MaxMoverBytes = 600, BytesPerMover = 5 + 6 + 4;
    /// <summary>A nudge smaller than this isn't worth telling anyone about.</summary>
    private const float NudgeDistance = 0.03f, NudgeTurn = 0.9998f;
    private const float RestSpeed = 0.12f, RestSpin = 0.4f;
    private const int RestTicks = 15;
    /// <summary>Wedged objects can shake on the spot, so the physics calls them fast although they go nowhere.</summary>
    private const int StillRestTicks = 30;
    private const float ShakeDistance = 0.08f, ShakeTurn = 0.9986f;
    /// <summary>Counts as moving, but the physics stopped mentioning it: it fell asleep by itself.</summary>
    private const int SilentTicks = 4;

    private sealed class Item(uint id, ObjectPose pose)
    {
        public readonly uint Id = id;
        public ObjectPose Pose = pose;
        public bool Moving;
        public uint MovingSince, LastReport;
        public int SlowTicks;
        /// <summary>Where it was when it last really went somewhere, and for how long it has stayed there.</summary>
        public ObjectPose Anchor = pose;
        public int StillTicks;
        private uint _restingTurn;

        /// <summary>Rounds the pose to what clients will receive, so that everyone has exactly the same one.</summary>
        public void Round()
        {
            _restingTurn = PackedRotation.Pack(Pose.Rotation);
            Pose = Pose with { Rotation = PackedRotation.Unpack(_restingTurn) };
        }

        public void Write(PacketWriter w) => Pose.Write(w, Moving ? PackedRotation.Pack(Pose.Rotation) : _restingTurn);
    }

    internal sealed class Viewer
    {
        /// <summary>Objects this client knows about, with how overdue each one's next update is.</summary>
        public readonly Dictionary<uint, float> Known = [];
    }

    private readonly IObjectPhysics _physics;
    private readonly float _voidHeight;
    private readonly Dictionary<uint, Item> _items = [];
    private readonly HashSet<uint> _moving = [];
    private readonly InterestGrid _grid = new();
    private readonly List<ObjectReport> _reports = [];
    private readonly List<uint> _found = [], _ended = [];
    private readonly List<(float Order, Item Item)> _sorted = [];
    private readonly List<uint> _rested = [], _removed = [];
    private uint _nextId = 1, _tick;

    public WorldObjects(IObjectPhysics physics, float voidHeight)
    {
        _physics = physics;
        _voidHeight = voidHeight;
    }

    public int Count => _items.Count;
    public int MovingCount => _moving.Count;
    public IEnumerable<uint> Ids => _items.Keys;
    public ObjectPose? PoseOf(uint id) => _items.TryGetValue(id, out var item) ? item.Pose : null;
    public bool IsMoving(uint id) => _moving.Contains(id);

    public uint Add(ObjectPose pose, bool resting)
    {
        var item = new Item(_nextId++, pose) { LastReport = _tick };
        if (resting)
            item.Round();
        _items[item.Id] = item;
        _grid.Set(item.Id, pose.Position);
        _physics.Add(item.Id, item.Pose, resting);
        if (!resting)
            StartMoving(item);
        return item.Id;
    }

    public void Remove(uint id)
    {
        if (!_items.Remove(id, out var item))
            return;
        _moving.Remove(id);
        _grid.Remove(id);
        _physics.Remove(id);
        _removed.Add(id);
        // Anything that was leaning on it should fall.
        WakeAround(item.Pose.Position, LogShape.Length * 2f);
    }

    public void Push(uint id, Vector3 velocity, Vector3 spin)
    {
        if (!_items.TryGetValue(id, out var item))
            return;
        item.SlowTicks = item.StillTicks = 0;
        _physics.Push(id, velocity, spin);
    }

    /// <summary>Lets objects on changed ground settle again.</summary>
    internal void WakeOn(in GroundRect r)
    {
        var middle = new Vector3((r.MinX + r.MaxX) / 2f, 0f, (r.MinZ + r.MaxZ) / 2f);
        WakeAround(middle, new Vector2(r.MaxX - r.MinX, r.MaxZ - r.MinZ).Length() / 2f + LogShape.Length, flat: true);
    }

    private void WakeAround(Vector3 at, float radius, bool flat = false)
    {
        foreach (var item in Near(at, radius, flat))
        {
            if (item.Moving)
                continue;
            item.SlowTicks = item.StillTicks = 0;
            _physics.Wake(item.Id);
        }
    }

    private IEnumerable<Item> Near(Vector3 at, float radius, bool flat = false)
    {
        _found.Clear();
        _grid.Query(at, radius, _found);
        foreach (uint id in _found)
        {
            Vector3 to = _items[id].Pose.Position - at;
            if (flat)
                to.Y = 0f;
            if (to.LengthSquared() < radius * radius)
                yield return _items[id];
        }
    }

    /// <summary>Rolls any log in front of an attacker away from them. Returns true if one was hit.</summary>
    internal bool Strike(Vector3 feet, Vector3 forward, float reach)
    {
        Item? best = null;
        float nearest = reach;
        foreach (var item in Near(feet, reach + LogShape.Length))
        {
            Vector3 axis = Vector3.Transform(Vector3.UnitY, item.Pose.Rotation) * (LogShape.Length / 2f - LogShape.Radius);
            // The closest part of the log to the attacker's middle
            Vector3 chest = feet + new Vector3(0f, 0.8f, 0f), a = item.Pose.Position - axis;
            float k = Math.Clamp(Vector3.Dot(chest - a, axis) / (2f * axis.LengthSquared()), 0f, 1f);
            Vector3 to = a + axis * 2f * k - chest;
            float distance = to.Length();
            to.Y = 0f;
            if (distance < nearest && Vector3.Dot(to, forward) >= to.Length() * 0.5f)
                (best, nearest) = (item, distance);
        }
        if (best == null)
            return false;
        Push(best.Id, forward * 3.5f + new Vector3(0f, 1f, 0f), Vector3.Cross(Vector3.UnitY, forward) * 5f);
        return true;
    }

    // --- Moving and coming to rest ---------------------------------------------------------------

    private void StartMoving(Item item)
    {
        item.Moving = true;
        item.MovingSince = item.LastReport = _tick;
        item.SlowTicks = item.StillTicks = 0;
        _moving.Add(item.Id);
        _physics.SetMoving(item.Id);
    }

    private void Rest(Item item)
    {
        // The tick counts are kept. Logs in a pile wake each other, so one that has already settled must be able to go
        // straight back to sleep, or they would take turns keeping the pile awake for ever.
        if (item.Moving)
        {
            item.Moving = false;
            item.Round();
            _moving.Remove(item.Id);
            _rested.Add(item.Id);
        }
        _physics.SetResting(item.Id, item.Pose);
    }

    private static bool SamePlace(in ObjectPose a, in ObjectPose b, float distance, float turn) =>
        Vector3.DistanceSquared(a.Position, b.Position) < distance * distance && MathF.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > turn;

    /// <summary>Takes in the last physics step. Call once per tick, before sending anything.</summary>
    internal void Update(uint tick)
    {
        _tick = tick;
        _rested.Clear();
        _reports.Clear();
        _ended.Clear();
        _physics.Collect(_reports);
        foreach (var report in _reports)
        {
            if (!_items.TryGetValue(report.Id, out var item))
                continue;
            item.LastReport = tick;
            if (!item.Moving && !SamePlace(report.Pose, item.Pose, NudgeDistance, NudgeTurn))
            {
                StartMoving(item);
                // Whatever leaned on it gets a fresh chance to fall.
                WakeAround(item.Pose.Position, LogShape.Length);
            }
            // Something still wobbling after a long time is stuck, so be less and less picky.
            float patience = item.Moving ? 1f + (tick - item.MovingSince) / (6f * SimConfig.TickRate) : 1f;
            item.SlowTicks = report.Speed < RestSpeed * patience && report.Spin < RestSpin * patience ? item.SlowTicks + 1 : 0;
            item.StillTicks++;
            if (!SamePlace(report.Pose, item.Anchor, ShakeDistance, ShakeTurn))
                (item.Anchor, item.StillTicks) = (report.Pose, 0);
            if (item.Moving)
            {
                item.Pose = report.Pose;
                _grid.Set(item.Id, item.Pose.Position);
                if (item.Pose.Position.Y < _voidHeight)
                {
                    _ended.Add(item.Id);
                    continue;
                }
            }
            if (item.SlowTicks >= RestTicks || item.StillTicks >= StillRestTicks)
                Rest(item);
        }
        foreach (uint id in _ended)
            Remove(id);
        _ended.Clear();
        foreach (uint id in _moving)
            if (tick - _items[id].LastReport > SilentTicks)
                _ended.Add(id);
        foreach (uint id in _ended)
            Rest(_items[id]);
    }

    // --- Telling clients ------------------------------------------------------------------------

    /// <summary>Tells one client about anything it knows that came to rest or disappeared this tick.</summary>
    internal void SendChanges(Viewer viewer, PacketWriter w, Action<Delivery> send)
    {
        int count = 0;
        foreach (uint id in _rested)
            count += viewer.Known.ContainsKey(id) ? 1 : 0;
        if (count > 0)
        {
            w.Begin(MessageType.ObjectsRest).UInt32(_tick);
            w.VarUInt((uint)count);
            foreach (uint id in _rested)
            {
                if (!viewer.Known.ContainsKey(id))
                    continue;
                w.VarUInt(id);
                // It may have been struck again, but never within the same update.
                _items[id].Write(w);
            }
            send(Delivery.Reliable);
        }
        _ended.Clear();
        foreach (uint id in _removed)
            if (viewer.Known.Remove(id))
                _ended.Add(id);
        SendLeave(w, send);
    }

    /// <summary>Call after every client has had <see cref="SendChanges"/>.</summary>
    internal void ChangesSent() => _removed.Clear();

    private void SendLeave(PacketWriter w, Action<Delivery> send)
    {
        if (_ended.Count == 0)
            return;
        w.Begin(MessageType.ObjectsLeave).VarUInt((uint)_ended.Count);
        foreach (uint id in _ended)
            w.VarUInt(id);
        send(Delivery.Reliable);
    }

    internal void UpdateInterest(Viewer viewer, Vector3 at, PacketWriter w, Action<Delivery> send)
    {
        _ended.Clear();
        foreach (uint id in viewer.Known.Keys)
            if (Vector3.DistanceSquared(_items[id].Pose.Position, at) > Leave * Leave)
                _ended.Add(id);
        foreach (uint id in _ended)
            viewer.Known.Remove(id);
        SendLeave(w, send);

        _sorted.Clear();
        _found.Clear();
        _grid.Query(at, Enter, _found);
        foreach (uint id in _found)
        {
            if (viewer.Known.ContainsKey(id))
                continue;
            var item = _items[id];
            float distance = Vector3.DistanceSquared(item.Pose.Position, at);
            if (distance < Enter * Enter)
                _sorted.Add((distance, item));
        }
        if (_sorted.Count == 0)
            return;
        _sorted.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        int count = Math.Min(_sorted.Count, MaxEnterAtOnce);
        w.Begin(MessageType.ObjectsEnter).UInt32(_tick);
        w.VarUInt((uint)count);
        for (int i = 0; i < count; i++)
        {
            var item = _sorted[i].Item;
            viewer.Known[item.Id] = 0f;
            w.VarUInt(item.Id);
            w.Bool(!item.Moving);
            item.Write(w);
        }
        send(Delivery.Reliable);
    }

    /// <summary>Sends as many moving objects as fit, the most overdue first.</summary>
    internal void SendMovers(Viewer viewer, Vector3 at, PacketWriter w, Action<Delivery> send)
    {
        _sorted.Clear();
        foreach (uint id in _moving)
        {
            ref float overdue = ref CollectionsMarshal.GetValueRefOrNullRef(viewer.Known, id);
            if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref overdue))
                continue;
            var item = _items[id];
            float distance = Vector3.DistanceSquared(item.Pose.Position, at);
            overdue += distance < 40f * 40f ? 1f : 0.5f;
            if (overdue >= 1f)
                _sorted.Add((overdue, item));
        }
        if (_sorted.Count == 0)
            return;
        _sorted.Sort(static (a, b) => b.Order.CompareTo(a.Order));
        int count = Math.Min(_sorted.Count, MaxMoverBytes / BytesPerMover);
        w.Begin(MessageType.ObjectsMove).UInt32(_tick);
        w.Vector3(at);
        w.Byte((byte)count);
        for (int i = 0; i < count; i++)
        {
            var item = _sorted[i].Item;
            viewer.Known[item.Id] = 0f;
            w.VarUInt(item.Id);
            SnapshotCodec.WriteOffset(w, item.Pose.Position - at);
            w.UInt32(PackedRotation.Pack(item.Pose.Rotation));
        }
        send(Delivery.Unreliable);
    }
}
