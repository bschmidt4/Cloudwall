using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// The stands of traders on the road: what is put up there, telling everyone nearby what lies on them, and dealing. What the traders do is in
/// <see cref="WorldCreatures"/>.
/// </summary>
public sealed partial class GameServer
{
    private const int ShopsEvery = 5;
    /// <summary>Which object each thing is that a trader put up.</summary>
    private readonly Dictionary<WorldCreatures.Furnishing, uint> _furnished = [];

    private void UpdateShops()
    {
        if (Creatures == null || CurrentTick % ShopsEvery != 0)
            return;
        var standing = new HashSet<WorldCreatures.Furnishing>();
        foreach (var party in Herds.SelectMany(h => h.Parties))
        {
            foreach (var thing in party.Standing)
                if (standing.Add(thing) && !_furnished.ContainsKey(thing))
                    PutUp(thing);
            if (party.Shop is { Offer: { } offer } shop && !StillOffers(party, shop, offer))
                shop.Look(null);
            if (party is { Folk: Shared.World.Towns.IslandFolk.Generous, Shop: { } its })
                foreach (var p in _players.Values)
                    if (IsAt(p, party, its) && WontDeal(p, party) == null)
                        Present(p, party);
        }
        foreach (var (gone, id) in _furnished.Where(f => !standing.Contains(f.Key)).ToList())
        {
            Objects?.Remove(id);
            _furnished.Remove(gone);
        }
        if (CurrentTick % StokeEvery == 0)
            foreach (var (thing, id) in _furnished)
                if (thing.Form.Kind == ObjectKind.Campfire && _options.Data.Fires is { } fires)
                    Objects?.SetBurning(id, fires.MostSeconds);
        foreach (var p in _byPeer.Values)
            ShowShops(p);
    }

    private void PutUp(WorldCreatures.Furnishing thing)
    {
        if (Objects == null || Pose(thing.At, thing.Yaw, thing.Leans) is not { } pose)
            return;
        // Nobody is buried under it. It waits until they have stepped aside.
        if (People.Any(p => Vector3.Distance(p.World, pose.Position) < 3f && thing.Form.DistanceOutside(pose, p.World + new Vector3(0f, 0.3f, 0f)) < 0.42f))
            return;
        uint id = _furnished[thing] = Objects.AddProp(pose, thing.Form);
        if (thing.Form.Kind == ObjectKind.Campfire && _options.Data.Fires is { } fires)
            Objects.SetBurning(id, fires.MostSeconds);
    }

