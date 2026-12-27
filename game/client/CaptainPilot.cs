using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "captain": takes the helm of a ship that hangs in the air, flies it ahead, round a curve, up and down, and stops it again.
/// "sailmate": walks up and down on deck meanwhile, and tries to take the helm away. Both say how often they were corrected.
/// </summary>
public sealed class CaptainPilot(ClientSession session, string role, ShipField drawn, Func<string> prompt) : IPilot
{
    private const int Second = SimConfig.TickRate;
    private readonly List<string> _problems = [];
    private int _step, _aboard, _at, _part, _corrections;
    private float _largest, _yaw, _high, _fastest;
    private bool _done, _refused, _forth;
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
        _ship ??= session.Frames.Ships.FirstOrDefault();
        if (_ship is not { Hull: { } hull } ship)
            return Fail("knows of no ship");
        var at = ship.PlacedAt(tick, session.Frames);
        ref readonly var me = ref session.Predicted;
        if (me.Frame != ship.Id)
        {
            if (_aboard > 0)
                return Fail($"fell off after {_aboard / Second} s, in part {_part}");
            // Not onto a balloon
            var beside = at.ToWorld(new NVector3(role == "captain" ? 0f : 1.2f, 0f, 3.2f));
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
        if (role == "captain" && _aboard % 240 == 0)
            Picture = $"captain-{_aboard / 240}";
        return role == "captain" ? Steer(at, hull) : Walk(at, hull);
    }

    private (Vector2, float, Buttons) Steer(in Placed at, BuildingMap hull)
    {
        ref readonly var me = ref session.Predicted;
        var state = session.StateOf(me.Frame);
        float ahead = -at.In(at.Speed).Z, view = at.FacingOut(0f);
        int since = _step - _at;
        _fastest = Mathf.Max(_fastest, ahead);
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
                _high = at.Middle.Y;
                return Next();
            case 5: // Up, and to the left
                if (since < 5 * Second)
                    return Hold(x: -1f, buttons: Buttons.Jump);
                if (since < 8 * Second)
                    return Hold();
                Check(at.Middle.Y > _high + 3f, "did not climb");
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
        GD.Print(FormattableString.Invariant($"[{role}] RESULT problems={_problems.Count} corrections={session.Corrections - _corrections} largest={_largest:0.000} late={session.LargestShipJump:0.000} drawn={drawn.LargestJump:0.000} fastest={_fastest:0.0}"));
        return _problems.Count == 0 ? 0 : 1;
    }
}
