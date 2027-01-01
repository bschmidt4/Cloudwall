using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed class CraftTests : IDisposable
{
    private const string Items = """
        [
          { "id": "branch", "name": "Branch", "kg": 0.5, "stack": 20 },
          { "id": "stone", "name": "Stone", "kg": 1.5, "stack": 20 },
          { "id": "plank", "name": "Plank", "kg": 2, "stack": 10 },
          { "id": "axe", "name": "Axe", "kg": 2, "uses": 100, "tool": "axe" },
          { "id": "log", "name": "Log", "kg": 120, "large": true },
          { "id": "beam", "name": "Beam", "kg": 30, "large": true },
          { "id": "workbench", "name": "Workbench", "kg": 40, "stands": "bench" },
          { "id": "cart", "name": "Cart", "kg": 60, "stands": "cart" }
        ]
        """;
    private const string Recipes = """
        [
          { "makes": "axe", "needs": { "branch": 2, "stone": 4 }, "seconds": 1, "at": "hand" },
          { "makes": "workbench", "needs": { "plank": 2 }, "seconds": 1, "at": "hand" },
          { "makes": "plank", "count": 4, "needs": { "log": 1 }, "seconds": 1, "at": "bench" },
          { "makes": "cart", "needs": { "plank": 3 }, "seconds": 1, "at": "bench" },
          { "makes": "beam", "needs": { "plank": 1 }, "seconds": 1, "at": "bench" }
        ]
        """;
    private static readonly GameData Data = GameData.Parse(Items, GatherTests.Data.RulesText, Recipes);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-craft").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static Recipe For(string item) => Data.RecipeFor(Data.Find(item)!)!;
    private static int Has(ClientSession c, string item) => c.Pack.CountOf(Data.Find(item)!.Index);

    private static Vector3 Start()
    {
        var at = GatherTests.Land.Starts[0];
        return new Vector3(at.X, GatherTests.Land.HeightAt((int)at.X, (int)at.Z) + 0.1f, at.Z);
    }

    private static Session World(IWorldStoreMaker? store = null) => new(Start(), store?.Invoke(), Data);
    private delegate Cloudwall.Shared.World.IWorldStore IWorldStoreMaker();

    private static ClientSession Join(Session s, string name, params (string Item, int Count)[] things)
    {
        var c = s.Join(name);
        foreach (var (item, count) in things)
            c.GiveItem(Data.Find(item)!.Index, count);
        s.Run(10);
        return c;
    }

    /// <summary>Sets up what someone made, in front of them or another way.</summary>
    private static List<BuildProblem> SetUp(Session s, ClientSession c, float yaw = 0f)
    {
        var refused = new List<BuildProblem>();
        c.BuildRefused += refused.Add;
        Assert.True(c.StandBrought(yaw));
        s.Run(40);
        c.BuildRefused -= refused.Add;
        return refused;
    }

    private static uint AddBench(Session s, float ahead = 1.5f)
    {
        var at = Start() + new Vector3(0, 0, -ahead);
        at.Y = s.Map.HeightAt(at.X, at.Z);
        return s.Objects.Add(new ObjectPose(at, Quaternion.Identity), resting: true, ObjectForm.Bench);
    }

    private static uint AddLog(Session s, Vector3 off)
    {
        var at = Start() + off;
        at.Y = s.Map.HeightAt(at.X, at.Z) + LogShape.Radius;
        return s.Objects.Add(new ObjectPose(at, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)), resting: true);
    }

    private static int Logs(Session s) => s.Objects.Ids.Count(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Log);
    private static IEnumerable<uint> Of(Session s, ObjectKind kind) => s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == kind);

    [Theory]
    [InlineData("""[{ "makes": "nothing", "needs": { "stone": 1 }, "seconds": 1, "at": "hand" }]""", "no item called")]
    [InlineData("""[{ "makes": "axe", "needs": { "gold": 1 }, "seconds": 1, "at": "hand" }]""", "no item called")]
    [InlineData("""[{ "makes": "axe", "needs": { "log": 1 }, "seconds": 1, "at": "hand" }]""", "must be made at a bench")]
    [InlineData("""[{ "makes": "plank", "needs": { "axe": 1 }, "seconds": 1, "at": "hand" }]""", "can't be used up")]
    [InlineData("""[{ "makes": "axe", "needs": { }, "seconds": 1, "at": "hand" }]""", "1 to 8 materials")]
    [InlineData("""[{ "makes": "axe", "needs": { "stone": 0 }, "seconds": 1, "at": "hand" }]""", "must need 1 to")]
    [InlineData("""[{ "makes": "beam", "count": 2, "needs": { "stone": 1 }, "seconds": 1, "at": "hand" }]""", "1 if it is large")]
    public void Mistakes_in_recipes_are_explained(string recipes, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GameData.Parse(Items, GatherTests.Data.RulesText, recipes)).Message);

    [Fact]
    public void Recipes_are_revealed_by_what_a_player_has_held_and_stay_known()
    {
        string file = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(file))
        {
            var s = World(() => store);
            var ann = Join(s, "Ann");
            var revealed = new List<Recipe>();
            ann.Revealed += revealed.AddRange;
            ann.Craft(For("axe"), 1);
            ann.GiveItem(Data.Find("branch")!.Index, 2);
            s.Run(10);
            Assert.Empty(revealed);
            ann.GiveItem(Data.Find("stone")!.Index, 4);
            s.Run(10);
            Assert.Equal("axe", Assert.Single(revealed).Makes.Id);
            // Being without them later changes nothing.
            ann.DropItem(0, 20);
            ann.DropItem(1, 20);
            s.Run(30);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(file))
        {
            var s = World(() => store);
            var ann = s.Join("Ann");
            Assert.True(For("axe").KnownTo(ann.Known));
            Assert.False(For("workbench").KnownTo(ann.Known));
            Assert.False(For("axe").KnownTo(s.Join("Ben").Known));
        }
    }

    [Fact]
    public void A_recipe_nobody_revealed_cannot_be_made()
    {
        var s = World();
        var ann = Join(s, "Ann", ("branch", 2));
        ann.Craft(For("axe"), 1);
        s.Run(60);
        Assert.Null(ann.Making);
        Assert.Equal((2, 0), (Has(ann, "branch"), Has(ann, "axe")));
    }

    [Fact]
    public void Making_takes_time_and_uses_materials_only_at_the_end()
    {
        var s = World();
        var ann = Join(s, "Ann", ("branch", 5), ("stone", 9));
        ann.Craft(For("axe"), 3);
        s.Run(20);
        Assert.Equal(3, ann.Making!.Value.Left);
        Assert.Equal((5, 9, 0), (Has(ann, "branch"), Has(ann, "stone"), Has(ann, "axe")));
        var problems = new List<CraftProblem>();
        ann.MakingChanged += problems.Add;
        s.Run(80);
        // There was enough for two.
        Assert.Equal((1, 1, 2), (Has(ann, "branch"), Has(ann, "stone"), Has(ann, "axe")));
        Assert.Null(ann.Making);
        Assert.Equal(CraftProblem.Materials, problems[^1]);
    }

    [Fact]
    public void Stopping_dropping_materials_or_fighting_costs_nothing()
    {
        var s = World();
        var ann = Join(s, "Ann", ("branch", 2), ("stone", 4));
        ann.Craft(For("axe"), 1);
        s.Run(15);
        ann.StopMaking();
        s.Run(60);
        Assert.Null(ann.Making);
        ann.Craft(For("axe"), 1);
        s.Run(15);
        s.Run(5, ann, Start() + new Vector3(0, 0, -5f));
        Assert.Null(ann.Making);
        Assert.Equal((2, 4, 0), (Has(ann, "branch"), Has(ann, "stone"), Has(ann, "axe")));
        ann.Craft(For("axe"), 1);
        s.Run(15);
        ann.DropItem(1, 1);
        s.Run(60);
        Assert.Equal((2, 3, 0), (Has(ann, "branch"), Has(ann, "stone"), Has(ann, "axe")));
    }

    [Fact]
    public void A_bench_is_made_into_the_pack_and_set_up_in_front_and_saws_logs_from_the_ground_the_shoulder_and_a_cart()
    {
        var s = World();
        var ann = Join(s, "Ann", ("plank", 2));
        int before = ann.Pack.Grams;
        ann.Craft(For("workbench"), 1);
        s.Run(60);
        Assert.Empty(Of(s, ObjectKind.Bench));
        // It weighs no more there than what it is made of.
        Assert.Equal((1, 0, Burden.None, before), (Has(ann, "workbench"), Has(ann, "plank"), ann.Predicted.Burden, ann.Pack.Grams));
        Assert.Empty(SetUp(s, ann));
        Assert.Equal(0, Has(ann, "workbench"));
        uint bench = Assert.Single(Of(s, ObjectKind.Bench));
        Assert.InRange(Vector3.Distance(s.Objects.PoseOf(bench)!.Value.Position, ann.Predicted.Position), 1.2f, 1.8f);
        Assert.Equal(0, Has(ann, "plank"));
        Assert.Contains(ann.Objects.Values, o => o.Kind == ObjectKind.Bench && o.Resting);

        uint log = AddLog(s, new Vector3(0, 0, 1f)), near = AddLog(s, new Vector3(1f, 0, 1.5f));
        AddLog(s, new Vector3(0, 0, 9f));
        var axle = Start() + new Vector3(-3f, 0, 0);
        axle.Y = s.Map.HeightAt(axle.X, axle.Z);
        uint cart = s.Objects.Add(CartShape.Pose(axle, axle + Vector3.UnitZ), resting: true, ObjectForm.Cart);
        s.Objects.SetCargo(cart, [new ItemStack(Data.Find("log")!.Index, 2)]);
        s.Run(20);
        ann.Lift(log);
        s.Run(10);
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
        ann.Craft(For("plank"), 5);
        s.Run(33);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        Assert.Equal(4, Has(ann, "plank"));
        s.Run(140);
        // One from the shoulder, one from the ground, two from the cart. The far one is out of reach.
        Assert.Equal(16, Has(ann, "plank"));
        Assert.Null(s.Objects.FormOf(near));
        Assert.Empty(s.Objects.CargoOf(cart)!);
        Assert.Equal(1, Logs(s));
    }

    [Fact]
    public void Without_a_bench_nearby_bench_work_stops()
    {
        var s = World();
        uint bench = AddBench(s);
        AddLog(s, new Vector3(0, 0, 1f));
        var ann = Join(s, "Ann", ("plank", 3));
        CraftProblem last = default;
        ann.MakingChanged += p => last = p;
        ann.Craft(For("cart"), 1);
        s.Run(10);
        Assert.NotNull(ann.Making);
        s.Objects.Remove(bench);
        s.Run(60);
        Assert.Equal((CraftProblem.NoBench, 3), (last, Has(ann, "plank")));
        ann.Craft(For("cart"), 1);
        s.Run(60);
        Assert.Equal(3, Has(ann, "plank"));
        Assert.Empty(Of(s, ObjectKind.Cart));
    }

    [Fact]
    public void A_cart_is_set_up_beside_its_maker_and_never_on_top_of_someone()
    {
        var s = World();
        AddBench(s);
        var ann = Join(s, "Ann", ("plank", 3));
        ann.Craft(For("cart"), 1);
        s.Run(60);
        Assert.Empty(SetUp(s, ann, MathF.PI));
        uint cart = Assert.Single(Of(s, ObjectKind.Cart));
        Assert.True(CartShape.DistanceTo(s.Objects.PoseOf(cart)!.Value, ann.Predicted.Position + new Vector3(0, 0.9f, 0)) > 0.4f);

        var t = World();
        var ben = Join(t, "Ben", ("plank", 2));
        // Someone all around
        foreach (var off in new[] { new Vector3(0, 0, 1.5f), new Vector3(0, 0, -1.5f), new Vector3(1.5f, 0, 0), new Vector3(-1.5f, 0, 0) })
        {
            var other = t.Join($"P{off.X * 2 + 5:0}{off.Z * 2 + 5:0}");
            other.Teleport(Start().X + off.X, Start().Z + off.Z);
        }
        t.Run(20);
        ben.Craft(For("workbench"), 1);
        t.Run(60);
        Assert.Equal([BuildProblem.Blocked], SetUp(t, ben));
        Assert.Equal(1, Has(ben, "workbench"));
        Assert.Empty(Of(t, ObjectKind.Bench));
    }

    [Fact]
    public void Repairs_cost_by_wear_and_need_a_bench()
    {
        var axe = Data.Find("axe")!;
        ItemStack Worn(int wear) => new(axe.Index, 1, (ushort)wear);
        Assert.Empty(Crafting.RepairCost(Data, Worn(0)));
        Assert.Equal([1, 1], Crafting.RepairCost(Data, Worn(1)).Select(c => c.Count));
        Assert.Equal([1, 2], Crafting.RepairCost(Data, Worn(99)).Select(c => c.Count));

        var s = World();
        var ann = Join(s, "Ann", ("axe", 1), ("branch", 2), ("stone", 2));
        s.Run(120, ann, Start() + new Vector3(0, 0, -5f));
        var player = ann.Pack;
        uint log = AddLog(s, new Vector3(0, 0, -1.2f));
        s.Run(10);
        s.Run(60, ann, s.Objects.PoseOf(log)!.Value.Position);
        int wear = ann.Pack.Slots[0].Wear;
        Assert.True(wear > 0);
        ann.Repair(0);
        s.Run(110);
        Assert.Equal(wear, ann.Pack.Slots[0].Wear);
        AddBench(s, -1.5f);
        s.Run(20);
        ann.Repair(0);
        s.Run(110);
        Assert.Equal((0, 1, 1), (ann.Pack.Slots[0].Wear, Has(ann, "branch"), Has(ann, "stone")));
    }

    [Fact]
    public void Something_large_goes_onto_the_shoulder_and_a_full_pack_spills()
    {
        var s = World();
        AddBench(s);
        var ann = Join(s, "Ann", ("plank", 1));
        ann.Craft(For("beam"), 1);
        s.Run(45);
        Assert.Equal((Burden.Shoulder, Data.Find("beam")!.Index), (ann.Predicted.Burden, ann.Shoulder));

        var t = World();
        AddBench(t);
        AddLog(t, new Vector3(0, 0, 1f));
        var ben = Join(t, "Ben");
        for (int i = 0; i < 6; i++)
            ben.GiveItem(Data.Find("stone")!.Index, 20);
        t.Run(10);
        Assert.Equal(60000, ben.Pack.Grams);
        // Known from having held one before
        ben.Lift(Of(t, ObjectKind.Log).First());
        t.Run(10);
        ben.Craft(For("plank"), 1);
        t.Run(80);
        Assert.Equal(0, Has(ben, "plank"));
        uint drop = Assert.Single(Of(t, ObjectKind.Drop));
        Assert.Equal(4, Assert.Single(t.Objects.ContentsOf(drop)!).Count);
        Assert.Equal(0, Logs(t));
    }

    [Fact]
    public void Several_large_things_in_a_row_go_into_a_cart_or_onto_the_ground()
    {
        ushort beam = Data.Find("beam")!.Index;
        var s = World();
        AddBench(s);
        var ann = Join(s, "Ann", ("plank", 3));
        ann.Craft(For("beam"), 3);
        s.Run(130);
        Assert.Equal((0, beam), (Has(ann, "plank"), ann.Shoulder));
        Assert.Equal(2, Of(s, ObjectKind.Drop).Count());

        var t = World();
        AddBench(t);
        var at = Start() + new Vector3(3f, 0, 0);
        uint cart = t.Objects.Add(new ObjectPose(at with { Y = t.Map.HeightAt(at.X, at.Z) }, Quaternion.Identity), resting: true, ObjectForm.Cart);
        var ben = Join(t, "Ben", ("plank", 3));
        ben.Craft(For("beam"), 3);
        t.Run(130);
        Assert.Null(ben.Shoulder);
        Assert.Equal(3, Assert.Single(t.Objects.CargoOf(cart)!).Count);
    }

    [Fact]
    public void A_bench_survives_a_restart_and_a_crash_never_doubles_anything()
    {
        string file = Path.Combine(_folder, "bench.db");
        ObjectPose stood;
        using (var store = new SqliteWorldStore(file))
        {
            var s = World(() => store);
            var ann = Join(s, "Ann", ("plank", 2), ("branch", 2), ("stone", 4));
            ann.Craft(For("workbench"), 1);
            s.Run(60);
            SetUp(s, ann);
            stood = s.Objects.PoseOf(Assert.Single(Of(s, ObjectKind.Bench)))!.Value;
            ann.Craft(For("axe"), 1);
            s.Run(15);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(file))
        {
            var s = World(() => store);
            var ann = s.Join("Ann");
            Assert.Equal(stood, s.Objects.PoseOf(Assert.Single(Of(s, ObjectKind.Bench))));
            Assert.Null(ann.Making);
            Assert.Equal((0, 2, 4, 0), (Has(ann, "plank"), Has(ann, "branch"), Has(ann, "stone"), Has(ann, "axe")));
        }
    }

    [Fact]
    public void A_full_world_only_stops_what_would_add_to_it()
    {
        var s = World();
        AddBench(s);
        var ann = Join(s, "Ann", ("branch", 2), ("stone", 4), ("plank", 2));
        AddLog(s, new Vector3(0, 0, 1f));
        for (int i = s.Objects.Count; i < 5000; i++)
            s.Objects.Add(new ObjectPose(new Vector3(1500f + i % 70 * 4f, 0, 1500f + i / 70 * 4f), Quaternion.Identity), resting: true);
        ann.Craft(For("axe"), 1);
        s.Run(45);
        Assert.Equal(1, Has(ann, "axe"));
        ann.Craft(For("workbench"), 1);
        s.Run(45);
        Assert.Equal([BuildProblem.Littered], SetUp(s, ann));
        Assert.Equal((0, 1), (Has(ann, "plank"), Has(ann, "workbench")));
        ann.Lift(s.Objects.LyingNear(Start(), 2f).First(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Log));
        s.Run(10);
        ann.Craft(For("plank"), 1);
        s.Run(45);
        Assert.Equal(4, Has(ann, "plank"));
    }

    [Fact]
    public void A_bench_never_blocks_a_cellar_or_ends_up_inside_a_log()
    {
        var s = World();
        var ann = Join(s, "Ann", ("plank", 4));
        // A cellar all around, so that every way is close to its stairs
        ann.PlaceCellar(ann.Predicted.Position + new Vector3(-1f, 0, -2.5f));
        s.Run(20);
        Assert.Single(s.Map.Cellars);
        for (int i = 0; i < 4; i++)
            ann.StandUp(i * MathF.PI / 2f, make: Data.Find("workbench"));
        s.Run(20);
        Assert.Empty(Of(s, ObjectKind.Bench));
        Assert.Equal(4, Has(ann, "plank"));

        var t = World();
        var ben = Join(t, "Ben", ("plank", 2));
        AddLog(t, new Vector3(0, 0, -1.2f));
        ben.StandUp(0f, make: Data.Find("workbench"));
        t.Run(20);
        Assert.Empty(Of(t, ObjectKind.Bench));
        ben.StandUp(MathF.PI, make: Data.Find("workbench"));
        t.Run(20);
        Assert.Equal(0, Has(ben, "plank"));
        var bench = t.Objects.PoseOf(Assert.Single(Of(t, ObjectKind.Bench)))!.Value;
        Assert.False(t.Objects.WoodNear(bench.Position, 3f, (at, radius) => BenchShape.DistanceTo(bench, at) < radius));
        // And no cellar where one stands
        ben.PlaceCellar(bench.Position);
        t.Run(20);
        Assert.Empty(t.Map.Cellars);
    }

    [Fact]
    public void What_is_made_right_there_costs_its_materials_and_stands_where_it_is_wanted()
    {
        var s = World();
        var ann = Join(s, "Ann", ("plank", 3));
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.StandUp(0f, 2.5f, MathF.PI / 2f, Data.Find("workbench"));
        s.Run(20);
        var bench = s.Objects.PoseOf(Assert.Single(Of(s, ObjectKind.Bench)))!.Value;
        Assert.Equal(1, Has(ann, "plank"));
        Assert.InRange(ann.Predicted.Position.Z - bench.Position.Z, 2.2f, 2.8f);
        Assert.InRange(MathF.Abs(Vector3.Transform(Vector3.UnitX, bench.Rotation).Z), 0.95f, 1f);
        ann.StandUp(MathF.PI, make: Data.Find("workbench"));
        // Nor does it help to claim to hold one, or to want it far away or nowhere.
        ann.GiveItem(Data.Find("plank")!.Index, 9);
        s.Run(20);
        Assert.Equal([BuildProblem.Materials], refused);
        ann.StandUp(MathF.PI);
        ann.StandUp(MathF.PI, 50f, make: Data.Find("workbench"));
        s.Run(20);
        Assert.All(Of(s, ObjectKind.Bench), id => Assert.InRange(Vector3.Distance(s.Objects.PoseOf(id)!.Value.Position, ann.Predicted.Position), 1f, 3.5f));
    }

    [Fact]
    public void Nonsense_requests_are_refused()
    {
        var s = World();
        var ann = Join(s, "Ann", ("branch", 2), ("stone", 4));
        ann.Repair(1);
        ann.Repair(0);
        ann.StopMaking();
        s.Run(20);
        Assert.Null(ann.Making);
        Assert.Equal((2, 4), (Has(ann, "branch"), Has(ann, "stone")));
    }
}
