using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Cooking, dishes, and what meals do.</summary>
public sealed class CookTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly CookRules Rules = Data.Cooking!;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-cook").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;
    private static ItemKind[] Pot(string items) => [.. items.Split(' ').Select(Item)];
    private static int Has(ClientSession c, string id) => c.Pack.CountOf(Item(id).Index);
    private static ItemStack MealOf(ClientSession c) => c.Pack.Slots.FirstOrDefault(s => !s.Empty && s.Item == Rules.Makes.Index);

    private static void Give(LivingTests.World w, ClientSession c, params (string Item, int Count)[] items)
    {
        foreach (var (item, count) in items)
            c.GiveItem(Item(item).Index, count);
        w.Run(4);
    }

    private static (LivingTests.World W, ClientSession Ann, uint Fire) AtFire(string place = "Meadow", IWorldStore? store = null, float time = 0.3f)
    {
        var w = new LivingTests.World(LivingTests.In(place), Data, store, time);
        var ann = w.Join("Ann");
        return (w, ann, MakeFire(w, ann));
    }

    private static uint MakeFire(LivingTests.World w, ClientSession ann)
    {
        Give(w, ann, ("stone", 5), ("branch", 4));
        ann.Craft(Data.RecipeFor(Item("campfire"))!, 1);
        w.Run(30 * 6);
        return ann.Objects.Values.Single(o => o.Kind == ObjectKind.Campfire).Id;
    }

    // --- What comes of it -----------------------------------------------------------------------

    [Theory]
    [InlineData("root", "baked_roots", 15, Effect.None, 0)]
    [InlineData("root root root root root", "baked_roots", 75, Effect.None, 0)]
    // Named mixes of several ingredients fill more. The herb brings out the warmth.
    [InlineData("root root herb", "ember_roots", 39, Effect.Warming, 9)]
    [InlineData("berries herb herb herb", "frost_berries", 13, Effect.Cooling, 12)]
    [InlineData("mushroom mushroom mushroom mushroom herb", "runners_skewer", 54, Effect.Tireless, 15)]
    [InlineData("berries root", "sweet_roots", 26, Effect.None, 0)]
    // These work against each other, unless the dish itself does something.
    [InlineData("berries mushroom herb", "", 18, Effect.None, 0)]
    [InlineData("mushroom root herb", "wanderers_stew", 34, Effect.Tireless, 9)]
    public void Mixes_become_what_the_rules_say(string pot, string dish, int food, Effect effect, int minutes)
    {
        var meal = Rules.Cook(Pot(pot));
        Assert.Equal(dish, meal.Dish == 0 ? "" : Rules.Dishes[meal.Dish - 1].Id);
        Assert.Equal((food, effect, minutes), (meal.Food, meal.Effect, meal.Minutes));
    }

    [Fact]
    public void Cooking_always_gives_more_than_the_ingredients()
    {
        ItemKind[] all = [.. Data.Items.Where(i => i.Edible)];
        void Try(List<ItemKind> pot)
        {
            if (pot.Count > 0)
                Assert.True(Rules.Cook(pot).Food >= Math.Min(100, pot.Sum(i => i.Food)));
            if (pot.Count < Rules.Most)
                foreach (var item in all)
                    Try([.. pot, item]);
        }
        Try([]);
    }

    [Fact]
    public void Meals_only_stack_with_the_same()
    {
        var pack = new Pack(Data);
        ItemStack Of(string pot) => new(Rules.Makes.Index, 1, Meal: Rules.Cook(Pot(pot)));
        pack.Add(Of("root herb"));
        pack.Add(Of("root herb"));
        pack.Add(Of("root root herb"));
        Assert.Equal([2, 1], pack.Slots.Where(s => !s.Empty).Select(s => (int)s.Count));
        // Different ones trade places instead of becoming the same.
        Assert.True(pack.Move(0, 1, 2));
        Assert.Equal(Of("root root herb"), pack.Slots[0]);
        var w = new PacketWriter();
        pack.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(pack.Slots, Pack.Read(ref r, Data)!.Slots);
        Assert.True(r.Complete);
        Assert.Equal("Ember roots", Data.NameOf(pack.Slots[0]));
    }

    // --- At the fire ----------------------------------------------------------------------------

    [Fact]
    public void Cooking_uses_the_ingredients_at_the_end_and_reveals_the_dish()
    {
        var (w, ann, fire) = AtFire();
        var bob = w.Join("Bob");
        var found = new List<string>();
        ann.DishFound += d => found.Add(d.Id);
        Give(w, ann, ("root", 5), ("herb", 3));
        ann.Cook(fire, Pot("herb root root"));
        w.Run(30 * 5 - 10);
        Assert.Equal((5, 3), (Has(ann, "root"), Has(ann, "herb")));
        Assert.Equal(Rules.Makes.Index, ann.Making!.Value.Item);
        w.Run(20);
        Assert.Equal((3, 2), (Has(ann, "root"), Has(ann, "herb")));
        Assert.Null(ann.Making);
        Assert.Equal(["ember_roots"], found);
        Assert.Equal(Rules.Cook(Pot("root root herb")), MealOf(ann).Meal);
        Assert.Empty(bob.Dishes);
        // Again, twice, although there is only enough for one more
        ann.Cook(fire, Pot("root root herb"), 2);
        w.Run(30 * 11);
        Assert.Equal((1, 1, 2), (Has(ann, "root"), Has(ann, "herb"), (int)MealOf(ann).Count));
        Assert.Single(found);
    }

    [Fact]
    public void Nothing_is_cooked_or_lost_without_a_burning_fire_nearby()
    {
        var (w, ann, fire) = AtFire();
        Give(w, ann, ("root", 5));
        CraftProblem? last = null;
        ann.MakingChanged += p => last = p;
        void Expect(CraftProblem problem)
        {
            Assert.Equal((problem, 5, true), (last, Has(ann, "root"), MealOf(ann).Empty));
            last = null;
        }
        ann.Cook(fire + 7, Pot("root"));
        w.Run(170);
        Expect(CraftProblem.NoFire);
        ann.Cook(fire, Pot("root herb"));
        w.Run(170);
        Expect(CraftProblem.Materials);
        w.Ground.Wall = (_, _) => true;
        ann.Cook(fire, Pot("root"));
        w.Run(170);
        Expect(CraftProblem.NoFire);
        w.Ground.Wall = null;
        // Walking away
        ann.Cook(fire, Pot("root"));
        w.Run(60);
        var at = ann.Confirmed.Position;
        ann.Teleport(at.X + 8f, at.Z);
        w.Run(170);
        Expect(CraftProblem.NoFire);
        ann.Teleport(at.X, at.Z);
        w.Run(10);
        // It goes out while cooking
        ann.Cook(fire, Pot("root"));
        w.Run(60);
        w.Server.Objects!.SetBurning(fire, 0);
        w.Run(170);
        Expect(CraftProblem.NoFire);
    }

    [Fact]
    public void Only_food_and_never_too_much_goes_in()
    {
        var (w, ann, fire) = AtFire();
        Give(w, ann, ("stone", 3), ("root", 9));
        ann.Cook(fire, Pot("stone"));
        ann.Cook(fire, Pot("root root root root root root"));
        ann.Cook(fire, []);
        w.Run(200);
        Assert.Equal((3, 9, true), (Has(ann, "stone"), Has(ann, "root"), MealOf(ann).Empty));
        // Nor a meal in another meal
        ann.Cook(fire, Pot("root"));
        w.Run(170);
        ann.Cook(fire, [Rules.Makes]);
        w.Run(170);
        Assert.Equal(1, MealOf(ann).Count);
    }

    [Fact]
    public void A_meal_that_does_not_fit_falls_to_the_ground()
    {
        var (w, ann, fire) = AtFire();
        Give(w, ann, ("root", 5));
        for (int i = 0; i < 40 && ann.Pack.Slots.Any(s => s.Empty); i++)
            Give(w, ann, ("stone_hammer", 1));
        Assert.DoesNotContain(ann.Pack.Slots, s => s.Empty);
        ann.Cook(fire, Pot("root"));
        w.Run(180);
        Assert.Equal(4, Has(ann, "root"));
        var fallen = Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop);
        Assert.Equal("Baked roots", Data.NameOf(fallen.Items));
    }

    [Fact]
    public void Meals_and_dishes_are_still_there_after_a_restart()
    {
        string path = Path.Combine(_folder, "cook.db");
        Meal meal;
        using (var store = new SqliteWorldStore(path))
        {
            var (w, ann, fire) = AtFire("Meadow", store);
            Give(w, ann, ("mushroom", 2), ("herb", 2), ("root", 1), ("berries", 1));
            ann.Cook(fire, Pot("mushroom herb"), 2);
            w.Run(330);
            ann.Cook(fire, Pot("root berries"));
            w.Run(170);
            meal = Rules.Cook(Pot("mushroom herb"));
            // One on the ground as well
            ann.DropItem(ann.Pack.Slots.ToList().FindIndex(s => s.Meal == meal), 1);
            w.Run(20);
            ann.Eat(ann.Pack.Slots.ToList().FindIndex(s => s.Meal == meal));
            w.Run(20);
            Assert.Equal(Effect.Tireless, ann.Vitals!.Value.Effect);
            w.Server.SaveNow();
            var saved = store.Load();
            Assert.Contains("dish:runners_skewer", saved.Players.Single().Known!);
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = new LivingTests.World(LivingTests.In("Meadow"), Data, store);
            var ann = w.Join("Ann");
            w.Run(20);
            Assert.Equal(["runners_skewer", "sweet_roots"], ann.Dishes.Select(d => Rules.Dishes[d].Id).Order());
            Assert.Equal("Sweet roots", Data.NameOf(MealOf(ann)));
            Assert.Equal(meal, ann.Objects.Values.Single(o => o.Kind == ObjectKind.Drop).Items.Meal);
            Assert.Equal(Effect.Tireless, ann.Vitals!.Value.Effect);
            Assert.InRange(ann.Vitals.Value.EffectFor, 340f, 360f);
        }
        // Without its dish, a meal only loses its name.
        var fewer = GameData.Parse(Data.ItemsText, Data.RulesText, Data.RecipesText, Data.PiecesText);
        using (var store = new SqliteWorldStore(path))
        {
            var w = new LivingTests.World(LivingTests.In("Meadow"), fewer, store);
            var ann = w.Join("Ann");
            Assert.Equal("Mixed food", fewer.NameOf(MealOf(ann)));
            Assert.Equal(26, MealOf(ann).Meal.Food);
            Assert.Empty(ann.Dishes);
        }
    }

    // --- What it does ---------------------------------------------------------------------------

    private static Vitals After(Vitals v, string pot)
    {
        v.Eat(Rules.Cook(Pot(pot)));
        return v;
    }

    [Theory]
    [InlineData("raw_meat root herb", "healers_stew")]
    [InlineData("grain berries herb", "mending_porridge")]
    [InlineData("moonfin mushroom herb", "moonlit_broth")]
    public void Some_meals_heal_faster_but_not_right_after_a_blow(string pot, string dish)
    {
        Assert.Equal(dish, Rules.DishOf(Pot(pot))!.Id);
        var v = new Vitals();
        v.Hurt(60f, 10f);
        var plain = v;
        v = After(v, pot);
        Assert.Equal(Effect.Healing, v.Effect);
        for (int i = 0; i < 10; i++)
            v.Pass(1f, 0f, Data.Living!, Rules.Hastens(v.Effect));
        Assert.Equal(40f, v.Health);
        for (int i = 0; i < 40; i++)
        {
            v.Pass(1f, 0f, Data.Living!, Rules.Hastens(v.Effect));
            plain.Pass(1f, 0f, Data.Living!);
        }
        Assert.Equal(40f + 40f * Rules.Heals / 3f, v.Health, 0.1f);
        Assert.InRange(plain.Health, 49f, 51f);
        // Not once it wears off
        Assert.Equal(1f, Rules.Hastens(Effect.None));
    }

    [Fact]
    public void Effects_run_out_and_the_newest_replaces_the_last()
    {
        var v = After(new Vitals(), "root herb");
        Assert.Equal((Effect.Warming, 360f), (v.Effect, v.EffectFor));
        // Food without an effect leaves it alone, and a shorter one of the same kind doesn't shorten it.
        v = After(v, "root");
        v = After(After(v, "root root root herb"), "root herb");
        Assert.Equal((Effect.Warming, 720f), (v.Effect, v.EffectFor));
        v = After(v, "berries herb");
        Assert.Equal((Effect.Cooling, 360f), (v.Effect, v.EffectFor));
        for (int i = 0; i < 359; i++)
            v.Pass(1f, 0f, Data.Living!);
        Assert.Equal(Effect.Cooling, v.Effect);
        v.Pass(1f, 0f, Data.Living!);
        Assert.Equal((Effect.None, 0f), (v.Effect, v.EffectFor));
    }

    [Fact]
    public void Someone_full_eats_only_what_still_helps_them()
    {
        var ember = Rules.Cook(Pot("root herb"));
        var v = new Vitals();
        Assert.False(v.Wants(Rules.Cook(Pot("root"))));
        Assert.True(v.Wants(ember));
        v.Eat(ember);
        Assert.False(v.Wants(ember));
        Assert.True(v.Wants(Rules.Cook(Pot("mushroom herb"))));
        v.Pass(90f, 0f, Data.Living!);
        v.Food = 100f;
        Assert.True(v.Wants(ember));
    }

    [Fact]
    public void A_warming_meal_helps_on_a_mountain_and_a_cooling_one_in_the_canyon()
    {
        foreach (var (place, pot, before, after) in new[] { ("Mountains", "root herb", -0.8f, -0.3f), ("Canyon", "berries herb", 0.9f, 0.4f), ("Canyon", "root herb", 0.9f, 0.9f) })
        {
            var w = new LivingTests.World(LivingTests.In(place), Data);
            var ann = w.Join("Ann");
            w.Run(40);
            Assert.Equal(before, ann.Weather.Feels, 0.03f);
            w.Server.VitalsOf(ann.LocalId, After(new Vitals(), pot));
            w.Run(40);
            Assert.Equal(after, ann.Weather.Feels, 0.03f);
        }
        // Never so much that it turns around.
        Assert.Equal(0f, Vitals.Feels(new Surroundings(Biome.Meadow, 0f, Warmer: 0.5f), Data.Living!));
        Assert.Equal(0f, Vitals.Feels(new Surroundings(Biome.Canyon, 0.5f, Shade: true, Cooler: 0.5f), Data.Living!));
    }

    [Fact]
    public void Stamina_comes_back_twice_as_fast_when_tireless()
    {
        var w = new LivingTests.World(LivingTests.In("Meadow"), Data);
        var ann = w.Join("Ann");
        w.Run(20);
        Assert.False(ann.Confirmed.Has(MoveFlags.Tireless));
        w.Server.VitalsOf(ann.LocalId, After(new Vitals(), "mushroom herb"));
        w.Run(20);
        Assert.True(ann.Confirmed.Has(MoveFlags.Tireless));
        int Gain(MoveFlags flags)
        {
            var s = new MoveState { Flags = MoveFlags.Grounded | flags, Stamina = 1000 };
            Locomotion.Step(ref s, new PlayerInput(1, 0, 0, 0, Buttons.None), new FlatCollision(), new FrameTable(), 0);
            return s.Stamina - 1000;
        }
        Assert.Equal(2 * Gain(MoveFlags.None), Gain(MoveFlags.Tireless));
    }

    [Theory]
    [InlineData("\"makes\": \"meal\"", "\"makes\": \"root\"")]
    [InlineData("\"makes\": \"meal\"", "\"makes\": \"log\"")]
    [InlineData("\"most\": 5", "\"most\": 0")]
    [InlineData("\"mostMinutes\": 15", "\"mostMinutes\": 100")]
    [InlineData("\"warms\": 0.5,", "")]
    [InlineData("\"of\": [\"berries\"]", "\"of\": [\"stone\"]")]
    [InlineData("\"of\": [\"berries\"]", "\"of\": [\"root\"]")]
    [InlineData("\"of\": [\"berries\"]", "\"of\": [\"berries\", \"berries\"]")]
    [InlineData("\"id\": \"baked_roots\"", "\"id\": \"stewed_berries\"")]
    [InlineData("\"effect\": \"warming\", \"color\"", "\"effect\": \"burning\", \"color\"")]
    [InlineData("\"effect\": \"cooling\" }", "\"effect\": \"1\" }")]
    public void Mistakes_in_the_files_are_refused(string right, string wrong)
    {
        Assert.Contains(right, Data.RulesText + Data.DishesText + Data.ItemsText);
        string Changed(string text) => text.Replace(right, wrong);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Changed(Data.ItemsText), Changed(Data.RulesText), Data.RecipesText, Data.PiecesText, Changed(Data.DishesText)));
    }
}
