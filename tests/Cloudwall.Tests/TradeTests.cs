using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Coins, traders and jobs.</summary>
public sealed class TradeTests
{
    private static readonly GameData Data = LivingTests.With(("parties", "1"));
    private static readonly TradeRules Rules = Data.Trade!;
    private static readonly ushort Coin = Rules.Coin.Index;
    private static Vector3 Field => BeastTests.Field;
    private static ItemKind Item(string id) => Data.Find(id)!;

    /// <summary>Some who are like most others: one guard with a sword, and one mule.</summary>
    internal static readonly uint Pair = Enumerable.Range(1, 10000).Select(i => (uint)i << 4 | (uint)Biome.Meadow).First(look => new Caravan(look) is { Guards: 1, Mules: 1, Wealth: 1 } c && c.ArmsOf(CreatureKind.Guard, 0).Weapon.Family == FindSort.Blade);

    /// <summary>Straight ways through the open field, one behind the other.</summary>
    internal static RoadMap Roads(float length = 60f, int starts = 0, LandMap? land = null)
    {
        Vector2 middle = new(Field.X, Field.Z), a = middle - new Vector2(length / 2f, 0f), b = middle + new Vector2(length / 2f, 0f), c = b + new Vector2(0f, 1200f);
        return RoadMap.Create((land ?? GatherTests.Land).Id, [new("A", a.X, a.Y), new("B", b.X, b.Y), new("C", c.X, c.Y)], starts, [new RoadWay(0, 1, [a, middle, b])]);
    }

