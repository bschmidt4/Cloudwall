using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Mood = Cloudwall.Server.WorldCreatures.Mood;
using Person = Cloudwall.Server.WorldCreatures.Person;

namespace Cloudwall.Tests;

/// <summary>An island with its people and animals, but without a server, and people who are wherever a test puts them.</summary>
internal sealed class Colony
{
    private static readonly TerrainMap Map = new(GatherTests.Land);
    public readonly IslandShape Shape;
    public readonly WorldCreatures Herd;
    public uint Tick = 100;
    public bool Night;
    /// <summary>Everyone who is there, by number.</summary>
    public readonly Dictionary<uint, Person> People = [];
    private uint _next = 1;

    public Colony(IslandShape shape, bool inhabited = true)
    {
        Shape = shape;
        Herd = new WorldCreatures(Map, LivingTests.Real.Animals!, (_, _) => false, null, false, shape, 1, () => _next++);
        Herd.Settle(Tick);
        if (inhabited && shape.Town is { } town && Folks.Settled(town.Folk))
            Herd.Inhabit(town, LivingTests.Real.Trade!, Tick);
    }

    public IReadOnlyList<WorldCreatures.Creature> Villagers => Herd.Parties[0].Villagers;
    public Vector2 Middle => Herd.Parties[0].Middle;
    public Vector2 At(WorldCreatures.Creature c) => c.Trail.At(Tick);

    /// <param name="looks">Where they look, or null if nobody can tell.</param>
    public void Put(uint id, Vector2 at, Vector2? looks = null, float pace = 0f) =>
        People[id] = new Person(id, new Vector3(at.X, Shape.GroundAt(at.X, at.Y), at.Y), Facing: looks is { } to ? Leg.FacingTo(at, to) : null, Pace: pace);

    public void Run(int ticks, Action? each = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            Tick++;
            each?.Invoke();
            var all = People.Values.ToList();
            Herd.Update(Tick, [.. all.Select(p => p.At)], all, all, Night);
        }
    }

    /// <summary>Runs until something is so. False if it never is.</summary>
    public bool Until(Func<bool> done, int ticks, Action? each = null)
    {
        for (int i = 0; i < ticks && !done(); i += 5)
            Run(5, each);
        return done();
    }
}

/// <summary>What people do on islands where they have a way of their own.</summary>
public sealed class FolkTests
{
    private static Colony Among(IslandFolk folk, params IslandTheme[] themes)
    {
        foreach (var theme in themes)
            foreach (var shape in Shapes(theme, 150, Near, folk).Where(s => s.Town!.Event == IslandEvent.None && s.Customs.Odd.Count == 0))
                return new Colony(shape);
        throw new InvalidOperationException($"no island of {folk} people");
    }

