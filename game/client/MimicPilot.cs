using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NQuaternion = System.Numerics.Quaternion;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Opens a chest that bites on an island where all of them do, and fights what comes out, going by what can be seen. "opener" takes a large one and "peeker"
/// a small one, and "finder" goes from one chest to the next and opens those that are chests. Whoever dies gets their things again and has another try.
/// </summary>
/// <param name="beside">Shows it from the side, for films.</param>
public sealed class MimicPilot : IPilot
{
    private const int Tries = 3;
    private readonly ClientSession _session;
    private readonly bool _small, _beside;
    private readonly BeastFighter _fighter;
    private readonly IEnumerator<int> _work;
    private readonly List<string> _problems = [], _notes = [];
    private readonly HashSet<uint> _killed = [];
    private readonly HashSet<(ushort, NVector3)> _real = [];
    private int _wait, _step, _deaths, _lost;
    private double _clock;
    private bool _done, _fights;
    private float _yaw;
    private RemoteCreature? _foe;

    public MimicPilot(ClientSession session, bool small, bool beside, bool finds)
    {
        (_session, _small, _beside, _fighter) = (session, small, beside, new BeastFighter(session) { Only = small ? CreatureKind.Snapper : CreatureKind.Mimic });
        session.CreatureGone += (id, killed) =>
        {
            if (killed)
                _killed.Add(id);
        };
        session.Hurt += (_, amount, _) => _lost += amount;
        session.Died += (cause, _) =>
        {
            _deaths++;
            _notes.Add($"{cause}");
        };
        _work = (finds ? Find() : Work()).GetEnumerator();
    }

    public (Vector3 From, Vector3 At)? Camera { get; private set; }
    public string? Picture { get; private set; }

    private int Slot(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);

    /// <summary>Those that stay for a while, and for films have come close enough to rise out of the clouds.</summary>
    private List<MovingFrame> Islands(int seconds) => [.. _session.Frames.All.Where(f => (f.LeavesAt - _session.ServerTick(_clock)) * SimConfig.TickDelta > seconds && f.PositionAt(_session.FrameTick(_clock)) is var at && MathF.Sqrt(at.X * at.X + at.Z * at.Z) is var far
        && (!_beside || far - _session.Terrain!.Land.EdgeRadius(at.X / far, at.Z / far) - f.Radius < _session.Data.Islands!.LostAt)).OrderBy(f => f.Id)];

    private IEnumerable<int> Until(Func<bool> done, int limit)
    {
        while (!done() && limit-- > 0)
            yield return 1;
    }

    private IEnumerable<int> Work()
    {
        foreach (int w in Until(() => _session.Terrain != null && _session.Frames.All.Any(), 300))
            yield return w;
        yield return 40;
        for (int i = 0; i < Tries; i++)
        {
            int died = _deaths;
            foreach (int w in Try())
                yield return w;
            if (_deaths == died)
                break;
            _notes.Add("died");
            _fights = false;
            yield return 200;
        }
        if (_deaths >= Tries)
            _problems.Add("never beat it");
        yield return 60;
    }

