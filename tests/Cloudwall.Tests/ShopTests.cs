using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>How traders on the road put up their stand, sell from it, buy, and spend the night.</summary>
public sealed class ShopTests
{
    private static readonly GameData Data = LivingTests.With(("parties", "1"), ("dayMinutes", "60"));
    private static Vector3 Field => BeastTests.Field;
    private static ItemKind Item(string id) => Data.Find(id)!;
    private static int Count(ClientSession c, string item) => c.Pack.CountOf(Item(item).Index);

    private static readonly uint Alone = Enumerable.Range(1, 10000).Select(i => (uint)i << 4 | (uint)Biome.Meadow).First(look => new Caravan(look) is { Mules: 0 });
    private static readonly uint Many = Enumerable.Range(1, 10000).Select(i => (uint)i << 4 | (uint)Biome.Meadow).First(look => new Caravan(look) is { Mules: 2, Guards: 3 });

    /// <summary>A trader in the middle of the field, with someone beside the road. They have just been asked to trade.</summary>
    private static (Session S, ClientSession Ann, WorldCreatures.Party Party, List<TradeResult> Heard) Meet(uint look = 0, bool ask = true, params (string Item, int Count)[] pack)
    {
        GatherTests.Session.Caravans = look == 0 ? null : _ => look;
        var s = new Session(Field + new Vector3(0f, 0.05f, 2.6f), data: Data, roads: TradeTests.Roads());
        GatherTests.Session.Caravans = null;
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (30f, false, 0, true);
        var ann = s.Join("Ann");
        var heard = new List<TradeResult>();
        ann.Dealt += (result, _) => heard.Add(result);
        foreach (var (item, count) in pack)
            ann.GiveItem(Item(item).Index, count);
        s.Run(5);
        if (ask)
            ann.Talk(party.Trader!.Id);
        s.Run(5);
        return (s, ann, party, heard);
    }

    private static ShopView? Seen(ClientSession c) => c.Shops.Values.SingleOrDefault();
    private static IEnumerable<CampThing> Things(ClientSession c) => c.Objects.Values.Where(o => o.Kind == ObjectKind.Camp).Select(o => (CampThing)o.Form.Variant);

