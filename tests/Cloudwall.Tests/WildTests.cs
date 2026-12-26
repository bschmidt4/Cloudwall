using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Plants to pick, eating, and campfires.</summary>
public sealed class WildTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = GatherTests.Land;
    private const long Start = 2_000_000_000;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-wild").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;

    private static IEnumerable<(PropId Id, Prop Prop)> Plants(int range = 14)
    {
        var flora = new Flora(Land) { Wild = Data.Wild };
        for (int z = -range; z < range; z++)
            for (int x = -range; x < range; x++)
                foreach (var p in flora.PlantsIn((x, z)))
                    yield return (new PropId((short)x, (short)z, p.Index), p);
    }

    private static readonly (PropId Id, Prop Prop) Bush = Plants().First(p => p.Prop.Kind == PropKind.Berries
        && Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(p.Prop.Position.X, p.Prop.Position.Z)) > 80f));

    private static LivingTests.World Open(Vector3 at, IWorldStore? store = null, GameData? data = null, float time = 0.3f)
    {
        var w = new LivingTests.World(at, data ?? Data, store, time);
        w.Server.Clock = () => Start;
        return w;
    }

    private static void Give(LivingTests.World w, ClientSession c, string item, int count)
    {
        c.GiveItem(Item(item).Index, count);
        w.Run(4);
    }

    private static RemoteObject? Fire(ClientSession c) => c.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Campfire);

    private static RemoteObject MakeFire(LivingTests.World w, ClientSession c)
    {
        Give(w, c, "stone", 5);
        Give(w, c, "branch", 4);
        c.Craft(Data.RecipeFor(Item("campfire"))!, 1);
        w.Run(30 * 7);
        Assert.NotNull(Fire(c));
        return Fire(c)!;
    }

    // --- Plants ---------------------------------------------------------------------------------

    [Fact]
    public void Plants_grow_where_the_rules_say_and_feed_many_people()
    {
        var all = Plants().ToList();
        foreach (var (id, p) in all)
        {
            var biome = Land.BiomeAt((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z));
            Assert.True(Data.Wild!.Plants.Single(w => w.Kind == p.Kind).Grows.GetValueOrDefault(biome) > 0f);
            Assert.InRange(id.Index, 128, 191);
            Assert.False(Land.HasWater((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z)));
        }
        Assert.Equal(5, all.Select(p => p.Prop.Kind).Distinct().Count());
        // A person needs 100 an hour, which is also how long plants take to come back.
        float food = all.Sum(p => (float)(Data.YieldOf(p.Prop.Kind) is { } gives ? gives.Count * Data.Items[gives.Item].Food : 0));
        Assert.True(food > 200 * 100f, $"there is food for {food / 100f:0} people");
    }

    [Fact]
    public void Without_wild_rules_nothing_grows()
    {
        Assert.Empty(new Flora(Land).PlantsIn(Bush.Id.Tile));
    }

    [Fact]
    public void Picked_plants_are_gone_for_everyone_and_come_back_after_an_hour()
    {
        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(Bush.Prop.Position + new Vector3(0, 0.05f, 1f), store);
            var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
            ann.Gather(Bush.Id);
            bob.Gather(Bush.Id);
            w.Run(10);
            Assert.Equal(4, ann.Pack.CountOf(Item("berries").Index) + bob.Pack.CountOf(Item("berries").Index));
            foreach (var c in w.Clients)
                Assert.Null(c.Terrain!.Flora.Find(Bush.Id));
            Assert.NotNull(ann.Terrain!.Flora.At(Bush.Id));
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(Bush.Prop.Position + new Vector3(0, 0.05f, 1f), store);
            w.Server.Clock = () => Start + 3500;
            var cid = w.Join("Cid");
            w.Run(400);
            Assert.Null(cid.Terrain!.Flora.Find(Bush.Id));
            w.Server.Clock = () => Start + 3601;
            w.Run(330);
            Assert.NotNull(cid.Terrain.Flora.Find(Bush.Id));
            // It can be picked again.
            cid.Gather(Bush.Id);
            w.Run(10);
            Assert.Equal(4, cid.Pack.CountOf(Item("berries").Index));
            w.Server.Clock = () => Start + 9000;
            w.Run(330);
            w.Server.SaveNow();
            Assert.NotNull(cid.Terrain.Flora.Find(Bush.Id));
        }
        using (var store = new SqliteWorldStore(path))
            Assert.Empty(store.Load().Plants);
    }

    [Fact]
    public void Plants_far_away_or_behind_a_wall_or_without_room_stay()
    {
        var w = Open(Bush.Prop.Position + new Vector3(0, 0.05f, 1f));
        var ann = w.Join("Ann");
        w.Ground.Wall = (_, _) => true;
        ann.Gather(Bush.Id);
        w.Run(5);
        w.Ground.Wall = null;
        // Room for two of the four berries
        Give(w, ann, "stone", 39);
        for (int i = 0; i < 40 && ann.Pack.RoomFor(new ItemStack(Item("berries").Index, 4)) >= 4; i++)
            Give(w, ann, ann.Pack.RoomFor(new ItemStack(Item("root").Index, 1)) > 0 ? "root" : "herb", 1);
        int room = ann.Pack.RoomFor(new ItemStack(Item("berries").Index, 4));
        ann.Gather(Bush.Id);
        w.Run(5);
        Assert.InRange(room, 0, 3);
        Assert.Equal(0, ann.Pack.CountOf(Item("berries").Index));
        ann.DropItem(0, 20);
        ann.Teleport(Bush.Prop.Position.X + 12f, Bush.Prop.Position.Z);
        w.Run(10);
        ann.Gather(Bush.Id);
        w.Run(5);
        Assert.Equal(0, ann.Pack.CountOf(Item("berries").Index));
        Assert.NotNull(w.Map.Flora.Find(Bush.Id));
    }

    private static void BuildOver(LivingTests.World w, ClientSession c, Vector3 at)
    {
        c.GiveItem(Item("wood_foundation").Index, 1);
        w.Run(10);
        float highest = new[] { -2f, 0f, 2f }.SelectMany(x => new[] { -2f, 0f, 2f }.Select(z => Land.SurfaceAt(at.X + x, at.Z + z))).Max();
        c.Place(new Site(0, default, at with { Y = highest + 0.3f }));
        w.Run(10);
        Assert.Equal(1, w.Server.Builds!.Count);
    }

    [Fact]
    public void Nothing_grows_through_a_floor()
    {
        var at = Bush.Prop.Position;
        var w = Open(at + new Vector3(0, 0.05f, 4f));
        var ann = w.Join("Ann");
        BuildOver(w, ann, at);
        Assert.Null(ann.Terrain!.Flora.Find(Bush.Id));
        w.Server.Clock = () => Start + 4000;
        w.Run(330);
        Assert.Null(w.Map.Flora.Find(Bush.Id));
        w.Server.Builds!.Remove(w.Server.Builds.Buildings.Values.Single().Pieces.Single().Id);
        w.Server.Clock = () => Start + 9000;
        w.Run(330);
        Assert.NotNull(w.Map.Flora.Find(Bush.Id));
    }

    [Fact]
    public void Plants_are_cleared_over_new_stairs_into_a_cellar()
    {
        static Vector3 Corner(Vector3 plant) => new(MathF.Round(plant.X) - 1f, plant.Y, MathF.Round(plant.Z) - 2f);
        var (id, plant) = Plants().First(p => Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(p.Prop.Position.X, p.Prop.Position.Z)) > 90f)
            && new TerrainMap(Land).TryPlaceCellar(1, Corner(p.Prop.Position), out _, out _));
        var at = plant.Position;
        var w = Open(at + new Vector3(0, 0.05f, -1f));
        var ann = w.Join("Ann");
        // Its opening is 2 by 5 m from the corner given.
        Assert.NotNull(ann.Terrain!.Flora.Find(id));
        ann.PlaceCellar(Corner(at));
        w.Run(10);
        Assert.Single(w.Map.Cellars);
        Assert.Null(ann.Terrain.Flora.Find(id));
    }

    [Fact]
    public void Houses_from_before_plants_grew_have_none_inside()
    {
        var at = Bush.Prop.Position;
        string path = Path.Combine(_folder, "house.db");
        string rules = Data.RulesText[..Data.RulesText.IndexOf("  // Plants to pick", StringComparison.Ordinal)] + Data.RulesText[Data.RulesText.IndexOf("  \"fires\"", StringComparison.Ordinal)..];
        // Nor were there traders then, who ask for animals.
        rules = rules[..rules.IndexOf("  // Traders wander", StringComparison.Ordinal)] + rules[rules.IndexOf("  // How many can be in one clan", StringComparison.Ordinal)..];
        var before = GameData.Parse(Data.ItemsText, rules, Data.RecipesText, Data.PiecesText, Data.DishesText);
        Assert.Null(before.Wild);
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(at + new Vector3(0, 0.05f, 4f), store, before);
            var ann = w.Join("Ann");
            BuildOver(w, ann, at);
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var bob = Open(at + new Vector3(0, 0.05f, 8f), store).Join("Bob");
            Assert.NotNull(bob.Terrain!.Flora.At(Bush.Id));
            Assert.Null(bob.Terrain.Flora.Find(Bush.Id));
        }
    }

    // --- Eating ---------------------------------------------------------------------------------

    [Fact]
    public void Eating_fills_up_uses_one_and_takes_a_moment()
    {
        var w = Open(LivingTests.In("Meadow"));
        var ann = w.Join("Ann");
        Give(w, ann, "berries", 10);
        Give(w, ann, "stone", 1);
        ann.Eat(0);
        w.Run(20);
        Assert.Equal(10, ann.Pack.CountOf(Item("berries").Index));

        w.Server.VitalsOf(ann.LocalId, new Vitals { Food = 50f, Water = 50f });
        ann.Eat(0);
        ann.Eat(0);
        w.Run(5);
        Assert.Equal(9, ann.Pack.CountOf(Item("berries").Index));
        Assert.InRange(ann.Vitals!.Value.Food, 53f, 55f);
        Assert.InRange(ann.Vitals!.Value.Water, 52f, 54f);
        w.Run(20);
        ann.Eat(1);
        w.Run(20);
        Assert.Equal(1, ann.Pack.CountOf(Item("stone").Index));
        // Berries still help the thirsty when they aren't hungry.
        w.Server.VitalsOf(ann.LocalId, new Vitals { Water = 50f });
        ann.Eat(0);
        w.Run(5);
        Assert.Equal(8, ann.Pack.CountOf(Item("berries").Index));
        Assert.Equal(100f, ann.Vitals!.Value.Food);
    }

    // --- Fires ----------------------------------------------------------------------------------

    [Fact]
    public void Fire_takes_cold_away_but_never_makes_it_hot()
    {
        var rules = Data.Living!;
        var fires = Data.Fires!;
        float Feels(Biome biome, float light, float fire, bool wet = false) => Vitals.Feels(new Surroundings(biome, light, wet, Fire: fire), rules);
        Assert.Equal(0f, Feels(Biome.Mountains, 0f, fires.WarmthAt(1f)));
        Assert.Equal(0f, Feels(Biome.Mountains, 0f, fires.WarmthAt(1f), wet: true));
        Assert.Equal(Feels(Biome.Canyon, 1f, 0f), Feels(Biome.Canyon, 1f, fires.Warmth));
        Assert.Equal(0f, Feels(Biome.Meadow, 1f, fires.Warmth));
        Assert.Equal(fires.Warmth, fires.WarmthAt(fires.Reach / 2f));
        Assert.Equal(0f, fires.WarmthAt(fires.Reach + 1f));
        Assert.InRange(fires.WarmthAt(fires.Reach * 0.75f), fires.Warmth * 0.49f, fires.Warmth * 0.51f);
    }

    [Fact]
    public void Beside_a_fire_someone_survives_a_mountain_night_and_dies_without_one()
    {
        // Ten times as fast: 42 seconds of cold kill, and a night takes 90.
        var data = LivingTests.With(("dayMinutes", "6"), ("exposeMinutes", "0.3"), ("exposedMinutes", "0.4"), ("foodMinutes", "1000"), ("waterMinutes", "1000"));
        foreach (bool lit in new[] { true, false })
        {
            var w = Open(LivingTests.In("Mountains"), data: data, time: 0.76f);
            var ann = w.Join("Ann");
            DeathCause? died = null;
            ann.Died += (cause, _) => died = cause;
            if (lit)
                MakeFire(w, ann);
            w.Run(30 * 85);
            Assert.Equal(lit ? null : DeathCause.Cold, died);
            if (!lit)
                continue;
            Assert.Equal(100f, ann.Vitals!.Value.Health);
            Assert.Equal(0f, ann.Weather.Feels);
            // A wall between them and the fire
            w.Ground.Wall = (_, _) => true;
            w.Run(35);
            Assert.True(ann.Weather.Feels < -0.5f);
        }
    }

    [Fact]
    public void Fires_burn_down_can_be_fed_by_anyone_and_fall_apart()
    {
        var w = Open(LivingTests.In("Meadow"));
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        uint id = MakeFire(w, ann).Id;
        Assert.Equal(12 * 60, w.Server.Objects!.BurnsFor(id));
        Assert.Equal(0, ann.Pack.CountOf(Item("stone").Index) + ann.Pack.CountOf(Item("branch").Index));
        Assert.InRange(Fire(bob)!.SecondsLeft(bob.ServerTick(w.Now)), 700f, 721f);

        Give(w, bob, "plank", 9);
        Give(w, bob, "stone", 1);
        bob.AddFuel(id, 1);
        w.Run(10);
        Assert.Equal(12 * 60, w.Server.Objects.BurnsFor(id));
        for (int i = 0; i < 9; i++)
        {
            bob.AddFuel(id, 0);
            w.Run(10);
        }
        // Only eight of them fit.
        Assert.Equal(60 * 60, w.Server.Objects.BurnsFor(id));
        Assert.Equal(1, bob.Pack.CountOf(Item("plank").Index));
        Assert.InRange(Fire(ann)!.SecondsLeft(ann.ServerTick(w.Now)), 3560f, 3601f);

        w.Server.Clock = () => Start + 3601;
        w.Run(310);
        Assert.Equal(0, w.Server.Objects.BurnsFor(id));
        bob.AddFuel(id, 0);
        w.Run(10);
        Assert.Equal(6 * 60, w.Server.Objects.BurnsFor(id));
        w.Server.Clock = () => Start + 3601 + 360 + 3500;
        w.Run(310);
        Assert.NotNull(Fire(ann));
        w.Server.Clock = () => Start + 3601 + 360 + 3601;
        w.Run(310);
        Assert.Null(Fire(ann));
    }

    [Fact]
    public void Fires_are_not_fed_from_afar_or_through_walls()
    {
        var w = Open(LivingTests.In("Meadow"));
        var ann = w.Join("Ann");
        var fire = MakeFire(w, ann);
        Give(w, ann, "plank", 2);
        w.Ground.Wall = (_, _) => true;
        ann.AddFuel(fire.Id, 0);
        w.Run(10);
        w.Ground.Wall = null;
        ann.Teleport(fire.Latest.Position.X + 6f, fire.Latest.Position.Z);
        w.Run(10);
        ann.AddFuel(fire.Id, 0);
        ann.AddFuel(fire.Id + 5, 0);
        w.Run(10);
        Assert.Equal(12 * 60, w.Server.Objects!.BurnsFor(fire.Id));
        Assert.Equal(2, ann.Pack.CountOf(Item("plank").Index));
    }

    [Fact]
    public void A_fire_above_a_cellar_does_not_warm_whoever_is_in_it()
    {
        var w = Open(LivingTests.In("Mountains"), time: 0.875f);
        var ann = w.Join("Ann");
        var fire = MakeFire(w, ann);
        w.Run(40);
        Assert.Equal(0f, ann.Weather.Feels);
        // The same as being underground, 3.5 m straight below
        w.Server.Objects!.MovePulled(fire.Id, fire.Latest with { Position = fire.Latest.Position - new Vector3(0f, 3.5f, 0f) });
        w.Run(40);
        Assert.True(ann.Weather.Feels < -1f);
    }

    [Fact]
    public void Fires_can_be_taken_apart_with_a_hammer_but_not_in_someone_elses_claim()
    {
        var at = Bush.Prop.Position;
        var w = Open(at + new Vector3(0, 0.05f, 4f));
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        BuildOver(w, ann, at);
        uint id = MakeFire(w, ann).Id;
        bob.TakeBench(id);
        w.Run(10);
        Give(w, bob, "stone_hammer", 1);
        bob.TakeBench(id);
        w.Run(10);
        Assert.NotNull(w.Server.Objects!.BurnsFor(id));
        Give(w, ann, "stone_hammer", 1);
        ann.TakeBench(id);
        w.Run(10);
        Assert.Null(w.Server.Objects.BurnsFor(id));
        Assert.Null(Fire(bob));
        Assert.Equal(1, ann.Pack.Slots[0].Wear);
    }

    [Fact]
    public void Fires_go_on_burning_after_a_restart()
    {
        string path = Path.Combine(_folder, "fire.db");
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(LivingTests.In("Meadow"), store);
            MakeFire(w, w.Join("Ann"));
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(LivingTests.In("Meadow"), store);
            w.Server.Clock = () => Start + 300;
            var bob = w.Join("Bob");
            w.Run(20);
            Assert.InRange(Fire(bob)!.SecondsLeft(bob.ServerTick(w.Now)), 410f, 421f);
        }
    }

    [Theory]
    [InlineData("\"regrowMinutes\": 60", "\"regrowMinutes\": 0")]
    [InlineData("\"item\": \"berries\"", "\"item\": \"cherries\"")]
    [InlineData("\"mushroom\": {", "\"toadstool\": {")]
    [InlineData("\"count\": 4", "\"count\": 21")]
    [InlineData("\"canyon\": 0.04", "\"desert\": 0.04")]
    [InlineData("\"canyon\": 0.04", "\"5\": 0.04")]
    [InlineData("\"forest\": 0.06", "\"forest\": 1.5")]
    [InlineData("\"mostMinutes\": 60", "\"mostMinutes\": 5")]
    [InlineData("\"reach\": 6", "\"reach\": 0")]
    [InlineData("\"warmth\": 1.8,", "")]
    public void Mistakes_in_the_rules_are_refused(string right, string wrong)
    {
        Assert.Contains(right, Data.RulesText);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText, Data.RulesText.Replace(right, wrong), Data.RecipesText, Data.PiecesText, Data.DishesText));
    }
}
