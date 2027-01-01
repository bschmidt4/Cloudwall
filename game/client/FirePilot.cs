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
/// Checks plants and campfires on a server whose minutes are much shorter. "camper" picks and eats something, keeps a fire
/// going through a night on a mountain, then lets it go out and freezes. "neighbor" sees the same plant go and come back,
/// then warms up at the camper's fire. "fireside" takes pictures.
/// </summary>
public sealed class FirePilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private bool _chosen;
    private int _step, _stage, _since, _fed;
    private float _yaw, _coldest, _healthy;
    private double _clock, _expected, _from;
    private DeathCause? _died;
    private bool _done;

    public FirePilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.Died += (cause, _) => _died = cause;
    }

    public string? Picture { get; private set; }

    private Vitals Me => _session.Vitals ?? new Vitals();
    private double Tick => _session.ServerTick(_clock);
    private float Time => _session.DayTimeAt(Tick) ?? -1f;
    /// <summary>Makes a campfire beside them, and tries other ways around them as long as there is no room for it.</summary>
    private void MakeFire(int waited)
    {
        if (waited % 20 == 10 && !_session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire && NVector3.Distance(o.Latest.Position, _session.Here) < 5f))
            _session.StandUp(_yaw + waited / 20 * MathF.PI / 2f, make: _session.Data.Items.First(i => i.Stands == ObjectKind.Campfire));
    }

    private RemoteObject? Fire => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Campfire);
    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private Landmark Find(string name) => _session.Terrain!.Land.Starts.Concat(_session.Terrain.Land.Places).First(p => p.Name == name);

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Fail(string problem)
    {
        _problems.Add(problem);
        _done = true;
    }

    /// <summary>The first plant of a kind around some place. Everyone finds the same one.</summary>
    private (PropId Id, Prop Prop) PlantNear(string place, PropKind kind)
    {
        var at = Find(place);
        var (tx, tz) = TerrainMap.TileOf((int)at.X, (int)at.Z);
        for (int reach = 0; reach < 6; reach++)
            for (int x = tx - reach; x <= tx + reach; x++)
                for (int z = tz - reach; z <= tz + reach; z++)
                    foreach (var p in _session.Terrain!.Flora.PlantsIn((x, z)))
                        if (p.Kind == kind)
                            return (new PropId((short)x, (short)z, p.Index), p);
        throw new InvalidOperationException($"no {kind} near {place}");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, _clock, Picture) = (_step + 1, clock, null);
        if (_step < 45 || _done)
            return default;
        if (!_chosen)
        {
            (_chosen, _since) = (true, _step - 1);
            _choice = PlantNear("Forest", PropKind.Mushroom);
        }
        if (_step - _since > 30 * 65)
            Fail($"stuck at stage {_stage}");
        else if (_role == "fireside")
            Pose(_step - _since);
        else if (_role == "neighbor")
            Visit(_step - _since);
        else
            Camp(_step - _since);
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    private (PropId Id, Prop Prop) _choice;
    private bool Standing => _session.Terrain!.Flora.Find(_choice.Id) != null;

    private void GoTo(NVector3 at, float aside)
    {
        _session.Teleport(at.X, at.Z + aside);
        _yaw = 0f;
    }

    private void Camp(int waited)
    {
        _coldest = Math.Min(_coldest, Me.Exposure);
        switch (_stage)
        {
            case 0:
                GoTo(_choice.Prop.Position, 1f);
                Next();
                break;
            // Long enough for the neighbor to see it first
            case 1 when waited > 90:
                _session.Gather(_choice.Id);
                Next();
                break;
            case 2 when _session.Pack.CountOf(Item("mushroom")) > 0:
                if (_session.Pack.CountOf(Item("mushroom")) != 2)
                    Fail("a mushroom gave the wrong number");
                Next("picked");
                break;
            case 3 when Me.Food < 93f:
                _expected = Me.Food;
                _session.Eat(0);
                Next();
                break;
            case 4 when _session.Pack.CountOf(Item("mushroom")) == 1 && Me.Food > _expected:
                Next($"ate, food {_expected} to {Me.Food}");
                _session.GiveItem(Item("stone"), 5);
                _session.GiveItem(Item("branch"), 20);
                break;
            case 5 when waited > 20:
                var top = Find("Mountains");
                _session.Teleport(top.X, top.Z);
                Next();
                break;
            case 6 when waited > 20:
                Next();
                break;
            case 7 when Fire == null:
                MakeFire(waited);
                break;
            case 7 when Fire is { Resting: true } fire:
                Next($"fire at {Time:0.00} for {fire.SecondsLeft(Tick):0}s");
                _coldest = 0f;
                break;
            // Making the fire took a while, so they start out cold, and perhaps a little hurt by it.
            case 8 when waited < 120:
                (_coldest, _healthy) = (0f, Me.Health);
                break;
            case 8:
                // The night, plus a little
                if (Time is > 0.03f and < 0.5f)
                {
                    if (Me.Health < _healthy || _coldest < -60f || _fed < 3)
                        _problems.Add($"the fire did not keep them warm: health {_healthy} to {Me.Health} coldest {_coldest} fed {_fed} times");
                    Next($"lived through the night, coldest {_coldest:0}, fed {_fed} times");
                }
                else if (Fire is not { } burning)
                    Fail("the fire is gone");
                else if (burning.SecondsLeft(Tick) < 5f && waited % 15 == 0 && Slot("branch") is >= 0 and var slot)
                {
                    _session.AddFuel(burning.Id, slot);
                    _fed++;
                }
                break;
            case 9 when Fire?.SecondsLeft(Tick) == 0f && Me.Exposure < -10f:
            {
                var v = Me;
                int seconds = 0;
                for (; !v.Dead && seconds < 1000; seconds++)
                    v.Pass(1f, _session.Weather.Feels, _session.Data.Living!);
                (_expected, _from, _died) = (seconds, _clock, null);
                Next($"out, feels {_session.Weather.Feels:0.00}");
                break;
            }
            case 10 when _died != null:
                Next($"died of {_died} after {_clock - _from:0.0}s, expected {_expected:0}s");
                if (_died != DeathCause.Cold || Math.Abs(_clock - _from - _expected) > 3)
                    _problems.Add("did not freeze as expected");
                _done = true;
                break;
        }
    }

    private int Slot(string item) => Enumerable.Range(0, _session.Pack.Slots.Count).FirstOrDefault(i => _session.Pack.KindIn(i)?.Id == item, -1);

    private void Visit(int waited)
    {
        switch (_stage)
        {
            case 0:
                GoTo(_choice.Prop.Position, 3f);
                Next();
                break;
            case 1 when Standing && waited > 20:
                Next();
                break;
            case 2 when !Standing:
                _from = _clock;
                Next("saw it picked");
                break;
            case 3 when Standing:
                double took = _clock - _from, due = _session.Data.Wild!.RegrowSeconds;
                Next($"it was back after {took:0}s");
                if (took < due - 2 || took > due + 12)
                    _problems.Add($"it should take {due} to {due + 10} seconds");
                var top = Find("Mountains");
                _session.Teleport(top.X + 1f, top.Z + 1f);
                break;
            case 4 when Fire is { } fire && waited > 60:
                if (fire.SecondsLeft(Tick) <= 0f || _session.Weather.Feels < -Vitals.Pleasant)
                    _problems.Add($"not warm at someone else's fire: {fire.SecondsLeft(Tick):0}s left, feels {_session.Weather.Feels:0.00}");
                Next($"warm at the fire at {Time:0.00}, feels {_session.Weather.Feels:0.00}");
                _done = true;
                break;
        }
    }

    /// <summary>Pictures of every plant, and of a fire at night, at dusk and by day.</summary>
    private void Pose(int waited)
    {
        PropKind[] kinds = [PropKind.Berries, PropKind.Mushroom, PropKind.Root, PropKind.Herb];
        if (_stage < kinds.Length)
        {
            if (waited == 1)
                GoTo(PlantNear(kinds[_stage] switch { PropKind.Mushroom => "Forest", PropKind.Root => "Highlands", _ => "Meadow" }, kinds[_stage]).Prop.Position, 1.8f);
            // From the side, or the character would hide it
            _yaw = 0.45f;
            if (waited == 60)
                Picture = $"plant-{kinds[_stage].ToString().ToLowerInvariant()}";
            if (waited > 62)
                Next();
            return;
        }
        (string Place, float Time)[] views = [("Meadow", 0.875f), ("Meadow", 0.755f), ("Meadow", 0.3f), ("Forest", 0.875f), ("Mountains", 0.875f)];
        int view = _stage - kinds.Length;
        if (view == views.Length)
        {
            _done = true;
            return;
        }
        _yaw = waited < 200 ? 0f : 0.6f;
        if (waited == 1)
        {
            var place = Find(views[view].Place);
            if (view is 0 or > 2)
                _session.Teleport(place.X + 6f, place.Z);
            _session.GiveItem(Item("stone"), 5);
            _session.GiveItem(Item("branch"), 4);
            _session.SkipTime((views[view].Time - Time + 1f) % 1f);
        }
        if (waited is > 25 and < 200 && (view == 0 || view > 2))
            MakeFire(waited);
        if (waited == 240)
            Picture = $"fire-{view}-{views[view].Place.ToLowerInvariant()}";
        if (waited > 243)
            Next();
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[fire] {_role} PROBLEM: {p}");
        GD.Print($"[fire] RESULT role={_role} problems={_problems.Count} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
