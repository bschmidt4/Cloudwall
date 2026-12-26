using System;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Jumps off a cliff with a glider, lands on an island that drifts by, rides its wind up and glides home.</summary>
public sealed class GlidePilot : IPilot
{
    private enum Part { Waiting, Edge, Crossing, Walking, Rising, Returning, Done }

    private readonly ClientSession _session;
    private Part _part;
    private int _step, _since, _stuck;
    private MovingFrame? _island;
    private IslandShape? _shape;
    private NVector3 _last;
    private NVector2 _rim, _inward;
    private NVector3 _landing;

    /// <summary>Somewhere beside the wind, on the side of the land if possible, from where the ground up to it is gentle.</summary>
    private static NVector3 LandingBy(IslandShape shape, NVector2 land)
    {
        var wind = shape.Site(SiteKind.Wind).At;
        (float Worst, NVector3 At) best = (float.MaxValue, wind);
        for (int i = 0; i < 24; i++)
        {
            float aside = (i % 2 == 0 ? 1f : -1f) * ((i + 1) / 2) * MathF.PI / 24f, angle = MathF.Atan2(land.Y, land.X) + aside, last = wind.Y, worst = MathF.Abs(aside) * 0.2f;
            NVector3 at = default;
            for (int k = 1; k <= 18; k++)
            {
                float x = wind.X + MathF.Cos(angle) * k, z = wind.Z + MathF.Sin(angle) * k, y = shape.GroundAt(x, z);
                worst += float.IsNaN(y) ? 100f : MathF.Max(0f, MathF.Abs(y - last) - 0.5f) * 5f;
                (last, at) = (y, new NVector3(x, y, z));
            }
            if (worst < best.Worst)
                best = (worst, at);
        }
        return best.At;
    }
    private string _problem = "", _picture = "";
    private float _top;
    private ushort _least = ushort.MaxValue;
    private double _tick, _rode;
    private bool _pressed;
    private int _corrections;
    private float _jumped;

    public GlidePilot(ClientSession session)
    {
        _session = session;
        session.Died += (cause, _) => _problem = $"died of {cause} while {_part}";
        session.Hurt += (cause, _, _) =>
        {
            GD.Print($"[glide]   hurt: {cause} while {_part}");
            if (cause == DeathCause.Fell && session.Predicted.Gliding)
                _problem = "was hurt while gliding";
        };
    }

    public string? Picture { get { var p = _picture; _picture = ""; return p == "" ? null : p; } }

    private void Go(Part part)
    {
        GD.Print($"[glide] {part} after {_step / 30f:0.0} s at {World}, stamina {_session.Predicted.Stamina}");
        // Being teleported is corrected too.
        if (part == Part.Crossing)
            _corrections = _session.Corrections;
        (_part, _since, _stuck) = (part, 0, 0);
    }

    private NVector3 World => _session.Frames.PositionAt(_session.Predicted.Frame, _session.ServerTick(_clock)) + _session.Predicted.Position;
    private double _clock;
    private int _seen, _edgy;

    /// <summary>The nearest point of the cliffs to a place.</summary>
    private NVector2 RimBy(NVector2 at)
    {
        var land = _session.Terrain!.Land;
        return Enumerable.Range(0, 1440).Select(i => MathF.Tau * i / 1440f).Select(a => new NVector2(MathF.Cos(a), MathF.Sin(a)))
            .Select(d => d * land.EdgeRadius(d.X, d.Y)).MinBy(p => NVector2.DistanceSquared(p, at));
    }

