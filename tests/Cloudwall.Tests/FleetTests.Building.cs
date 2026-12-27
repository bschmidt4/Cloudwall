using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed partial class FleetTests
{
    private static string Text(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    /// <summary>The real rules, except that building is allowed at the start points.</summary>
    private static readonly GameData Yard = GameData.Parse(Text("items.json"), Text("rules.json").Replace("\"startClear\": 60", "\"startClear\": 0"), Text("recipes.json"), Text("pieces.json"), Text("dishes.json"));

    private readonly Dictionary<ClientSession, List<BuildProblem>> _refused = [];

    private ClientSession Builder(Session s, string name, params string[] tools)
    {
        var c = Enter(s, name);
        foreach (string tool in tools)
            c.GiveItem(Item(tool), 1);
        s.Run(6);
        c.BuildRefused += (_refused[c] = []).Add;
        return c;
    }

    /// <summary>Tries to build something, and returns why that didn't work.</summary>
    private BuildProblem Build(Session s, ClientSession c, string item, Site site)
    {
        _refused[c].Clear();
        if (c.Shoulder != Item(item))
        {
            if (c.Shoulder != null)
            {
                c.PutDown();
                s.Run(6);
            }
            c.GiveItem(Item(item), 1);
            s.Run(6);
        }
        Assert.Equal(Item(item), c.Shoulder);
        c.Place(site);
        s.Run(8);
        Assert.Equal(_refused[c].Count == 0, c.Shoulder == null);
        return _refused[c].FirstOrDefault();
    }

    private static Site Beside(Session s, Vector3 aim, float yaw = 0f)
    {
        var on = Shipyard.Lay(s.Map, aim, yaw, out var problem)!.Value;
        Assert.Equal(BuildProblem.None, problem);
        return new Site(0, default, on.Middle, on.Yaw);
    }

    /// <summary>Somewhere flat, dry and without trees.</summary>
    private static Vector3 Flat(Session s)
    {
        for (int ring = 0; ring < 60; ring++)
            for (int i = 0; i < 16; i++)
            {
                var at = new Vector3(MathF.Cos(i * MathF.Tau / 16f), 0f, MathF.Sin(i * MathF.Tau / 16f)) * ring * 4f;
                bool good = true;
                for (int x = -3; x <= 3 && good; x++)
                    for (int z = -3; z <= 3 && good; z++)
                        good = Shipyard.Lay(s.Map, at + new Vector3(x, 0f, z) * 3f, 0f, out var problem) is { } on && problem == BuildProblem.None && MathF.Abs(on.Middle.Y - s.Map.HeightAt(at.X, at.Z) - 0.92f) < 0.4f
                            && Shipyard.Check(Shipyard.Empty(Yard.Hulls), on, Yard.PieceOf(Yard.Find("keel"))!, default, s.Map) == BuildProblem.None;
                if (good)
                    return at with { Y = s.Map.HeightAt(at.X, at.Z) };
            }
        throw new InvalidOperationException("no flat place");
    }

    [Fact]
    public void A_ship_begins_with_a_keel_on_the_ground_and_belongs_to_whoever_laid_it()
    {
        var s = new Session(Start, data: Yard);
        ClientSession ann = Builder(s, "Ann"), ben = Builder(s, "Ben");
        var spot = Flat(s);
        ann.Teleport(spot.X, spot.Z + 4f);
        ben.Teleport(spot.X + 4f, spot.Z);
        s.Run(20);
        // A balloon has nothing to hold on to, and a keel must be near.
        Assert.Equal(BuildProblem.TooFar, Build(s, ann, "keel", Beside(s, spot + new Vector3(0f, 0f, -9f))));
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", Beside(s, spot, 0.7f)));
        var ship = Assert.Single(s.Server.Ships.Values);
        Assert.Equal(("ann", 0, 1), (ship.Owner, ship.Tied, ship.Home.Pieces.Count));
        var on = ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames);
        Assert.Equal(0.7f, on.Yaw, 4);
        Assert.InRange(on.Middle.Y - spot.Y, PieceForm.KeelDepth, PieceForm.KeelDepth + 0.6f);
        foreach (var c in new[] { ann, ben })
            Assert.Equal(1, Assert.Single(c.Frames.Ships).Hull!.Count);
        // Another one doesn't fit in the same place, and neither does a house.
        Assert.Equal(BuildProblem.Taken, Build(s, ann, "keel", Beside(s, spot + new Vector3(1f, 0f, 1f))));
        ann.PutDown();
        s.Run(6);
        Assert.Equal(BuildProblem.Taken, Build(s, ann, "wood_foundation", new Site(0, default, spot + new Vector3(-1.5f, 0.6f, -1.5f))));
        ann.PutDown();
        s.Run(6);
        // Only she can go on with it, and it counts as hers.
        Assert.Equal(BuildProblem.Private, Build(s, ben, "keel", new Site(ship.Home.Id, new(0, 0, 1))));
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", new Site(ship.Home.Id, new(0, 0, 1))));
        Assert.Equal(BuildProblem.Unsupported, Build(s, ann, "keel", new Site(ship.Home.Id, new(1, 0, 2))));
        Assert.Equal(BuildProblem.NotOnShips, Build(s, ann, "stone_wall", new Site(ship.Home.Id, default)));
    }

    [Fact]
    public void Nobody_can_have_more_ships_than_allowed()
    {
        var s = new Session(Start, data: Yard);
        var ann = Builder(s, "Ann");
        var spot = Flat(s);
        ann.Teleport(spot.X, spot.Z + 4f);
        s.Run(20);
        for (int i = 0; i < Yard.Ships!.Each; i++)
            Launch(s, High + new Vector3(i * 60f, 0f, 0f));
        Assert.Equal(BuildProblem.TooManyShips, Build(s, ann, "keel", Beside(s, spot)));
        s.Server.Lose(s.Server.Ships.Values.First());
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", Beside(s, spot)));
    }

    [Fact]
    public void A_ship_can_be_built_on_while_it_flies_and_turns()
    {
        var s = new Session(Start, data: Yard) { Predicts = true, Control = _ => (0f, 0f, 0f, Buttons.None) };
        ClientSession ann = Builder(s, "Ann", "stone_hammer"), ben = Builder(s, "Ben", "stone_hammer");
        var ship = Launch(s, High);
        ship.Steered = _ => new ShipWish(new(0f, 0.5f, -8f), 0.3f);
        s.Run(5);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Server.PutAboard(ben.LocalId, ship.Id, new(-3f, 0.05f, 0f));
        s.Run(60);
        uint home = ship.Home.Id;
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_wall", new Site(home, new(1, 0, 0))));
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_floor", new Site(home, new(1, 0, 2))));
        Assert.Equal(BuildProblem.OneHelm, Build(s, ann, "helm", new Site(home, new(1, 0, 2))));
        // It can be carried about, and stays aboard when it is put down. What stands on land becomes a bundle here.
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
        ann.PutDown();
        s.Run(10);
        uint lies = Assert.Single(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Item("helm"));
        Assert.Equal(ship.Id, s.Objects.FrameOf(lies));
        ann.Lift(lies);
        s.Run(10);
        Assert.Equal(Item("helm"), ann.Shoulder);
        ann.PutDown();
        s.Run(10);
        // Nobody gets walled in: where Ben stands there is no room.
        Assert.Equal(BuildProblem.Blocked, Build(s, ann, "engine", new Site(home, new(-1, 0, 0))));
        ann.PutDown();
        s.Run(10);
        Assert.All(new[] { ann, ben }, c => Assert.Equal(ship.Home.Pieces.Select(p => (p.Id, p.At)).Order(), c.Frames.Ship(ship.Id)!.Hull!.Buildings.Values.Single().Pieces.Select(p => (p.Id, p.At)).Order()));

        // A stranger can take nothing apart, but open a chest and take what is in it.
        ben.Hold(Enumerable.Range(0, 8).First(i => ben.Pack.KindIn(i)?.Tool == ToolKind.Hammer));
        ann.Hold(Enumerable.Range(0, 8).First(i => ann.Pack.KindIn(i)?.Tool == ToolKind.Hammer));
        s.Run(5);
        ben.TakeDown(Part(ship, PieceShape.Chest));
        s.Run(6);
        Assert.Equal([BuildProblem.Private], _refused[ben]);
        s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("iron"), 7));
        ben.UsePiece(Part(ship, PieceShape.Chest));
        s.Run(6);
        Assert.NotNull(ben.Chest);
        int into = Enumerable.Range(0, ben.Pack.Slots.Count).First(i => ben.Pack.Slots[i].Empty);
        ben.MoveInChest(true, 0, false, into, 7);
        s.Run(6);
        Assert.Equal(7, ben.Pack.CountOf(Item("iron")));
        ben.CloseChest();
        s.Run(6);

        // What is new comes back whole, and what is old as materials on the deck. The first keel comes last.
        _refused[ann].Clear();
        ann.TakeDown(PartAt(ship, SlotKind.Cell, 1, 0, 2));
        s.Run(6);
        Assert.Equal(Item("wood_floor"), ann.Shoulder);
        ann.PutDown();
        s.Run(6);
        ann.TakeDown(PartAt(ship, SlotKind.Cell, 0, 0, 0));
        s.Run(6);
        Assert.Equal([BuildProblem.FirstKeel], _refused[ann]);
        ann.Inspect(PartAt(ship, SlotKind.Cell, 1, 0, 1));
        s.Run(6);
        Assert.Equal(PartAt(ship, SlotKind.Cell, 1, 0, 1), ann.Condition!.Value.Piece);
        Assert.Equal((ship.Id, ship.Id), (ann.Predicted.Frame, ben.Predicted.Frame));
    }

    [Fact]
    public void Doors_on_ships_open_for_anyone_but_not_into_anyone()
    {
        var s = new Session(Start, data: Yard) { Predicts = true, Control = _ => (0f, 0f, 0f, Buttons.None) };
        ClientSession ann = Builder(s, "Ann"), ben = Builder(s, "Ben");
        var ship = Launch(s, High);
        s.Run(5);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 3f));
        s.Server.PutAboard(ben.LocalId, ship.Id, new(-3f, 0.05f, 0f));
        s.Run(30);
        uint home = ship.Home.Id;
        // Across the ship behind the second row, on the left side.
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_doorway", new Site(home, new(-1, 0, 1))));
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_door", new Site(home, new(-1, 0, 1))));
        uint door = Part(ship, PieceShape.Door);
        ben.UsePiece(door);
        s.Run(6);
        Assert.Empty(_refused[ben]);
        Assert.True(ship.Hull.Find(door)!.Value.Piece.Open);
        Assert.True(ann.FindPiece(door)!.Value.Piece.Open);
        // Now someone stands where it would close.
        var closed = ship.Home.BoxesOf(PieceShape.Door, new(-1, 0, 1), open: false)[0].Center;
        s.Server.PutAboard(ann.LocalId, ship.Id, new(closed.X, 0.05f, closed.Z));
        s.Run(6);
        ben.UsePiece(door);
        s.Run(6);
        Assert.Equal([BuildProblem.Blocked], _refused[ben]);
    }

    [Fact]
    public void A_ship_taken_apart_leaves_nothing_behind()
    {
        var s = new Session(Start, data: Yard) { Predicts = true, Control = _ => (0f, 0f, 0f, Buttons.None) };
        var ann = Builder(s, "Ann", "stone_hammer");
        var spot = Flat(s);
        ann.Teleport(spot.X, spot.Z + 4f);
        s.Run(20);
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", Beside(s, spot)));
        ann.Hold(Enumerable.Range(0, 8).First(i => ann.Pack.KindIn(i)?.Tool == ToolKind.Hammer));
        s.Run(5);
        ann.TakeDown(s.Server.Ships.Values.Single().Home.Pieces.Single().Id);
        s.Run(10);
        Assert.True(s.Server.Ships.Count == 0 && ann.Frames.Ships.Count == 0 && ann.Shoulder == Item("keel"));
    }
}
