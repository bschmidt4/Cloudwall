using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>
/// Traders: what they have, buying and selling, and jobs. They are never safe. Whoever kills one can take the coins and the goods,
/// but then no trader deals with them for a while.
/// </summary>
public sealed partial class GameServer
{
    private const uint LookAroundTicks = SimConfig.TickRate;
    /// <summary>A trader has something better to do than to listen to someone who says nothing for this long.</summary>
    private const uint SilenceTicks = 90 * SimConfig.TickRate;
    /// <summary>For hurting one of them, they remember someone for this part of what they do for killing one.</summary>
    private const float HurtGrudge = 0.2f;
    /// <summary>How often one of them has a part of a ship that somebody found.</summary>
    private const float HaveParts = 0.02f;

    /// <summary>Until when no trader deals with someone, by their key. A restart makes them forget.</summary>
    private readonly Dictionary<string, uint> _grudges = [];

    private TradeRules? Trade => _options.Data.Trade;

    private void StartTraders()
    {
        if (Creatures == null || Trade is not { } trade || _options.Roads is not { } roads || roads.Land != _terrain?.Map.Land.Id)
            return;
        Creatures.Stocked += Stock;
        Creatures.SendTraders(roads, trade);
    }

    /// <summary>Gives a trader coins, goods and jobs.</summary>
    private void Stock(WorldCreatures.Party party)
    {
        var trade = Trade!;
        var random = Random.Shared;
        bool feast = party.Event is IslandEvent.Feast or IslandEvent.Market;
        party.Purse = Math.Max(party.Purse, (int)(trade.Purse * (feast ? 2f : 1f) * (0.7f + 0.6f * random.NextSingle())));
        party.Stock.Clear();
        foreach (var line in trade.Stock)
            if (feast || random.NextSingle() < line.Chance)
                party.Stock.Add((line.Item, random.Next(line.Least, line.Most + 1)));
        party.Rare = random.NextSingle() < HaveParts ? RarePart() : default;
        party.Wants.Clear();
        var sold = trade.Stock.Select(s => s.Item.Index).ToHashSet();
        var others = _options.Data.Items.Where(i => i.Value >= 1f && i.Uses == 0 && i.Holds == 0 && !sold.Contains(i.Index)).ToArray();
        random.Shuffle(others);
        party.Wants.AddRange(others.Take(trade.Wants));
        // Whoever has nothing to eat wants all of it.
        if (party.Event == IslandEvent.Hungry)
            party.Wants.AddRange(_options.Data.Items.Where(i => i.Food > 0 && i.Value > 0f && !party.Wants.Contains(i)));
        party.Offers.Clear();
        // Whoever builds needs more than one person can carry at once.
        if (party.Event == IslandEvent.Building)
            foreach (var (id, count, pay) in Needed)
                if (_options.Data.Find(id) != null)
                    party.Offers.Add(new Job(JobKind.Bring, id, count, pay));
        for (int tries = 0; tries < 20 && party.Offers.Count < trade.Jobs.Offers + (party.Event == IslandEvent.Building ? 1 : 0); tries++)
            if (NewJob(PlaceOf(party), random) is { } job && !party.Offers.Exists(o => o.Kind == job.Kind && o.What == job.What))
                party.Offers.Add(job);
    }

    /// <summary>A steering wheel or a sail that somebody found, which a mule can carry.</summary>
    internal ItemStack RarePart()
    {
        var parts = _options.Data.Pieces.Where(p => p.Item is { Found: true, Large: false }).ToList();
        if (_options.Data.Finds == null || parts.Count == 0)
            return default;
        var dice = new Dice((uint)Random.Shared.Next());
        return Rolled(_options.Data, parts[dice.Next(parts.Count)], Craftwork.Any(false, ref dice), ref dice, FindGrade.Relic).Item is var item ? new ItemStack(item.Index, 1, Find: item.Find) : default;
    }

