using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed partial class FleetTests
{
    private static PieceKind PieceKindOf(string item) => Yard.PieceOf(Yard.Find(item))!;

    /// <summary>Makes a piece right there, and returns why that didn't work.</summary>
    private BuildProblem Make(Session s, ClientSession c, string item, Site site)
    {
        _refused[c].Clear();
        c.Place(site, PieceKindOf(item));
        s.Run(8);
        return _refused[c].FirstOrDefault();
    }

    [Fact]
    public void Pieces_of_ships_can_be_made_right_where_they_go_and_cost_what_they_are_made_of()
    {
        var s = new Session(Start, data: Yard);
        ClientSession ann = Builder(s, "Ann"), ben = Builder(s, "Ben");
        var spot = Flat(s);
        ann.Teleport(spot.X, spot.Z + 4f);
        ben.Teleport(spot.X + 1.5f, spot.Z + 4f);
        ann.GiveItem(Item("plank"), 11);
        ben.GiveItem(Item("plank"), 30);
        s.Run(20);
        int Planks(ClientSession c) => c.Pack.CountOf(Item("plank"));
        Assert.Equal(BuildProblem.Materials, Make(s, ann, "keel", Beside(s, spot)));
        ann.GiveItem(Item("plank"), 9);
        s.Run(6);
        Assert.Equal(BuildProblem.Unsupported, Make(s, ann, "wood_floor", Beside(s, spot)));
        Assert.Equal(BuildProblem.NotOnShips, Make(s, ann, "wood_foundation", Beside(s, spot)));
        Assert.Equal((0, 20), (s.Server.Ships.Count, Planks(ann)));
        Assert.Equal(BuildProblem.None, Make(s, ann, "keel", Beside(s, spot)));
        var ship = Assert.Single(s.Server.Ships.Values);
        Assert.Equal(("ann", 8), (ship.Owner, Planks(ann)));
        // What is refused costs nothing.
        Assert.Equal(BuildProblem.Private, Make(s, ben, "wood_floor", new Site(ship.Home.Id, new(1, 0, 0))));
        Assert.Equal(BuildProblem.Unsupported, Make(s, ann, "wood_floor", new Site(ship.Home.Id, new(2, 0, 1))));
        Assert.Equal((8, 30), (Planks(ann), Planks(ben)));
        Assert.Equal(BuildProblem.None, Make(s, ann, "wood_floor", new Site(ship.Home.Id, new(1, 0, 0))));
        Assert.Equal(BuildProblem.None, Make(s, ann, "wood_wall", new Site(ship.Home.Id, new(1, 0, 0))));
        Assert.Equal((3, 0), (ship.Home.Pieces.Count, Planks(ann)));

        // All of it comes back without a hammer while it is new, and half later.
        uint wall = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Wall).Id, floor = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Floor).Id;
        _refused[ben].Clear();
        ben.TakeDown(wall, apart: true);
        s.Run(8);
        Assert.Equal([BuildProblem.Private], _refused[ben]);
        ann.TakeDown(wall, apart: true);
        s.Run(8);
        Assert.Equal((2, 4), (ship.Home.Pieces.Count, Planks(ann)));
        long now = s.Server.Clock();
        s.Server.Clock = () => now + Yard.Building.FullRefundMinutes * 60 + 1;
        ann.TakeDown(floor, apart: true);
        s.Run(8);
        Assert.Equal((1, 6), (ship.Home.Pieces.Count, Planks(ann)));
        // Nor in the middle of a fight.
        s.Server.StrikePiece(ship.Home.Pieces.Single().Id, 1f);
        Assert.Equal(BuildProblem.JustHit, Make(s, ann, "wood_floor", new Site(ship.Home.Id, new(1, 0, 0))));
        s.Run((int)Yard.Raiding!.ShipMendWait + 1);
        Assert.Equal(BuildProblem.None, Make(s, ann, "wood_floor", new Site(ship.Home.Id, new(1, 0, 0))));
        // Nothing can be made with something on the shoulder.
        ann.GiveItem(Item("sail"), 1);
        s.Run(6);
        Assert.Equal(BuildProblem.HandsFull, Make(s, ann, "wood_floor", new Site(ship.Home.Id, new(1, 0, 0))));
    }

    [Fact]
    public void A_design_is_built_piece_by_piece_and_a_god_pays_nothing()
    {
        var s = new Session(Start, data: Yard);
        var ann = Builder(s, "Ann");
        var spot = Flat(s);
        ann.Teleport(spot.X, spot.Z + 4f);
        ann.SetGod(true);
        s.Run(20);
        var design = ShipDesign.Of("Raider", PirateShip.Plan(Yard)!, Yard.Hulls)!;
        Assert.Equal(PirateShip.Plan(Yard)!.Count, design.Pieces.Count);
        Assert.Equal(BuildProblem.None, Make(s, ann, "keel", Beside(s, spot)));
        var ship = Assert.Single(s.Server.Ships.Values);
        Assert.True(design.Begins(ship.Home));
        for (int left = 300; left > 0 && design.Missing(ship.Home).FirstOrDefault(m => ship.Home.Fits(m.Kind, m.At) == BuildProblem.None) is { Kind: { } kind, At: var at }; left--)
        {
            var middle = Beneath(s, ship).ToWorld(ship.Home.MiddleOf(kind.Shape, at));
            // Beside it, so that nobody stands where it goes
            ann.Teleport(middle.X + 4.5f, middle.Z);
            s.Run(4);
            Make(s, ann, kind.Item.Id, new Site(ship.Home.Id, at));
        }
        Assert.Empty(design.Missing(ship.Home));
        Assert.False(design.Begins(ship.Home));
        Assert.True(Yard.Ships!.Rise(ShipShape.Of(ship.Home)) > 0f);
        Assert.All(ann.Pack.Slots, i => Assert.True(i.Empty));
    }

    private static Placed Beneath(Session s, Ship ship) => ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames);
}
