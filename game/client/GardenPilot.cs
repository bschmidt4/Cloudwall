using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks farming and fishing. "gardener" plants a bed of roots and then fishes in a lake. "friend" must see both.
/// "harvester" is the gardener again after a restart, waits until the roots are ripe and harvests them.
/// </summary>
public sealed class GardenPilot(ClientSession session, string role) : IPilot
{
    private const int Plants = 6, Fish = 2;

    private readonly List<string> _problems = [], _notes = [];
    private readonly List<string> _caught = [];
    private int _step, _stage, _since, _bite;
    private NVector3 _bed, _shore;
    private bool _done, _shot;

    public string? Picture { get; private set; }
    /// <summary>How far to look up or down.</summary>
    public float? Pitch { get; private set; } = -0.25f;

    /// <summary>How many crops can be seen.</summary>
    public int Drawn { private get; set; }

    private int Count(string id) => session.Pack.CountOf(session.Data.Find(id)!.Index);
    private int Slot(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(id)!.Index);
    private (int X, int Z) Cell(int i) => ((int)_bed.X + i % 3, (int)_bed.Z + i / 3);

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

    /// <summary>The corner of a few square meters of good soil where people may plant, the same for everyone.</summary>
    private NVector3 FindBed()
    {
        var map = new TerrainMap(session.Terrain!.Land);
        var start = map.Land.Starts[0];
        var root = session.Data.Farming!.Of(session.Data.Find("root"))!;
        var none = new CropMap();
        float clear = session.Data.Building.StartClear + 15f;
        for (int ring = 80; ring < 500; ring += 5)
            for (int i = 0; i < 24; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 24f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 24f));
                if (map.Land.Starts.All(s => new NVector2(s.X - x, s.Z - z).Length() > clear)
                    && Enumerable.Range(0, 30).All(n => none.Check(map, root, x + n % 5 - 1, z + n / 5 - 1) == BuildProblem.None))
                    return new NVector3(x, map.HeightAt(x, z), z);
            }
        throw new InvalidOperationException("There is no place for a garden.");
    }

    /// <summary>Dry ground beside a lake, which is in the direction of -X.</summary>
    private NVector3 FindShore()
    {
        var land = session.Terrain!.Land;
        var lake = land.Places.First(p => p.Name == "Lake 1");
        float x = lake.X;
        while (land.WaterAt(x, lake.Z, out _) > land.SurfaceAt(x, lake.Z) + 0.05f)
            x += 0.5f;
        return new NVector3(x + 0.8f, 0, lake.Z);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _done)
            return default;
        if (_step == 45)
            (_bed, _shore) = (FindBed(), FindShore());
        int waited = _step - _since;
        if (waited > 30 * 40)
        {
            _problems.Add($"stuck at stage {_stage}, with {session.Crops!.All.Count} crops and line {session.Line.State}");
            _done = true;
            return default;
        }
        if (role == "friend")
            Watch(waited);
        else if (role == "harvester")
            Harvest(waited, clock);
        else
            return (Vector2.Zero, Garden(waited), Buttons.None);
        return default;
    }

    private float Garden(int waited)
    {
        switch (_stage)
        {
            case 0:
                session.GiveItem(session.Data.Find("root")!.Index, Plants + 2);
                session.GiveItem(session.Data.Find("fishing_rod")!.Index, 1);
                session.Teleport(_bed.X + 1.5f, _bed.Z + 3.5f);
                Next();
                break;
            case 1 when waited > 30 && Slot("root") >= 0 && Slot("fishing_rod") >= 0:
                session.Hold(Slot("root"));
                Next();
                break;
            case 2:
                Pitch = -0.7f;
                if (waited % 10 == 5 && waited / 10 < Plants)
                    session.Plant(Slot("root"), Cell(waited / 10).X, Cell(waited / 10).Z);
                // Two that arrive at once count as one. Anyone would try again wherever nothing came up.
                else if (waited > 10 * Plants && waited % 30 == 5 && Enumerable.Range(0, Plants).Select(Cell).Where(c => !session.Crops!.All.ContainsKey(c)).ToList() is [var left, ..])
                    session.Plant(Slot("root"), left.X, left.Z);
                if (waited > 10 * Plants && session.Crops!.All.Count == Plants)
                {
                    Expect(Count("root") == 2, $"has {Count("root")} roots left instead of 2");
                    Picture = "planted";
                    Next("planted");
                }
                break;
            case 3 when waited > 60:
                Expect(Drawn == Plants, $"{Drawn} plants are drawn");
                Pitch = -0.25f;
                session.Teleport(_shore.X, _shore.Z);
                session.Hold(Slot("fishing_rod"));
                Next();
                break;
            case 4 when waited > 45:
                if (session.Line.State == LineState.None && waited % 40 == 0)
                    session.Cast(_shore.X - 6f, _shore.Z);
                _bite = session.Line.State == LineState.Bite ? _bite + 1 : 0;
                if (_bite == 1 && _caught.Count == 0)
                    Picture = "bite";
                // About as quick as a person
                if (_bite == 9)
                    session.Reel();
                if (_caught.Count >= Fish)
                    Next($"caught {string.Join(" and ", _caught)}");
                break;
            case 5 when waited > 30:
                Expect(_caught.Distinct().Sum(Count) == _caught.Count, "what was caught is not in the pack");
                Expect(session.Pack.Slots[Slot("fishing_rod")].Wear == _caught.Count, "the rod does not wear out");
                _done = true;
                break;
        }
        return _stage >= 4 ? MathF.PI / 2f : 0f;
    }

    private void Watch(int waited)
    {
        switch (_stage)
        {
            case 0:
                session.Teleport(_bed.X + 1.5f, _bed.Z + 6f);
                Next();
                break;
            case 1 when session.Crops!.All.Count == Plants:
                Next("saw the garden");
                break;
            case 2:
                session.Teleport(_shore.X + 1f, _shore.Z + 3f);
                Next();
                break;
            case 3 when session.Entities.Values.Any(e => e.Line.State == LineState.Bite):
                Expect(session.Crops!.All.Count == 0 || NVector2.Distance(new(_bed.X, _bed.Z), new(_shore.X, _shore.Z)) < 350f, "still shows a garden far away");
                _notes.Add("saw a bite");
                _done = true;
                break;
        }
    }

    private void Harvest(int waited, double clock)
    {
        switch (_stage)
        {
            case 0:
                session.Teleport(_bed.X + 1.5f, _bed.Z + 3.5f);
                Next();
                break;
            case 1 when waited > 90:
                Pitch = -0.7f;
                Expect(session.Crops!.All.Count == Plants, $"{session.Crops.All.Count} of {Plants} plants are left after the restart");
                Expect(Count("root") == 2, $"has {Count("root")} roots left instead of 2");
                Expect(Drawn == Plants, $"{Drawn} plants are drawn after the restart");
                Next("still there");
                break;
            case 2 when session.Crops!.All.Values.All(c => c.Growth(clock, session.Data.Farming!) >= 1f):
                Next($"ripe after {waited / 30} s more");
                break;
            case 3 when waited > 30:
                Picture = "ripe";
                Next();
                break;
            case 4:
                if (waited % 10 == 5 && waited / 10 < Plants)
                    session.Harvest(Cell(waited / 10).X, Cell(waited / 10).Z);
                if (waited < 10 * Plants + 60)
                    break;
                int gives = session.Data.Farming!.Of(session.Data.Find("root"))!.Gives;
                Expect(Count("root") == 2 + Plants * gives, $"has {Count("root")} roots instead of {2 + Plants * gives}");
                Expect(session.Crops!.All.Count == 0, $"{session.Crops.All.Count} plants are still there");
                Expect(Drawn == 0, $"{Drawn} plants are still drawn");
                _notes.Add($"harvested {Plants * gives}");
                _done = true;
                break;
        }
    }

    /// <summary>Call once, before the first step.</summary>
    public GardenPilot Listening()
    {
        session.Caught += kind => _caught.Add(kind.Id);
        return this;
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        // The picture is taken right after this, so it must last for exactly one frame.
        if (_shot)
            (Picture, _shot) = (null, false);
        _shot = Picture != null;
        return _done && !_shot;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[garden] {role} PROBLEM: {p}");
        GD.Print($"[garden] RESULT role={role} problems={_problems.Count} corrections={session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