    /// <summary>Only the first of several traders has villagers around them. What the others' guards do once nobody is left to guard must not need any.</summary>
    [Theory]
    [InlineData(IslandFolk.Playful)]
    [InlineData(IslandFolk.Stalling)]
    [InlineData(IslandFolk.Quarreling)]
    [InlineData(IslandFolk.Adoring)]
    [InlineData(IslandFolk.Merry)]
    [InlineData(IslandFolk.Hiding)]
    [InlineData(IslandFolk.Racing)]
    [InlineData(IslandFolk.Curious)]
    [InlineData(IslandFolk.Devout)]
    [InlineData(IslandFolk.Busy)]
    [InlineData(IslandFolk.Helpful)]
    [InlineData(IslandFolk.Marching)]
    [InlineData(IslandFolk.Telling)]
    public void Guards_go_on_when_their_trader_is_gone(IslandFolk folk)
    {
        var all = Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild)).SelectMany(t => Shapes(t, 12, Near, folk)).Select(s => new Colony(s))
            .FirstOrDefault(c => c.Herd.Parties.Skip(1).Any(p => p.Trader != null && p.Guard != null));
        if (all == null)
            return;
        var party = all.Herd.Parties.Skip(1).First(p => p.Trader != null && p.Guard != null);
        all.Put(1, all.Middle + new Vector2(2f, 2f));
        all.Run(30);
        all.Herd.Hurt(party.Trader!, 100_000, all.Tick);
        all.Run(1500);
        // Nor when nobody else is left.
        foreach (var c in all.Villagers.ToList())
            all.Herd.Hurt(c, 100_000, all.Tick);
        all.Run(600);
    }

    [Fact]
    public void Everyone_who_lives_somewhere_has_people_there_whatever_they_are_like()
    {
        foreach (var folk in Enum.GetValues<IslandFolk>().Where(Folks.Settled))
        {
            var found = Enum.GetValues<IslandTheme>().Where(t => Town.FolkIn(t).Any(f => f.Folk == folk)).ToList();
            Assert.True(found.Count >= 2, $"{folk} people live in {found.Count} kinds of places");
            var all = Among(folk, [.. found]);
            Assert.NotEmpty(all.Villagers);
            Assert.Equal(folk is not (IslandFolk.Shy or IslandFolk.Haunted), all.Herd.Parties.Any(p => p.Trader != null));
            // They go on with it for a long time, with and without anyone there, and stay on their island.
            all.Run(600);
            all.Put(1, all.Middle);
            all.Run(1200);
            Assert.All(all.Herd.All.Values, c => Assert.False(float.IsNaN(all.Shape.GroundAt(all.At(c).X, all.At(c).Y)), $"one of the {folk} fell off"));
        }
    }

    [Fact]
    public void The_curious_come_close_but_stop_when_someone_looks()
    {
        var all = Among(IslandFolk.Curious, IslandTheme.Village, IslandTheme.Mushrooms);
        // Someone among them who looks at nobody
        var there = all.At(all.Villagers.MinBy(v => Vector2.Distance(all.At(v), all.Middle))!) is var near ? Vector2.Lerp(near, all.Middle, 0.5f) : default;
        int Close() => all.Villagers.Count(v => Vector2.Distance(all.At(v), there) < 4f);
        Assert.True(all.Until(() => Close() >= 1, 1800, () => all.Put(1, there)), "nobody came to have a look");
        // They go along when that person does.
        var one = all.Villagers.MinBy(v => Vector2.Distance(all.At(v), there))!;
        there = all.Middle;
        Assert.True(all.Until(() => Close() >= 1, 1800, () => all.Put(1, there)), "nobody came along");
        // But not as long as that person keeps an eye on them.
        var from = Enumerable.Range(0, 24).Select(i => all.At(one) + new Vector2(MathF.Cos(i * 0.26f), MathF.Sin(i * 0.26f)) * 9f).First(p => !float.IsNaN(all.Shape.GroundAt(p.X, p.Y)));
        void Stare() => all.Put(1, from, all.At(one));
        all.Run(15, Stare);
        var stood = all.At(one);
        all.Run(200, Stare);
        Assert.InRange(Vector2.Distance(stood, all.At(one)), 0f, 0.3f);
    }

    [Fact]
    public void The_devout_walk_in_a_line_and_kneel_together()
    {
        var all = Among(IslandFolk.Devout, IslandTheme.Monastery, IslandTheme.Shrine);
        all.Put(1, all.Middle + new Vector2(2f, 0f));
        int most = 0, walked = 0;
        for (int i = 0; i < 120; i++)
        {
            all.Run(30);
            most = Math.Max(most, all.Villagers.Count(v => v.Trail.Latest.Stance == Stance.Kneels));
            walked += all.Villagers.Count(v => v.Trail.Latest is { Speed: > 0f } leg && !leg.Over(all.Tick));
        }
        Assert.True(most >= all.Villagers.Count * 0.7f, $"only {most} of {all.Villagers.Count} knelt at once");
        Assert.True(walked > 120, $"{walked} walked");
    }

    [Fact]
    public void The_merry_dance_and_also_around_whoever_comes()
    {
        var all = Among(IslandFolk.Merry, IslandTheme.Fair, IslandTheme.Vineyard);
        all.Run(900);
        int dances = 0;
        all.Run(300, () => dances = Math.Max(dances, all.Villagers.Count(v => v.Trail.Latest.Stance == Stance.Dances)));
        Assert.True(dances >= all.Villagers.Count / 2, $"{dances} of {all.Villagers.Count} dance");
        var guest = all.Middle + new Vector2(0f, all.Herd.Parties[0].Round * 0.8f);
        all.Run(900, () => all.Put(1, guest));
        Assert.True(all.Villagers.Count(v => Vector2.Distance(all.At(v), guest) < 4f) >= 1, "nobody dances with the guest");
    }

    [Fact]
    public void The_busy_work_in_one_place_after_the_other()
    {
        var all = Among(IslandFolk.Busy, IslandTheme.Sawmill, IslandTheme.Quarry);
        all.Put(1, all.Middle);
        var worked = new Dictionary<uint, HashSet<(int, int)>>();
        // How long each job takes is random, so give them longer if need be.
        for (int round = 0; round < 4 && (round == 0 || !worked.Values.Any(places => places.Count >= 3)); round++)
            all.Run(5400, () =>
            {
                if (all.Tick % 30 == 0)
                    foreach (var v in all.Villagers.Where(v => v.Trail.Latest.Stance == Stance.Works))
                        (worked.TryGetValue(v.Id, out var places) ? places : worked[v.Id] = []).Add(((int)all.At(v).X, (int)all.At(v).Y));
            });
        Assert.True(worked.Count >= all.Villagers.Count * 0.6f, $"{worked.Count} of {all.Villagers.Count} worked");
        Assert.Contains(worked.Values, places => places.Count >= 3);
        // Each has a place for themselves.
        Assert.Equal(all.Villagers.Count(v => v.Job >= 0), all.Villagers.Where(v => v.Job >= 0).Select(v => v.Job).Distinct().Count());
    }

    [Fact]
    public void Those_who_work_look_at_what_they_work_on()
    {
        var all = Among(IslandFolk.Busy, IslandTheme.Sawmill);
        int looked = 0;
        all.Run(3000, () =>
        {
            foreach (var v in all.Villagers.Where(v => v.Trail.Latest.Stance == Stance.Works && v.Trail.Latest.Start == all.Tick - 1))
            {
                var (_, yaw) = all.Herd.Parties[0].Works[v.Job];
                Assert.InRange(Vector2.Distance(new(MathF.Sin(yaw), MathF.Cos(yaw)), new(-MathF.Sin(v.Trail.Latest.Facing), -MathF.Cos(v.Trail.Latest.Facing))), 0f, 0.05f);
                looked++;
            }
        });
        Assert.True(looked > 0);
    }

    [Fact]
    public void The_helpful_lead_someone_to_a_chest_and_wait_for_them()
    {
        var all = Among(IslandFolk.Helpful, IslandTheme.Archive, IslandTheme.Igloos, IslandTheme.Village);
        var chest = all.Middle + new Vector2(0f, 0f);
        // The farthest place around the square that one can walk to
        var spots = Enumerable.Range(0, 32).Select(i => all.Middle + new Vector2(MathF.Cos(i * 0.2f), MathF.Sin(i * 0.2f)) * (all.Herd.Parties[0].Round + 6f)).Where(p => !all.Shape.CoversAt(p, all.Shape.GroundAt(p.X, p.Y), 1f)).ToList();
        chest = spots[0];
        all.Herd.Finds = _ => chest;
        var at = all.At(all.Villagers.MinBy(v => Vector2.Distance(all.At(v), all.Middle))!) + new Vector2(2f, 0f);
        all.Put(7, at);
        all.Run(30);
        var guide = all.Villagers.Single(v => v.Id == all.Herd.Parties[0].Guide);
        // Whoever stays behind is waited for.
        all.Run(900);
        Assert.InRange(Vector2.Distance(all.At(guide), at), 0f, 14.5f);
        // Whoever comes along ends up there.
        bool there = all.Until(() => Vector2.Distance(all.At(guide), chest) < 3f, 3600, () =>
        {
            var to = all.At(guide) - at;
            if (to.Length() > 3f)
                at += to / to.Length() * 0.1f;
            all.Put(7, at);
        });
        Assert.True(there, $"the guide is {Vector2.Distance(all.At(guide), chest):F1} m from the chest");
        // Once it is empty they have nothing more to show.
        all.Herd.Finds = _ => null;
        all.Run(90);
        Assert.Equal(0u, all.Herd.Parties[0].Guide);
    }

    [Fact]
    public void A_guard_of_the_suspicious_follows_every_stranger_and_goes_back()
    {
        var all = Among(IslandFolk.Suspicious, IslandTheme.Prison, IslandTheme.Clockwork);
        var guards = all.Herd.Parties.Select(p => p.Guard).OfType<WorldCreatures.Creature>().ToList();
        Assert.NotEmpty(guards);
        all.Put(1, all.Middle);
        all.Run(900);
        Assert.Contains(guards, g => Vector2.Distance(all.At(g), all.Middle) < 6f);
        Assert.All(guards, g => Assert.Equal(Mood.Calm, g.Mood));
        all.People.Clear();
        all.Run(1800);
        Assert.True(guards.Count(g => Vector2.Distance(all.At(g), g.Home) < 1.5f) >= guards.Count - 1, "they didn't go back to their posts");
    }

    [Fact]
    public void Stone_figures_do_not_heal_at_once()
    {
        var all = Among(IslandFolk.Haunted, IslandTheme.Petrified, IslandTheme.Chess);
        all.Put(1, all.Middle);
        all.Run(30);
        var one = all.Villagers[0];
        all.Herd.Hurt(one, 1, all.Tick);
        all.Herd.Alarm(one.Party!, all.People[1], all.Tick);
        int left = one.Health;
        all.Run(200);
        Assert.Equal(left, one.Health);
        all.Run(1500);
        Assert.Equal(one.Most, one.Health);
    }

    [Fact]
    public void Playful_people_catch_visitors_and_can_be_caught()
    {
        var all = Among(IslandFolk.Playful, IslandTheme.Toys, IslandTheme.Orchard);
        var told = new List<(uint, bool)>();
        all.Herd.Tagged += (_, id, won) => told.Add((id, won));
        // Where one of them stands, so that the others can get there as well
        var spot = all.At(all.Villagers.MinBy(v => Vector2.Distance(all.At(v), all.Middle))!);
        all.Put(3, spot);
        Assert.True(all.Until(() => told.Contains((3, false)), 5400), "nobody caught the visitor");
        Assert.Equal(3u, all.Herd.Parties[0].ItIs);
        // Someone who runs as fast as a player does gets one of them.
        var at = spot;
        Assert.True(all.Until(() => told.Contains((3, true)), 5400, () =>
        {
            var to = all.At(all.Villagers.MinBy(v => Vector2.Distance(all.At(v), at))!) - at;
            if (to.Length() > 0.3f)
                at += to / to.Length() * 7.5f * SimConfig.TickDelta;
            all.Put(3, at, pace: 7.5f);
        }), "the visitor caught nobody");
        // Among themselves as well
        all.People.Clear();
        var had = new HashSet<uint>();
        all.Run(5400, () => had.Add(all.Herd.Parties[0].It));
        Assert.True(had.Count >= 3, $"{had.Count} had to catch someone");
    }

    [Fact]
    public void Stone_figures_only_move_while_nobody_looks()
    {
        var all = Among(IslandFolk.Haunted, IslandTheme.Petrified, IslandTheme.Chess);
        var touched = new List<uint>();
        all.Herd.Touches += (_, id) => touched.Add(id);
        var one = all.Villagers.MinBy(v => Vector2.Distance(all.At(v), all.Middle))!;
        var start = all.At(one);
        var at = start + new Vector2(8f, 0f);
        // Someone who keeps an eye on it can stand there for as long as they like.
        all.Run(20, () => all.Put(1, at, all.At(one)));
        var stood = all.At(one);
        all.Run(600, () => all.Put(1, at, all.At(one)));
        Assert.Equal(stood, all.At(one));
        // Whoever turns around is touched, and no more than every few seconds by each.
        // A wall or water may be in its way, so there is more than one place to stand.
        for (int side = 0; side < 4 && touched.Count == 0; side++)
        {
            at = all.At(one) + 8f * new Vector2(MathF.Cos(side * MathF.PI / 2f), MathF.Sin(side * MathF.PI / 2f));
            all.Until(() => touched.Count > 0, 1800, () => all.Put(1, at, at + (at - all.At(one))));
        }
        Assert.True(touched.Count > 0, "it never came");
        Assert.All(all.Villagers, v => Assert.Equal(Stance.Stone, v.Trail.Latest.Stance));
        int before = touched.Count;
        all.Run(90, () => all.Put(1, at));
        Assert.InRange(touched.Count - before, 0, all.Villagers.Count);
    }

    [Fact]
    public void Friendly_people_are_wolves_at_night_and_people_again_in_the_morning()
    {
        var all = Among(IslandFolk.Moonstruck, IslandTheme.Alchemy, IslandTheme.Igloos);
        all.Put(1, all.Middle + new Vector2(60f, 0f));
        all.Run(60);
        int villagers = all.Villagers.Count, traders = all.Herd.Parties.Count(p => p.Trader != null), guards = all.Herd.Parties.Count(p => p.Guard != null);
        Assert.DoesNotContain(all.Herd.All.Values, c => c.Rules.Kind == CreatureKind.Wolf);
        all.Night = true;
        all.Run(30);
        var wolves = all.Herd.All.Values.Where(c => c.Rules.Kind == CreatureKind.Wolf).ToList();
        Assert.Equal(villagers + traders + guards, wolves.Count);
        Assert.DoesNotContain(all.Herd.All.Values, c => c.Rules.Kind is CreatureKind.Villager or CreatureKind.Trader or CreatureKind.Guard);
        // They hunt whoever is still there.
        all.Put(1, all.At(wolves[0]) + new Vector2(4f, 0f));
        Assert.True(all.Until(() => wolves.Any(w => w.Mood == Mood.Hunting), 300), "no wolf cares");
        // Whoever of them died is missing in the morning, but every stall is open.
        var dead = all.Herd.All.Values.First(c => c.Cursed && all.Herd.Parties[0].Wolves!.Any(w => w.Now == c && w.Was == CreatureKind.Villager));
        all.Herd.Hurt(dead, 1000, all.Tick);
        all.People.Clear();
        all.Put(1, all.Middle + new Vector2(80f, 0f));
        all.Night = false;
        all.Run(30);
        Assert.DoesNotContain(all.Herd.All.Values, c => c.Rules.Kind == CreatureKind.Wolf);
        Assert.Equal((villagers - 1, traders, guards), (all.Villagers.Count, all.Herd.Parties.Count(p => p.Trader != null), all.Herd.Parties.Count(p => p.Guard != null)));
    }

    [Fact]
    public void Sleeping_bandits_wake_from_running_but_not_from_walking_by()
    {
        foreach (var (pace, wakes) in new[] { (4.5f, false), (7.5f, true) })
        {
            var (s, ann, island, herd) = Visit(IslandTheme.Stockade, IslandFolk.Drowsy);
            var band = Assert.Single(herd.Bands, b => b.Kind != Server.WorldCreatures.BandKind.Gunners);
            s.Run(30);
            Put(s, ann, island, band.At + new Vector2(0f, 60f) is var far && !float.IsNaN(island.Shape.GroundAt(far.X, far.Y)) ? far : band.At + new Vector2(0f, 40f));
            s.Run(60);
            Assert.All(band.Members, c => Assert.Equal((true, Stance.Sleeps), (c.Asleep, c.Trail.Latest.Stance)));
            // Near one of them, but not right beside any
            var beds = band.Members.Select(c => c.Trail.At(s.Server.CurrentTick)).ToList();
            var at = Enumerable.Range(0, 200).Select(i => band.At + new Vector2(MathF.Cos(i), MathF.Sin(i)) * (i * 0.1f)).First(p => beds.Min(b => Vector2.Distance(b, p)) is > 3.5f and < 6f);
            var person = new Person(ann.LocalId, new Vector3(at.X, island.Shape.GroundAt(at.X, at.Y), at.Y), Pace: pace);
            for (uint tick = s.Server.CurrentTick + 1, end = tick + 300; tick < end; tick++)
                herd.Update(tick, [person.At], [person], [person]);
            Assert.Equal(wakes, band.Members.Any(c => !c.Asleep));
            Assert.Equal(wakes, band.Members.Any(c => c.Mood == Mood.Hunting));
        }
    }

    [Fact]
    public void Whoever_is_hit_wakes_up()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Stockade, IslandFolk.Drowsy);
        var band = Assert.Single(herd.Bands, b => b.Kind != Server.WorldCreatures.BandKind.Gunners);
        Put(s, ann, island, band.At + new Vector2(0f, 40f));
        s.Run(30);
        var one = band.Members.First(c => c.Rules.Kind == CreatureKind.Bandit);
        Assert.True(one.Asleep);
        herd.Provoke(one, new Person(ann.LocalId, new Vector3(one.Home.X + 1f, 0f, one.Home.Y)), false, s.Server.CurrentTick);
        Assert.False(one.Asleep);
    }

    [Fact]
    public void Only_animals_that_fit_in_live_behind_fences_and_none_gets_out()
    {
        int hunters = 0;
        foreach (var shape in Shapes(IslandTheme.Menagerie, 5, Near).Concat(Shapes(IslandTheme.Ranch, 3, Near)))
        {
            var all = new Colony(shape);
            var penned = all.Herd.All.Values.Where(c => c.Penned > 0f).ToList();
            Assert.True(penned.Count >= 2, $"{penned.Count} animals in pens");
            hunters += penned.Count(c => c.Rules.Attack != null);
            all.Put(1, penned[0].Home + new Vector2(penned[0].Penned + 2f, 0f));
            for (int i = 0; i < 60; i++)
            {
                all.Run(30);
                Assert.All(penned, c => Assert.InRange(Vector2.Distance(all.At(c), c.Home), 0f, c.Penned + 0.5f));
                Assert.All(penned, c => Assert.Equal(Mood.Calm, c.Mood));
            }
        }
        Assert.True(hunters > 0);
    }

    [Fact]
    public void A_hunter_in_a_pen_goes_for_whoever_climbs_in()
    {
        var all = Shapes(IslandTheme.Menagerie, 20, Near).Select(s => new Colony(s)).First(a => a.Herd.All.Values.Any(c => c.Penned > 0f && c.Rules.Attack != null));
        var beast = all.Herd.All.Values.First(c => c.Penned > 0f && c.Rules.Attack != null);
        all.Put(1, beast.Home);
        all.Run(30);
        Assert.Equal(Mood.Hunting, beast.Mood);
        all.Put(1, beast.Home + new Vector2(beast.Penned + 3f, 0f));
        all.Run(120);
        Assert.Equal(Mood.Calm, beast.Mood);
    }
}

