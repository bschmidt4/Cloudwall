using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What people do on islands with presents, thieves, beasts, building sites and markets, and what stands out there.</summary>
public sealed class PlaceTests
{
    private static ushort Coin => LivingTests.Real.Trade!.Coin.Index;

    private static List<(TradeResult Result, int Data)> Listen(ClientSession c)
    {
        var heard = new List<(TradeResult, int)>();
        c.Dealt += (result, data) => heard.Add((result, data));
        return heard;
    }

    private static Vector2 InFrontOf(Server.WorldCreatures.Party party) =>
        party.Trader!.Trail.Latest.Facing is var yaw ? party.At + new Vector2(-MathF.Sin(yaw), -MathF.Cos(yaw)) * 1.9f : default;

    [Fact]
    public void Generous_people_give_everyone_one_present()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Village, IslandFolk.Generous);
        var ben = s.Join("Ben");
        var party = herd.Parties.First(p => p.Trader != null);
        foreach (var c in new[] { ann, ben })
        {
            Put(s, c, island, InFrontOf(party));
            var heard = Listen(c);
            s.Run(30);
            s.Run(30);
            var (_, item) = Assert.Single(heard, h => h.Result == TradeResult.Gift);
            Assert.InRange(c.Pack.CountOf((ushort)item), 1, 5);
            Assert.Contains(party.Trader!.Id, c.Shops.Keys);
        }
    }

    [Fact]
    public void Thieves_take_a_few_coins_and_whoever_hits_them_has_them_back()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.City, IslandFolk.Thievish);
        ann.GiveItem(Coin, 100);
        var heard = Listen(ann);
        var thieves = herd.All.Values.Where(c => c.Rules.Kind == CreatureKind.Villager && c.Id % 2 == 0).ToList();
        Assert.NotEmpty(thieves);
        for (int i = 0; i < 60 && !heard.Any(h => h.Result == TradeResult.Robbed); i++)
        {
            // She stands around near one of them.
            if (i % 10 == 0)
                Put(s, ann, island, thieves[i / 10 % thieves.Count].Trail.At(s.Server.CurrentTick) + new Vector2(2.5f, 0f));
            s.Run(15);
        }
        var (_, coins) = Assert.Single(heard, h => h.Result == TradeResult.Robbed);
        Assert.InRange(coins, 4, 15);
        Assert.Equal(100 - coins, ann.Pack.CountOf(Coin));
        var thief = Assert.Single(thieves, c => c.Loot > 0);
        Assert.Equal(coins, thief.Loot);
        // It runs, and she goes after it.
        for (int i = 0; i < 1500 && thief.Loot > 0; i++)
        {
            var at = thief.Trail.At(s.Server.CurrentTick);
            if (i % 20 == 0)
                Put(s, ann, island, at + new Vector2(0f, 1.3f));
            // Whoever else stands in the way would have every right to mind.
            if (herd.All.Values.Any(c => c != thief && c.Party != null && Vector2.Distance(c.Trail.At(s.Server.CurrentTick), at) < 4f))
                s.Run(1);
            else
                s.Run(1, ann, new Vector3(at.X, 0f, at.Y));
        }
        s.Run(10);
        Assert.Equal((TradeResult.GotBack, coins), Assert.Single(heard, h => h.Result == TradeResult.GotBack));
        Assert.Equal(100, ann.Pack.CountOf(Coin));
        // Nobody holds that against her, unless someone else walked into one of her blows.
        if (!herd.All.Values.Any(c => c != thief && c.Party != null && c.Health < c.Most))
            Assert.DoesNotContain(herd.All.Values, c => c.Party != null && c.Mood != Server.WorldCreatures.Mood.Calm);
    }

    [Fact]
    public void Whoever_kills_the_beasts_before_a_place_is_thanked_once_by_all()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Farm, IslandFolk.Friendly, what: IslandEvent.Overrun);
        var lair = island.Shape.Town!.Siege!.Value;
        var beasts = herd.All.Values.Where(c => c.Rules.Attack != null && c.Party == null && Vector2.Distance(c.Home, lair) < 7.5f).ToList();
        Assert.True(beasts.Count >= 2);
        Put(s, ann, island, new Vector2(island.Shape.Heart.X, island.Shape.Heart.Z) + new Vector2(3f, 3f));
        var heard = Listen(ann);
        s.Run(10);
        foreach (var c in beasts)
        {
            Assert.Empty(heard);
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
            s.Run(5);
        }
        var (told, coins) = Assert.Single(heard);
        Assert.Equal(TradeResult.Thanks, told);
        Assert.Equal(coins, ann.Pack.CountOf(Coin));
    }

    [Fact]
    public void Thanks_that_do_not_fit_into_the_pack_lie_at_their_feet()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Farm, IslandFolk.Friendly, what: IslandEvent.Overrun);
        var lair = island.Shape.Town!.Siege!.Value;
        var beasts = herd.All.Values.Where(c => c.Rules.Attack != null && c.Party == null && Vector2.Distance(c.Home, lair) < 7.5f).ToList();
        Put(s, ann, island, new Vector2(island.Shape.Heart.X, island.Shape.Heart.Z) + new Vector2(3f, 3f));
        // Something light of every kind
        foreach (var kind in LivingTests.Real.Items.Where(i => i is { Large: false, Found: false } && i.Index != Coin).OrderBy(i => i.Grams).Take(ann.Pack.Slots.Count))
            ann.GiveItem(kind.Index, 1);
        s.Run(10);
        Assert.True(ann.Pack.Slots.All(i => !i.Empty));
        var heard = Listen(ann);
        beasts.ForEach(c => herd.Hurt(c, 100_000, s.Server.CurrentTick));
        s.Run(20);
        var (told, coins) = Assert.Single(heard);
        Assert.Equal(TradeResult.Thanks, told);
        Assert.Equal(coins, ann.Pack.CountOf(Coin) + s.Objects.Aboard(island.Id).SelectMany(id => s.Objects.ContentsOf(id) ?? []).Where(i => !i.Empty && i.Item == Coin).Sum(i => i.Count));
    }

    [Fact]
    public void Whoever_builds_pays_for_planks_and_stone_and_a_market_has_more_traders()
    {
        var site = Visit(IslandTheme.Village, IslandFolk.Friendly, what: IslandEvent.Building).Herd;
        foreach (var party in site.Parties.Where(p => p.Trader != null))
            foreach (string id in new[] { "plank", "stone" })
                Assert.Contains(party.Offers, j => j.Kind == JobKind.Bring && j.What == id);
        int Traders(IslandEvent what) => Visit(IslandTheme.City, IslandFolk.Friendly, what: what).Herd.Parties.Count(p => p.Trader != null);
        Assert.True(Traders(IslandEvent.Market) > Traders(IslandEvent.None));
    }

    [Fact]
    public void The_water_of_a_spring_heals_only_beside_it()
    {
        var (s, ann, island, _) = Visit(IslandTheme.Garden, IslandFolk.Generous, mark: IslandLandmark.Spring);
        var spring = island.Shape.Town!.Spring!.Value;
        float After(Vector2 at)
        {
            Put(s, ann, island, at);
            s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 30f, Water = 20f });
            s.Run(SimConfig.TickRate * 6);
            return ann.Vitals!.Value.Health;
        }
        var away = new Vector2(island.Shape.Heart.X, island.Shape.Heart.Z);
        for (int i = 0; Vector2.Distance(away, spring) < 8f; i++)
            away += new Vector2(2f, 0f);
        Assert.InRange(After(away), 25f, 40f);
        Assert.InRange(After(spring + new Vector2(3.4f, 0f)), 48f, 75f);
    }

    [Fact]
    public void What_stands_out_is_there_to_see_and_is_told()
    {
        var found = new HashSet<IslandLandmark>();
        int wanted = 0, missing = 0;
        foreach (var theme in Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild)))
            foreach (var shape in Shapes(theme, 12, Near))
            {
                var town = shape.Town!;
                Assert.Contains(town.Landmark, Town.LandmarksIn(theme).Select(l => l.Landmark));
                Assert.Equal(town.Landmark == IslandLandmark.Spring, town.Spring != null);
                if (town.Landmark != IslandLandmark.None)
                    Assert.Contains(Town.LandmarkNamed(town.Landmark), shape.About);
                Kit? sign = town.Landmark switch { IslandLandmark.Beacon => Kit.Beacon, IslandLandmark.Spring => Kit.Spring, IslandLandmark.Circle => Kit.Menhir, _ => null };
                if (sign is { } its && theme != IslandTheme.Baths)
                    Assert.True(town.Parts.Any(p => p.Kit == its), $"no {its} at {shape.About}");
                found.Add(town.Landmark);
            }
        for (uint seed = 1; seed < 3000; seed++)
            if (Town.ThemeOf(seed) is var theme && Town.LandmarkOf(theme, seed) is not IslandLandmark.None and var mark && seed % 20 == 0)
            {
                wanted++;
                missing += new IslandShape(seed, Near).Town!.Landmark == mark ? 0 : 1;
            }
        Assert.Equal(Enum.GetValues<IslandLandmark>().Length, found.Count);
        Assert.True(missing < wanted / 5, $"no room for {missing} of {wanted}");
    }

    [Fact]
    public void Who_lies_before_a_place_has_room_there_or_is_not_told_of()
    {
        int wanted = 0, missing = 0;
        var where = new List<string>();
        for (uint seed = 1; seed < 4000 && wanted < 60; seed++)
            if (Town.ThemeOf(seed) is var theme && Town.EventOf(theme, seed) is IslandEvent.Besieged or IslandEvent.Overrun)
            {
                var town = new IslandShape(seed, seed % 2 == 0 ? Near : 45.75f).Town!;
                wanted++;
                Assert.Equal(town.Event is IslandEvent.Besieged or IslandEvent.Overrun, town.Siege != null);
                missing += town.Siege == null ? 1 : 0;
                if (town.Siege == null)
                    where.Add($"{theme} {(seed % 2 == 0 ? 90 : 45)}");
            }
        Assert.True(missing <= wanted / 5, $"no room for {missing} of {wanted}: {string.Join(", ", where.Order())}");
    }

    [Fact]
    public void Every_place_has_what_it_is_about()
    {
        foreach (var (theme, kits) in new (IslandTheme, Kit[])[]
        {
            (IslandTheme.Camp, [Kit.TentTop, Kit.Campfire, Kit.Wagon]), (IslandTheme.Graveyard, [Kit.Tombstone, Kit.Grave]), (IslandTheme.Academy, [Kit.Orrery]),
        })
            foreach (var shape in Shapes(theme, 12, Near))
                foreach (var kit in kits)
                    Assert.True(shape.Town!.Parts.Any(p => p.Kit == kit), $"{shape.Name}, {theme} of {shape.Site(SiteKind.Town).Radius} m, {shape.Town.Folk}, {shape.Town.Event}, {shape.Town.Landmark} has no {kit}");
        // Nobody trims bushes where nobody lives.
        Assert.All(Shapes(IslandTheme.Garden, 20, Near).Where(g => g.Town!.Folk != IslandFolk.Nobody), g => Assert.Contains(g.Town!.Parts, p => p.Kit is Kit.Topiary or Kit.Topiary2));
        // Hedges, with something worth looking for between them
        Assert.All(Shapes(IslandTheme.Garden, 12, Near), g => Assert.Contains(g.Town!.Parts, p => p.Stuff == Shared.World.Towns.Stuff.Hedge));
        Assert.All(Shapes(IslandTheme.Arena, 12, Near), a => Assert.NotEmpty(a.Chests));
        Assert.All(Shapes(IslandTheme.Camp, 12, Near), c => Assert.NotEmpty(c.Town!.Fires));
    }

    [Fact]
    public void A_labyrinth_fills_its_island_and_the_way_to_its_middle_is_long()
    {
        foreach (var shape in Shapes(IslandTheme.Labyrinth, 6, Near).Concat(Shapes(IslandTheme.Labyrinth, 2, Large)))
        {
            var town = shape.Town!;
            float room = shape.Site(SiteKind.Town).Radius;
            Assert.True(room > shape.Radius * 0.5f);
            Assert.Contains("labyrinth", shape.About);
            Assert.True(town.Chests.Count >= 4, $"only {town.Chests.Count} chests");
            // Walls that nobody can climb over, in every direction out to the edge
            var walls = town.Solids.Where(w => w.Size.Y > 4f && MathF.Max(w.Size.X, w.Size.Z) > 3f).ToList();
            for (int i = 0; i < 8; i++)
            {
                var way = new Vector2(MathF.Cos(i * MathF.Tau / 8f), MathF.Sin(i * MathF.Tau / 8f));
                var middle = shape.Site(SiteKind.Town).At;
                int met = Enumerable.Range(0, (int)(room * 2f)).Select(k => new Vector2(middle.X, middle.Z) + way * k * 0.5f)
                    .Count(at => shape.WallsNear(at, 0.3f).Any(w => w.Size.Y > 1f && w.DistanceTo(new Vector3(at.X, middle.Y + 0.9f, at.Y)) < 0.1f));
                Assert.True(town.Look == IslandLook.Overgrown || met >= 3, $"{shape.Name}: the way {i} is open, with {met}");
            }
            Assert.True(walls.Count > 30 || town.Parts.Count > 200, $"{walls.Count} walls");
        }
    }
}
