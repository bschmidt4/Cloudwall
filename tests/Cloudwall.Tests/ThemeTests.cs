using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What islands are about, how buildings and everything else on them get along, and who lives there.</summary>
public sealed class ThemeTests
{
    internal static readonly float Near = 90f + IslandShape.Themed, Large = 160f + IslandShape.Themed;

    internal static IEnumerable<IslandShape> Shapes(IslandTheme theme, int count, float radius, IslandFolk? folk = null) =>
        Enumerable.Range(1, 100_000).Select(i => (uint)i).Where(s => IslandShape.ThemeOf(s, radius) == theme && (folk == null || Town.FolkOf(theme, s) == folk)).Take(count).Select(s => new IslandShape(s, radius));

    private static IEnumerable<IslandTheme> Built => Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild));

    [Fact]
    public void Every_theme_comes_up_on_islands_of_every_size()
    {
        foreach (float radius in new[] { 40.75f, Near, 200.75f })
        {
            var found = Enumerable.Range(1, 10_000).CountBy(s => IslandShape.ThemeOf((uint)s, radius)).ToDictionary(p => p.Key, p => p.Value);
            Assert.Equal(Enum.GetValues<IslandTheme>().Length, found.Count);
            Assert.All(found.Values, n => Assert.InRange(n, 90, 2800));
        }
    }

    [Fact]
    public void Islands_from_before_there_were_themes_stay_as_they_were()
    {
        for (uint seed = 1; seed < 40; seed++)
            foreach (float radius in new[] { 60f, 60.5f, 130.5f })
            {
                var shape = new IslandShape(seed, radius);
                Assert.True(shape.HasVault && shape.Town == null && shape.Puzzle != PuzzleKind.None && shape.Sites.Any(s => s.Kind == SiteKind.Vault));
            }
    }

    /// <summary>Worlds that were saved before there were fifty kinds of places have islands with sixteen. If this fails, those would change under people's feet.</summary>
    [Fact]
    public void Islands_from_before_there_were_so_many_themes_stay_as_they_were() => Assert.Equal(11872843592873419719ul, Trace([62.25f, 90.25f, 160.25f], parts: false));

    /// <summary>
    /// The same for those from before gardens, rooms and small scenes were laid out by hand. Since then only steps, stalls and flags that blocked a door
    /// were moved, and chests that were saved go along with them.
    /// </summary>
    [Fact]
    public void Islands_from_before_they_were_crafted_stay_as_they_were() => Assert.Equal(9635454234710193897ul, Trace([62.75f, 90.75f, 160.75f], parts: true));

    private static ulong Trace(float[] radii, bool parts)
    {
        ulong all = 14695981039346656037;
        void Mix(string text)
        {
            foreach (char c in text)
                all = (all ^ c) * 1099511628211;
        }
        foreach (float radius in radii)
            for (uint seed = 1; seed <= 60; seed++)
            {
                var shape = new IslandShape(seed, radius);
                // How large people are was decided later. It changes nobody's ground.
                string about = shape.People.About is { Length: > 0 } size ? shape.About.Replace(size, "") : shape.About;
                Mix(FormattableString.Invariant($"{shape.Theme} {shape.Name} {about} {shape.Biome}"));
                foreach (var v in shape.Vertices.Where((_, i) => i % 97 == 0))
                    Mix(FormattableString.Invariant($"{v.X:F3} {v.Y:F3} {v.Z:F3}"));
                foreach (var chest in shape.Chests)
                    Mix(FormattableString.Invariant($"{chest.At.X:F2} {chest.At.Y:F2} {chest.At.Z:F2}"));
                foreach (var wall in shape.Walls.Where((_, i) => i % 7 == 0))
                    Mix(FormattableString.Invariant($"{wall.Center.X:F2} {wall.Center.Y:F2} {wall.Center.Z:F2} {wall.Size.Y:F2}"));
                foreach (var part in parts ? shape.Town?.Parts.Where((_, i) => i % 11 == 0) ?? [] : [])
                    Mix(FormattableString.Invariant($"{part.Kit} {part.Stuff} {part.Center.X:F2} {part.Center.Y:F2} {part.Center.Z:F2} {part.Size.X:F2}"));
            }
        return all;
    }

    [Fact]
    public void Only_islands_with_a_vault_have_a_puzzle()
    {
        foreach (var theme in Enum.GetValues<IslandTheme>())
            foreach (var shape in Shapes(theme, 6, Near))
            {
                Assert.Equal(theme == IslandTheme.Vault, shape.HasVault);
                Assert.Equal(theme == IslandTheme.Vault, shape.Puzzle != PuzzleKind.None);
                Assert.Equal(theme is IslandTheme.Vault or IslandTheme.Wild, shape.Town == null);
                Assert.Equal(theme == IslandTheme.Vault, shape.Stones.Count > 0);
                Assert.False(string.IsNullOrWhiteSpace(shape.Name));
            }
    }

    [Fact]
    public void The_ground_is_as_the_town_wants_it_and_nothing_grows_through_them()
    {
        Parallel.ForEach(Built.SelectMany(t => Shapes(t, 5, Near).Concat(Shapes(t, 2, Large))), new ParallelOptions { MaxDegreeOfParallelism = 4 }, shape =>
        {
            float room = shape.Sites[0].Radius, high = shape.Sites[0].At.Y;
            var middle = new Vector2(shape.Sites[0].At.X, shape.Sites[0].At.Z);
            // Within a few triangles of how the town wants it, and exactly so where it is meant to be level
            float Wanted(Vector2 at) => high + shape.Lay!.Above(at - middle);
            for (float x = -room; x <= room; x += 1.5f)
                for (float z = -room; z <= room; z += 1.5f)
                    if (x * x + z * z < room * room)
                        {
                        var at = middle + new Vector2(x, z);
                        float off = shape.Lay!.LevelAt(new Vector2(x, z), 1.5f) != null ? 0.03f : 0.4f;
                        Assert.InRange(shape.GroundAt(at.X, at.Y) - Wanted(at), -off, off);
                    }
            foreach (var plant in shape.Rooted)
            {
                var at = new Vector2(plant.Position.X, plant.Position.Z);
                Assert.All(shape.WallsNear(at, 1f), w => Assert.True(w.DistanceTo(plant.Position + new Vector3(0f, 0.6f, 0f)) > plant.Radius * 0.5f, $"{shape.Name}: something grows in a wall at {at}"));
            }
            foreach (var chest in shape.Chests)
                Assert.InRange(chest.At.Y - shape.GroundAt(chest.At.X, chest.At.Z), -0.3f, 45f);
            Assert.True(shape.Walls.Max(w => w.Center.Y + w.Size.Y / 2f) < shape.Highest, $"{shape.Name} is higher than it says");
        });
    }

    /// <summary>Someone on an island of a theme with certain people, in a world that has no other ones.</summary>
    internal static (Session S, ClientSession Ann, WorldIslands.Island Island, WorldCreatures Herd) Visit(IslandTheme theme, IslandFolk folk, bool far = false, IslandEvent? what = null, IslandLandmark? mark = null, IslandBuild? build = null)
    {
        for (int seed = 0; seed < 150; seed++)
        {
            var s = new Session(AboardStart, null, LivingTests.Real, islands: true, tame: false, islandSeed: seed, themes: [theme]);
            if (s.Server.Islands!.All.Values.FirstOrDefault(i => i.Shape.Town?.Folk == folk && i.Shape.Far == far && (what == null || i.Shape.Town.Event == what) && (mark == null || i.Shape.Town.Landmark == mark) && (build == null || i.Shape.People.Build == build)) is not { } island)
                continue;
            return (s, s.Join("Ann"), island, s.Server.HerdOn(island.Id)!);
        }
        throw new InvalidOperationException($"There is no {folk} {theme}.");
    }

    private static Vector3 AboardStart => GatherTests.Land.Starts[0] is var land ? new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z) : default;

    /// <summary>Everyone but those who stand on a platform behind a gun, see FortTests.</summary>
    private static List<WorldCreatures.Creature> OnFoot(WorldCreatures herd) => [.. herd.All.Values.Where(c => c.Band?.Kind != WorldCreatures.BandKind.Gunners)];

    private static bool InWall(IslandShape shape, Vector2 at) =>
        shape.WallsNear(at, 0.3f).Any(w => w.DistanceTo(new Vector3(at.X, shape.GroundAt(at.X, at.Y) + 0.9f, at.Y)) < 0.05f);

    [Theory]
    [InlineData(IslandTheme.Village)]
    [InlineData(IslandTheme.City)]
    [InlineData(IslandTheme.Castle)]
    [InlineData(IslandTheme.Farm)]
    public void Where_people_live_in_peace_someone_trades(IslandTheme theme)
    {
        var (s, ann, island, herd) = Visit(theme, IslandFolk.Friendly, what: IslandEvent.None);
        Assert.NotEmpty(herd.Parties);
        Assert.Contains(herd.All.Values, c => c.Rules.Kind == CreatureKind.Villager);
        Assert.Equal(island.Shape.Town!.Event == IslandEvent.Besieged, OnFoot(herd).Any(c => c.Band != null));
        Assert.All(OnFoot(herd), c => Assert.False(InWall(island.Shape, c.Home), $"the {c.Rules.Kind} stands in a wall"));
        var party = herd.Parties[0];
        // In front of the counter
        float yaw = party.Trader!.Trail.Latest.Facing;
        var front = party.At + new Vector2(-MathF.Sin(yaw), -MathF.Cos(yaw)) * 1.9f;
        s.Server.PutAboard(ann.LocalId, island.Id, new Vector3(front.X, island.Shape.GroundAt(front.X, front.Y) + 0.05f, front.Y));
        ann.GiveItem(LivingTests.Real.Trade!.Coin.Index, 50);
        s.Run(30);
        for (int i = 0; i < 200 && !(ann.Shops.GetValueOrDefault(party.Trader.Id) is { } v && v.Lots.Any(l => l.Cost <= 50 && LivingTests.Real.Items[l.Item.Item].Holds == 0)); i++)
        {
            // Without a stall they show one thing at a time.
            if (i % 5 == 4 && ann.Shops.GetValueOrDefault(party.Trader.Id) is { Kind: ShopKind.Hands } holds)
                ann.Next(holds);
            s.Run(15);
        }
        var shop = ann.Shops[party.Trader.Id];
        Assert.Equal((island.Id, party.Counter != null ? ShopKind.Stall : ShopKind.Hands), (shop.Frame, shop.Kind));
        var lot = shop.Lots.First(l => l.Cost <= 50 && LivingTests.Real.Items[l.Item.Item].Holds == 0);
        ann.Buy(shop, lot);
        s.Run(8);
        Assert.Equal(lot.Item.Count, ann.Pack.CountOf(lot.Item.Item));
        Assert.Equal(50 - lot.Cost, ann.Pack.CountOf(LivingTests.Real.Trade.Coin.Index));
        // They are still at their stall much later, and people walk about without getting into walls.
        for (int i = 0; i < 40; i++)
        {
            s.Run(30);
            Assert.All(OnFoot(herd), c => Assert.False(InWall(island.Shape, herd.PositionOf(c, s.Server.CurrentTick) is var p ? new(p.X, p.Z) : default), $"the {c.Rules.Kind} walked into a wall"));
        }
        Assert.InRange(Vector2.Distance(party.Trader.Trail.At(s.Server.CurrentTick), party.At), 0f, 1f);
    }

    [Fact]
    public void Nobody_who_lives_there_begins_on_a_platform_for_guns()
    {
        // Where they begin is up to chance, so it takes a few castles.
        var stuck = new List<string>();
        for (int again = 0; again < 8; again++)
        {
            var (_, _, island, herd) = Visit(IslandTheme.Castle, IslandFolk.Friendly, what: IslandEvent.None);
            foreach (var c in OnFoot(herd))
                if (MathF.Abs(island.Shape.GroundNear(c.Home.X, c.Home.Y, float.NaN) - island.Shape.GroundAt(c.Home.X, c.Home.Y)) > 0.01f || InWall(island.Shape, c.Home))
                    stuck.Add($"{c.Rules.Kind}: near {island.Shape.GroundNear(c.Home.X, c.Home.Y, float.NaN):F2}, ground {island.Shape.GroundAt(c.Home.X, c.Home.Y):F2}, in a wall {InWall(island.Shape, c.Home)}");
        }
        Assert.Empty(stuck);
    }

    [Theory]
    [InlineData(IslandBuild.Giants)]
    [InlineData(IslandBuild.Dwarfs)]
    [InlineData(IslandBuild.Mixed)]
    public void Giants_and_dwarfs_walk_about_where_they_fit(IslandBuild build)
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Village, IslandFolk.Friendly, what: IslandEvent.None, build: build);
        var people = island.Shape.People;
        var villagers = herd.All.Values.Where(c => c.Rules.Kind == CreatureKind.Villager).ToList();
        // On a crowded island there may not be room for all.
        Assert.InRange(villagers.Count, Math.Max(1, people.Villagers(island.Shape.Radius) * 2 / 3), people.Villagers(island.Shape.Radius));
        Assert.All(villagers, c => Assert.Equal(people.SizeOf(CreatureKind.Villager, c.Id), c.Grown));
        // Players see everyone as large as the server has them.
        Put(s, ann, island, villagers[0].Home + new Vector2(1.5f, 0f));
        s.Run(60);
        Assert.All(ann.Creatures.Values.Where(c => herd.All.ContainsKey(c.Id)), c => Assert.Equal(herd.All[c.Id].Grown, c.Grown));
        Assert.Contains(ann.Creatures.Values, c => c.Kind == CreatureKind.Villager);
        for (int i = 0; i < 25; i++)
        {
            s.Run(30);
            Assert.All(villagers, c =>
            {
                var at = herd.PositionOf(c, s.Server.CurrentTick);
                // Nobody goes through a wall, and heads don't go through what is above a door.
                Assert.False(island.Shape.CoversAt(new(at.X, at.Z), at.Y, 0.05f, c.Size), $"one {c.Size:F2} large is stuck");
            });
        }
        // Someone large takes more to beat.
        Assert.All(villagers, c => Assert.True(c.Size < 1f ? c.Most < c.Rules.Health : c.Most >= c.Rules.Health));
    }

    [Fact]
    public void Dwarfs_fight_in_larger_numbers_than_giants()
    {
        int Many(IslandBuild build) => Visit(IslandTheme.Temple, IslandFolk.Warlike, build: build) is var v ? OnFoot(v.Herd).Count(c => c.Rules.Kind == CreatureKind.Bandit) is var many && many == v.Island.Shape.People.Fighters(3) ? many : -1 : 0;
        Assert.InRange(Many(IslandBuild.Dwarfs), 3, 9);
        Assert.InRange(Many(IslandBuild.Giants), 1, 5);
    }

    [Theory]
    [InlineData(IslandTheme.Village, false)]
    [InlineData(IslandTheme.Castle, false)]
    [InlineData(IslandTheme.Castle, true)]
    [InlineData(IslandTheme.City, true)]
    [InlineData(IslandTheme.Ruins, false)]
    public void Those_who_took_a_place_over_defend_it(IslandTheme theme, bool far)
    {
        var (s, ann, island, herd) = Visit(theme, IslandFolk.Robbers, far);
        Assert.Empty(herd.Parties);
        var band = OnFoot(herd).Where(c => c.Band != null).ToList();
        Assert.True(band.Count >= (far ? 5 : 2), $"only {band.Count}");
        Assert.All(band, c => Assert.False(InWall(island.Shape, c.Home), $"the {c.Rules.Kind} stands in a wall"));
        var hurt = 0;
        ann.Died += (_, _) => hurt++;
        var near = herd.PositionOf(band[0], s.Server.CurrentTick) + new Vector3(3f, 0.1f, 0f);
        s.Server.PutAboard(ann.LocalId, island.Id, near);
        for (int i = 0; i < 60 && hurt == 0; i++)
            s.Run(30);
        Assert.True(hurt > 0, "nobody attacked her");
    }

    [Fact]
    public void Where_nobody_lives_any_more_animals_moved_in()
    {
        var (_, _, island, herd) = Visit(IslandTheme.Ruins, IslandFolk.Nobody);
        Assert.Empty(herd.Parties);
        Assert.Contains(herd.All.Values, c => c.Rules.Attack != null);
        Assert.All(herd.All.Values, c => Assert.True(c.Band == null && !InWall(island.Shape, c.Home)));
    }

    // --- What people are like -------------------------------------------------------------------

    internal static void Put(Session s, ClientSession c, WorldIslands.Island island, Vector2 at) =>
        s.Server.PutAboard(c.LocalId, island.Id, new Vector3(at.X, island.Shape.GroundAt(at.X, at.Y) + 0.05f, at.Y));

    [Fact]
    public void The_halves_of_a_theme_go_together_in_many_ways()
    {
        var all = Enumerable.Range(1, 20_000).Select(s => ((uint)s, Theme: Town.ThemeOf((uint)s))).Where(s => s.Theme is not (IslandTheme.Vault or IslandTheme.Wild))
            .Select(s => (s.Theme, Town.LookOf(s.Theme, s.Item1), Town.FolkOf(s.Theme, s.Item1), Town.EventOf(s.Theme, s.Item1))).ToList();
        Assert.True(all.Distinct().Count() > 1200, $"only {all.Distinct().Count()}");
        Assert.Equal(Enum.GetValues<IslandLook>().Length, all.Select(a => a.Item2).Distinct().Count());
        Assert.Equal(Enum.GetValues<IslandFolk>().Length, all.Select(a => a.Item3).Distinct().Count());
        Assert.Equal(Enum.GetValues<IslandEvent>().Length, all.Select(a => a.Item4).Distinct().Count());
        // Palaces mostly look down on people, and temples mostly have warriors.
        Assert.InRange(all.Where(a => a.Theme == IslandTheme.Palace).Average(a => a.Item3 == IslandFolk.Haughty ? 1f : 0f), 0.35f, 0.55f);
        Assert.InRange(all.Where(a => a.Theme == IslandTheme.Temple).Average(a => a.Item3 == IslandFolk.Warlike ? 1f : 0f), 0.35f, 0.55f);
        var palace = Shapes(IslandTheme.Palace, 200, Near).First(p => p.Town is { Look: IslandLook.White, Folk: IslandFolk.Haughty, Event: IslandEvent.None, Landmark: IslandLandmark.None } && !p.Wonders.Any && p.Customs.About == "");
        Assert.Equal("A white palace. Its people look right past you, as if you were a peasant.", palace.About);
    }

    [Fact]
    public void In_a_palace_nobody_cares_about_strangers_until_one_steals()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Palace, IslandFolk.Haughty);
        var trader = herd.Parties.First(p => p.Trader != null);
        float yaw = trader.Trader!.Trail.Latest.Facing;
        Put(s, ann, island, trader.At + new Vector2(-MathF.Sin(yaw), -MathF.Cos(yaw)) * 1.9f);
        var heard = new List<TradeResult>();
        ann.Dealt += (result, _) => heard.Add(result);
        int hurt = 0;
        ann.Hurt += (_, _, _) => hurt++;
        s.Run(30);
        ann.Talk(trader.Trader.Id);
        s.Run(10);
        Assert.Equal([TradeResult.Beneath], heard);
        if (ann.Shops.GetValueOrDefault(trader.Trader.Id) is { } shop)
        {
            Assert.True(shop.Kind == ShopKind.Stall || shop.Lots.Count == 0);
            ann.HandIn(shop, 0);
            s.Run(8);
            Assert.Equal([TradeResult.Beneath, TradeResult.Beneath], heard);
        }
        s.Run(300);
        Assert.Equal(0, hurt);
        Assert.All(herd.All.Values, c => Assert.Equal(WorldCreatures.Mood.Calm, c.Mood));
        // The chest that is closest to a guard
        var guards = herd.Parties.Select(p => p.Guard).OfType<WorldCreatures.Creature>().ToList();
        var chest = island.Shape.Chests.MinBy(c => guards.Min(g => Vector3.Distance(herd.PositionOf(g, s.Server.CurrentTick), c.At)));
        s.Server.PutAboard(ann.LocalId, island.Id, chest.At + Vector3.Transform(new Vector3(0f, 0.1f, 1.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, chest.Yaw)));
        s.Run(30);
        var it = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Cache).MinBy(o => Vector3.Distance(o.Placed.Position, chest.At))!;
        bool sees = guards.Any(g => Vector3.Distance(herd.PositionOf(g, s.Server.CurrentTick), chest.At) < 26f);
        ann.PickUp(it.Id);
        s.Run(20);
        Assert.Equal(CacheState.Opening, ann.Objects.Values.Where(o => o.Kind == ObjectKind.Cache).MinBy(o => Vector3.Distance(o.Placed.Position, chest.At))!.State);
        Assert.Equal(sees, guards.Any(g => g.Mood != WorldCreatures.Mood.Calm));
    }

    [Theory]
    [InlineData(IslandTheme.Temple, false)]
    [InlineData(IslandTheme.Temple, true)]
    [InlineData(IslandTheme.Castle, false)]
    public void Warriors_fight_one_at_a_time_and_give_up_their_chests_when_beaten(IslandTheme theme, bool far)
    {
        var (s, ann, island, herd) = Visit(theme, IslandFolk.Warlike, far);
        var order = s.Server.OrderOn(island.Id)!;
        Assert.DoesNotContain(order.Members, c => c.Rules.Kind == CreatureKind.Archer);
        var chests = () => s.Objects.Ids.Where(id => s.Objects.FrameOf(id) == island.Id && s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache).ToList();
        s.Run(5);
        Assert.NotEmpty(chests());
        Assert.All(chests(), id => Assert.True(s.Objects.IsGuarded(id)));
        var fought = new HashSet<uint>();
        for (int all = order.Members.Count; all > 0; all--)
        {
            Put(s, ann, island, order.At + new Vector2(1f, 0.5f));
            for (int i = 0; i < 40 && !order.Members.Any(c => c.Mood == WorldCreatures.Mood.Hunting); i++)
            {
                s.Run(15);
                Assert.True(order.Members.Count(c => c.Mood != WorldCreatures.Mood.Calm) <= 1, "two come at once");
            }
            var one = Assert.Single(order.Members, c => c.Mood == WorldCreatures.Mood.Hunting);
            Assert.Equal(all == 1, one.Rules.Kind == CreatureKind.Chief);
            Assert.True(fought.Add(one.Id));
            herd.Hurt(one, 100_000, s.Server.CurrentTick);
        }
        s.Run(5);
        Assert.True(order.Beaten);
        Assert.NotEmpty(chests());
        Assert.All(chests(), id => Assert.False(s.Objects.IsGuarded(id)));
    }

    [Fact]
    public void The_shy_run_away_and_the_friendly_turn_to_whoever_comes()
    {
        foreach (var folk in new[] { IslandFolk.Shy, IslandFolk.Friendly })
        {
            var (s, ann, island, herd) = Visit(IslandTheme.Village, folk, what: IslandEvent.None);
            Assert.Equal(folk == IslandFolk.Friendly, herd.Parties.Any(p => p.Trader != null));
            // One may stand in a corner with no way out, but not several.
            int did = 0;
            var some = herd.All.Values.Where(c => c.Rules.Kind == CreatureKind.Villager).Take(4).ToList();
            foreach (var villager in some)
            {
                Put(s, ann, island, villager.Trail.At(s.Server.CurrentTick) + new Vector2(2.5f, 0f));
                s.Run(150);
                var now = villager.Trail.At(s.Server.CurrentTick);
                var her = new Vector2(ann.Predicted.Position.X, ann.Predicted.Position.Z);
                if (folk == IslandFolk.Shy ? Vector2.Distance(now, her) > 6f : MathF.Abs(MathF.IEEERemainder(villager.Trail.Latest.Facing - Leg.FacingTo(now, her), MathF.Tau)) < 0.4f)
                    did++;
            }
            Assert.True(did >= some.Count - 1, $"only {did} of {some.Count} {folk} ones");
        }
    }

    // --- What is going on -----------------------------------------------------------------------

    [Fact]
    public void Whoever_drives_the_bandits_away_is_thanked()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Village, IslandFolk.Friendly, what: IslandEvent.Besieged);
        var camp = island.Shape.Town!.Siege!.Value;
        var bandits = herd.All.Values.Where(c => c.Band != null).ToList();
        Assert.NotEmpty(bandits);
        Assert.All(bandits, c => Assert.InRange(Vector2.Distance(c.Home, camp), 0f, 8f));
        Put(s, ann, island, new Vector2(island.Shape.Heart.X, island.Shape.Heart.Z) + new Vector2(3f, 3f));
        var heard = new List<(TradeResult Result, int Coins)>();
        ann.Dealt += (result, coins) => heard.Add((result, coins));
        s.Run(10);
        foreach (var c in bandits)
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
        s.Run(10);
        var (told, coins) = Assert.Single(heard);
        Assert.Equal(TradeResult.Thanks, told);
        Assert.Equal(coins, ann.Pack.CountOf(LivingTests.Real.Trade!.Coin.Index));
    }

    [Fact]
    public void Those_who_starve_want_food_and_those_who_feast_have_everything()
    {
        var data = LivingTests.Real;
        var hungry = Visit(IslandTheme.Village, IslandFolk.Friendly, what: IslandEvent.Hungry).Herd.Parties[0];
        Assert.All(data.Items.Where(i => i.Food > 0 && i.Value > 0f), i => Assert.Contains(i, hungry.Wants));
        var feast = Visit(IslandTheme.Village, IslandFolk.Friendly, what: IslandEvent.Feast).Herd.Parties[0];
        Assert.Equal(data.Trade!.Stock.Count, feast.Stock.Count);
    }

    [Fact]
    public void Riches_mean_twice_as_many_chests()
    {
        double Chests(IslandEvent what) => Shapes(IslandTheme.Temple, 300, Near, IslandFolk.Warlike).Where(i => i.Town!.Event == what).Take(12).Average(i => i.Chests.Count);
        Assert.True(Chests(IslandEvent.Rich) > Chests(IslandEvent.None) * 1.4);
    }
}