/// <summary>How animals differ from one island to the next.</summary>
public sealed class TemperTests
{
    private static IEnumerable<IslandShape> With(Temper temper, params WildLife[] life) =>
        Enumerable.Range(1, 200_000).Select(i => (uint)i).Where(s => IslandShape.ThemeOf(s, Near) == IslandTheme.Wild && Tempers.Of(s) == temper).Select(s => new IslandShape(s, Near)).Where(s => s.Temper == temper && life.Contains(s.Nature!.Life));

    private static Colony Herds(Temper temper, Func<Colony, bool>? fits = null) => With(temper, WildLife.Herds).Select(s => new Colony(s)).First(a => a.Herd.All.Values.Count(c => c.Rules.Attack == null) >= 6 && (fits == null || fits(a)));
    private static Colony Hunters(Temper temper, Func<Colony, bool>? fits = null) =>
        With(temper, WildLife.Hunters, WildLife.Both).Select(s => new Colony(s)).First(a => a.Herd.All.Values.Any(c => c.Rules.Attack != null) && (fits == null || fits(a)));

    private static WorldCreatures.Creature Hunter(Colony a, Func<WorldCreatures.Creature, bool>? fits = null) => a.Herd.All.Values.First(c => c.Rules.Attack != null && (fits == null || fits(c)));

