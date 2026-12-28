using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Islands with cannons and ballistas: where those stand, whom they are for, and how to get past them. And that no two islands are alike.</summary>
public sealed class FortTests(ITestOutputHelper output)
{
    private static GameData Data => LivingTests.Real;

    private static (Session S, ClientSession Ann, WorldIslands.Island Island, GameServer.Fort Fort, List<TradeResult> Heard) Besiege(Defense defense, IslandTheme theme = IslandTheme.Fortress, bool pirates = false)
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var s = new Session(GatherTests.Land.Starts[0] is var land ? new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z) : default, null, Data, islands: true, tame: false, islandSeed: seed, themes: [theme], pirates: pirates ? null : false);
            if (s.Server.Islands!.All.Values.FirstOrDefault(i => i.Shape.Town?.Defense == defense && !i.Shape.Far) is not { } island || s.Server.FortOn(island.Id) is not { } fort)
                continue;
            var ann = s.Join("Ann");
            ann.GiveItem(Data.Find("glider")!.Index, 1);
            s.Run(2);
            var heard = new List<TradeResult>();
            ann.Dealt += (what, _) => heard.Add(what);
            return (s, ann, island, fort, heard);
        }
        throw new InvalidOperationException($"No {theme} has guns like that.");
    }

    /// <summary>Hangs from a glider in the air, this far in front of the first gun, or between the first two.</summary>
    private static void Hover(Session s, ClientSession c, GameServer.Fort fort, float far, int ticks, Func<bool>? until = null, bool between = false)
    {
        for (int i = 0; i < ticks && until?.Invoke() != true; i++)
        {
            var gun = fort.Town.Guns[0];
            float yaw = between ? gun.Yaw + MathF.IEEERemainder(fort.Town.Guns[1].Yaw - gun.Yaw, MathF.Tau) / 2f : gun.Yaw;
            var from = between ? (gun.Middle + fort.Town.Guns[1].Middle) / 2f : gun.Middle;
            s.Server.PutAboard(c.LocalId, 0, s.Server.Frames.At(fort.Island.Id, s.Server.CurrentTick).ToWorld(from + GunSpot.Way(yaw, 0.1f) * far), gliding: true);
            s.Server.Heal(c.LocalId);
            s.Run(1);
        }
    }

    private static void Land(Session s, ClientSession c, GameServer.Fort fort, int ticks, Func<bool>? until = null)
    {
        // Beside the wind that rises there
        var (wind, heart) = (fort.Island.Shape.Site(SiteKind.Wind).At, fort.Island.Shape.Heart);
        var flat = Vector2.Normalize(new(heart.Z - wind.Z, wind.X - heart.X)) * (Locomotion.WindRadius + 1f) + new Vector2(wind.X, wind.Z);
        var at = new Vector3(flat.X, fort.Island.Shape.GroundAt(flat.X, flat.Y), flat.Y);
        for (int i = 0; i < ticks && until?.Invoke() != true; i++)
        {
            if (i % 10 == 0)
                s.Server.PutAboard(c.LocalId, fort.Island.Id, at + new Vector3(0f, 0.02f, 0f));
            s.Server.Heal(c.LocalId);
            s.Run(1);
        }
    }

    private static string Safe(Session s, ClientSession c, GameServer.Fort fort)
    {
        var at = s.Server.Frames.At(fort.Island.Id, s.Server.CurrentTick).ToLocal(s.Server.WorldOf(c.LocalId)) + new Vector3(0f, 0.9f, 0f);
        return $"whoever stands at {at} is safe from {string.Join(", ", fort.Town.Guns.Select(g => $"{g.At} {g.Yaw:0.0}, {Vector3.Distance(g.At, at):0} m: {g.Towards(60f, at, default)}"))}";
    }

    [Fact]
    public void All_ways_to_defend_an_island_come_up_and_only_those_who_attack_others_shoot_at_people()
    {
        var found = new Dictionary<Defense, int>();
        int islands = 0;
        for (uint seed = 1; seed < 20_000; seed++)
        {
            var theme = Town.ThemeOf(seed);
            var folk = Town.FolkOf(theme, seed);
            var what = Arms.DefenseOf(theme, folk, seed);
            islands++;
            found[what] = found.GetValueOrDefault(what) + 1;
            if (what is not (Defense.None or Defense.Watch))
                Assert.False(Folks.Settled(folk) || folk == IslandFolk.Nobody, $"{folk} with {what}");
        }
        Assert.Equal(Enum.GetValues<Defense>().Length, found.Count);
        float armed = 1f - (float)found[Defense.None] / islands;
        output.WriteLine($"{armed:P1} have guns: {string.Join(", ", found)}");
        Assert.InRange(armed, 0.1f, 0.3f);
        foreach (var what in Enum.GetValues<Defense>().Where(d => d != Defense.None))
            Assert.NotEmpty(Arms.Named(what, Armament.Both));
        // Nobody who arrives on an island from before has ever seen a gun there.
        Assert.All(Enumerable.Range(1, 60), s => Assert.True(new IslandShape((uint)s, 70.25f).Town is not { Guns.Count: > 0 }));
    }

    [Theory]
    [InlineData(IslandTheme.Fortress)]
    [InlineData(IslandTheme.Castle)]
    [InlineData(IslandTheme.Stockade)]
    [InlineData(IslandTheme.Harbor)]
    [InlineData(IslandTheme.City)]
    [InlineData(IslandTheme.Foundry)]
    [InlineData(IslandTheme.Village)]
    [InlineData(IslandTheme.Temple)]
    public void Guns_stand_where_someone_can_fire_them_and_look_outward(IslandTheme theme)
    {
        int islands = 0, guns = 0, few = 0;
        foreach (float radius in new[] { 48.75f, Near, Large })
            foreach (var shape in Enumerable.Range(1, 60_000).Select(i => (uint)i).Where(s => IslandShape.ThemeOf(s, radius) == theme && Arms.DefenseOf(theme, Town.FolkOf(theme, s), s) != Defense.None).Take(8).Select(s => new IslandShape(s, radius)))
            {
                var town = shape.Town!;
                islands++;
                guns += town.Guns.Count;
                few += town.Guns.Count < 2 ? 1 : 0;
                if (town.Guns.Count > 0)
                    Assert.Contains(Arms.Named(town.Defense, town.Armament), shape.About);
                foreach (var gun in town.Guns)
                {
                    Vector2 at = new(gun.At.X, gun.At.Z), post = gun.Post, heart = new(shape.Heart.X, shape.Heart.Z);
                    Assert.True(gun.At.Y > shape.GroundAt(at.X, at.Y) + 0.7f, "it isn't raised");
                    Assert.Equal(gun.At.Y, shape.GroundNear(post.X, post.Y, float.NaN));
                    Assert.False(shape.CoversAt(post, gun.At.Y, 0.38f), $"{theme}: nobody can stand behind the gun at {gun.At}");
                    Assert.True(Vector2.Dot(Vector2.Normalize(at - heart), new Vector2(MathF.Sin(gun.Yaw), MathF.Cos(gun.Yaw))) > 0.6f, "it points at its own people");
                    // Nothing right before the barrel, even when it points down.
                    foreach (float pitch in new[] { GunSpot.Lowest, 0f, GunSpot.Highest })
                        foreach (float yaw in new[] { -1f, 0f, 1f })
                            for (float far = GunSpot.Muzzle; far < 2.6f; far += 0.1f)
                                Assert.All(shape.WallsNear(at, 4f), w => Assert.True(w.DistanceTo(gun.Middle + GunSpot.Way(gun.Yaw + yaw, pitch) * far) > 0.02f, $"{theme}: a wall before the gun at {gun.At}, {w.Center - gun.At}"));
                }
            }
        output.WriteLine($"{theme}: {guns} guns on {islands} islands, {few} with fewer than two");
        Assert.True(islands >= 20 && guns >= islands * 2 && few * 3 <= islands, $"{guns} guns on {islands} islands, {few} with fewer than two");
    }

    [Theory]
    [InlineData(80f)]
    [InlineData(GunBoltSpeed)]
    public void They_aim_so_that_they_would_hit_whoever_flies_straight_on(float speed)
    {
        var gun = new GunSpot(new Vector3(3f, 12f, -20f), 0.4f, false, 2f);
        foreach (var (off, moving) in new[] { (new Vector3(20f, 15f, 90f), new Vector3(-6f, -1f, -9f)), (new Vector3(-15f, -8f, 60f), new Vector3(8f, -2f, 3f)), (new Vector3(5f, 2f, 25f), default) })
        {
            Vector3 at = gun.At + off;
            var (yaw, pitch) = Assert.NotNull(gun.Towards(speed, at, moving, 0.5f));
            var ball = ArrowFlight.Launch(0, gun.Middle, GunSpot.Way(yaw, pitch) * speed);
            float closest = Enumerable.Range(0, 2000).Min(i => Vector3.Distance(ball.At(i * 0.05), at + moving * (0.5f + i * 0.05f * SimConfig.TickDelta)));
            Assert.True(closest < 0.7f, $"misses by {closest} m");
        }
        Assert.Null(gun.Towards(speed, gun.At - GunSpot.Way(gun.Yaw, 0f) * 40f, default));
        Assert.Null(gun.Towards(speed, gun.At + GunSpot.Way(gun.Yaw, 0f) * 5f - new Vector3(0f, 4f, 0f), default));
    }
    private const float GunBoltSpeed = 60f;

    [Fact]
    public void Some_fire_at_whoever_comes_near_and_everyone_sees_them_aim_first()
    {
        var (s, ann, _, fort, heard) = Besiege(Defense.Approach);
        Hover(s, ann, fort, 220f, 200);
        Assert.Equal(0, fort.Shots);
        var aims = new List<(bool Fires, uint Tick)>();
        ann.GunAimed += (_, _, _, _, fires) => aims.Add((fires, s.Server.CurrentTick));
        Hover(s, ann, fort, 60f, 900, () => fort.Shots >= 3);
        Assert.True(fort.Shots >= 3, $"{fort.Shots} shots");
        Assert.Single(heard, TradeResult.GunsAim);
        Assert.True(aims.First(a => a.Fires).Tick - aims[0].Tick > 25, "nobody could have seen it coming");
        Land(s, ann, fort, 900, () => fort.Shots >= 6);
        Assert.True(fort.Shots >= 6, Safe(s, ann, fort));
    }

    [Fact]
    public void Some_wait_until_someone_sets_foot_on_the_island()
    {
        var (s, ann, _, fort, heard) = Besiege(Defense.Landing);
        Hover(s, ann, fort, 60f, 400);
        Assert.Equal((0, 0), (fort.Shots, heard.Count));
        Land(s, ann, fort, 900, () => fort.Shots > 0);
        Assert.Contains(TradeResult.GunsWake, heard);
        Assert.True(fort.Shots > 0, Safe(s, ann, fort));
        // Now they also shoot at whoever flees.
        int before = fort.Shots;
        Hover(s, ann, fort, 60f, 900, () => fort.Shots > before);
        Assert.True(fort.Shots > before);
    }

    [Fact]
    public void Whoever_gets_through_to_warriors_is_left_alone_by_their_guns()
    {
        var (s, ann, _, fort, _) = Besiege(Defense.Gauntlet);
        Land(s, ann, fort, 400);
        Assert.Equal(0, fort.Shots);
        Hover(s, ann, fort, 60f, 600, () => fort.Shots > 0);
        Assert.True(fort.Shots > 0);
    }

    [Fact]
    public void Some_warn_once_and_leave_time_to_turn_around()
    {
        var (s, ann, _, fort, heard) = Besiege(Defense.Warning);
        Hover(s, ann, fort, 60f, 300, () => fort.Shots > 0);
        Assert.Equal((1, TradeResult.GunsWarn), (fort.Shots, Assert.Single(heard)));
        uint warned = s.Server.CurrentTick;
        Hover(s, ann, fort, 60f, 270);
        Assert.Equal(1, fort.Shots);
        Hover(s, ann, fort, 60f, 600, () => fort.Shots > 1);
        Assert.True(fort.Shots > 1 && s.Server.CurrentTick - warned > 280);
    }

    [Fact]
    public void Some_fire_all_at_once()
    {
        var (s, ann, _, fort, _) = Besiege(Defense.Volley);
        Hover(s, ann, fort, 45f, 600, () => fort.Shots > 0, between: true);
        Hover(s, ann, fort, 45f, 20, between: true);
        int volley = fort.Shots;
        Assert.True(volley >= 2, $"{volley} at once");
        Hover(s, ann, fort, 45f, 300, between: true);
        Assert.Equal(volley, fort.Shots);
    }

    [Fact]
    public void Without_anyone_behind_them_guns_are_silent()
    {
        var (s, ann, island, fort, heard) = Besiege(Defense.Approach);
        var herd = s.Server.HerdOn(island.Id)!;
        Assert.Equal(fort.Town.Guns.Count, fort.Crew.Members.Count);
        Land(s, ann, fort, 10);
        foreach (var c in fort.Crew.Members.ToList())
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
        s.Run(5);
        Assert.Contains(TradeResult.GunsSilent, heard);
        int before = fort.Shots;
        Hover(s, ann, fort, 60f, 500);
        Assert.Equal(before, fort.Shots);
    }

    [Fact]
    public void Those_who_fire_them_stay_up_there_and_fight_whoever_comes_to_them()
    {
        var (s, ann, island, fort, _) = Besiege(Defense.Approach);
        var herd = s.Server.HerdOn(island.Id)!;
        Land(s, ann, fort, 200);
        Assert.All(fort.Crew.Members, c => Assert.True(Vector2.Distance(c.Trail.At(s.Server.CurrentTick), c.Home) < 1f));
        for (int i = 0; i < fort.Town.Guns.Count; i++)
            Assert.Equal(fort.Town.Guns[i].At.Y, herd.PositionOf(fort.Crew.Members[i], s.Server.CurrentTick).Y, 0.01f);
        // Beside them, behind the gun
        var gun = fort.Town.Guns[0];
        var one = fort.Crew.Members[0];
        var aside = new Vector2(MathF.Cos(gun.Yaw), -MathF.Sin(gun.Yaw));
        var there = gun.Post + aside * 1.3f;
        for (int i = 0; i < 200 && one.Mood != WorldCreatures.Mood.Hunting; i++)
        {
            s.Server.PutAboard(ann.LocalId, island.Id, new Vector3(there.X, gun.At.Y + 0.02f, there.Y));
            s.Server.Heal(ann.LocalId);
            s.Run(1);
        }
        Assert.Equal(WorldCreatures.Mood.Hunting, one.Mood);
        Hover(s, ann, fort, 110f, 400);
        Assert.True(one.AtPost(s.Server.CurrentTick), $"never went back to the gun: {one.Mood} at {herd.PositionOf(one, s.Server.CurrentTick)}, high {one.High}, home {one.Home} {one.HomeHigh}, busy {one.Busy} now {s.Server.CurrentTick}");
    }

    private static Ship Ship(Session s, GameServer.Fort fort, float far)
    {
        var gun = fort.Town.Guns[0];
        var at = s.Server.Frames.At(fort.Island.Id, s.Server.CurrentTick).ToWorld(gun.Middle + GunSpot.Way(gun.Yaw, 0.05f) * far);
        (string Item, Place At)[] small = [("keel", default), ("keel", new(0, 0, 1)), ("wood_floor", new(-1, 0, 0)), ("wood_floor", new(1, 0, 0)), ("wood_floor", new(-1, 0, 1)), ("wood_floor", new(1, 0, 1)),
            ("wood_pillar", new(-1, 0, 0)), ("wood_pillar", new(2, 0, 0)), ("wood_pillar", new(-1, 0, 2)), ("wood_pillar", new(2, 0, 2)), ("balloon", new(-1, 1, 0)), ("balloon", new(1, 1, 0)), ("balloon", new(-1, 1, 1)), ("balloon", new(1, 1, 1)), ("helm", new(0, 0, 1))];
        var ship = s.Server.Launch(small.Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), at, 0.4f, "ann");
        ship.Tied = -1;
        ship.Afloat = true;
        return ship;
    }

    [Fact]
    public void Some_guns_are_only_for_ships_and_only_for_those_with_someone_aboard()
    {
        var (s, ann, _, fort, heard) = Besiege(Defense.Ships);
        Hover(s, ann, fort, 60f, 400);
        Assert.Equal(0, fort.Shots);
        var ship = Ship(s, fort, 55f);
        Hover(s, ann, fort, 250f, 300);
        Assert.Equal(0, fort.Shots);
        float Whole() => ship.Hull.Buildings.Values.Sum(b => b.Pieces.Count);
        float before = Whole();
        for (int i = 0; i < 1500 && fort.Shots < 8; i++)
        {
            s.Server.Heal(ann.LocalId);
            if (i % 10 == 0 && Whole() > 0)
                s.Server.PutAboard(ann.LocalId, ship.Id, new Vector3(0.5f, 0.3f, 0.5f));
            s.Run(1);
        }
        Assert.True(fort.Shots > 0, "nobody fires at the ship");
        Assert.Contains(TradeResult.GunsAim, heard);
    }

    [Fact]
    public void Peaceful_people_shoot_at_pirates_and_at_nobody_else()
    {
        var (s, ann, _, fort, heard) = Besiege(Defense.Watch, IslandTheme.Harbor, pirates: true);
        Hover(s, ann, fort, 60f, 300);
        Land(s, ann, fort, 200);
        Assert.Equal(0, fort.Shots);
        var gun = fort.Town.Guns[0];
        var pirates = s.Server.AddPirates(s.Server.Frames.At(fort.Island.Id, s.Server.CurrentTick).ToWorld(gun.Middle + GunSpot.Way(gun.Yaw, 0.1f) * 70f), gun.Yaw, "sloop")!;
        for (int i = 0; i < 900 && fort.Shots == 0; i++)
            s.Run(1);
        Assert.True(fort.Shots > 0);
        Assert.DoesNotContain(TradeResult.GunsAim, heard);
        Assert.NotNull(pirates);
    }

    [Fact]
    public void Two_islands_that_are_there_at_the_same_time_are_never_alike()
    {
        var rules = Data.Islands!;
        int times = 0, people = 0;
        Parallel.For(1, 5, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var islands = new WorldIslands(MainlandTests.Land, rules, null, 0, 6f, new Random(seed));
            int came = islands.All.Count;
            for (uint tick = 0; tick < 900 * SimConfig.TickRate; tick += 5 * SimConfig.TickRate)
            {
                if (!islands.Update(tick) && tick > 0)
                    continue;
                Interlocked.Increment(ref times);
                var all = islands.All.Values.Select(i => IslandTraits.Of(i.Frame.ShapeSeed, i.Frame.Radius)).ToList();
                var built = all.Where(t => t.Folk != null).ToList();
                Assert.Equal(built.Count, built.DistinctBy(t => t.Theme).Count());
                Assert.Equal(all.Count, all.DistinctBy(t => (t.Theme, t.What)).Count());
                Assert.Equal(all.Count, islands.All.Values.DistinctBy(i => i.Shape.Name).Count());
                if (built.DistinctBy(t => t.Folk).Count() == built.Count)
                    Interlocked.Increment(ref people);
                came = Math.Max(came, islands.NextId - 1);
            }
            output.WriteLine($"{islands.All.Count} at once, {came} came");
            Assert.True(islands.All.Count >= (rules.Count + rules.Far!.Count) * MainlandTests.Land.Radius / 1000f * 0.8f);
        });
        output.WriteLine($"looked {times} times, and {people} of those nobody behaved like others");
        Assert.True(people >= times * 0.9f);
    }
}
