using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NQuaternion = System.Numerics.Quaternion;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks that whatever is dropped falls as a thing of its own size. It drops all sorts of things on a meadow and on an island that drifts, and each
/// must be seen falling and turning, and then lie flat on the ground, neither in it nor above it.
/// </summary>
public sealed class DropPilot(ClientSession session, ICollisionWorld collision) : IPilot
{
    private static readonly (string Id, int Count)[] Things =
    [
        ("iron_sword", 1), ("stone_spear", 1), ("wooden_shield", 1), ("cannonball", 1), ("plank", 7), ("coin", 60), ("raw_meat", 1), ("bear_cloak", 1),
        ("pot", 1), ("feather", 1), ("stone", 12), ("essence_health", 1), ("trout", 2), ("found_blade", 1), ("found_shield", 1), ("strange_fruit", 1), ("found_engine", 1), ("iron", 4),
    ];
    private readonly List<string> _problems = [], _notes = [];
    private IEnumerator<int>? _work;
    private double _clock;
    private int _wait = 60, _step;
    private float _yaw;
    private bool _done, _walks;

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.55f;

    /// <summary>One that was dropped, as it was first seen, and how far it has turned since.</summary>
    private sealed class Fall(string id, RemoteObject it)
    {
        public readonly string Id = id;
        public RemoteObject It = it;
        public readonly ObjectPose First = it.Placed;
        public float Turned;
        /// <summary>It rolled over the edge of the island, and was seen falling on beside it.</summary>
        public bool Over;
    }

    private readonly List<Fall> _falls = [];

    /// <summary>Drops everything around a place, and looks at how each falls.</summary>
    /// <param name="height">How high the ground is, measured from the island.</param>
    /// <param name="onward">Goes to the second of two places, so that nothing falls on what lies there already.</param>
    private IEnumerable<int> DropAll(string where, Func<float, float, float> height, Action onward)
    {
        _falls.Clear();
        int n = 0;
        uint seed = 5;
        foreach (var (id, count) in Things)
        {
            if (n == 9)
            {
                yield return 20;
                Picture = $"drop-{where}";
                yield return 5;
                onward();
                yield return 40;
            }
            var kind = session.Data.Find(id)!;
            Find find = default;
            if (kind.Found)
            {
                var dice = new Dice(seed++);
                find = kind.Fruit ? Find.RollFruit(ref dice) : Find.Roll(kind, FindGrade.Relic, Craftwork.Any(false, ref dice), ref dice);
            }
            // Around in a circle, as people drop things the way they last walked
            _yaw = (n++ % 9 - 4) * MathF.Tau / 9f;
            var before = session.Objects.Keys.ToHashSet();
            session.GiveItem(kind.Index, count, find: find);
            int Slot() => Enumerable.Range(0, session.Pack.Slots.Count).FirstOrDefault(i => !session.Pack.Slots[i].Empty && session.Pack.Slots[i].Item == kind.Index, -1);
            for (int i = 0; i < 60 && Slot() < 0; i++)
                yield return 1;
            if (Slot() < 0)
            {
                _problems.Add($"{where}: it never got its {id}");
                continue;
            }
            _walks = true;
            yield return 11;
            _walks = false;
            yield return 12;
            session.DropItem(Slot(), count);
            RemoteObject? it = null;
            for (int i = 0; i < 60 && it == null; i++)
            {
                it = session.Objects.Values.FirstOrDefault(o => !before.Contains(o.Id) && o.Kind == ObjectKind.Drop && o.Items.Item == kind.Index);
                yield return 1;
            }
            if (it == null)
                _problems.Add($"{where}: the {id} is nowhere, at {session.Predicted.Position} on {session.Predicted.Frame}, still has it: {Slot() >= 0}");
            else
                _falls.Add(new Fall(id, it));
            if (n is 5 or 14)
                Picture = $"drop-{where}-falls-{n}";
        }
        for (int i = 0; i < 300 && _falls.Exists(f => !f.It.Resting && !f.Over); i++)
            yield return 1;
        yield return 20;
        Picture = $"drop-{where}-more";
        yield return 5;

        float worst = 0f;
        int fell = 0, turned = 0, over = 0, leaning = 0;
        foreach (var fall in _falls)
        {
            string id = fall.Id;
            if (fall.Over)
            {
                (over, fell, turned) = (over + 1, fell + 1, turned + 1);
                continue;
            }
            if (!fall.It.Resting)
            {
                _problems.Add($"{where}: the {id} still moves after 10 s, {NVector3.Distance(fall.It.Placed.Position, fall.First.Position):0.0} m further{(session.Objects.ContainsKey(fall.It.Id) ? "" : ", and is gone")}");
                continue;
            }
            var pose = fall.It.Placed;
            fell += fall.First.Position.Y - pose.Position.Y > 0.2f ? 1 : 0;
            turned += fall.Turned > 0.001f ? 1 : 0;
            var lump = Lying.Of([fall.It.Items], session.Data);
            float High(float x, float z) => height(pose.Position.X + x, pose.Position.Z + z);
            // Measured closely and widely, as something can lie in a fold of the ground or across it.
            var (slope, gap) = new[] { 0.1f, 0.3f }.Select(around =>
            {
                var way = NVector3.Normalize(new NVector3(High(-around, 0f) - High(around, 0f), 2f * around, High(0f, -around) - High(0f, around)));
                return (way, (pose.Position.Y - High(0f, 0f)) * way.Y - lump.Above(pose.Rotation, way));
            }).MinBy(s => MathF.Abs(s.Item2));
            // At the foot of a rock face things lean against it, and there is no telling where the ground is.
            if (new[] { 0.1f, 0.3f, 0.6f }.Any(around => MathF.Max(MathF.Abs(High(around, 0f) - High(-around, 0f)), MathF.Abs(High(0f, around) - High(0f, -around))) > 4f * around))
            {
                leaning++;
                continue;
            }
            worst = MathF.Max(worst, MathF.Abs(gap));
            if (!(MathF.Abs(gap) < 0.16f))
                _problems.Add($"{where}: the {id} lies {gap:0.00} m above the ground, on a slope of {slope}");
            // Nothing that is thin stands on its edge.
            if (!lump.Round && lump.Size.Y < 0.12f && MathF.Abs(NVector3.Dot(NVector3.Transform(NVector3.UnitY, pose.Rotation), slope)) < 0.7f)
                _problems.Add($"{where}: the {id} stands on its edge");
        }
        if (leaning > 4)
            _problems.Add($"{where}: {leaning} things lie beside a rock face, so too few were looked at");
        if (over > 3)
            _problems.Add($"{where}: {over} things rolled over the edge");
        if (fell < Things.Length * 3 / 4 || turned < Things.Length * 3 / 4)
            _problems.Add($"{where}: of {Things.Length} only {fell} fell and {turned} turned");
        _notes.Add($"{where}: {_falls.Count} things, {fell} fell, {turned} turned, {over} rolled over the edge, {leaning} lean on rocks, at most {worst:0.00} m off the ground");
    }

