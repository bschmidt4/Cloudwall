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

/// <summary>Faults that a review found.</summary>
public sealed partial class FleetTests
{
    private static bool Overlap(Session s, Ship a, Ship b)
    {
        Placed at = Now(s, a), there = Now(s, b);
        return a.Columns.Any(c => b.Columns.Any(o => there.ToWorld(o).Overlaps(at.ToWorld(c), 0f)));
    }

    [Fact]
    public void Whoever_jumps_beside_a_ship_that_passes_is_not_dragged_along()
    {
        var s = Sky();
        var ann = Enter(s, "ann");
        var spot = Open(s, 0f);
        ann.Teleport(spot.X, spot.Z);
        s.Run(60);
        var stood = s.Server.StateOf(ann.LocalId)!.Value.Position;
        // Its side passes 0.7 m from them.
        var ship = Launch(s, High, yaw: 0f);
        float beyond = -ship.Frame.Box.Least.X + 0.7f;
        s.Server.Lose(ship);
        ship = Launch(s, stood + new Vector3(beyond, 0.5f, 45f), yaw: 0f);
        ship.Steered = _ => new ShipWish(new(0f, 0f, -10f), 0f);
        bool beside = false;
        for (int i = 0; i < 300; i++)
        {
            Press(s, ann, 1, buttons: i % 30 < 15 ? Buttons.Jump : Buttons.None);
            var local = Now(s, ship).ToLocal(s.Server.StateOf(ann.LocalId)!.Value.Position);
            beside |= ship.Frame.Contains(local, alreadyAboard: false) && !s.Server.StateOf(ann.LocalId)!.Value.Grounded;
        }
        Assert.True(beside);
        var after = s.Server.StateOf(ann.LocalId)!.Value;
        Assert.Equal((ushort)0, after.Frame);
        Assert.InRange(new Vector2(after.Position.X - stood.X, after.Position.Z - stood.Z).Length(), 0f, 0.3f);
    }

    [Fact]
    public void Nobody_can_build_their_ship_into_the_base_of_someone_else()
    {
        var s = new Session(Start, data: Yard);
        ClientSession ann = Builder(s, "Ann"), ben = Builder(s, "Ben");
        var spot = Flat(s);
        ben.Teleport(spot.X, spot.Z - 9f);
        ann.Teleport(spot.X + 3f, spot.Z + 5f);
        s.Run(20);
        var corner = spot + new Vector3(-1.5f, 0f, -9f);
        corner.Y = Enumerable.Range(0, 16).Max(i => s.Map.HeightAt(corner.X + i % 4, corner.Z + i / 4)) + 0.2f;
        Assert.Equal(BuildProblem.None, Build(s, ben, "wood_foundation", new Site(0, default, corner)));
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", Beside(s, spot + new Vector3(0f, 0f, 7f))));
        var ship = Assert.Single(s.Server.Ships.Values);
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", new Site(ship.Home.Id, new(0, 0, 1))));
        Assert.Equal(BuildProblem.None, Build(s, ann, "keel", new Site(ship.Home.Id, new(0, 0, -1))));
        Assert.Equal(BuildProblem.Claimed, Build(s, ann, "keel", new Site(ship.Home.Id, new(0, 0, -2))));
        // The ground under it is protected as that under a house is.
        Vector3 under = Now(s, ship).Middle;
        Assert.True(s.Map.BuiltAbove!((int)MathF.Floor(under.X), (int)MathF.Floor(under.Z)));
        Assert.False(s.Map.BuiltAbove((int)MathF.Floor(under.X) + 12, (int)MathF.Floor(under.Z)));
        s.Server.Lose(ship);
        Launch(s, under + new Vector3(0f, 20f, 0f));
        Assert.False(s.Map.BuiltAbove((int)MathF.Floor(under.X), (int)MathF.Floor(under.Z)));
    }

    [Fact]
    public void A_ship_that_leaves_the_place_where_people_arrive_still_stops_before_other_things()
    {
        var s = Sky();
        var start = s.Map.Land.Starts[0];
        Vector3 At(float far) => new(start.X + far, s.Map.HeightAt(start.X, start.Z) + 90f, start.Z);
        float peace = Data.Combat!.Peace;
        Ship ship = Launch(s, At(peace + 2f), yaw: -MathF.PI / 2f), other = Launch(s, At(peace + 19f), "ben", 0f);
        (ship.Tied, ship.Careful, ship.Steered) = (-1, true, _ => new ShipWish(new(0f, 0f, -8f), 0f));
        for (int i = 0; i < 300; i++)
        {
            s.Run(1);
            Assert.False(Overlap(s, ship, other));
        }
        Assert.True(Now(s, ship).Middle.X > start.X + peace + 2.5f);
        Assert.Equal(default, Now(s, ship).Speed);
    }

