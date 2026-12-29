using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>"thrower" forms snowballs and throws them at "target", who checks that they are hit, that they aren't hurt, and that nothing jumps.</summary>
public sealed class SnowPilot(ClientSession session, string role, SnowField snow, ICollisionWorld solid, Func<CharacterView?> other) : IPilot
{
    private const double Settles = 9;
    private const float Apart = 6f;
    private readonly List<string> _problems = [];
    private NVector3 _at;
    private double _start = -1, _clock, _acted = -10;
    private int _formed, _thrown, _shot, _most, _seen;
    private float _fastest;
    private bool _searched;
    private readonly HashSet<uint> _balls = [];
    private (Vector3 Left, Vector3 Right, Vector3 Head, double When)? _was;

    public string? Picture { get; private set; }
    private bool Throws => role == "thrower";
    private int Balls => session.Data.Snowball is { } kind ? session.Pack.CountOf(kind.Index) : 0;
    private double Since => _start < 0 ? -1 : _clock - _start - Settles;
    private bool _forming;
    public float? Pitch => !Throws ? -0.1f : _forming || Since < 1 ? -0.9f : 0.03f;

    /// <summary>Fairly level snow with nothing on it. Both find the same place.</summary>
    private bool Find()
    {
        if (_searched)
            return _at != default;
        if (session.Terrain is not { } map)
            return false;
        _searched = true;
        float flattest = 1.6f;
        const int size = 5000, apart = 48;
        for (int x = -size; x <= size; x += apart)
            for (int z = -size; z <= size; z += apart)
            {
                float height = map.StandingHeightAt(x, z), there = map.StandingHeightAt(x, z + Apart), between = map.StandingHeightAt(x, z + Apart / 2f);
                if (!(height is > 90f and < 160f) || !(there > 90f) || map.Land.BiomeAt(x, z) != Shared.World.Biome.Mountains || map.Land.BiomeAt(x, z + (int)Apart) != Shared.World.Biome.Mountains || map.Flora.StandingNear(x, z + 3f, 9f).Any())
                    continue;
                float uneven = MathF.Abs(there - height) + MathF.Abs(between - (height + there) / 2f) * 3f;
                if (uneven < flattest)
                    (flattest, _at) = (uneven, new NVector3(x, height, z));
            }
        GD.Print(FormattableString.Invariant($"[snow] {role}: {_at}, uneven {flattest:0.00}"));
        if (_at == default)
            _problems.Add("there is no snow");
        return _at != default;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (!Find())
            return default;
        if (_start < 0)
        {
            _start = clock;
            session.Teleport(_at.X, _at.Z + (Throws ? 0f : Apart));
        }
        // Along +Z, and the other way
        float yaw = Throws ? MathF.PI : 0f;
        // Balls start beside the head.
        if (Throws && !_forming && session.Entities.Values.FirstOrDefault()?.Sample(session.ViewTick(clock)) is { } them && them.Position - ArrowFlight.Shoulder(session.Here, yaw) is var to)
            yaw = MathF.Atan2(-to.X, -to.Z);
        if (!Throws || Since < 1.5)
            return (Vector2.Zero, yaw, Buttons.None);
        if (Balls == 0 && _formed < 6)
            _forming = true;
        else if (Balls >= 6 && clock - _acted > 1.6)
            _forming = false;
        if (_forming)
        {
            if (Balls < 6 && clock - _acted > 1.4 && snow.Act())
                (_acted, _formed) = (clock, _formed + 1);
            return (Vector2.Zero, yaw, Buttons.None);
        }
        bool throws = Balls > 0 && clock - _acted > 1.1;
        if (throws)
            (_acted, _thrown) = (clock, _thrown + 1);
        return (Vector2.Zero, yaw, throws ? Buttons.Attack : Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        Picture = null;
        if (_start < 0)
            return _searched && _at == default;
        _most = Math.Max(_most, Balls);
        foreach (var ball in session.Arrows.Where(a => a.Look == ShotLook.Snow))
            _balls.Add(ball.Id);
        if (!Throws && other() is { } view)
        {
            Close(view);
            var (left, right, head) = view.Ends;
            if (_was is { } was && _clock - was.When is > 0.004 and < 0.1 and var passed && Since is > 0.5 and < 22)
                if (new[] { left - was.Left, right - was.Right, head - was.Head }.Max(d => d.Length()) / (float)passed is var fast && fast > _fastest)
                {
                    _fastest = fast;
                    if (fast > 13f)
                        GD.Print(FormattableString.Invariant($"[snow] {fast:0.0} m/s at {Since:0.00}"));
                }
            _was = _was is { } last && _clock <= last.When ? _was : (left, right, head, _clock);
            double[] moments = [1.75, 1.9, 2.05, 2.2, 2.4, 2.6, 7.0, 7.15, 7.3, 8.4, 9.6, 11, 13];
            if (_shot < moments.Length && Since > moments[_shot])
                (Picture, _was) = ($"snow-{++_shot}", null);
        }
        _seen = snow.Hits;
        return Since > 24;
    }

    private Camera3D? _camera;

    /// <summary>From the side, so that both can be seen.</summary>
    private void Close(CharacterView view)
    {
        if (_camera == null)
        {
            _camera = new Camera3D { Fov = 45f, Near = 0.05f, Far = 2000f };
            view.GetParent().AddChild(_camera);
            _camera.MakeCurrent();
        }
        var middle = new Vector3(_at.X, view.GlobalPosition.Y + 0.9f, _at.Z);
        // First whoever forms them, then whoever is hit
        _camera.GlobalPosition = Since < 6.8 ? middle + new Vector3(2.4f, 0.6f, 1.6f) : middle + new Vector3(3.6f, 0.9f, Apart * 0.4f);
        _camera.LookAt(Since < 6.8 ? middle - new Vector3(0f, 0.2f, 0f) : middle + new Vector3(0f, 0f, Apart * 0.75f));
    }

    public int Report()
    {
        GD.Print(FormattableString.Invariant($"[snow] {role}: formed {_formed} times, at most {_most}, threw {_thrown}, saw {_balls.Count} fly and {_seen} hit, hands and head at most {_fastest:0.0} m/s, health {session.Vitals?.Health:0}"));
        if (Throws && (_most != 6 || _thrown < 6))
            _problems.Add("they can't make or throw them");
        if (_balls.Count < 6 || _seen < _balls.Count * 0.7f)
            _problems.Add("most of them miss");
        if (session.Vitals is { Health: < 99f })
            _problems.Add("it hurts");
        if (_fastest > 13f)
            _problems.Add("something jumps");
        if (_at != default && !solid.OnSnow(session.Here))
            _problems.Add("this isn't snow");
        foreach (string problem in _problems.Distinct())
            GD.Print("PROBLEM: " + problem);
        GD.Print($"[snow] {role}: {(_problems.Count == 0 ? "PASS" : "FAIL")}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
