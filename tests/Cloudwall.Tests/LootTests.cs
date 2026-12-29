using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Everything that is only found and is neither a blade nor a fruit.</summary>
public sealed class LootTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static Vector3 Field => CombatTests.Field;
    private static readonly FindGrade[] Grades = [FindGrade.Odd, FindGrade.Relic, FindGrade.Wonder];
    private static ItemKind Item(string id) => Data.Find(id)!;
    private static ItemStack Stack(string id, Find find) => new(Item(id).Index, 1, Find: find);
    private static ItemKind Kind(string id, Find find) => Data.KindOf(Stack(id, find));

    private static List<Find> Some(string id, FindGrade grade, int count, bool strange = true)
    {
        var all = new List<Find>();
        for (uint i = 0; i < count; i++)
        {
            var dice = new Dice(i * 31);
            all.Add(Find.Roll(Item(id), grade, Craftwork.Any(strange, ref dice), ref dice));
        }
        return all;
    }

    /// <summary>The first that is like this.</summary>
    private static Find One(string id, Func<Find, bool> wanted, FindGrade grade = FindGrade.Relic) => Some(id, grade, 20_000).First(wanted);

    private static (Session S, ClientSession Ann) With(string id, Find find, bool predicts = false, int delay = 1)
    {
        var s = new Session(Field, data: Data, delay: delay) { Predicts = predicts };
        var ann = s.Join("Ann");
        ann.GiveItem(Item(id).Index, 1, find: find);
        s.Run(20);
        Assert.Equal(find, ann.Pack.Slots[0].Find);
        return (s, ann);
    }

    // --- What there is ------------------------------------------------------------------------

    public static TheoryData<string> Sorts => [.. Data.Items.Where(k => k.Found && !k.Fruit).Select(k => k.Id)];

    [Theory]
    [MemberData(nameof(Sorts))]
    public void All_are_sound_stay_what_they_are_and_are_told_apart(string id)
    {
        foreach (var grade in Grades)
            foreach (bool strange in new[] { false, true })
            {
                var all = Some(id, grade, 4000, strange);
                Assert.All(all, f =>
                {
                    Assert.True(f.Fine, $"{f}");
                    Assert.Equal((Item(id).Family, grade), (f.Family, f.Grade));
                    Assert.Equal(f, Find.Parse(f.ToText()));
                    Assert.True(strange || !f.Shape.Strange);
                    var kind = Kind(id, f);
                    // What is built into ships takes more than one hand.
                    Assert.True(kind is { Uses: 0, Grams: >= 60, Value: > 0f } && kind.Grams < (f.ShipPart ? kind.Large ? 200_000 : 18_000 : 9000) && kind.Name.Length > 3, $"{kind}");
                });
                Assert.True(all.Distinct().Count() > 3990);
                if (strange)
                    Assert.Equal(Enum.GetValues<BladeForm>().Count(b => b != BladeForm.None && (all[0] with { Form = b }).Family == all[0].Family), all.Select(f => f.Form).Distinct().Count());
            }
    }

    [Theory]
    [InlineData("found_spear", 2.9f, 3.6f)]
    [InlineData("found_club", 1.9f, 2.8f)]
    public void Weapons_of_a_grade_are_about_as_strong(string id, float least, float most)
    {
        foreach (var grade in Grades)
        {
            var kinds = Some(id, grade, 20_000).ConvertAll(f => Kind(id, f).Weapon!);
            Assert.All(kinds, w =>
            {
                Assert.InRange(w.Damage, 10, Data.Finds!.MostDamage);
                Assert.InRange(w.Reach, least, most);
                Assert.InRange(w.Seconds, 0.29f, 0.81f);
                Assert.InRange(w.Damage / w.Seconds / Data.Finds.RateOf(grade), 0.6f, 1.3f);
            });
            Assert.InRange(kinds.Average(w => w.Damage / w.Seconds) / Data.Finds!.RateOf(grade), 0.75f, 1.05f);
        }
    }

    [Fact]
    public void Bows_and_shields_are_better_than_made_ones_the_rarer_the_more()
    {
        var (bow, shield) = (Item("bow").Bow!, Item("iron_shield"));
        float last = 0f, lasts = 2f;
        foreach (var grade in Grades)
        {
            var bows = Some("found_bow", grade, 5000).ConvertAll(f => Kind("found_bow", f).Bow!);
            Assert.All(bows, b => Assert.True(b is { Damage: >= 15 and <= 60, Seconds: >= 0.59f and <= 1.36f, Speed: >= 48f and <= 78f }, $"{b}"));
            float rate = bows.Average(b => b.Damage / b.Seconds);
            Assert.True(rate > last && rate > bow.Damage / bow.Seconds);
            last = rate;
            var steady = Some("found_shield", grade, 5000).ConvertAll(f => Kind("found_shield", f));
            Assert.All(steady, k => Assert.True(k.Steady is >= 0.35f and <= 1f && k.Armor is > 0f and <= 0.12f && k.Worn == WornOn.Arm));
            Assert.True(steady.Average(k => k.Steady) < lasts && steady.Average(k => k.Steady) < shield.Steady);
            lasts = steady.Average(k => k.Steady);
        }
    }

    [Fact]
    public void Every_charm_says_what_it_does_and_no_rule_is_missing()
    {
        Assert.InRange(CharmKind.All.Count, 150, 400);
        var rolled = Some("found_charm", FindGrade.Odd, 20_000).Select(f => (f.Deed, f.Twist, f.Cost)).Distinct().Count();
        Assert.Equal(CharmKind.All.Count, rolled);
        Assert.All(Some("found_charm", FindGrade.Wonder, 3000), f =>
        {
            var charm = Kind("found_charm", f).Charm!;
            Assert.StartsWith("When you", charm.Tells);
            Assert.InRange(charm.Rest, 4f, 30f);
            Assert.InRange(charm.HastePercent, 10, 35);
        });
    }

    // --- Forging ------------------------------------------------------------------------------

    [Fact]
    public void Found_metal_makes_something_as_rare_as_itself_and_stronger_than_what_is_found()
    {
        var metal = One("found_metal", f => f.Stuff == Stuff.KingGlass, FindGrade.Wonder);
        var s = new Session(Field, data: Data);
        var ann = s.Join("Ann");
        s.Objects.Add(new Cloudwall.Shared.Sim.ObjectPose(ann.Predicted.Position + new Vector3(0f, 0.5f, -1.5f), Quaternion.Identity), resting: true, ObjectForm.Bench);
        ann.GiveItem(Item("found_metal").Index, 1, find: metal);
        ann.GiveItem(Item("iron").Index, 8);
        ann.GiveItem(Item("hide").Index, 2);
        s.Run(20);
        var recipe = Data.Recipes.Single(r => r.Makes.Id == "found_blade");
        ann.Craft(recipe, 1);
        s.Run(31 * SimConfig.TickRate);
        var made = Assert.Single(ann.Pack.Slots, i => !i.Empty && i.Item == Item("found_blade").Index);
        Assert.Equal((Stuff.KingGlass, FindGrade.Wonder, true), (made.Find.Stuff, made.Find.Grade, made.Find.Fine));
        Assert.DoesNotContain(ann.Pack.Slots, i => !i.Empty && i.Item == Item("found_metal").Index);
        static float Rate(ItemKind k) => k.Weapon!.Damage / k.Weapon.Seconds;
        Assert.True(Rate(Data.KindOf(made)) > Some("found_blade", FindGrade.Wonder, 2000).Average(f => Rate(Kind("found_blade", f))) * 1.1f);
        // Without more of it there is nothing to forge.
        ann.Craft(recipe, 1);
        s.Run(31 * SimConfig.TickRate);
        Assert.Single(ann.Pack.Slots, i => !i.Empty && i.Item == Item("found_blade").Index);
    }

    // --- Charms -------------------------------------------------------------------------------

    [Fact]
    public void Three_charms_can_be_worn_and_each_wakes_when_it_should_and_then_rests()
    {
        var low = One("found_charm", f => (Moment)f.Deed == Moment.Fall && (CharmDeed)f.Twist == CharmDeed.Haste && (Price)f.Cost == Price.Food);
        var (s, ann) = With("found_charm", low);
        var others = Some("found_charm", FindGrade.Relic, 20).Where(f => (Moment)f.Deed != Moment.Fall).Take(3).ToList();
        foreach (var other in others)
            ann.GiveItem(Item("found_charm").Index, 1, find: other);
        s.Run(10);
        for (int i = 0; i < 3; i++)
        {
            ann.Wear(i);
            s.Run(6);
        }
        Assert.Equal(3, ann.Pack.Worn.Count(w => !w.Empty));
        Assert.Contains(ann.Pack.Worn, w => w.Find == low);
        var woke = new List<int>();
        ann.CharmWoke += woke.Add;
        byte before = s.Server.StateOf(ann.LocalId)!.Value.Fleet;
        float food = s.Server.VitalsOf(ann.LocalId).Food;
        void Fall()
        {
            s.Server.VitalsOf(ann.LocalId, s.Server.VitalsOf(ann.LocalId) with { Health = 100f });
            s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 9f, 0f));
            s.Run(60);
        }
        Fall();
        Assert.Equal([0], woke);
        Assert.True(s.Server.StateOf(ann.LocalId)!.Value.Fleet > before);
        Assert.InRange(food - s.Server.VitalsOf(ann.LocalId).Food, 3.9f, 5f);
        // Taking it off and putting it on again makes nothing of its rest.
        ann.TakeOff(WornOn.Charm, 0);
        s.Run((int)CharmKind.HasteSeconds * SimConfig.TickRate);
        ann.Wear(ann.Pack.Slots.ToList().FindIndex(i => i.Find == low));
        s.Run(6);
        Fall();
        Assert.Equal([0], woke);
        Assert.Equal(before, s.Server.StateOf(ann.LocalId)!.Value.Fleet);
        s.Run(12 * SimConfig.TickRate);
        Fall();
        Assert.Equal([0, 0], woke);
    }

    [Fact]
    public void Every_charm_can_wake_at_every_moment_without_harm()
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, ann.Predicted.Position + new Vector3(0f, 0f, -2f));
        s.Run(10);
        int woke = 0;
        ann.CharmWoke += _ => woke++;
        foreach (var (when, does, price) in CharmKind.All)
        {
            var find = One("found_charm", f => (f.Deed, f.Twist, f.Cost) == ((byte)when, (byte)does, (byte)price), FindGrade.Odd);
            foreach (var who in new[] { ann, ben })
            {
                s.Server.VitalsOf(who.LocalId, s.Server.VitalsOf(who.LocalId) with { Health = 100f, Food = 80f, Water = 80f, Poison = 0f });
                s.Server.Refresh(who.LocalId);
            }
            s.Server.Wake(ann.LocalId, find, ben.LocalId);
            s.Run(1);
        }
        s.Run(20);
        Assert.Equal(CharmKind.All.Count, woke);
    }

    // --- Engines ------------------------------------------------------------------------------

    [Theory]
    [InlineData(BladeForm.Jet, 8f, 0)]
    [InlineData(BladeForm.Jet, 8f, 255)]
    [InlineData(BladeForm.Kicker, 5f, 0)]
    [InlineData(BladeForm.Kicker, 5f, 255)]
    [InlineData(BladeForm.Lifter, 0f, 0)]
    [InlineData(BladeForm.Lifter, 0f, 255)]
    public void Engines_push_until_they_are_empty_as_everyone_expects_and_fill_up_on_the_ground(BladeForm form, float far, byte hard)
    {
        var (s, ann) = With("found_engine", One("found_engine", f => f.Form == form, FindGrade.Wonder) with { Length = hard, Might = 255 }, predicts: true, delay: 3);
        var start = ann.Predicted.Position;
        float top = 0f, fastest = 0f;
        // Whoever comes down hard is knocked over, which nobody can expect. So only until it is empty.
        float? off = null;
        int t = 0;
        s.Pitch = _ => 0.5f;
        // Kicks need one press each.
        s.Control = _ => (0f, 0f, 0f, form == BladeForm.Kicker ? t++ % 14 < 3 ? Buttons.Attack : Buttons.None : Buttons.Attack);
        for (int i = 0; i < 150; i++)
        {
            s.Run(1);
            off ??= ann.Predicted.EngineSpent >= ann.Predicted.EngineLasts - 1 || i == 149 ? ann.LargestCorrection : null;
            top = MathF.Max(top, ann.Predicted.Position.Y - start.Y);
            fastest = MathF.Max(fastest, new Vector2(ann.Predicted.Velocity.X, ann.Predicted.Velocity.Z).Length());
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{form}: up {top}, {Vector3.Distance(start, ann.Predicted.Position)} m, {fastest} m/s, off by {off} and {ann.LargestCorrection}, spent {ann.Predicted.EngineSpent}/{ann.Predicted.EngineLasts}");
        Assert.InRange(top, 2f, 20f);
        Assert.InRange(fastest, 0f, 15.1f);
        Assert.True(Vector3.Distance(start, ann.Predicted.Position) >= far);
        Assert.InRange(off!.Value, 0f, 0.15f);
        s.Control = null;
        s.Run(180);
        // However high it goes, whoever holds it lives.
        Assert.True(s.Server.VitalsOf(ann.LocalId).Health > 20f, $"{form} {hard}: {s.Server.VitalsOf(ann.LocalId).Health} health");
        Assert.False(ann.Pack.Empty);
        Assert.Equal((0, true), (ann.Predicted.EngineSpent, ann.Predicted.Grounded));
    }

    // --- Balls --------------------------------------------------------------------------------

    private static ItemStack? Lies(Session s) => s.Objects.Ids.Select(i => s.Objects.ContentsOf(i)).Where(c => c != null).SelectMany(c => c!).Where(c => c.Item == Item("found_ball").Index).Cast<ItemStack?>().SingleOrDefault();

    [Theory]
    [InlineData(BladeForm.Smooth, 5, 9)]
    [InlineData(BladeForm.Studded, 1, 1)]
    [InlineData(BladeForm.Hollow, 1, 3)]
    [InlineData(BladeForm.Faceted, 1, 2)]
    public void Balls_bounce_as_often_as_they_can_and_then_lie_there_to_be_fetched(BladeForm form, int least, int most)
    {
        var ball = One("found_ball", f => f.Form == form && f.Deed == 0, FindGrade.Odd);
        var (s, ann) = With("found_ball", ball);
        var flights = new HashSet<RemoteArrow>();
        int t = 0;
        s.Pitch = _ => -0.35f;
        s.Control = _ => (0f, 0f, 0f, t++ is 2 or 3 ? Buttons.Attack : Buttons.None);
        for (int i = 0; i < 400 && Lies(s) == null; i++)
        {
            s.Run(1);
            flights.UnionWith(ann.Arrows);
        }
        Assert.All(flights, f => Assert.Equal((ball, ShotLook.Orb), (f.Find, f.Look)));
        Assert.InRange(flights.Count, least, most);
        Assert.True(ann.Pack.Empty);
        Assert.Equal(ball, Lies(s)!.Value.Find);
    }

    [Fact]
    public void A_ball_in_the_air_is_not_lost_when_the_server_stops()
    {
        var ball = One("found_ball", f => f.Form == BladeForm.Hollow);
        var (s, ann) = With("found_ball", ball);
        int t = 0;
        s.Pitch = _ => 0.8f;
        s.Control = _ => (0f, 0f, 0f, t++ is 2 or 3 ? Buttons.Attack : Buttons.None);
        s.Run(14);
        Assert.NotEmpty(ann.Arrows);
        Assert.Null(Lies(s));
        s.Server.SaveNow();
        Assert.Equal(ball, Lies(s)!.Value.Find);
    }

    [Theory]
    [InlineData(Spell.None)]
    [InlineData(Spell.Bolt)]
    [InlineData(Spell.Ward)]
    [InlineData(Spell.Pull)]
    [InlineData(Spell.Quake)]
    [InlineData(Spell.Mend)]
    public void A_ball_hurts_whoever_it_hits_and_does_what_it_does_where_it_lands(Spell deed)
    {
        var ball = One("found_ball", f => f.Form == BladeForm.Studded && f.Deed == (byte)deed, deed == Spell.None ? FindGrade.Odd : FindGrade.Relic);
        var (s, ann) = With("found_ball", ball);
        var ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, ann.Predicted.Position + new Vector3(ArrowFlight.Side, 0f, -6f));
        s.Run(40);
        var seen = new List<(uint, Spell)>();
        ben.SpellCast += (by, spell, _, _, _) => seen.Add((by, spell));
        int t = 0;
        s.Pitch = _ => 0.02f;
        s.Control = c => (0f, 0f, 0f, c == ann && t++ is 2 or 3 ? Buttons.Attack : Buttons.None);
        s.Run(60);
        var after = s.Server.VitalsOf(ben.LocalId);
        Assert.InRange(after.Health, 30f, deed == Spell.Mend ? 99f : 90f);
        Assert.Equal(deed == Spell.None ? [(ann.LocalId, Spell.Toss)] : [(ann.LocalId, Spell.Toss), (0u, deed)], seen);
        Assert.Equal(deed == Spell.Ward ? 1 : 0, s.Server.WardCount);
        Assert.Equal(ball, Lies(s)!.Value.Find);
    }

    // --- Staffs -------------------------------------------------------------------------------

    public static TheoryData<Spell, Way> Staffs
    {
        get
        {
            var all = new TheoryData<Spell, Way>();
            foreach (var deed in Find.StaffDeeds)
                foreach (var way in Enum.GetValues<Way>().Where(w => Find.StaffSuits(deed, w)))
                    all.Add(deed, way);
            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Staffs))]
    public void Found_staffs_do_what_they_say_each_time(Spell deed, Way way)
    {
        var (s, ann) = With("found_staff", One("found_staff", f => (f.Deed, f.Twist) == ((byte)deed, (byte)way)), predicts: true, delay: 2);
        var ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, ann.Predicted.Position + new Vector3(0f, 0f, -4f));
        s.Run(40);
        var seen = new List<Spell>();
        ben.SpellCast += (by, spell, _, _, _) => { if (by == ann.LocalId) seen.Add(spell); };
        var bolts = new HashSet<RemoteArrow>();
        int t = 0;
        s.Pitch = _ => 0.3f;
        s.Control = c => (0f, 0f, 0f, c == ann && t++ is 2 or 3 ? Buttons.Attack : Buttons.None);
        for (int i = 0; i < 60; i++)
        {
            s.Run(1);
            bolts.UnionWith(ben.Arrows);
        }
        Assert.Contains(deed, seen);
        Assert.Equal(way == Way.Echoing ? 2 : 1, seen.Count(d => d == deed));
        Assert.Equal(deed != Spell.Bolt ? 0 : way switch { Way.Splitting => 3, Way.Echoing => 2, _ => 1 }, bolts.Count);
        // It never wears out.
        Assert.Equal(0, ann.Pack.Slots[0].Wear);
        Assert.InRange(ann.LargestCorrection, 0f, deed is Spell.Leap or Spell.Blink ? 0.3f : 0.1f);
    }
}