    private static float YawTo(NVector2 way) => MathF.Atan2(-way.X, -way.Y);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        _step++;
        _since++;
        double tick = _tick = _session.ServerTick(clock);
        var me = _session.Predicted;
        var here = World;
        NVector2 flat = new(here.X, here.Z);
        // A press only counts anew once the button was let go.
        Buttons Press(bool wanted) => (_pressed = wanted && !_pressed) ? Buttons.Jump : Buttons.None;
        if (_part > Part.Edge && _session.Corrections != _seen)
        {
            // Falling off a ledge knocks people down, which nobody can predict.
            if (me.Gliding)
                _jumped = MathF.Max(_jumped, _session.VisualOffset.Length());
            var (thought, was) = _session.LastCorrection;
            GD.Print($"[glide]   corrected by {_session.VisualOffset.Length():0.00} m: {thought.Frame} {thought.Position} {thought.Flags} {thought.Stamina}, really {was.Frame} {was.Position} {was.Flags} {was.Stamina}");
        }
        else if (_part == Part.Edge && _session.Corrections != _seen && _since > 60 && ++_edgy > 20)
        {
            var (thought, was) = _session.LastCorrection;
            _problem = $"was corrected again and again on the edge at {here}: " + string.Join(", ", typeof(MoveState).GetFields()
                .Where(f => !Equals(f.GetValue(thought), f.GetValue(was))).Select(f => $"{f.Name} {f.GetValue(thought)}, really {f.GetValue(was)}"));
        }
        _seen = _session.Corrections;
        if (me.Gliding)
            _least = Math.Min(_least, me.Stamina);
        if (_part != Part.Done && _step > 30 * 150)
        {
            _problem = $"still {_part} after 150 s";
            _part = Part.Done;
        }
        if (_problem != "")
            _part = Part.Done;
        switch (_part)
        {
            case Part.Waiting:
                if (_step < 40 || _session.Terrain == null)
                    return default;
                if (_step == 40)
                {
                    _session.GiveItem(_session.Data.Items.First(i => i.Glide > 0f).Index, 1);
                    foreach (var f in _session.Frames.All)
                        GD.Print($"[island] {f.Id} {f.ShapeSeed} {f.PositionAt(tick).X:0} {f.PositionAt(tick).Z:0}");
                }
                _island = _session.Frames.All.Where(f => (f.LeavesAt - tick) * SimConfig.TickDelta > 150)
                    .Select(f => (Frame: f, At: f.PositionAt(tick + 300))).Select(f => (f.Frame, Gap: NVector2.Distance(RimBy(new(f.At.X, f.At.Z)), new(f.At.X, f.At.Z)) - f.Frame.Radius))
                    .Where(f => f.Gap < 90f).OrderBy(f => f.Gap).FirstOrDefault().Frame;
                if (_island == null || _step < 70)
                    return default;
                _shape = IslandShape.Of(_island.ShapeSeed, _island.Radius);
                var there = _island.PositionAt(tick);
                // Not always from the same spot, as the cliffs are uneven.
                NVector2 toward = NVector2.Normalize(new(there.X, there.Z));
                _rim = RimBy(new NVector2(there.X, there.Z) + new NVector2(-toward.Y, toward.X) * (System.Random.Shared.NextSingle() - 0.5f) * 90f);
                _landing = LandingBy(_shape, _rim - new NVector2(there.X, there.Z));
                _inward = -NVector2.Normalize(new NVector2(there.X, there.Z) - _rim);
                var from = _rim + _inward * 10f;
                GD.Print($"[glide] to {_shape.Name}, {NVector2.Distance(_rim, new(there.X, there.Z)) - _island.Radius:0} m away");
                _session.Teleport(from.X, from.Y);
                Go(Part.Edge);
                return default;
            case Part.Edge:
                if (_since < 45)
                    return (Vector2.Zero, YawTo(-_inward), Buttons.None);
                if (me.Gliding)
                    Go(Part.Crossing);
                // Some cliffs have a ledge below them. Then somewhere else is better.
                if (_since > 300)
                {
                    GD.Print($"[glide]   no way down at {here}, corrections={_session.Corrections}");
                    _part = Part.Waiting;
                    _step = 69;
                    return default;
                }
                // Off the edge, and open it once there is only air below.
                bool off = !me.Grounded && me.Velocity.Y < -3f;
                return (new Vector2(0, 1), YawTo(-_inward), Press(off));
            case Part.Crossing:
            {
                if (_since == 60)
                    _picture = "gliding";
                if (me.Frame == _island!.Id && me.Grounded)
                {
                    Go(Part.Walking);
                    return default;
                }
                if (!me.Gliding && !me.Climbing && _since > 10)
                    _problem = "the glider folded on the way out";
                var goal = _island.PositionAt(tick) + _landing;
                // Its wind can catch someone on the way in too.
                bool lifted = me.Velocity.Y > -1f || here.Y - NVector2.Distance(new(goal.X, goal.Z), flat) / 4f > goal.Y + 12f;
                return (me.Climbing || lifted && _since > 60 ? new Vector2(0, 1) : Vector2.Zero, YawTo(new NVector2(goal.X, goal.Z) - flat), Buttons.None);
            }
            case Part.Walking:
            {
                if (_since == 30)
                {
                    _picture = "island";
                    _rode = tick;
                }
                var goal = _shape!.Site(SiteKind.Wind).At;
                var way = new NVector2(goal.X - me.Position.X, goal.Z - me.Position.Z);
                // Off a rock, or another ledge
                if (!me.Grounded && !me.Gliding && !me.Climbing && me.Velocity.Y < -5f)
                    return (new Vector2(0, 1), YawTo(way), Press(true));
                if (way.Length() < 1.5f && me.Grounded && me.Stamina > 2500)
                {
                    Go(Part.Rising);
                    _last = me.Position;
                    return default;
                }
                if (_since % 30 == 0)
                {
                    _stuck = NVector3.Distance(_last, me.Position) < 1f && way.Length() > 1.5f ? 15 : 0;
                    _last = me.Position;
                }
                return (way.Length() < 1f ? Vector2.Zero : new Vector2(0, 1), YawTo(way), Press(_stuck-- > 0 && _stuck % 6 < 3 && me.Grounded));
            }
            case Part.Rising:
            {
                _top = MathF.Max(_top, here.Y);
                if (_since == 90)
                    _picture = "wind";
                if (me.Gliding && _since > 60 && me.Velocity.Y < 0.7f)
                {
                    _rim = RimBy(flat);
                    Go(Part.Returning);
                }
                return (Vector2.Zero, YawTo(_rim - flat), Press(!me.Gliding && (me.Grounded || me.Velocity.Y < 0f)));
            }
            case Part.Returning:
            {
                if (me.Frame == 0 && me.Grounded)
                {
                    _picture = "home";
                    Go(Part.Done);
                    return default;
                }
                if (!me.Gliding && !me.Climbing && _since > 10)
                    _problem = "the glider folded on the way home";
                // Not only to the edge, but a little way inland
                var goal = _rim * (1f - 25f / _rim.Length());
                // The wind takes people high up, so there is height to spare for a dive.
                bool high = here.Y - NVector2.Distance(goal, flat) / 4f > _session.Terrain!.HeightAt(goal.X, goal.Y) + 12f;
                return (me.Climbing || _since < 60 || high ? new Vector2(0, 1) : Vector2.Zero, YawTo(goal - flat), Buttons.None);
            }
            default:
                return default;
        }
    }

    private int _after;

    public bool Observe(double tick, NVector3 local, ushort frame) => _part == Part.Done && ++_after > 20;

    public int Report()
    {
        int corrections = _session.Corrections - _corrections;
        if (_problem == "" && (corrections > 8 || _jumped > 0.3f))
            _problem = "did not fly smoothly";
        bool ok = _problem == "";
        GD.Print($"[glide] RESULT ok={ok} {_problem} in {_step / 30} s, least stamina {_least}, wind up to {_top:0} m, corrections={corrections} largest={_jumped:0.00} m");
        return ok ? 0 : 1;
    }
}