    /// <summary>A place beside an animal that is still on the island.</summary>
    private static Vector2 Beside(Colony a, WorldCreatures.Creature c, float far) =>
        Enumerable.Range(0, 96).Select(i => a.At(c) + new Vector2(MathF.Cos(i * 0.26f), MathF.Sin(i * 0.26f)) * far * (1f - i / 24 * 0.2f)).First(p => !float.IsNaN(a.Shape.GroundAt(p.X, p.Y)) && MathF.Abs(a.Shape.GroundAt(p.X, p.Y) - a.Shape.GroundAt(a.At(c).X, a.At(c).Y)) < 1.5f);

    [Fact]
    public void All_ways_come_up_but_not_where_people_live_nor_on_islands_from_before()
    {
        Assert.Equal(Enum.GetValues<Temper>().Length, Enumerable.Range(1, 500).Select(s => Tempers.Of((uint)s)).Distinct().Count());
        Assert.InRange(Enumerable.Range(1, 5000).Count(s => Tempers.Of((uint)s) == Temper.Usual), 500, 950);
        for (uint seed = 1; seed < 60; seed++)
        {
            Assert.Equal(Temper.Usual, new IslandShape(seed, 90.25f).Temper);
            var shape = new IslandShape(seed, Near);
            if (shape.Town is { Folk: not IslandFolk.Nobody })
                Assert.Equal(Temper.Usual, shape.Temper);
            Assert.EndsWith(Tempers.About(shape.Temper) + shape.Wonders.About, shape.About);
        }
    }