    [Fact]
    public void Tying_up_does_not_drive_a_ship_into_what_it_is_tied_to()
    {
        var s = Sky();
        var ship = Launch(s, Open(s, 12f));
        var ann = Captain(s, ship);
        (ship.Tied, ship.Careful, ship.Steered) = (-1, true, _ => new ShipWish(new(0f, -1.9f, 0f), 0f));
        while (Clearance(s, ship) > 1.6f)
            s.Run(1);
        ann.TieShip();
        while (ship.Tied < 0)
            s.Run(1);
        ship.Steered = null;
        s.Run(60);
        Assert.Equal(default, Now(s, ship).Speed);
        Assert.InRange(Clearance(s, ship), 0f, 1.6f);
    }

    [Fact]
    public void A_throttle_that_was_pushed_while_the_ship_was_too_heavy_does_not_untie_it_later()
    {
        var s = Sky();
        var ship = Launch(s, Open(s, 60f));
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 9));
        var ann = Captain(s, ship);
        for (int i = 0; i < 20; i++)
            s.Objects.DropAboard(ship.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("iron"), 50)]);
        s.Run(30);
        Press(s, ann, 75, y: 1f);
        Assert.Equal((0, 0f), (ship.Tied, ship.Throttle));
        s.Run(10);
        s.Objects.LoseAboard(ship.Id);
        s.Run(90);
        Assert.Equal((0, 0f), (ship.Tied, ship.Throttle));
        Press(s, ann, 20, y: 1f);
        Assert.Equal(-1, ship.Tied);
    }

    [Fact]
    public void A_ship_that_touches_an_island_can_still_climb_off_it_and_gives_way_to_what_is_tied_to_one()
    {
        var s = AboardTests.Start(null, seed: 4);
        s.Control = c => _keys.GetValueOrDefault(c);
        var island = s.Server.Islands!.All.Values.Where(i => !i.Shape.Far).MinBy(i => i.Id)!;
        Vector3 Off(Ship ship) => Now(s, ship).Middle - s.Server.Frames.At(island.Id, s.Server.CurrentTick).Middle;
        float half = island.Shape.Radius * 0.4f, top = island.Shape.GroundAt(half, 0f);
        var ship = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + new Vector3(half, top + 0.5f, 0f));
        var ann = Captain(s, ship);
        ship.Tied = -1;
        Vector3 before = Off(ship);
        Press(s, ann, 90, buttons: Buttons.Jump);
        Assert.True(Off(ship).Y > before.Y + 3f);
        Assert.InRange(new Vector2(Off(ship).X - before.X, Off(ship).Z - before.Z).Length(), 0f, 3f);

        var away = new Vector3(0f, -4f, island.Shape.Radius + 40f);
        Ship tied = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + away, yaw: 0f), loose = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + away + new Vector3(0f, 0f, 7f), yaw: 0f);
        (tied.Tied, loose.Tied) = (island.Id, -1);
        Assert.True(Overlap(s, loose, tied));
        s.Run(300);
        Assert.False(Overlap(s, loose, tied));
    }

    [Fact]
    public void A_figurehead_that_someone_carries_off_a_ship_onto_an_island_can_be_put_down_there()
    {
        var s = AboardTests.Start(null, seed: 4);
        s.Control = c => _keys.GetValueOrDefault(c);
        var island = s.Server.Islands!.All.Values.Where(i => !i.Shape.Far).MinBy(i => i.Id)!;
        var place = new Vector3(0f, island.Shape.GroundAt(0f, 0f) + 6f, 0f);
        var ship = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + place, yaw: 0f);
        var ann = Aboard(s, ship, "ann", new(3f, 0.05f, 2f));
        ann.GiveItem(Item("found_figurehead"), 1);
        s.Run(10);
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
        // Far enough off its side that it does not stay aboard
        s.Server.PutAboard(ann.LocalId, island.Id, s.Server.Frames.At(island.Id, s.Server.CurrentTick).ToLocal(Now(s, ship).ToWorld(new Vector3(13f, 0f, 2f))));
        s.Run(5);
        Assert.Equal((Burden.Shoulder, island.Id), (ann.Predicted.Burden, ann.Predicted.Frame));
        ann.PutDown();
        s.Run(10);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        var figures = s.Objects.Ids.Where(id => s.Objects.ContentsOf(id)?.Any(i => i.Item == Item("found_figurehead")) == true).ToList();
        Assert.True(figures.Count == 1 && s.Objects.FrameOf(figures[0]) == island.Id, $"{figures.Count} on {string.Join(" ", figures.Select(k => s.Objects.FrameOf(k)))}, not on {island.Id}, ship {ship.Id}, she is at {ann.Predicted.Position}");
    }
}
