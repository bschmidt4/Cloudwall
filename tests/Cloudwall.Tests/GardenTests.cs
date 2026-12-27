using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Fishing and farming.</summary>
public sealed class GardenTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly FarmRules Farm = Data.Farming!;
    private static readonly LandMap Land = GatherTests.Land;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-garden").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ushort Item(string id) => Data.Find(id)!.Index;
    private static int Count(ClientSession c, string item) => c.Pack.CountOf(Item(item));
    private static int Slot(ClientSession c, string item) => c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(item));

    private static void Give(LivingTests.World w, ClientSession c, string item, int count = 1)
    {
        c.GiveItem(Item(item), count);
        w.Run(4);
    }

    /// <summary>The corner of 5 by 5 square meters of good soil, where people may build.</summary>
    private static readonly (int X, int Z) Bed = FindBed();

    private static (int X, int Z) FindBed()
    {
        var map = new TerrainMap(Land);
        var start = Land.Starts[0];
        var crops = new CropMap();
        for (int ring = 80; ring < 400; ring += 5)
            for (int i = 0; i < 24; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 24f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 24f));
                if (Land.Starts.All(s => new Vector2(s.X - x, s.Z - z).Length() > 75f)
                    && Enumerable.Range(0, 25).All(n => crops.Check(map, Farm.Of(Data.Find("root"))!, x + n % 5, z + n / 5) == BuildProblem.None))
                    return (x, z);
            }
        throw new InvalidOperationException("There is no garden.");
    }

    private static readonly Vector3 Beside = new(Bed.X + 2.5f, Land.SurfaceAt(Bed.X + 2.5f, Bed.Z + 2.5f), Bed.Z + 2.5f);

    /// <summary>A world with a clock that only moves when told.</summary>
    private static LivingTests.World Garden(out Func<long, long> pass, IWorldStore? store = null, GameData? data = null, Vector3? spawn = null, long start = 1_000_000)
    {
        var w = new LivingTests.World(spawn ?? Beside, data ?? Data, store);
        long now = start;
        w.Server.Clock = () => now;
        pass = seconds => now += seconds;
        return w;
    }

    private static List<BuildProblem> Refusals(ClientSession c)
    {
        var all = new List<BuildProblem>();
        c.BuildRefused += all.Add;
        return all;
    }

    // --- Farming --------------------------------------------------------------------------------

    [Fact]
    public void One_root_becomes_three_after_two_hours()
    {
        var w = Garden(out var pass);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "root", 2);
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(1, Count(ann, "root"));
        foreach (var c in new[] { ann, bob })
            Assert.InRange(Assert.Single(c.Crops!.All).Value.Growth(w.Now, Farm), 0f, 0.01f);
        // Not ripe yet
        pass(119 * 60);
        ann.Harvest(Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(1, Count(ann, "root"));
        pass(60);
        ann.Harvest(Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(4, Count(ann, "root"));
        Assert.Empty(w.Server.Crops!.All);
        Assert.Empty(ann.Crops!.All);
        Assert.Empty(bob.Crops!.All);
    }

    [Fact]
    public void A_garden_feeds_its_owner()
    {
        // Someone who plants 12 roots every two hours, keeps 12 of what comes up, and cooks the rest without any skill.
        var root = Farm.Of(Data.Find("root"))!;
        float left = 12 * root.Gives - 12, cooked = left * Data.Items[root.Item.Index].Food * CookTests.Cook(new Cloudwall.Server.Kitchen(1, Data.Cooking!), Data.Find("pan")!.Vessel!, "root").Meal.Food / root.Item.Food;
        Assert.InRange(cooked, 100f * Farm.GrowMinutes / Data.Living!.FoodMinutes, 1000f);
    }

    [Fact]
    public void Pulling_one_up_early_only_gives_back_what_was_planted()
    {
        var w = Garden(out var pass);
        var ann = w.Join("Ann");
        Give(w, ann, "berries");
        ann.Plant(Slot(ann, "berries"), Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(0, Count(ann, "berries"));
        pass(3600);
        ann.Harvest(Bed.X, Bed.Z, early: true);
        w.Run(4);
        Assert.Equal(1, Count(ann, "berries"));
        Assert.Empty(w.Server.Crops!.All);
    }

    [Fact]
    public void Crops_only_grow_where_they_should()
    {
        var w = Garden(out _);
        var ann = w.Join("Ann");
        var refused = Refusals(ann);
        Give(w, ann, "root", 10);
        Give(w, ann, "mushroom", 3);
        Give(w, ann, "stone", 3);
        void Try(string item, int x, int z, params BuildProblem[] expected)
        {
            refused.Clear();
            int had = Count(ann, item), grew = w.Server.Crops!.All.Count;
            ann.Plant(Slot(ann, item), x, z);
            // Longer than the pause between refusals
            w.Run(70);
            Assert.Equal(expected, refused);
            Assert.Equal((had, grew), (Count(ann, item), w.Server.Crops.All.Count));
        }
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(70);
        Try("root", Bed.X, Bed.Z, BuildProblem.Taken);
        Try("mushroom", Bed.X + 1, Bed.Z, BuildProblem.Soil);
        // Not a plant, and too far away
        Try("stone", Bed.X + 1, Bed.Z);
        Try("root", Bed.X + 40, Bed.Z);
        // Where new players arrive
        var start = Land.Starts[0];
        ann.Teleport(start.X, start.Z);
        w.Run(10);
        Try("root", (int)start.X, (int)start.Z, BuildProblem.NearStart);
        // In a lake
        var map = new TerrainMap(Land);
        var lake = Land.Places.First(p => p.Name == "Lake 1");
        Assert.NotEqual(BuildProblem.None, new CropMap().Check(map, Farm.Of(Data.Find("root"))!, (int)lake.X, (int)lake.Z));
        // Beside a trunk
        var tree = Enumerable.Range(0, 400).SelectMany(i => map.Flora.InTile((i % 20 - 10, i / 20 - 10))).First(p => Land.BiomeAt((int)p.Position.X, (int)p.Position.Z) == Biome.Meadow);
        Assert.Equal(BuildProblem.Blocked, new CropMap().Check(map, Farm.Of(Data.Find("root"))!, (int)MathF.Floor(tree.Position.X), (int)MathF.Floor(tree.Position.Z)));
    }

    [Fact]
    public void Nobody_reaches_through_a_wall_or_while_carrying_something()
    {
        var w = Garden(out _);
        var ann = w.Join("Ann");
        Give(w, ann, "root", 5);
        w.Ground.Wall = (_, _) => true;
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(8);
        Assert.Empty(w.Server.Crops!.All);
        w.Ground.Wall = null;
        Give(w, ann, "log");
        Assert.NotNull(ann.Shoulder);
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(8);
        Assert.Empty(w.Server.Crops.All);
        ann.PutDown();
        w.Run(8);
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(8);
        Assert.Single(w.Server.Crops.All);
    }

    private static void Wall(LivingTests.World w, string owner) =>
        w.Server.AddBuilding(Beside + new Vector3(8f, 1f, 0f), 0f, [(Data.PieceOf(Data.Find("wood_foundation"))!, new Place(0, 0, 0))], owner);

    [Fact]
    public void Beside_a_base_only_its_people_garden_and_harvest()
    {
        var w = Garden(out var pass);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        var refused = Refusals(bob);
        Give(w, ann, "root", 2);
        Give(w, bob, "root", 2);
        ann.Plant(Slot(ann, "root"), Bed.X + 4, Bed.Z + 2);
        w.Run(4);
        Wall(w, "ann");
        pass(3 * 3600);
        bob.Harvest(Bed.X + 4, Bed.Z + 2);
        bob.Harvest(Bed.X + 4, Bed.Z + 2, early: true);
        bob.Plant(Slot(bob, "root"), Bed.X + 4, Bed.Z + 1);
        w.Run(8);
        Assert.Equal([BuildProblem.Private, BuildProblem.Private, BuildProblem.Claimed], refused);
        Assert.Equal(2, Count(bob, "root"));
        ann.Harvest(Bed.X + 4, Bed.Z + 2);
        w.Run(8);
        Assert.Equal(4, Count(ann, "root"));
    }

    [Fact]
    public void Anyone_may_harvest_what_stands_in_the_open_but_only_one_gets_it()
    {
        var w = Garden(out var pass);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "root");
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(4);
        pass(3 * 3600);
        bob.Harvest(Bed.X, Bed.Z);
        ann.Harvest(Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(3, Count(ann, "root") + Count(bob, "root"));
    }

    [Fact]
    public void A_full_pack_leaves_the_crop_in_the_ground()
    {
        var w = Garden(out var pass);
        var ann = w.Join("Ann");
        Give(w, ann, "root");
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(4);
        for (int i = 0; i < Data.Pack.Slots; i++)
            Give(w, ann, "stone_hammer");
        pass(3 * 3600);
        ann.Harvest(Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(0, Count(ann, "root"));
        Assert.Single(w.Server.Crops!.All);
    }

    [Fact]
    public void Ripe_crops_wait_three_days_and_then_wither()
    {
        var w = Garden(out var pass);
        var ann = w.Join("Ann");
        Give(w, ann, "root");
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(4);
        pass(74 * 3600);
        w.Run(310);
        Assert.Single(ann.Crops!.All);
        pass(10);
        w.Run(310);
        Assert.Empty(ann.Crops.All);
        Assert.Empty(w.Server.Crops!.All);
    }

    [Fact]
    public void One_person_can_only_look_after_so_many()
    {
        var w = Garden(out _, data: LivingTests.With(("mostEach", "3")));
        var ann = w.Join("Ann");
        var refused = Refusals(ann);
        Give(w, ann, "root", 10);
        for (int i = 0; i < 5; i++)
        {
            ann.Plant(Slot(ann, "root"), Bed.X + i, Bed.Z);
            w.Run(8);
        }
        Assert.Equal(3, w.Server.Crops!.All.Count);
        Assert.Equal(BuildProblem.TooManyCrops, refused[0]);
        // Room for another one
        ann.Harvest(Bed.X, Bed.Z, early: true);
        w.Run(4);
        ann.Plant(Slot(ann, "root"), Bed.X + 4, Bed.Z);
        w.Run(8);
        Assert.True(w.Server.Crops.All.ContainsKey((Bed.X + 4, Bed.Z)));
    }

    [Fact]
    public void A_clock_that_is_wrong_for_a_while_costs_no_crops()
    {
        var w = Garden(out var pass);
        var ann = w.Join("Ann");
        Give(w, ann, "root");
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(4);
        pass(-900_000);
        w.Run(310);
        Assert.Single(w.Server.Crops!.All);
        pass(900_000 + 7200);
        w.Run(310);
        ann.Harvest(Bed.X, Bed.Z);
        w.Run(4);
        Assert.Equal(3, Count(ann, "root"));
    }

    [Fact]
    public void Gardens_grow_on_while_the_server_is_off()
    {
        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var w = Garden(out _, store);
            var ann = w.Join("Ann");
            Give(w, ann, "root", 3);
            for (int i = 0; i < 3; i++)
            {
                ann.Plant(Slot(ann, "root"), Bed.X + i, Bed.Z);
                w.Run(8);
            }
            w.Server.SaveNow();
            // A place where nothing is planted any more must not come back either.
            ann.Harvest(Bed.X + 2, Bed.Z, early: true);
            w.Run(4);
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = Garden(out _, store, start: 1_000_000 + 7300);
            var ann = w.Join("Ann");
            Assert.Equal(2, ann.Crops!.All.Count);
            Assert.All(ann.Crops.All.Values, c => Assert.Equal(1f, c.Growth(w.Now, Farm)));
            ann.Harvest(Bed.X, Bed.Z);
            w.Run(4);
            Assert.Equal(1 + 3, Count(ann, "root"));
        }
    }

    [Fact]
    public void Whoever_comes_back_sees_what_grows_now()
    {
        var w = Garden(out var pass);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "root", 2);
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(8);
        ann.Plant(Slot(ann, "root"), Bed.X + 1, Bed.Z);
        w.Run(8);
        Assert.Equal(2, bob.Crops!.All.Count);
        var away = Land.Places.MaxBy(p => Vector2.Distance(new(p.X, p.Z), new(Bed.X, Bed.Z)));
        bob.Teleport(away.X, away.Z);
        w.Run(20);
        Assert.Empty(bob.Crops.All);
        ann.Harvest(Bed.X, Bed.Z, early: true);
        w.Run(8);
        pass(3600);
        bob.Teleport(Beside.X, Beside.Z);
        w.Run(20);
        Assert.Equal((Bed.X + 1, Bed.Z), Assert.Single(bob.Crops.All).Key);
        Assert.InRange(bob.Crops.All.Values.Single().Growth(w.Now, Farm), 0.49f, 0.52f);
    }

    [Fact]
    public void Building_over_a_garden_clears_it_away()
    {
        var w = Garden(out _);
        var ann = w.Join("Ann");
        Give(w, ann, "root", 2);
        ann.Plant(Slot(ann, "root"), Bed.X, Bed.Z);
        w.Run(8);
        ann.Plant(Slot(ann, "root"), Bed.X + 4, Bed.Z + 4);
        w.Run(8);
        w.Server.AddBuilding(new Vector3(Bed.X - 1f, Beside.Y + 1f, Bed.Z - 1f), 0f, [(Data.PieceOf(Data.Find("wood_foundation"))!, new Place(0, 0, 0))], "ann");
        w.Run(8);
        Assert.Equal((Bed.X + 4, Bed.Z + 4), Assert.Single(ann.Crops!.All).Key);
    }

    // --- Fishing --------------------------------------------------------------------------------

    private static readonly GameData Quick = LivingTests.With(("shortestWait", "1"), ("longestWait", "2"));

    /// <summary>Water that can be reached from the shore.</summary>
    private static Vector2 Pool()
    {
        var shore = LivingTests.Shore();
        return new Vector2(shore.X - 6f, shore.Z);
    }

    private static (LivingTests.World World, ClientSession Ann, ClientSession Bob) Shore(GameData? data = null)
    {
        var w = Garden(out _, data: data ?? Quick, spawn: LivingTests.Shore());
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "fishing_rod");
        return (w, ann, bob);
    }

    private static bool WaitFor(LivingTests.World w, Func<bool> done, int ticks = 300)
    {
        while (!done() && ticks-- > 0)
            w.Run(1);
        return done();
    }

    [Fact]
    public void Someone_quick_enough_catches_a_fish()
    {
        var (w, ann, bob) = Shore();
        var caught = new List<string>();
        ann.Caught += kind => caught.Add(kind.Id);
        for (int i = 0; i < 5; i++)
        {
            ann.Cast(Pool().X, Pool().Y);
            w.Run(3);
            Assert.Equal(LineState.Waiting, ann.Line.State);
            Assert.Equal(ann.Line, bob.Entities[ann.LocalId].Line);
            Assert.True(WaitFor(w, () => ann.Line.State == LineState.Bite));
            Assert.Equal(LineState.Bite, bob.Entities[ann.LocalId].Line.State);
            w.Run(20);
            ann.Reel();
            w.Run(16);
            Assert.Equal(LineState.None, ann.Line.State);
        }
        Assert.Equal(5, caught.Count);
        Assert.All(caught, id => Assert.Contains(id, new[] { "carp", "branch", "moonfin" }));
        Assert.Equal(5, Count(ann, "carp") + Count(ann, "branch") + Count(ann, "moonfin"));
        Assert.Equal(5, ann.Pack.Slots[Slot(ann, "fishing_rod")].Wear);
    }

    [Fact]
    public void Too_early_or_too_late_catches_nothing()
    {
        var (w, ann, _) = Shore();
        ann.Caught += _ => Assert.Fail("caught something");
        ann.Cast(Pool().X, Pool().Y);
        w.Run(3);
        ann.Reel();
        w.Run(20);
        Assert.Equal(LineState.None, ann.Line.State);
        ann.Cast(Pool().X, Pool().Y);
        Assert.True(WaitFor(w, () => ann.Line.State == LineState.Bite));
        // It gets away, and the line stays in for the next one.
        Assert.True(WaitFor(w, () => ann.Line.State == LineState.Waiting, 60));
        ann.Reel();
        w.Run(4);
        Assert.Equal(0, ann.Pack.Slots[Slot(ann, "fishing_rod")].Wear);
    }

    [Fact]
    public void A_line_needs_a_rod_and_water_within_reach()
    {
        var (w, ann, _) = Shore();
        void Fails(float x, float z)
        {
            ann.Cast(x, z);
            w.Run(20);
            Assert.Equal(LineState.None, ann.Line.State);
        }
        var shore = LivingTests.Shore();
        Fails(shore.X + 3f, shore.Z);
        Fails(shore.X - 20f, shore.Z);
        Fails(float.MaxValue, shore.Z);
        ann.Hold(1);
        w.Run(4);
        Fails(Pool().X, Pool().Y);
        ann.Hold(0);
        w.Ground.Wall = (_, _) => true;
        Fails(Pool().X, Pool().Y);
        w.Ground.Wall = null;
        ann.Cast(Pool().X, Pool().Y);
        w.Run(4);
        Assert.Equal(LineState.Waiting, ann.Line.State);
    }

    [Fact]
    public void Walking_away_attacking_or_putting_the_rod_away_ends_it()
    {
        var (w, ann, bob) = Shore(LivingTests.With(("shortestWait", "60"), ("longestWait", "60")));
        foreach (var end in new Action[]
        {
            () => ann.Hold(2),
            () => w.Play = c => c == ann ? (0, 0, 0, Buttons.Attack) : default,
            () => w.Play = c => c == ann ? (1, 0, 0, Buttons.None) : default,
        })
        {
            ann.Hold(0);
            w.Run(20);
            ann.Cast(ann.Confirmed.Position.X - 6f, ann.Confirmed.Position.Z);
            w.Run(4);
            Assert.Equal(LineState.Waiting, ann.Line.State);
            end();
            w.Run(30);
            Assert.Equal(LineState.None, ann.Line.State);
            Assert.Equal(LineState.None, bob.Entities[ann.LocalId].Line.State);
            w.Play = null;
        }
    }

    [Fact]
    public void A_rod_put_away_at_the_last_moment_catches_nothing()
    {
        var (w, ann, _) = Shore();
        ann.Caught += _ => Assert.Fail("caught something");
        ann.Cast(Pool().X, Pool().Y);
        Assert.True(WaitFor(w, () => ann.Line.State == LineState.Bite));
        ann.Hold(2);
        ann.Reel();
        ann.Hold(0);
        w.Run(20);
        Assert.Equal(LineState.None, ann.Line.State);
        Assert.Equal(0, ann.Pack.Slots[Slot(ann, "fishing_rod")].Wear);
    }

    [Fact]
    public void Nobody_fishes_through_the_earth()
    {
        var map = new TerrainMap(Land);
        var shore = LivingTests.Shore();
        var who = new MoveState { Position = shore };
        Assert.NotNull(Fishing.FloatAt(map, who, Pool().X, Pool().Y, null));
        who.Position = shore - new Vector3(0f, 3f, 0f);
        Assert.Null(Fishing.FloatAt(map, who, Pool().X, Pool().Y, null));
    }

    [Fact]
    public void Whoever_comes_by_later_sees_the_line_too()
    {
        var (w, ann, _) = Shore(LivingTests.With(("shortestWait", "60"), ("longestWait", "60")));
        ann.Cast(Pool().X, Pool().Y);
        w.Run(4);
        var eve = w.Join("Eve");
        Assert.Equal(ann.Line, eve.Entities[ann.LocalId].Line);
    }

    [Fact]
    public void A_catch_that_does_not_fit_lands_at_your_feet()
    {
        var (w, ann, _) = Shore();
        for (int i = 0; i < Data.Pack.Slots; i++)
            Give(w, ann, "stone_hammer");
        ann.Cast(Pool().X, Pool().Y);
        Assert.True(WaitFor(w, () => ann.Line.State == LineState.Bite));
        ann.Reel();
        w.Run(20);
        Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop);
    }

    [Fact]
    public void Each_water_and_the_night_have_their_own_fish()
    {
        var rules = Data.Fishing!;
        HashSet<string> All(bool river, bool night) => [.. Enumerable.Range(0, 1000).Select(i => rules.Pick(river, night, i / 1000f)!.Item.Id)];
        Assert.Equal(["branch", "trout"], All(true, false).Order());
        Assert.Equal(["branch", "carp"], All(false, false).Order());
        Assert.Equal(["branch", "moonfin", "trout"], All(true, true).Order());
        var lake = Land.Places.First(p => p.Name == "Lake 1");
        Assert.False(Fishing.IsRiver(Land, new Vector3(lake.X, 0, lake.Z)));
        // There are rivers with enough water to fish in.
        var map = new TerrainMap(Land);
        Assert.Contains(Enumerable.Range(0, 40_000).Select(i => new Vector3((i % 200 - 100) * 10, 0, (i / 200 - 100) * 10)),
            at => Fishing.IsRiver(Land, at) && Land.WaterAt(at.X, at.Z, out _) > map.HeightAt(at.X, at.Z) + Fishing.Depth);
    }

    [Theory]
    [InlineData("\"shortestWait\": 8", "\"shortestWait\": 30")]
    [InlineData("\"at\": \"night\"", "\"at\": \"noon\"")]
    [InlineData("\"in\": \"lake\"", "\"in\": \"sea\"")]
    [InlineData("\"grain\": { \"gives\": 4, \"soil\"", "\"stone\": { \"gives\": 4, \"soil\"")]
    [InlineData("\"soil\": [\"forest\"]", "\"soil\": [\"moon\"]")]
    [InlineData("\"gives\": 8", "\"gives\": 80")]
    public void Mistakes_in_the_rules_are_reported(string from, string to)
    {
        Assert.Contains(from, Data.RulesText);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText, Data.RulesText.Replace(from, to), Data.RecipesText, Data.PiecesText));
    }
}
