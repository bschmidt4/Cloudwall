using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks gathering. "cutter" fells a tree by hitting its notches, cuts the trunk into logs and one log into planks,
/// breaks a boulder, and picks things up. "witness" stands by, and must see the same tree fall and end up with the
/// same world. "after" looks at it again once the server was killed and restarted.
/// </summary>
public sealed class GatherPilot : IPilot
{
    /// <summary>Everyone but "after" stops at the same time, long after the work should be done.</summary>
    private const int LastStep = 1250, StageLimit = 420;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [];
    private readonly List<string> _stages = [];
    private int _step, _since, _stage, _hits, _notchHits, _lastChange;
    private float _yaw, _furthestTilt;
    private bool _finished, _sawUpright;
    private uint _object;
    private int _logs, _logsBefore, _taken;
    private (PropId Id, Prop Prop) _tree, _boulder, _find;
    private float? _notch;

    public GatherPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.Struck += s =>
        {
            _hits++;
            _notchHits += s.OnNotch ? 1 : 0;
            _notch = s.Notch;
        };
        session.ObjectChanged += _ => _lastChange = _step;
        session.ObjectGone += _ => _lastChange = _step;
    }

    /// <summary>A moment worth a picture, or null.</summary>
    public string? Picture { get; private set; }

    private Flora Flora => _session.Terrain!.Flora;

    /// <summary>A tree in the forest with open ground around it, and the boulder and find nearest to it.</summary>
    private void Choose()
    {
        var start = _session.Terrain!.Land.Starts[1];
        var middle = new NVector3(start.X, 0, start.Z);
        var tiles = from x in Enumerable.Range(-2, 5) from z in Enumerable.Range(-2, 5)
                    let home = TerrainMap.TileOf((int)start.X, (int)start.Z) select (X: home.X + x, Z: home.Z + z);
        var props = tiles.SelectMany(t => Flora.InTile(t).Concat(Flora.FindsIn(t)).Select(p => (Id: new PropId((short)t.X, (short)t.Z, p.Index), Prop: p))).ToList();
        static float Flat(NVector3 a, NVector3 b) => new NVector3(a.X - b.X, 0, a.Z - b.Z).Length();
        _tree = props.Where(p => p.Prop.IsTree && p.Prop.Size > 0.3f && !props.Exists(o => o != p && o.Id.Index < 64 && Flat(o.Prop.Position, p.Prop.Position) < 5f))
            .MinBy(p => Flat(p.Prop.Position, middle));
        _boulder = props.Where(p => p.Prop.Kind == PropKind.Rock).MinBy(p => Flat(p.Prop.Position, _tree.Prop.Position));
        _find = props.Where(p => p.Id.Index >= 64).MinBy(p => Flat(p.Prop.Position, _tree.Prop.Position));
    }

    private void Take(ToolKind tool)
    {
        for (int i = 0; i < Pack.HandSlots; i++)
            if (_session.Pack.KindIn(i)?.Tool == tool)
            {
                _session.Hold(i);
                return;
            }
        _problems.Add($"has no {tool}");
    }

    private void Next(string done)
    {
        _stages.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _stage++;
        _since = _step;
        _notch = null;
    }

    private int Count(string item) => _session.Pack.Slots.Where(s => !s.Empty && _session.Data.Items[s.Item].Id == item).Sum(s => s.Count);

    private float Face(NVector3 at) => _yaw = MathF.Atan2(_session.Predicted.Position.X - at.X, _session.Predicted.Position.Z - at.Z);

    /// <summary>Stands right beside something and faces it.</summary>
    private void GoBeside(NVector3 at, NVector3 side)
    {
        var to = at + side;
        _session.Teleport(to.X, to.Z);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        Picture = null;
        if (_step == 30)
        {
            Choose();
            if (_role == "cutter")
                foreach (var kind in _session.Data.Items.Where(i => i.Tool != ToolKind.None))
                    _session.GiveItem(kind.Index, 1);
            var t = _tree.Prop.Position;
            if (_role == "cutter")
                GoBeside(t, new NVector3(0, 0, 1.2f));
            else
                _session.Teleport(t.X + 7f, t.Z + 5f);
        }
        if (_step < 60)
            return default;
        if (_role == "after")
        {
            _finished = _step > 200;
            return default;
        }
        foreach (var o in _session.Objects.Values.Where(o => o.Kind == ObjectKind.Trunk))
        {
            float upright = NVector3.Transform(NVector3.UnitY, o.Latest.Rotation).Y;
            _sawUpright |= upright > 0.95f;
            _furthestTilt = MathF.Max(_furthestTilt, MathF.Acos(Math.Clamp(upright, -1f, 1f)) * 180f / MathF.PI);
        }
        _finished = _step >= LastStep;
        if (_role == "witness")
        {
            Face(_tree.Prop.Position);
            return (Vector2.Zero, _yaw, Buttons.None);
        }
        if (_stage < 12 && _step - _since > StageLimit)
        {
            _problems.Add($"stuck at stage {_stage}");
            _stage = 12;
        }
        return Work();
    }

    private (Vector2, float, Buttons) Work()
    {
        var me = _session.Predicted;
        int waited = _step - _since;
        switch (_stage)
        {
            case 0:
                if (waited == 0 || _step == 61)
                    Take(ToolKind.Axe);
                // Circle toward the notch while swinging.
                if (!Flora.Stands(_tree.Id.Tile, _tree.Prop))
                {
                    Next($"felled a tree with {_hits} hits ({_notchHits} on the notch)");
                    break;
                }
                if (_hits is > 1 and var so && so != _taken)
                    Picture = $"tree{_taken = so}";
                return Circle(_tree.Prop);
            case 1:
                if (waited is 18 or 40)
                    Picture = $"falling{waited}";
                var trunk = _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Trunk);
                if (trunk is not { Resting: true })
                    break;
                _object = trunk.Id;
                Next("it fell");
                GoBeside(trunk.Latest.Position, Beside(trunk));
                break;
            case 2:
                if (!_session.Objects.TryGetValue(_object, out var lying))
                {
                    _logs = _session.Objects.Values.Count(o => o.Kind == ObjectKind.Log);
                    Next("cut the trunk");
                    break;
                }
                if (waited == 60)
                    Picture = "trunk";
                return waited < 15 ? default : (Vector2.Zero, Face(lying.Latest.Position), Buttons.Attack);
            case 3:
                _logs = Math.Max(_logs, _session.Objects.Values.Count(o => o.Kind == ObjectKind.Log));
                if (waited < 30 || _session.Objects.Values.Any(o => !o.Resting))
                    break;
                _logsBefore = _logs;
                if (_session.Objects.Values.Where(o => o.Kind == ObjectKind.Log).MinBy(o => NVector3.Distance(o.Latest.Position, me.Position)) is not { } log)
                {
                    _problems.Add("there are no logs");
                    _stage = 12;
                    break;
                }
                Picture = "logs";
                _object = log.Id;
                Next($"{_logs} logs settled");
                GoBeside(log.Latest.Position, Beside(log));
                break;
            case 4:
                if (!_session.Objects.TryGetValue(_object, out var cut))
                {
                    Next("cut a log");
                    break;
                }
                if (waited == 150)
                    Picture = "log";
                return waited < 15 ? default : (Vector2.Zero, Face(cut.Latest.Position), Buttons.Attack);
            case 5:
                // Pick up everything that was dropped: planks and branches.
                if (waited > 45 && _step % 10 == 0)
                {
                    if (_session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Drop) is { } drop)
                    {
                        if (NVector3.Distance(drop.Latest.Position, me.Position) > 2f)
                            _session.Teleport(drop.Latest.Position.X, drop.Latest.Position.Z);
                        else
                            _session.PickUp(drop.Id);
                    }
                    else
                    {
                        Next($"picked up {Count("plank")} planks and {Count("branch")} branches");
                        GoBeside(_boulder.Prop.Position, new NVector3(0, 0, _boulder.Prop.Radius + 0.9f));
                        Take(ToolKind.Pick);
                        _hits = 0;
                    }
                }
                break;
            case 6:
                if (waited < 15)
                    break;
                if (!Flora.Stands(_boulder.Id.Tile, _boulder.Prop))
                {
                    Picture = "burst";
                    Next($"broke a boulder with {_hits} hits");
                    break;
                }
                if (waited == 75)
                    Picture = "boulder";
                return Circle(_boulder.Prop);
            case 7:
                if (waited > 60 && _step % 10 == 0)
                {
                    if (_session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Drop) is { } stones)
                    {
                        if (NVector3.Distance(stones.Latest.Position, me.Position) > 2f)
                            _session.Teleport(stones.Latest.Position.X, stones.Latest.Position.Z);
                        else
                            _session.PickUp(stones.Id);
                    }
                    else
                    {
                        Next($"picked up {Count("stone")} stones");
                        _logsBefore = Count("stone") + Count("branch");
                        GoBeside(_find.Prop.Position, new NVector3(0.5f, 0, 0));
                    }
                }
                break;
            case 8:
                if (waited == 20)
                    Picture = "find";
                if (waited == 30)
                    _session.Gather(_find.Id);
                if (waited > 30 && Count("stone") + Count("branch") == _logsBefore + 1)
                {
                    Next("picked up a find");
                    _stage = 12;
                }
                break;
        }
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    internal static NVector3 Beside(RemoteObject item)
    {
        var along = NVector3.Transform(NVector3.UnitY, item.Latest.Rotation);
        var side = NVector3.Normalize(new NVector3(-along.Z, 0.0001f, along.X));
        return side * (item.Form.Radius + 0.9f);
    }

    private (Vector2, float, Buttons) Circle(in Prop target)
    {
        var from = _session.Predicted.Position - target.Position;
        float side = MathF.Atan2(from.X, from.Z), away = new Vector2(from.X, from.Z).Length() - target.Radius;
        float turn = _notch is { } notch ? MathF.IEEERemainder(notch - side, MathF.Tau) : 0f;
        // Facing the middle, right is toward larger angles.
        return (new Vector2(Math.Clamp(turn * 4f, -1f, 1f), away > 1f ? 0.4f : 0f), Face(target.Position), Buttons.Attack);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _finished;

    public int Report()
    {
        ulong print = 14695981039346656037;
        void Mix(ulong v) => print = (print ^ v) * 1099511628211;
        foreach (var (tile, gone) in Flora.Gone.OrderBy(g => g.Key))
            foreach (ulong v in (ulong[])[(ulong)tile.X, (ulong)tile.Z, gone.Rooted, gone.Finds])
                Mix(v);
        foreach (var tile in Flora.ChangedTiles.OrderBy(t => t))
            foreach (var t in Flora.NewIn(tile).OrderBy(t => t.Index))
                Mix((ulong)t.Index << 16 | (ulong)t.Kind << 8 | (t.Grown ? 1ul : 0ul));
        int bits = Flora.Gone.Sum(g => System.Numerics.BitOperations.PopCount(g.Value.Rooted) + System.Numerics.BitOperations.PopCount(g.Value.Finds));
        // Ids are given out again after a restart, but the order stays the same.
        foreach (var o in _session.Objects.Values.OrderBy(o => o.Id))
            foreach (uint v in (uint[])[(uint)o.Kind, o.Form.Details, BitConverter.SingleToUInt32Bits(o.Latest.Position.X), BitConverter.SingleToUInt32Bits(o.Latest.Position.Y),
                BitConverter.SingleToUInt32Bits(o.Latest.Position.Z), PackedRotation.Pack(o.Latest.Rotation)])
                Mix(v);
        int moving = _session.Objects.Values.Count(o => !o.Resting);
        if (_role != "after" && (!_sawUpright || _furthestTilt < 45f))
            _problems.Add($"didn't see the tree fall (tilted {_furthestTilt:0} degrees)");
        if (_role == "cutter" && _stage != 12)
            _problems.Add($"ran out of time at stage {_stage}");
        if (bits != 3 || moving > 0)
            _problems.Add($"{bits} things are gone instead of 3, {moving} still moving");
        if (_role == "cutter" && _logs != ObjectForm.TrunkOf(_tree.Prop).Logs)
            _problems.Add($"{_logs} logs instead of {ObjectForm.TrunkOf(_tree.Prop).Logs}");
        foreach (string p in _problems)
            GD.Print($"[gather] {_role} PROBLEM: {p}");
        GD.Print($"[gather] RESULT role={_role} problems={_problems.Count} world={print:x16} things={_session.Objects.Count} gone={bits} tilt={_furthestTilt:0} " +
                 $"corrections={_session.Corrections} largest={_session.LargestCorrection:0.00}m quiet={(_step - _lastChange) / 30f:0.0}s {string.Join("; ", _stages)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
