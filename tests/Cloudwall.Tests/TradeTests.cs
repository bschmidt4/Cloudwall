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

    /// <summary>Straight ways through the open field, one behind the other.</summary>
    private static RoadMap Roads(float length = 60f, int starts = 0, LandMap? land = null)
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
        ann.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.NotNull(ann.Wares);
        return (s, ann, party);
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
        Assert.Equal(jobs, Wares.ReadJobs(ref r));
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
    public void Talking_makes_them_stand_and_show_what_they_have()
    {
        var (s, ann, party) = Meet();
        Assert.Equal((party.Purse, party.Stock.Count, Rules.Jobs.Offers, Rules.Wants), (ann.Wares!.Purse, ann.Wares.Stock.Count, ann.Wares.Jobs.Count, ann.Wares.Wants.Count));
        var at = party.Trader!.Trail.At(s.Server.CurrentTick);
        s.Run(300);
        Assert.InRange(Vector2.Distance(at, party.Trader.Trail.At(s.Server.CurrentTick)), 0f, 1.5f);
        // They look at whom they talk to.
        var me = ann.Predicted.Position;
        Assert.Equal(0f, MathF.IEEERemainder(party.Trader.Trail.Latest.Facing - Leg.FacingTo(party.Trader.Trail.Latest.To, new Vector2(me.X, me.Z)), MathF.Tau), 0.4f);
        ann.LeaveTrader();
        Assert.Null(ann.Wares);
        s.Run(150);
        Assert.Null(ann.Wares);
        Assert.True(party.Trader.Trail.At(s.Server.CurrentTick).X > at.X + 2f);
        // Whoever walks away ends it too.
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(party.Trader.Trail.At(s.Server.CurrentTick).X - Field.X, 0.05f, 2f));
        s.Run(5);
        ann.Talk(party.Trader.Id);
        s.Run(5);
        Assert.NotNull(ann.Wares);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        s.Run(5);
        Assert.Null(ann.Wares);
        // From there nobody can talk to them, nor to anything else.
        ann.Talk(party.Trader.Id);
        ann.Talk(party.Guard!.Id);
        ann.Talk(999);
        s.Run(5);
        Assert.Null(ann.Wares);
    }

    [Fact]
    public void Buying_and_selling_moves_coins_and_things_together()
    {
        var (s, ann, party) = Meet(pack: [("coin", 50), ("fang", 10)]);
        party.Stock.Clear();
        party.Stock.Add((Item("arrow"), 40));
        party.Wants.Clear();
        party.Purse = 13;
        var heard = Listen(ann);
        ann.Buy(Item("arrow").Index, 30);
        s.Run(5);
        Assert.Equal((38, 30, 25), (Count(ann, "coin"), Count(ann, "arrow"), party.Purse));
        Assert.Equal((Item("arrow").Index, 10), Assert.Single(ann.Wares!.Stock));
        // More than there are.
        ann.Buy(Item("arrow").Index, 11);
        ann.Buy(Item("iron").Index, 1);
        ann.Buy(Item("arrow").Index, 0);
        s.Run(5);
        Assert.Equal(38, Count(ann, "coin"));
        int fangs = Enumerable.Range(0, ann.Pack.Slots.Count).First(i => ann.Pack.Slots[i].Item == Item("fang").Index && !ann.Pack.Slots[i].Empty);
        ann.Sell(fangs, 10);
        s.Run(5);
        Assert.Equal((50, 0, 13), (Count(ann, "coin"), Count(ann, "fang"), party.Purse));
        ann.GiveItem(Item("iron_vest").Index, 1);
        s.Run(5);
        ann.Sell(Enumerable.Range(0, ann.Pack.Slots.Count).First(i => ann.Pack.Slots[i].Item == Item("iron_vest").Index && !ann.Pack.Slots[i].Empty), 1);
        s.Run(5);
        Assert.Equal((50, 1), (Count(ann, "coin"), Count(ann, "iron_vest")));
        party.Stock.Add((Item("iron_sword"), 1));
        ann.Buy(Item("iron_sword").Index, 1);
        s.Run(5);
        Assert.Equal([(TradeResult.Bought, 12), (TradeResult.Gone, 0), (TradeResult.Gone, 0), (TradeResult.Gone, 0), (TradeResult.Sold, 12), (TradeResult.PurseEmpty, 0), (TradeResult.TooFewCoins, 80)], heard);
    }

    [Fact]
    public void Nothing_is_lost_when_there_is_no_room()
    {
        var (s, ann, party) = Meet(pack: [("coin", 400)]);
        var heard = Listen(ann);
        party.Stock.Clear();
        party.Stock.Add((Item("iron_axe"), 2));
        // Every slot is taken by something that doesn't stack.
        for (int i = 0; i < 40; i++)
            ann.GiveItem(Item("straw_hat").Index, 1);
        s.Run(10);
        ann.Buy(Item("iron_axe").Index, 1);
        s.Run(5);
        Assert.Equal((400, 0), (Count(ann, "coin"), Count(ann, "iron_axe")));
        ann.Sell(ann.Pack.Slots.Count - 1, 1);
        s.Run(5);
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
        party.Stock.Clear();
        party.Stock.Add((Item("iron_axe"), 2));
        s.Run(10);
        Assert.Equal(4, ann.Pack.Slots.Count(i => i.Item == Coin && !i.Empty));
        ItemStack[] before = [.. ann.Pack.Slots];
        var heard = Listen(ann);
        ann.Buy(Item("iron_axe").Index, 1);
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
        ben.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.NotNull(ben.Wares);
        var random = new Random(4);
        int Coins() => party.Purse + s.Clients.Sum(c => c.Pack.CountOf(Coin));
        int all = Coins();
        for (int i = 0; i < 1500; i++)
        {
            var who = s.Clients[random.Next(2)];
            if (who.Wares is not { } wares)
            {
                who.Talk(party.Trader.Id);
                s.Run(2);
                continue;
            }
            switch (random.Next(6))
            {
                case 0 or 1 when wares.Stock.Count > 0: var (item, count) = wares.Stock[random.Next(wares.Stock.Count)]; who.Buy(item, random.Next(1, Math.Min(count, 12) + 2)); break;
                case 2 or 3 when random.Next(who.Pack.Slots.Count) is var slot && !who.Pack.Slots[slot].Empty: who.Sell(slot, random.Next(1, who.Pack.Slots[slot].Count + 2)); break;
                case 4: who.MoveItem(random.Next(who.Pack.Slots.Count), random.Next(who.Pack.Slots.Count), random.Next(1, 30)); break;
                case 5 when random.Next(10) == 0: who.LeaveTrader(); break;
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
        Assert.Null(ann.Wares);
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
        Assert.Null(ann.Wares);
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
        party.Appeared = false;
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
        Assert.NotNull(ben.Wares);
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
        var (s, ann, party) = Meet();
        var heard = Listen(ann);
        party.Offers.Clear();
        party.Offers.AddRange([new Job(JobKind.Bring, "fang", 8, 34), new Job(JobKind.Hunt, "Rabbit", 1, 5), new Job(JobKind.Scout, "C", 1, 20, Place: new Vector2(Field.X, Field.Z + 200f)), new Job(JobKind.Hunt, "Wolf", 2, 30)]);
        ann.Sell(0, 1);
        s.Run(5);
        heard.Clear();
        Assert.Equal(4, ann.Wares!.Jobs.Count);
        for (int i = 0; i < 4; i++)
        {
            ann.TakeJob(0);
            s.Run(5);
        }
        Assert.Equal([TradeResult.TookJob, TradeResult.TookJob, TradeResult.TookJob, TradeResult.TooManyJobs], heard.Select(h => h.Result));
        Assert.Equal([JobKind.Bring, JobKind.Hunt, JobKind.Scout], ann.Jobs.Select(j => j.Kind));
        Assert.Single(party.Offers);
        for (int i = 0; i < 3; i++)
            ann.HandIn(i);
        s.Run(5);
        Assert.Equal(3, heard.Count(h => h.Result == TradeResult.NotDone));

        ann.GiveItem(Item("fang").Index, 9);
        s.Run(5);
        ann.HandIn(0);
        s.Run(5);
        Assert.Equal((34, 1, 2), (Count(ann, "coin"), Count(ann, "fang"), ann.Jobs.Count));

        // A rabbit, and the place.
        var rabbit = s.Server.Creatures!.Add(Data.Animals!.Kinds.Single(k => k.Kind == CreatureKind.Rabbit) with { Walk = 0.1f, Flee = 0.1f }, new Vector2(Field.X, Field.Z + 3.2f), s.Server.CurrentTick);
        s.Run(20);
        s.Until(() => !s.Server.Creatures.All.ContainsKey(rabbit.Id), ann, Field + new Vector3(0f, 0f, 3.2f));
        Assert.Equal(1, ann.Jobs[0].Done);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0.05f, 160f));
        s.Run(40);
        Assert.Equal(1, ann.Jobs[1].Done);
        // Any trader pays, but there must be one.
        ann.HandIn(0);
        s.Run(5);
        Assert.Equal(34, Count(ann, "coin"));
        var at = party.Trader!.Trail.At(s.Server.CurrentTick);
        s.Server.MoveTo(ann.LocalId, new Vector3(at.X, Field.Y + 0.05f, at.Y + 1.5f));
        s.Run(20);
        ann.Talk(party.Trader.Id);
        s.Run(5);
        ann.HandIn(1);
        s.Run(5);
        ann.HandIn(0);
        s.Run(5);
        Assert.Equal((59, 0), (Count(ann, "coin"), ann.Jobs.Count));
    }

    [Fact]
    public void A_late_click_never_gives_up_another_job()
    {
        var (s, ann, party) = Meet();
        party.Offers.Clear();
        party.Offers.AddRange([new Job(JobKind.Bring, "fang", 8, 34), new Job(JobKind.Bring, "hide", 8, 5), new Job(JobKind.Hunt, "Wolf", 2, 30)]);
        ann.Sell(0, 1);
        s.Run(5);
        for (int i = 0; i < 3; i++)
        {
            ann.TakeJob(0);
            s.Run(5);
        }
        var heard = Listen(ann);
        // Before the first one was answered. By then the second one means another job.
        ann.GiveUp(0);
        ann.GiveUp(1);
        s.Run(5);
        Assert.Equal([(TradeResult.GaveUp, 0), (TradeResult.Gone, 0)], heard);
        Assert.Equal(["hide", "Wolf"], ann.Jobs.Select(j => j.What));
    }

    [Fact]
    public void Nobody_is_paid_for_finding_a_place_close_by()
    {
        var (s, ann, party) = Meet();
        ann.LeaveTrader();
        party.Offers.Clear();
        party.Offers.AddRange([new Job(JobKind.Scout, "Close", 1, 20, Place: new Vector2(Field.X, Field.Z + 200f)), new Job(JobKind.Scout, "Far", 1, 20, Place: new Vector2(Field.X, Field.Z + 1200f))]);
        ann.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.Equal("Far", Assert.Single(ann.Wares!.Jobs).What);
    }

    [Fact]
    public void Jobs_are_still_there_after_a_restart()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-jobs").FullName;
        try
        {
            using (var store = new SqliteWorldStore(Path.Combine(folder, "w.db")))
            {
                var (s, ann, party) = Meet(store: store);
                party.Offers.Clear();
                party.Offers.Add(new Job(JobKind.Scout, "Swamp 1", 1, 20, Place: new Vector2(700f, -50.5f)));
                ann.Buy(Coin, 1);
                s.Run(5);
                ann.TakeJob(0);
                s.Run(5);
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
                ann.GiveUp(0);
                ann.GiveUp(7);
                s.Run(5);
                Assert.Empty(ann.Jobs);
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
        ben.Talk(party.Trader!.Id);
        s.Run(5);
        Assert.NotNull(ben.Wares);
        bool hurt = false;
        ann.Hurt += (cause, _, _) => hurt |= cause == DeathCause.Guard;
        ann.Died += (cause, _) => hurt |= cause == DeathCause.Guard;
        s.Server.MoveTo(ann.LocalId, AtOf(s, party.Trader) + new Vector3(0f, Field.Y + 0.05f, 1.5f));
        s.Run(3);
        s.Until(() => party.Trader.Health < party.Trader.Most, ann, AtOf(s, party.Trader));
        Assert.Equal(WorldCreatures.Mood.Hunting, party.Guard!.Mood);
        // Whoever trades with them is left standing there.
        Assert.Null(ann.Wares);
        Assert.Null(ben.Wares);
        var heard = Listen(ben);
        ben.Talk(party.Trader.Id);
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
        Assert.NotNull(ben.Wares);
    }

    [Fact]
    public void Killing_them_leaves_the_coins_and_the_goods_and_others_come_later()
    {
        var data = LivingTests.With(("parties", "1"), ("returnMinutes", "0.2"));
        var (s, ann, party) = Meet(data);
        party.Stock.Clear();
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
