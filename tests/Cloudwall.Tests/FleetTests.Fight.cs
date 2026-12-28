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

/// <summary>Ships that are damaged, repaired, shot at, taken and moored.</summary>
public sealed partial class FleetTests
{
    /// <summary>Beside the cannon at the right side.</summary>
    private static readonly Vector3 AtCannon = new(2.2f, 0.05f, 3f);

    private static Ship Armed(Session s, params (string Item, Place At)[] more) =>
        s.Server.Launch(Small.Concat(more).Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), High, 0f, "ann");

    private ClientSession Gunner(Session s, Ship ship, string name, int shots)
    {
        var c = Aboard(s, ship, name, AtCannon);
        c.GiveItem(Item("fire_powder"), 4 * shots);
        c.GiveItem(Item("cannonball"), shots);
        s.Run(6);
        return c;
    }

    private static void Load(Session s, ClientSession c, uint cannon)
    {
        c.UseShipCannon(cannon, fires: false, 0f, 0f);
        s.Run(Data.ShipCannon!.LoadTicks + 12);
    }

    private static (float Yaw, float Pitch) Towards(Session s, Ship ship, Piece cannon, Vector3 target) =>
        Data.ShipCannon!.Towards(ShipCannon.Middle(ship.Home, cannon), Now(s, ship).ToLocal(target));

    private static void Holds(Session s, ClientSession c, ToolKind tool)
    {
        c.Hold(Enumerable.Range(0, 8).First(i => c.Pack.KindIn(i)?.Tool == tool));
        s.Run(6);
    }

    [Fact]
    public void A_ship_with_broken_balloons_sinks_slowly_and_anyone_aboard_can_save_it()
    {
        var s = Sky();
        var ship = Launch(s, High);
        ClientSession ben = Aboard(s, ship, "Ben", new(3f, 0.05f, 2f));
        ben.GiveItem(Item("stone_hammer"), 1);
        ben.GiveItem(Item("cloud_silk"), 10);
        for (int i = 0; i < 3; i++)
            ben.GiveItem(Item("hide"), 10);
        s.Run(6);
        Holds(s, ben, ToolKind.Hammer);
        ship.Tied = -1;
        long whole = ship.Shape.LiftGrams;
        var balloons = ship.Home.Pieces.Where(p => p.Shape == PieceShape.Balloon).ToList();
        foreach (var balloon in balloons)
            s.Server.StrikePiece(balloon.Id, 0.75f * Data.Raiding!.Toughness(balloon.Kind, onShip: true));
        Assert.Equal(whole / 4, ship.Shape.LiftGrams, 1000L);
        float high = Now(s, ship).Middle.Y;
        s.Run(300);
        Assert.InRange(high - Now(s, ship).Middle.Y, 8f, 20f);
        Assert.True(ben.StateOf(ship.Id) is { Lift: var lift, Weight: var weight } && lift < weight);
        Assert.Equal(ship.Id, ben.Predicted.Frame);
        // Ben is a stranger, but may help. Right after it was hit, nobody can.
        var near = balloons.Where(b => b.At.X == 1).ToList();
        Assert.Equal(2, near.Count);
        s.Server.StrikePiece(near[0].Id, 1f);
        ben.Mend(near[0].Id);
        s.Run(6);
        Assert.Equal(BuildProblem.JustHit, _refused[ben].Last());
        s.Run((int)Data.Raiding!.ShipMendWait + 5);
        foreach (var balloon in balloons)
        {
            s.Server.PutAboard(ben.LocalId, ship.Id, new(balloon.At.X * 3f, 0.05f, balloon.At.Z * 3f + (balloon.At.X < 0 && balloon.At.Z == 1 ? -1f : 0f)));
            s.Run(8);
            ben.Inspect(balloon.Id);
            s.Run(8);
            Assert.True(ben.Condition is { Mine: false, Cost.Count: > 0 });
            _refused[ben].Clear();
            ben.Mend(balloon.Id);
            s.Run(8);
            Assert.Empty(_refused[ben]);
            Assert.Equal(0.0, s.Server.WornOf(balloon.Id));
        }
        Assert.Equal(whole, ship.Shape.LiftGrams);
        s.Run(60);
        float saved = Now(s, ship).Middle.Y;
        s.Run(90);
        Assert.Equal(saved, Now(s, ship).Middle.Y, 0.05f);
    }

    [Fact]
    public void A_cannonball_makes_a_hole_in_a_ship_and_splinters_harm_what_is_around_it()
    {
        var s = Sky();
        Ship ship = Armed(s, ("ship_cannon", new Place(1, 0, 1, 3))), other = Launch(s, High + new Vector3(45f, 0f, 0f), "ben");
        var ann = Gunner(s, ship, "Ann", 1);
        var cannon = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Cannon);
        var floor = other.Home.Pieces.First(p => p.Shape == PieceShape.Floor);
        int before = other.Home.Pieces.Count;
        Load(s, ann, cannon.Id);
        var (yaw, pitch) = Towards(s, ship, cannon, Now(s, other).ToWorld(other.Home.MiddleOf(floor)));
        ann.UseShipCannon(cannon.Id, fires: true, yaw, pitch);
        s.Run(45);
        Assert.True(other.Home.Pieces.Count < before);
        Assert.Contains(other.Home.Pieces, p => s.Server.WornOf(p.Id) is > 0.1 and < 0.6);
        Assert.All(other.Home.Pieces.Where(p => p.Shape == PieceShape.Balloon), p => Assert.Equal(0.0, s.Server.WornOf(p.Id)));
    }

    [Fact]
    public void A_cannon_on_deck_hits_another_ship_but_never_a_house()
    {
        var s = Sky();
        Ship ship = Armed(s, ("ship_cannon", new Place(1, 0, 1, 3))), other = Launch(s, High + new Vector3(45f, 0f, 0f), "ben");
        var ann = Gunner(s, ship, "Ann", 3);
        var cannon = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Cannon);
        var shots = new List<Vector3>();
        ann.Shot += (at, big) => shots.Add(at);
        ann.UseShipCannon(cannon.Id, fires: true, 0f, 0f);
        s.Run(6);
        Assert.Empty(shots);
        Load(s, ann, cannon.Id);
        Assert.True(cannon.Open && ann.FindPiece(cannon.Id)!.Value.Piece.Open);
        Assert.Equal(2, ann.Pack.CountOf(Item("cannonball")));
        uint target = other.Home.Pieces.First(p => p.Shape == PieceShape.Balloon && p.At is { X: -1, Z: 1 }).Id;
        var (yaw, pitch) = Towards(s, ship, cannon, Now(s, other).ToWorld(other.Home.MiddleOf(other.Home.Pieces.Single(p => p.Id == target))));
        ann.UseShipCannon(cannon.Id, fires: true, yaw, pitch);
        s.Run(45);
        Assert.Single(shots);
        Assert.False(cannon.Open);
        // One shot is enough for a balloon.
        Assert.DoesNotContain(other.Home.Pieces, p => p.Id == target);
        Assert.All(ship.Home.Pieces, p => Assert.InRange(s.Server.WornOf(p.Id), 0.0, 0.001));

        // The same shot at a house up there, which can't be: it stays whole.
        s.Server.Lose(other);
        Vector3 at = High + new Vector3(30f, 0f, 1.5f);
        s.Server.AddBuilding(at, 0f, [(Data.PieceOf(Data.Find("wood_foundation"))!, default), (Data.PieceOf(Data.Find("wood_wall"))!, new(0, 0, 0, 1))], "ben");
        var wall = s.Server.Builds!.Buildings.Values.Single().Pieces.Single(p => p.Shape == PieceShape.Wall);
        s.Wall = (_, to) => to.X > at.X;
        Load(s, ann, cannon.Id);
        (yaw, pitch) = Towards(s, ship, cannon, at + new Vector3(0f, 1.5f, 1.5f));
        ann.UseShipCannon(cannon.Id, fires: true, yaw, pitch);
        s.Run(45);
        Assert.Equal(2, shots.Count);
        Assert.InRange(s.Server.WornOf(wall.Id), 0.0, 0.001);
    }

    [Fact]
    public void A_cannon_never_shoots_its_own_ship_or_from_far_away()
    {
        var s = Sky();
        // It points across the deck.
        var ship = Armed(s, ("ship_cannon", new Place(1, 0, 0, 1)), ("wood_wall", new Place(0, 0, 0, 1)));
        var ann = Gunner(s, ship, "Ann", 2);
        var cannon = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Cannon);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(-3f, 0.05f, 0f));
        s.Run(6);
        Load(s, ann, cannon.Id);
        Assert.False(cannon.Open);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3.6f, 0.05f, 0f));
        s.Run(6);
        Load(s, ann, cannon.Id);
        Assert.True(cannon.Open);
        ann.UseShipCannon(cannon.Id, fires: true, ShipCannon.Straight(cannon), 0f);
        s.Run(10);
        Assert.Equal(BuildProblem.OwnShip, _refused[ann].Last());
        Assert.True(cannon.Open);
        Assert.Equal(0, s.Server.ArrowsInTheAir);
    }

    [Fact]
    public void The_first_keel_breaks_last()
    {
        var s = Sky();
        var ship = Launch(s, High);
        uint keel = PartAt(ship, SlotKind.Cell, 0, 0, 0);
        for (int i = 0; i < 20; i++)
            s.Server.StrikePiece(keel, 1000f);
        Assert.Equal(Small.Length, ship.Home.Pieces.Count);
        foreach (uint id in ship.Home.Pieces.Select(p => p.Id).Where(id => id != keel).ToList())
            for (int i = 0; i < 20; i++)
                s.Server.StrikePiece(id, 1000f);
        Assert.Equal(keel, Assert.Single(ship.Home.Pieces).Id);
        s.Server.StrikePiece(keel, 1000f);
        s.Run(5);
        Assert.Empty(s.Server.Ships);
    }

    [Fact]
    public void An_axe_breaks_ships_too()
    {
        var s = Sky();
        var ship = Launch(s, High);
        var ben = Aboard(s, ship, "Ben", new(0f, 0.05f, 4f));
        ben.GiveItem(Item("stone_axe"), 1);
        s.Run(6);
        Holds(s, ben, ToolKind.Axe);
        var struck = new HashSet<uint>();
        ben.PieceStruck += (_, piece, _, tough) => { Assert.False(tough); struck.Add(piece); };
        // The engine is behind Ben, who turns around to it.
        _keys[ben] = (0f, 0f, Now(s, ship).Yaw + MathF.PI, Buttons.Attack);
        s.Run(200);
        Assert.Equal([Part(ship, PieceShape.Engine)], struck);
        Assert.InRange(s.Server.WornOf(Part(ship, PieceShape.Engine)), 0.0001, 0.5);
    }

    // --- Moored ---------------------------------------------------------------------------------

    /// <summary>A ship on the ground beside a floor with a post on it.</summary>
    private (Session S, Ship Ship, uint Post) Harbor(string owner = "ann")
    {
        var s = new Session(Start, data: Yard) { Predicts = true, Control = c => _keys.GetValueOrDefault(c) };
        var spot = Flat(s) + new Vector3(0f, 2f, 0f);
        var ship = Launch(s, spot, yaw: 0f);
        ship.Tied = 0;
        s.Server.AddBuilding(spot + new Vector3(7f, 0f, 0f), 0f, [(Yard.PieceOf(Yard.Find("wood_foundation"))!, default), (Yard.PieceOf(Yard.Find("mooring_post"))!, default)], owner);
        s.Run(40);
        return (s, ship, s.Server.Builds!.Buildings.Values.Single().Pieces.Single(p => p.Shape == PieceShape.Post).Id);
    }

    [Fact]
    public void A_moored_ship_is_as_safe_as_the_base()
    {
        var (s, ship, post) = Harbor();
        Assert.True(ship.Moored);
        var ben = Aboard(s, ship, "Ben", Behind);
        Assert.True(ben.StateOf(ship.Id).Moored);
        foreach (var shape in new[] { PieceShape.Helm, PieceShape.Chest, PieceShape.Engine })
        {
            _refused[ben].Clear();
            s.Server.PutAboard(ben.LocalId, ship.Id, shape == PieceShape.Chest ? new(-1.6f, 0.05f, 3f) : Behind);
            s.Run(10);
            ben.UsePiece(Part(ship, shape));
            s.Run(10);
            Assert.Equal([BuildProblem.Private], _refused[ben]);
        }
        Assert.Equal((Burden.None, true), (ben.Predicted.Burden, ben.Chest == null));
        // Ann was never here, so it is five times as tough.
        var helm = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Helm);
        // It takes as much as in a house.
        s.Server.StrikePiece(helm.Id, Yard.Raiding!.Toughness(helm.Kind) / 2f);
        Assert.Equal(0.1, s.Server.WornOf(helm.Id), 0.001);
        // Without the post it is anyone's.
        s.Server.BreakPiece(post);
        s.Run(40);
        Assert.False(ship.Moored);
        s.Server.StrikePiece(helm.Id, Yard.Raiding.Toughness(helm.Kind, onShip: true) / 2f);
        Assert.Equal(0.6, s.Server.WornOf(helm.Id), 0.001);
        s.Server.PutAboard(ben.LocalId, ship.Id, Behind);
        s.Run(10);
        ben.UsePiece(helm.Id);
        s.Run(10);
        Assert.Equal(Burden.Helm, ben.Predicted.Burden);
        // A new post takes it out of Ben's hands.
        var at = Now(s, ship).Middle;
        s.Server.AddBuilding(at + new Vector3(7f, 0f, 6f), 0f, [(Yard.PieceOf(Yard.Find("wood_foundation"))!, default), (Yard.PieceOf(Yard.Find("mooring_post"))!, default)], "ann");
        s.Run(45);
        Assert.Equal((true, Burden.None), (ship.Moored, ben.Predicted.Burden));
    }

    [Fact]
    public void A_moored_ship_waits_for_its_owner_through_a_restart()
    {
        string path = Path.Combine(_folder, "moored.db");
        PieceKind Of(string id) => Yard.PieceOf(Yard.Find(id))!;
        for (int round = 0; round < 3; round++)
        {
            using var store = new Cloudwall.Storage.SqliteWorldStore(path);
            var s = new Session(Start, store, Yard);
            if (round == 0)
            {
                Launch(s, High, yaw: 0f);
                s.Server.AddBuilding(High + new Vector3(7f, 0f, 0f), 0f, [(Of("wood_foundation"), default), (Of("mooring_post"), default)], "ann");
                s.Run(40);
            }
            var ship = s.Server.Ships.Values.Single();
            s.Run(1);
            Assert.Equal((true, 0), (ship.Moored, ship.Tied));
            // As an older world may have it: far longer than others are left alone.
            ship.Empty = round == 0 ? 1e6 : ship.Empty;
            s.Server.SaveNow();
            s.Run(100);
            Assert.True(ship is { Moored: true, Tied: 0, Empty: < 60 });
            store.Flush();
        }
    }

    [Fact]
    public void Without_a_post_a_ship_comes_loose_after_a_day()
    {
        var (s, ship, post) = Harbor();
        s.Server.BreakPiece(post);
        s.Run(40);
        Assert.True(ship is { Moored: false, Tied: 0 });
        ship.Empty = 24 * 3600;
        s.Run(5);
        Assert.Equal(-1, ship.Tied);
    }

    [Fact]
    public void Only_a_post_of_the_same_people_moors_a_ship()
    {
        var (_, ship, _) = Harbor("ben");
        Assert.False(ship.Moored);
    }

    [Fact]
    public void A_post_tells_its_owner_where_their_ships_are()
    {
        var (s, ship, post) = Harbor();
        var stolen = Launch(s, High + new Vector3(300f, 0f, 0f));
        stolen.Tied = -1;
        Launch(s, High + new Vector3(-300f, 0f, 0f), "carl");
        ClientSession ann = Builder(s, "Ann"), ben = Builder(s, "Ben");
        IReadOnlyList<ShipSpot>? found = null;
        ann.ShipsFound += spots => found = spots;
        ben.ShipsFound += _ => Assert.Fail("Ben has no business with it");
        var at = s.Server.Builds!.Buildings.Values.Single().MiddleOf(PieceShape.Post, default);
        foreach (var c in new[] { ann, ben })
        {
            c.Teleport(at.X, at.Z + 1.2f);
            s.Run(20);
            c.UsePiece(post);
            s.Run(10);
        }
        Assert.Equal([(ship.Id, true, true), (stolen.Id, false, false)], found!.Select(f => (f.Id, f.Moored, f.Tied)));
        Assert.InRange(Vector3.Distance(found![1].At, Now(s, stolen).Middle), 0f, 1f);
        Assert.Equal([BuildProblem.Private], _refused[ben]);
    }

    [Fact]
    public void Shooting_at_a_ship_out_there_does_not_make_the_base_easier_to_raid()
    {
        var (s, ship, _) = Harbor();
        var far = Launch(s, High + new Vector3(300f, 0f, 0f));
        s.Server.StrikePiece(Part(far, PieceShape.Helm), 10f);
        var floor = s.Server.Builds!.Buildings.Values.Single().Pieces.Single(p => p.Shape == PieceShape.Foundation);
        s.Server.StrikePiece(floor.Id, Yard.Raiding!.Toughness(floor.Kind));
        Assert.Equal(0.2, s.Server.WornOf(floor.Id), 0.001);
    }
}
