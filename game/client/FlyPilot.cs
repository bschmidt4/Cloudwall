using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks animals that fly. "tamer" glides off the cliffs, gets hold of a wild one, holds on until it gives in, flies to an island far out, gets
/// off and on again there, and flies home. "groundling" stands at the cliffs and must see them on it.
/// </summary>
public sealed class FlyPilot : IPilot
{
    private enum Part { Waiting, Edge, Chasing, Holding, Landing, Resting, Crossing, Arrived, Alone, Returning, Done }

    private readonly ClientSession _session;
    private readonly bool _tames;
    private readonly List<string> _problems = [];
    private readonly List<FlyerNews> _news = [];
    private Part _part, _next;
    private int _step, _since, _tries, _seen, _corrections, _sawRide;
    private float _yaw, _worst;
    private double _tick;
    private bool _pressed;
    private uint _seed;
    private NVector2 _rim, _inward;
    private MovingFrame? _island;
    private NVector3 _goal;
    private string _picture = "";

    public FlyPilot(ClientSession session, string role)
    {
        (_session, _tames) = (session, role == "tamer");
        session.FlyerTold += (news, kind, much) =>
        {
            _news.Add(news);
            GD.Print($"[fly]   {news} {kind.Name} {much}");
        };
        session.Died += (cause, _) =>
        {
            if (_part > Part.Holding)
                _problems.Add($"died of {cause} while {_part}");
            Go(_part > Part.Holding ? Part.Done : Part.Waiting);
        };
    }

    public string? Picture { get { var p = _picture; _picture = ""; return p == "" ? null : p; } }

    private void Go(Part part)
    {
        var me = _session.Predicted;
        GD.Print($"[fly] {part} after {_step / 30f:0} s at {_session.Here} on {me.Frame}, breath {me.FlyerBreath}, stamina {me.Stamina}");
        (_part, _since, _unsure) = (part, 0, 0);
    }

    private static float YawTo(NVector2 way) => MathF.Atan2(-way.X, -way.Y);
    private static NVector2 Flat(NVector3 v) => new(v.X, v.Z);

    private NVector2 RimBy(NVector2 at)
    {
        var land = _session.Terrain!.Land;
        return Enumerable.Range(0, 1440).Select(i => MathF.Tau * i / 1440f).Select(a => new NVector2(MathF.Cos(a), MathF.Sin(a)))
            .Select(d => d * land.EdgeRadius(d.X, d.Y)).MinBy(p => NVector2.DistanceSquared(p, at));
    }

    private int _unsure;
    private uint _picked;
    /// <summary>The wild one that both of them go to: one close to an island far out that is strong enough to get there.</summary>
    private WildFlyer? Pick()
    {
        if (_picked == 0)
            _picked = _session.Flyers.Values.Where(f => f.Frame == 0).SelectMany(f => _session.Frames.All.Where(i => i.Radius > IslandShape.FarFrom && (i.LeavesAt - _tick) * SimConfig.TickDelta > 300)
                .Select(i => (f.Id, Gap: Flat(i.PositionAt(_tick) - f.Middle).Length() - i.Radius - 0.2f * f.Kind.Breath * SimConfig.TickDelta * f.Kind.Speed))).OrderBy(p => p.Gap).Select(p => p.Id).FirstOrDefault();
        return _session.Flyers.GetValueOrDefault(_picked);
    }

