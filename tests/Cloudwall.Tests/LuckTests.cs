using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Dice, coins, cards, music boxes and jars.</summary>
public sealed class LuckTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static ItemKind Item => Data.Find("found_luck")!;
    private static readonly BladeForm[] Forms = [BladeForm.Dice, BladeForm.TwoFates, BladeForm.Deck, BladeForm.MusicBox, BladeForm.Jar];

    private static List<Find> Some(BladeForm form, int count, FindGrade grade = FindGrade.Relic)
    {
        var all = new List<Find>();
        for (uint i = 0; all.Count < count; i++)
        {
            var dice = new Dice(i * 17 + 3);
            var find = Find.Roll(Item, grade, Craftwork.Any(true, ref dice), ref dice);
            if (find.Form == form)
                all.Add(find);
        }
        return all;
    }

    private static (Session S, ClientSession Ann, List<LuckInfo> Seen, List<int> Rests) With(Find find, Vector3? at = null)
    {
        var s = new Session(at ?? CombatTests.Field, data: Data);
        var ann = s.Join("Ann");
        var (seen, rests) = (new List<LuckInfo>(), new List<int>());
        ann.LuckSeen += seen.Add;
        ann.LuckRests += rests.Add;
        ann.GiveItem(Item.Index, 1, find: find);
        s.Run(20);
        Assert.Equal(find, ann.Pack.Slots[0].Find);
        return (s, ann, seen, rests);
    }

    // --- What they can bring --------------------------------------------------------------------

    [Fact]
    public void Every_fate_and_tune_is_told_in_words_and_can_happen()
    {
        var fates = Enum.GetValues<Fate>();
        Assert.Equal(fates.Length, fates.Select(Luck.Tell).Distinct().Count());
        Assert.Equal(6, Enum.GetValues<Tune>().Select(Luck.Tell).Distinct().Count());
        var can = Some(BladeForm.Dice, 300).SelectMany(f => Enumerable.Range(2, 11).Select(n => Luck.OfThrow(f, n))).ToHashSet();
        Assert.Empty(fates.Except(can).Except([Fate.Nothing]));
        Assert.Equal(6, Some(BladeForm.MusicBox, 300).Select(f => Luck.OfBox(f)).Distinct().Count());
        Assert.Equal(Luck.OfCoins.Length, Some(BladeForm.TwoFates, 300).Select(f => Luck.OfCoin(f)).Distinct().Count());
    }

    [Fact]
    public void No_two_are_alike_and_each_has_good_and_bad_in_it()
    {
        foreach (var grade in new[] { FindGrade.Odd, FindGrade.Relic, FindGrade.Wonder })
        {
            var throws = Some(BladeForm.Dice, 400, grade).ConvertAll(f => Enumerable.Range(2, 11).Select(n => Luck.OfThrow(f, n)).ToArray());
            Assert.All(throws, t => Assert.True(Luck.ToneOf(t[0]) == Tone.Worst && Luck.ToneOf(t[10]) == Tone.Best));
            Assert.True(throws.Select(t => string.Join(',', t)).Distinct().Count() > 395);
            var decks = Some(BladeForm.Deck, 400, grade).ConvertAll(f => Luck.OfDeck(f));
            Assert.All(decks, d => Assert.True(d.Length is >= Luck.FewestCards and <= Luck.MostCards && d.Any(f => Luck.ToneOf(f) == Tone.Best) && d.Count(f => Luck.ToneOf(f) == Tone.Worst) >= 2));
            Assert.True(decks.Select(d => string.Join(',', d)).Distinct().Count() > 390);
        }
    }

    [Fact]
    public void A_die_shows_what_is_up_and_opposite_sides_make_seven()
    {
        Assert.Equal(1, Luck.FaceOf(Quaternion.Identity));
        var random = new Random(3);
        var counts = new int[7];
        for (int i = 0; i < 60_000; i++)
        {
            Vector4 q;
            do
                q = new Vector4(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle()) * 2f - Vector4.One;
            while (q.LengthSquared() is > 1f or < 0.01f);
            var turn = Quaternion.Normalize(new Quaternion(q.X, q.Y, q.Z, q.W));
            int face = Luck.FaceOf(turn);
            counts[face]++;
            Assert.Equal(7 - face, Luck.FaceOf(Quaternion.CreateFromAxisAngle(MathF.Abs(Vector3.Transform(Vector3.UnitX, turn).Y) < 0.99f ? Vector3.UnitX : Vector3.UnitZ, MathF.PI) * turn));
        }
        Assert.All(counts[1..], c => Assert.InRange(c, 9_500, 10_500));
        Assert.True(Luck.Heads(Quaternion.Identity) && !Luck.Heads(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 3f)));
    }

    // --- Using them -----------------------------------------------------------------------------

    [Fact]
    public void Dice_roll_as_two_things_that_nobody_can_take_and_what_they_show_happens_once()
    {
        var pair = Some(BladeForm.Dice, 1)[0];
        var (s, ann, seen, rests) = With(pair);
        ann.TryLuck(0);
        s.Run(4);
        var dice = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).ToList();
        Assert.Equal(2, dice.Count);
        Assert.All(dice, d => Assert.True(Data.Items[d.Items.Item].Toy && d.Items.Find == pair));
        ann.PickUp(dice[0].Id);
        s.Run(60);
        var info = Assert.Single(seen);
        Assert.InRange(info.Roll, 2, 12);
        Assert.Equal(Luck.OfThrow(pair, info.Roll), info.Fate);
        Assert.Equal(ann.LocalId, info.By);
        // They still have the pair, and nothing else but what luck may have given them.
        Assert.Equal(pair, ann.Pack.Slots[0].Find);
        Assert.DoesNotContain(ann.Pack.Slots, i => !i.Empty && Data.Items[i.Item].Toy);
        s.Run(6 * SimConfig.TickRate);
        Assert.Equal(0, s.Server.ThrowCount);
        Assert.DoesNotContain(ann.Objects.Values, o => !o.Items.Empty && Data.Items[o.Items.Item].Toy);
        // Not again at once
        ann.TryLuck(0);
        s.Run(10);
        Assert.Equal(0, s.Server.ThrowCount);
        Assert.InRange(Assert.Single(rests), 60, Data.Luck!.DiceRest);
    }

    [Fact]
    public void Someone_who_logs_in_again_still_waits_for_their_luck()
    {
        var (s, ann, _, _) = With(Some(BladeForm.TwoFates, 1)[0]);
        ann.TryLuck(0);
        s.Run(10);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(30);
        var again = s.Join("Ann");
        var rests = new List<int>();
        again.LuckRests += rests.Add;
        again.TryLuck(0);
        s.Run(10);
        Assert.Single(rests);
    }

    [Fact]
    public void A_deck_gives_each_card_once_and_is_gone_after_the_last()
    {
        var deck = Some(BladeForm.Deck, 1)[0];
        var (s, ann, seen, _) = With(deck);
        var cards = Luck.OfDeck(deck);
        for (int i = 0; i < cards.Length; i++)
        {
            Assert.Equal(cards.Length - i, Luck.CardsLeft(deck, ann.Pack.Slots[0].Wear).Count);
            // Whatever it brought must not keep them from drawing the next one.
            s.Server.MakeWell(ann.LocalId);
            ann.TryLuck(0);
            s.Run((int)(Data.Luck!.DeckRest * SimConfig.TickRate) + 8);
            Assert.Equal(i + 1, seen.Count);
        }
        Assert.Equal(cards.Order(), seen.Select(i => i.Fate).Order());
        Assert.Equal(Enumerable.Range(0, cards.Length), seen.Select(i => (int)i.Roll).Order());
        Assert.DoesNotContain(ann.Pack.Slots, i => i.Find == deck);
    }

    [Fact]
    public void A_jar_is_gone_once_it_broke()
    {
        var jar = Some(BladeForm.Jar, 1)[0];
        var (s, ann, seen, _) = With(jar);
        ann.TryLuck(0);
        s.Run(5);
        Assert.True(ann.Pack.Slots[0].Empty);
        s.Run(90);
        Assert.Contains(Assert.Single(seen).Fate, Luck.OfJars);
        Assert.Equal(0, s.Server.ThrowCount);
    }

    [Fact]
    public void Everyone_who_hears_a_music_box_does_as_it_says()
    {
        var box = Some(BladeForm.MusicBox, 40).First(f => Luck.OfBox(f) == Tune.Hop);
        var (s, ann, _, _) = With(box);
        var (near, far) = (s.Join("Ben"), s.Join("Cat"));
        near.Teleport(CombatTests.Field.X + 5f, CombatTests.Field.Z);
        far.Teleport(CombatTests.Field.X + Data.Luck!.BoxReach + 12f, CombatTests.Field.Z);
        s.Run(20);
        float[] high = [0f, 0f, 0f];
        ClientSession[] all = [ann, near, far];
        var stood = all.Select(c => s.Server.StateOf(c.LocalId)!.Value.Position.Y).ToArray();
        ann.TryLuck(0);
        for (int i = 0; i < 6 * SimConfig.TickRate; i++)
        {
            s.Run(1);
            for (int k = 0; k < 3; k++)
                high[k] = MathF.Max(high[k], s.Server.StateOf(all[k].LocalId)!.Value.Position.Y - stood[k]);
        }
        Assert.True(high[0] > 0.8f && high[1] > 0.8f && high[2] < 0.3f, string.Join(", ", high));
        // Nobody breaks a leg.
        Assert.All(all, c => Assert.Equal(100f, s.Server.VitalsOf(c.LocalId).Health));
        s.Run((int)(Data.Luck.BoxSeconds * SimConfig.TickRate));
        Assert.Equal(0, s.Server.StandCount);
    }

    [Fact]
    public void Nobody_tempts_luck_where_everyone_arrives()
    {
        var start = GatherTests.Land.Starts[0];
        var (s, ann, seen, rests) = With(Some(BladeForm.Dice, 1)[0], new Vector3(start.X, 0f, start.Z));
        ann.TryLuck(0);
        s.Run(30);
        Assert.Empty(seen);
        Assert.Equal(0, Assert.Single(rests));
        Assert.Equal(0, s.Server.ThrowCount);
    }

    // --- Fates ----------------------------------------------------------------------------------

    public static TheoryData<Fate> Fates => [.. Enum.GetValues<Fate>()];

    [Theory]
    [MemberData(nameof(Fates))]
    public void No_fate_kills_anyone_who_is_well_or_takes_their_things(Fate fate)
    {
        var s = new Session(CombatTests.Field, data: Data, tame: false);
        var ann = s.Join("Ann");
        ann.GiveItem(Data.Find("stone_axe")!.Index, 1);
        ann.GiveItem(Data.Find("coin")!.Index, 5);
        s.Run(20);
        s.Server.Bring(ann.LocalId, fate);
        s.Run(4 * SimConfig.TickRate);
        // Whoever stands still among wolves is lost sooner or later, but not at once.
        Assert.True(s.Server.VitalsOf(ann.LocalId).Health > 5f, $"{s.Server.VitalsOf(ann.LocalId).Health}");
        Assert.Equal(5, ann.Pack.Slots.Where(i => !i.Empty && i.Item == Data.Find("coin")!.Index).Sum(i => i.Count));
        Assert.Contains(ann.Pack.Slots, i => !i.Empty && i.Item == Data.Find("stone_axe")!.Index);
    }

    [Theory]
    [InlineData(Fate.Bear, CreatureKind.Bear, 1)]
    [InlineData(Fate.Wolves, CreatureKind.Wolf, 3)]
    [InlineData(Fate.Swarm, CreatureKind.Scorpion, 3)]
    [InlineData(Fate.Hares, CreatureKind.Rabbit, 6)]
    public void Animals_come_out_of_nowhere(Fate fate, CreatureKind kind, int count)
    {
        var s = new Session(CombatTests.Field, data: Data, tame: false);
        var ann = s.Join("Ann");
        s.Run(20);
        int before = s.Server.Creatures!.All.Values.Count(c => c.Rules.Kind == kind);
        s.Server.Bring(ann.LocalId, fate);
        Assert.Equal(before + count, s.Server.Creatures.All.Values.Count(c => c.Rules.Kind == kind));
    }

    [Fact]
    public void Animals_out_of_nowhere_are_gone_for_good_when_they_are_killed()
    {
        var s = new Session(CombatTests.Field, data: Data, tame: false);
        var ann = s.Join("Ann");
        s.Run(20);
        var herd = s.Server.Creatures!;
        var before = herd.All.Keys.ToHashSet();
        s.Server.Bring(ann.LocalId, Fate.Hares);
        var hares = herd.All.Values.Where(c => !before.Contains(c.Id)).ToList();
        Assert.Equal(6, hares.Count);
        int rabbits = herd.All.Values.Count(c => c.Rules.Kind == CreatureKind.Rabbit) - 6;
        hares.ForEach(c => herd.Hurt(c, 1000, s.Server.CurrentTick));
        // Longer than it takes until others come after those that lived there.
        s.Server.CurrentTick += (uint)(Data.Animals!.ReturnTicks + 100);
        s.Run(200);
        // One or two that ran off before may have come back by now.
        Assert.InRange(herd.All.Values.Count(c => c.Rules.Kind == CreatureKind.Rabbit), 0, rabbits + 3);
    }

    [Fact]
    public void Good_luck_helps_and_the_loss_of_half_never_kills()
    {
        var s = new Session(CombatTests.Field, data: Data);
        var ann = s.Join("Ann");
        for (int i = 0; i < 8; i++)
            s.Server.Bring(ann.LocalId, Fate.Halved);
        s.Run(2);
        Assert.InRange(s.Server.VitalsOf(ann.LocalId).Health, 0.1f, 2f);
        s.Server.Bring(ann.LocalId, Fate.Mend);
        Assert.Equal(100f, s.Server.VitalsOf(ann.LocalId).Health);
        s.Server.Bring(ann.LocalId, Fate.Hunger);
        Assert.InRange(s.Server.VitalsOf(ann.LocalId).Food, 1f, 15f);
        s.Server.Bring(ann.LocalId, Fate.Feast);
        Assert.Equal(100f, s.Server.VitalsOf(ann.LocalId).Water);
        s.Server.Bring(ann.LocalId, Fate.Riches);
        s.Server.Bring(ann.LocalId, Fate.Treasure);
        s.Run(10);
        var lies = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).ToList();
        Assert.InRange(lies.Where(o => o.Items.Item == Data.Find("coin")!.Index).Sum(o => o.Items.Count), Data.Luck!.Riches / 2, Data.Luck.Riches);
        Assert.Single(lies, o => o.Items.Find.Grade >= FindGrade.Relic);
        s.Server.Bring(ann.LocalId, Fate.Steed);
        s.Run(10);
        Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Horse);
    }
}