    /// <summary>A trader in the middle of the field, with someone beside them.</summary>
    private static (Session S, ClientSession Ann, WorldCreatures.Party Party) Meet(GameData? data = null, IWorldStore? store = null, params (string Item, int Count)[] pack)
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 2f), store, data ?? Data, roads: Roads());
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (30f, false, 0, false);
        var ann = s.Join("Ann");
        foreach (var (item, count) in pack)
            ann.GiveItem(Item(item).Index, count);
        s.Run(5);
        // On islands they stay in one place, and have everything on their counter at once.
        party.Post = (party.Trader!.Trail.At(s.Server.CurrentTick), 0f);
        party.Trader.Home = party.Post.Value.At;
        party.Counter = 0f;
        s.Run(15);
        Assert.NotNull(Seen(ann));
        return (s, ann, party);
    }

    private static ShopView? Seen(ClientSession c) => c.Shops.Values.SingleOrDefault();

    /// <summary>Clears the counter, and puts something onto it.</summary>
    private static void Lay(Session s, WorldCreatures.Party party, params (string Item, int Count)[] goods)
    {
        party.Stock.Clear();
        party.Rare = default;
        Array.Clear(party.Shop!.Lots);
        for (int i = 0; i < goods.Length; i++)
            party.Shop.Lots[i] = (GameData.New(Item(goods[i].Item), goods[i].Count), TradeRules.Cost(Item(goods[i].Item), goods[i].Count));
        party.Shop.Changed();
        s.Run(8);
    }

    /// <summary>Other work than there was before.</summary>
    private static void Hang(Session s, WorldCreatures.Party party, params Job[] jobs)
    {
        party.Offers.Clear();
        party.Offers.AddRange(jobs);
        party.Shop!.Notes.Clear();
        party.Shop.Notes.AddRange(jobs.Select(j => (j, 0u)));
        party.Shop.Changed();
        s.Run(8);
    }

    private static ShopLot Lot(ClientSession c, string item) => Seen(c)!.Lots.First(l => l.Item.Item == Item(item).Index);
    private static int Slot(ClientSession c, string item) => Enumerable.Range(0, c.Pack.Slots.Count).First(i => c.Pack.Slots[i].Item == Item(item).Index && !c.Pack.Slots[i].Empty);

    /// <summary>Offers something, and agrees to whatever they say.</summary>
    private static void Sell(Session s, ClientSession c, int slot, int count)
    {
        c.Offer(Seen(c)!, slot, count);
        for (int i = 0; i < 90 && Seen(c)!.Offer is not { Worth: > 0 }; i++)
            s.Run(1);
        c.Accept(Seen(c)!);
        s.Run(8);
    }

    private static int Count(ClientSession c, string item) => c.Pack.CountOf(Item(item).Index);

    private static List<(TradeResult Result, int Coins)> Listen(ClientSession c)
    {
        var heard = new List<(TradeResult, int)>();
        c.Dealt += (result, coins) => heard.Add((result, coins));
        return heard;
    }

    // --- The numbers ----------------------------------------------------------------------------

    [Fact]
    public void Nobody_gets_rich_by_buying_making_and_selling()
    {
        var data = LivingTests.Real;
        var trade = data.Trade!;
        var sold = trade.Stock.Select(l => l.Item.Index).ToHashSet();
        // What everything costs that can be bought, or made of what can be bought.
        var cost = trade.Stock.ToDictionary(l => l.Item.Index, l => l.Item.Value);
        for (bool more = true; more;)
        {
            more = false;
            foreach (var recipe in data.Recipes)
                if (recipe.Needs.All(n => cost.ContainsKey(n.Kind.Index)))
                {
                    float each = recipe.Needs.Sum(n => cost[n.Kind.Index] * n.Count) / recipe.Count;
                    if (each < cost.GetValueOrDefault(recipe.Makes.Index, float.MaxValue) - 0.0001f)
                        (cost[recipe.Makes.Index], more) = (each, true);
                }
        }
        foreach (var (item, each) in cost)
            Assert.True(data.Items[item].Value * trade.BuysFor * trade.WantedFor <= each, $"{data.Items[item].Id} costs {each} and sells for {data.Items[item].Value * trade.BuysFor * trade.WantedFor}");
        foreach (var (item, count, pay) in trade.Jobs.Bring)
        {
            Assert.True(!cost.TryGetValue(item.Index, out float each) || pay <= each * count, $"{item.Id} can be bought for a job");
            // Nobody would bring it if they got more by selling it.
            Assert.True(pay > trade.Worth(GameData.New(item, 1) with { Count = (ushort)count }, data, wanted: true), $"{item.Id} is worth more than the job");
        }
        Assert.All(data.Items.Where(i => i.Large), i => Assert.Equal(0f, i.Value));
    }

    [Fact]
    public void Worn_things_are_worth_less_and_relics_more()
    {
        var axe = GameData.New(Item("iron_axe"), 1);
        Assert.Equal(18, Rules.Worth(axe, Data, wanted: false));
        Assert.Equal(27, Rules.Worth(axe, Data, wanted: true));
        Assert.Equal(9, Rules.Worth(axe with { Wear = 200 }, Data, wanted: false));
        Assert.Equal(54, Rules.Worth(axe with { Traits = Trait.Sharp }, Data, wanted: false));
        Assert.Equal(0, Rules.Worth(GameData.New(Item("stone"), 20), Data, wanted: false));
        Assert.Equal(0, Rules.Worth(GameData.New(Item("coin"), 20), Data, wanted: false));
        Assert.Equal(1, TradeRules.Cost(Item("arrow"), 1));
        Assert.Equal(12, TradeRules.Cost(Item("arrow"), 30));
    }

    [Fact]
    public void The_roads_of_the_mainland_lead_from_place_to_place()
    {
        var land = MainlandTests.Land;
        var roads = RoadMap.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mainland.cwroads")));
        Assert.Equal(land.Id, roads.Land);
        Assert.Equal(land.Starts.Select(s => s.Name), roads.Places.Take(roads.Starts).Select(p => p.Name));
        Assert.Equal(roads.Write(), RoadMap.Read(roads.Write()).Write());
        var reached = new HashSet<int> { 0 };
        for (int i = 0; i < roads.Ways.Count; i++)
            foreach (var way in roads.Ways)
                if (reached.Contains(way.From) || reached.Contains(way.To))
                    reached.UnionWith([way.From, way.To]);
        Assert.Equal(roads.Places.Count, reached.Count);
        int on = 0, all = 0, steep = 0;
        foreach (var way in roads.Ways)
        {
            foreach (var (place, end) in new[] { (way.From, 0f), (way.To, way.Length) })
                Assert.InRange(Vector2.Distance(new Vector2(roads.Places[place].X, roads.Places[place].Z), way.At(end)), 0f, 60f);
            float before = float.NaN;
            for (float along = 0f; along <= way.Length; along += 2f)
            {
                var at = way.At(along);
                float height = land.SurfaceAt(at.X, at.Y);
                Assert.True(float.IsFinite(height), $"no ground at {at}");
                steep += MathF.Abs(height - before) > 2f ? 1 : 0;
                Assert.False(MathF.Abs(height - before) > 4f, $"a step of {height - before} at {at}");
                before = height;
                all++;
                on += land.IsRoad((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y)) ? 1 : 0;
                Assert.InRange(way.Nearest(at, along, 10f), along - 1.1f, along + 1.1f);
            }
        }
        Assert.True(steep < 20, $"{steep} of {all} are steep");
        // Not where they cross water.
        Assert.True(on > all * 0.9f, $"{on} of {all}");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Hunt,Wolf,3,30,1,0,0")]
    [InlineData("Bring,cloud_silk,5,80,0,0,0;Scout,Swamp 1,1,40,1,-126.5,1996")]
    public void Jobs_are_saved_as_text(string text)
    {
        var jobs = Job.Load(text);
        Assert.Equal(text, Job.Save(jobs));
        var w = new PacketWriter();
        w.VarUInt((uint)jobs.Length);
        foreach (var job in jobs)
            job.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(jobs, Job.ReadAll(ref r));
        Assert.True(r.Complete);
        Assert.Equal(jobs, Job.Load("Dance,x,1,1,1,0,0;" + text + ";Hunt,Wolf,many,1,1,0,0;;Hunt"));
    }

    // --- On the road ----------------------------------------------------------------------------

    [Fact]
    public void They_walk_along_the_road_together_and_turn_around_at_its_end()
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 12f), data: LivingTests.With(("parties", "1"), ("haltMinutes", "0.05")), roads: Roads());
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (5f, false, 0, false);
        var ann = s.Join("Ann");
        Assert.Equal([CreatureKind.Trader, CreatureKind.Guard, CreatureKind.Mule], ann.Creatures.Values.Select(c => c.Kind).Order());
        var trader = party.Trader!;
        float last = trader.Trail.At(s.Server.CurrentTick).X, still = 0f;
        for (int i = 0; i < 25 * 30; i++)
        {
            s.Run(1);
            float x = trader.Trail.At(s.Server.CurrentTick).X;
            // Without a break, and never backward.
            still = x - last < 0.02f && i > 60 ? still + 1f : 0f;
            Assert.True(still < 3f, $"stood still after {i} ticks at {x - Field.X}");
            Assert.InRange(x - last, -0.001f, 0.12f);
            last = x;
            foreach (var member in party.Members)
                Assert.InRange(Vector2.Distance(member.Trail.At(s.Server.CurrentTick), trader.Trail.At(s.Server.CurrentTick)), 0f, 5f);
        }
        var stock = party.Stock.ToList();
        s.Run(20 * 30);
        // They rested there, got new things and went back.
        Assert.NotEqual(stock, party.Stock);
        Assert.True(party.Back);
        s.Run(20 * 30);
        Assert.True(trader.Trail.At(s.Server.CurrentTick).X < last - 10f);
        Assert.InRange(MathF.Abs(trader.Trail.At(s.Server.CurrentTick).Y - Field.Z), 0f, 0.5f);
    }

    [Fact]
    public void Far_from_everyone_they_walk_on_as_a_number()
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 500f), data: Data, roads: Roads());
        var party = Assert.Single(s.Server.Creatures!.Parties);
        var ann = s.Join("Ann");
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (5f, false, 0, false);
        s.Run(300);
        Assert.Null(party.Trader);
        Assert.DoesNotContain(s.Server.Creatures.All.Values, c => c.Party != null);
        Assert.InRange(party.Along, 5f + 17f, 5f + 19f);
        // Someone comes, and goes again.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 60f));
        s.Run(30);
        Assert.Equal(3, party.Members.Count());
        Assert.Equal(3, ann.Creatures.Values.Count(c => c.Kind >= CreatureKind.Trader));
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 500f));
        s.Run(30);
        Assert.Empty(party.Members);
        Assert.DoesNotContain(ann.Creatures.Values, c => c.Kind >= CreatureKind.Trader);
    }

    [Fact]
    public void A_wall_across_the_road_turns_them_back()
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 12f), data: Data, roads: Roads());
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (20f, false, 0, false);
        s.Join("Ann");
        float wall = Field.X + 5f;
        s.Wall = (a, b) => (a.X < wall) != (b.X < wall);
        float furthest = float.MinValue;
        for (int i = 0; i < 40 * 30; i++)
        {
            s.Run(1);
            furthest = MathF.Max(furthest, party.Trader!.Trail.At(s.Server.CurrentTick).X);
        }
        Assert.InRange(furthest, wall - 8f, wall);
        Assert.True(party.Trader!.Trail.At(s.Server.CurrentTick).X < furthest - 5f);
    }

    // --- Dealing --------------------------------------------------------------------------------

    [Fact]
    public void Someone_with_a_stall_has_everything_out_and_looks_at_whoever_comes()
    {
        var (s, ann, party) = Meet(pack: [("coin", 50)]);
        Assert.Equal((ShopKind.Stall, ShopPhase.Open, party.Purse, Rules.Wants), (Seen(ann)!.Kind, Seen(ann)!.Phase, Seen(ann)!.Purse, Seen(ann)!.Wants.Count));
        Assert.Equal(Math.Min(ShopShape.Notes, Rules.Jobs.Offers), Seen(ann)!.Notes.Count);
        // The counter is full, or they have nothing left to put there.
        Assert.True(Seen(ann)!.Lots.Count == ShopShape.Room(ShopKind.Stall) || Seen(ann)!.Lots.Count > 0 && party.Stock.Count == 0);
        Assert.DoesNotContain(ann.Objects.Values, o => o.Kind == ObjectKind.Camp);
        s.Run(300);
        Assert.InRange(Vector2.Distance(party.Post!.Value.At, party.Trader!.Trail.At(s.Server.CurrentTick)), 0f, 0.6f);
        var me = ann.Predicted.Position;
        Assert.Equal(0f, MathF.IEEERemainder(party.Trader.Trail.Latest.Facing - Leg.FacingTo(party.Trader.Trail.Latest.To, new Vector2(me.X, me.Z)), MathF.Tau), 0.4f);
        // Nobody buys anything from far away.
        Lay(s, party, ("arrow", 20));
        var view = Seen(ann)!;
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        s.Run(5);
        ann.Buy(view, view.Lots[0]);
        s.Run(8);
        Assert.Equal((50, 0), (Count(ann, "coin"), Count(ann, "arrow")));
        // They only wait there. When night comes, nobody packs up.
        s.Run(600);
        Assert.NotNull(party.Shop!.Lots[0]);
    }

    [Fact]
    public void Someone_without_a_stall_holds_out_one_thing_after_the_other()
    {
        var (s, ann, party) = Meet(pack: [("coin", 50), ("fang", 4), ("arrow", 2)]);
        (party.Shop, party.Counter) = (null, null);
        party.Stock.Clear();
        party.Rare = default;
        party.Stock.AddRange([(Item("herb"), 6), (Item("iron_axe"), 1)]);
        party.Offers.Clear();
        party.Offers.Add(new Job(JobKind.Hunt, "Wolf", 2, 30));
        party.Wants.Clear();
        party.Purse = 100;
        void Until(Func<bool> so, string what)
        {
            for (int i = 0; i < 300 && !so(); i++)
                s.Run(1);
            Assert.True(so(), what);
        }
        var shown = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            Until(() => Seen(ann) is { Kind: ShopKind.Hands } v && v.Lots.Count + v.Notes.Count == 1, "they hold nothing out");
            Assert.Equal(Stance.Shows, party.Trader!.Trail.Latest.Stance);
            shown.Add(Seen(ann)!.Notes.Count > 0 ? "note" : Data.Items[Seen(ann)!.Lots[0].Item.Item].Id);
            if (i == 2)
                break;
            ann.Next(Seen(ann)!);
            Until(() => Seen(ann)!.Lots.Count + Seen(ann)!.Notes.Count == 0, "they still hold it");
        }
        Assert.Equal(["herb", "iron_axe", "note"], shown);
        Assert.Equal(6, party.Stock.Where(l => l.Item == Item("herb")).Sum(l => l.Count));
        // An arrow through what they hold. Then they put it away, and take out the next thing.
        ann.Pin(Seen(ann)!, 0);
        s.Run(8);
        Assert.Single(ann.Jobs);
        Until(() => Seen(ann)!.Lots.Count == 1, "nothing comes after the note");
        // Something of hers goes into the other hand meanwhile.
        Sell(s, ann, Slot(ann, "fang"), 4);
        Assert.Equal(0, Count(ann, "fang"));
        Until(() => Seen(ann)!.Bought.Empty, "they keep it in their hand");
        int had = Count(ann, "coin");
        Until(() => Seen(ann)!.Lots.Count == 1, "they hold nothing out any more");
        while (Seen(ann)!.Lots[0].Cost > had)
        {
            ann.Next(Seen(ann)!);
            Until(() => Seen(ann)!.Lots.Count == 0, "they still hold it");
            Until(() => Seen(ann)!.Lots.Count == 1, "nothing comes");
        }
        var lot = Seen(ann)!.Lots[0];
        ann.Buy(Seen(ann)!, lot);
        s.Run(8);
        Assert.Equal((had - lot.Cost, lot.Item.Count), (Count(ann, "coin"), ann.Pack.CountOf(lot.Item.Item)));
        // Once nobody is there they put it away and stand around.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        Until(() => party.Shop!.Lots[0] == null && party.Trader!.Trail.Latest.Stance == Stance.Free, "they hold it out to nobody");
    }

    [Fact]
    public void Buying_and_selling_moves_coins_and_things_together()
    {
        var (s, ann, party) = Meet(pack: [("coin", 50), ("fang", 10)]);
        party.Wants.Clear();
        party.Purse = 13;
        Lay(s, party, ("arrow", 30), ("iron_sword", 1));
        var heard = Listen(ann);
        var (view, arrows, sword) = (Seen(ann)!, Lot(ann, "arrow"), Lot(ann, "iron_sword"));
        ann.Buy(view, arrows);
        s.Run(8);
        Assert.Equal((38, 30, 25), (Count(ann, "coin"), Count(ann, "arrow"), party.Purse));
        // That is gone, and never cost less.
        ann.Buy(view, arrows);
        ann.Buy(view, sword with { Cost = 1 });
        s.Run(8);
        Assert.Equal(38, Count(ann, "coin"));
        Sell(s, ann, Slot(ann, "fang"), 10);
        Assert.Equal((50, 0, 13), (Count(ann, "coin"), Count(ann, "fang"), party.Purse));
        ann.Buy(view, sword);
        s.Run(8);
        Assert.Equal([(TradeResult.Bought, 12), (TradeResult.Gone, 0), (TradeResult.Gone, 0), (TradeResult.Sold, 12), (TradeResult.TooFewCoins, 80)], heard);
        // Not even one of them
        for (int i = 0; i < 300 && !Seen(ann)!.Bought.Empty; i++)
            s.Run(1);
        ann.GiveItem(Item("iron_vest").Index, 1);
        s.Run(5);
        heard.Clear();
        ann.Offer(Seen(ann)!, Slot(ann, "iron_vest"), 1);
        s.Run(8);
        Assert.Equal([(TradeResult.PurseEmpty, 0)], heard);
    }

    [Fact]
    public void Nothing_is_lost_when_there_is_no_room()
    {
        var (s, ann, party) = Meet(pack: [("coin", 400)]);
        party.Purse = 50;
        var heard = Listen(ann);
        // Every slot is taken by something that doesn't stack.
        for (int i = 0; i < 40; i++)
            ann.GiveItem(Item("straw_hat").Index, 1);
        s.Run(10);
        Lay(s, party, ("iron_axe", 1));
        ann.Buy(Seen(ann)!, Lot(ann, "iron_axe"));
        s.Run(5);
        Assert.Equal((400, 0), (Count(ann, "coin"), Count(ann, "iron_axe")));
        Sell(s, ann, ann.Pack.Slots.Count - 1, 1);
        Assert.Equal((TradeResult.NoRoom, 0), heard[0]);
        // One hat fewer makes room for the coins it is worth.
        Assert.Equal((TradeResult.Sold, 1), heard[1]);
        Assert.Equal(401, Count(ann, "coin"));
    }

    [Fact]
    public void A_deal_that_fails_leaves_the_pack_exactly_as_it_was()
    {
        var (s, ann, party) = Meet(pack: [("coin", 200), ("coin", 200)]);
        ann.MoveItem(1, 5, 100);
        ann.MoveItem(0, 6, 100);
        for (int i = 0; i < 40; i++)
            ann.GiveItem(Item("straw_hat").Index, 1);
        s.Run(10);
        Lay(s, party, ("iron_axe", 1));
        Assert.Equal(4, ann.Pack.Slots.Count(i => i.Item == Coin && !i.Empty));
        ItemStack[] before = [.. ann.Pack.Slots];
        var heard = Listen(ann);
        ann.Buy(Seen(ann)!, Lot(ann, "iron_axe"));
        s.Run(5);
        Assert.Equal([(TradeResult.NoRoom, 0)], heard);
        // Whatever changes next shows what the server has.
        ann.GiveItem(Item("straw_hat").Index, 1);
        ann.MoveItem(8, 9, 1);
        s.Run(5);
        Assert.Equal(before, ann.Pack.Slots);
    }

    [Fact]
    public void Two_who_trade_at_once_never_make_or_lose_a_coin()
    {
        var (s, ann, party) = Meet(pack: [("coin", 150), ("fang", 20), ("hide", 20), ("iron_axe", 1)]);
        var ben = s.Join("Ben");
        ben.GiveItem(Coin, 100);
        s.Run(5);
        var random = new Random(4);
        int Coins() => party.Purse + s.Clients.Sum(c => c.Pack.CountOf(Coin));
        int all = Coins();
        for (int i = 0; i < 1500; i++)
        {
            var who = s.Clients[random.Next(2)];
            var view = Seen(who)!;
            switch (random.Next(7))
            {
                case 0 or 1 when view.Lots.Count > 0: who.Buy(view, view.Lots[random.Next(view.Lots.Count)]); break;
                case 2 or 3 when random.Next(who.Pack.Slots.Count) is var slot && !who.Pack.Slots[slot].Empty: who.Offer(view, slot, random.Next(1, who.Pack.Slots[slot].Count + 2)); break;
                case 4: who.MoveItem(random.Next(who.Pack.Slots.Count), random.Next(who.Pack.Slots.Count), random.Next(1, 30)); break;
                case 5: who.Accept(view); break;
                case 6 when random.Next(10) == 0: who.TakeBack(view); break;
            }
            s.Run(random.Next(3));
        }
        s.Run(10);
        Assert.Equal(all, Coins());
        Assert.True(ann.Joined && ben.Joined);
    }

    [Fact]
    public void Where_new_players_arrive_nobody_trades_or_is_robbed()
    {
        // The peaceful place is the start of the test land.
        var start = GatherTests.Land.Starts[0];
        var a = new Vector2(start.X, start.Z);
        var roads = RoadMap.Create(GatherTests.Land.Id, [start, new("B", a.X + 30f, a.Y)], 1, [new RoadWay(0, 1, [a, a + new Vector2(30f, 0f)])]);
        var s = new Session(new Vector3(a.X + 10f, GatherTests.Land.SurfaceAt(a.X + 10f, a.Y + 1f) + 0.05f, a.Y + 1f), data: Data, roads: roads);
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (10f, false, 0, true);
        var ann = s.Join("Ann");
        ann.GiveItem(Item("stone_axe").Index, 1);
        var heard = Listen(ann);
        ann.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.Null(Seen(ann));
        Assert.Equal([(TradeResult.NotHere, 0)], heard);
        s.Until(() => s.Server.CurrentTick % 90 == 0, ann, new Vector3(party.Trader.Trail.At(s.Server.CurrentTick).X, 0f, a.Y));
        Assert.All(party.Members, c => Assert.Equal(c.Most, c.Health));
        Assert.Equal(0u, party.ScaredUntil);
    }

    [Theory]
    [InlineData(59.4f, false)]
    [InlineData(60.6f, true)]
    public void Nobody_robs_them_from_where_nobody_can_fight_back(float from, bool robs)
    {
        var start = GatherTests.Land.Starts[0];
        var a = new Vector2(start.X, start.Z);
        // Some direction in which the ground is level there.
        var way = Enumerable.Range(0, 64).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 64f), MathF.Sin(i * MathF.Tau / 64f)))
            .MinBy(d => Enumerable.Range(50, 25).Sum(i => MathF.Abs(GatherTests.Land.SurfaceAt((a + d * i).X, (a + d * i).Y) - GatherTests.Land.SurfaceAt((a + d * (i + 1)).X, (a + d * (i + 1)).Y)) is var step && float.IsNaN(step) ? 99f : step));
        Vector3 At(float along) => (a + way * along) is var p ? new Vector3(p.X, GatherTests.Land.SurfaceAt(p.X, p.Y) + 0.05f, p.Y) : default;
        var roads = RoadMap.Create(GatherTests.Land.Id, [start, new("B", (a + way * 90f).X, (a + way * 90f).Y)], 1, [new RoadWay(0, 1, [a, a + way * 90f])]);
        var s = new Session(At(from), data: Data, roads: roads);
        var party = Assert.Single(s.Server.Creatures!.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (61.2f, false, uint.MaxValue, true);
        var ann = s.Join("Ann");
        ann.GiveItem(Item("stone_axe").Index, 1);
        s.Run(20);
        for (int i = 0; i < 60; i++)
            s.Run(1, ann, At(61.2f));
        Assert.Equal(robs, party.ScaredUntil != 0);
        Assert.Equal(robs, party.Trader!.Health < party.Trader.Most);
    }

    [Fact]
    public void A_gust_is_an_attack_too()
    {
        var (s, ann, party) = Meet(pack: [("staff_wind", 1)]);
        s.Until(() => party.ScaredUntil != 0, ann, AtOf(s, party.Trader!));
        s.Run(20 * SimConfig.TickRate);
        Assert.Equal(party.Trader!.Most, party.Trader.Health);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_whoever_lit_a_charge_is_blamed_for_it(bool leaves)
    {
        var (s, ann, party) = Meet(pack: [("powder_charge", 1)]);
        ann.SetCharge(0, Field + new Vector3(0f, 0.8f, 1f));
        s.Run(5);
        var ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, Field + new Vector3(3f, 0.05f, 25f));
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(-3f, 0.05f, 25f));
        party.RestsUntil = uint.MaxValue;
        if (leaves)
        {
            s.Clients.Remove(ann);
            s.Net.ServerEnd.Disconnect(0, "");
        }
        for (int i = 0; i < 400 && party.ScaredUntil == 0; i++)
            s.Run(1);
        // The guard may have been too far away to be killed, but not the others.
        foreach (var c in party.Members.ToList())
            s.Server.Creatures!.Hurt(c, 1000, s.Server.CurrentTick);
        (party.Appeared, party.Post, party.Counter) = (false, null, null);
        s.Server.Creatures!.Fetch(new Vector2(Field.X, Field.Z), 10f, s.Server.CurrentTick);
        party.RestsUntil = uint.MaxValue;
        var heard = Listen(ben);
        for (int i = 0; i < 2; i++)
        {
            s.Server.MoveTo(ben.LocalId, AtOf(s, party.Trader!) + new Vector3(0f, Field.Y + 0.05f, 1.5f));
            s.Run(16);
        }
        ben.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.Empty(heard);
        Assert.NotNull(party.Shop);
        if (leaves)
            ann = s.Join("Ann");
        heard = Listen(ann);
        for (int i = 0; i < 2; i++)
        {
            s.Server.MoveTo(ann.LocalId, AtOf(s, party.Trader!) + new Vector3(0f, Field.Y + 0.05f, -1.5f));
            s.Run(16);
        }
        ann.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.Equal([(TradeResult.Grudge, 0)], heard);
    }

    /// <summary>Their creatures alone, without a server around them.</summary>
    private static (WorldCreatures Creatures, WorldCreatures.Party Party, TerrainMap Map) Alone(RoadMap roads, LandMap? land = null)
    {
        var map = new TerrainMap(land ?? GatherTests.Land);
        var creatures = new WorldCreatures(map, Data.Animals!, (_, _) => false);
        creatures.Setting = _ => Pair;
        creatures.SendTraders(roads, Rules);
        var party = Assert.Single(creatures.Parties);
        (party.Along, party.Back, party.RestsUntil, party.Rested) = (5f, false, 0, false);
        return (creatures, party, map);
    }

    [Fact]
    public void They_dont_appear_inside_a_house()
    {
        var (creatures, party, map) = Alone(Roads());
        int from = (int)(party.At.X - 6f), to = (int)(party.At.X + 12f);
        map.BuiltAbove = (x, _) => x >= from && x <= to;
        for (uint tick = 1; tick < 1200 && !party.Appeared; tick++)
            creatures.Update(tick, [Field + new Vector3(0f, 0f, 60f)]);
        Assert.True(party.Appeared);
        Assert.All(party.Members, c => Assert.True(c.Home.X > to, $"{c.Home}"));
    }

    [Fact]
    public void Somebody_new_comes_along_after_a_rest()
    {
        var (creatures, party, _) = Alone(Roads());
        uint tick = 1;
        void Go(float away, int ticks)
        {
            for (int i = 0; i < ticks; i++, tick++)
                creatures.Update(tick, [Field + new Vector3(0f, 0f, away)]);
        }
        Go(60f, 10);
        creatures.Hurt(party.Guard!, 1000, tick);
        creatures.Hurt(party.Mule!, 1000, tick);
        Go(400f, 60);
        party.Along = 54f;
        Go(60f, 10);
        Assert.Equal((true, null, null), (party.Trader != null, party.Guard, party.Mule));
        // They rest at the end of the way, before someone's eyes.
        Go(60f, 120);
        Assert.True(party.Rested);
        Assert.Null(party.Guard);
        Go(400f, 60);
        Go(60f, 10);
        Assert.Equal(3, party.Members.Count());
    }

    [Fact]
    public void They_run_even_from_the_middle_of_a_ford()
    {
        var land = MainlandTests.Land;
        var roads = RoadMap.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mainland.cwroads")));
        bool Wet(Vector2 at) => land.WaterAt(at.X, at.Y, out _) - land.SurfaceAt(at.X, at.Y) is > 0.1f and < 0.8f;
        var (way, along) = (from w in roads.Ways from i in Enumerable.Range(2, (int)w.Length / 2 - 4) where Enumerable.Range(-2, 5).All(j => Wet(w.At(i * 2f + j))) select (w, i * 2f)).First();
        Vector2 ford = way.At(along), ahead = way.At(along + 12f);
        var (creatures, party, _) = Alone(roads, land);
        (party.Way, party.Along, party.RestsUntil) = (way, along, uint.MaxValue);
        var who = new WorldCreatures.Person(7, new(ahead.X, land.SurfaceAt(ahead.X, ahead.Y), ahead.Y));
        for (uint tick = 1; tick < 150; tick++)
        {
            creatures.Update(tick, [who.At], [who], [who]);
            if (tick == 10)
                creatures.Alarm(party, who, tick);
        }
        Assert.InRange(Vector2.Distance(party.Trader!.Trail.At(150), ford), 5f, 100f);
    }

    // --- Jobs -----------------------------------------------------------------------------------

    [Fact]
    public void Jobs_are_taken_done_and_paid_by_any_trader()
    {
        var (s, ann, party) = Meet(pack: [("arrow", 9)]);
        var heard = Listen(ann);
        ann.Died += (cause, _) => Assert.Fail($"they died: {cause}");
        // Somewhere dry
        var land = GatherTests.Land;
        var far = Enumerable.Range(0, 72).Select(i => new Vector2(Field.X, Field.Z) + (Rules.Jobs.ScoutFrom + 40f) * new Vector2(MathF.Cos(i * MathF.Tau / 72), MathF.Sin(i * MathF.Tau / 72)))
            .First(p => land.SurfaceAt(p.X, p.Y) is var high && !(land.WaterAt(p.X, p.Y, out _) > high));
        Hang(s, party, [new Job(JobKind.Bring, "fang", 8, 34), new Job(JobKind.Hunt, "Rabbit", 1, 5), new Job(JobKind.Scout, "C", 1, 20, Place: far), new Job(JobKind.Hunt, "Wolf", 2, 30)]);
        Assert.Equal(4, Seen(ann)!.Notes.Count);
        for (int i = 0; i < 4; i++)
        {
            ann.Pin(Seen(ann)!, i);
            s.Run(8);
        }
        Assert.Equal([TradeResult.TookJob, TradeResult.TookJob, TradeResult.TookJob, TradeResult.TooManyJobs], heard.Select(h => h.Result));
        Assert.Equal([JobKind.Bring, JobKind.Hunt, JobKind.Scout], ann.Jobs.Select(j => j.Kind));
        Assert.Single(party.Offers);
        for (int i = 0; i < 3; i++)
            ann.HandIn(Seen(ann)!, i);
        s.Run(5);
        Assert.Equal(3, heard.Count(h => h.Result == TradeResult.NotDone));

        ann.GiveItem(Item("fang").Index, 9);
        s.Run(5);
        ann.HandIn(Seen(ann)!, 0);
        s.Run(5);
        Assert.Equal((34, 1, 2), (Count(ann, "coin"), Count(ann, "fang"), ann.Jobs.Count));

        // A rabbit, and the place.
        var rabbit = s.Server.Creatures!.Add(Data.Animals!.Kinds.Single(k => k.Kind == CreatureKind.Rabbit) with { Walk = 0.1f, Flee = 0.1f }, new Vector2(Field.X, Field.Z + 3.2f), s.Server.CurrentTick);
        s.Run(20);
        s.Until(() => !s.Server.Creatures.All.ContainsKey(rabbit.Id), ann, Field + new Vector3(0f, 0f, 3.2f));
        Assert.Equal(1, ann.Jobs[0].Done);
        s.Server.MoveTo(ann.LocalId, new Vector3(far.X, land.SurfaceAt(far.X, far.Y) + 0.05f, far.Y));
        s.Run(40);
        Assert.Equal(1, ann.Jobs[1].Done);
        // Any trader pays, but there must be one.
        var view = party.Shop!;
        ann.HandIn(Seen(ann) ?? new ShopView(party.Trader!.Id, view.Kind, 0, null, default, default, 0, [], null, default, default, [], [], null), 0);
        s.Run(5);
        Assert.Equal(34, Count(ann, "coin"));
        var at = party.Trader!.Trail.At(s.Server.CurrentTick);
        s.Server.MoveTo(ann.LocalId, new Vector3(at.X, Field.Y + 0.05f, at.Y + 1.5f));
        s.Run(20);
        ann.HandIn(Seen(ann)!, 1);
        s.Run(5);
        ann.HandIn(Seen(ann)!, 0);
        s.Run(5);
        Assert.Equal((59, 0), (Count(ann, "coin"), ann.Jobs.Count));
    }

    [Fact]
    public void A_late_click_never_gives_up_another_job()
    {
        var (s, ann, party) = Meet(pack: [("arrow", 3)]);
        Hang(s, party, [new Job(JobKind.Bring, "fang", 8, 34), new Job(JobKind.Bring, "hide", 8, 5), new Job(JobKind.Hunt, "Wolf", 2, 30)]);
        for (int i = 0; i < 3; i++)
        {
            ann.Pin(Seen(ann)!, i);
            s.Run(8);
        }
        var heard = Listen(ann);
        // Before the first one was answered. By then the second one means another job.
        ann.Renounce(Seen(ann)!, 0);
        ann.Renounce(Seen(ann)!, 1);
        s.Run(5);
        Assert.Equal([(TradeResult.GaveUp, 0), (TradeResult.Gone, 0)], heard);
        Assert.Equal(["hide", "Wolf"], ann.Jobs.Select(j => j.What));
    }

    [Fact]
    public void Nobody_is_paid_for_finding_a_place_close_by()
    {
        var (s, ann, party) = Meet(pack: [("arrow", 5)]);
        // An island may have drifted there since they wrote it down.
        Hang(s, party, [new Job(JobKind.Scout, "Close", 1, 20, Place: new Vector2(Field.X, Field.Z + 200f)), new Job(JobKind.Scout, "Far", 1, 20, Place: new Vector2(Field.X, Field.Z + 1200f))]);
        ann.Pin(Seen(ann)!, 0);
        s.Run(8);
        Assert.Equal((0, 5), (ann.Jobs.Count, Count(ann, "arrow")));
        Assert.Equal("Far", Assert.Single(Seen(ann)!.Notes).Job.What);
        // On the road they don't even write down such a thing.
        (party.Post, party.Counter, party.Shop) = (null, null, null);
        party.Offers.Insert(0, new Job(JobKind.Scout, "Close", 1, 20, Place: new Vector2(Field.X, Field.Z + 200f)));
        ann.Talk(party.Trader!.Id);
        s.Run(8);
        Assert.Equal("Far", Assert.Single(party.Offers).What);
    }

    [Fact]
    public void Jobs_are_still_there_after_a_restart()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-jobs").FullName;
        try
        {
            using (var store = new SqliteWorldStore(Path.Combine(folder, "w.db")))
            {
                var (s, ann, party) = Meet(store: store, pack: [("arrow", 1)]);
                Hang(s, party, new Job(JobKind.Scout, "Swamp 1", 1, 20, Place: new Vector2(700f, -50.5f)));
                ann.Pin(Seen(ann)!, 0);
                s.Run(8);
                Assert.Single(ann.Jobs);
                // What is saved is the body that sleeps where they left.
                s.Clients.Remove(ann);
                s.Net.ServerEnd.Disconnect(0, "");
                s.Run(40);
                Assert.Single(s.Join("Ann").Jobs);
                s.Net.ServerEnd.Disconnect(1, "");
                s.Run(40);
                s.Server.SaveNow();
            }
            using (var store = new SqliteWorldStore(Path.Combine(folder, "w.db")))
            {
                var s = new Session(Field, store, Data, roads: Roads());
                var ann = s.Join("Ann");
                Assert.Equal(new Job(JobKind.Scout, "Swamp 1", 1, 20, Place: new Vector2(700f, -50.5f)), Assert.Single(ann.Jobs));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // --- Robbing --------------------------------------------------------------------------------

    private static Vector3 AtOf(Session s, WorldCreatures.Creature c) => c.Trail.At(s.Server.CurrentTick) is var at ? new Vector3(at.X, 0f, at.Y) : default;

    [Fact]
    public void Whoever_hits_a_trader_has_the_guard_on_them_and_nobody_deals_with_them()
    {
        var (s, ann, party) = Meet();
        var ben = s.Join("Ben");
        s.Run(5);
        (party.Post, party.Counter, party.Shop) = (null, null, null);
        bool hurt = false;
        ann.Hurt += (cause, _, _) => hurt |= cause == DeathCause.Guard;
        ann.Died += (cause, _) => hurt |= cause == DeathCause.Guard;
        s.Server.MoveTo(ann.LocalId, AtOf(s, party.Trader!) + new Vector3(0f, Field.Y + 0.05f, 1.5f));
        s.Run(3);
        s.Until(() => party.Trader!.Health < party.Trader.Most, ann, AtOf(s, party.Trader!));
        Assert.Equal(WorldCreatures.Mood.Hunting, party.Guard!.Mood);
        var heard = Listen(ben);
        ben.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.Equal([(TradeResult.Scared, 0)], heard);
        var before = AtOf(s, party.Trader);
        s.Run(120);
        Assert.True(Vector3.Distance(AtOf(s, party.Trader), before) > 8f, $"the trader didn't run: {before} {AtOf(s, party.Trader)} {party.ScaredUntil} {s.Server.CurrentTick} {party.Trader.Trail.Latest}");
        Assert.True(hurt);
        // The guard lets go of whoever is far away. Then they walk on.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 130f));
        s.Run(40 * 30);
        Assert.Equal(WorldCreatures.Mood.Calm, party.Guard.Mood);
        Assert.All(party.Members, c => Assert.InRange(MathF.Abs(c.Trail.At(s.Server.CurrentTick).Y - Field.Z), 0f, 1.5f));
        void Approach(ClientSession who, float side)
        {
            // It takes a moment until they are told about anyone there.
            foreach (int wait in new[] { 16, 3 })
            {
                s.Server.MoveTo(who.LocalId, s.Server.Creatures!.PositionOf(party.Trader!, s.Server.CurrentTick) + new Vector3(0f, 0.05f, side));
                s.Run(wait);
            }
        }
        Approach(ann, 1.5f);
        heard = Listen(ann);
        ann.Talk(party.Trader.Id);
        s.Run(5);
        Assert.Equal([(TradeResult.Grudge, 0)], heard);
        Approach(ben, -1.5f);
        ben.Talk(party.Trader.Id);
        s.Run(5);
        Assert.NotNull(party.Shop);
    }

    [Fact]
    public void Killing_them_leaves_the_coins_and_the_goods_and_others_come_later()
    {
        var data = LivingTests.With(("parties", "1"), ("returnMinutes", "0.2"));
        var (s, ann, party) = Meet(data);
        (party.Post, party.Counter, party.Shop) = (null, null, null);
        party.Stock.Clear();
        party.Rare = default;
        party.Stock.Add((Item("arrow"), 60));
        party.Purse = 250;
        s.Server.Creatures!.Hurt(party.Guard!, 1000, s.Server.CurrentTick);
        Assert.Null(party.Guard);
        foreach (var victim in new[] { party.Mule!, party.Trader! })
        {
            victim.Health = 1;
            s.Server.MoveTo(ann.LocalId, AtOf(s, victim) + new Vector3(0f, Field.Y + 0.05f, 1.3f));
            // It runs, so they have to run along.
            for (int i = 0; i < 600 && s.Server.Creatures.All.ContainsKey(victim.Id); i++)
            {
                if (i % 10 == 0)
                    s.Server.MoveTo(ann.LocalId, AtOf(s, victim) + new Vector3(0f, Field.Y + 0.05f, 1.3f));
                s.Run(1, ann, AtOf(s, victim));
            }
            Assert.False(s.Server.Creatures.All.ContainsKey(victim.Id));
        }
        s.Run(30);
        var found = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop).SelectMany(id => (IEnumerable<ItemStack>)s.Objects.ContentsOf(id)!).ToList();
        Assert.Equal(250, found.Where(f => f.Item == Coin).Sum(f => f.Count));
        Assert.InRange(found.Where(f => f.Item == Item("arrow").Index).Sum(f => f.Count), 20, 60);
        Assert.NotEqual(0u, party.GoneUntil);
        // Others set out, but not before anyone's eyes.
        s.Run(30 * 30);
        Assert.NotEqual(0u, party.GoneUntil);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 500f));
        s.Run(60);
        Assert.Equal(0u, party.GoneUntil);
        Assert.NotEmpty(party.Stock);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 10f));
        s.Run(30);
        Assert.Equal(3, party.Members.Count());
    }

    [Fact]
    public void Rules_that_make_no_sense_are_refused()
    {
        foreach (var (name, value) in new[] { ("buysFor", "0.8"), ("wantedFor", "0.5"), ("parties", "5000"), ("haltMinutes", "0"), ("scoutFrom", "5"), ("atOnce", "0") })
            Assert.Contains("trade", Assert.Throws<InvalidDataException>(() => LivingTests.With((name, value))).Message);
        // Goods that nobody could carry to a trader.
        Assert.Contains("weigh more", Assert.Throws<InvalidDataException>(() => LivingTests.With(("item\": \"plank\", \"count", "40"))).Message);
    }
}