    /// <summary>Flies to somewhere and stops above it.</summary>
    private (Vector2, float, Buttons) FlyTo(NVector3 goal, float height, bool land)
    {
        var way = Flat(goal - _session.Here);
        float far = way.Length(), y = _session.Here.Y;
        if (far > 3f)
            _yaw = YawTo(way);
        // Over whatever is on the way
        for (float d = 5f; d < MathF.Min(50f, far); d += 5f)
            if (_session.Terrain!.HeightAt(_session.Here.X + way.X / far * d, _session.Here.Z + way.Y / far * d) is var top && top + 22f > height)
                height = top + 22f;
        var buttons = (y < height - 1f || _session.Predicted.Grounded) && far > 12f ? Buttons.Jump : y > height + 6f && far < 60f || land && far < 6f ? Buttons.Drop : Buttons.None;
        return (new Vector2(0f, far > 9f ? 1f : far > 4f ? 0.3f : -1f), _yaw, buttons);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (++_step < 60 || _session.Terrain == null || _part == Part.Done)
            return default;
        _since++;
        double tick = _tick = _session.FrameTick(clock);
        var me = _session.Predicted;
        var here = _session.Here;
        if (_step > 30 * 285)
        {
            _problems.Add($"still {_part} after 285 s");
            Go(Part.Done);
            return default;
        }
        if (!_tames)
            return Watch();
        // Being teleported is corrected, and so are getting on and off.
        if (_session.Corrections != _seen && _part is > Part.Holding and not Part.Alone && _since > 15)
        {
            _corrections++;
            _worst = MathF.Max(_worst, _session.VisualOffset.Length());
            var (thought, was) = _session.LastCorrection;
            GD.Print($"[fly]   corrected by {_session.VisualOffset.Length():0.00} m while {_part}: " + string.Join(", ", typeof(MoveState).GetFields()
                .Where(f => !Equals(f.GetValue(thought), f.GetValue(was))).Select(f => $"{f.Name} {f.GetValue(thought)}, really {f.GetValue(was)}")));
        }
        _seen = _session.Corrections;
        Buttons Press(bool wanted) => (_pressed = wanted && !_pressed) ? Buttons.Jump : Buttons.None;
        var wild = Pick();
        switch (_part)
        {
            case Part.Waiting:
                if (_since == 1)
                    _session.GiveItem(_session.Data.Items.First(i => i.Glide > 0f).Index, 1);
                if (_since < 30 || wild == null)
                    return default;
                if (++_tries > 8)
                {
                    _problems.Add("never got hold of one");
                    Go(Part.Done);
                    return default;
                }
                _rim = RimBy(Flat(wild.Middle));
                _inward = -NVector2.Normalize(Flat(wild.Middle) - _rim);
                GD.Print($"[fly] {wild.Kind.Name}: {FlyerField.Describe(wild.Kind)}, {NVector2.Distance(_rim, Flat(wild.Middle)) - MathF.Abs(wild.Radius):0} m from the edge, middle {wild.Middle}");
                _session.Teleport((_rim + _inward * 7f).X, (_rim + _inward * 7f).Y);
                Go(Part.Edge);
                return default;
            case Part.Edge:
            {
                if (wild == null || _since > 30 * 75)
                {
                    Go(Part.Waiting);
                    return default;
                }
                if (_since == 60)
                    _picture = "fly-wild";
                // Off the edge once it is below them, as nobody gets any higher with a glider.
                var soon = wild.PositionAt(_session.Frames, tick + 100);
                bool ready = wild.VelocityAt(tick + 60).Y < 0.4f && soon.Y < here.Y - 5f && soon.Y > here.Y - 12f;
                if (me.Gliding && _since > 45)
                    Go(Part.Chasing);
                return _since < 60 || me.Grounded && !ready && NVector2.Distance(Flat(here), _rim) > 5f ? (Vector2.Zero, YawTo(-_inward), Buttons.None)
                    : (new Vector2(0f, 1f), YawTo(-_inward), Press(!me.Grounded && me.Velocity.Y < -2.5f));
            }
            case Part.Chasing:
            {
                if (me.Burden == Burden.Flyer)
                {
                    _seed = me.Flyer;
                    Go(Part.Holding);
                    return default;
                }
                // It is gone from the wild a moment before they know that they hold on to it.
                if (wild == null && _since < 30 * 45 && ++_unsure < 45)
                    return default;
                if (wild == null || me.Grounded || here.Y < wild.PositionAt(_session.Frames, tick).Y - 14f || _since > 30 * 45)
                {
                    Go(Part.Waiting);
                    return default;
                }
                var at = wild.PositionAt(_session.Frames, tick);
                var to = wild.PositionAt(_session.Frames, tick + 25) - here;
                if (_since == 90)
                    _picture = "fly-chase";
                if (_since % 30 == 0)
                    GD.Print($"[fly]   {Flat(at - here).Length():0.0} m away, {here.Y - at.Y:0.0} m above it, sinks {-me.Velocity.Y:0.0}, it {-wild.VelocityAt(tick).Y:0.0}, {Flat(me.Velocity).Length():0.0} m/s");
                if (NVector3.Distance(at, here) < FlyerRules.Grab - 0.3f && _since % 5 == 0)
                    _session.Grab(wild.Id);
                return (new Vector2(0f, Flat(to).Length() > 9f || here.Y > at.Y + 2f ? 0.8f : 0f), YawTo(Flat(to)), Press(!me.Gliding && me.Velocity.Y < 0f));
            }
            case Part.Holding:
                if (_since is 40)
                    _picture = "fly-holding";
                if (me.Burden != Burden.Flyer)
                {
                    Go(Part.Waiting);
                    return default;
                }
                if (me.Buck == 0 && _news.Contains(FlyerNews.Tamed))
                {
                    _goal = Land(_rim + _inward * 25f);
                    _next = Part.Crossing;
                    Go(Part.Landing);
                }
                else if (me.Buck > 0)
                {
                    var lean = new FlyerKind(me.Flyer).LeanAt((Locomotion.BuckTicks - me.Buck) / Locomotion.BuckTurnTicks);
                    return (new Vector2(lean.X, lean.Y), 0f, Buttons.None);
                }
                return default;
            case Part.Landing:
                if (me.Burden != Burden.Flyer)
                    return Lost();
                if (me.Grounded)
                    Go(Part.Resting);
                return FlyTo(_goal, _goal.Y + 6f, land: true);
            case Part.Resting:
                if (_since == 30)
                    _picture = $"fly-rests-{_next}";
                if (me.FlyerBreath < new FlyerKind(me.Flyer).Breath)
                    return (Vector2.Zero, _yaw, Buttons.None);
                if (_next == Part.Crossing && Nearest(tick) is { } far)
                {
                    _island = far;
                    GD.Print($"[fly] to an island {(Flat(far.PositionAt(tick) - here)).Length() - far.Radius:0} m away, {far.Radius:0} m to its edge");
                    Go(Part.Crossing);
                }
                else if (_next == Part.Returning)
                {
                    _goal = Land(RimBy(Flat(here)) is var near ? near * (1f - 25f / near.Length()) : default);
                    Go(Part.Returning);
                }
                else if (_since > 900)
                {
                    _problems.Add("there is no island far out to fly to");
                    Go(Part.Done);
                }
                return default;
            case Part.Crossing:
            case Part.Returning:
            {
                if (me.Burden != Burden.Flyer)
                    return Lost();
                bool outward = _part == Part.Crossing;
                if (_since == 200)
                    _picture = outward ? "fly-out" : "fly-back";
                if (_since % 300 == 0)
                    GD.Print($"[fly]   {here}, breath {me.FlyerBreath}, {me.Velocity.Length():0.0} m/s");
                var goal = outward ? _island!.PositionAt(tick) + Doorstep() : _goal;
                if (me.Grounded && _since > 60 && (outward ? me.Frame == _island!.Id : me.Frame == 0))
                {
                    if (outward)
                        Go(Part.Arrived);
                    else
                    {
                        _picture = "fly-home";
                        Go(Part.Done);
                    }
                    return default;
                }
                return FlyTo(goal, MathF.Max(goal.Y + 14f, me.Frame == 0 && _since < 200 ? here.Y + 5f : 0f), land: true);
            }
            case Part.Arrived:
                if (_since == 30)
                    _picture = "fly-island";
                if (_since == 45)
                {
                    _session.PutDown();
                    Go(Part.Alone);
                }
                return default;
            case Part.Alone:
            {
                var mine = _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Flyer && o.Frame == me.Frame);
                if (_since == 60)
                {
                    _picture = "fly-waits";
                    if (me.Burden != Burden.None || mine?.Form.Flyer.Seed != _seed)
                        _problems.Add($"it doesn't wait on the island, {me.Burden}, {mine?.Form.Flyer}");
                }
                if (_since is > 60 and < 400 && _since % 60 == 1 && mine != null)
                    _session.Mount(mine.Id);
                if (me.Burden == Burden.Flyer && _since > 70)
                {
                    _next = Part.Returning;
                    Go(Part.Resting);
                }
                else if (_since > 400)
                {
                    _problems.Add("couldn't get on again");
                    Go(Part.Done);
                }
                return default;
            }
        }
        return default;
    }

    private (Vector2, float, Buttons) Lost()
    {
        _problems.Add($"lost it while {_part}");
        Go(Part.Done);
        return default;
    }

    private NVector3 Doorstep() => IslandShape.Of(_island!.ShapeSeed, _island.Radius).Doorstep;

    private MovingFrame? Nearest(double tick) => _session.Frames.All.Where(f => f.Radius > IslandShape.FarFrom && (f.LeavesAt - tick) * SimConfig.TickDelta > 240)
        .MinBy(f => Flat(f.PositionAt(tick) - _session.Here).Length() - f.Radius);

    /// <summary>Somewhere near a place where nothing stands.</summary>
    private NVector3 Land(NVector2 near)
    {
        var ground = _session.Terrain!;
        for (int i = 0; i < 200; i++)
        {
            var at = near + new NVector2(MathF.Cos(i * 2.4f), MathF.Sin(i * 2.4f)) * MathF.Sqrt(i) * 1.5f;
            if (ground.HeightAt(at.X, at.Y) is var y && !float.IsNaN(y) && !Enumerable.Range(0, 9).Any(k => ground.Flora.Covers((int)at.X + (k % 3 - 1) * 3, (int)at.Y + (k / 3 - 1) * 3)))
                return new NVector3(at.X, y, at.Y);
        }
        return new NVector3(near.X, ground.HeightAt(near.X, near.Y), near.Y);
    }

    private (Vector2, float, Buttons) Watch()
    {
        if (_since == 40 && Pick() is { } wild)
        {
            _rim = RimBy(Flat(wild.Middle));
            var at = _rim - NVector2.Normalize(Flat(wild.Middle) - _rim) * 14f;
            _yaw = YawTo(Flat(wild.Middle) - at);
            _session.Teleport(at.X, at.Y);
        }
        foreach (var (_, other) in _session.Entities)
            if (other.Rides is { Form.Kind: ObjectKind.Flyer } && ++_sawRide == 200)
                _picture = "fly-seen";
        if (_sawRide > 300)
            Go(Part.Done);
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    private int _after;
    public bool Observe(double tick, NVector3 local, ushort frame) => _part == Part.Done && ++_after > 20;

    public int Report()
    {
        if (_tames && (_worst > 0.75f || _corrections > 10))
            _problems.Add($"was corrected {_corrections} times by up to {_worst:0.00} m");
        if (!_tames && _sawRide <= 300)
            _problems.Add("never saw anyone fly");
        foreach (string problem in _problems)
            GD.Print($"[fly] PROBLEM: {problem}");
        GD.Print(FormattableString.Invariant($"[fly] RESULT role={(_tames ? "tamer" : "groundling")} problems={_problems.Count} tries={_tries} corrections={_corrections} largest={_worst:0.00} m in {_step / 30} s"));
        return Math.Min(_problems.Count, 100);
    }
}
