using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Hats and helmets that are only found.</summary>
public sealed class HatTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static ItemKind Item(string id) => Data.Find(id)!;

    private static List<Find> Some(FindGrade grade, int count, bool strange)
    {
        var all = new List<Find>();
        for (uint i = 0; i < count; i++)
        {
            var dice = new Dice(i * 31 + 7);
            all.Add(Find.Roll(Item("found_hat"), grade, Craftwork.Any(strange, ref dice), ref dice));
        }
        return all;
    }

    private static ItemKind Kind(Find find) => Data.KindOf(new ItemStack(Item("found_hat").Index, 1, Find: find));

    [Fact]
    public void Soft_ones_are_of_cloth_and_helmets_of_metal()
    {
        foreach (bool strange in new[] { false, true })
        {
            var all = Some(FindGrade.Relic, 6000, strange);
            Assert.All(all, f => Assert.Equal(f.Hard, !Find.IsCloth(f.Stuff)));
            Assert.All(all, f => Assert.True(strange || !f.Of.Strange));
            Assert.Equal(strange ? 9 : 5, all.Where(f => !f.Hard).Select(f => f.Stuff).Distinct().Count());
        }
        // Nothing else is ever sewn, and nobody can claim to have such a thing.
        Assert.False((Some(FindGrade.Relic, 50, false).First(f => f.Hard) with { Stuff = Stuff.Straw }).Fine);
        Assert.False((Some(FindGrade.Relic, 50, false).First(f => !f.Hard) with { Stuff = Stuff.Iron }).Fine);
        var dice = new Dice(3);
        Assert.False((Find.Roll(Item("found_shield"), FindGrade.Relic, Craftwork.Any(false, ref dice), ref dice) with { Stuff = Stuff.Fur }).Fine);
    }

    [Fact]
    public void What_is_found_on_one_island_looks_alike()
    {
        for (uint seed = 1; seed < 60; seed++)
        {
            var style = Craftwork.Of(seed, seed % 2 == 0);
            var dice = Dice.Secret(seed * 77, 3);
            var hats = Enumerable.Range(0, 60).Select(_ => Find.Roll(Item("found_hat"), FindGrade.Relic, style, ref dice)).ToList();
            Assert.InRange(hats.Count(f => f.Form == style.Hat), 28, 60);
            Assert.All(hats, f => Assert.True(f.Trim == style.Trim && f.Guard == style.Guard && (!f.Hard || f.Stuff == style.Main || f.Stuff == style.Other)));
        }
    }

    [Fact]
    public void Each_is_better_than_what_can_be_made_for_the_same_use_but_none_makes_anyone_safe()
    {
        float helmet = Data.Items.Where(k => !k.Found && k.Worn == WornOn.Head).Max(k => k.Armor), sun = Item("straw_hat").Shade;
        float body = Data.Items.Where(k => k.Worn == WornOn.Body).Max(k => k.Armor);
        float last = 0f;
        foreach (var grade in new[] { FindGrade.Odd, FindGrade.Relic, FindGrade.Wonder })
        {
            var all = Some(grade, 6000, true).ConvertAll(Kind);
            float closed = all.Where(k => k.Find.Form == BladeForm.ClosedHelm).Average(k => k.Armor);
            Assert.True(closed > MathF.Max(helmet, last), $"{grade}: {closed}");
            last = closed;
            Assert.True(all.Where(k => k.Find is { Form: BladeForm.WideHat, Stuff: Stuff.Straw }).Average(k => k.Shade) > sun);
            Assert.All(all, k =>
            {
                Assert.True(k is { Uses: 0, Worn: WornOn.Head } && k.Armor + body < 0.8f && k.Shade <= 0.9f && k.Warmth <= 1.6f && k.Hides <= 0.6f, $"{k}");
                // Each is good for something.
                Assert.True(k.Armor > 0.01f);
            });
        }
    }

    [Fact]
    public void Nobody_can_make_one() => Assert.DoesNotContain(Data.Recipes, r => r.Makes.Family == FindSort.Hat && r.Makes.Found);

    [Fact]
    public void Others_see_which_one_somebody_wears()
    {
        var s = new Session(CombatTests.Field, data: Data);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var hat = Some(FindGrade.Wonder, 5, true)[4];
        ann.GiveItem(Item("found_hat").Index, 1, find: hat);
        s.Run(20);
        ann.Wear(0);
        s.Run(60);
        Assert.Equal(hat, ann.Pack.Worn[(int)WornOn.Head - 1].Find);
        Assert.Equal((Item("found_hat").Index, hat), (ben.Entities[ann.LocalId].Head!.Value, ben.Entities[ann.LocalId].Hat));
        // Also whoever comes later
        var cat = s.Join("Cat");
        s.Run(60);
        Assert.Equal(hat, cat.Entities[ann.LocalId].Hat);
    }

    [Fact]
    public void Cloth_and_ribbons_can_be_dyed_with_what_grows()
    {
        // Every color comes from something.
        Assert.Equal(Enumerable.Range(0, Find.Colors), Data.Items.Where(k => k.Dyes >= 0).Select(k => k.Dyes).Distinct().Order());
        Assert.Equal(Find.Colors, Find.PaintNames.Length);
        var s = new Session(CombatTests.Field, data: Data);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        int red = Item("berries").Dyes, black = Item("charcoal").Dyes;
        var hat = Some(FindGrade.Relic, 200, true).First(f => !f.Hard && f.Wrap != red && f.Trim != black);
        var helmet = Some(FindGrade.Relic, 200, true).First(f => f.Hard && f.Trim != black);
        foreach (var (id, count, find) in new[] { ("found_hat", 1, hat), ("found_hat", 1, helmet), ("berries", 3, default), ("charcoal", 3, default), ("stone", 1, default) })
        {
            ann.GiveItem(Item(id).Index, count, find: find);
            s.Run(10);
        }
        int Slot(string id) => ann.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == Item(id).Index);
        int Count(string id) => ann.Pack.CountOf(Item(id).Index);
        ann.Wear(ann.Pack.Slots.ToList().FindIndex(i => i.Find == hat));
        s.Run(20);
        int worn = ann.Pack.SlotFor(WornOn.Head), other = ann.Pack.Slots.ToList().FindIndex(i => i.Find == helmet);
        // While it is worn, and everyone sees it
        Assert.True(ann.Dyes(Slot("berries"), worn, trim: false));
        ann.Dye(Slot("berries"), worn, trim: false);
        s.Run(20);
        ann.Dye(Slot("charcoal"), worn, trim: true);
        s.Run(60);
        var dyed = hat with { Wrap = (byte)red, Trim = (byte)black, Deed = 1 };
        Assert.True(dyed is { Fine: true, Dyed: true } && Find.Parse(dyed.ToText()) == dyed);
        Assert.Equal(dyed, ann.Pack.All[worn].Find);
        Assert.Equal(dyed, ben.Entities[ann.LocalId].Hat);
        Assert.Equal((2, 2), (Count("berries"), Count("charcoal")));
        // It is as good as before.
        Assert.Equal((Kind(hat).Armor, Kind(hat).Shade, Kind(hat).Warmth, Kind(hat).Hides, Kind(hat).Name), (Kind(dyed).Armor, Kind(dyed).Shade, Kind(dyed).Warmth, Kind(dyed).Hides, Kind(dyed).Name));
        // Not twice the same, not on metal, and not with a stone
        ann.Dye(Slot("berries"), worn, trim: false);
        ann.Dye(Slot("berries"), other, trim: false);
        ann.Dye(Slot("stone"), worn, trim: false);
        ann.Dye(Slot("berries"), Slot("stone"), trim: false);
        s.Run(30);
        Assert.Equal((2, 2, 1), (Count("berries"), Count("charcoal"), Count("stone")));
        Assert.Equal((dyed, helmet), (ann.Pack.All[worn].Find, ann.Pack.All[other].Find));
        ann.Dye(Slot("charcoal"), other, trim: true);
        s.Run(20);
        Assert.Equal(helmet with { Trim = (byte)black }, ann.Pack.All[other].Find);
    }
}