    private Job? NewJob(Vector2 from, Random random)
    {
        var jobs = Trade!.Jobs;
        switch ((JobKind)random.Next(3))
        {
            case JobKind.Bring when jobs.Bring.Count > 0:
                var bring = jobs.Bring[random.Next(jobs.Bring.Count)];
                return new Job(JobKind.Bring, bring.Item.Id, bring.Count, bring.Pay);
            case JobKind.Hunt when jobs.Hunt.Count > 0:
                var hunt = jobs.Hunt[random.Next(jobs.Hunt.Count)];
                return new Job(JobKind.Hunt, $"{hunt.Kind}", hunt.Count, hunt.Pay);
            case JobKind.Scout when _options.Roads is { } roads:
                var places = roads.Places.Skip(roads.Starts).Where(p => Vector2.Distance(new Vector2(p.X, p.Z), from) > jobs.ScoutFrom).ToList();
                if (places.Count == 0)
                    return null;
                var place = places[random.Next(places.Count)];
                var at = new Vector2(place.X, place.Z);
                return new Job(JobKind.Scout, place.Name, 1, (int)MathF.Round(jobs.ScoutPay + jobs.ScoutPerKm * Vector2.Distance(at, from) / 1000f), Place: at);
            default:
                return null;
        }
    }

    // --- Talking --------------------------------------------------------------------------------

    private bool OnTalk(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        if (p.State.Climbing || p.State.Burden.Mounted() || !p.Creatures.Contains(id) || CreatureOf(id) is not { Party: { GoneUntil: 0 } party } c || c != party.Trader || c.Frame != p.State.Frame
            || PlaceOf(c, CurrentTick, CurrentTick) is var at && Vector3.Distance(at, p.World) > TradeRules.Reach || !Sees(p, at + new Vector3(0f, 1.4f, 0f)))
            return true;
        if (WontDeal(p, party) is { } why)
        {
            Tell(p, why);
            return true;
        }
        // Nobody is paid for finding a place that they are nearly at.
        if (party.Offers.RemoveAll(o => o.Kind == JobKind.Scout && Vector2.Distance(o.Place, PlaceOf(party)) < Trade!.Jobs.ScoutFrom) > 0)
            foreach (var other in _players.Values)
                other.WaresToSend |= other.Trader == id;
        (p.Trader, p.WaresToSend, p.SpokeTick) = (id, true, CurrentTick);
        HerdOf(c).Listen(party, new Vector2(p.State.Position.X, p.State.Position.Z), CurrentTick);
        if (party.Folk == IslandFolk.Generous)
            Present(p, party);
        return true;
    }

    private TradeResult? WontDeal(ServerPlayer p, WorldCreatures.Party party) =>
        party.Folk is IslandFolk.Haughty ? TradeResult.Beneath :
        CurrentTick < party.ScaredUntil || party.Guard is { Mood: not WorldCreatures.Mood.Calm } ? TradeResult.Scared
        : _grudges.GetValueOrDefault(p.Key) > CurrentTick ? TradeResult.Grudge
        : party.Frame == 0 && AtPeace(party.At) ? TradeResult.NotHere : null;

    /// <summary>Where they are in the world, also if they live on an island.</summary>
    private Vector2 PlaceOf(WorldCreatures.Party party) =>
        party.Frame == 0 ? party.At : Frames.At(party.Frame, CurrentTick).ToWorld(new Vector3(party.At.X, 0f, party.At.Y)) is var at ? new Vector2(at.X, at.Z) : default;

