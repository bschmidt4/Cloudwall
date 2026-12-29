using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Things that are only found, and of which no two are alike.</summary>
public sealed class FindTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-find").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Blade => Data.Find("found_blade")!;
    private static ItemStack Stack(Find find) => new(Blade.Index, 1, Find: find);
    private static float Rate(ItemKind kind) => kind.Weapon!.Damage / kind.Weapon.Seconds;

    private static List<Find> Some(FindGrade grade, bool strange, int count)
    {
        var all = new List<Find>();
        for (uint i = 0; i < count; i++)
        {
            var dice = new Dice(i);
            all.Add(Find.Roll(grade, Craftwork.Any(strange, ref dice), ref dice));
        }
        return all;
    }

    [Theory]
    [InlineData(FindGrade.Odd)]
    [InlineData(FindGrade.Relic)]
    [InlineData(FindGrade.Wonder)]
    public void All_of_a_grade_are_about_as_strong_and_within_what_the_game_allows(FindGrade grade)
    {
        float best = Data.Items.Where(k => !k.Found && k.Weapon != null && k.Uses >= 100).Max(Rate);
        foreach (bool strange in new[] { false, true })
        {
            var kinds = Some(grade, strange, 20_000).ConvertAll(f => (Find: f, Kind: Data.KindOf(Stack(f))));
            Assert.All(kinds, k =>
            {
                Assert.True(k.Find.Fine);
                var w = k.Kind.Weapon!;
                Assert.InRange(w.Damage, 12, Data.Finds!.MostDamage);
                Assert.InRange(w.Reach, 1.9f, 3.1f);
                Assert.InRange(w.Seconds, 0.29f, 0.81f);
                Assert.Equal(w.Ticks, w.Seconds * 30f, 3);
                Assert.Equal((0, true), (k.Kind.Uses, k.Kind.Grams is > 300 and < 6000));
                // Whatever reaches far or breaks guards may do less for it, but none is a disappointment or beats all others.
                Assert.InRange(Rate(k.Kind) / Data.Finds.RateOf(grade), 0.68f, 1.3f);
            });
            float usual = kinds.Average(k => Rate(k.Kind));
            Assert.InRange(usual / Data.Finds!.RateOf(grade), 0.88f, 1.05f);
            if (grade >= FindGrade.Relic)
                Assert.True(usual > best, $"{grade} does {usual}, but {best} can be made");
        }
    }

    [Fact]
    public void Nearly_no_two_are_alike_and_only_far_ones_are_strange()
    {
        List<Find> near = Some(FindGrade.Relic, false, 20_000), far = Some(FindGrade.Relic, true, 20_000);
        Assert.Equal(40_000, near.Concat(far).Distinct().Count());
        Assert.DoesNotContain(near, f => f.Shape.Strange || f.Of.Strange);
        Assert.True(far.Count(f => f.Shape.Strange || f.Of.Strange) > 16_000);
        // Every part is really used.
        Assert.Equal((9, 10), (near.Concat(far).Select(f => f.Form).Distinct().Count(), near.Concat(far).Select(f => f.Stuff).Distinct().Count()));
    }

    [Fact]
    public void What_is_found_on_one_island_belongs_together()
    {
        for (uint seed = 1; seed < 200; seed++)
        {
            Assert.Equal(Craftwork.Of(seed, true), Craftwork.Of(seed, true));
            var style = Craftwork.Of(seed, seed % 2 == 0);
            var dice = Dice.Secret(seed * 77, 3);
            var all = Enumerable.Range(0, 30).Select(_ => Find.Roll(FindGrade.Relic, style, ref dice)).ToList();
            Assert.All(all, f => Assert.True((f.Stuff == style.Main || f.Stuff == style.Other) && f.Guard == style.Guard && f.Ornament == style.Ornament && f.Trim == style.Trim));
        }
        Assert.True(Enumerable.Range(1, 200).Select(i => Craftwork.Of((uint)i, true)).Distinct().Count() > 190);
    }

    [Fact]
    public void They_stay_what_they_are_in_messages_and_saves()
    {
        var pack = new Pack(Data);
        var finds = Some(FindGrade.Wonder, true, 6);
        for (int i = 0; i < finds.Count; i++)
            pack.Restore(i, Stack(finds[i]));
        pack.Restore(7, new ItemStack(Data.Find("bow")!.Index, 1, 7, Traits: Trait.Taut));
        pack.Restore(8, new ItemStack(Data.Find("stone")!.Index, 20));
        var w = new PacketWriter();
        w.Begin(MessageType.Pack);
        pack.Write(w);
        var r = new PacketReader(w.Span[1..]);
        var read = Pack.Read(ref r, Data)!;
        Assert.True(r.Complete);
        Assert.Equal(pack.All, read.All);

        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges();
            changes.Players.Add(new PlayerRecord("Ann", 0, new Cloudwall.Shared.Sim.MoveState(), float.NaN, SavedStack.From(pack, Data)));
            store.Save(changes);
        }
        using var again = new SqliteWorldStore(path);
        Assert.Equal(pack.All, SavedStack.ToPack(again.Load().Players.Single().Pack, Data).All);
    }

    [Fact]
    public void Damaged_ones_are_refused_and_older_ones_with_less_to_them_are_not()
    {
        var find = Some(FindGrade.Relic, false, 1)[0];
        Assert.Equal(find, Find.Parse(find.ToText()));
        Assert.Equal(find with { First = 0, Second = 0 }, Find.Parse(find.ToText()[..^10]));
        foreach (string bad in new[] { "", "0", "zz", find.ToText() + "00", "FF" + find.ToText()[2..], "00" + find.ToText()[2..], find.ToText()[..2] })
            Assert.Throws<FormatException>(() => Find.Parse(bad));
        // Nothing that comes over the net may break the game.
        var worst = new Find((FindGrade)255, (BladeForm)255, (Stuff)255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255);
        Assert.False(worst.Fine);
        Assert.NotNull(Data.KindOf(Stack(worst)).Name);
    }

    [Fact]
    public void Others_see_it_as_it_is_and_it_strikes_as_far_and_as_hard_as_it_says_without_wearing_out()
    {
        var s = new Session(CombatTests.Field, data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        var find = Some(FindGrade.Wonder, true, 1)[0];
        ann.GiveItem(Blade.Index, 1, find: find);
        s.Run(30);
        Assert.Equal(find, ann.Pack.Slots[0].Find);
        Assert.Equal((Blade.Index, find), (ben.Entities[ann.LocalId].Held, ben.Entities[ann.LocalId].Find));
        var weapon = Data.KindOf(Stack(find)).Weapon!;
        Assert.Equal(weapon.Ticks, ann.Predicted.SwingTicks);
        // Someone who comes later sees it as well.
        var cid = s.Join("Cid");
        s.Run(30);
        Assert.Equal(find, cid.Entities[ann.LocalId].Find);

        for (int i = 0; i < 40; i++)
            s.Server.WearHandOf(ann.LocalId);
        s.Run(10);
        Assert.Equal((find, (ushort)0), (ann.Pack.Slots[0].Find, ann.Pack.Slots[0].Wear));
    }

    [Fact]
    public void Chests_hold_them_by_how_far_out_they_are()
    {
        var treasure = Data.Treasure!;
        int[] near = new int[4], far = new int[4];
        // Strange fruits are finds too, but have a test of their own.
        static bool Blade(ItemStack f) => !Data.Items[f.Item].Fruit;
        for (uint i = 0; i < 4000; i++)
        {
            var dice = Dice.Secret(i * 7919, 3);
            var style = Craftwork.Of(i, false);
            foreach (var f in treasure.ForRuin(false, ref dice, style).Concat(treasure.ForVault(false, false, ref dice, style)).Where(Blade))
                near[(int)f.Find.Grade]++;
            style = Craftwork.Of(i, true);
            foreach (var f in treasure.ForRuin(true, ref dice, style).Concat(treasure.ForVault(true, false, ref dice, style)).Where(Blade))
                far[(int)f.Find.Grade]++;
        }
        Assert.Equal(0, near[(int)FindGrade.Wonder]);
        Assert.InRange(near[(int)FindGrade.Odd] / 4000f, 0.4f, 1f);
        Assert.InRange(near[(int)FindGrade.Relic] / 4000f, 0.5f, 1.5f);
        Assert.InRange(far[(int)FindGrade.Relic] / 4000f, 0.4f, 1.7f);
        Assert.InRange(far[(int)FindGrade.Wonder] / 4000f, 0.1f, 0.5f);
    }

    [Theory]
    [InlineData("\"odd\": 47", "\"odd\": 470", "finds")]
    [InlineData("\"chance\": 0.48, \"find\": \"wonder\"", "\"chance\": 0.48, \"find\": \"3\"", "found_blade")]
    [InlineData("\"chance\": 0.48, \"find\": \"wonder\"", "\"chance\": 0.48, \"relic\": true", "found_blade")]
    [InlineData("\"least\": 5, \"most\": 9, \"chance\": 20", "\"least\": 5, \"most\": 9, \"chance\": 20, \"find\": \"odd\"", "cloud_silk")]
    public void Wrong_rules_are_refused(string find, string replace, string reason)
    {
        static string At(string name) => LivingTests.At(name + ".json");
        Assert.Contains(find, At("rules"));
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GameData.Parse(At("items"), At("rules").Replace(find, replace), At("recipes"), At("pieces"))).Message);
    }
}
