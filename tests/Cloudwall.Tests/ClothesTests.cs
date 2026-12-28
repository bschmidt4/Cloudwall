using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What is found to wear below the head.</summary>
public sealed class ClothesTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static ItemKind Item(string id) => Data.Find(id)!;
    private static readonly (string Id, WornOn Place)[] All = [("found_top", WornOn.Body), ("found_legs", WornOn.Legs), ("found_boots", WornOn.Feet), ("found_gloves", WornOn.Hands), ("found_back", WornOn.Back)];

    private static List<Find> Some(string id, FindGrade grade, int count, bool strange)
    {
        var all = new List<Find>();
        for (uint i = 0; i < count; i++)
        {
            var dice = new Dice(i * 31 + 7);
            all.Add(Find.Roll(Item(id), grade, Craftwork.Any(strange, ref dice), ref dice));
        }
        return all;
    }

    private static ItemKind Kind(string id, Find find) => Data.KindOf(new ItemStack(Item(id).Index, 1, Find: find));

    [Fact]
    public void All_shapes_are_found_and_made_of_what_they_can_be_made_of()
    {
        foreach (var (id, place) in All)
        {
            Assert.Equal(place, Item(id).Worn);
            Assert.DoesNotContain(Data.Recipes, r => r.Makes.Id == id);
            foreach (bool strange in new[] { false, true })
            {
                var all = Some(id, FindGrade.Relic, 3000, strange);
                Assert.All(all, f => Assert.True(f.Fine && f.Family == Item(id).Family && f.Clothes && f.Hard == !Find.IsCloth(f.Stuff) && (strange || !f.Shape.Strange && !f.Of.Strange)));
                Assert.All(all, f => Assert.Equal(f, Find.Parse(f.ToText())));
                int shapes = Enum.GetValues<BladeForm>().Count(f => all[0] with { Form = f } is var one && one.Family == Item(id).Family && (strange || !one.Shape.Strange));
                Assert.Equal(shapes, all.Select(f => f.Form).Distinct().Count());
            }
        }
    }

    [Fact]
    public void They_are_better_than_what_can_be_made_and_each_is_good_for_something()
    {
        float vest = Data.Items.Where(k => !k.Found && k.Worn == WornOn.Body).Max(k => k.Armor), last = 0f;
        foreach (var grade in new[] { FindGrade.Odd, FindGrade.Relic, FindGrade.Wonder })
        {
            float plate = Some("found_top", grade, 5000, true).Where(f => f.Form == BladeForm.Breastplate).Average(f => Kind("found_top", f).Armor);
            Assert.True(plate > MathF.Max(vest, last), $"{grade}: {plate}");
            last = plate;
            foreach (var (id, _) in All)
                Assert.All(Some(id, grade, 3000, true).ConvertAll(f => Kind(id, f)), k => Assert.True(
                    k is { Uses: 0, Armor: >= 0f and <= 0.58f, Warmth: <= 2.2f, Shade: <= 0.9f, Hides: <= 0.5f, Grams: >= 60 and < 14_000 } && MathF.Max(k.Armor, MathF.Max(k.Warmth, MathF.Max(k.Shade, k.Hides))) > 0.004f, $"{k}"));
        }
        // Whole armor still leaves room to carry something, even of the heaviest metal.
        int most = All.Sum(a => Some(a.Id, FindGrade.Wonder, 5000, false).Max(f => Kind(a.Id, f).Grams));
        Assert.True(most < Data.Pack.ComfortGrams * 0.8f, $"{most} g");
    }

    [Fact]
    public void Someone_wears_all_of_it_at_once_and_others_see_that()
    {
        var s = new Session(CombatTests.Field, data: Data);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        s.Run(10);
        var wants = new List<Find>();
        foreach (var (id, place) in All)
        {
            wants.Add(Some(id, FindGrade.Wonder, 9, true)[8]);
            ann.GiveItem(Item(id).Index, 1, find: wants[^1]);
            s.Run(10);
            ann.Wear(0);
            s.Run(10);
            Assert.Equal(wants[^1], ann.Pack.Worn[(int)place - 1].Find);
        }
        s.Run(60);
        var seen = ben.Entities[ann.LocalId].Dress;
        Assert.Equal(wants, [seen.Body.Find, seen.Legs.Find, seen.Feet.Find, seen.Hands.Find, seen.Back.Find]);
        Assert.Equal((Item("found_legs").Index, Item("found_back").Index), (seen.Legs.Item!.Value, seen.Back.Item!.Value));
        // Whoever comes later sees it too.
        var cid = s.Join("Cid");
        s.Run(60);
        Assert.Equal(seen, cid.Entities[ann.LocalId].Dress);
        // Boots don't go onto hands, and nothing goes where charms belong.
        ann.MoveItem(ann.Pack.SlotFor(WornOn.Feet), ann.Pack.SlotFor(WornOn.Hands), 1);
        ann.MoveItem(ann.Pack.SlotFor(WornOn.Feet), ann.Pack.SlotFor(WornOn.Charm) + 1, 1);
        s.Run(20);
        Assert.Equal(wants[2], ann.Pack.Worn[(int)WornOn.Feet - 1].Find);
        Assert.True(ann.Pack.Worn[(int)WornOn.Charm].Empty);
    }

    [Fact]
    public void Coats_and_capes_are_warmer_than_shirts_and_cloaks_that_can_be_made()
    {
        float Warm(string id, BladeForm form) => Some(id, FindGrade.Relic, 6000, false).Where(f => f.Form == form && f.Stuff == Stuff.Fur).Average(f => Kind(id, f).Warmth);
        Assert.True(Warm("found_top", BladeForm.LongCoat) > Warm("found_top", BladeForm.Shirt) * 1.3f);
        Assert.True(Warm("found_back", BladeForm.Mantle) > Item("bear_cloak").Warmth, $"{Warm("found_back", BladeForm.Mantle)}");
        // Skirts let more air in than trousers.
        float Cool(BladeForm form) => Some("found_legs", FindGrade.Relic, 6000, false).Where(f => f.Form == form && f.Stuff == Stuff.Linen).Average(f => Kind("found_legs", f).Shade);
        Assert.True(Cool(BladeForm.Skirt) > Cool(BladeForm.Trousers));
    }

    [Fact]
    public void Trousers_can_be_dyed_like_hats()
    {
        var f = Some("found_legs", FindGrade.Relic, 60, false).First(f => !f.Hard);
        Assert.True(f.Takes(3, trim: false) && f.Dye(3, trim: false) is { Dyed: true, Fine: true, Wrap: 3 });
    }
}
