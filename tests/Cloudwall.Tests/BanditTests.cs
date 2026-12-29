using System.Numerics;
using Cloudwall.Game.Client;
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

/// <summary>Camps and ambushes of hostile people, and things that go on for everyone nearby.</summary>
public sealed partial class BanditTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly BanditRules Rules = Data.Bandits!;
    private static Vector3 Field => BeastTests.Field;
    private static Vector2 Middle => new(Field.X, Field.Z);
    private static ItemKind Item(string id) => Data.Find(id)!;

    // --- The land -------------------------------------------------------------------------------

    [Fact]
    public void Every_region_has_camps_on_level_ground_away_from_where_people_arrive()
    {
        var land = MainlandTests.Land;
        var roads = RoadMap.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mainland.cwroads")));
        var regions = roads.Camps.GroupBy(c => land.BiomeAt((int)c.At.X, (int)c.At.Y)).ToDictionary(g => g.Key, g => g.ToList());
        Assert.Equal(8, regions.Count);
        Assert.All(regions.Values, camps => Assert.True(camps.Count >= 4));
        // Larger ones are further out.
        Assert.True(roads.Camps.Where(c => c.Size == 2).Average(c => c.At.Length()) > roads.Camps.Where(c => c.Size == 0).Average(c => c.At.Length()));
        foreach (var camp in roads.Camps)
        {
            Assert.All(land.Starts, s => Assert.True(Vector2.Distance(new Vector2(s.X, s.Z), camp.At) > 250f, $"{camp} is close to {s.Name}"));
            float height = land.SurfaceAt(camp.At.X, camp.At.Y);
            foreach (var (form, at, _) in CampPlan.Of(camp.Size, camp.Turn))
            {
                var there = camp.At + at;
                Assert.InRange(land.SurfaceAt(there.X, there.Y) - height, -4f, 4f);
                Assert.False(land.WaterAt(there.X, there.Y, out _) > land.SurfaceAt(there.X, there.Y), $"{form.Kind} of {camp} is in the water");
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Nothing_in_a_camp_stands_inside_something_else(int size)
    {
        var things = CampPlan.Of(size, 0.7f);
        Assert.Equal((1, 1), (things.Count(t => t.Form.Kind == ObjectKind.Campfire), things.Count(t => t.Form.Kind == ObjectKind.Cache)));
        ObjectPose Pose((ObjectForm Form, Vector2 At, float Yaw) t) => new(new Vector3(t.At.X, 0f, t.At.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, t.Yaw));
        foreach (var a in things)
            foreach (var b in things)
                if (a != b && !(a.Form.Kind == ObjectKind.Camp && b.Form.Kind == ObjectKind.Camp && a.Form.Variant == (byte)CampThing.Stakes && b.Form.Variant == (byte)CampThing.Stakes))
                    Assert.True(a.Form.DistanceOutside(Pose(a), new Vector3(b.At.X, 0.3f, b.At.Y)) > 0.3f, $"{b} is inside {a}");
        // Someone can walk in from the front to the chest.
        var chest = things.Single(t => t.Form.Kind == ObjectKind.Cache);
        (float sin, float cos) = MathF.SinCos(0.7f);
        var way = new Vector2(sin, cos);
        for (float far = 1f; far < CampPlan.RadiusOf(size) + 3f; far += 0.25f)
            Assert.All(things, t => Assert.True(t.Form.DistanceOutside(Pose(t), new Vector3(way.X * far, 0.5f, way.Y * far)) > 0.5f, $"{t} is in the way"));
        Assert.True(chest.At.Length() > 2f);
    }

    [Fact]
    public void There_is_no_getting_rich_from_wrong_rules()
    {
        void Wrong(string from, string to)
        {
            Assert.Contains(from, Data.RulesText);
            Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText, Data.RulesText.Replace(from, to), Data.RecipesText, Data.PiecesText));
        }
        Wrong("\"range\": 32", "\"range\": 0");
        Wrong("\"sizes\": [ { \"bandits\": 2, \"archers\": 1 }", "\"sizes\": [ { \"bandits\": 20, \"archers\": 1 }");
        Wrong("\"sizes\": [ { \"bandits\": 2, \"archers\": 1 },", "\"sizes\": [");
        Wrong("\"robbers\": { \"bandits\": 3, \"archers\": 1 }", "\"robbers\": { }");
        Wrong("\"beastStrength\": 2.4", "\"beastStrength\": 9");
        Wrong("\"heard\": 1200", "\"heard\": 100");
    }

    // --- Coming and going -----------------------------------------------------------------------

    /// <summary>Only the creatures, without a server around them.</summary>
    private sealed class Wild
    {
        public readonly TerrainMap Map = new(GatherTests.Land);
        public readonly WorldCreatures Creatures;
        public uint Tick = 1;
        public readonly List<string> Told = [];

        public Wild(BanditRules rules, IReadOnlyList<CampSite>? camps = null, float road = 600f)
        {
            Creatures = new WorldCreatures(Map, Data.Animals! with { Kinds = [] }, (_, _) => false);
            Creatures.Came += b => Told.Add($"came {b.Kind}");
            Creatures.Went += b => Told.Add($"went {b.Kind}");
            Creatures.Beaten += b => Told.Add($"beaten {b.Kind}");
            Vector2 a = Middle - new Vector2(road / 2f, 0f), b = Middle + new Vector2(road / 2f, 0f);
            Creatures.SettleBands(RoadMap.Create(GatherTests.Land.Id, [new("A", a.X, a.Y), new("B", b.X, b.Y)], 0, [new RoadWay(0, 1, [a, Middle, b])], camps), rules);
        }

        public void Run(int ticks, Vector3 who, bool prey = false)
        {
            for (int i = 0; i < ticks; i++, Tick++)
                Creatures.Update(Tick, [who], [], prey ? [new(7, who)] : []);
        }
    }

    private static readonly BanditRules OnlyCamps = Rules with { Ambushes = Rules.Ambushes with { Count = 0 }, Camps = Rules.Camps with { ReturnMinutes = 1f } };
    private static readonly Vector3 Far = Field + new Vector3(0f, 0f, 400f), Near = Field + new Vector3(0f, 0f, 60f);

    [Fact]
    public void A_camp_is_only_there_while_someone_is_near_and_the_dead_stay_dead_until_others_come()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 1)]);
        var camp = Assert.Single(w.Creatures.Bands);
        w.Run(60, Far);
        Assert.Empty(w.Creatures.All);
        w.Run(60, Near);
        Assert.Equal(["came Camp"], w.Told);
        Assert.Equal(6, camp.Members.Count);
        Assert.Equal(2, camp.Members.Count(c => c.Rules.Kind == CreatureKind.Archer));
        Assert.All(camp.Members, c => Assert.All(camp.Solid, t => Assert.True(t.Form.DistanceOutside(t.Pose, new Vector3(c.Home.X, 0.3f, c.Home.Y)) >= 0.4f)));
        w.Creatures.Hurt(camp.Members[0], 5000, w.Tick);
        w.Run(60, Far);
        Assert.Empty(w.Creatures.All);
        w.Run(60, Near);
        Assert.Equal(5, camp.Members.Count);
        foreach (var c in camp.Members.ToList())
            w.Creatures.Hurt(c, 5000, w.Tick);
        Assert.True(camp.Beaten);
        Assert.Equal(["came Camp", "went Camp", "came Camp", "beaten Camp"], w.Told);
        // As long as someone stays there nobody comes, and others need some time.
        w.Run(70 * SimConfig.TickRate, Near);
        Assert.Empty(w.Creatures.All);
        camp.BackAt = w.Tick + 200;
        w.Run(100, Far);
        w.Run(60, Near);
        Assert.Empty(camp.Members);
        w.Run(300, Far);
        w.Run(60, Near);
        Assert.Equal(6, camp.Members.Count);
        Assert.True(camp.Fresh);
    }

    [Fact]
    public void Whoever_builds_in_a_camp_keeps_others_from_coming_back()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 0)]);
        w.Creatures.Settled = (at, reach) => Vector2.Distance(at, Middle + new Vector2(30f, 0f)) < reach;
        w.Run(120, Near);
        Assert.Empty(w.Creatures.All);
        Assert.Empty(w.Told);
        w.Creatures.Settled = null;
        w.Run(60, Near);
        Assert.Equal(3, w.Creatures.All.Count);
    }

    [Fact]
    public void What_stood_in_a_beaten_camp_is_still_there_after_someone_builds_beside_it()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 0)]);
        var camp = Assert.Single(w.Creatures.Bands);
        w.Run(60, Near);
        foreach (var c in camp.Members.ToList())
            w.Creatures.Hurt(c, 5000, w.Tick);
        w.Creatures.Settled = (at, reach) => Vector2.Distance(at, Middle + new Vector2(30f, 0f)) < reach;
        w.Run(60, Far);
        Assert.False(camp.Appeared);
        w.Run(60, Near);
        Assert.True(camp.Appeared);
        Assert.Empty(camp.Members);
        // But others don't settle there again.
        w.Run(70 * SimConfig.TickRate, Far);
        w.Run(60, Near);
        Assert.False(camp.Appeared);
        // Those who come only once don't care.
        var robbers = w.Creatures.Gather(WorldCreatures.BandKind.Robbers, Middle, 0f, Rules.Of(new Crew(1)), w.Tick);
        w.Run(60, Near);
        Assert.Single(robbers.Members);
    }

    [Fact]
    public void Leaving_one_alive_does_not_bring_the_others_back_sooner()
    {
        var w = new Wild(OnlyCamps with { Camps = OnlyCamps.Camps with { ReturnMinutes = 20f } }, [new CampSite(Middle, 0f, 1)]);
        var camp = Assert.Single(w.Creatures.Bands);
        w.Run(60, Near);
        foreach (var c in camp.Members.Skip(1).ToList())
            w.Creatures.Hurt(c, 5000, w.Tick);
        // The clock may jump, as nothing happens meanwhile.
        w.Run(60, Far);
        w.Tick += 18 * 60 * SimConfig.TickRate;
        w.Run(60, Far);
        w.Run(60, Near);
        Assert.Single(camp.Members);
        w.Run(60, Far);
        w.Tick += 3 * 60 * SimConfig.TickRate;
        w.Run(60, Far);
        w.Run(60, Near);
        Assert.Equal(6, camp.Members.Count);
    }

    [Fact]
    public void Animals_neither_come_to_a_camp_nor_stay_when_it_appears()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 2)]);
        var hare = Data.Animals!.Kinds.First(k => k.Attack == null);
        var inside = w.Creatures.Add(hare, Middle + new Vector2(3f, 0f), w.Tick);
        var beside = w.Creatures.Add(hare, Middle + new Vector2(CampPlan.RadiusOf(2) + 30f, 0f), w.Tick);
        w.Run(30, Near);
        Assert.True(w.Creatures.Bands[0].Appeared);
        Assert.DoesNotContain(inside.Id, w.Creatures.All.Keys);
        Assert.Contains(beside.Id, w.Creatures.All.Keys);

        // Before anyone is near enough to see the camp itself.
        var rules = Data.Animals! with { Kinds = [.. Data.Animals.Kinds.Select(k => k.Attack == null ? k with { Lives = k.Lives.ToDictionary(l => l.Key, _ => 8f) } : k)] };
        var creatures = new WorldCreatures(w.Map, rules, (_, _) => false);
        creatures.SettleBands(RoadMap.Create(GatherTests.Land.Id, [new("A", Middle.X, Middle.Y), new("B", Middle.X + 9f, Middle.Y)], 0, [new RoadWay(0, 1, [Middle, Middle + new Vector2(9f, 0f)])], [new CampSite(Middle, 0f, 2)]), OnlyCamps);
        for (uint tick = 1; tick < 40; tick++)
            creatures.Update(tick, [Field + new Vector3(0f, 0f, 155f)], [], []);
        Assert.False(creatures.Bands[0].Appeared);
        Assert.NotEmpty(creatures.All);
        Assert.All(creatures.All.Values, c => Assert.True(Vector2.Distance(c.Home, Middle) > CampPlan.RadiusOf(2) + 10f, $"a {c.Rules.Kind} lives {Vector2.Distance(c.Home, Middle)} m from the middle"));
    }

    [Fact]
    public void Nobody_shoots_a_camp_dead_from_out_of_reach_while_the_others_watch()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 1)]);
        var camp = Assert.Single(w.Creatures.Bands);
        Vector3 At(float away) => new(Field.X, GatherTests.Land.SurfaceAt(Field.X, Field.Z + away), Field.Z + away);
        var from = At(78f);
        w.Run(60, from, prey: true);
        Assert.All(camp.Members, c => Assert.Equal(WorldCreatures.Mood.Calm, c.Mood));
        var hit = camp.Members[0];
        Assert.True(Vector2.Distance(hit.Home, new(from.X, from.Z)) > hit.Rules.Attack!.Chase);
        w.Creatures.Provoke(hit, new WorldCreatures.Person(7, from), false, w.Tick);
        Assert.All(camp.Members, c => Assert.Equal(WorldCreatures.Mood.Hunting, c.Mood));
        w.Run(18 * SimConfig.TickRate, from, prey: true);
        Assert.True(camp.Members.Min(c => Vector2.Distance(c.Trail.At(w.Tick), new(from.X, from.Z))) < 12f);
        // Much too far away for them, so they give up and are as before.
        w.Run(60 * SimConfig.TickRate, At(190f), prey: true);
        Assert.All(camp.Members, c => Assert.Equal(WorldCreatures.Mood.Calm, c.Mood));
        Assert.All(camp.Members, c => Assert.InRange(Vector2.Distance(c.Trail.At(w.Tick), Middle), 0f, CampPlan.RadiusOf(1) + 7f));
    }

    [Fact]
    public void They_stay_in_their_camp_and_come_back_to_it()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 2)]);
        var camp = Assert.Single(w.Creatures.Bands);
        w.Run(60, Near);
        var tents = camp.Solid.ToList();
        void Inside()
        {
            foreach (var c in camp.Members)
                foreach (var (form, pose) in tents)
                    Assert.True(form.DistanceOutside(pose, new Vector3(c.Trail.At(w.Tick).X, 0.3f, c.Trail.At(w.Tick).Y)) > 0.1f, $"one is inside a {form.Variant}");
        }
        for (int i = 0; i < 60; i++)
        {
            w.Run(15, Near);
            Inside();
        }
        Assert.All(camp.Members, c => Assert.InRange(Vector2.Distance(c.Trail.At(w.Tick), Middle), 0f, CampPlan.RadiusOf(2) + 7f));
        // Someone lures them out, and is gone.
        w.Run(150, Field + new Vector3(0f, 0f, 14f), prey: true);
        Assert.All(camp.Members, c => Assert.NotEqual(WorldCreatures.Mood.Calm, c.Mood));
        for (int i = 0; i < 20; i++)
        {
            w.Run(15, Field + new Vector3(0f, 0f, 30f), prey: true);
            Inside();
        }
        Assert.Contains(camp.Members, c => Vector2.Distance(c.Trail.At(w.Tick), c.Home) > 10f);
        w.Run(40 * SimConfig.TickRate, Near + new Vector3(0f, 0f, 60f));
        Assert.All(camp.Members, c => Assert.InRange(Vector2.Distance(c.Trail.At(w.Tick), Middle), 0f, CampPlan.RadiusOf(2) + 7f));
    }

    [Fact]
    public void Some_lie_in_wait_beside_the_road_and_move_on_after_a_while()
    {
        var w = new Wild(Rules with { Ambushes = Rules.Ambushes with { Count = 1, FromStart = 100f, Crews = [new Crew(2, 1)] } });
        w.Run(60, Field + new Vector3(0f, 0f, 3000f));
        var band = Assert.Single(w.Creatures.Bands);
        Assert.False(band.IsLost);
        Assert.InRange(MathF.Abs(band.At.Y - Middle.Y), 0f, 0.1f);
        var first = band.At;
        Vector3 Beside(float away) => new(band.At.X, GatherTests.Land.SurfaceAt(band.At.X, band.At.Y), band.At.Y + away);
        w.Run(60, Beside(60f), prey: true);
        Assert.Equal(3, band.Members.Count);
        Assert.All(band.Members, c => Assert.Equal((Stance.Lurks, WorldCreatures.Mood.Calm), (c.Trail.Latest.Stance, c.Mood)));
        Assert.All(band.Members, c => Assert.InRange(MathF.Abs(c.Home.Y - band.At.Y), 4f, 9f));
        // Without a warning, and all at once.
        w.Run(6, Beside(0f), prey: true);
        Assert.All(band.Members, c => Assert.Equal(WorldCreatures.Mood.Hunting, c.Mood));
        foreach (var c in band.Members.ToList())
            w.Creatures.Hurt(c, 5000, w.Tick);
        w.Run(60, Field + new Vector3(0f, 0f, 3000f));
        band.BackAt = w.Tick;
        w.Run(120, Field + new Vector3(0f, 0f, 3000f));
        Assert.False(band.Beaten);
        Assert.NotEqual(first, band.At);
    }

    // --- Fighting -------------------------------------------------------------------------------

    private static (Session S, ClientSession Ann, WorldCreatures.Band Band) Fight(Crew crew, float away, WorldCreatures.BandKind kind = WorldCreatures.BandKind.Camp, int delay = 1, params string[] gear)
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, away), data: Data, delay: delay);
        var ann = s.Join("Ann");
        foreach (string id in gear)
            ann.GiveItem(Item(id).Index, 1);
        s.Run(5);
        for (int i = 0; i < gear.Length; i++)
            if (Item(gear[i]).Worn != WornOn.None)
                ann.MoveItem(i, ann.Pack.SlotFor(Item(gear[i]).Worn), 1);
        s.Run(10);
        var band = s.Server.Creatures!.Gather(kind, Middle, 0f, Rules.Of(crew), s.Server.CurrentTick, now: true);
        s.Run(20);
        return (s, ann, band);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void One_careful_player_can_clear_a_small_camp(int delay)
    {
        int won = 0;
        var how = new List<string>();
        // With that much lag it is a matter of luck.
        for (int round = 0; round < (delay == 1 ? 5 : 8); round++)
        {
            var (s, ann, band) = Fight(Rules.Camps.Sizes[0], 26f, delay: delay, gear: ["stone_spear", "hide_vest"]);
            bool died = false;
            ann.Died += (_, _) => died = true;
            var fighter = new BeastFighter(ann);
            s.Control = _ => fighter.Decide(s.Now);
            int ticks = 0;
            for (; ticks < 30 * 180 && !died && !band.Beaten; ticks++)
                s.Run(1);
            won += band.Beaten && !died ? 1 : 0;
            how.Add($"{(band.Beaten ? "won" : "lost")} after {ticks / 30} s with {ann.Vitals?.Health:0} health, {string.Join("+", band.Members.Select(b => $"{b.Rules.Kind} {b.Health} {b.Mood}"))}");
        }
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", how));
        Assert.True(won >= (delay == 1 ? 4 : 2), string.Join("\n", how));
    }

    [Fact]
    public void A_group_with_good_things_can_clear_a_large_camp()
    {
        int won = 0;
        var how = new List<string>();
        string[] gear = ["iron_spear", "iron_cap", "iron_vest"];
        for (int round = 0; round < 3; round++)
        {
            var s = new Session(Field + new Vector3(0f, 0.05f, 34f), data: Data, delay: 2);
            var group = new[] { "Ann", "Ben", "Cat", "Dan" }.Select(name => s.Join(name)).ToList();
            foreach (var one in group)
                foreach (string id in gear)
                    one.GiveItem(Item(id).Index, 1);
            s.Run(8);
            foreach (var one in group)
                for (int i = 1; i < gear.Length; i++)
                    one.MoveItem(i, one.Pack.SlotFor(Item(gear[i]).Worn), 1);
            s.Run(10);
            var band = s.Server.Creatures!.Gather(WorldCreatures.BandKind.Camp, Middle, 0f, Rules.Of(Rules.Camps.Sizes[2]), s.Server.CurrentTick, now: true);
            var dead = new HashSet<ClientSession>();
            foreach (var one in group)
                one.Died += (_, _) => dead.Add(one);
            var fighters = group.ToDictionary(one => one, one => new BeastFighter(one));
            s.Control = one => dead.Contains(one) ? default : fighters[one].Decide(s.Now);
            int ticks = 0;
            for (; ticks < 30 * 240 && dead.Count < group.Count && !band.Beaten; ticks++)
                s.Run(1);
            won += band.Beaten ? 1 : 0;
            how.Add($"{(band.Beaten ? "won" : "lost")} after {ticks / 30} s, {dead.Count} died, {string.Join("+", band.Members.Select(b => $"{b.Rules.Kind} {b.Health}"))}");
        }
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", how));
        Assert.True(won >= 2, string.Join("\n", how));
    }

    [Fact]
    public void A_house_counts_however_high_the_land_is()
    {
        var s = new Session(Field, data: Data);
        s.Join("Ann");
        Assert.True(Field.Y > 5f);
        Assert.False(s.Server.Creatures!.Settled!(Middle, 20f));
        s.Server.AddBuilding(Field + new Vector3(10f, 0.2f, 0f), 0f, [(Data.PieceOf(Item("wood_foundation"))!, default)], "ann");
        Assert.True(s.Server.Creatures.Settled(Middle, 20f));
        Assert.False(s.Server.Creatures.Settled(Middle + new Vector2(60f, 0f), 20f));
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(2, 30)]
    public void Whoever_just_stands_there_dies(int size, int seconds)
    {
        var (s, ann, _) = Fight(Rules.Camps.Sizes[size], 12f);
        DeathCause? died = null;
        ann.Died += (cause, _) => died = cause;
        for (int i = 0; i < seconds * 30 && died == null; i++)
            s.Run(1);
        Assert.Equal(DeathCause.Bandit, died);
    }

    [Fact]
    public void Only_one_after_another_goes_in_for_a_blow()
    {
        var (s, ann, band) = Fight(new Crew(5), 10f);
        int most = 0, blows = 0;
        ann.Hurt += (_, _, _) => blows++;
        for (int i = 0; i < 400; i++)
        {
            s.Run(1);
            s.Server.Refresh(ann.LocalId);
            most = Math.Max(most, band.Members.Count(c => c.StrikeAt != 0));
        }
        Assert.Equal(1, most);
        Assert.InRange(blows, 3, 14);
    }

    [Fact]
    public void In_a_camp_they_sit_at_the_fire_and_walk_around_while_nobody_is_there()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 2)]);
        var camp = Assert.Single(w.Creatures.Bands);
        w.Run(60, Near);
        var sat = new HashSet<uint>();
        var far = camp.Members.ToDictionary(c => c.Id, _ => 0f);
        for (int i = 0; i < 90 * 30; i += 10)
        {
            w.Run(10, Near);
            foreach (var c in camp.Members)
            {
                far[c.Id] = Math.Max(far[c.Id], Vector2.Distance(c.Trail.At(w.Tick), c.Home));
                if (c.Trail.LegAt(w.Tick).Stance == Stance.Sits)
                    sat.Add(c.Id);
            }
        }
        Assert.True(sat.Count >= 2, $"only {sat.Count} sat down");
        Assert.True(far.Values.Count(f => f > 3f) >= camp.Members.Count / 2, string.Join(" ", far.Values));
        Assert.DoesNotContain(camp.Members, c => c.Rules.Kind == CreatureKind.Chief && sat.Contains(c.Id));
        // All of them get up once someone comes.
        w.Run(150, Field + new Vector3(0f, 0f, 10f), prey: true);
        Assert.All(camp.Members, c => Assert.NotEqual(Stance.Sits, c.Trail.LegAt(w.Tick).Stance));
    }

    [Fact]
    public void They_look_for_someone_who_hides_and_then_go_home()
    {
        bool hidden = false;
        var creatures = new WorldCreatures(new(GatherTests.Land), Data.Animals! with { Kinds = [] }, (_, _) => false) { Shields = (_, _) => hidden };
        var band = creatures.Gather(WorldCreatures.BandKind.Camp, Middle, 0f, Rules.Of(new Crew(3)), 1, now: true);
        uint tick = 1;
        var at = Field + new Vector3(0f, 0f, 14f);
        void Run(int ticks, Vector3 who)
        {
            for (int i = 0; i < ticks; i++)
                creatures.Update(++tick, [who], [], [new(7, who)]);
        }
        Run(120, at);
        Assert.All(band.Members, c => Assert.Equal(WorldCreatures.Mood.Hunting, c.Mood));
        // Around a corner, and gone
        hidden = true;
        var gone = at + new Vector3(30f, 0f, 0f);
        Run(120, gone);
        Assert.All(band.Members, c => Assert.True(Vector2.Distance(c.Trail.At(tick), new(at.X, at.Z)) < 18f, $"one is at {c.Trail.At(tick)} {c.Mood} {c.Trail.Latest} now {tick} reached {c.Reached} angry {c.Angry} health {c.Health} strike {c.NextStrike}"));
        Run(15 * SimConfig.TickRate, gone);
        Assert.All(band.Members, c => Assert.Equal(WorldCreatures.Mood.Calm, c.Mood));
    }

    [Fact]
    public void Archers_hit_whoever_stands_still_and_miss_whoever_moves()
    {
        foreach (bool moves in new[] { false, true })
        {
            var (s, ann, band) = Fight(new Crew(0, 1), 17f);
            int hits = 0, arrows = 0, t = 0;
            uint last = 0;
            ann.Hurt += (cause, _, _) => hits += cause == DeathCause.Bandit ? 1 : 0;
            if (moves)
                // Not to the other side, where nobody may be hurt.
                s.Control = _ => (t++ / 60 % 2 == 0 ? -1f : 1f, 0f, 0f, Buttons.None);
            for (int i = 0; i < 30 * 30; i++)
            {
                s.Run(1);
                s.Server.Refresh(ann.LocalId);
                foreach (var arrow in ann.Arrows.Where(a => a.Id > last).ToList())
                    (last, arrows) = (arrow.Id, arrows + 1);
            }
            Assert.True(arrows is >= 6 and <= 20, $"{arrows} arrows, {hits} hits, {band.Members[0].Mood} {band.Members[0].Trail.Latest} {band.Members[0].Prey} at {s.Server.CurrentTick} next {band.Members[0].NextStrike} me {ann.Predicted.Position} {moves}");
            Assert.InRange(hits, moves ? 0 : arrows * 0.7f, moves ? arrows * 0.5f : arrows);
            // It keeps its distance.
            Assert.InRange(Vector2.Distance(band.Members[0].Trail.At(s.Server.CurrentTick), new(ann.Predicted.Position.X, ann.Predicted.Position.Z)), 8f, 32f);
        }
    }

    [Fact]
    public void A_wall_stops_their_arrows_and_they_walk_around_it()
    {
        var (s, ann, band) = Fight(new Crew(0, 1), 22f);
        float wall = Field.Z + 15f;
        s.Wall = (a, b) => a.Z < wall != b.Z < wall && MathF.Abs((a.X + b.X) / 2f - Field.X) < 8f;
        s.Run(1);
        int arrows = s.Server.ArrowsInTheAir;
        for (int i = 0; i < 90; i++)
        {
            s.Run(1);
            arrows += s.Server.ArrowsInTheAir;
        }
        var archer = band.Members[0];
        Assert.False(archer.Trail.Latest.Stance == Stance.Readies && MathF.Abs(archer.Trail.Latest.From.X - Field.X) < 4f, "it shoots at a wall");
    }

    [Fact]
    public void An_archer_does_not_shoot_at_a_hill_or_a_tree()
    {
        var (s, _, band) = Fight(new Crew(0, 1), 15f);
        int asked = 0, calm = 0;
        // Everything but walls, which it would see anyway.
        s.Server.Creatures!.Shields = (_, _) => ++asked > 0;
        s.Run(60);
        for (int i = 0; i < 30 * 30; i++)
        {
            s.Run(1);
            Assert.Equal(0, s.Server.ArrowsInTheAir);
            calm += band.Members[0].Mood == WorldCreatures.Mood.Calm ? 1 : 0;
        }
        Assert.True(asked > 0);
        // It gives up for a while, although it still hears someone there.
        Assert.True(calm > 5 * SimConfig.TickRate, $"calm for {calm} ticks");
    }

    [Fact]
    public void Archers_shoot_over_the_stakes_around_their_camp_but_not_through_a_high_wall()
    {
        foreach (float high in new[] { 1.5f, 6f })
        {
            var (s, _, _) = Fight(new Crew(1), 60f);
            float across = Field.Z + 6f;
            s.SolidWalls = true;
            s.Wall = (a, b) => a.Z < across != b.Z < across && Vector3.Lerp(a, b, (across - a.Z) / (b.Z - a.Z)).Y - Field.Y < high;
            Vector3 from = Field + new Vector3(0f, 1.6f, 0f), to = Field + new Vector3(0f, 1.6f, 24f);
            Assert.Equal(high > 2f, s.Server.Creatures!.Shields!(from, to));
        }
    }

    [Fact]
    public void They_do_not_stay_angry_about_a_shot_from_where_they_cannot_get()
    {
        var w = new Wild(OnlyCamps, [new CampSite(Middle, 0f, 1)]);
        var camp = Assert.Single(w.Creatures.Bands);
        Vector3 At(float away) => new(Field.X, GatherTests.Land.SurfaceAt(Field.X, Field.Z + away), Field.Z + away);
        w.Run(60, At(78f));
        w.Creatures.Provoke(camp.Members[0], new WorldCreatures.Person(7, At(78f) + new Vector3(0f, 9f, 0f)), false, w.Tick);
        Assert.All(camp.Members, c => Assert.False(c.Enraged));
    }

    [Fact]
    public void Whoever_wakes_up_where_something_stands_now_stays_in_the_same_house()
    {
        var s = new Session(Field + new Vector3(0f, 0.6f, 0f), data: Data);
        var wood = Data.PieceOf(Item("wood_foundation"))!;
        s.Server.AddBuilding(Field + new Vector3(0f, 0.4f, 0f), 0f, [(wood, default), (wood, new Place(1, 0, 0))], "ann");
        var ann = s.Join("Ann");
        s.Run(320);
        var slept = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(5);
        s.Objects.AddProp(new ObjectPose(slept, Quaternion.Identity), new ObjectForm(ObjectKind.Bench));
        Assert.True(s.Objects.Blocks(slept));
        ann = s.Join("Ann");
        var woke = s.Server.StateOf(ann.LocalId)!.Value.Position;
        Assert.False(s.Objects.Blocks(woke));
        Assert.InRange(Vector3.Distance(woke, slept), 0.4f, 3f);
        Assert.True(woke.Y > slept.Y - 0.6f, $"from {slept} to {woke}");
    }

    [Fact]
    public void Their_arrows_break()
    {
        var (s, ann, _) = Fight(new Crew(0, 1), 17f);
        int t = 0, arrows = 0;
        s.Control = _ => (t++ / 60 % 2 == 0 ? -1f : 1f, 0f, 0f, Buttons.None);
        for (int i = 0; i < 40 * 30; i++)
        {
            s.Run(1);
            s.Server.Refresh(ann.LocalId);
            arrows = Math.Max(arrows, ann.Arrows.Count == 0 ? 0 : (int)ann.Arrows.Max(a => a.Id));
        }
        Assert.True(arrows > 6);
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop);
    }

    [Fact]
    public void No_tent_is_put_on_someone_who_sleeps_there_and_nobody_wakes_up_in_one()
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 400f), data: Data);
        var ann = s.Join("Ann");
        // The one furthest from the safe area, where nobody's body stays behind.
        var tent = CampPlan.Of(1, 0f).Where(t => t.Form is { Kind: ObjectKind.Camp } f && f.Variant != (byte)CampThing.Stakes).MinBy(t => t.At.X);
        var there = Middle + tent.At;
        var place = new Vector3(there.X, GatherTests.Land.SurfaceAt(there.X, there.Y) + 0.02f, there.Y);
        bool TentThere() => s.Objects.Ids.Any(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Camp && Vector3.Distance(s.Objects.PoseOf(id)!.Value.Position, place) < 0.5f);
        s.Server.MoveTo(ann.LocalId, place);
        // Nobody remembers people who were here only for a moment.
        s.Run(320);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(5);
        var band = s.Server.Creatures!.Gather(WorldCreatures.BandKind.Camp, Middle, 0f, Rules.Of(new Crew(1)), s.Server.CurrentTick, size: 1, now: true);
        Assert.NotEmpty(s.Objects.Ids);
        Assert.False(TentThere());
        foreach (var c in band.Members.ToList())
            s.Server.Creatures.Hurt(c, 5000, s.Server.CurrentTick);
        s.Server.Creatures.Dismiss(band, s.Server.CurrentTick);

        // Even if something was put there after all.
        uint put = s.Objects.AddProp(new ObjectPose(place, Quaternion.Identity), tent.Form);
        Assert.True(s.Objects.Blocks(place));
        ann = s.Join("Ann");
        s.Run(10);
        Assert.False(s.Objects.Blocks(ann.Predicted.Position));
        Assert.InRange(Vector3.Distance(ann.Predicted.Position, place), 0.5f, 7f);
    }

    // --- The chest ------------------------------------------------------------------------------

    private static uint Chest(Session s) => s.Objects.Ids.Single(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache);

    [Fact]
    public void The_chest_opens_once_all_who_guard_it_are_dead()
    {
        var (s, ann, band) = Fight(new Crew(1), 40f, WorldCreatures.BandKind.Robbers);
        uint chest = Chest(s);
        Assert.True(s.Objects.IsGuarded(chest));
        Assert.Equal(CacheState.Guarded, ann.Objects[chest].State);
        var at = s.Objects.PoseOf(chest)!.Value.Position;
        band.Members[0].Home = Middle + new Vector2(30f, 0f);
        s.Server.MoveTo(ann.LocalId, at + new Vector3(0f, 0.05f, -1.2f));
        s.Run(5);
        ann.PickUp(chest);
        s.Run(5);
        Assert.True(ann.Pack.Empty);
        s.Server.Creatures!.Hurt(band.Members[0], 5000, s.Server.CurrentTick);
        s.Run(5);
        chest = Chest(s);
        Assert.Equal(CacheState.Full, ann.Objects[chest].State);
        ann.PickUp(chest);
        s.Run(ChestShow.Takes(4) + 20);
        Assert.Contains(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop);
        Assert.Equal(CacheState.Empty, ann.Objects[Chest(s)].State);
        // Nor can anyone take it along when they leave and come back.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 400f));
        s.Run(60);
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.IsProp(id));
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        s.Run(60);
        Assert.Equal(CacheState.Empty, ann.Objects[Chest(s)].State);
    }

    [Fact]
    public void Nothing_of_a_camp_is_saved()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-camp").FullName;
        try
        {
            using (var store = new Cloudwall.Storage.SqliteWorldStore(Path.Combine(folder, "w.db")))
            {
                var s = new Session(Field + new Vector3(0f, 0.05f, 40f), store, Data);
                var ann = s.Join("Ann");
                ann.GiveItem(Item("stone_hammer").Index, 1);
                var band = s.Server.Creatures!.Gather(WorldCreatures.BandKind.Camp, Middle, 0f, Rules.Of(new Crew(1)), s.Server.CurrentTick, now: true);
                s.Run(40);
                Assert.True(s.Objects.Count > 10);
                uint fire = s.Objects.Ids.Single(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Campfire);
                Assert.True(s.Objects.BurnsFor(fire) > 60);
                Assert.True(ann.Objects[fire].Belongs);
                Assert.InRange(ann.Objects[fire].SecondsLeft(s.Server.CurrentTick), 60f, 100000f);
                s.Server.Creatures.Hurt(band.Members[0], 5000, s.Server.CurrentTick);
                s.Server.MoveTo(ann.LocalId, s.Objects.PoseOf(fire)!.Value.Position + new Vector3(0f, 0.05f, 1.2f));
                s.Run(5);
                ann.TakeBench(fire);
                s.Run(5);
                Assert.Contains(fire, s.Objects.Ids);
                s.Server.SaveNow();
            }
            using (var store = new Cloudwall.Storage.SqliteWorldStore(Path.Combine(folder, "w.db")))
                Assert.Equal(0, new Session(Field, store, Data).Objects.Count);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // --- What goes on ---------------------------------------------------------------------------

    private static (Session S, ClientSession Ann, ClientSession Ben, List<(string Who, HappeningEnd End)> Ends) Hear(HappeningKind kind, GameData? data = null)
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 40f), data: data ?? Data);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var ends = new List<(string, HappeningEnd)>();
        ann.HappeningEnded += (_, end) => ends.Add(("Ann", end));
        ben.HappeningEnded += (_, end) => ends.Add(("Ben", end));
        s.Server.Begin(kind, Middle);
        s.Run(35);
        var heard = Assert.Single(ann.Happenings);
        Assert.Equal((Middle, heard), (heard.At, Assert.Single(ben.Happenings)));
        return (s, ann, ben, ends);
    }

    [Fact]
    public void A_star_falls_and_the_first_to_open_it_has_it()
    {
        var (s, ann, ben, ends) = Hear(HappeningKind.Star, LivingTests.With(("fallSeconds", "3")));
        Assert.DoesNotContain(s.Objects.Ids, s.Objects.IsProp);
        s.Run(100);
        uint chest = Chest(s);
        foreach (var c in new[] { ann, ben })
            s.Server.MoveTo(c.LocalId, Field + new Vector3(c == ann ? 1.3f : -1.3f, 0.05f, 0f));
        s.Run(5);
        ben.PickUp(chest);
        ann.PickUp(chest);
        s.Run(5);
        Assert.Equal([("Ann", HappeningEnd.TakenByOthers), ("Ben", HappeningEnd.Won)], ends.Order());
        Assert.Empty(ann.Happenings);
        Assert.Empty(s.Server.Happenings);
        // The empty chest is gone once nobody sees it.
        foreach (var c in s.Clients)
            s.Server.MoveTo(c.LocalId, Field + new Vector3(0f, 0.05f, 300f));
        s.Run(60);
        Assert.DoesNotContain(s.Objects.Ids, s.Objects.IsProp);
    }

    [Fact]
    public void Whoever_kills_a_great_beast_has_won()
    {
        var (s, ann, _, ends) = Hear(HappeningKind.Beast);
        var beast = Assert.Single(s.Server.Creatures!.Bands).Members.Single();
        Assert.Equal((beast.Rules.Kind, Rules.Events.BeastStrength), (ann.Happenings[0].Animal, beast.Strength));
        Assert.Equal(beast.Strength, ann.Creatures[beast.Id].Strength);
        ann.GiveItem(Item("iron_sword").Index, 1);
        beast.Health = 1;
        for (int i = 0; i < 900 && ends.Count == 0; i++)
        {
            var at = beast.Trail.At(s.Server.CurrentTick);
            if (i % 20 == 0)
                s.Server.MoveTo(ann.LocalId, new Vector3(at.X, GatherTests.Land.SurfaceAt(at.X, at.Y) + 0.05f, at.Y + 1.6f));
            s.Run(1, ann, new Vector3(at.X, 0f, at.Y));
        }
        Assert.Equal([("Ann", HappeningEnd.Won), ("Ben", HappeningEnd.TakenByOthers)], ends.Order());
        s.Run(30);
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id) is { Count: >= 2 });
    }

    [Fact]
    public void Robbers_have_to_be_beaten_first_and_leave_if_nobody_comes()
    {
        var (s, ann, ben, ends) = Hear(HappeningKind.Robbers);
        var band = Assert.Single(s.Server.Creatures!.Bands);
        foreach (var c in band.Members.ToList())
            s.Server.Creatures.Hurt(c, 5000, s.Server.CurrentTick);
        Assert.Empty(ends);
        s.Server.MoveTo(ann.LocalId, s.Objects.PoseOf(Chest(s))!.Value.Position + new Vector3(0f, 0.05f, 1.2f));
        s.Run(5);
        ann.PickUp(Chest(s));
        s.Run(5);
        Assert.Contains(("Ann", HappeningEnd.Won), ends);

        (s, ann, ben, ends) = Hear(HappeningKind.Robbers, LivingTests.With(("lastsMinutes", "0.1")));
        s.Run(200);
        Assert.Equal([("Ann", HappeningEnd.TooLate), ("Ben", HappeningEnd.TooLate)], ends.Order());
        // They go once nobody looks.
        Assert.NotEmpty(s.Server.Creatures!.Bands);
        foreach (var c in s.Clients)
            s.Server.MoveTo(c.LocalId, Field + new Vector3(0f, 0.05f, 400f));
        s.Run(90);
        Assert.Empty(s.Server.Creatures.Bands);
        Assert.DoesNotContain(s.Server.Creatures.All.Values, c => c.Band != null);
        Assert.Equal(0, s.Objects.Count);
    }

    [Fact]
    public void Only_those_in_hearing_distance_hear_of_it_and_newcomers_too()
    {
        var (s, ann, _, _) = Hear(HappeningKind.Star, LivingTests.With(("heard", "800")));
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 900f));
        s.Run(60);
        // Whoever knows still knows.
        Assert.Single(ann.Happenings);
        Assert.Single(s.Join("Cleo").Happenings);
        s.Run(60);
        Assert.Single(s.Clients[^1].Happenings);
    }

    [Fact]
    public void Something_goes_on_now_and_then_in_suitable_places()
    {
        var land = MainlandTests.Land;
        var roads = RoadMap.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mainland.cwroads")));
        var s = new Session(new Vector3(100f, land.SurfaceAt(100f, 100f) + 0.05f, 100f), data: LivingTests.With(("everyMinutes", "0.02"), ("lastsMinutes", "0.05"), ("fallSeconds", "0")), land: land, roads: roads, tame: false);
        var ann = s.Join("Ann");
        var seen = new Dictionary<uint, Happening>();
        ann.HappeningBegan += h => seen[h.Id] = h;
        for (int i = 0; i < 80 && seen.Values.Select(h => h.Kind).Distinct().Count() < 3 || seen.Count < 6; i++)
        {
            Assert.True(i < 400, $"only {seen.Count}");
            s.Run(30);
            s.Server.Refresh(ann.LocalId);
        }
        foreach (var h in seen.Values)
        {
            Assert.True(land.SurfaceAt(h.At.X, h.At.Y) is var height && float.IsFinite(height) && !(land.WaterAt(h.At.X, h.At.Y, out _) > height));
            Assert.All(land.Starts, start => Assert.True(Vector2.Distance(new(start.X, start.Z), h.At) > 200f));
            Assert.All(roads.Camps, camp => Assert.True(Vector2.Distance(camp.At, h.At) >= 100f));
        }
        Assert.True(ann.Joined);
    }
}
