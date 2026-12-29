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

/// <summary>Ballistas whose bolts tie ships together, and pirates who come aboard over the rope.</summary>
public sealed partial class FleetTests
{
    private static BallistaRules Harpoons => Data.Ballista!;

    /// <summary>Two ships in the air beside each other, with Ann at a loaded ballista on the first and Ben aboard the other.</summary>
    private (Session S, Ship Hers, Ship His, ClientSession Ann, ClientSession Ben, Piece Ballista) Pair(float apart, params (string Item, Place At)[] more)
    {
        var s = Sky();
        Ship hers = Armed(s, [("ship_ballista", new Place(1, 0, 1, 3)), .. more]), his = Launch(s, High + new Vector3(apart, 4f, 5f), "ben");
        hers.Afloat = his.Afloat = true;
        var ann = Aboard(s, hers, "Ann", AtCannon);
        var ben = Aboard(s, his, "Ben", new(0f, 0.05f, 3f));
        ann.GiveItem(Item("harpoon"), 2);
        s.Run(6);
        var ballista = hers.Home.Pieces.Single(p => p.Shape == PieceShape.Ballista);
        ann.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.Aims.LoadTicks + 12);
        Assert.True(ballista.Open);
        Assert.Equal(1, ann.Pack.CountOf(Item("harpoon")));
        return (s, hers, his, ann, ben, ballista);
    }

    private static void Shoot(Session s, ClientSession ann, Ship hers, Ship his, Piece ballista)
    {
        var target = his.Home.Pieces.Where(p => p.Shape == PieceShape.Keel).Select(p => Now(s, his).ToWorld(his.Home.MiddleOf(p) - new Vector3(0f, 0.2f, 0f))).MinBy(p => Vector3.Distance(p, Now(s, hers).Middle));
        var (yaw, pitch) = Harpoons.Aims.Towards(ShipCannon.Middle(hers.Home, ballista), Now(s, hers).ToLocal(target));
        ann.UseShipCannon(ballista.Id, fires: true, yaw, pitch);
    }

    private static float Gap(Session s, Ship a, Ship b) => ShipRope.Between(a.Columns, Now(s, a), b.Columns, Now(s, b)).Gap;

    [Fact]
    public void A_bolt_ties_two_ships_together_and_pulls_them_side_by_side()
    {
        var (s, hers, his, ann, ben, ballista) = Pair(40f);
        Vector3 before = Now(s, his).Middle;
        Shoot(s, ann, hers, his, ballista);
        s.Run(10);
        // There is a rope behind it from the first moment.
        Assert.Contains(ann.Ropes, r => r.Arrow != 0 && r.From == hers.Id);
        s.Run(35);
        var rope = Assert.Single(s.Server.Ropes);
        Assert.Equal((hers.Id, his.Id), (rope.From, rope.To));
        Assert.Equal(rope, Assert.Single(ben.Ropes));
        Assert.Equal(rope, Assert.Single(ann.Ropes));
        // Its tip is through the wall, and the tail with the rope outside.
        Assert.True(Vector3.Distance(rope.Tail, Now(s, his).ToLocal(Now(s, hers).Middle)) < Vector3.Distance(rope.At, Now(s, his).ToLocal(Now(s, hers).Middle)));
        s.Run(30 * 30);
        Assert.InRange(Gap(s, hers, his), 0.2f, GameServer.RopeGap + 0.9f);
        Assert.Equal(Now(s, hers).Middle.Y, Now(s, his).Middle.Y, 0.6f);
        Assert.True(Vector3.Distance(before, Now(s, his).Middle) > 5f, "only one of them moved");
        Assert.Equal((hers.Id, his.Id), (ann.Predicted.Frame, ben.Predicted.Frame));
        // The other can't get away.
        float far = Apart(s, hers, his);
        his.Steered = _ => new ShipWish(new Vector3(0f, 0f, -8f), 0f);
        s.Run(10 * 30);
        Assert.InRange(Apart(s, hers, his), 0f, far + 8f);
    }

    [Fact]
    public void Whoever_was_hit_can_cut_the_rope_and_the_bolt_stays()
    {
        var (s, hers, his, ann, ben, ballista) = Pair(30f);
        Shoot(s, ann, hers, his, ballista);
        s.Run(45);
        var rope = Assert.Single(s.Server.Ropes);
        // Not from the other end of the ship.
        ben.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.CutTicks + 12);
        bool far = ShipRope.ReachTo(ben.Predicted.Position, rope.Tail, Now(s, his).ToLocal(Now(s, hers).Middle)) > ShipRope.Reach + 1f;
        Assert.Equal(far, s.Server.Ropes.Any());
        Assert.True(far, "he stood beside it by chance");
        s.Server.PutAboard(ben.LocalId, his.Id, new(rope.At.X < 0f ? -3.6f : 3.6f, 0.05f, rope.At.Z));
        s.Run(6);
        ben.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(4);
        Assert.NotNull(ben.Making);
        Assert.NotEmpty(s.Server.Ropes);
        s.Run(Harpoons.CutTicks + 8);
        Assert.Empty(s.Server.Ropes);
        Assert.Equal(1, s.Server.BoltsIn(his.Id));
        var left = Assert.Single(ben.Ropes);
        Assert.True(left is { Holds: false, Gone: false, From: 0 } && left.To == his.Id && left.At == rope.At);
        // Whoever comes later sees it as well.
        var eve = Aboard(s, his, "Eve", new(0f, 0.05f, 0f));
        s.Run(30);
        Assert.Equal(left, Assert.Single(eve.Ropes));
        // It is gone with what it sticks in.
        foreach (var piece in his.Home.Pieces.Where(p => p.Shape is PieceShape.Keel or PieceShape.Floor).ToList())
            if (his.Hull.Find(piece.Id) != null && his.Home.Pieces.Count > 8 && his.Home.BoxesOf(piece).Min(b => b.DistanceTo(rope.At)) < 0.5f)
                s.Server.BreakPiece(piece.Id);
        s.Run(10);
        Assert.Empty(ben.Ropes);
        // And she can load another one.
        ann.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.Aims.LoadTicks + 12);
        Assert.True(ballista.Open);
    }

    [Fact]
    public void A_bolt_that_hits_nothing_leaves_nothing_behind()
    {
        var (s, hers, _, ann, ben, ballista) = Pair(40f);
        ann.UseShipCannon(ballista.Id, fires: true, ShipCannon.Straight(ballista), 0.5f);
        s.Run(5);
        Assert.NotEmpty(ann.Ropes);
        s.Run(120);
        Assert.Empty(ann.Ropes);
        Assert.Empty(ben.Ropes);
        Assert.Empty(s.Server.Ropes);
        Assert.Equal(hers.Id, ann.Predicted.Frame);
    }

    private static void ShootAt(Session s, ClientSession ann, Ship hers, Piece ballista, Vector3 target)
    {
        var (yaw, pitch) = Harpoons.Aims.Towards(ShipCannon.Middle(hers.Home, ballista), Now(s, hers).ToLocal(target));
        ann.UseShipCannon(ballista.Id, fires: true, yaw, pitch);
    }

    [Fact]
    public void A_bolt_bursts_balloons_and_flies_on()
    {
        var (s, hers, his, ann, _, ballista) = Pair(30f);
        var balloon = his.Home.Pieces.Where(p => p.Shape == PieceShape.Balloon).MinBy(p => Vector3.Distance(Now(s, his).ToWorld(his.Home.MiddleOf(p)), Now(s, hers).Middle))!;
        int before = his.Home.Pieces.Count(p => p.Shape == PieceShape.Balloon);
        ShootAt(s, ann, hers, ballista, Now(s, his).ToWorld(his.Home.MiddleOf(balloon)));
        s.Run(60);
        Assert.DoesNotContain(balloon, his.Home.Pieces);
        Assert.True(his.Home.Pieces.Count(p => p.Shape == PieceShape.Balloon) < before);
    }

    [Fact]
    public void A_bolt_goes_through_people_who_then_hang_beside_the_ship()
    {
        var (s, hers, his, ann, ben, ballista) = Pair(30f);
        int corrections = 0;
        ShootAt(s, ann, hers, ballista, Now(s, his).ToWorld(ben.Predicted.Position + new Vector3(0f, 1.1f, 0f)));
        s.Run(30);
        Assert.InRange(ben.Vitals!.Value.Health, 1f, 99f);
        Assert.True(ben.Predicted.Speared > 0, $"{ben.Predicted.Position} on {ben.Predicted.Frame}");
        Assert.Contains(ann.Ropes, r => r.Who == ben.LocalId && r.From == hers.Id);
        for (int i = 0; i < 6 * 30; i++)
        {
            s.Run(1);
            corrections += ben.VisualOffset.Length() > 0.3f ? 1 : 0;
        }
        Assert.True(ben.Predicted.Speared > 0);
        Assert.InRange(corrections, 0, 10);
        Assert.Single(ann.Ropes);
        // Over nothing, close to the ship, and below what holds the rope
        Vector3 hangs = Now(s, hers).ToLocal(ben.Here), goal = ShipRope.Goal(hers.Home, ballista);
        Assert.InRange(goal.Y - hangs.Y, 1f, 5f);
        Assert.InRange(Vector3.Distance(hangs with { Y = 0f }, goal with { Y = 0f }), 0f, 1.5f);
        Assert.InRange(ben.Vitals!.Value.Health, 1f, 99f);
        // Pulling it out hurts, takes a while, and leaves them with the bolt.
        float health = ben.Vitals!.Value.Health;
        ben.UseShipCannon(ballista.Id, fires: true, 0f, 0f);
        s.Run(Harpoons.CutTicks + 6);
        Assert.True(ben.Predicted.Speared > 0);
        Assert.NotNull(ben.Making);
        s.Run(Harpoons.CutTicks + 10);
        Assert.Equal(0, ben.Predicted.Speared);
        Assert.Equal(1, ben.Pack.CountOf(Item("harpoon")));
        Assert.True(ben.Vitals!.Value.Health < health - 5f);
        Assert.Empty(ann.Ropes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_hangs_falls_once_the_rope_is_cut(bool bySelf)
    {
        var (s, hers, his, ann, ben, ballista) = Pair(45f);
        ShootAt(s, ann, hers, ballista, Now(s, his).ToWorld(ben.Predicted.Position + new Vector3(0f, 1.1f, 0f)));
        for (int i = 0; i < 60 && ben.Predicted.Speared == 0; i++)
            s.Run(1);
        Assert.True(ben.Predicted.Speared > 0);
        s.Run(4 * 30);
        Assert.True(ben.Predicted.Speared > 0);
        float height = ben.Here.Y;
        // She has the other end beside her.
        (bySelf ? ben : ann).UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.CutTicks + 10);
        Assert.Equal(0, ben.Predicted.Speared);
        Assert.Empty(s.Server.Ropes);
        Assert.Empty(ann.Ropes);
        s.Run(40);
        Assert.True(ben.Here.Y < height - 5f, "they did not fall");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_of_a_crew_hangs_there_and_climbs_up_unless_dropped(bool dropped)
    {
        var s = Wild();
        var at = Beyond(s, 600f).At;
        var hers = s.Server.Launch(Small.Append((Item: "ship_ballista", At: new Place(1, 0, 1, 3))).Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), at, 0f, "ann");
        (hers.Tied, hers.Afloat) = (-1, true);
        var ann = Sailor(s, hers, "Ann", AtCannon);
        ann.GiveItem(Item("harpoon"), 1);
        s.Run(6);
        var ballista = hers.Home.Pieces.Single(p => p.Shape == PieceShape.Ballista);
        ann.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.Aims.LoadTicks + 12);
        Assert.True(ballista.Open);
        var pirates = s.Server.AddPirates(at + new Vector3(32f, 0f, 0f), 0f, "sloop")!;
        pirates.Steered = hers.Steered = _ => default;
        s.Run(15);
        var herd = s.Server.HerdOn(pirates.Id)!;
        int all = herd.All.Count;
        var target = herd.All.Values.OrderBy(c => Vector3.Distance(Now(s, pirates).ToWorld(herd.PositionOf(c, s.Server.CurrentTick)), Now(s, hers).Middle)).First();
        ShootAt(s, ann, hers, ballista, Now(s, pirates).ToWorld(herd.PositionOf(target, s.Server.CurrentTick) + new Vector3(0f, 1.6f, 0f)));
        int seen = 0;
        bool climbed = false;
        for (int i = 0; i < 16 * 30; i++)
        {
            s.Server.Refresh(ann.LocalId);
            // The rest of the crew may hit her while she does it.
            if (dropped && i >= 5 * 30 && i % 10 == 0 && ann.Making == null && ann.Ropes.Any(r => r.Catch != 0))
                ann.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
            s.Run(1);
            seen += ann.Ropes.Any(r => r.Catch != 0) ? 1 : 0;
            climbed |= ann.Creatures.Values.Any(c => c.Frame == hers.Id);
        }
        Assert.InRange(seen, 4 * 30, 15 * 30);
        Assert.Equal(all - 1, herd.All.Count);
        if (dropped)
        {
            Assert.Empty(s.Server.HerdOn(hers.Id)?.All.Values.ToList() ?? []);
            return;
        }
        Assert.Single(s.Server.HerdOn(hers.Id)!.All);
        // They may have thrown her off the ship again by now.
        Assert.True(climbed, "Ann never saw anyone climb aboard");
        Assert.Contains(pirates.Id, s.Server.PirateShips);
    }

    [Fact]
    public void A_heavy_ship_hardly_moves_and_a_moored_one_not_at_all()
    {
        var (s, hers, his, ann, _, ballista) = Pair(40f);
        his.Tied = 0;
        Vector3 there = Now(s, his).Middle, here = Now(s, hers).Middle;
        Shoot(s, ann, hers, his, ballista);
        s.Run(25 * 30);
        Assert.Equal(there, Now(s, his).Middle);
        Assert.True(Vector3.Distance(here, Now(s, hers).Middle) > 20f);
        Assert.InRange(Gap(s, hers, his), 0.2f, GameServer.RopeGap + 0.9f);
    }

    [Theory]
    [InlineData("brig")]
    [InlineData("frigate")]
    [InlineData("galleon")]
    public void Pirates_pull_someone_beside_them_and_come_aboard(string name)
    {
        var s = Wild();
        var at = Beyond(s, 600f).At;
        var prey = Carrier(s, at);
        var ann = Sailor(s, prey, "Ann", new(0f, 0.05f, 3f));
        var ship = s.Server.AddPirates(at + new Vector3(70f, 0f, 0f), 0f, name)!;
        int all = CrewOf(s, ship).Count, tied = 0, boarded = 0;
        // Only their boarding matters here, not whether she would survive their cannons.
        for (int i = 0; i < 260 * 30 && boarded == 0; i++)
        {
            s.Server.Refresh(ann.LocalId);
            if (i % 30 == 0 && ann.Predicted.Frame != prey.Id)
                s.Server.PutAboard(ann.LocalId, prey.Id, new(0f, 0.05f, 3f));
            foreach (var piece in prey.Home.Pieces)
                s.Server.MendPiece(piece.Id);
            s.Run(1);
            tied += s.Server.Ropes.Any() ? 1 : 0;
            boarded = s.Server.HerdOn(prey.Id)?.All.Count ?? 0;
        }
        Assert.True(tied > 0, $"no bolt ever held: {s.Server.HowIs(ship)}, {Apart(s, ship, prey)} m apart, she is on {ann.Predicted.Frame}");
        Assert.InRange(boarded, 2, 5);
        // Nobody is in two places, and someone stays with the ship.
        Assert.Equal(all, boarded + CrewOf(s, ship).Count);
        Assert.True(CrewOf(s, ship).Count >= 2);
        bool hurt = false, seen = false;
        for (int i = 0; i < 20 * 30; i++)
        {
            s.Server.Refresh(ann.LocalId);
            // Their blows may push her over the edge.
            if (i % 30 == 0 && ann.Predicted.Frame != prey.Id)
                s.Server.PutAboard(ann.LocalId, prey.Id, new(0f, 0.05f, 3f));
            foreach (var piece in prey.Home.Pieces)
                s.Server.MendPiece(piece.Id);
            s.Run(1);
            hurt |= ann.Vitals!.Value.Health < 100f;
            seen |= ann.Creatures.Values.Any(c => c.Frame == prey.Id);
            Assert.All(s.Server.HerdOn(prey.Id)!.All.Values, c => Assert.False(float.IsNaN(s.Server.HerdOn(prey.Id)!.PositionOf(c, s.Server.CurrentTick).Y), "one walks on air"));
        }
        Assert.True(hurt, "they came aboard and did nothing: " + string.Join("; ", s.Server.HerdOn(prey.Id)!.All.Values.Select(c => $"{c.Mood} at {s.Server.HerdOn(prey.Id)!.PositionOf(c, s.Server.CurrentTick)}")));
        Assert.True(seen, "she never saw them");
        // With nobody left to fight they go home.
        var other = Carrier(s, at + new Vector3(0f, 0f, 300f), rich: false);
        s.Server.PutAboard(ann.LocalId, other.Id, new(3f, 0.05f, 2f));
        s.Run(20 * 30);
        Assert.Empty(s.Server.HerdOn(prey.Id)?.All.Values.ToList() ?? []);
        Assert.Equal(all, CrewOf(s, ship).Count);
        Assert.Empty(s.Server.Ropes);
    }

    [Fact]
    public void Those_who_find_nobody_to_fight_go_home_and_shoot_instead()
    {
        var s = Wild();
        var at = Beyond(s, 600f).At;
        var prey = s.Server.Launch(Small.Append((Item: "wood_stairs", At: new Place(1, 0, 0))).Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), at, 0.4f, "ann");
        (prey.Tied, prey.Afloat) = (-1, true);
        s.Server.Fill(Part(prey, PieceShape.Chest), new ItemStack(Item("sky_iron"), 20));
        var ann = Sailor(s, prey, "Ann", new(0f, 0.05f, 3f));
        var ship = s.Server.AddPirates(at + new Vector3(70f, 0f, 0f), 0f, "brig")!;
        // Below the stairs, where none of them gets to
        Vector3 hides = new(3f, 0.05f, -1f);
        int all = CrewOf(s, ship).Count, boarded = 0, home = 0, balls = 0;
        for (int i = 0; i < 330 * 30 && balls == 0; i++)
        {
            s.Server.Refresh(ann.LocalId);
            foreach (var piece in prey.Home.Pieces)
                s.Server.MendPiece(piece.Id);
            if (boarded > 0 && home == 0 && i % 10 == 0 || i % 30 == 0 && ann.Predicted.Frame != prey.Id)
                s.Server.PutAboard(ann.LocalId, prey.Id, boarded > 0 ? hides : new(0f, 0.05f, 3f));
            int flying = s.Server.ArrowsInTheAir;
            s.Run(1);
            int there = s.Server.HerdOn(prey.Id)?.All.Count ?? 0;
            boarded = Math.Max(boarded, there);
            if (home == 0 && boarded > 0 && there == 0)
                home = i;
            if (home > 0 && i - home > 60)
                balls += Math.Max(0, s.Server.ArrowsInTheAir - flying);
        }
        Assert.True(boarded >= 2, "they never came");
        Assert.True(home > 0, "they never left: " + s.Server.HowIs(ship));
        Assert.Equal(all, CrewOf(s, ship).Count);
        Assert.Empty(s.Server.Ropes);
        Assert.True(balls > 0, "they left and did nothing: " + s.Server.HowIs(ship));
    }

    [Fact]
    public void A_crew_that_is_too_small_takes_a_while_to_cut_someone_elses_rope()
    {
        var s = Wild();
        var at = Beyond(s, 600f).At;
        var hers = s.Server.Launch(Small.Append((Item: "ship_ballista", At: new Place(1, 0, 1, 3))).Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), at, 0f, "ann");
        (hers.Tied, hers.Afloat) = (-1, true);
        var ann = Sailor(s, hers, "Ann", AtCannon);
        ann.GiveItem(Item("harpoon"), 1);
        s.Run(6);
        var ballista = hers.Home.Pieces.Single(p => p.Shape == PieceShape.Ballista);
        ann.UseShipCannon(ballista.Id, fires: false, 0f, 0f);
        s.Run(Harpoons.Aims.LoadTicks + 12);
        var pirates = s.Server.AddPirates(at + new Vector3(32f, 0f, 0f), 0f, "sloop")!;
        s.Run(15);
        var herd = s.Server.HerdOn(pirates.Id)!;
        foreach (var c in herd.All.Values.Skip(2).ToList())
            herd.Dispatch(c, s.Server.CurrentTick);
        Shoot(s, ann, hers, pirates, ballista);
        int held = 0;
        for (int i = 0; i < 40 * 30; i++)
        {
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
            held += s.Server.Ropes.Any() ? 1 : 0;
        }
        Assert.InRange(held, 10 * 30, 25 * 30);
    }

    [Fact]
    public void Two_crews_that_meet_fight_each_other()
    {
        var s = Wild();
        var at = Beyond(s, 600f).At;
        var far = Carrier(s, at + new Vector3(0f, 0f, 250f), rich: false);
        Sailor(s, far, "Ann", new(3f, 0.05f, 2f));
        Ship one = s.Server.AddPirates(at, 0f, "brig")!, two = s.Server.AddPirates(at + new Vector3(100f, 0f, 0f), 0f, "sloop")!;
        bool lost = false;
        int balls = 0, before = one.Home.Pieces.Count + two.Home.Pieces.Count;
        for (int i = 0; i < 120 * 30; i++)
        {
            int flying = s.Server.ArrowsInTheAir;
            s.Run(1);
            balls += Math.Max(0, s.Server.ArrowsInTheAir - flying);
            lost |= new[] { one, two }.Any(o => s.Server.HowIs(o) is var how && (how == "beaten" || how.Contains("fleeing")));
        }
        // With something good that they found, one side may win with a few shots.
        Assert.True(balls >= (lost ? 0 : 8), $"only {balls} shots");
        Assert.True(lost || one.HitTick + two.HitTick > 0, "nobody hit anything");
        Assert.True(one.Home.Pieces.Count + two.Home.Pieces.Count < before || new[] { one, two }.Any(o => o.Home.Pieces.Any(p => s.Server.WornOf(p.Id) > 0)));
        Assert.Empty(s.Server.Ropes);
    }
}
