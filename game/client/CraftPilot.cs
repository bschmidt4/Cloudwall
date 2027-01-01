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
/// Checks crafting. "maker" arrives with nothing, and does what a new player would: picks up branches and stones, makes
/// an axe, fells a tree, cuts planks, makes a workbench, and saws a log and mends the axe there. "visitor" looks at the
/// place once the server was killed and restarted.
/// </summary>
public sealed class CraftPilot : IPilot
{
    private const int StageLimit = 600, Done = 100;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [];
    private readonly List<string> _stages = [];
    private readonly List<string> _advice = [];
    private readonly Queue<(PropId Id, Prop Prop)> _finds = new();
    private (PropId Id, Prop Prop) _tree, _find;
    private int _step, _since, _stage, _quiet, _planks;
    private uint _object;
    private float _yaw;

    public CraftPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.MakingChanged += problem =>
        {
            if (problem != CraftProblem.None)
                _problems.Add($"making failed at stage {_stage}: {problem}");
        };
    }

    public string? Picture { get; private set; }
    /// <summary>Whether the pack should be open.</summary>
    public bool? WantsPack { get; private set; } = false;

    /// <summary>A recipe whose button should be clicked now, with the mouse.</summary>
    public Recipe? Click { get; private set; }
    /// <summary>A slot of the pack with something to mend now, in the window as well.</summary>
    public int? Mends { get; private set; }

    private int Count(string item) => _session.Pack.CountOf(_session.Data.Find(item)!.Index);
    private Recipe RecipeFor(string item) => _session.Data.RecipeFor(_session.Data.Find(item)!)!;
    private IEnumerable<RemoteObject> Of(ObjectKind kind) => _session.Objects.Values.Where(o => o.Kind == kind);
    private float Face(NVector3 at) => _yaw = MathF.Atan2(_session.Predicted.Position.X - at.X, _session.Predicted.Position.Z - at.Z);
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);

    private void Choose()
    {
        var start = _session.Terrain!.Land.Starts[1];
        var middle = new NVector3(start.X, 0, start.Z);
        var flora = _session.Terrain.Flora;
        var home = TerrainMap.TileOf((int)start.X, (int)start.Z);
        var tiles = from x in Enumerable.Range(-3, 7) from z in Enumerable.Range(-3, 7) select (X: home.X + x, Z: home.Z + z);
        var props = tiles.SelectMany(t => flora.InTile(t).Concat(flora.FindsIn(t)).Select(p => (Id: new PropId((short)t.X, (short)t.Z, p.Index), Prop: p))).ToList();
        static float Flat(NVector3 a, NVector3 b) => new NVector3(a.X - b.X, 0, a.Z - b.Z).Length();
        _tree = props.Where(p => p.Prop.IsTree && ObjectForm.TrunkOf(p.Prop).Logs >= 3
            && !props.Exists(o => o != p && o.Id.Index < 64 && Flat(o.Prop.Position, p.Prop.Position) < 5f)).MinBy(p => Flat(p.Prop.Position, middle));
        foreach (var find in props.Where(p => p.Id.Index >= 64).OrderBy(p => Flat(p.Prop.Position, _tree.Prop.Position)))
            _finds.Enqueue(find);
    }

    private void Next(string done)
    {
        _stages.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _stage++;
        _since = _step;
        if (FirstSteps.Next(_session) is { Length: > 0 } advice)
            _advice.Add(advice);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        (Picture, Click, Mends) = (null, null, null);
        if (_step == 30)
        {
            Choose();
            if (_session.Known.Count > 0 && _role == "maker")
                _problems.Add("already knows something");
            if (_role == "visitor")
                GoTo(_tree.Prop.Position + new NVector3(4f, 0, 4f));
        }
        if (_step < 60 || _stage == Done)
        {
            _quiet++;
            return (Vector2.Zero, _yaw, Buttons.None);
        }
        if (_role == "visitor")
        {
            if (_step > 100)
                (_stage, _quiet) = (Done, 50);
            return default;
        }
        if (_step - _since > StageLimit)
        {
            _problems.Add($"stuck at stage {_stage}");
            (_stage, _quiet, WantsPack) = (Done, 0, false);
        }
        return Work(_step - _since);
    }

    private (Vector2, float, Buttons) Work(int waited)
    {
        var me = _session.Predicted;
        switch (_stage)
        {
            case 0:
                // Walks past one after another, as a new player would.
                if (Count("branch") >= 5 && Count("stone") >= 3)
                    Next("found branches and stones");
                else if (_step % 16 == 0)
                {
                    bool branch = Count("branch") < 5;
                    do
                        _find = _finds.Dequeue();
                    while (branch != (_find.Prop.Kind == PropKind.Branch));
                    GoTo(_find.Prop.Position + new NVector3(0.5f, 0, 0));
                }
                else if (_step % 16 == 9 && _find.Prop.Position != default)
                    _session.Gather(_find.Id);
                break;
            case 1:
                WantsPack = true;
                if (waited == 40)
                    Picture = "byhand";
                // Without a screen there is nothing to click on.
                if (waited == 45 && DisplayServer.GetName() == "headless")
                    _session.Craft(RecipeFor("stone_axe"), 1);
                else if (waited is >= 45 and < 75)
                    // For a while, as a picture can take longer than one step. It is clicked on only once.
                    Click = RecipeFor("stone_axe");
                if (Count("stone_axe") == 0)
                    break;
                WantsPack = false;
                _session.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Axe));
                Next("made an axe");
                GoTo(_tree.Prop.Position + new NVector3(0, 0, _tree.Prop.Radius + 0.9f));
                break;
            case 2:
                if (_session.Terrain!.Flora.Stands(_tree.Id.Tile, _tree.Prop))
                    return waited < 15 ? default : (Vector2.Zero, Face(_tree.Prop.Position), Buttons.Attack);
                if (Of(ObjectKind.Trunk).FirstOrDefault() is not { Resting: true } trunk)
                    break;
                Next("felled a tree");
                _object = trunk.Id;
                GoTo(trunk.Latest.Position + GatherPilot.Beside(trunk));
                break;
            case 3:
            case 5:
            case 7:
                if (_session.Objects.TryGetValue(_object, out var wood))
                    return waited < 15 ? default : (Vector2.Zero, Face(wood.Latest.Position), Buttons.Attack);
                Next(_stage == 3 ? "cut the trunk" : "cut a log into planks");
                break;
            case 4:
            case 6:
                if (waited < 30 || _session.Objects.Values.Any(o => !o.Resting))
                    break;
                var log = Of(ObjectKind.Log).MinBy(o => NVector3.Distance(o.Latest.Position, me.Position))!;
                _object = log.Id;
                Next("logs settled");
                GoTo(log.Latest.Position + GatherPilot.Beside(log));
                break;
            case 8:
                if (waited < 45 || _step % 10 != 0)
                    break;
                if (Of(ObjectKind.Drop).FirstOrDefault() is { } drop)
                {
                    if (NVector3.Distance(drop.Latest.Position, me.Position) > 2f)
                        GoTo(drop.Latest.Position);
                    else
                        _session.PickUp(drop.Id);
                    break;
                }
                Next($"has {Count("plank")} planks");
                var last = Of(ObjectKind.Log).First();
                GoTo(last.Latest.Position + GatherPilot.Beside(last) * 1.2f);
                break;
            case 9:
                if (waited == 20)
                    _session.Craft(RecipeFor("workbench"), 1);
                if (waited == 100)
                    Picture = "making";
                // It is made into the pack, and set up out of the hand, wherever there is room for it.
                if (waited > 30 && waited % 20 == 0)
                    _session.StandBrought(_yaw + waited / 20);
                if (Of(ObjectKind.Bench).FirstOrDefault() is not { Resting: true } bench)
                    break;
                Next("made a workbench");
                _planks = Count("plank");
                Face(bench.Latest.Position);
                break;
            case 10:
                if (waited == 25)
                    Picture = "bench";
                WantsPack = waited > 30;
                if (waited == 60)
                    Picture = "atbench";
                if (waited == 65)
                    _session.Craft(RecipeFor("plank"), 1);
                if (Count("plank") == _planks + 4)
                    Next("sawed a log");
                break;
            case 11:
                int slot = Enumerable.Range(0, Pack.HandSlots).First(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Axe);
                if (waited is >= 10 and < 40)
                    Mends = slot;
                if (waited == 45)
                    Picture = "mending";
                if (_session.Pack.Slots[slot].Wear > 0)
                    break;
                Next("mended the axe");
                (_stage, _quiet, WantsPack) = (Done, 0, false);
                break;
        }
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _stage == Done && _quiet > 60;

    public int Report()
    {
        ulong print = 14695981039346656037;
        foreach (var o in _session.Objects.Values.OrderBy(o => o.Id))
            foreach (uint v in (uint[])[(uint)o.Kind, o.Form.Details, BitConverter.SingleToUInt32Bits(o.Latest.Position.X), BitConverter.SingleToUInt32Bits(o.Latest.Position.Y),
                BitConverter.SingleToUInt32Bits(o.Latest.Position.Z), PackedRotation.Pack(o.Latest.Rotation)])
                print = (print ^ v) * 1099511628211;
        if (Of(ObjectKind.Bench).Count() != 1)
            _problems.Add($"there are {Of(ObjectKind.Bench).Count()} workbenches");
        if (_role == "maker" && !FirstSteps.Next(_session).Contains("house"))
            _problems.Add("isn't told about building");
        foreach (string p in _problems)
            GD.Print($"[craft] {_role} PROBLEM: {p}");
        foreach (string a in _advice.Distinct())
            GD.Print($"[craft] advice: {a}");
        GD.Print($"[craft] RESULT role={_role} problems={_problems.Count} world={print:x16} things={_session.Objects.Count} corrections={_session.Corrections} " +
                 $"largest={_session.LargestCorrection:0.00}m {string.Join("; ", _stages)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
