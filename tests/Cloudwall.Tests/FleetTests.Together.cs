using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Pirates who fly together: a large ship and small ones beside it.</summary>
public sealed partial class FleetTests
{
    [Fact]
    public void Small_ships_keep_beside_the_large_one_and_none_of_them_fight_each_other()
    {
        var s = Wild();
        // Without anyone around they would be gone after a while. This one has nothing that they want.
        var (at, away) = Beyond(s, 700f);
        Sailor(s, Carrier(s, at + away * 260f, rich: false), "Ann", new(3f, 0.05f, 2f));
        var large = s.Server.AddFleet(at, 0f, "man-of-war-1", "cutter-1", "schooner-2")!;
        Assert.Equal(3, s.Server.FleetOf(large.Id).Count);
        Assert.Equal(large.Id, s.Server.FleetOf(large.Id)[0]);
        var start = Now(s, large).Middle;
        float went = 0f;
        for (int i = 0; i < 90; i++)
        {
            s.Run(30);
            Assert.Equal(3, s.Server.PirateShips.Count());
            Assert.All(s.Server.PirateShips, id => Assert.Equal(0, s.Server.PreyOf(id)));
            // Also while the large one turns around, and none of them pushes the others higher and higher.
            foreach (ushort id in s.Server.FleetOf(large.Id).Skip(1))
                Assert.InRange(Apart(s, large, s.Server.Ships[id]), 10f, 125f);
            Assert.InRange(Now(s, large).Middle.Y, start.Y - 25f, start.Y + 25f);
            // By the end it may be back where it came from.
            went = MathF.Max(went, Vector3.Distance(start, Now(s, large).Middle));
        }
        Assert.True(went > 100f, $"it went only {went:0} m");
        foreach (ushort id in s.Server.FleetOf(large.Id).Skip(1))
            Assert.InRange(Apart(s, large, s.Server.Ships[id]), 15f, 125f);
        // Someone else is no friend of any of them.
        var other = s.Server.AddPirates(Now(s, large).Middle + new Vector3(0f, 0f, 130f), 0f)!;
        s.Run(90);
        Assert.Equal(large.Id, s.Server.FleetOf(large.Id)[0]);
        Assert.Contains(s.Server.FleetOf(large.Id), id => s.Server.PreyOf(id) == other.Id);
    }

    [Fact]
    public void One_who_is_a_little_ahead_of_its_place_slows_down_instead_of_turning_around()
    {
        var me = new Placed(Vector3.Zero, 0f, new Vector3(0f, 0f, -6f), 0f);
        var course = Cloudwall.Server.Captain.Along(me, new Vector3(0f, 0f, 45f), new Vector3(0f, 0f, -6f), 0f, new Vector3(-42f, 0f, 31f), 34f);
        Assert.InRange(MathF.Abs(course.Heading), 0f, 0.4f);
        Assert.InRange(course.Speed, -1f, 2f);
        // One that is behind hurries.
        Assert.True(Cloudwall.Server.Captain.Along(me, new Vector3(0f, 0f, -45f), new Vector3(0f, 0f, -6f), 0f, new Vector3(-42f, 0f, -59f), 34f).Speed > 9f);
    }

    [Fact]
    public void They_all_hunt_the_same_ship_and_do_not_shoot_each_other()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 700f);
        var ship = Carrier(s, at);
        var ann = Sailor(s, ship, "Ann", new(3f, 0.05f, 2f));
        var large = s.Server.AddFleet(at + away * 180f, MathF.PI / 2f, "corsair-1", "cutter-1", "cutter-2")!;
        var fleet = s.Server.FleetOf(large.Id).ToList();
        s.Run(90);
        Assert.All(fleet, id => Assert.Equal(ship.Id, s.Server.PreyOf(id)));
        Assert.Equal(3, ann.Hunters);
        var whole = fleet.ToDictionary(id => id, id => s.Server.Ships[id].Home.Pieces.Count);
        s.Run(60 * 30);
        // What they hit is the other ship, and not one of their own.
        Assert.All(fleet, id => Assert.True(!s.Server.Ships.TryGetValue(id, out var its) || its.Home.Pieces.Count >= whole[id] - 2, $"{id} lost {whole[id] - s.Server.Ships[id].Home.Pieces.Count} pieces"));
    }

    [Fact]
    public void Once_the_large_one_is_beaten_the_others_go_on_without_it()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 700f);
        var ship = Carrier(s, at);
        var ann = Sailor(s, ship, "Ann", new(3f, 0.05f, 2f));
        var large = s.Server.AddFleet(at + away * 180f, MathF.PI / 2f, "corsair-1", "cutter-1", "cutter-2")!;
        s.Run(60);
        Slay(s, large);
        s.Run(30);
        Assert.Contains(PirateNews.Beaten, _told[ann]);
        Assert.Equal(2, s.Server.PirateShips.Count());
        ushort next = s.Server.PirateShips.First();
        Assert.Equal(2, s.Server.FleetOf(next).Count);
        Slay(s, s.Server.Ships[next]);
        s.Run(30);
        Assert.Empty(s.Server.FleetOf(Assert.Single(s.Server.PirateShips)));
    }

    [Fact]
    public void After_a_restart_they_still_fly_together()
    {
        string path = Path.Combine(_folder, "fleet.db");
        ushort large;
        using (var store = new SqliteWorldStore(path))
        {
            var s = Wild(store);
            large = s.Server.AddFleet(Beyond(s, 700f).At, 0f, "man-of-war-3", "cutter-1", "cutter-4")!.Id;
            s.Run(40);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = Wild(store);
            Enter(s, "Ann");
            s.Run(40);
            Assert.Equal(3, s.Server.FleetOf(large).Count);
            Assert.Equal(large, s.Server.FleetOf(large)[0]);
        }
    }

    [Fact]
    public void Fleets_are_led_by_a_large_ship_and_come_more_often_to_more_people()
    {
        var dice = new Random(5);
        int Fleets(int people) => Enumerable.Range(0, 1000).Count(_ => PirateFleet.PickAll(people, dice).Length > 1);
        Assert.InRange(Fleets(1), 120, 240);
        Assert.InRange(Fleets(6), 400, 560);
        for (int i = 0; i < 200; i++)
        {
            var names = PirateFleet.Together(1 + i % 6, dice).Select(PirateFleet.KindOf).ToList();
            Assert.InRange(names.Count, 2, 4);
            Assert.True(names[0] is "corsair" or "man-of-war");
            Assert.All(names.Skip(1), n => Assert.True(n is "cutter" or "schooner"));
        }
    }
}
