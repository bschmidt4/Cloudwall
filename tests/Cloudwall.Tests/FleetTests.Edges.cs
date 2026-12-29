using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed partial class FleetTests
{
    private const float VoidAt = -850f;

    /// <summary>A place over land where nothing stands in the way, far from where people arrive.</summary>
    private static Vector3 Open(Session s, float above) => Enumerable.Range(0, 400)
        .Select(i => new Vector2(MathF.Cos(i * 2.4f), MathF.Sin(i * 2.4f)) * (60f + i * 1.5f))
        .Where(at => s.Map.Land.Starts.All(p => Vector2.Distance(new(p.X, p.Z), at) > 140f) && Enumerable.Range(0, 81).All(k => float.IsFinite(s.Map.HeightAt(at.X + (k % 9 - 4) * 10f, at.Y + (k / 9 - 4) * 10f))))
        .Select(at => new Vector3(at.X, s.Map.HeightAt(at.X, at.Y) + above, at.Y)).First();

    /// <summary>How far the lowest part of a hull is over the ground or water, where that is least.</summary>
    private static float Clearance(Session s, Ship ship)
    {
        var at = Now(s, ship);
        return ship.Columns.SelectMany(c => new[] { -1.4f, 0f, 1.4f }.SelectMany(x => new[] { -1.4f, 0f, 1.4f }.Select(z => at.ToWorld(c.Center + new Vector3(x, -c.Size.Y / 2f, z)))))
            .Min(p => p.Y - MathF.Max(s.Map.HeightAt(p.X, p.Z), s.Map.Land.WaterAt(p.X, p.Z, out _) is var water && float.IsFinite(water) ? water : float.MinValue));
    }

    [Fact]
    public void A_ship_that_comes_down_lies_on_the_ground_and_can_be_tied_up_there_and_flown_off_again()
    {
        var s = Sky();
        var ship = Launch(s, Open(s, 25f));
        var ann = Captain(s, ship);
        Assert.False(ann.StateOf(ship.Id).Shore);
        // It hung there as if it were tied up. After that there is nothing near.
        ann.TieShip();
        s.Run(8);
        Assert.Equal((-1, 0), (ship.Tied, _refused[ann].Count));
        ann.TieShip();
        s.Run(30);
        Assert.Equal(-1, ship.Tied);
        Assert.Equal([BuildProblem.NoShore], _refused[ann]);
        Press(s, ann, 700, buttons: Buttons.Drop);
        Assert.InRange(Clearance(s, ship), -0.05f, 1.5f);
        Assert.Equal((default, -1), (Now(s, ship).Speed, ship.Tied));
        int legs = ship.Frame.Legs.Count;
        Press(s, ann, 200, buttons: Buttons.Drop);
        Assert.Equal(default, Now(s, ship).Speed);
        Assert.InRange(ship.Told.Count, 0, 1);

        s.Run(30);
        Assert.True(ann.StateOf(ship.Id).Shore);
        ann.TieShip();
        s.Run(60);
        Assert.Equal((0, true), (ship.Tied, ann.StateOf(ship.Id).Tied));
        // One that is tied up stays there, whatever is put into it.
        for (int i = 0; i < 20; i++)
            s.Objects.DropAboard(ship.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("iron"), 50)]);
        var lies = Now(s, ship).Middle;
        s.Run(200);
        Assert.Equal(lies, Now(s, ship).Middle);
        s.Objects.LoseAboard(ship.Id);
        s.Run(30);
        Press(s, ann, 150, buttons: Buttons.Jump);
        Assert.Equal(-1, ship.Tied);
        Assert.True(Clearance(s, ship) > 5f);
        Assert.True(legs > 0);
    }

    [Fact]
    public void Ships_stop_before_they_run_into_the_ground_or_each_other_and_can_get_away()
    {
        var s = Sky();
        Vector3 at = Open(s, 60f);
        Ship ship = Launch(s, at, yaw: 0f), other = Launch(s, at + new Vector3(2f, 1f, -90f), "ben", 1f);
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 9));
        var ann = Captain(s, ship);
        Press(s, ann, 75, y: 1f);
        float nearest = float.MaxValue;
        for (int i = 0; i < 900; i++)
        {
            s.Run(1);
            Placed a = Now(s, ship), b = Now(s, other);
            Assert.DoesNotContain(ship.Columns, c => other.Columns.Any(o => b.ToWorld(o).Overlaps(a.ToWorld(c), 0f)));
            nearest = MathF.Min(nearest, Vector3.Distance(a.Middle, b.Middle));
        }
        Assert.InRange(nearest, 3f, 20f);
        Assert.Equal((default, 1f), (Now(s, ship).Speed, ship.Throttle));
        Assert.Equal(at + new Vector3(2f, 1f, -90f), Now(s, other).Middle);
        // Over it
        Press(s, ann, 200, buttons: Buttons.Jump);
        s.Run(200);
        Assert.True(Now(s, ship).Middle.Z < at.Z - 120f);
    }

    [Fact]
    public void No_ship_gets_over_the_place_where_new_players_arrive_or_too_far_out()
    {
        var s = Sky();
        var start = s.Map.Land.Starts[0];
        float peace = Data.Combat!.Peace;
        // Whatever way it comes from
        for (int i = 0; i < 3; i++)
        {
            float yaw = i * 2.1f;
            var from = new Vector3(start.X, s.Map.HeightAt(start.X, start.Z) + 90f, start.Z) + new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw)) * (peace + 60f);
            var ship = Launch(s, from, yaw: yaw);
            (ship.Tied, ship.Careful, ship.Steered) = (-1, true, _ => new ShipWish(new(0f, 0f, -12f), 0f));
            float nearest = float.MaxValue;
            for (int k = 0; k < 600; k++)
            {
                s.Run(1);
                nearest = MathF.Min(nearest, new Vector2(Now(s, ship).Middle.X - start.X, Now(s, ship).Middle.Z - start.Z).Length());
            }
            Assert.InRange(nearest, peace, peace + 25f);
            Assert.Equal(default, Now(s, ship).Speed);
            s.Server.Lose(ship);
        }
        float edge = s.Map.Land.EdgeRadius(1f, 0f);
        var far = Launch(s, new Vector3(edge + 2950f, 50f, 0f), yaw: -MathF.PI / 2f);
        (far.Tied, far.Careful, far.Steered) = (-1, true, _ => new ShipWish(new(0f, 0f, -12f), 0f));
        s.Run(600);
        Assert.InRange(Now(s, far).Middle.X, edge + 2960f, edge + 3010f);
        far.Steered = _ => new ShipWish(new(0f, 0f, 12f), 0f);
        s.Run(600);
        Assert.True(Now(s, far).Middle.X < edge + 2900f);
    }

    [Fact]
    public void Whatever_is_aboard_is_lost_with_a_ship_that_falls_into_the_void()
    {
        var s = Sky();
        float edge = s.Map.Land.EdgeRadius(1f, 0f);
        var ship = Launch(s, new Vector3(edge + 400f, VoidAt + 6f, 0f));
        var ann = Captain(s, ship);
        s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("iron"), 7));
        for (int i = 0; i < 20; i++)
            s.Objects.DropAboard(ship.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("iron"), 50)]);
        s.Run(100);
        Assert.Single(s.Server.Ships);
        int iron = All(s, "iron");
        Assert.Equal(1007, iron);
        ship.Tied = -1;
        s.Run(300);
        Assert.Empty(s.Server.Ships);
        Assert.Equal(0, All(s, "iron"));
        Assert.Equal((ushort)0, s.Server.StateOf(ann.LocalId)!.Value.Frame);
        Assert.Null(ann.Frames.Ship(ship.Id));
    }

    [Fact]
    public void Every_part_of_an_island_stops_a_hull()
    {
        var random = new Random(3);
        for (uint seed = 1; seed <= 12; seed++)
        {
            var shape = IslandShape.Of(seed, seed % 3 == 0 ? 130f : 30f + seed * 3f);
            int missed = 0;
            for (int i = 0; i < 500; i++)
            {
                // Some point of its surface is inside of the box, at least half a meter deep.
                int t = random.Next(shape.Indices.Length / 3) * 3;
                Vector3 a = shape.Vertices[shape.Indices[t]], b = shape.Vertices[shape.Indices[t + 1]], c = shape.Vertices[shape.Indices[t + 2]];
                float u = random.NextSingle(), v = random.NextSingle() * (1f - u);
                var size = new Vector3(2.9f, 2.9f + random.NextSingle() * 6f, 2.9f);
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, random.NextSingle() * MathF.Tau);
                var inside = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * (size - new Vector3(1f));
                missed += shape.Meets(new SolidBox(a + (b - a) * u + (c - a) * v - Vector3.Transform(inside, turn), size, turn)) ? 0 : 1;
                // Nothing over it or below it does.
                float x = (random.NextSingle() - 0.5f) * 2f * shape.Radius, z = (random.NextSingle() - 0.5f) * 2f * shape.Radius;
                Assert.False(shape.Meets(new SolidBox(new Vector3(x, shape.Highest + 2f, z), new Vector3(3f), turn)));
                Assert.False(shape.Meets(new SolidBox(new Vector3(x, shape.Radius * -1f - 2f, z), new Vector3(3f), turn)));
            }
            Assert.Equal(0, missed);
        }
    }

    [Fact]
    public void A_ship_can_be_tied_to_an_island_and_is_let_go_when_that_falls()
    {
        var s = AboardTests.Start(null, seed: 4);
        s.Control = c => _keys.GetValueOrDefault(c);
        var island = s.Server.Islands!.All.Values.Where(i => !i.Shape.Far).MinBy(i => i.Id)!;
        Vector3 Beside() => Now(s, s.Server.Ships.Values.Single(o => o.Owner == "ann")).Middle - s.Server.Frames.At(island.Id, s.Server.CurrentTick).Middle;
        float yaw = 0.7f;
        var away = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        var ship = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + away * (island.Shape.Radius + 40f) - new Vector3(0f, 4f, 0f), yaw: yaw);
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 9));
        var ann = Captain(s, ship);
        Press(s, ann, 60, y: 1f);
        s.Run(500);
        Assert.InRange(Beside().Length(), island.Shape.Radius * 0.5f, island.Shape.Radius + 15f);
        Assert.True(ann.StateOf(ship.Id).Shore);
        ann.TieShip();
        s.Run(60);
        Assert.Equal((int)island.Id, ship.Tied);
        var beside = Beside();
        s.Run(300);
        Assert.InRange(Vector3.Distance(beside, Beside()), 0f, 0.001f);

        s.Server.DropIslands(s.Server.CurrentTick + 60);
        float high = Now(s, ship).Middle.Y;
        s.Run(300);
        Assert.Equal(-1, ship.Tied);
        Assert.InRange(Now(s, ship).Middle.Y, high - 1f, high + 1f);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
    }

    [Fact]
    public void A_ship_that_everyone_left_begins_to_sink_after_a_while_unless_it_is_tied_up()
    {
        var s = Sky();
        Vector3 at = Open(s, 60f);
        Ship loose = Launch(s, at), tied = Launch(s, at + new Vector3(40f, 0f, 0f));
        loose.Tied = -1;
        s.Run(300);
        Assert.Equal(at, Now(s, loose).Middle);
        (loose.Empty, tied.Empty) = (601, 601);
        s.Run(600);
        Assert.InRange(at.Y - Now(s, loose).Middle.Y, 0.8f, 1.05f);
        Assert.Equal(at.Y, Now(s, tied).Middle.Y);
    }
}
