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

/// <summary>Strange fruits, and what they teach.</summary>
public sealed class GiftTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static GiftRules Rules => Data.Gifts!;
    private static Vector3 Field => CombatTests.Field;
    private static ItemKind Fruit => Data.Find("strange_fruit")!;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-gift").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static Gift A(Spell deed, Way way = Way.Quick, Price price = Price.Breath, Flaw flaw = Flaw.Noise) => new(deed, way, price, flaw, 128, 128, 0, 0);

    /// <summary>Lets someone call on their power once, and then time pass.</summary>
    private static void Use(Session s, ClientSession who, int ticks, float x = 0f, float y = 0f, float yaw = 0f)
    {
        int t = 0;
        s.Control = c => c != who ? (0f, 0f, 0f, Buttons.None) : (x, y, yaw, t++ is 2 or 3 ? Buttons.Gift : Buttons.None);
        s.Run(ticks);
        s.Control = null;
    }

    private static (Session S, ClientSession Ann) With(Gift gift, bool predicts = true, int delay = 1, Vector3? at = null)
    {
        var s = new Session(at ?? Field, data: Data, delay: delay) { Predicts = predicts };
        var ann = s.Join("Ann");
        s.Server.Teach(ann.LocalId, gift);
        s.Run(20);
        return (s, ann);
    }

    [Fact]
    public void A_button_held_through_a_hiccup_is_not_pressed_again()
    {
        var (s, ann) = With(A(Spell.Quake));
        int uses = 0;
        s.Control = c => (0f, 0f, 0f, Buttons.Gift);
        s.Run(10);
        Assert.True(ann.Predicted.GiftWait > 0);
        // Its rest ends while nothing arrives from them, and they never let go.
        for (int round = 0; round < 60; round++)
        {
            s.Silent = round % 2 == 0 ? ann : null;
            int before = s.Server.StateOf(ann.LocalId)!.Value.GiftWait;
            for (int i = 0; i < 14; i++)
            {
                s.Run(1);
                int now = s.Server.StateOf(ann.LocalId)!.Value.GiftWait;
                uses += now > before ? 1 : 0;
                before = now;
            }
        }
        Assert.Equal(0, uses);
    }

    [Theory]
    [InlineData(0, 0.1f)]
    [InlineData(11, 0.8f)]
    [InlineData(12, 1.3f)]
    public void A_leap_is_only_off_by_the_time_a_hiccup_took(int silent, float most)
    {
        var (s, ann) = With(A(Spell.Leap));
        s.Control = c => (0f, 0f, 0f, Buttons.Gift);
        s.Run(3);
        s.Silent = silent > 0 ? ann : null;
        s.Run(silent);
        s.Silent = null;
        s.Run(25);
        TestContext.Current.TestOutputHelper?.WriteLine($"{silent}: {ann.LargestCorrection}");
        Assert.InRange(ann.LargestCorrection, 0f, most);
    }

    // --- What there is ------------------------------------------------------------------------

    [Fact]
    public void Every_power_is_sound_and_has_a_price_and_a_weakness()
    {
        var all = Gift.All.ToList();
        Assert.Equal(all.Count, all.Select(g => g.Same).Distinct().Count());
        Assert.Equal(Enum.GetValues<Spell>().Where(d => d is not (Spell.None or Spell.Toss or Spell.Thrust or Spell.Hexed)), all.Select(g => g.Deed).Distinct().Order());
        foreach (var some in all.Where(g => g.Flaw == Flaw.Noise))
            foreach (byte size in (byte[])[0, 255])
            {
                var gift = some with { Might = size, Reach = size };
                Assert.True(gift.Fine);
                var kind = gift.KindBy(Rules)!;
                // As far as hits allow for, and no longer than anyone would wait
                Assert.True(kind.Does != Spell.Blink || kind.Reach <= 10f, $"{gift} jumps {kind.Reach} m");
                // Never hardly better than a jump
                Assert.True(kind.Does != Spell.Leap || kind.Strength * kind.Strength / (2f * Locomotion.Gravity) is > 2.8f and < 9f, $"{gift} leaps with {kind.Strength}");
                Assert.InRange(kind.Rest, 0.5f, 125f);
                Assert.InRange(kind.Cost, 1, 60);
                // A second blow must never kill
                Assert.True(kind.Does != Spell.Bolt || kind.Strength * (gift.Way == Way.Echoing ? 2f : 1f) < 100f, $"{gift} does {kind.Strength}");
                Assert.NotEqual("", gift.Does(Rules));
                Assert.NotEqual("", gift.Weakness);
                Assert.DoesNotContain("  ", gift.Tells(Rules));
            }
    }

    [Fact]
    public void Nobody_gets_what_someone_else_has_until_nothing_is_left()
    {
        var random = new Random(3);
        // All but a few are taken already.
        var taken = Gift.All.ToList();
        int few = 25;
        for (int i = 0; i < few; i++)
            taken.RemoveAt(random.Next(taken.Count));
        for (int i = 0; i < few; i++)
        {
            var gift = Gift.Roll(taken, Rules, random.Next);
            Assert.True(gift.Fine);
            Assert.DoesNotContain(taken, g => g.Same == gift.Same);
            taken.Add(gift);
        }
        Assert.False(Gift.Roll(taken, Rules, random.Next).Made);
        // Within a nature, each deed is about as likely as any other.
        var first = Enumerable.Range(0, 20_000).Select(_ => Gift.Roll([], Rules, random.Next).Deed).CountBy(d => d).ToList();
        Assert.Equal(Deed.All.Count, first.Count);
        foreach (var nature in first.GroupBy(d => Deed.Of(d.Key)!.Nature))
            Assert.InRange(nature.Max(d => d.Value) / (double)nature.Min(d => d.Value), 1.0, 2.5);
    }

    [Fact]
    public void Fruits_look_different_lie_only_far_out_and_give_nothing_away()
    {
        int Fruits(LootTable table, bool far)
        {
            int all = 0;
            for (uint i = 0; i < 4000; i++)
            {
                var dice = new Dice(i);
                foreach (var stack in table.Fill(ref dice, Craftwork.Of(i, far), far).Where(f => Data.Items[f.Item].Fruit))
                {
                    all++;
                    Assert.True(stack.Find is { Fine: true, Form: BladeForm.Fruit } && Data.NameOf(stack) == "Strange fruit" && Data.KindOf(stack).Weapon == null);
                }
            }
            return all;
        }
        Assert.Equal(0, Fruits(Data.Treasure!.Ruins, false) + Fruits(Data.Treasure.Vault, false));
        Assert.InRange(Fruits(Data.Treasure.FarVault, true), 300, 1200);
        Assert.InRange(Fruits(Data.Treasure.FarRuins, true), 40, 400);
        var looks = Enumerable.Range(0, 1000).Select(i => { var dice = new Dice((uint)i); return Find.RollFruit(ref dice); }).ToList();
        Assert.InRange(looks.Distinct().Count(), 995, 1000);
    }

    [Fact]
    public void A_power_stays_what_it_is_in_messages_and_saves()
    {
        var powers = new Powers(1, 0, 3, 0, 0, new Gift(Spell.Quake, Way.Echoing, Price.Water, Flaw.Lightning, 7, 200, 3, 9));
        Assert.Equal(powers, Powers.Parse(powers.ToString()));
        Assert.Equal(new Powers(1, 0, 3, 0, 0), Powers.Parse("Health=1 Running=3"));
        Assert.Throws<InvalidDataException>(() => Powers.Parse("Gift=FF00000000000000"));
        var w = new PacketWriter();
        w.Begin(MessageType.Powers);
        powers.Write(w);
        var r = new PacketReader(w.Span[1..]);
        Assert.Equal(powers, Powers.Read(ref r));
        Assert.True(r.Complete);
        var state = new MoveState { Gift = Spell.Leap, GiftCost = 900, GiftReach = 130, GiftRest = 400, GiftTicks = 0, GiftWait = 317, GiftFor = 5, GiftHeld = true, GiftCharges = 3 | MoveState.Alone, GiftSpent = 2, Hex = Hex.Blind, HexFor = 33 };
        w.Begin(MessageType.Snapshot);
        state.Write(w);
        r = new PacketReader(w.Span[1..]);
        Assert.Equal(state, MoveState.Read(ref r));
        Assert.True(r.Complete);
    }

    // --- Eating -------------------------------------------------------------------------------

    [Fact]
    public void Whoever_eats_one_learns_one_thing_for_good_and_is_told_what()
    {
        string path = Path.Combine(_folder, "world.db");
        Gift ann, ben;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Field, store, Data);
            ClientSession a = s.Join("Ann"), b = s.Join("Ben");
            var learned = new List<Gift>();
            a.Learned += learned.Add;
            foreach (var c in new[] { a, b })
            {
                c.GiveItem(Fruit.Index, 1);
                c.GiveItem(Fruit.Index, 1);
                s.Run(10);
                c.Absorb(0);
                s.Run(20);
            }
            (ann, ben) = (a.Powers.Gift, b.Powers.Gift);
            Assert.True(ann.Fine && ben.Fine && ann.Same != ben.Same);
            Assert.Equal([ann], learned);
            Assert.Equal(1, a.Pack.Slots.Count(f => !f.Empty && f.Item == Fruit.Index));
            Assert.Equal(ann.Deed, a.Predicted.Gift);
            // Another one takes the place of the first.
            a.Absorb(1);
            s.Run(20);
            Assert.NotEqual(ann.Same, a.Powers.Gift.Same);
            Assert.Equal([ann, a.Powers.Gift], learned);
            ann = a.Powers.Gift;
            // Death takes it from nobody.
            s.Server.VitalsOf(a.LocalId, new Vitals { Health = 0.1f, Food = 0f, Water = 0f });
            int died = 0;
            a.Died += (_, _) => died++;
            s.Run(120);
            Assert.Equal(1, died);
            Assert.Equal((ann, ann.Deed), (a.Powers.Gift, a.Predicted.Gift));
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var later = new Session(Field, again, Data);
        // Nobody else gets theirs while they are away.
        Assert.Equal(ben, later.Join("Ben").Powers.Gift);
        Assert.Equal(ann, later.Join("Ann").Powers.Gift);
    }

    // --- Using it -----------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Jumps_and_leaps_need_no_corrections(int delay)
    {
        foreach (var deed in new[] { Spell.Blink, Spell.Leap, Spell.Feather, Spell.Stone })
        {
            var (s, ann) = With(A(deed), delay: delay);
            s.Run(30);
            int before = ann.Corrections;
            Vector3 begun = ann.Predicted.Position;
            float highest = 0f;
            for (int i = 0; i < 3; i++)
            {
                Use(s, ann, 10, y: 1f);
                for (int t = 0; t < 40; t++)
                {
                    s.Run(1);
                    highest = MathF.Max(highest, ann.Predicted.Position.Y - begun.Y);
                }
            }
            Assert.Equal(before, ann.Corrections);
            float far = Vector3.Distance(begun with { Y = 0f }, ann.Predicted.Position with { Y = 0f });
            Assert.True(deed switch { Spell.Blink => far > 5f, Spell.Leap => highest > 2f, _ => true }, $"{deed}: {far:0.0} m far and {highest:0.0} m high");
        }
    }

    [Theory]
    [InlineData(Price.Breath)]
    [InlineData(Price.Food)]
    [InlineData(Price.Water)]
    [InlineData(Price.Health)]
    public void Each_use_takes_what_it_says_and_then_needs_rest(Price price)
    {
        var (s, ann) = With(A(Spell.Gust, price: price));
        var seen = new List<Spell>();
        ann.SpellCast += (_, spell, _, _, _) => seen.Add(spell);
        var before = ann.Vitals!.Value;
        var kind = ann.GiftKind!;
        Use(s, ann, 12);
        var after = ann.Vitals!.Value;
        int cost = kind.Cost;
        Assert.Equal([Spell.Gust], seen);
        Assert.InRange(before.Food - after.Food, price == Price.Food ? cost : 0f, (price == Price.Food ? cost : 0f) + 1f);
        Assert.InRange(before.Water - after.Water, price == Price.Water ? cost : 0f, (price == Price.Water ? cost : 0f) + 1f);
        Assert.InRange(before.Health - after.Health, price == Price.Health ? cost : 0f, (price == Price.Health ? cost : 0f) + 1f);
        // Not again before it has rested
        Use(s, ann, 12);
        Assert.Single(seen);
        s.Run((int)(kind.Rest * SimConfig.TickRate));
        Use(s, ann, 12);
        Assert.Equal(2, seen.Count);
        // Nor without what it takes
        s.Run((int)(kind.Rest * SimConfig.TickRate));
        if (price == Price.Breath)
            s.Server.Exhaust(ann.LocalId);
        else
            s.Server.VitalsOf(ann.LocalId, new Vitals { Health = price == Price.Health ? 3f : 100f, Food = price == Price.Food ? 2f : 100f, Water = price == Price.Water ? 2f : 100f });
        s.Run(6);
        Use(s, ann, 8);
        Assert.Equal(2, seen.Count);
    }

    [Theory]
    [InlineData(Spell.Gust, 4f, 1)]
    [InlineData(Spell.Pull, 8f, -1)]
    [InlineData(Spell.Quake, 3f, 1)]
    public void Others_are_thrown_or_dragged(Spell deed, float away, int direction)
    {
        var (s, ann) = With(A(deed));
        var ben = s.Join("Ben");
        ben.Teleport(Field.X, Field.Z - away);
        s.Run(30);
        float before = Vector3.Distance(ann.Predicted.Position, ben.Predicted.Position);
        Use(s, ann, 60);
        float after = Vector3.Distance(ann.Predicted.Position, ben.Predicted.Position);
        Assert.True((after - before) * direction > 1.5f, $"{before:0.0} m and then {after:0.0} m");
        Assert.True(after > 0.5f);
    }

    [Fact]
    public void Stone_can_not_be_moved_and_hardly_feels_blows()
    {
        var (s, ann) = With(A(Spell.Stone, Way.Lasting));
        var ben = s.Join("Ben");
        ben.GiveItem(Data.Find("club")!.Index, 1);
        ben.Teleport(Field.X, Field.Z + 1.5f);
        s.Run(30);
        var hurt = new List<int>();
        ann.Hurt += (_, amount, _) => hurt.Add(amount);
        var from = ann.Predicted.Position;
        int t = 0;
        s.Control = c => c == ann ? (1f, 1f, 0f, t++ == 1 ? Buttons.Gift : Buttons.None) : (0f, 0f, 0f, t is > 20 and < 24 ? Buttons.Attack : Buttons.None);
        s.Run(90);
        Assert.Equal(Spell.Stone, ben.Entities[ann.LocalId].Under);
        Assert.InRange(Vector3.Distance(from, ann.Predicted.Position), 0f, 1f);
        Assert.NotEmpty(hurt);
        Assert.InRange(hurt[0], 1, 1 + Data.Find("club")!.Weapon!.Damage / 5);
        // It wears off.
        s.Run(150);
        Assert.Equal(Spell.None, ben.Entities[ann.LocalId].Under);
        Assert.True(Vector3.Distance(from, ann.Predicted.Position) > 3f);
    }

    [Fact]
    public void A_feather_falls_from_any_height_unharmed_and_a_leaper_from_as_high_as_they_leap()
    {
        foreach (var (gift, height, lives) in new[] { (A(Spell.Feather), 12f, true), (A(Spell.Leap, Way.Mighty), 7f, true), (A(Spell.Gust), 7f, false) })
        {
            var (s, ann) = With(gift);
            var hurt = new List<int>();
            ann.Hurt += (_, amount, _) => hurt.Add(amount);
            s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, height, 0f));
            Use(s, ann, 240);
            Assert.True(lives == (hurt.Count == 0), $"{gift.Deed} was hurt by {string.Join(", ", hurt)}");
        }
    }

    [Fact]
    public void Whoever_walks_on_water_stays_up_until_it_ends()
    {
        var map = GatherTests.Land;
        // Somewhere deep, with nothing but deep water around
        var lake = (from x in Enumerable.Range(-160, 320) from z in Enumerable.Range(-160, 320) let at = new Vector2(x * 5f, z * 5f)
                    where Enumerable.Range(0, 9).All(i => at + new Vector2(i % 3 - 1, i / 3 - 1) * 6f is var p && map.WaterAt(p.X, p.Y, out _) - map.SurfaceAt(p.X, p.Y) > 2f) select at).First();
        float surface = map.WaterAt(lake.X, lake.Y, out _);
        var (s, ann) = With(A(Spell.Tread));
        s.Server.MoveTo(ann.LocalId, new Vector3(lake.X, surface + 3f, lake.Y));
        // Called on while they fall
        Use(s, ann, 30);
        Assert.False(ann.Predicted.Swimming);
        int before = ann.Corrections;
        s.Control = _ => (0f, 0.5f, 0f, Buttons.None);
        s.Run(60);
        Assert.False(ann.Predicted.Swimming);
        Assert.True(ann.Predicted.Grounded);
        Assert.InRange(ann.Predicted.Position.Y, surface - 0.3f, surface + 0.3f);
        Assert.Equal(before, ann.Corrections);
        s.Control = null;
        s.Run((int)(ann.GiftKind!.Seconds * SimConfig.TickRate));
        Assert.True(ann.Predicted.Swimming);
        // Rest only begins once it is over.
        Assert.True(ann.Predicted.GiftWait > 0);
    }

    [Fact]
    public void Ways_add_what_they_say()
    {
        // Soothing and mending give health back, up to what there can be.
        var (s, ann) = With(A(Spell.Gust, Way.Soothing));
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 40f });
        Use(s, ann, 12);
        Assert.InRange(ann.Vitals!.Value.Health, 40f + Gift.Soothes, 43f + Gift.Soothes);
        // Echoes happen twice, and cost only once.
        (s, ann) = With(A(Spell.Mend, Way.Echoing, Price.Food));
        var ben = s.Join("Ben");
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 10f });
        s.Server.VitalsOf(ben.LocalId, new Vitals { Health = 10f });
        float heals = ann.GiftKind!.Strength;
        Use(s, ann, 60);
        foreach (var c in new[] { ann, ben })
            Assert.InRange(c.Vitals!.Value.Health, 10f + 2f * heals - 1f, 13f + 2f * heals);
        Assert.InRange(ann.Vitals!.Value.Food, 99f - ann.GiftKind.Cost, 100f - ann.GiftKind.Cost);
        // Windy ones throw whoever is close.
        (s, ann) = With(A(Spell.Blink, Way.Windy));
        ben = s.Join("Ben");
        ben.Teleport(Field.X, Field.Z - 9f);
        s.Run(30);
        var from = ben.Predicted.Position;
        Use(s, ann, 60);
        Assert.True(Vector3.Distance(from, ben.Predicted.Position) > 1f);
        // And blazing ones leave fire behind.
        (s, ann) = With(A(Spell.Blink, Way.Blazing));
        Use(s, ann, 20);
        Assert.NotEmpty(ann.Frames.Fires.Squares);
    }

    [Fact]
    public void Weaknesses_are_felt()
    {
        float Lost(Flaw flaw, Func<Vitals, float> of, Vitals start)
        {
            var (s, ann) = With(A(Spell.Gust, flaw: flaw));
            s.Server.VitalsOf(ann.LocalId, start);
            s.Run(30 * 120);
            return MathF.Abs(of(s.Server.VitalsOf(ann.LocalId)) - of(start));
        }
        foreach (var (flaw, of, start) in new (Flaw, Func<Vitals, float>, Vitals)[] { (Flaw.Hunger, v => v.Food, new()), (Flaw.Thirst, v => v.Water, new()) })
            Assert.InRange(Lost(flaw, of, start) / Lost(Flaw.Noise, of, start), 1.4f, 1.6f);
        Assert.InRange(Lost(Flaw.Healing, v => v.Health, new() { Health = 10f }) / Lost(Flaw.Noise, v => v.Health, new() { Health = 10f }), 0.6f, 0.75f);
        // Falls
        int Fall(Flaw flaw)
        {
            var (s, ann) = With(A(Spell.Gust, flaw: flaw));
            int hurt = 0;
            ann.Hurt += (_, amount, _) => hurt += amount;
            s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 7f, 0f));
            s.Run(60);
            return hurt;
        }
        Assert.InRange(Fall(Flaw.Falls) / (float)Fall(Flaw.Noise), 1.4f, 1.6f);
    }
}