    [Fact]
    public void Bold_animals_come_and_look_until_someone_hurts_them()
    {
        var all = Herds(Temper.Bold);
        var one = all.Herd.All.Values.First(c => c.Rules.Attack == null);
        var at = Beside(all, one, 8f);
        all.Put(1, at);
        Assert.True(all.Until(() => Vector2.Distance(all.At(one), at) < 4.5f, 2400), $"still {Vector2.Distance(all.At(one), at):F1} m away");
        one.Health += 100;
        all.Herd.Hurt(one, 1, all.Tick);
        all.Run(120);
        Assert.True(Vector2.Distance(all.At(one), at) > 6f, "it didn't run");
    }

    [Fact]
    public void Skittish_hunters_run_from_people()
    {
        var all = Hunters(Temper.Skittish);
        var one = Hunter(all);
        var at = Beside(all, one, 6f);
        all.Put(1, at);
        all.Run(120);
        Assert.True(Vector2.Distance(all.At(one), at) > 9f, $"only {Vector2.Distance(all.At(one), at):F1} m away");
        all.Herd.Provoke(one, all.People[1], false, all.Tick);
        all.Run(10);
        Assert.NotEqual(Mood.Hunting, one.Mood);
    }

    [Fact]
    public void When_one_runs_all_run()
    {
        // One herd in which not each is alone
        var all = Herds(Temper.Stampeding, a => a.Herd.All.Values.Where(c => c.Rules.Attack == null).ToList() is var animals && animals.Any(c => animals.Any(o => o != c && Vector2.Distance(a.At(o), a.At(c)) < 14f)));
        var herd = all.Herd.All.Values.Where(c => c.Rules.Attack == null).ToList();
        // One that has others around it, some of them too far away to notice anyone
        var one = herd.MaxBy(c => herd.Count(o => Vector2.Distance(all.At(o), all.At(c)) < 20f))!;
        var others = herd.Where(o => o != one && Vector2.Distance(all.At(o), all.At(one)) < 20f).ToList();
        Assert.NotEmpty(others);
        all.Put(1, Beside(all, one, one.Rules.Alarm * 0.5f));
        all.Run(20);
        Assert.All(others, o => Assert.NotEqual(0u, o.RunsSince));
    }