    /// <param name="leans">Whether it lies on the ground as that slopes, instead of standing upright.</param>
    private ObjectPose? Pose(Vector2 at, float yaw, bool leans)
    {
        float High(Vector2 there) => _terrain!.Map.StandingHeightAt(there.X, there.Y);
        float height = High(at);
        if (!float.IsFinite(height))
            return null;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        if (!leans)
            return new ObjectPose(new Vector3(at.X, height, at.Y), turn);
        Vector2 front = new(MathF.Sin(yaw), MathF.Cos(yaw)), aside = new(MathF.Cos(yaw), -MathF.Sin(yaw));
        const float x = 0.8f, z = 0.5f;
        float pitch = MathF.Atan2(High(at - front * z) - High(at + front * z), 2f * z), roll = MathF.Atan2(High(at + aside * x) - High(at - aside * x), 2f * x);
        if (!float.IsFinite(pitch) || !float.IsFinite(roll))
            (pitch, roll) = (0f, 0f);
        return new ObjectPose(new Vector3(at.X, MathF.Max(height, (High(at + aside * x) + High(at - aside * x)) / 2f), at.Y),
            turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Math.Clamp(pitch, -0.4f, 0.4f)) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Math.Clamp(roll, -0.4f, 0.4f)));
    }

    /// <summary>In the world, or on the island where they live.</summary>
    private ObjectPose PoseOf(WorldCreatures.Party party, WorldCreatures.Shop shop) => party.Frame == 0 ? Pose(shop.At, shop.Yaw, shop.Rug) ?? default
        : new(new Vector3(shop.At.X, shop.Floor, shop.At.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, shop.Yaw));

    /// <summary>Whether what someone offers is still where it was, and they still are there.</summary>
    private bool StillOffers(WorldCreatures.Party party, WorldCreatures.Shop shop, WorldCreatures.Offered offer) =>
        _players.TryGetValue(offer.By, out var p) && !p.Asleep && !p.Vitals.Dead && offer.Slot < p.Pack.Slots.Count && p.Pack.Slots[offer.Slot] is { Empty: false } now
        && now with { Count = offer.Item.Count } == offer.Item && now.Count >= offer.Item.Count && IsAt(p, party, shop, 1.5f);

    private bool IsAt(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, float more = 0f) =>
        party.Trader != null && p.State.Frame == party.Frame && !p.State.Burden.Mounted() && Vector3.Distance(p.State.Position, PoseOf(party, shop).Position) < ShopShape.Reach + 0.6f + more;

    // --- Telling --------------------------------------------------------------------------------

    private void ShowShops(ServerPlayer p)
    {
        foreach (var party in Herds.SelectMany(h => h.Parties))
            if (party is { Shop: { } shop, Trader: { } trader } && p.Creatures.Contains(trader.Id) && p.Shops.GetValueOrDefault(trader.Id) != shop.Version)
            {
                p.Shops[trader.Id] = shop.Version;
                _writer.Begin(MessageType.Shop);
                ViewOf(party, shop, trader.Id).Write(_writer);
                Send(p.Peer, Delivery.Reliable);
            }
        if (p.Shops.Count == 0)
            return;
        foreach (uint id in p.Shops.Keys.ToList())
            if (!p.Creatures.Contains(id))
                p.Shops.Remove(id);
            else if (CreatureOf(id)?.Party?.Shop == null)
            {
                p.Shops.Remove(id);
                _writer.Begin(MessageType.Shop);
                ShopView.Gone(id).Write(_writer);
                Send(p.Peer, Delivery.Reliable);
            }
    }

    private ShopView ViewOf(WorldCreatures.Party party, WorldCreatures.Shop shop, uint trader)
    {
        var lots = new List<ShopLot>();
        for (int i = 0; i < shop.Lots.Length; i++)
            if (shop.Lots[i] is var (item, cost))
                lots.Add(new ShopLot((byte)i, item, cost));
        return new ShopView(trader, shop.Kind, party.Frame, PoseOf(party, shop), shop.Phase, shop.Stand, party.Purse, lots, shop.Offer is { } o ? new ShopOffer(o.By, o.Item, o.Seen ? o.Worth : 0) : null,
            shop.Carries, shop.Bought.Count > 0 ? shop.Bought[0] : default, [.. shop.Notes], [.. party.Wants.Select(w => w.Index)], NextTrader(party));
    }

    // --- Dealing --------------------------------------------------------------------------------

    /// <summary>Someone wants to trade with whoever walks along the road.</summary>
    private void Stop(ServerPlayer p, WorldCreatures.Party party)
    {
        // Nobody is paid for finding a place that they are nearly at.
        if (party.Shop == null)
            party.Offers.RemoveAll(o => o.Kind == JobKind.Scout && Vector2.Distance(o.Place, party.At) < Trade!.Jobs.ScoutFrom);
        if (party.Camp != null || IsNight)
            Tell(p, TradeResult.Closed);
        else if (!Creatures!.OpenShop(party, new Vector2(p.World.X, p.World.Z), CurrentTick))
            Tell(p, TradeResult.NoSpace);
    }

    private bool OnShop(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        var act = (ShopAct)r.Byte();
        int a = (int)Math.Min(r.VarUInt(), int.MaxValue), b = (int)Math.Min(r.VarUInt(), int.MaxValue), c = (int)Math.Min(r.VarUInt(), int.MaxValue), d = (int)Math.Min(r.VarUInt(), int.MaxValue);
        if (!r.Complete || !Enum.IsDefined(act))
            return false;
        if (Trade is not { } trade || CreatureOf(id) is not { Party: { GoneUntil: 0, Shop: { } shop } party } || !IsAt(p, party, shop)
            // Not through a wall
            || !Sees(p, Frames.At(party.Frame, CurrentTick).ToWorld(PoseOf(party, shop).Position) + new Vector3(0f, 1.3f, 0f)))
            return true;
        if (WontDeal(p, party) is { } why)
        {
            Tell(p, why);
            return true;
        }
        var (result, amount) = act switch
        {
            ShopAct.Buy => BuyLot(p, party, shop, trade, a, b, c, d),
            ShopAct.Offer => OfferTo(p, party, shop, trade, a, b, c),
            ShopAct.Accept => AcceptFor(p, party, shop, trade, a),
            ShopAct.TakeBack => TakeBack(p, shop),
            ShopAct.Pin => Pin(p, party, shop, trade, a, b),
            ShopAct.Unpin => Unpin(p, party, shop, a, b),
            ShopAct.Next => ShowAnother(shop),
            _ when b != p.Jobs.Count => (TradeResult.Gone, 0),
            ShopAct.Renounce => Renounce(p, party, shop, a),
            _ => Deliver(p, shop, trade, a),
        };
        if (result is { } told)
            Tell(p, told, amount);
        return true;
    }

    private (TradeResult?, int) BuyLot(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, TradeRules trade, int place, int item, int count, int cost)
    {
        // Something else may lie there by now.
        if (place >= shop.Lots.Length || shop.Lots[place] is not var (goods, price) || goods.Item != item || goods.Count != count || price != cost)
            return (TradeResult.Gone, 0);
        if (p.Pack.CountOf(trade.Coin.Index) < cost)
            return (TradeResult.TooFewCoins, cost);
        // The coins make room for what they buy.
        var before = p.Pack.All.ToArray();
        p.Pack.Spend(trade.Coin.Index, cost);
        if (p.Pack.RoomFor(goods) < goods.Count)
        {
            PutBack(p, before);
            return (TradeResult.NoRoom, 0);
        }
        p.Pack.Add(goods);
        party.Purse += cost;
        shop.Lots[place] = null;
        shop.Changed();
        PackChanged(p);
        return (TradeResult.Bought, cost);
    }

    private (TradeResult?, int) OfferTo(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, TradeRules trade, int slot, int item, int count)
    {
        if (shop.Phase != ShopPhase.Open || slot >= p.Pack.Slots.Count || p.Pack.Slots[slot] is not { Empty: false } stack || stack.Item != item || count < 1 || count > stack.Count)
            return (TradeResult.Gone, 0);
        if (shop.Bought.Count > 0 || shop.Offer is { } other && other.By != p.Id)
            return (TradeResult.Occupied, 0);
        bool wanted = party.Wants.Contains(_options.Data.Items[item]);
        int WorthOf(int some) => trade.Worth(stack with { Count = (ushort)some }, _options.Data, wanted);
        if (WorthOf(count) == 0)
            return (TradeResult.Worthless, 0);
        // As much of it as they can pay for.
        while (count > 0 && WorthOf(count) > party.Purse)
            count--;
        if (count == 0 || WorthOf(count) == 0)
            return (TradeResult.PurseEmpty, 0);
        shop.Look(new WorldCreatures.Offered(p.Id, slot, stack with { Count = (ushort)count }, WorthOf(count)));
        return (null, 0);
    }

    private (TradeResult?, int) AcceptFor(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, TradeRules trade, int worth)
    {
        if (shop.Offer is not { Seen: true } offer || offer.By != p.Id || offer.Worth != worth || !StillOffers(party, shop, offer))
            return (TradeResult.Gone, 0);
        var (result, coins) = Sell(p, party, trade, offer.Slot, offer.Item.Item, offer.Item.Count);
        if (result == TradeResult.Sold)
        {
            shop.Bought.Add(offer.Item);
            shop.Look(null);
        }
        return (result, coins);
    }

    /// <summary>Someone wants to see what else they have.</summary>
    private static (TradeResult?, int) ShowAnother(WorldCreatures.Shop shop)
    {
        shop.Another = shop.Kind == ShopKind.Hands;
        return (null, 0);
    }

    private static (TradeResult?, int) TakeBack(ServerPlayer p, WorldCreatures.Shop shop)
    {
        if (shop.Offer is { } offer && offer.By == p.Id)
            shop.Look(null);
        return (null, 0);
    }

    private (TradeResult?, int) Pin(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, TradeRules trade, int index, int of)
    {
        if (index >= shop.Notes.Count || of != shop.Notes.Count || shop.Notes[index] is not (var job, 0u))
            return (TradeResult.Gone, 0);
        if (p.Jobs.Count >= trade.Jobs.AtOnce)
            return (TradeResult.TooManyJobs, trade.Jobs.AtOnce);
        // Nobody is paid for finding a place that they are nearly at. Islands get there by themselves.
        if (job.Kind == JobKind.Scout && Vector2.Distance(job.Place, PlaceOf(party)) < trade.Jobs.ScoutFrom)
        {
            party.Offers.Remove(job);
            shop.Notes.RemoveAt(index);
            shop.Changed();
            return (TradeResult.Gone, 0);
        }
        // The one in hand, or else the first they have.
        int arrow = p.Pack.KindIn(p.Hand)?.Arrow != null ? p.Hand : Enumerable.Range(0, p.Pack.Slots.Count).FirstOrDefault(i => p.Pack.KindIn(i)?.Arrow != null, -1);
        if (arrow < 0)
            return (TradeResult.NeedsArrow, 0);
        p.Pack.Take(arrow, 1);
        p.Jobs.Add(job);
        party.Offers.Remove(job);
        shop.Notes[index] = (job, p.Id);
        shop.Changed();
        JobsChanged(p);
        PackChanged(p);
        return (TradeResult.TookJob, 0);
    }

    /// <summary>Someone would rather not do it after all. The arrow has done its duty and breaks.</summary>
    private (TradeResult?, int) Unpin(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, int index, int of)
    {
        if (index >= shop.Notes.Count || of != shop.Notes.Count)
            return (TradeResult.Gone, 0);
        var (job, by) = shop.Notes[index];
        if (by != p.Id || p.Jobs.FindIndex(j => j.Kind == job.Kind && j.What == job.What && j.Pay == job.Pay) is not (>= 0 and var mine))
            return (TradeResult.Gone, 0);
        p.Jobs.RemoveAt(mine);
        party.Offers.Add(job);
        shop.Notes[index] = (job, 0);
        shop.Changed();
        JobsChanged(p);
        return (TradeResult.GaveUp, 0);
    }

    /// <summary>Someone gives up work, whoever wanted it done. If its note hangs here, others can take it on again.</summary>
    private (TradeResult?, int) Renounce(ServerPlayer p, WorldCreatures.Party party, WorldCreatures.Shop shop, int index)
    {
        if (index >= p.Jobs.Count)
            return (TradeResult.Gone, 0);
        var job = p.Jobs[index];
        if (shop.Notes.FindIndex(n => n.By == p.Id && n.Job.Kind == job.Kind && n.Job.What == job.What && n.Job.Pay == job.Pay) is >= 0 and var note)
            return Unpin(p, party, shop, note, shop.Notes.Count);
        p.Jobs.RemoveAt(index);
        JobsChanged(p);
        return (TradeResult.GaveUp, 0);
    }

    private (TradeResult?, int) Deliver(ServerPlayer p, WorldCreatures.Shop shop, TradeRules trade, int index)
    {
        var job = index < p.Jobs.Count ? p.Jobs[index] : null;
        var (result, coins) = HandIn(p, trade, index);
        // They take it to the rest.
        if (result == TradeResult.Paid && job is { Kind: JobKind.Bring } && _options.Data.Find(job.What) is { } brought && shop.Phase == ShopPhase.Open)
        {
            shop.Bought.Add(GameData.New(brought, Math.Min(job.Count, brought.Stack)));
            shop.Changed();
        }
        return (result, coins);
    }

    /// <summary>Everything that lay on the stand of a trader who was just killed flies off it.</summary>
    private void Overturn(WorldCreatures.Party party)
    {
        if (party.Shop is not { } shop)
            return;
        List<ItemStack> all = [.. shop.Lots.Where(l => l != null).Select(l => l!.Value.Item)];
        if (shop.Phase != ShopPhase.Folds && !shop.Carries.Empty)
            all.Add(shop.Carries);
        if (!shop.Fetches.Empty)
            all.Add(shop.Fetches);
        all.AddRange(shop.Bought);
        shop.Bought.Clear();
        shop.Fetches = default;
        Array.Clear(shop.Lots);
        var at = Frames.At(party.Frame, CurrentTick).ToWorld(PoseOf(party, shop).Position);
        Creatures!.Abandon(party);
        Burst(party.Frame, at + new Vector3(0f, shop.Rug ? 0.3f : ShopShape.High + 0.15f, 0f), all);
    }
}