    private IEnumerable<int> Try()
    {
        var stand = BuildPilot.FindSpot(session);
        session.Teleport(stand.X, stand.Z);
        yield return 60;
        var land = new TerrainMap(session.Terrain!.Land);
        foreach (int w in DropAll("land", land.HeightAt, () => session.Teleport(stand.X + 6f, stand.Z)))
            yield return w;

        MovingFrame? island = null;
        for (int i = 0; i < 900 && island == null; i++)
        {
            island = session.Frames.All.Where(f => f.Radius > 25f).OrderBy(f => f.Id).FirstOrDefault();
            yield return 1;
        }
        if (island == null)
        {
            _problems.Add("there is no island");
            yield break;
        }
        var shape = IslandShape.Of(island.ShapeSeed, island.Radius);
        NVector2 open = default;
        float best = float.MaxValue;
        for (uint i = 0; i < 1500; i++)
        {
            var at = new Dice(i).InDisc(shape.Radius * 0.7f);
            // At both of the places where it will stand, and as far around as things fly
            float y = shape.GroundAt(at.X, at.Y), rough = 0f;
            for (int k = 0; k < 32; k++)
                rough += MathF.Abs(shape.GroundAt(at.X + k / 16 * 5f + (1.5f + k % 2) * MathF.Cos(k), at.Y + (1.5f + k % 2) * MathF.Sin(k)) - y);
            if (!shape.Covers(at + new NVector2(2.5f, 0f), 5f) && rough < best)
                (open, best) = (at, rough);
        }
        // What is solid can be some way above or below the formula, as it is made of triangles.
        float Solid(float x, float z)
        {
            var at = session.Frames.At(island.Id, session.FrameTick(_clock));
            var top = at.ToWorld(new NVector3(x, shape.GroundAt(x, z) + 1f, z));
            return collision.Ray(top, top - new NVector3(0f, 3f, 0f), out var hit) ? at.ToLocal(hit).Y : float.NaN;
        }
        void To(float x, float z)
        {
            var there = island.PositionAt(session.FrameTick(_clock)) + new NVector3(x, 0f, z);
            session.Teleport(there.X, there.Z);
        }
        for (int i = 0; i < 4; i++)
        {
            To(open.X, open.Y);
            yield return 40;
            if (session.Predicted.Frame == island.Id)
                break;
        }
        if (session.Predicted.Frame != island.Id)
            _problems.Add("it never came onto the island");
        foreach (int w in DropAll("island", Solid, () => To(open.X + 5f, open.Y)))
            yield return w;
        if (session.Objects.Values.Count(o => o.Kind == ObjectKind.Drop && o.Frame == island.Id) < Things.Length / 2)
            _problems.Add("what was dropped on the island isn't on it");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        if (!_done && ++_step > 30 * 120)
        {
            _problems.Add("took too long");
            _done = true;
        }
        foreach (var fall in _falls)
        {
            if (session.Objects.TryGetValue(fall.It.Id, out var now))
                fall.It = now;
            else if (!fall.Over && !fall.It.Resting && fall.It.Frame != 0 && Lying.Of([fall.It.Items], session.Data).Round)
                // What rolls can go over the edge. From there on it belongs to the world, under another number.
                fall.Over = session.Objects.Values.Any(o => o.Kind == ObjectKind.Drop && o.Frame == 0 && !_falls.Exists(f => f.It.Id == o.Id) && o.Items.Item == fall.It.Items.Item);
            fall.Turned = MathF.Max(fall.Turned, 1f - MathF.Abs(NQuaternion.Dot(fall.First.Rotation, fall.It.Placed.Rotation)));
        }
        if (!_done && --_wait <= 0)
        {
            _work ??= Try().GetEnumerator();
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        return (_walks ? new Vector2(0, 1) : Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[drop] PROBLEM: {problem}");
        GD.Print($"[drop] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
