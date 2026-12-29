using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "captain": takes the helm of a ship that hangs in the air, flies it ahead, round a curve, up and down, and stops it again.
/// "docker": flies one against the side of an island, which must stop it, ties it up there, drifts along, and flies off again.
/// "sailmate": walks up and down on deck meanwhile, and tries to take the helm away. Both say how often they were corrected.
/// </summary>
public sealed class CaptainPilot(ClientSession session, string role, ShipField drawn, Func<string> prompt, Rocking rocking) : IPilot
{
    private const int Second = SimConfig.TickRate;
    private readonly List<string> _problems = [];
    private int _step, _aboard, _at, _part, _corrections;
    private float _largest, _yaw, _high, _fastest;
    private bool _done, _refused, _forth;
    /// <summary>How far the ship leaned at most, each way.</summary>
    private float _right, _left, _bow;
    private ShipFrame? _ship;

    public string? Picture { get; private set; }

    private (Vector2 Move, float Yaw, Buttons Buttons) Next()
    {
        (_part, _at) = (_part + 1, _step);
        return default;
    }

    private void Check(bool good, string problem)
    {
        if (!good)
            _problems.Add(problem);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, Picture) = (_step + 1, null);
        if (_step < 30 || _done)
            return default;
        double tick = session.FrameTick(clock);
        _ship ??= session.Frames.Ships.FirstOrDefault(s => role != "docker" || s.Hull?.Buildings.Values.Any(b => b.Pieces.Any(p => p.Shape == PieceShape.Helm)) == true);
        // Ships further away than islands are not heard of.
        if (_ship == null && role == "docker" && _step < 40 * Second)
        {
            if (_step % 30 == 0 && session.Frames.All.Where(f => f.Radius <= IslandShape.FarFrom).MinBy(f => f.Id)?.PositionAt(tick) is { } goal)
                session.Teleport(goal.X, goal.Z);
            return default;
        }
        if (_ship is not { Hull: { } hull } ship)
            return Fail("knows of no ship");
        var at = ship.PlacedAt(tick, session.Frames);
        ref readonly var me = ref session.Predicted;
        if (me.Frame != ship.Id)
        {
            if (_aboard > 0)
                return Fail($"fell off after {_aboard / Second} s, in part {_part}, now on {me.Frame} at {at.ToLocal(session.Here)} from the ship, which goes at {at.Speed} {at.Spin}, {me.Burden}, {me.Flags}, down {me.Down}, health {session.Vitals?.Health}");
            // Not onto a balloon
            var beside = at.ToWorld(new NVector3(role == "sailmate" ? 1.2f : 0f, 0f, 3.2f));
            if (_step % 30 == 0)
                session.Teleport(beside.X, beside.Z);
            return _step > 40 * Second ? Fail("never got aboard") : default;
        }
        if (++_aboard < 45)
            return default;
        if (_aboard == 45)
        {
            session.BuildRefused += p => _refused |= p == BuildProblem.HelmTaken;
            (_corrections, drawn.LargestJump) = (session.Corrections, 0f);
            return Next();
        }
        if (session.Corrections > _corrections)
            _largest = Mathf.Max(_largest, session.VisualOffset.Length());
        if (role != "sailmate" && _aboard % 240 == 0)
            Picture = $"{role}-{_aboard / 240}";
        return role == "captain" ? Steer(at, hull) : role == "docker" ? Dock(at, hull, tick) : Walk(at, hull);
    }

    private MovingFrame? _island;
    private NVector3 _beside;

    private (Vector2, float, Buttons) Dock(in Placed at, BuildingMap hull, double tick)
    {
        ref readonly var me = ref session.Predicted;
        var state = session.StateOf(me.Frame);
        var middle = at.Middle;
        _island ??= session.Frames.All.MinBy(f => NVector3.Distance(f.PositionAt(tick), middle));
        if (_island is not { } island)
            return Fail("knows of no island");
        float ahead = -at.In(at.Speed).Z, view = at.FacingOut(0f);
        NVector3 off = at.Middle - island.PositionAt(tick);
        int since = _step - _at;
        (Vector2, float, Buttons) Hold(float y = 0f) => (new Vector2(0f, y), view, Buttons.None);
        switch (_part)
        {
            case 1:
                if (since == 1)
                    session.UsePiece(hull.Buildings.Values.Single().Pieces.First(p => p.Shape == PieceShape.Helm).Id);
                return me.Burden == Burden.Helm ? Next() : since > 3 * Second ? Fail("did not get to the helm") : Hold();
            case 2: // Against the island
                _fastest = Mathf.Max(_fastest, ahead);
                if (since < 25 * Second)
                    return Hold(y: since < 3 * Second ? 1f : 0f);
                Check(_fastest > 4f, $"only got to {_fastest:0.0} m/s");
                Check(state.Throttle == 100 && (at.Speed - island.VelocityAt(tick)).Length() < 2.5f, $"was not stopped: {state}, {at.Speed}");
                Check((off with { Y = 0f }).Length() > island.Radius * 0.5f, $"got into the island, {off} from its middle");
                Check(state.Shore, "can't be tied up");
                Check(prompt().Contains("X: tie up"), $"the prompt was '{prompt()}'");
                session.TieShip();
                return Next();
            case 3:
                if (since == 3 * Second)
                    _beside = off;
                if (since < 13 * Second)
                    return Hold();
                Check(state is { Tied: true, Throttle: 0 }, $"is not tied up: {state}");
                Check(NVector3.Distance(off, _beside) < 0.01f, $"moved {NVector3.Distance(off, _beside):0.000} m beside the island");
                Check(island.VelocityAt(tick).Length() > 0.1f, "the island does not drift");
                return Next();
            case 4: // Backwards
                if (since < 12 * Second)
                    return Hold(y: -1f);
                Check(state is { Tied: false, Throttle: < 0 }, $"does not fly off: {state}");
                Check(NVector3.Distance(off, _beside) > 10f, "is still beside the island");
                _done = true;
                return default;
        }
        return default;
    }

    private (Vector2, float, Buttons) Steer(in Placed at, BuildingMap hull)
    {
        ref readonly var me = ref session.Predicted;
        var state = session.StateOf(me.Frame);
        float ahead = -at.In(at.Speed).Z, view = at.FacingOut(0f);
        int since = _step - _at;
        _fastest = Mathf.Max(_fastest, ahead);
        var bank = rocking.Banked(me.Frame);
        (_right, _left, _bow) = (Mathf.Max(_right, bank.X), Mathf.Max(_left, -bank.X), Mathf.Max(_bow, bank.Y));
        (Vector2, float, Buttons) Hold(float x = 0f, float y = 0f, Buttons buttons = Buttons.None) => (new Vector2(x, y), view, buttons);
        switch (_part)
        {
            case 1:
                if (since < Second)
                    return Hold();
                Check(state is { Tied: true, Throttle: 0 } && ahead == 0f, $"the ship did not hang still: {state}");
                session.UsePiece(hull.Buildings.Values.Single().Pieces.First(p => p.Shape == PieceShape.Helm).Id);
                return Next();
            case 2:
                if (me.Burden != Burden.Helm)
                    return since > 3 * Second ? Fail("did not get to the helm") : Hold();
                if (since < 2 * Second)
                    return Hold();
                Check(prompt().Contains("let go of the helm"), $"the prompt was '{prompt()}'");
                return Next();
            case 3: // Full ahead
                if (since < 4 * Second)
                    return Hold(y: 1f);
                Check(state is { Throttle: 100, Burning: 1, Tied: false, Steered: true }, $"not full ahead: {state}");
                return since > 11 * Second ? Next() : Hold();
            case 4: // Round to the right
                _yaw = since == 1 ? at.Yaw : _yaw;
                if (since < 6 * Second)
                    return Hold(x: 1f);
                Check(Mathf.Wrap(at.Yaw - _yaw, -Mathf.Pi, Mathf.Pi) < -0.5f, "did not turn right");
                Check(state.Rudder == ShipWheel.Most, $"the wheel did not stay to the right: {state}");
                Check(_right > 1f && _left < 0.3f, $"leaned {_right:0.0} degrees into the turn and {_left:0.0} out of it");
                _high = at.Middle.Y;
                return Next();
            case 5: // Up, and to the left. The wheel stops in the middle once on its way.
                if (since < 3 * Second / 2)
                    return Hold(x: -1f, buttons: Buttons.Jump);
                if (since < 2 * Second)
                    return Hold(buttons: Buttons.Jump);
                if (since < 4 * Second)
                    return Hold(x: -1f, buttons: Buttons.Jump);
                if (since < 5 * Second)
                    return Hold(x: 1f, buttons: Buttons.Jump);
                Check(state.Rudder <= 0, $"the wheel did not stop in the middle: {state}");
                if (since < 8 * Second)
                    return Hold();
                Check(at.Middle.Y > _high + 3f, "did not climb");
                Check(_left > 1f, $"leaned only {_left:0.0} degrees into the turn to the left");
                Check(Mathf.Abs(at.Speed.Y) < 0.05f, $"still rises by {at.Speed.Y:0.00} m/s");
                _high = at.Middle.Y;
                return Next();
            case 6: // Down
                if (since < 4 * Second)
                    return Hold(buttons: Buttons.Drop);
                Check(at.Middle.Y < _high - 3f, "did not get down");
                return Next();
            case 7: // The throttle stops in the middle.
                if (since < 5 * Second)
                    return Hold(y: -1f);
                if (since < 12 * Second)
                    return Hold();
                Check(state.Throttle == 0 && Mathf.Abs(ahead) < 0.05f, $"did not stop: {state}, still {ahead:0.00} m/s");
                session.PutDown();
                return Next();
            case 8:
                if (since < 2 * Second)
                    return Hold();
                Check(me.Burden == Burden.None, "still at the helm");
                Check(_fastest > 5f, $"flew no faster than {_fastest:0.0} m/s");
                _done = true;
                return default;
        }
        return default;
    }

    private (Vector2, float, Buttons) Walk(in Placed at, BuildingMap hull)
    {
        ref readonly var me = ref session.Predicted;
        if (_aboard == 15 * Second)
        {
            session.UsePiece(hull.Buildings.Values.Single().Pieces.First(p => p.Shape == PieceShape.Helm).Id);
            _forth = false;
        }
        Check(me.Burden != Burden.Helm, "got to a helm that was taken");
        // The captain stops after about 43 s.
        if (_aboard > 48 * Second)
        {
            Check(_refused, "was not told that someone else steers");
            _done = true;
            return default;
        }
        // Nearer to the helm while asking for it
        var to = _aboard is > 11 * Second and < 16 * Second ? new NVector3(1.3f, 0f, 2.6f) : _forth ? new NVector3(3f, 0f, 3.4f) : new NVector3(3f, 0f, -0.8f);
        var way = (to - me.Position) with { Y = 0f };
        if (way.Length() < 0.3f)
        {
            _forth = !_forth;
            return default;
        }
        return (new Vector2(0f, 1f), at.FacingOut(MathF.Atan2(-way.X, -way.Z)), Buttons.None);
    }

    private (Vector2, float, Buttons) Fail(string problem)
    {
        _problems.Add(problem);
        _done = true;
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems.Distinct())
            GD.Print($"[{role}] PROBLEM: {p}");
        GD.Print(FormattableString.Invariant($"[{role}] RESULT problems={_problems.Count} corrections={session.Corrections - _corrections} largest={_largest:0.000} late={session.LargestShipJump:0.000} drawn={drawn.LargestJump:0.000} fastest={_fastest:0.0} leaned={_right:0.0}/{_left:0.0} bow={_bow:0.0}"));
        return _problems.Count == 0 ? 0 : 1;
    }
}
