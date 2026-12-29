using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What only the vaults hold: things better than any that can be made, and essences that make people better for good.</summary>
public sealed class RelicTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static Vector3 Field => CombatTests.Field;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-relic").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;
    private static ItemKind Relic(string id, Trait traits) => Data.KindOf(new ItemStack(Item(id).Index, 1, Traits: traits));

    private static ClientSession Join(Session s, string name, params (string Item, int Count)[] things)
    {
        var c = s.Join(name);
        Give(s, c, things);
        return c;
    }

    private static void Give(Session s, ClientSession c, params (string Item, int Count)[] things)
    {
        foreach (var (item, count) in things)
            c.GiveItem(Item(item).Index, count);
        s.Run(10);
    }

    private static int SlotOf(ClientSession c, string item) => c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(item).Index);

    private static void Absorb(Session s, ClientSession c, string item, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            c.Absorb(SlotOf(c, item));
            s.Run((int)Vitals.EatTicks + 5);
        }
    }

    [Fact]
    public void Each_trait_makes_one_thing_better()
    {
        var rules = Data.Traits!;
        Assert.Equal((30, "Sharp stone sword"), (Relic("stone_sword", Trait.Sharp).Weapon!.Damage, Relic("stone_sword", Trait.Sharp).Name));
        Assert.Equal(0.6f, Relic("stone_sword", Trait.Quick).Weapon!.Seconds, 3);
        Assert.Equal((30, 0.8f), (Relic("bow", Trait.Taut).Bow!.Damage, Relic("bow", Trait.Quick).Bow!.Seconds));
        Assert.Equal(0.46f, Relic("scale_vest", Trait.Tough).Armor, 3);
        Assert.Equal(rules.Warm, Relic("scale_vest", Trait.Warm).Warmth);
        Assert.Equal((10f, 200), (Relic("silk_glider", Trait.Soaring).Glide, Relic("silk_glider", Trait.Lasting).Uses));
        var both = Relic("scale_vest", Trait.Light | Trait.Tough);
        Assert.Equal((4500, 0.46f, "Tough, light stone scale vest"), (both.Grams, MathF.Round(both.Armor, 3), both.Name));
        // Nothing else changes, and what doesn't suit does nothing.
        Assert.Equal(Item("scale_vest"), both with { Grams = 9000, Armor = 0.4f, Name = "Stone scale vest" });
        Assert.Equal(Item("scale_vest"), Relic("scale_vest", Trait.Soaring | Trait.Sharp));
        Assert.Equal(Item("stone"), Relic("stone", (Trait)255));
        Assert.All(Data.Items, k => Assert.All(TraitRules.For(k), t => Assert.NotEqual(k, Relic(k.Id, t) with { Name = k.Name })));
    }

    [Fact]
    public void Relics_stay_what_they_are_in_messages_and_saves()
    {
        var w = new PacketWriter();
        var pack = new Pack(Data) { Strength = 12 };
        for (int i = 0; i < 8; i++)
            pack.Restore(i, new ItemStack(Item("scale_vest").Index, 1, (ushort)(i * 40), Traits: (Trait)(1 << i)));
        pack.Restore(9, new ItemStack(Item("stone").Index, 20));
        w.Begin(MessageType.Pack);
        pack.Write(w);
        var r = new PacketReader(w.Span[1..]);
        var read = Pack.Read(ref r, Data)!;
        Assert.True(r.Complete);
        Assert.Equal(pack.All, read.All);
        Assert.Equal((pack.Grams, pack.MaxGrams, pack.ComfortGrams), (read.Grams, read.MaxGrams, read.ComfortGrams));

        string path = Path.Combine(_folder, "world.db");
        var meal = new ItemStack(Data.Cooking!.Makes.Index, 2, Meal: new Meal(20, 5, Effect.Warming, 9, 2, Grade.Good, Style.Stew, (ushort)(Item("trout").Index + 1), (ushort)(Item("root").Index + 1)));
        pack.Restore(10, meal);
        pack.Restore(11, new ItemStack(Item("bow").Index, 1, 7, Traits: Trait.Taut | Trait.Quick | Trait.Lasting));
        var powers = new Powers(1, 0, 3, 250, 0);
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges();
            changes.Players.Add(new PlayerRecord("Ann", 0, new MoveState(), float.NaN, SavedStack.From(pack, Data), Powers: powers));
            changes.Players.Add(new PlayerRecord("Ben", 0, new MoveState(), float.NaN, []));
            store.Save(changes);
        }
        using var again = new SqliteWorldStore(path);
        var ann = again.Load().Players.Single(p => p.Name == "Ann");
        Assert.Equal(pack.All, SavedStack.ToPack(ann.Pack, Data).All);
        Assert.Equal(powers, ann.Powers);
        Assert.Equal(default, again.Load().Players.Single(p => p.Name == "Ben").Powers);
    }

    [Fact]
    public void Every_vault_holds_one_essence_and_relics_with_traits_that_suit_them()
    {
        var found = new Dictionary<ushort, int>();
        int one = 0, two = 0;
        for (uint i = 0; i < 4000; i++)
        {
            var dice = new Dice(i);
            Assert.All(Data.Treasure!.Ruins.Fill(ref dice), s => Assert.True(s.Traits == Trait.None && Data.Items[s.Item].Grants == null));
            var inside = Data.Treasure.Vault.Fill(ref dice);
            Assert.Equal(Data.Treasure.Vault.Picks, inside.Select(s => s.Item).Distinct().Count());
            foreach (var stack in inside)
            {
                var suits = TraitRules.For(Data.Items[stack.Item]);
                var has = suits.Where(t => (stack.Traits & t) != 0).ToList();
                Assert.Equal(stack.Traits, has.Aggregate(Trait.None, (a, t) => a | t));
                Assert.InRange(has.Count, suits.Count > 0 ? 1 : 0, 2);
                one += has.Count == 1 ? 1 : 0;
                two += has.Count == 2 ? 1 : 0;
            }
            var essence = Assert.Single(Data.Treasure.Essences.Fill(ref dice));
            Assert.Equal(1, essence.Count);
            Assert.NotNull(Data.Items[essence.Item].Grants);
            found[essence.Item] = found.GetValueOrDefault(essence.Item) + 1;
        }
        Assert.InRange(two / (float)(one + two), Data.Traits!.Second - 0.03f, Data.Traits.Second + 0.03f);
        Assert.Equal(5, found.Count);
        Assert.All(found.Values, n => Assert.InRange(n, 700, 900));
    }

    [Fact]
    public void Blows_go_by_what_the_relics_of_both_can_do()
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben");
        ann.GiveItem(Item("stone_sword").Index, 1, Trait.Sharp | Trait.Quick);
        ben.GiveItem(Item("scale_vest").Index, 1, Trait.Tough);
        s.Run(10);
        ben.Wear(0);
        ben.Teleport(Field.X + 1.5f, Field.Z);
        s.Run(30);
        Assert.Equal(18, ann.Predicted.SwingTicks);
        Assert.Equal(Item("stone_sword").Index, ben.Entities[ann.LocalId].Held);
        var hurt = new List<int>();
        ben.Hurt += (_, amount, _) => hurt.Add(amount);
        bool held = false;
        s.Control = c =>
        {
            Vector3 to = (c == ann ? ben : ann).Predicted.Position - c.Predicted.Position;
            return (0f, 0f, MathF.Atan2(-to.X, -to.Z), c == ann && held ? Buttons.Attack : Buttons.None);
        };
        held = true;
        s.Run(3);
        held = false;
        s.Run(30);
        Assert.Equal([(int)MathF.Ceiling(30 * 1.2f * 0.54f)], hurt);
        Assert.Equal((1, 1), (ann.Pack.Slots[0].Wear, ben.Pack.Worn[1].Wear));
    }

    [Fact]
    public void Relics_can_be_repaired_but_are_never_used_up()
    {
        var pack = new Pack(Data);
        pack.Add(new ItemStack(Item("glider").Index, 1, Traits: Trait.Lasting));
        Assert.Equal(0, pack.CountOf(Item("glider").Index));
        pack.Add(new ItemStack(Item("glider").Index, 1));
        Assert.Equal(1, pack.CountOf(Item("glider").Index));
        pack.Spend(Item("glider").Index, 1);
        Assert.Equal(Trait.Lasting, pack.Slots.Single(s => !s.Empty).Traits);
        // Twice as many uses, and half of them gone costs a quarter of a new one, like for any other.
        for (int i = 0; i < 40; i++)
            Assert.False(pack.Use(0));
        Assert.Equal(Crafting.RepairCost(Data, new ItemStack(Item("glider").Index, 1, 20)), Crafting.RepairCost(Data, pack.Slots[0]));
        Assert.NotEmpty(Crafting.RepairCost(Data, pack.Slots[0]));
        pack.Mend(0);
        Assert.Equal((0, Trait.Lasting), (pack.Slots[0].Wear, pack.Slots[0].Traits));
    }

    [Fact]
    public void Essences_help_less_and_less_and_never_beyond_the_ceiling()
    {
        var rules = Data.Powers!;
        Assert.Equal(0.05f, rules.After(1), 3);
        int most = 0;
        for (; rules.Helps(most); most++)
        {
            Assert.True(rules.After(most + 1) > rules.After(most));
            Assert.True(most == 0 || rules.After(most + 1) - rules.After(most) < rules.After(most) - rules.After(most - 1));
        }
        Assert.InRange(most, 10, 30);
        Assert.InRange(rules.After(most), 0.28f, rules.Ceiling);
        Assert.True(rules.After(byte.MaxValue) <= rules.Ceiling);
        foreach (var power in Enum.GetValues<Power>())
        {
            Assert.Equal(1, default(Powers).With(power, 1)[power]);
            Assert.Equal(30, default(Powers).With(power, 255).Percent(power, rules));
            Assert.Single(Data.Items, i => i.Grants == power);
        }
        Assert.Equal(0, new Powers(9, 9, 9, 9, 9).Percent(Power.Health, null));
        Assert.Throws<InvalidDataException>(() => Powers.Parse("Flying=3"));
        Assert.Throws<InvalidDataException>(() => Powers.Parse("Health=300"));
    }

    [Fact]
    public void Each_essence_changes_what_someone_can_do()
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = Join(s, "Ann", ("essence_health", 2), ("essence_stamina", 2), ("essence_running", 2), ("essence_gliding", 2), ("essence_carrying", 2), ("glider", 1)), ben = Join(s, "Ben");
        var said = new List<Power>();
        ann.Strengthened += said.Add;
        Assert.Equal((100f, 100f, 60), (ann.Vitals!.Value.Most, ann.Vitals.Value.Health, ann.Predicted.Glider));
        foreach (string id in new[] { "health", "stamina", "running", "gliding", "carrying" })
            Absorb(s, ann, "essence_" + id, 2);
        Assert.Equal(new Powers(2, 2, 2, 2, 2), ann.Powers);
        Assert.Equal(10, said.Count);
        Assert.Equal((109f, 109f), (ann.Vitals!.Value.Most, ann.Vitals.Value.Health));
        s.Run(60);
        Assert.Equal((3270, 65), (ann.Predicted.Stamina, ann.Predicted.Glider));
        Assert.Equal((Data.Pack.MaxGrams * 109 / 100, Data.Pack.ComfortGrams * 109 / 100), (ann.Pack.MaxGrams, ann.Pack.ComfortGrams));
        Assert.Equal((Data.Pack.MaxGrams, 3000), (ben.Pack.MaxGrams, ben.Predicted.Stamina));
        Assert.Equal(-1, SlotOf(ann, "essence_health"));
        // Side by side, one gets ahead.
        s.Control = _ => (0f, 1f, 0f, Buttons.Sprint);
        s.Run(30);
        float a = ann.Predicted.Position.Z, b = ben.Predicted.Position.Z;
        s.Run(60);
        Assert.Equal(1.09f, (ann.Predicted.Position.Z - a) / (ben.Predicted.Position.Z - b), 2);
    }

    [Fact]
    public void Nobody_gets_two_powers_for_one_essence_or_wastes_any()
    {
        var s = new Session(Field, data: Data);
        var ann = Join(s, "Ann", ("essence_running", 1), ("stone", 2));
        for (int i = 0; i < 6; i++)
            ann.Absorb(0);
        s.Run(60);
        Assert.Equal(new Powers(0, 0, 1, 0, 0), ann.Powers);
        ann.Absorb(SlotOf(ann, "stone"));
        s.Run(20);
        Assert.Equal((2, new Powers(0, 0, 1, 0, 0)), (ann.Pack.CountOf(Item("stone").Index), ann.Powers));
        int left = 0;
        while (ann.Gains(Power.Running))
        {
            Give(s, ann, ("essence_running", 2));
            Absorb(s, ann, "essence_running");
            left++;
        }
        // As many are left over as were given too many. One more does nothing, and stays.
        Assert.Equal(left, ann.Pack.CountOf(Item("essence_running").Index));
        Absorb(s, ann, "essence_running", 2);
        Assert.Equal((left, left + 1), (ann.Pack.CountOf(Item("essence_running").Index), ann.Powers.Running));
        Assert.InRange(ann.Predicted.Fleet, 28, 30);
    }

    [Fact]
    public void Powers_outlast_death_sleep_and_restarts_and_nothing_is_doubled()
    {
        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Field, store, Data);
            var ann = Join(s, "Ann", ("essence_health", 5));
            Absorb(s, ann, "essence_health", 2);
            s.Server.SaveNow();
            // Whatever happens after a save is gone as a whole if the server is killed now.
            Absorb(s, ann, "essence_health");
            Assert.Equal(3, ann.Powers.Health);
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Field, store, Data);
            var ann = Join(s, "Ann");
            Assert.Equal((2, 3), (ann.Powers.Health, ann.Pack.CountOf(Item("essence_health").Index)));
            Assert.Equal((109f, 109f), (ann.Vitals!.Value.Most, ann.Vitals.Value.Health));
            Absorb(s, ann, "essence_health", 3);
            DeathCause? died = null;
            ann.Died += (cause, _) => died = cause;
            s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 0.01f, Food = 0f, Water = 0f });
            s.Run(60);
            Assert.NotNull(died);
            Assert.Equal((5, 118f, 118f), (ann.Powers.Health, ann.Vitals!.Value.Most, ann.Vitals.Value.Health));
            s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 110f });
            s.Clients.Clear();
            s.Net.ServerEnd.Disconnect(0, "");
            s.Run(30);
            Assert.Equal(1, s.Server.SleeperCount);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Field, store, Data);
            s.Run(30);
            Assert.Equal(1, s.Server.SleeperCount);
            var ann = Join(s, "Ann");
            Assert.Equal((5, 0, 118f), (ann.Powers.Health, ann.Pack.CountOf(Item("essence_health").Index), ann.Vitals!.Value.Most));
            Assert.InRange(ann.Vitals.Value.Health, 109f, 113f);
        }
    }

    [Fact]
    public void More_health_does_not_make_deadly_falls_harmless()
    {
        var rules = Data.Combat!;
        var v = Vitals.Fresh(130f);
        v.Hurt(v.Share(rules.FallHarm(Locomotion.MaxFallSpeed)), 5f);
        Assert.True(v.Dead);
        v = Vitals.Fresh(130f);
        v.Hurt(100f, 0f);
        Assert.False(v.Dead);
        for (int i = 0; i < 1200; i++)
            v.Pass(1f, 0f, Data.Living!);
        Assert.Equal(130f, v.Health);
        v.Grow(115f);
        Assert.Equal(115f, v.Health);
    }

    [Theory]
    [InlineData(6.6f, false)]
    [InlineData(7.6f, true)]
    public void The_same_falls_throw_down_the_healthy_and_everyone_else(float height, bool thrown)
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = Join(s, "Ann", ("essence_health", 10)), ben = Join(s, "Ben");
        Absorb(s, ann, "essence_health", 10);
        Assert.Equal(125f, ann.Vitals!.Value.Most);
        var hurt = new Dictionary<ClientSession, int>();
        var down = new HashSet<ClientSession>();
        foreach (var c in s.Clients)
        {
            c.Hurt += (_, amount, _) => hurt[c] = amount;
            s.Server.MoveTo(c.LocalId, c.Predicted.Position + new Vector3(0f, height, 0f));
        }
        for (int i = 0; i < 90; i++)
        {
            s.Run(1);
            down.UnionWith(s.Clients.Where(c => c.Confirmed.Down > 0));
        }
        Assert.Equal(2, hurt.Count);
        Assert.Equal(1.25f, hurt[ann] / (float)hurt[ben], 1);
        Assert.Equal(thrown ? 2 : 0, down.Count);
    }

    [Theory]
    [InlineData("rules", "\"soaring\": 0.25", "\"soaring\": 3", "soaring")]
    [InlineData("rules", "\"ceiling\": 0.3", "\"ceiling\": 3", "ceiling")]
    [InlineData("rules", "\"least\": 5, \"most\": 9, \"chance\": 20", "\"least\": 5, \"most\": 9, \"chance\": 20, \"relic\": true", "cloud_silk")]
    [InlineData("rules", "\"item\": \"essence_health\"", "\"item\": \"essence_luck\"", "essence_luck")]
    [InlineData("items", "\"grants\": \"health\"", "\"grants\": \"luck\"", "essence_health")]
    [InlineData("items", "\"grants\": \"health\"", "\"grants\": \"health\", \"food\": 3", "essence_health")]
    public void Wrong_treasure_is_refused(string file, string find, string replace, string reason)
    {
        string At(string name) => LivingTests.At(name + ".json");
        string Text(string name) => name == file ? At(name).Replace(find, replace) : At(name);
        Assert.Contains(find, At(file));
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GameData.Parse(Text("items"), Text("rules"), At("recipes"), At("pieces"))).Message);
    }
}
