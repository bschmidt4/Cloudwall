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
/// Checks that trees grow back. "planter" plants an acorn, waits for the tree, walks into it and fells it. "ranger" must see the
/// same. "forester" is the planter again after a restart, and finds the seedling that was planted last.
/// </summary>
public sealed class ForestPilot(ClientSession session, string role) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since;
    private (int X, int Z) _spot;
    private PropId _id;
    private bool _done;
    private float _yaw;

    public string? Picture { get; private set; }

    private Flora Flora => session.Terrain!.Flora;
    private int Slot(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(id)!.Index);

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

    /// <summary>Open, level ground where people may plant, the same for everyone.</summary>
    private (int X, int Z) FindSpot()
    {
        var map = new TerrainMap(session.Terrain!.Land);
        var start = map.Land.Starts[0];
        for (int ring = 80; ring < 500; ring += 5)
            for (int i = 0; i < 24; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 24f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 24f));
                if (map.Land.BiomeAt(x, z) == Biome.Meadow && map.Land.Starts.All(s => new NVector2(s.X - x, s.Z - z).Length() > session.Data.Building.StartClear + 15f)
                    && Enumerable.Range(0, 7).All(n => ForestRules.Check(map, null, null, x, z + n) == BuildProblem.None))
                    return (x, z);
            }
        throw new InvalidOperationException("There is no place for a tree.");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        Picture = null;
        if (_step < 45 || _done)
            return default;
        if (_step == 45)
        {
            _spot = FindSpot();
            _id = NewTree.SpotOf(_spot.X, _spot.Z).Id;
        }
        int waited = _step - _since;
        if (waited > 30 * 45)
        {
            _problems.Add($"stuck at stage {_stage}, with {Flora.NewAt(_id)?.ToString() ?? "nothing"} growing");
            _done = true;
            return default;
        }
        return role switch { "ranger" => Watch(waited), "forester" => Return(waited), _ => Plant(waited) };
    }

    private (Vector2, float, Buttons) Plant(int waited)
    {
        var me = session.Predicted.Position;
        float away = new NVector2(me.X - _spot.X, me.Z - _spot.Z).Length();
        switch (_stage)
        {
            case 0:
                session.GiveItem(session.Data.Find("acorn")!.Index, 2);
                session.GiveItem(session.Data.Find("stone_axe")!.Index, 1);
                session.Teleport(_spot.X, _spot.Z + 4f);
                Next();
                break;
            case 1 when waited > 60 && Slot("acorn") >= 0 && Slot("stone_axe") >= 0:
                session.Plant(Slot("acorn"), _spot.X, _spot.Z);
                Next();
                break;
            case 2 when Flora.NewAt(_id) is { Grown: false }:
                Expect(Flora.Find(_id) == null, "a seedling counts as a tree");
                Next("planted");
                break;
            // Over the seedling, which is in nobody's way, and back
            case 3 when waited < 60:
                return (new Vector2(0, 1), 0f, Buttons.None);
            case 3:
                Expect(me.Z < _spot.Z - 0.5f, $"the seedling is in the way: {me.Z - _spot.Z:0.0} m from it");
                session.Teleport(_spot.X + 1.5f, _spot.Z + 3f);
                Next();
                break;
            case 4 when waited == 30:
                Picture = "seedling";
                break;
            case 4 when Flora.Find(_id) is { IsTree: true } tree:
                session.Teleport(_spot.X, _spot.Z + 4f);
                Next($"grown to {tree.Scale:0.00}");
                break;
            // Now it is
            case 5 when waited is > 30 and < 90:
                return (new Vector2(0, 1), 0f, Buttons.None);
            case 5 when waited >= 90:
                Expect(me.Z > _spot.Z + 0.4f, $"the tree can be walked through: {me.Z - _spot.Z:0.0} m from it");
                Picture = "tree";
                session.Hold(Slot("stone_axe"));
                Next();
                break;
            case 6 when Flora.Find(_id) != null:
                return (new Vector2(0, away > 1.1f ? 0.4f : 0f), 0f, waited > 10 ? Buttons.Attack : Buttons.None);
            case 6:
                Next("felled");
                break;
            case 7 when waited > 60:
                Expect(session.Objects.Values.Any(o => o.Kind == ObjectKind.Trunk), "there is no trunk");
                session.Teleport(_spot.X, _spot.Z + 4f);
                session.Plant(Slot("acorn"), _spot.X, _spot.Z);
                Next();
                break;
            // The trunk may lie across the first spot, which only matters once the tree is grown.
            case 8 when Flora.NewAt(_id) is { Grown: false }:
                Next("planted again");
                break;
            case 9 when waited > 120:
                _done = true;
                break;
        }
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    private (Vector2, float, Buttons) Watch(int waited)
    {
        switch (_stage)
        {
            case 0:
                session.Teleport(_spot.X + 6f, _spot.Z + 3f);
                Next();
                break;
            case 1 when Flora.NewAt(_id) is { Grown: false }:
                Next("saw it planted");
                break;
            case 2 when Flora.Find(_id) != null:
                Next("saw it grown");
                break;
            case 3 when Flora.Find(_id) == null:
                Next("saw it felled");
                break;
            case 4 when Flora.NewAt(_id) is { Grown: false }:
                Next("saw another");
                _done = true;
                break;
        }
        return default;
    }

    private (Vector2, float, Buttons) Return(int waited)
    {
        switch (_stage)
        {
            case 0:
                session.Teleport(_spot.X + 3f, _spot.Z + 3f);
                Next();
                break;
            case 1 when waited > 60:
                Expect(Flora.NewAt(_id) is not null, "the seedling is gone after the restart");
                Next();
                break;
            case 2 when Flora.Find(_id) != null:
                Next("it grew up after the restart");
                _done = true;
                break;
        }
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[forest] {role} PROBLEM: {p}");
        GD.Print($"[forest] RESULT role={role} problems={_problems.Count} {string.Join("; ", _notes)}");
        return _problems.Count == 0 && _done ? 0 : 1;
    }
}