    /// <summary>Whether a place is where new players arrive and nobody can be harmed.</summary>
    private bool AtPeace(Vector2 at) => _options.Data.Combat is { } rules && _terrain?.Map.Land.Starts.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), at) < rules.Peace) == true;

    private void Tell(ServerPlayer p, TradeResult result, int amount = 0)
    {
        _writer.Begin(MessageType.Dealt).Byte((byte)result);
        _writer.VarUInt((uint)amount);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>The trader someone talks to, or null once that is over.</summary>
    private WorldCreatures.Party? TraderOf(ServerPlayer p) =>
        p.Trader != 0 && CreatureOf(p.Trader) is { Party: { GoneUntil: 0 } party } c && p.State.Frame == c.Frame && !p.State.Burden.Mounted()
            && Vector3.Distance(PlaceOf(c, CurrentTick, CurrentTick), p.World) < TradeRules.Leaves && CurrentTick - p.SpokeTick < SilenceTicks && WontDeal(p, party) == null ? party : null;

    private void UpdateTrade(ServerPlayer p)
    {
        if (p.JobsToSend)
            SendJobs(p);
        if ((CurrentTick + p.Id) % LookAroundTicks == 0)
            Scout(p);
        if (p.Trader == 0)
            return;
        if (TraderOf(p) is not { } party)
        {
            p.Trader = 0;
            _writer.Begin(MessageType.Wares);
            new Wares(0, 0, [], [], [], null).Write(_writer);
            Send(p.Peer, Delivery.Reliable);
            return;
        }
        HerdOf(party.Trader!).Listen(party, new Vector2(p.State.Position.X, p.State.Position.Z), CurrentTick);
        if (!p.WaresToSend)
            return;
        p.WaresToSend = false;
        Vector2? next = null;
        var here = PlaceOf(party);
        foreach (var other in Creatures!.Parties)
            if (other != party && other.GoneUntil == 0 && (next == null || Vector2.DistanceSquared(other.At, here) < next.Value.LengthSquared()))
                next = other.At - here;
        _writer.Begin(MessageType.Wares);
        // They only know roughly.
        new Wares(p.Trader, party.Purse, [.. party.Stock.Select(s => (s.Item.Index, s.Count))], [.. party.Wants.Select(w => w.Index)], party.Offers,
            next is { } far ? new Vector2(MathF.Round(far.X / 100f), MathF.Round(far.Y / 100f)) * 100f : null, party.Rare).Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Dealing --------------------------------------------------------------------------------

    private bool OnTrade(ServerPlayer p, ref PacketReader r)
    {
        var act = (TradeAct)r.Byte();
        int a = (int)Math.Min(r.VarUInt(), int.MaxValue), b = (int)Math.Min(r.VarUInt(), int.MaxValue), c = (int)Math.Min(r.VarUInt(), int.MaxValue);
        if (!r.Complete || !Enum.IsDefined(act))
            return false;
        if (Trade is not { } trade)
            return true;
        // The list may have become shorter since they saw it.
        if (act is TradeAct.GiveUp or TradeAct.HandIn && b != p.Jobs.Count)
        {
            Tell(p, TradeResult.Gone);
            return true;
        }
        if (act == TradeAct.GiveUp)
        {
            if (a < p.Jobs.Count)
            {
                p.Jobs.RemoveAt(a);
                JobsChanged(p);
                Tell(p, TradeResult.GaveUp);
            }
            return true;
        }
        if (act == TradeAct.Leave)
        {
            // The answer tells the client from when on news about wares is new again.
            p.Trader = 0;
            _writer.Begin(MessageType.Wares);
            new Wares(0, 0, [], [], [], null).Write(_writer);
            Send(p.Peer, Delivery.Reliable);
            return true;
        }
        if (TraderOf(p) is not { } party)
            return true;
        p.SpokeTick = CurrentTick;
        var (result, amount) = act switch
        {
            TradeAct.Buy => Buy(p, party, trade, a, b),
            TradeAct.Sell => Sell(p, party, trade, a, b, c),
            TradeAct.TakeJob => TakeJob(p, party, trade, a, b),
            _ => HandIn(p, trade, a),
        };
        Tell(p, result, amount);
        foreach (var other in _players.Values)
            other.WaresToSend |= other.Trader == p.Trader;
        return true;
    }

    private (TradeResult, int) Buy(ServerPlayer p, WorldCreatures.Party party, TradeRules trade, int item, int count)
    {
        bool rare = !party.Rare.Empty && party.Rare.Item == item;
        int line = party.Stock.FindIndex(s => s.Item.Index == item);
        if (rare ? count != 1 : line < 0 || count < 1 || count > party.Stock[line].Count || count > GameData.MaxStack)
            return (TradeResult.Gone, 0);
        var (kind, left) = rare ? (_options.Data.KindOf(party.Rare), 1) : party.Stock[line];
        int cost = TradeRules.Cost(kind, count);
        if (p.Pack.CountOf(trade.Coin.Index) < cost)
            return (TradeResult.TooFewCoins, cost);
        var goods = rare ? party.Rare : GameData.New(kind, count);
        // The coins make room for what they buy.
        var before = p.Pack.All.ToArray();
        p.Pack.Spend(trade.Coin.Index, cost);
        if (p.Pack.RoomFor(goods) < count)
        {
            PutBack(p, before);
            return (TradeResult.NoRoom, 0);
        }
        p.Pack.Add(goods);
        party.Purse += cost;
        if (rare)
            party.Rare = default;
        else if (left > count)
            party.Stock[line] = (kind, left - count);
        else
            party.Stock.RemoveAt(line);
        PackChanged(p);
        return (TradeResult.Bought, cost);
    }

    private (TradeResult, int) Sell(ServerPlayer p, WorldCreatures.Party party, TradeRules trade, int slot, int item, int count)
    {
        // What they meant to sell may have moved since they said so.
        if (slot >= p.Pack.Slots.Count || p.Pack.Slots[slot] is not { Empty: false } stack || stack.Item != item || count < 1 || count > stack.Count)
            return (TradeResult.Gone, 0);
        var kind = _options.Data.Items[item];
        int worth = trade.Worth(stack with { Count = (ushort)count }, _options.Data, party.Wants.Contains(kind));
        if (worth == 0)
            return (TradeResult.Worthless, 0);
        if (worth > party.Purse)
            return (TradeResult.PurseEmpty, 0);
        p.Pack.Take(slot, count);
        if (!Earn(p, trade, worth))
        {
            p.Pack.Restore(slot, stack);
            return (TradeResult.NoRoom, 0);
        }
        party.Purse -= worth;
        PackChanged(p);
        return (TradeResult.Sold, worth);
    }

    /// <summary>Makes a pack what it was, whatever its limits are.</summary>
    private static void PutBack(ServerPlayer p, ItemStack[] before)
    {
        for (int i = 0; i < before.Length; i++)
            p.Pack.Restore(i, before[i]);
    }

    /// <summary>Puts coins into someone's pack, all of them or none.</summary>
    private static bool Earn(ServerPlayer p, TradeRules trade, int coins)
    {
        var pay = GameData.New(trade.Coin, Math.Min(coins, ushort.MaxValue));
        if (p.Pack.RoomFor(pay) < coins)
            return false;
        p.Pack.Add(pay);
        return true;
    }

    // --- Jobs -----------------------------------------------------------------------------------

    /// <param name="of">How many offers they saw, because someone else may have taken one since.</param>
    private (TradeResult, int) TakeJob(ServerPlayer p, WorldCreatures.Party party, TradeRules trade, int index, int of)
    {
        if (index >= party.Offers.Count || of != party.Offers.Count)
            return (TradeResult.Gone, 0);
        if (p.Jobs.Count >= trade.Jobs.AtOnce)
            return (TradeResult.TooManyJobs, trade.Jobs.AtOnce);
        p.Jobs.Add(party.Offers[index]);
        party.Offers.RemoveAt(index);
        JobsChanged(p);
        return (TradeResult.TookJob, 0);
    }

    private (TradeResult, int) HandIn(ServerPlayer p, TradeRules trade, int index)
    {
        if (index >= p.Jobs.Count)
            return (TradeResult.Gone, 0);
        var job = p.Jobs[index];
        var brings = job.Kind == JobKind.Bring ? _options.Data.Find(job.What) : null;
        if (!job.Complete || job.Kind == JobKind.Bring && (brings == null || p.Pack.CountOf(brings.Index) < job.Count))
            return (TradeResult.NotDone, 0);
        var before = p.Pack.All.ToArray();
        if (brings != null)
            p.Pack.Spend(brings.Index, job.Count);
        if (!Earn(p, trade, job.Pay))
        {
            PutBack(p, before);
            return (TradeResult.NoRoom, 0);
        }
        p.Jobs.RemoveAt(index);
        JobsChanged(p);
        PackChanged(p);
        return (TradeResult.Paid, job.Pay);
    }

    private static void LoadJobs(ServerPlayer p, PlayerRecord? record)
    {
        p.SavedJobs = record?.Jobs ?? [];
        p.Jobs.AddRange(p.SavedJobs);
    }

    private static void JobsChanged(ServerPlayer p) => (p.JobsToSend, p.LeftAMark, p.SavedJobs) = (true, true, [.. p.Jobs]);

    private void SendJobs(ServerPlayer p)
    {
        p.JobsToSend = false;
        _writer.Begin(MessageType.Jobs).VarUInt((uint)p.Jobs.Count);
        foreach (var job in p.Jobs)
            job.Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Someone killed an animal.</summary>
    private void Hunted(ServerPlayer p, CreatureKind kind)
    {
        int index = p.Jobs.FindIndex(j => j.Kind == JobKind.Hunt && j.Done < j.Count && j.What == $"{kind}");
        if (index < 0)
            return;
        p.Jobs[index] = p.Jobs[index] with { Done = p.Jobs[index].Done + 1 };
        JobsChanged(p);
    }

    private void Scout(ServerPlayer p)
    {
        for (int i = 0; i < p.Jobs.Count; i++)
            if (p.Jobs[i] is { Kind: JobKind.Scout, Done: 0 } job && p.State.Frame == 0 && Vector2.Distance(job.Place, new Vector2(p.World.X, p.World.Z)) < Job.SeenFrom)
            {
                p.Jobs[i] = job with { Done = 1 };
                JobsChanged(p);
            }
    }

    // --- Robbing --------------------------------------------------------------------------------

    /// <summary>Someone hurt a traveller, or killed one.</summary>
    private void Robbed(ServerPlayer p, WorldCreatures.Creature c, bool killed, Vector3 where)
    {
        var (party, trade) = (c.Party!, Trade!);
        // Nobody misses a figure of stone.
        if (party.Folk == IslandFolk.Haunted)
            return;
        uint until = CurrentTick + (uint)(trade.GrudgeMinutes * (killed ? 1f : HurtGrudge) * 60f * SimConfig.TickRate);
        _grudges[p.Key] = Math.Max(_grudges.GetValueOrDefault(p.Key), until);
        HerdOf(c).Alarm(party, SeenFrom(c, p), CurrentTick);
        if (!killed)
            return;
        var loot = new List<ItemStack>();
        void Put(ItemKind item, int count)
        {
            for (; count > 0; count -= item.Stack)
                loot.Add(GameData.New(item, Math.Min(count, item.Stack)));
        }
        if (c.Rules.Kind == CreatureKind.Trader)
        {
            Put(trade.Coin, party.Purse);
            party.Purse = 0;
        }
        else if (c.Rules.Kind == CreatureKind.Mule)
        {
            // Some of it breaks or gets lost.
            foreach (var (item, count) in party.Stock)
                Put(item, Random.Shared.Next(count / 3, count + 1));
            party.Stock.Clear();
            if (!party.Rare.Empty)
                loot.Insert(0, party.Rare);
            party.Rare = default;
        }
        if (loot.Count > 0 && RoomFor(1))
            Leave(c.Frame, where + new Vector3(0f, 0.6f, 0f), [.. loot.Take(GameData.MaxSlots)], new Vector3(0f, 1.5f, 0f));
    }
}
