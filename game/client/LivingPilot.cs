using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks days and needs, on a server whose minutes are much shorter. "drinker" gets thirsty, drinks from a lake and
/// leaves. When it comes back "again" after the server was killed, it must be as thirsty as before, and die of thirst when
/// expected. "climber" freezes on a mountain. "stargazer" takes pictures at different times of the day.
/// </summary>
public sealed class LivingPilot : IPilot
{
    private static readonly (string Name, float Time)[] Hours =
        [("sunrise", 0.02f), ("morning", 0.2f), ("noon", 0.375f), ("sunset", 0.72f), ("dusk", 0.755f), ("midnight", 0.875f), ("before-dawn", 0.985f)];
    private static readonly string[] Views = ["Lake 1", "Mountains", "Canyon", "edge"];

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly bool _again;
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since;
    private float _yaw, _lowest;
    private double _clock, _expected, _from;
    private NVector3 _stood;
    private DeathCause? _died;
    private bool _done;

    public LivingPilot(ClientSession session, string role, bool again)
    {
        (_session, _role, _again) = (session, role, again);
        session.Died += (cause, _) => _died = cause;
    }

    public string? Picture { get; private set; }

    private Vitals Me => _session.Vitals ?? new Vitals();
    private float Time => _session.DayTimeAt(_session.ServerTick(_clock)) ?? -1f;

    private void Next(string note)
    {
        _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Fail(string problem)
    {
        _problems.Add(problem);
        _done = true;
    }

    /// <summary>How long someone lives if nothing changes.</summary>
    private double SecondsLeft()
    {
        var v = Me;
        int seconds = 0;
        for (; !v.Dead && seconds < 1000; seconds++)
            v.Pass(1f, _session.Weather.Feels, _session.Data.Living!);
        return seconds;
    }

    private Landmark Find(string name) => _session.Terrain!.Land.Starts.Concat(_session.Terrain.Land.Places).First(p => p.Name == name);

    private void GoToShore()
    {
        var land = _session.Terrain!.Land;
        var lake = Find("Lake 1");
        // Outward from the middle until the water ends
        for (float r = 0; r < 400; r += 0.5f)
            if (float.IsNaN(land.WaterAt(lake.X + r, lake.Z, out _)) || land.WaterAt(lake.X + r, lake.Z, out _) < land.SurfaceAt(lake.X + r, lake.Z) + 0.05f)
            {
                _session.Teleport(lake.X + r + 0.8f, lake.Z);
                return;
            }
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, _clock, Picture) = (_step + 1, clock, null);
        if (_step < 45 || _done)
            return default;
        if (_session.Vitals == null || Time < 0f)
            Fail("was told nothing about health or the time");
        else if (_step - _since > 30 * 45)
            Fail($"stuck at stage {_stage}");
        else if (_role == "stargazer")
            Gaze(_step - _since);
        else if (_role == "climber")
            Climb();
        else if (_again)
            Return();
        else
            Drink(_step - _since);
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    private void Drink(int waited)
    {
        switch (_stage)
        {
            case 0:
                GoToShore();
                Next("at the lake");
                break;
            case 1 when Me.Water < 60f:
                if (Drinking.WaterNear(_session.Terrain!, _session.Predicted, null) == null)
                    Fail("there is no water at the lake");
                _lowest = Me.Water;
                _session.Drink();
                // The second comes too soon, and must do nothing.
                _session.Drink();
                Next($"thirsty at {_lowest}, feels {_session.Weather.Feels:0.00}{(_session.Weather.Wet ? " wet" : "")} in the {_session.Terrain!.Land.BiomeAt((int)_session.Predicted.Position.X, (int)_session.Predicted.Position.Z)}");
                break;
            // A lost message takes a while to arrive after all.
            case 2 when Me.Water > _lowest || waited > 90:
                float gained = Me.Water - _lowest;
                if (gained < _session.Data.Living!.DrinkGives - 6 || gained > _session.Data.Living.DrinkGives)
                    Fail($"drinking gave {gained}");
                Next($"drank to {Me.Water}");
                break;
            case 3 when Me.Water < 50f:
                // Long enough after for the server to have saved it.
                Next($"left with food {Me.Food} water {Me.Water}");
                _done = true;
                break;
        }
    }

    private void Return()
    {
        if (_stage == 0)
        {
            if (Me.Water is < 30f or > 52f || Me.Food is < 60f or > 95f)
                Fail($"came back with food {Me.Food} water {Me.Water}");
            _stood = _session.Predicted.Position;
            Expect($"came back with food {Me.Food} water {Me.Water}");
        }
        else if (_died != null)
            CheckDeath(DeathCause.Thirst);
        // The shore slopes. Whoever stands still must not slide into the lake.
        else if (NVector3.Distance(_stood, _session.Predicted.Position) > 0.02f)
            Fail($"slid from {_stood} to {_session.Predicted.Position}");
    }

    private void Expect(string note)
    {
        (_expected, _from) = (SecondsLeft(), _clock);
        Next(note);
    }

    private void CheckDeath(DeathCause cause)
    {
        double took = _clock - _from;
        Next($"died of {_died} after {took:0.0}s, expected {_expected:0}s");
        if (_died != cause || Math.Abs(took - _expected) > 3)
            _problems.Add("did not die as expected");
        if (Me is not { Health: > 95f, Food: > 90f, Water: > 90f })
            _problems.Add($"started again with health {Me.Health} food {Me.Food} water {Me.Water}");
        _done = true;
    }

    private void Climb()
    {
        if (_stage == 0)
        {
            var top = Find("Mountains");
            _session.Teleport(top.X, top.Z);
            Next($"started at {Time:0.000}");
        }
        else if (_stage == 1 && Me.Exposure < -10f)
            Expect($"feels {_session.Weather.Feels:0.00}");
        else if (_died != null)
            CheckDeath(DeathCause.Cold);
    }

    private void Gaze(int waited)
    {
        int view = _stage / Hours.Length, hour = _stage % Hours.Length;
        if (view == Views.Length)
        {
            _done = true;
            return;
        }
        if (waited == 1)
        {
            var land = _session.Terrain!.Land;
            if (Views[view] == "edge")
            {
                (float sin, float cos) = MathF.SinCos(MathF.PI);
                float r = land.EdgeRadius(cos, sin) - 14f;
                _session.Teleport(cos * r, sin * r);
                _yaw = MathF.PI / 2f;
            }
            else if (Find(Views[view]) is var place)
            {
                if (hour == 0 && Views[view] == "Lake 1")
                    GoToShore();
                else if (hour == 0)
                    _session.Teleport(place.X, place.Z);
                _yaw = MathF.PI / 2f;
            }
            _session.SkipTime((Hours[hour].Time - Time + 1f) % 1f);
        }
        if (waited == (hour == 0 ? 75 : 25))
            Picture = $"{Views[view].Split(' ')[0].ToLowerInvariant()}-{hour + 1}-{Hours[hour].Name}";
        if (waited > (hour == 0 ? 80 : 30))
            (_stage, _since) = (_stage + 1, _step);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[living] {_role} PROBLEM: {p}");
        // What everyone must agree on, however late they joined: the time of day at the server's first tick.
        double start = Time - _session.ServerTick(_clock) / 30.0 / (_session.Data.Living?.DayMinutes * 60.0 ?? 1);
        GD.Print($"[living] RESULT role={_role} problems={_problems.Count} start={(start % 1 + 1) % 1:0.0000} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
