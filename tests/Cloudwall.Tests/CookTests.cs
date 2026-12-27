using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Pots and pans, what comes out of them, and what meals do.</summary>
public sealed class CookTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly CookRules Rules = Data.Cooking!;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-cook").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;
    private static readonly VesselKind Pan = Item("pan").Vessel!, Pot = Item("pot").Vessel!;
    private static ItemKind[] Foods(string items) => [.. items.Split(' ').Select(Item)];
    private static int Has(ClientSession c, string id) => c.Pack.CountOf(Item(id).Index);
    private static ItemStack MealOf(ClientSession c) => c.Pack.Slots.FirstOrDefault(s => !s.Empty && s.Item == Rules.Makes.Index);

    /// <summary>A meal with each ingredient cooked for as many times as long as it should.</summary>
    internal static (Meal Meal, int Portions) Cook(Kitchen kitchen, VesselKind vessel, string foods, int sips = 0, float done = 1.1f) =>
        kitchen.Serve(vessel, sips, [.. Foods(foods).Select(f => (f, (int)(kitchen.SecondsOf(f) * done * 10f)))]);

    private static void Give(LivingTests.World w, ClientSession c, params (string Item, int Count)[] items)
    {
        foreach (var (item, count) in items)
            c.GiveItem(Item(item).Index, count);
        w.Run(4);
    }

    private static (LivingTests.World W, ClientSession Ann, uint Fire) AtFire(string? vessel = null, IWorldStore? store = null)
    {
        var w = new LivingTests.World(LivingTests.In("Meadow"), Data, store);
        var ann = w.Join("Ann");
        Give(w, ann, ("stone", 5), ("branch", 4));
        ann.Craft(Data.RecipeFor(Item("campfire"))!, 1);
        w.Run(30 * 6);
        uint fire = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Campfire).Id;
        if (vessel != null)
        {
            Give(w, ann, (vessel, 1));
            Put(w, ann, fire, vessel);
        }
        return (w, ann, fire);
    }

    private static int SlotOf(ClientSession c, string id) => c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(id).Index);

    private static void Put(LivingTests.World w, ClientSession c, uint fire, string id, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            c.PutOn(fire, SlotOf(c, id));
            w.Run(6);
        }
    }

    private static void TakeOff(LivingTests.World w, ClientSession c, uint fire)
    {
        c.TakeOff(fire);
        w.Run(6);
    }

    // --- What comes of it -----------------------------------------------------------------------

    [Fact]
    public void Every_world_has_a_taste_of_its_own_that_never_changes()
    {
        Kitchen one = new(11, Rules), same = new(11, Rules), other = new(12, Rules);
        int differ = 0;
        string[] mixes = ["root raw_meat herb", "berries grain", "trout herb herb", "mushroom raw_meat", "carp root berries", "fruit lotus"];
        foreach (string mix in mixes)
        {
            Assert.Equal(Cook(one, Pan, mix), Cook(same, Pan, mix));
            // In whatever order it went in
            Assert.Equal(Cook(one, Pan, mix), Cook(same, Pan, string.Join(' ', mix.Split(' ').Reverse())));
            differ += Cook(one, Pan, mix) != Cook(other, Pan, mix) ? 1 : 0;
        }
        Assert.InRange(differ, 4, 6);
    }

    /// <summary>Good things must be possible to find, but not by throwing just anything together.</summary>
    [Fact]
    public void Most_mixes_are_ordinary_and_a_few_are_wonderful()
    {
        ItemKind[] all = [.. Data.Items.Where(i => i.Cook != null)];
        var grades = new Dictionary<Grade, int>();
        var meals = new HashSet<Meal>();
        var effects = new HashSet<Effect>();
        var random = new Random(5);
        int count = 0;
        for (ulong secret = 1; secret <= 8; secret++)
        {
            var kitchen = new Kitchen(secret, Rules);
            for (int i = 0; i < 1500; i++)
            {
                string mix = string.Join(' ', Enumerable.Range(0, random.Next(1, 9)).Select(_ => all[random.Next(Math.Min(all.Length, 11))].Id));
                bool pan = mix.Split(' ').Length <= 4 && random.Next(2) == 0;
                var (meal, portions) = Cook(kitchen, pan ? Pan : Pot, mix, pan ? 0 : random.Next(0, 5), 0.95f + 0.3f * random.NextSingle());
                grades[meal.Grade] = grades.GetValueOrDefault(meal.Grade) + 1;
                meals.Add(meal);
                effects.Add(meal.Effect);
                Assert.InRange(portions, 1, 5);
                Assert.True(meal.Edible && meal.Main > 0 && Data.NameOf(new ItemStack(Rules.Makes.Index, 1, Meal: meal)).Length is > 3 and < 45);
                count++;
            }
        }
        float Share(Grade g) => grades.GetValueOrDefault(g) / (float)count;
        string shares = string.Join(", ", grades.OrderBy(g => g.Key).Select(g => $"{g.Key} {100f * g.Value / count:0.0}%"));
        Assert.True(Share(Grade.Perfect) is > 0.001f and < 0.05f, shares);
        Assert.True(Share(Grade.Splendid) is > 0.02f and < 0.15f, shares);
        Assert.True(Share(Grade.Plain) + Share(Grade.Good) is > 0.4f and < 0.85f, shares);
        Assert.True(Share(Grade.Ruined) < 0.15f, shares);
        // No two are alike.
        Assert.True(meals.Count > count / 3, $"{meals.Count} different ones out of {count}");
        Assert.Equal(Enum.GetValues<Effect>().Length, effects.Count);
    }

    [Fact]
    public void Someone_who_knows_their_kitchen_does_much_better_than_someone_who_does_not()
    {
        for (ulong secret = 1; secret <= 6; secret++)
        {
            var kitchen = new Kitchen(secret, Rules);
            string[] common = ["berries", "mushroom", "root", "herb", "grain", "raw_meat", "trout"];
            var tries = new List<Grade>();
            foreach (string a in common)
                foreach (string b in common.Where(b => string.CompareOrdinal(a, b) < 0))
                    foreach (string mix in new[] { $"{a} {b}", $"{a} {a} {b}", $"{a} {b} {b}", $"{a} {a} {a} {b}" })
                        tries.Add(Cook(kitchen, Pan, mix).Meal.Grade);
            // With just the common foods and a pan, in every world
            Assert.True(tries.Max() >= Grade.Splendid, $"the best in world {secret} is {tries.Max()}");
            Assert.True(tries.Min() <= Grade.Poor, $"the worst in world {secret} is {tries.Min()}");
        }
    }

    [Fact]
    public void Raw_and_burnt_food_is_bad()
    {
        var kitchen = new Kitchen(3, Rules);
        var right = Cook(kitchen, Pan, "root root").Meal;
        Meal raw = Cook(kitchen, Pan, "root root", done: 0.3f).Meal, burnt = Cook(kitchen, Pan, "root root", done: 2.5f).Meal;
        Assert.True(right.Food > raw.Food && right.Food > burnt.Food);
        Assert.Equal((Grade.Ruined, Grade.Ruined, Effect.Queasy), (raw.Grade, burnt.Grade, burnt.Effect));
        // One burnt piece spoils more than its own share.
        var root = Item("root");
        int good = (int)(kitchen.SecondsOf(root) * 11f);
        Assert.True(kitchen.Serve(Pan, 0, [(root, good), (root, good), (root, good), (root, good * 3)]).Meal.Grade < kitchen.Serve(Pan, 0, [(root, good), (root, good), (root, good), (root, good)]).Meal.Grade);
        // Nobody should eat meat that is raw inside.
        for (ulong secret = 1; secret < 10; secret++)
            Assert.Equal(Effect.Queasy, Cook(new Kitchen(secret, Rules), Pan, "raw_meat", done: 0.5f).Meal.Effect);
        Assert.Equal([Stage.Raw, Stage.Browning, Stage.Done, Stage.Dark, Stage.Burnt], new[] { 0.1f, 0.6f, 1.1f, 1.7f, 2.3f }.Select(d => kitchen.StageOf(root, (int)(kitchen.SecondsOf(root) * d * 10f))));
    }

    [Fact]
    public void Dishes_are_named_after_what_is_in_them()
    {
        string Name(Grade grade, Style style, string main, string side = "") =>
            Data.NameOf(new ItemStack(Rules.Makes.Index, 1, Meal: new Meal(10, 0, Grade: grade, Style: style, Main: (ushort)(Item(main).Index + 1), Side: (ushort)(side == "" ? 0 : Item(side).Index + 1))));
        Assert.Equal("Splendid trout and root stew", Name(Grade.Splendid, Style.Stew, "trout", "root"));
        Assert.Equal("Fried meat with berry", Name(Grade.Plain, Style.Fried, "raw_meat", "berries"));
        Assert.Equal("Ruined berry porridge", Name(Grade.Ruined, Style.Stew, "grain", "berries"));
        Assert.Equal("Perfect herb tea", Name(Grade.Perfect, Style.Soup, "herb"));
        Assert.Equal("Mixed food", Data.NameOf(new ItemStack(Rules.Makes.Index, 1, Meal: new Meal(10, 0))));
    }

    [Fact]
    public void Meals_only_stack_with_the_same()
    {
        var kitchen = new Kitchen(1, Rules);
        var pack = new Pack(Data);
        ItemStack Of(string foods) => new(Rules.Makes.Index, 1, Meal: Cook(kitchen, Pan, foods).Meal);
        pack.Add(Of("root herb"));
        pack.Add(Of("root herb"));
        pack.Add(Of("root root herb"));
        Assert.Equal([2, 1], pack.Slots.Where(s => !s.Empty).Select(s => (int)s.Count));
        Assert.True(pack.Move(0, 1, 2));
        Assert.Equal(Of("root root herb"), pack.Slots[0]);
        var w = new PacketWriter();
        pack.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(pack.Slots, Shared.Items.Pack.Read(ref r, Data)!.Slots);
        Assert.True(r.Complete);
    }

    // --- At the fire ----------------------------------------------------------------------------

    [Fact]
    public void Food_that_is_thrown_into_a_pan_cooks_until_someone_serves_it()
    {
        var (w, ann, fire) = AtFire("pan");
        var bob = w.Join("Bob");
        Assert.Equal((0, true), (Has(ann, "pan"), ann.Objects[fire].Pot is { Bare: true }));
        Give(w, ann, ("root", 5));
        Put(w, ann, fire, "root", 5);
        // Only four fit.
        Assert.Equal((1, 4), (Has(ann, "root"), ann.Objects[fire].Pot!.In.Count));
        Assert.All(bob.Objects[fire].Pot!.In, f => Assert.Equal((Item("root").Index, Stage.Raw), f));
        float seconds = w.Server.Objects!.Kitchen!.SecondsOf(Item("root")) / 1.4f;
        w.Run((int)(30 * seconds * 1.15f) - 30);
        Assert.All(bob.Objects[fire].Pot!.In, f => Assert.Equal(Stage.Done, f.Stage));
        // Anyone can take some, and then it cooks no further.
        TakeOff(w, bob, fire);
        var first = MealOf(bob);
        Assert.Equal((1, Grade.None, Style.Fried), (first.Count, first.Meal.Grade & Grade.None, first.Meal.Style));
        w.Run(30 * 120);
        Assert.Equal(first, ann.Objects[fire].Pot!.Ready);
        // Nothing goes in while there is something left to serve.
        Put(w, ann, fire, "root");
        Assert.Equal(1, Has(ann, "root"));
        TakeOff(w, ann, fire);
        Assert.Equal((first, true), (MealOf(ann), ann.Objects[fire].Pot!.Bare));
        TakeOff(w, ann, fire);
        Assert.Equal((1, true), (Has(ann, "pan"), ann.Objects[fire].Pot == null));
    }

    [Fact]
    public void A_pot_holds_water_which_boils_away()
    {
        var (w, ann, fire) = AtFire("pot");
        Give(w, ann, ("root", 2), ("water_flask", 1));
        Put(w, ann, fire, "water_flask", 2);
        Put(w, ann, fire, "root", 2);
        Assert.Equal((2, 2), (ann.Objects[fire].Pot!.Sips, (int)ann.Pack.Slots[SlotOf(ann, "water_flask")].Wear));
        // Done food keeps well in water, but not for ever.
        w.Run(30 * 70);
        Assert.Equal(1, ann.Objects[fire].Pot!.Sips);
        Assert.All(ann.Objects[fire].Pot!.In, f => Assert.Equal(Stage.Done, f.Stage));
        w.Run(30 * 100);
        Assert.Equal(0, ann.Objects[fire].Pot!.Sips);
        Assert.Contains(ann.Objects[fire].Pot!.In, f => f.Stage is Stage.Dark or Stage.Burnt);
        // An empty flask adds nothing, and a pan takes no water.
        Put(w, ann, fire, "water_flask", 3);
        Assert.Equal((2, 4), (ann.Objects[fire].Pot!.Sips, (int)ann.Pack.Slots[SlotOf(ann, "water_flask")].Wear));
    }

    [Fact]
    public void Nothing_cooks_without_fire_and_nobody_reaches_through_walls()
    {
        var (w, ann, fire) = AtFire("pan");
        Give(w, ann, ("root", 5), ("stone", 2), ("pot", 1));
        Put(w, ann, fire, "stone");
        Put(w, ann, fire, "pot");
        w.Ground.Wall = (_, _) => true;
        Put(w, ann, fire, "root");
        TakeOff(w, ann, fire);
        w.Ground.Wall = null;
        var at = ann.Confirmed.Position;
        ann.Teleport(at.X + 8f, at.Z);
        w.Run(10);
        Put(w, ann, fire, "root");
        TakeOff(w, ann, fire);
        ann.Teleport(at.X, at.Z);
        w.Run(10);
        Assert.Equal((5, 2, 1, 0), (Has(ann, "root"), Has(ann, "stone"), Has(ann, "pot"), Has(ann, "pan")));
        Assert.True(ann.Objects[fire].Pot!.Bare);
        w.Server.Objects!.SetBurning(fire, 0);
        Put(w, ann, fire, "root");
        w.Run(30 * 60);
        Assert.Equal([(Item("root").Index, Stage.Raw)], ann.Objects[fire].Pot!.In);
    }

    [Fact]
    public void Food_that_is_dropped_over_a_pot_falls_in()
    {
        var (w, ann, fire) = AtFire("pan");
        var over = ann.Objects[fire].Latest.Position + new Vector3(0.2f, 0.6f, 0.1f);
        w.Server.Objects!.Drop(over, [new ItemStack(Item("root").Index, 3)], default);
        w.Run(4);
        Assert.Equal(3, ann.Objects[fire].Pot!.In.Count);
        w.Server.Objects.Drop(over, [new ItemStack(Item("root").Index, 3)], default);
        w.Server.Objects.Drop(over, [new ItemStack(Item("stone").Index, 1)], default);
        w.Run(4);
        Assert.Equal(4, ann.Objects[fire].Pot!.In.Count);
        Assert.Equal([1, 2], ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).Select(o => (int)o.Items.Count).Order());
    }

    [Fact]
    public void Nobody_serves_or_takes_anything_else_than_they_saw()
    {
        var (w, ann, fire) = AtFire("pan");
        var bob = w.Join("Bob");
        Give(w, ann, ("root", 2));
        // Bob means the empty pan.
        ann.PutOn(fire, SlotOf(ann, "root"));
        TakeOff(w, bob, fire);
        Assert.Equal((0, 0, 1), (Has(bob, "pan"), Has(bob, "meal"), ann.Objects[fire].Pot!.In.Count));
        ann.TakeOff(fire);
        TakeOff(w, bob, fire);
        Assert.Equal((1, 0, 0, true), (Has(ann, "meal"), Has(bob, "meal"), Has(bob, "pan"), ann.Objects[fire].Pot!.Bare));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(20, true)]
    public void A_pot_is_left_behind_when_its_fire_is_gone(int seconds, bool begun)
    {
        var (w, ann, fire) = AtFire("pot");
        Give(w, ann, ("root", 2), ("stone_hammer", 1));
        Put(w, ann, fire, "root", 2);
        w.Run(30 * seconds);
        ann.Hold(SlotOf(ann, "stone_hammer"));
        w.Run(4);
        ann.TakeBench(fire);
        w.Run(40);
        Assert.False(ann.Objects.ContainsKey(fire));
        var bag = Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop);
        var lies = w.Server.Objects!.ContentsOf(bag.Id)!;
        Assert.Equal((2, new ItemStack(Item("pot").Index, 1)), (lies.Count, lies[0]));
        // Whatever has begun to cook can't be had back.
        if (begun)
            Assert.Equal((Item("meal").Index, Style.Baked), (lies[1].Item, lies[1].Meal.Style));
        else
            Assert.Equal(new ItemStack(Item("root").Index, 2), lies[1]);
    }

    [Fact]
    public void Pots_meals_and_the_taste_of_the_world_are_still_there_after_a_restart()
    {
        string path = Path.Combine(_folder, "cook.db");
        ItemStack meal;
        IReadOnlyList<(ushort, Stage)> left;
        float taste;
        using (var store = new SqliteWorldStore(path))
        {
            var (w, ann, fire) = AtFire("pot", store);
            Give(w, ann, ("mushroom", 4), ("herb", 2), ("root", 1), ("water_flask", 1));
            Put(w, ann, fire, "mushroom", 4);
            w.Run(30 * 12);
            TakeOff(w, ann, fire);
            TakeOff(w, ann, fire);
            meal = MealOf(ann);
            Assert.Equal(2, meal.Count);
            Put(w, ann, fire, "water_flask");
            Put(w, ann, fire, "root");
            w.Run(30 * 25);
            Put(w, ann, fire, "herb");
            left = ann.Objects[fire].Pot!.In;
            Assert.Equal([Stage.Browning, Stage.Raw], left.Select(f => f.Item2));
            w.Server.VitalsOf(ann.LocalId, new Vitals { Effect = Effect.Strong, EffectFor = 500f, Strength = 3 });
            taste = w.Server.Objects!.Kitchen!.SecondsOf(Item("carp"));
            w.Server.SaveNow();
            Assert.NotEqual(0UL, store.Load().Kitchen);
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = new LivingTests.World(LivingTests.In("Meadow"), Data, store);
            var ann = w.Join("Ann");
            w.Run(5);
            Assert.Equal(meal, MealOf(ann));
            var pot = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Campfire).Pot!;
            Assert.Equal((1, Item("pot").Index), (pot.Sips, pot.Vessel));
            Assert.Equal(left, pot.In);
            Assert.Equal((Effect.Strong, 3), (ann.Vitals!.Value.Effect, (int)ann.Vitals.Value.Strength));
            Assert.Equal(taste, w.Server.Objects!.Kitchen!.SecondsOf(Item("carp")));
        }
    }

    [Fact]
    public void Meals_from_before_there_were_pots_still_load()
    {
        var old = new SavedStack(0, "meal", 2, 0, new SavedMeal("ember_roots", 39, 3, Effect.Warming, 9)).ToStack(Data);
        Assert.Equal("Mixed food", Data.NameOf(old));
        Assert.Equal(new Meal(39, 3, Effect.Warming, 9, 2), old.Meal);
        Assert.Throws<InvalidDataException>(() => new SavedStack(0, "meal", 2, 0, new SavedMeal("", 139, 3, Effect.Warming, 9)).ToStack(Data));
    }

    // --- What it does ---------------------------------------------------------------------------

    private static Meal With(Effect effect, int minutes, byte strength = 2) => new(10, 0, effect, (byte)minutes, strength, Grade.Good);

    private static Vitals After(Vitals v, Meal meal)
    {
        v.Eat(meal);
        return v;
    }

    [Fact]
    public void Some_meals_heal_faster_but_not_right_after_a_blow()
    {
        var v = new Vitals();
        v.Hurt(60f, 10f);
        var plain = v;
        v = After(v, With(Effect.Healing, 9));
        void Pass(ref Vitals who) => who.Pass(1f, 0f, Data.Living!, Rules.Hastens(who.Effect, who.Strength));
        for (int i = 0; i < 10; i++)
            Pass(ref v);
        Assert.Equal(40f, v.Health);
        for (int i = 0; i < 40; i++)
        {
            Pass(ref v);
            plain.Pass(1f, 0f, Data.Living!);
        }
        Assert.Equal(40f + 40f * Rules.Heals / 3f, v.Health, 0.1f);
        Assert.InRange(plain.Health, 49f, 51f);
        // Nothing heals someone queasy.
        var ill = After(new Vitals { Health = 50f }, With(Effect.Queasy, 3));
        for (int i = 0; i < 60; i++)
            Pass(ref ill);
        Assert.Equal(50f, ill.Health);
    }

    [Fact]
    public void Effects_run_out_and_the_newest_replaces_the_last()
    {
        var v = After(new Vitals(), With(Effect.Warming, 6));
        Assert.Equal((Effect.Warming, 360f), (v.Effect, v.EffectFor));
        // Food without an effect leaves it alone. Of the same kind, the stronger and then the longer counts.
        v = After(v, new Meal(10, 0));
        v = After(After(v, With(Effect.Warming, 12)), With(Effect.Warming, 6));
        Assert.Equal((Effect.Warming, 720f), (v.Effect, v.EffectFor));
        v = After(v, With(Effect.Warming, 20, 1));
        Assert.Equal((720f, 2), (v.EffectFor, (int)v.Strength));
        v = After(v, With(Effect.Warming, 4, 3));
        Assert.Equal((240f, 3), (v.EffectFor, (int)v.Strength));
        v = After(v, With(Effect.Cooling, 6));
        Assert.Equal((Effect.Cooling, 360f), (v.Effect, v.EffectFor));
        for (int i = 0; i < 359; i++)
            v.Pass(1f, 0f, Data.Living!);
        Assert.Equal(Effect.Cooling, v.Effect);
        v.Pass(1f, 0f, Data.Living!);
        Assert.Equal((Effect.None, 0f, 0), (v.Effect, v.EffectFor, (int)v.Strength));
    }

    [Fact]
    public void Someone_full_eats_only_what_still_helps_them()
    {
        var warm = With(Effect.Warming, 6);
        var v = new Vitals();
        Assert.False(v.Wants(new Meal(10, 0)));
        Assert.False(v.Wants(With(Effect.Queasy, 3)));
        Assert.True(v.Wants(warm));
        v.Eat(warm);
        Assert.False(v.Wants(warm));
        Assert.True(v.Wants(With(Effect.Warming, 6, 3)));
        Assert.False(v.Wants(With(Effect.Warming, 20, 1)));
        Assert.True(v.Wants(With(Effect.Tireless, 6)));
        v.Pass(90f, 0f, Data.Living!);
        v.Food = 100f;
        Assert.True(v.Wants(warm));
    }

    [Fact]
    public void Some_make_hunger_slower_or_faster_and_blows_stronger_or_weaker()
    {
        float Hunger(Effect effect)
        {
            var v = After(new Vitals(), With(effect, 20));
            for (int i = 0; i < 600; i++)
                v.Pass(1f, 0f, Data.Living!, 1f, Rules.Hungers(v.Effect, v.Strength));
            return 100f - v.Food;
        }
        float usual = Hunger(Effect.Cooling);
        Assert.Equal(usual * 0.6f, Hunger(Effect.Filling), 0.01f);
        Assert.Equal(usual * (3 * 2f + 7f) / 10f, new[] { 0 }.Select(_ => { var v = After(new Vitals(), With(Effect.Queasy, 3)); for (int i = 0; i < 600; i++) v.Pass(1f, 0f, Data.Living!, 1f, Rules.Hungers(v.Effect, v.Strength)); return 100f - v.Food; }).Single(), 0.05f);
        Assert.Equal((1.2f, 1f), (Rules.Strikes(Effect.Strong), Rules.Strikes(Effect.None)));
        Assert.Equal((0.8f, 1f), (Rules.Suffers(Effect.Sturdy), Rules.Suffers(Effect.Strong)));
        Assert.True(Rules.Strikes(Effect.Strong, 1) < Rules.Strikes(Effect.Strong, 2) && Rules.Strikes(Effect.Strong, 2) < Rules.Strikes(Effect.Strong, 3));
    }

    [Fact]
    public void A_warming_meal_helps_on_a_mountain_and_a_cooling_one_in_the_canyon()
    {
        foreach (var (place, effect, before, after) in new[] { ("Mountains", Effect.Warming, -0.8f, -0.3f), ("Canyon", Effect.Cooling, 0.9f, 0.4f), ("Canyon", Effect.Warming, 0.9f, 0.9f) })
        {
            var w = new LivingTests.World(LivingTests.In(place), Data);
            var ann = w.Join("Ann");
            w.Run(40);
            Assert.Equal(before, ann.Weather.Feels, 0.03f);
            w.Server.VitalsOf(ann.LocalId, After(new Vitals(), With(effect, 9)));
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
        w.Server.VitalsOf(ann.LocalId, After(new Vitals(), With(Effect.Tireless, 9)));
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
    [InlineData("\"perPortion\": 3", "\"perPortion\": 0")]
    [InlineData("\"perPortion\": 3", "\"perPortion\": 2")]
    [InlineData("\"mostMinutes\": 20", "\"mostMinutes\": 100")]
    [InlineData("\"sturdy\": 0.2", "\"sturdy\": 1")]
    [InlineData("\"warms\": 0.5,", "")]
    [InlineData(", \"cook\": { \"seconds\": 45, \"as\": \"root\" }", "")]
    [InlineData("\"seconds\": 45, \"as\": \"root\"", "\"seconds\": 0, \"as\": \"root\"")]
    [InlineData("\"sort\": \"meat\"", "\"sort\": \"stone\"")]
    [InlineData("\"most\": 4 }", "\"most\": 0 }")]
    public void Mistakes_in_the_files_are_refused(string right, string wrong)
    {
        Assert.Contains(right, Data.RulesText + Data.ItemsText);
        string Changed(string text) => text.Replace(right, wrong);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Changed(Data.ItemsText), Changed(Data.RulesText), Data.RecipesText, Data.PiecesText));
    }
}