    [Fact]
    public void Hunters_that_wake_at_night_sleep_by_day()
    {
        var all = Hunters(Temper.Nocturnal, a => a.Herd.All.Values.Any(c => c.Rules.Attack is { PackLeast: <= 1 }));
        var one = Hunter(all, c => c.Rules.Attack!.PackLeast <= 1);
        all.Put(1, Beside(all, one, 5f));
        all.Run(300);
        Assert.Equal((Mood.Calm, Stance.Sleeps), (one.Mood, one.Trail.Latest.Stance));
        all.Night = true;
        Assert.True(all.Until(() => one.Mood != Mood.Calm, 300), "it still sleeps");
        Assert.False(one.Asleep);
    }

    [Fact]
    public void Some_hunters_leave_people_alone_until_someone_hurts_them()
    {
        var all = Hunters(Temper.Peaceful, a => a.Herd.All.Values.Any(c => c.Rules.Attack is { PackLeast: <= 1 }));
        var one = Hunter(all, c => c.Rules.Attack!.PackLeast <= 1);
        all.Run(300, () => all.Put(1, Beside(all, one, 3f)));
        Assert.Equal(Mood.Calm, one.Mood);
        all.Herd.Hurt(one, 1, all.Tick);
        all.Herd.Provoke(one, all.People[1], false, all.Tick);
        Assert.Equal(Mood.Hunting, one.Mood);
    }

