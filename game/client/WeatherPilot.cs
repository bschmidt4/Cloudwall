using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks the weather with a house that has no door. "sheltered" walks inside, then "rained", who stands outside, makes it
/// rain. Both must see it begin at the same moment, but only the one outside gets wet, until the other comes out too.
/// </summary>
public sealed class WeatherPilot(ClientSession session, string role) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since;
    private double _clock;
    private uint _began;
    private bool _done;

    public string? Picture { get; private set; }

    private double Tick => session.ServerTick(_clock);
    private Biome Region => session.Terrain!.Land.BiomeAt((int)MathF.Floor(session.Predicted.Position.X), (int)MathF.Floor(session.Predicted.Position.Z));
    private SkyState Now => session.SkyOver(Region, Tick);
    private Building? House => session.Builds?.Buildings.Values.FirstOrDefault(b => b.Pieces.Any(p => p.Shape == PieceShape.Doorway));
    /// <summary>In the middle of the doorway, so many meters inside it. Below 0 is outside.</summary>
    private NVector3 AtDoor(float inside) => House!.ToWorld(new NVector3(PieceForm.Grid / 2f, 0f, -PieceForm.Grid + inside));
    private float Inside(NVector3 at) => at.Z - AtDoor(0f).Z;

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, _clock, Picture) = (_step + 1, clock, null);
        if (_step < 60 || _done)
            return default;
        int waited = _step - _since;
        if (waited > 30 * 40)
        {
            _problems.Add($"stuck at stage {_stage}, {(House == null ? "without a house" : $"{Inside(session.Predicted.Position):0.0} m inside")}");
            _done = true;
            return default;
        }
        // The last stages are far away from it.
        if (House == null && _stage < 6)
            return default;
        return role == "sheltered" ? Shelter(waited) : Stand(waited);
    }

    /// <summary>When it began to rain, as the server had it.</summary>
    private bool Began()
    {
        if (session.SkyTurning(Region) is not { To: SkyKind.Rain } sky)
            return false;
        _began = sky.Since;
        return true;
    }

    private (Vector2, float, Buttons) Stand(int waited)
    {
        switch (_stage)
        {
            case 0:
                var at = AtDoor(-9f);
                session.Teleport(at.X + 5f, at.Z);
                Next();
                break;
            case 1 when waited > 60 && session.Entities.Values.Any(e => e.Sample(session.ViewTick(_clock)) is var pose && Inside(pose.Position) > 1f):
                Expect(Now == default && !session.Weather.Wet, $"it is {Now} before the rain");
                Expect(session.Terrain!.Flora.CrownOver(session.Predicted.Position) == null, "a tree is in the way");
                session.ChangeSky(SkyKind.Rain);
                Next();
                break;
            case 2 when Began():
                Next();
                break;
            case 3 when session.Weather.Wet:
                Expect(Now.Falling >= SkyState.Wets, $"wet already at {Now}");
                Next($"wet after {(Tick - _began) / 30:0.0} s");
                break;
            case 4 when waited > 30 * 12:
                Expect(session.Weather.Feels < -0.4f, $"rain only feels like {session.Weather.Feels:0.00}");
                Picture = "rain";
                session.ChangeSky(SkyKind.Storm);
                Next($"rain feels {session.Weather.Feels:0.00}");
                break;
            case 5 when waited > 30 * 25:
                Expect(session.Weather.Feels < -0.8f, $"a storm only feels like {session.Weather.Feels:0.00}");
                Picture = "storm";
                Next($"storm feels {session.Weather.Feels:0.00}");
                break;
            case 6 when waited == 5:
                var top = session.Terrain!.Land.Starts.Concat(session.Terrain.Land.Places).First(p => p.Name == "Mountains");
                session.Teleport(top.X, top.Z);
                break;
            case 6 when waited == 60:
                Expect(Now == default, "the mountains share the weather of the meadow");
                session.ChangeSky(SkyKind.Storm);
                break;
            case 6 when waited > 60 + 30 * 22:
                Picture = "snow";
                Expect(Now.Falling > 0.9f, "it doesn't snow in the mountains");
                Next();
                break;
            case 7 when waited > 5:
                _done = true;
                break;
        }
        return (Vector2.Zero, _stage >= 6 ? 0.8f : MathF.PI + 0.5f, Buttons.None);
    }

    private (Vector2, float, Buttons) Shelter(int waited)
    {
        // Looking out of the door, and walking backward through it
        var still = (Vector2.Zero, 0f, Buttons.None);
        float inside = Inside(session.Predicted.Position);
        switch (_stage)
        {
            case 0:
                var at = AtDoor(-4.5f);
                session.Teleport(at.X, at.Z);
                Next();
                return still;
            case 1 when waited > 45:
                if (inside < 1.6f)
                    return (new Vector2(0, -0.6f), 0f, Buttons.None);
                Next();
                return still;
            case 2 when Began():
                Next();
                return still;
            case 3:
                Expect(!session.Weather.Wet, "wet inside the house");
                if (waited == 30 * 14)
                    Picture = "inside";
                // Long enough for the other one to be wet, before the storm.
                if (waited > 30 * 15 || _problems.Count > 0)
                    Next($"dry inside at {Now.Falling:0.00}, feels {session.Weather.Feels:0.00}");
                return still;
            case 4:
                if (inside > -3f)
                    return (new Vector2(0, 0.8f), 0f, Buttons.None);
                Next();
                return still;
            case 5 when session.Weather.Wet:
                Next($"wet {waited / 30f:0.0} s after coming out");
                _done = true;
                return still;
        }
        return still;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[weather] {role} PROBLEM: {p}");
        GD.Print($"[weather] RESULT role={role} problems={_problems.Count} began={_began} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