    private static void Until(Session s, Func<bool> so, int seconds, string what)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
            s.Run(1);
        Assert.True(so(), $"not after {seconds} s: {what}");
    }

    [Fact]
    public void They_put_up_a_stand_and_fetch_one_thing_after_the_other()
    {
        var (s, ann, party, heard) = Meet();
        Assert.Empty(heard);
        Assert.NotNull(Seen(ann));
        Assert.Empty(Things(ann));
        uint asked = s.Server.CurrentTick;
        party.Stock.Clear();
        party.Stock.AddRange([(Item("arrow"), 200), (Item("herb"), 6), (Item("iron_axe"), 1)]);
        // It hangs folded at the side of the mule, and they carry it over before they unfold it.
        Assert.Equal(StandIs.Packed, Seen(ann)!.Stand);
        Until(s, () => Seen(ann)!.Stand == StandIs.Carried, 12, "carries the stand");
        Assert.True(Vector2.Distance(party.Trader!.Trail.At(s.Server.CurrentTick), party.Mule!.Trail.At(s.Server.CurrentTick)) < 1.5f, "not from the mule");
        Assert.Empty(Things(ann));
        Until(s, () => Seen(ann)!.Stand == StandIs.Down, 10, "lays it down");
        Assert.Empty(Things(ann));
        Until(s, () => Things(ann).Contains(CampThing.Stand), 5, "a stand");
        Assert.Equal(StandIs.Up, Seen(ann)!.Stand);
        Assert.Empty(Seen(ann)!.Lots);
        // Their notes hang there from the beginning.
        Assert.Equal(party.Offers.Count, Seen(ann)!.Notes.Count);
        Until(s, () => Seen(ann)!.Phase == ShopPhase.Open, 55, "open");
        // First they carry it, and only then it lies there.
        var when = new List<uint>();
        float furthest = 0f;
        for (int lots = 1; lots <= 6; lots++)
        {
            Until(s, () => !Seen(ann)!.Carries.Empty, 12, $"carries {lots}");
            Assert.Equal(lots - 1, Seen(ann)!.Lots.Count);
            furthest = MathF.Max(furthest, Vector2.Distance(party.Trader!.Trail.At(s.Server.CurrentTick), party.Shop!.At));
            Until(s, () => Seen(ann)!.Lots.Count == lots, 12, $"lot {lots}");
            when.Add(s.Server.CurrentTick);
        }
        Assert.True(furthest > 2f, $"never went to the mule ({furthest})");
        Assert.All(when.Zip(when.Skip(1)), t => Assert.InRange(t.Second - t.First, 60u, 300u));
        Assert.True(when[^1] - asked > 20 * 30);
        // Arrows come in bundles, an axe alone, and different things lie there before the same again.
        var view = Seen(ann)!;
        Assert.Contains(view.Lots, l => l.Item.Item == Item("arrow").Index && l.Item.Count == 20 && l.Cost == TradeRules.Cost(Item("arrow"), 20));
        Assert.Contains(view.Lots, l => l.Item.Item == Item("iron_axe").Index && l.Item.Count == 1 && l.Cost == 45);
        Assert.Equal(3, view.Lots.Take(3).Select(l => l.Item.Item).Distinct().Count());
        s.Run(200);
        Assert.Equal(6, Seen(ann)!.Lots.Count);
        Assert.InRange(Vector2.Distance(party.Trader!.Trail.At(s.Server.CurrentTick), party.Shop!.Place), 0f, 0.1f);
    }

    [Fact]
    public void Whoever_buys_gets_the_whole_bundle_and_the_next_one_is_fetched()
    {
        var (s, ann, party, heard) = Meet(pack: [("coin", 30)]);
        party.Stock.Clear();
        party.Stock.AddRange([(Item("arrow"), 60), (Item("iron_sword"), 1)]);
        party.Rare = default;
        Until(s, () => Seen(ann)!.Lots.Count == 4, 110, "everything");
        int purse = party.Purse;
        var arrows = Seen(ann)!.Lots.First(l => l.Item.Item == Item("arrow").Index);
        ann.Buy(Seen(ann)!, arrows);
        ann.Buy(Seen(ann)!, arrows);
        ann.Buy(Seen(ann)!, Seen(ann)!.Lots.Single(l => l.Item.Item == Item("iron_sword").Index));
        s.Run(10);
        Assert.Equal((20, 30 - arrows.Cost, purse + arrows.Cost), (Count(ann, "arrow"), Count(ann, "coin"), party.Purse));
        Assert.Equal([TradeResult.Bought, TradeResult.Gone, TradeResult.TooFewCoins], heard);
        Assert.Equal(3, Seen(ann)!.Lots.Count);
        party.Stock.Add((Item("herb"), 2));
        Until(s, () => Seen(ann)!.Lots.Any(l => l.Item.Item == Item("herb").Index), 15, "the next");
    }

    [Fact]
    public void What_someone_offers_stays_theirs_until_they_agree_on_the_price()
    {
        var (s, ann, party, heard) = Meet(pack: [("fang", 10), ("stone", 5)]);
        party.Stock.Clear();
        party.Rare = default;
        party.Wants.Clear();
        party.Purse = 100;
        Until(s, () => Seen(ann)!.Phase == ShopPhase.Open, 65, "open");
        int Slot(string id) => ann.Pack.Slots.ToList().FindIndex(i => i.Item == Item(id).Index && !i.Empty);
        ann.Offer(Seen(ann)!, Slot("stone"), 5);
        ann.Offer(Seen(ann)!, Slot("fang"), 10);
        s.Run(8);
        Assert.Equal([TradeResult.Worthless], heard);
        Assert.Equal((ann.LocalId, 0), (Seen(ann)!.Offer!.Value.By, Seen(ann)!.Offer!.Value.Worth));
        ann.Accept(Seen(ann)!);
        Until(s, () => Seen(ann)!.Offer?.Worth > 0, 5, "a price");
        Assert.Equal(12, Seen(ann)!.Offer!.Value.Worth);
        Assert.Equal(10, Count(ann, "fang"));
        ann.TakeBack(Seen(ann)!);
        s.Run(8);
        Assert.Null(Seen(ann)!.Offer);
        Assert.Equal((10, 0), (Count(ann, "fang"), Count(ann, "coin")));
        // Whoever puts it elsewhere takes it back as well.
        ann.Offer(Seen(ann)!, Slot("fang"), 10);
        Until(s, () => Seen(ann)!.Offer?.Worth > 0, 5, "a price");
        ann.MoveItem(Slot("fang"), 20, 10);
        s.Run(10);
        Assert.Null(Seen(ann)!.Offer);
        ann.Offer(Seen(ann)!, Slot("fang"), 10);
        Until(s, () => Seen(ann)!.Offer?.Worth > 0, 5, "a price");
        ann.Accept(Seen(ann)!);
        s.Run(10);
        Assert.Equal((0, 12, 88), (Count(ann, "fang"), Count(ann, "coin"), party.Purse));
        Assert.Equal([TradeResult.Worthless, TradeResult.Gone, TradeResult.Sold], heard);
        // Now they take it to the mule.
        Assert.True(Seen(ann)!.Bought.Item == Item("fang").Index || Seen(ann)!.Carries.Item == Item("fang").Index);
        Until(s, () => Seen(ann)!.Bought.Empty && Seen(ann)!.Carries.Item == Item("fang").Index, 5, "carries it");
        Until(s, () => Seen(ann)!.Carries.Empty, 10, "puts it away");
        // They can't pay for more than they have coins for.
        party.Purse = 5;
        ann.GiveItem(Item("fang").Index, 10);
        s.Run(5);
        ann.Offer(Seen(ann)!, Slot("fang"), 10);
        Until(s, () => Seen(ann)!.Offer?.Worth > 0, 10, "a price for some");
        Assert.Equal((4, 4), (Seen(ann)!.Offer!.Value.Item.Count, Seen(ann)!.Offer!.Value.Worth));
    }

    [Fact]
    public void A_job_is_taken_on_with_an_arrow_through_the_note()
    {
        var (s, ann, party, heard) = Meet();
        party.Offers.Clear();
        party.Offers.AddRange([new Job(JobKind.Bring, "fang", 8, 34), new Job(JobKind.Hunt, "Rabbit", 1, 5)]);
        Until(s, () => Seen(ann)!.Notes.Count == 2, 65, "notes");
        ann.Pin(Seen(ann)!, 0);
        s.Run(5);
        Assert.Equal([TradeResult.NeedsArrow], heard);
        Assert.Empty(ann.Jobs);
        ann.GiveItem(Item("arrow").Index, 3);
        s.Run(5);
        ann.Pin(Seen(ann)!, 0);
        s.Run(10);
        Assert.Equal((2, 1, 1), (Count(ann, "arrow"), ann.Jobs.Count, party.Offers.Count));
        Assert.Equal([ann.LocalId, 0u], Seen(ann)!.Notes.Select(n => n.By));
        ann.Pin(Seen(ann)!, 0);
        s.Run(10);
        Assert.Equal((2, 1), (Count(ann, "arrow"), ann.Jobs.Count));
        ann.Unpin(Seen(ann)!, 0);
        s.Run(10);
        Assert.Empty(ann.Jobs);
        Assert.Equal((2, 0u), (party.Offers.Count, Seen(ann)!.Notes[0].By));
        ann.Pin(Seen(ann)!, 0);
        ann.GiveItem(Item("fang").Index, 8);
        s.Run(10);
        ann.HandIn(Seen(ann)!, 0);
        s.Run(10);
        Assert.Equal((34, 0, 0), (Count(ann, "coin"), Count(ann, "fang"), ann.Jobs.Count));
        Assert.Equal([TradeResult.NeedsArrow, TradeResult.TookJob, TradeResult.Gone, TradeResult.GaveUp, TradeResult.TookJob, TradeResult.Paid], heard);
    }

    [Fact]
    public void Once_nobody_is_near_they_pack_up_and_go_on()
    {
        var (s, ann, party, _) = Meet();
        party.Stock.Clear();
        party.Stock.AddRange([(Item("arrow"), 60), (Item("herb"), 2)]);
        party.Rare = default;
        Until(s, () => Seen(ann)!.Lots.Count == 4, 110, "everything");
        Assert.Empty(party.Stock);
        var at = party.Trader!.Trail.At(s.Server.CurrentTick);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 30f));
        Until(s, () => Seen(ann)!.Phase == ShopPhase.Folds, 10, "folds");
        Assert.Contains(CampThing.Stand, Things(ann));
        // Whoever comes back in time can still trade.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 2.6f));
        s.Run(5);
        ann.Talk(party.Trader.Id);
        Until(s, () => Seen(ann)!.Phase == ShopPhase.Open, 5, "open again");
        Until(s, () => Seen(ann)!.Lots.Count == 4, 110, "everything again");
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 30f));
        Until(s, () => Seen(ann) == null, 90, "gone");
        s.Run(5);
        Assert.Empty(Things(ann));
        Assert.Equal([(Item("herb").Index, 2), (Item("arrow").Index, 60)], party.Stock.Select(l => (l.Item.Index, l.Count)).Order());
        s.Run(300);
        Assert.True(Vector2.Distance(at, party.Trader.Trail.At(s.Server.CurrentTick)) > 5f);
    }

    [Fact]
    public void Whoever_travels_alone_sits_down_behind_a_rug()
    {
        var (s, ann, party, heard) = Meet(Alone, pack: ("fang", 10));
        Assert.Empty(party.Mules);
        Until(s, () => Things(ann).Contains(CampThing.Pack), 6, "takes the pack off");
        Assert.DoesNotContain(CampThing.Rug, Things(ann));
        Until(s, () => Things(ann).Contains(CampThing.Rug), 6, "a rug");
        var at = party.Trader!.Trail.At(s.Server.CurrentTick);
        party.Stock.Clear();
        party.Rare = default;
        party.Stock.Add((Item("arrow"), 200));
        Until(s, () => Seen(ann)!.Lots.Count == 5, 80, "goods");
        Assert.True(Seen(ann)!.Rug);
        // They never got up.
        Assert.InRange(Vector2.Distance(at, party.Trader.Trail.At(s.Server.CurrentTick)), 0f, 0.2f);
        s.Run(70);
        Assert.Equal(Stance.Sits, party.Trader.Trail.Latest.Stance);
        party.Purse = 100;
        ann.Offer(Seen(ann)!, ann.Pack.Slots.ToList().FindIndex(i => i.Item == Item("fang").Index), 10);
        s.Run(20);
        Assert.Equal(Stance.Reaches, party.Trader.Trail.Latest.Stance);
        Until(s, () => Seen(ann)!.Offer?.Worth > 0, 5, "a price");
        ann.Accept(Seen(ann)!);
        s.Run(5);
        Assert.Equal([TradeResult.Sold], heard);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        Until(s, () => Things(ann).Any() == false && Seen(ann) == null, 60, "all packed up");
    }

    [Fact]
    public void Whoever_kills_a_trader_sees_all_of_it_fly_off_the_stand()
    {
        var (s, ann, party, _) = Meet(pack: ("iron_sword", 1));
        party.Stock.Clear();
        party.Rare = default;
        party.Stock.Add((Item("arrow"), 60));
        Until(s, () => Seen(ann)!.Lots.Count == 3, 110, "goods");
        foreach (var guard in party.Guards.ToList())
            s.Server.Creatures!.Hurt(guard, 1000, s.Server.CurrentTick);
        s.Server.KillForTests(party.Trader!, ann.LocalId);
        s.Run(10);
        Assert.Null(Seen(ann));
        Assert.Equal(60, ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop && o.Items.Item == Item("arrow").Index).Sum(o => o.Items.Count));
        Assert.Contains(CampThing.Stand, Things(ann));
        // The empty stand is gone with the last of them.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 500f));
        s.Run(60);
        Assert.Empty(party.Standing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_a_trader_is_about_to_fetch_is_not_lost(bool killed)
    {
        var (s, ann, party, _) = Meet();
        party.Stock.Clear();
        party.Rare = s.Server.RarePart();
        var rare = party.Rare;
        Assert.False(rare.Empty);
        // They have decided on it, and are on their way to the mule.
        Until(s, () => party.Rare.Empty, 60, "goes to fetch it");
        Assert.True(party.Shop!.Carries.Empty && party.Shop.Lots.All(l => l == null));
        if (killed)
        {
            foreach (var guard in party.Guards.ToList())
                s.Server.Creatures!.Hurt(guard, 1000, s.Server.CurrentTick);
            s.Server.KillForTests(party.Trader!, ann.LocalId);
            s.Run(10);
            Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop && o.Items.Find == rare.Find);
        }
        else
        {
            s.Server.Creatures!.Alarm(party, new WorldCreatures.Person(99, Field + new Vector3(0f, 0f, 3f)), s.Server.CurrentTick);
            Until(s, () => Seen(ann) == null, 150, "packed up");
            Assert.Equal(rare.Find, party.Rare.Find);
        }
    }

    [Fact]
    public void Someone_who_is_attacked_leaves_it_all_and_comes_back_for_it()
    {
        var (s, ann, party, heard) = Meet();
        party.Stock.Clear();
        party.Rare = default;
        party.Stock.Add((Item("arrow"), 60));
        Until(s, () => Seen(ann)!.Lots.Count == 3, 110, "goods");
        s.Server.Creatures!.Alarm(party, new WorldCreatures.Person(99, Field + new Vector3(0f, 0f, 3f)), s.Server.CurrentTick);
        s.Run(60);
        Assert.Equal(3, Seen(ann)!.Lots.Count);
        ann.Buy(Seen(ann)!, Seen(ann)!.Lots[0]);
        s.Run(5);
        Assert.Equal(TradeResult.Scared, Assert.Single(heard));
        // They ran away first, and carry the stand back to the mule as well.
        Until(s, () => Seen(ann) == null, 150, "packed up");
        Assert.Equal(60, Assert.Single(party.Stock).Count);
        Assert.Empty(party.Standing);
    }

    // --- At night -------------------------------------------------------------------------------

    [Fact]
    public void At_night_they_camp_beside_the_road_and_one_keeps_watch()
    {
        var (s, ann, party, heard) = Meet(Many);
        Until(s, () => Seen(ann)!.Lots.Count == 1, 85, "open");
        s.Server.PassTimeForTests(0.3f);
        Until(s, () => Seen(ann) == null, 100, "packs up");
        Until(s, () => party.Camp != null, 10, "a place for the night");
        ann.Talk(party.Trader!.Id);
        var camp = party.Camp!;
        Assert.InRange(MathF.Abs(camp.At.Y - Field.Z), 6f, 16f);
        s.Run(5);
        Assert.DoesNotContain(CampThing.Shelter, Things(ann));
        Until(s, () => Things(ann).Contains(CampThing.Shelter), 40, "a tent");
        Assert.DoesNotContain(ann.Objects.Values, o => o.Kind == ObjectKind.Campfire);
        Until(s, () => ann.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire), 30, "a fire");
        s.Run(20 * 30);
        Assert.Equal(Stance.Sits, party.Trader.Trail.Latest.Stance);
        s.Server.MoveTo(ann.LocalId, new Vector3(camp.At.X, Field.Y + 0.1f, camp.At.Y) + new Vector3(0f, 0f, 30f));
        s.Run(80 * 30);
        Assert.True(party.Trader.Trail.Latest.Stance == Stance.Sleeps, $"{party.Trader.Trail.Latest} at {s.Server.CurrentTick}, bed {camp.Bed}, fire {camp.At}, sits until {camp.SitsUntil}, leaves {camp.Leaves}, ran {party.ScaredUntil}");
        Assert.Equal(party.Guards.Count - 1, party.Guards.Count(g => g.Trail.Latest.Stance == Stance.Sleeps));
        var watch = Assert.Single(party.Guards, g => g.Trail.Latest.Stance != Stance.Sleeps);
        var walked = new HashSet<(int, int)>();
        for (int i = 0; i < 60; i++)
        {
            s.Run(30);
            var at = watch.Trail.At(s.Server.CurrentTick);
            Assert.InRange(Vector2.Distance(at, camp.At), 3f, 9f);
            walked.Add(((int)at.X / 2, (int)at.Y / 2));
        }
        Assert.True(walked.Count > 3, "stands in one place");
        Assert.All(party.Mules, m => Assert.InRange(Vector2.Distance(m.Trail.At(s.Server.CurrentTick), camp.At), 2f, 7f));
        // Nobody trades now, and in the morning they go on.
        var asks = party.Trader.Trail.At(s.Server.CurrentTick);
        s.Server.MoveTo(ann.LocalId, new Vector3(asks.X, Field.Y + 0.1f, asks.Y) + new Vector3(1.5f, 0f, 0f));
        s.Run(5);
        heard.Clear();
        ann.Talk(party.Trader.Id);
        s.Run(5);
        Assert.Equal([TradeResult.Closed], heard);
        s.Server.PassTimeForTests(0.3f);
        Until(s, () => party.Camp == null, 60, "leaves");
        s.Run(5);
        Assert.Empty(Things(ann));
        s.Run(60 * 30);
        Assert.InRange(MathF.Abs(party.Trader.Trail.At(s.Server.CurrentTick).Y - Field.Z), 0f, 0.6f);
    }

    [Fact]
    public void Whoever_comes_by_at_night_finds_them_asleep()
    {
        var (s, ann, party, _) = Meet(ask: false);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 500f));
        s.Run(60);
        Assert.False(party.Appeared);
        s.Server.PassTimeForTests(0.3f);
        s.Run(120);
        Assert.NotNull(party.Camp);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 60f));
        s.Run(60);
        Assert.Equal(Stance.Sleeps, party.Trader!.Trail.Latest.Stance);
        Assert.Contains(CampThing.Shelter, Things(ann));
        Assert.Contains(ann.Objects.Values, o => o.Kind == ObjectKind.Campfire);
    }
}