    /// <summary>Opens one chest after another, each of another shape.</summary>
    private IEnumerable<int> Find()
    {
        foreach (int w in Until(() => _session.Terrain != null && _session.Frames.All.Any(), 300))
            yield return w;
        yield return 40;
        var seen = new HashSet<ChestShape>();
        foreach (var island in Islands(100))
        {
            var shape = IslandShape.Of(island.ShapeSeed, island.Radius);
            foreach (var spot in shape.Chests)
            {
                (float sin, float cos) = MathF.SinCos(spot.Yaw);
                var front = spot.At + new NVector3(sin, 0f, cos) * 1.5f;
                if (shape.Covers(new NVector2(front.X, front.Z), 0.3f) || MathF.Abs(shape.GroundAt(front.X, front.Z) - spot.At.Y) > 0.5f)
                    continue;
                var at = front + island.PositionAt(_session.FrameTick(_clock));
                _yaw = spot.Yaw;
                _session.Teleport(at.X, at.Z);
                RemoteObject? Here() => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cache && o.Frame == island.Id && NVector3.Distance(o.Placed.Position, spot.At) < 0.05f);
                foreach (int w in Until(() => _session.Predicted.Frame == island.Id && Here() != null, 60))
                    yield return w;
                if (Here() is not { State: CacheState.Full } chest || !seen.Add(chest.Form.Look.Shape))
                    continue;
                _notes.Add($"{chest.Form.Look.Shape} of {chest.Form.Look.Place} @{_step}");
                yield return 35;
                _session.PickUp(chest.Id);
                foreach (int w in Until(() => Here() is { State: not (CacheState.Full or CacheState.Opening) }, 300))
                    yield return w;
                if (Here() is not { State: CacheState.Empty or CacheState.Offers })
                    _problems.Add($"a {chest.Form.Look.Shape} did not open");
                yield return 25;
            }
        }
        if (seen.Count < 2)
            _problems.Add($"only {seen.Count} chests");
    }

    private IEnumerable<int> Try()
    {
        int died = _deaths;
        foreach (string item in new[] { "stone_spear", "scale_cap", "scale_vest" })
        {
            if (Slot(item) < 0)
                _session.GiveItem(_session.Data.Find(item)!.Index, 1);
            yield return 8;
            if (item != "stone_spear" && Slot(item) is >= 0 and var worn)
                _session.Wear(worn);
        }
        yield return 10;
        _session.Hold(Math.Max(0, Slot("stone_spear")));
        // Islands whose chests all bite, one after another, until one has the right size
        RemoteObject? chest = null;
        foreach (var island in Islands(150))
        {
            var shape = IslandShape.Of(island.ShapeSeed, island.Radius);
            foreach (var spot in shape.Chests)
            {
                (float sin, float cos) = MathF.SinCos(spot.Yaw);
                var front = spot.At + new NVector3(sin, 0f, cos) * 1.35f;
                if (shape.Covers(new NVector2(front.X, front.Z), 0.3f) || MathF.Abs(shape.GroundAt(front.X, front.Z) - spot.At.Y) > 0.5f)
                    continue;
                var at = front + island.PositionAt(_session.FrameTick(_clock));
                _yaw = spot.Yaw;
                _session.Teleport(at.X, at.Z);
                RemoteObject? Here() => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cache && o.Frame == island.Id && NVector3.Distance(o.Placed.Position, spot.At) < 0.05f);
                foreach (int w in Until(() => _session.Predicted.Frame == island.Id && Here() != null, 90))
                    yield return w;
                if (Here() is { State: CacheState.Full } found && found.Form.Look is { Bites: true } look && look.Small == _small && !_real.Contains((island.Id, spot.At)))
                {
                    chest = found;
                    break;
                }
            }
            if (chest != null)
                break;
        }
        if (chest == null)
        {
            _problems.Add($"no {(_small ? "small" : "large")} chest that could bite on {_session.Frames.All.Count()} islands");
            yield break;
        }
        var its = chest.Form.Look;
        var place = chest.Placed.Position;
        _notes.Add($"{its.Shape} of {its.Place}");
        yield return _beside ? 60 : 30;
        Picture = "shut";
        yield return 5;
        if (_session.Creatures.Values.Any(IsIt))
            _problems.Add("it was there before anyone touched it");
        int before = _lost;
        _session.PickUp(chest.Id);
        foreach (int w in Until(() => _foe != null, 45))
            yield return w;
        if (_foe == null && _session.Objects.Values.Any(o => o.Kind == ObjectKind.Cache && o.Frame == chest.Frame && NVector3.Distance(o.Placed.Position, place) < 0.05f && o.State != CacheState.Full))
        {
            // One without room for anything to climb out of it is a real one.
            _notes.Add("which is real");
            _real.Add((chest.Frame, place));
            foreach (int w in Try())
                yield return w;
            yield break;
        }
        if (_foe is not { } foe)
        {
            _problems.Add("nothing came out");
            yield break;
        }
        if (foe.Chest != its)
            _problems.Add($"it was a {its} and is a {foe.Chest}");
        if (_session.Objects.ContainsKey(chest.Id))
            _problems.Add("the chest is still there as well");
        Picture = "bites";
        yield return 25;
        if (_lost == before)
            _problems.Add("it didn't bite");
        Picture = "awake";
        _fights = true;
        foreach (int w in Until(() => _killed.Contains(foe.Id) || _deaths > died, 60 * SimConfig.TickRate))
            yield return w;
        _fights = false;
        if (_deaths > died)
            yield break;
        if (!_killed.Contains(foe.Id))
        {
            _problems.Add($"it still lives after a minute, {_session.Predicted.Position} and {foe.Trail.At(_session.ViewTick(_clock))}");
            yield break;
        }
        _notes.Add($"beat it with {_session.Vitals?.Health:0} health left");
        yield return 45;
        Picture = "dead";
        if (!_session.Objects.Values.Any(o => o.Kind == ObjectKind.Drop && NVector3.Distance(o.Placed.Position, place) < 25f))
            _problems.Add("it dropped nothing");
        if (_session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cache && NVector3.Distance(o.Placed.Position, place) < 0.05f) is not { State: CacheState.Empty, Form.Look.Shape: ChestShape.Remains })
            _problems.Add("no bones are where it sat");
        yield return _beside ? 90 : 10;
    }

    private bool IsIt(RemoteCreature c) => c.Kind == (_small ? CreatureKind.Snapper : CreatureKind.Mimic) && c.Frame == _session.Predicted.Frame && NVector2.Distance(c.Trail.At(_session.ViewTick(_clock)), new(_session.Predicted.Position.X, _session.Predicted.Position.Z)) < 12f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        Picture = null;
        if (++_step < 45 || _done)
            return default;
        _foe = _session.Creatures.Values.FirstOrDefault(IsIt);
        if (--_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        if (_beside)
            Watch();
        if (!_fights || _foe == null)
            return (Vector2.Zero, _yaw, Buttons.None);
        var play = _fighter.Decide(clock);
        _yaw = play.Yaw;
        return (new Vector2(play.X, play.Y), play.Yaw, play.Buttons);
    }

    /// <summary>Shows both from the side, without being in the ground.</summary>
    private void Watch()
    {
        var frame = _session.Frames.All.FirstOrDefault(f => f.Id == _session.Predicted.Frame);
        if (frame == null)
        {
            Camera = null;
            return;
        }
        var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
        var me = _session.Predicted.Position;
        var there = _foe != null ? _foe.Trail.At(_session.ViewTick(_clock)) : new NVector2(me.X - MathF.Sin(_yaw) * 1.6f, me.Z - MathF.Cos(_yaw) * 1.6f);
        Vector3 a = me.ToGodot(), b = new(there.X, me.Y, there.Y), across = (b - a) with { Y = 0f };
        across = across.LengthSquared() > 0.01f ? across.Normalized() : Vector3.Forward;
        Vector3 middle = (a + b) / 2f + Vector3.Up * 0.95f;
        float apart = a.DistanceTo(b);
        Vector3 Place(float turn) => middle - across.Rotated(Vector3.Up, turn) * (2.7f + apart * 0.45f) + Vector3.Up * 0.6f;
        bool Free(Vector3 p)
        {
            for (int i = 1; i <= 8; i++)
            {
                var q = middle.Lerp(p, i / 7f);
                float y = shape.GroundAt(q.X, q.Z);
                if (!float.IsNaN(y) && y > q.Y - 0.25f || i > 2 && shape.Walls.Any(w => w.Size != IslandShape.ChestSize && Inside(w, q)) || i > 2 && shape.Rooted.Any(r => NVector2.Distance(new(r.Position.X, r.Position.Z), new(q.X, q.Z)) < r.Radius + 0.35f))
                    return false;
            }
            return true;
        }
        static bool Inside(Shared.Building.SolidBox w, Vector3 q)
        {
            var at = NVector3.Transform(new NVector3(q.X, q.Y, q.Z) - w.Center, NQuaternion.Inverse(w.Turn));
            return MathF.Abs(at.X) < w.Size.X / 2f + 0.3f && MathF.Abs(at.Y) < w.Size.Y / 2f + 0.3f && MathF.Abs(at.Z) < w.Size.Z / 2f + 0.3f;
        }
        // It stays on the side where it is for as long as that is free.
        if (!Free(Place(_turn)))
            foreach (float turn in new[] { 1.1f, -1.1f, 0.8f, -0.8f, 1.5f, -1.5f, 2f, -2f, 0.4f, -0.4f, 2.6f, -2.6f })
                if (Free(Place(turn)))
                {
                    _turn = turn;
                    break;
                }
        var (from, at) = (Place(_turn), middle);
        if (shape.GroundAt(from.X, from.Z) is var soil && !float.IsNaN(soil))
            from.Y = MathF.Max(from.Y, soil + 0.5f);
        _seen = _seen is { } was && was.From.DistanceTo(from) < 15f ? (was.From.Lerp(from, 0.07f), was.At.Lerp(at, 0.09f)) : (from, at);
    }
    private float _turn = 1.1f;
    private (Vector3 From, Vector3 At)? _seen;

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        // Measured from the island, which goes on between two ticks
        if (_beside && _seen is { } s && _session.Frames.All.FirstOrDefault(f => f.Id == frame) is { } island)
        {
            var middle = island.PositionAt(_session.FrameTick(_clock)).ToGodot();
            Camera = (s.From + middle, s.At + middle);
        }
        return _done;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[mimic] PROBLEM: {p}");
        GD.Print($"[mimic] RESULT role={(_small ? "peeker" : "opener")} problems={_problems.Count} | {string.Join(", ", _notes)} | lost {_lost} health, died {_deaths} times, after {_step / 30} s ping={_session.RoundTripMs} corrections={_session.Corrections}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