    [Fact]
    public void Hunters_live_off_the_herds()
    {
        var shapes = With(Temper.Preying, WildLife.Both).Take(4).Select(s => new Colony(s)).ToList();
        int gone = 0, all = 0;
        foreach (var a in shapes)
        {
            int before = a.Herd.All.Values.Count(c => c.Rules.Attack == null);
            a.Run(2700);
            int after = a.Herd.All.Values.Count(c => c.Rules.Attack == null);
            (gone, all) = (gone + before - after, all + before);
        }
        // Some are caught, but not all at once.
        Assert.InRange(gone, 1, all - 1);
    }

    [Fact]
    public void Territorial_hunters_give_up_soon_and_relentless_ones_never_do()
    {
        foreach (var (temper, follows) in new[] { (Temper.Territorial, false), (Temper.Relentless, true) })
        {
            var all = Hunters(temper, a => a.Herd.All.Values.Any(c => c.Rules.Attack is { PackLeast: <= 1 } && c.Rules.Kind is not CreatureKind.Cat));
            var one = Hunter(all, c => c.Rules.Attack!.PackLeast <= 1 && c.Rules.Kind is not CreatureKind.Cat);
            var home = one.Home;
            all.Put(1, Beside(all, one, 4f));
            all.Herd.Provoke(one, all.People[1], false, all.Tick);
            Assert.Equal(Mood.Hunting, one.Mood);
            // Somewhat further away than any of them would usually go
            float far = one.Rules.Attack!.Chase * (follows ? 1.3f : 0.6f);
            var spot = Enumerable.Range(0, 24).Select(i => home + new Vector2(MathF.Cos(i * 0.26f), MathF.Sin(i * 0.26f)) * far).FirstOrDefault(p => !float.IsNaN(all.Shape.GroundAt(p.X, p.Y)));
            Assert.NotEqual(default, spot);
            all.Put(1, spot);
            all.Run(60);
            Assert.Equal(follows, one.Mood == Mood.Hunting);
        }
    }

    [Fact]
    public void Hunters_of_every_kind_help_each_other_where_they_are_united()
    {
        var all = Hunters(Temper.United);
        var one = Hunter(all);
        var other = all.Herd.Add(LivingTests.Real.Animals!.Kinds.First(k => k.Attack is { InCaves: 0, PackLeast: <= 1 } && k.Kind != one.Rules.Kind), Beside(all, one, 12f), all.Tick, site: 900);
        all.Put(1, Beside(all, one, 3f));
        all.Herd.Provoke(one, all.People[1], false, all.Tick);
        Assert.Equal((Mood.Hunting, 1u), (other.Mood, other.Prey));
    }

    // --- Those that came last -------------------------------------------------------------------

    [Fact]
    public void Some_herds_never_rest()
    {
        var all = Herds(Temper.Migrating);
        var herd = all.Herd.All.Values.Where(c => c.Rules.Attack == null).ToList();
        Vector2 Middle() => herd.Aggregate(Vector2.Zero, (sum, c) => sum + all.At(c)) / herd.Count;
        all.Run(3600);
        var before = Middle();
        Assert.True(herd.Count(c => Vector2.Distance(all.At(c), before) < 16f) >= herd.Count * 0.6f, "they are not together");
        all.Run(1500);
        Assert.True(Vector2.Distance(Middle(), before) > 15f, $"only {Vector2.Distance(Middle(), before):F0} m further");
    }

    [Fact]
    public void Some_animals_walk_behind_people()
    {
        var all = Herds(Temper.Trailing);
        var one = all.Herd.All.Values.First(c => c.Rules.Attack == null);
        var at = Beside(all, one, 14f);
        all.Put(1, at);
        Assert.True(all.Until(() => all.Herd.All.Values.Any(c => c.Rules.Attack == null && Vector2.Distance(all.At(c), at) < 4.5f), 1800), "none came");
        Assert.All(all.Herd.All.Values.Where(c => c.Rules.Attack == null), c => Assert.Equal(0u, c.RunsSince));
    }

    [Fact]
    public void Some_animals_play_dead_until_someone_is_right_beside_them()
    {
        var all = Herds(Temper.Feigning);
        var one = all.Herd.All.Values.First(c => c.Rules.Attack == null);
        all.Put(1, Beside(all, one, one.Rules.Alarm * 0.7f));
        all.Run(60);
        var lies = all.At(one);
        Assert.Equal(Stance.Sleeps, one.Trail.Latest.Stance);
        all.Put(1, lies + new Vector2(1f, 0f));
        all.Run(60);
        Assert.True(Vector2.Distance(all.At(one), lies) > 3f, "it still lies there");
        all.People.Clear();
        all.Run(600);
        Assert.NotEqual(Stance.Sleeps, one.Trail.Latest.Stance);
    }

    private static bool Alone(WorldCreatures.Creature c) => c.Rules.Attack is { PackLeast: <= 1 } && c.Rules.Kind is not CreatureKind.Cat;

