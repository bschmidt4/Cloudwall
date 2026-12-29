using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// How traders on islands sell something. Those with a stall have everything on its counter already, and more below it. Those without one stand in
/// the square, and hold out one thing after the other to whoever comes, with the other hand open for what that person has.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>How near someone must come before a trader without a stall takes something out.</summary>
    private const float ShownFor = 5f;

    /// <summary>What a trader does who is where they belong.</summary>
    private void Sell(Party party, Creature trader, uint tick)
    {
        if (party.Shop is not { } shop)
        {
            shop = party.Shop = LayOut(party);
            shop.Does = (shop.Kind == ShopKind.Stall ? Serve(party, shop, trader) : HoldOut(party, shop, trader)).GetEnumerator();
        }
        if (shop.Next > tick || !shop.Does.MoveNext())
            return;
        shop.Next = tick + (uint)shop.Does.Current;
    }

    private Shop LayOut(Party party)
    {
        var (at, yaw) = party.Post!.Value;
        var kind = party.Counter != null ? ShopKind.Stall : ShopKind.Hands;
        var shop = new Shop(kind, at + new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)) * ShopShape.BehindOf(kind), yaw) { Phase = ShopPhase.Open, Floor = party.Counter ?? PositionOf(party.Trader!, _now).Y };
        if (kind == ShopKind.Hands)
            return shop;
        for (int i = 0; i < shop.Lots.Length; i++)
            shop.Lots[i] = NextLot(party, shop);
        shop.Notes.AddRange(party.Offers.Take(ShopShape.Notes).Select(job => (job, 0u)));
        return shop;
    }

    /// <summary>Something else is more important for the moment. What lies there stays there, and they go on as soon as they are back.</summary>
    private void Leave(Party party, Shop shop)
    {
        if (party.Trader is not { } trader)
        {
            TakeIn(party, shop);
            party.Shop = null;
            return;
        }
        if (shop.Offer != null)
            shop.Look(null);
        if (!shop.Carries.Empty)
        {
            PutBack(party, shop.Carries);
            shop.Carries = default;
            shop.Changed();
        }
        if (!shop.Fetches.Empty)
        {
            PutBack(party, shop.Fetches);
            shop.Fetches = default;
        }
        if (shop.Kind == ShopKind.Hands && (shop.Lots[0] != null || shop.Notes.Count > 0))
        {
            TakeIn(party, shop);
            shop.Notes.Clear();
            shop.Changed();
        }
        shop.Does = (shop.Kind == ShopKind.Stall ? Serve(party, shop, trader) : HoldOut(party, shop, trader)).GetEnumerator();
        shop.Next = 0;
    }

    /// <summary>What they show next: something found, any of their goods, or a note with work, and all of it once before anything comes again.</summary>
    private static (ItemStack Item, int Cost, Job? Job)? NextShown(Party party, Shop shop, Func<ItemStack, int>? price)
    {
        for (int round = 0; round < 2; round++)
        {
            if (!party.Rare.Empty && shop.Shown.Add("rare"))
            {
                var rare = party.Rare;
                party.Rare = default;
                return (rare, price?.Invoke(rare) ?? 0, null);
            }
            for (int i = 0; i < party.Stock.Count; i++)
                if (shop.Shown.Add(party.Stock[i].Item.Id))
                    return TakeOut(party, i) is var (item, cost) ? (item, cost, null) : null;
            foreach (var job in party.Offers)
                if (shop.Shown.Add($"{job.Kind} {job.What}"))
                    return (default, 0, job);
            shop.Shown.Clear();
        }
        return null;
    }

    /// <summary>What they do without a stall. Each number is how many ticks that takes.</summary>
    private IEnumerable<int> HoldOut(Party party, Shop shop, Creature trader)
    {
        var ahead = trader.Home + shop.Front;
        while (true)
        {
            Vector2? who = party.Folk == Shared.World.Towns.IslandFolk.Haughty ? null : Nearest(_seen, trader.Home, ShownFor)?.Flat;
            bool holds = shop.Lots[0] != null || shop.Notes.Count > 0;
            if (shop.Bought.Count > 0)
            {
                // Into their pocket
                yield return 14;
                shop.Bought.RemoveAt(0);
                shop.Changed();
                yield return 14;
            }
            else if (holds && (shop.Another || who == null && shop.Offer == null || shop.Notes is [(_, not 0u)]))
            {
                // An arrow in a note is looked at for a moment.
                if (!shop.Another && shop.Notes.Count > 0 && who != null)
                    yield return 50;
                shop.Another = false;
                Do(trader, who ?? ahead, Stance.Works);
                shop.Notes.Clear();
                if (shop.Lots[0] is { } lot)
                {
                    (shop.Lots[0], shop.Carries) = (null, lot.Item);
                    shop.Changed();
                    yield return HandMotion.Ticks(HandMotion.GoodsTake(false));
                    PutBack(party, lot.Item);
                    shop.Carries = default;
                }
                shop.Changed();
                yield return 16;
            }
            else if (who is not { } near)
            {
                Eye(trader, _now, trader.Trail.At(_now), ahead);
                yield return 10;
            }
            else if (!holds && NextShown(party, shop, PriceOf) is var (item, cost, job))
            {
                shop.Another = false;
                shop.Fetches = item;
                Do(trader, near, Stance.Works);
                yield return 22;
                if (job == null)
                {
                    (shop.Carries, shop.Fetches) = (item, default);
                    shop.Changed();
                    yield return 16;
                }
                Do(trader, near, Stance.Shows);
                yield return 12;
                if (job != null)
                    shop.Notes.Add((job, 0));
                else
                    (shop.Lots[0], shop.Carries) = ((item, cost), default);
                shop.Changed();
                yield return HandMotion.Ticks(HandMotion.GoodsTake(false));
            }
            else
            {
                Eye(trader, _now, trader.Trail.At(_now), near, Stance.Shows);
                if (shop.Offer is { Seen: false })
                {
                    yield return 25;
                    if (shop.Offer is { Seen: false } still)
                        shop.Look(still with { Seen = true });
                }
                yield return 6;
            }
        }
    }
}