    [Fact]
    public void Some_hunters_only_attack_those_who_look_away()
    {
        foreach (bool looks in new[] { true, false })
        {
            var all = Hunters(Temper.Stalking, a => a.Herd.All.Values.Any(Alone));
            var one = Hunter(all, Alone);
            var at = Beside(all, one, 8f);
            all.Run(900, () => all.Put(1, at, looks ? all.At(one) : at * 2f - all.At(one)));
            Assert.Equal(!looks, one.Angry || one.Mood == Mood.Hunting || one.Struck.Count > 0 || Vector2.Distance(all.At(one), at) < 4f);
        }
    }

    [Fact]
    public void Some_hunters_lie_in_wait_and_give_no_warning()
    {
        var all = Hunters(Temper.Ambushing, a => a.Herd.All.Values.Any(Alone));
        var one = Hunter(all, Alone);
        all.Run(300);
        Assert.Equal(Stance.Lurks, one.Trail.Latest.Stance);
        all.Put(1, Beside(all, one, 8f));
        all.Run(60);
        Assert.Equal(Mood.Calm, one.Mood);
        all.Put(1, Beside(all, one, 4f));
        all.Run(6);
        Assert.Equal(Mood.Hunting, one.Mood);
    }

    [Fact]
    public void Some_hunters_fight_each_other_but_not_to_the_death()
    {
        var all = Hunters(Temper.Feuding);
        var one = Hunter(all);
        all.Herd.Add(LivingTests.Real.Animals!.Kinds.First(k => k.Attack is { InCaves: 0, PackLeast: <= 1 } && k.Kind != one.Rules.Kind), Beside(all, one, 10f), all.Tick, site: 900);
        int bites = 0, before = all.Herd.All.Count;
        all.Herd.Bitten += _ => bites++;
        all.Run(3600);
        // How long it takes depends on who met whom.
        Assert.True(bites >= 2, $"{bites} bites");
        Assert.Equal(before, all.Herd.All.Count);
        Assert.Contains(all.Herd.All.Values, c => c.HungryAt > 0);
    }

    [Fact]
    public void Without_their_leader_hunters_run()
    {
        var all = Hunters(Temper.Led, a => a.Herd.All.Values.Count(c => c.Rules.Attack != null) >= 2);
        var hunters = all.Herd.All.Values.Where(c => c.Rules.Attack != null).ToList();
        var leader = Assert.Single(hunters, h => h.Strength > hunters.Min(o => o.Strength) + 0.2f);
        var other = hunters.First(h => h != leader);
        all.Herd.Hurt(leader, 100_000, all.Tick);
        var at = Beside(all, other, 4f);
        all.Put(1, at);
        all.Run(90);
        Assert.True(Vector2.Distance(all.At(other), at) > 7f, "it isn't afraid");
        Assert.NotEqual(Mood.Hunting, other.Mood);
    }

    [Fact]
    public void Some_hunters_come_when_another_animal_runs()
    {
        // Horses and rabbits are afraid from further away than hunters notice anyone here.
        foreach (var all in With(Temper.Alarming, WildLife.Both).Select(s => new Colony(s)).Take(40))
        {
            var pair = (from h in all.Herd.All.Values where h.Rules.Attack is { PackLeast: <= 1 } from o in all.Herd.All.Values where o.Rules.Attack == null && Vector2.Distance(all.At(h), all.At(o)) is > 26f and < 42f select (h, o)).FirstOrDefault();
            if (pair.h == null)
                continue;
            var spot = all.At(pair.o);
            float before = Vector2.Distance(all.At(pair.h), spot);
            all.Put(1, Beside(all, pair.o, 2f));
            all.Run(10);
            Assert.NotEqual(0u, pair.h.HeardUntil);
            all.People.Clear();
            all.Run(150);
            if (Vector2.Distance(all.At(pair.h), spot) < before - 8f)
                return;
        }
        Assert.Fail("none came");
    }

    [Fact]
    public void Some_hunters_are_only_dangerous_at_night()
    {
        var all = Hunters(Temper.Lunar, a => a.Herd.All.Values.Any(Alone));
        var one = Hunter(all, Alone);
        all.Run(300, () => all.Put(1, Beside(all, one, 3f)));
        Assert.Equal(Mood.Calm, one.Mood);
        all.Night = true;
        all.Run(150, () => all.Put(1, Beside(all, one, 3f)));
        Assert.Equal(Mood.Hunting, one.Mood);
    }

    [Fact]
    public void Whoever_kills_is_hunted_where_animals_take_revenge()
    {
        var all = Hunters(Temper.Vengeful, a => a.Herd.All.Values.Count(c => c.Rules.Attack != null) >= 2 && a.Herd.All.Values.Any(Alone));
        var one = Hunter(all, Alone);
        var at = Beside(all, one, 12f);
        all.Put(1, at);
        all.Run(300, () => all.Put(1, Beside(all, one, 5f)));
        Assert.Equal(Mood.Calm, one.Mood);
        all.Herd.Hurt(all.Herd.All.Values.First(c => c != one), 100_000, all.Tick);
        all.Run(60);
        Assert.Equal(Mood.Hunting, one.Mood);
    }
}
