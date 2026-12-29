using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// How traders on the road sell something. They stop, unfold a small stand beside the road, and fetch one thing after another from their pack animal.
/// Whoever has none takes the pack off, lays out a rug and sits down behind it. All of it takes time, and is packed up again once nobody is near.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>Something they put up, for as long as it stands there.</summary>
    /// <param name="Leans">Whether it lies on the ground as that slopes.</param>
    public sealed record Furnishing(ObjectForm Form, Vector2 At, float Yaw, bool Leans = false);

    public sealed partial class Party
    {
        /// <summary>What they sell something with, or null while they walk or rest.</summary>
        public Shop? Shop { get; internal set; }
        /// <summary>What they have put up at the moment. It is still there after the trader was killed.</summary>
        internal readonly List<Furnishing> Things = [];
        /// <summary>Which kinds of goods they had, by number.</summary>
        internal readonly Dictionary<ushort, ItemKind> Sells = [];
        public IReadOnlyList<Furnishing> Standing => Things;
    }

    /// <summary>What someone wants to sell. It stays in their pack until they agree on the price.</summary>
    /// <param name="Seen">Whether the trader has had a look at it.</param>
    public sealed record Offered(uint By, int Slot, ItemStack Item, int Worth, bool Seen = false);

    public sealed class Shop(ShopKind kind, Vector2 at, float yaw)
    {
        public readonly ShopKind Kind = kind;
        public bool Rug => Kind == ShopKind.Rug;
        public readonly Vector2 At = at;
        public readonly float Yaw = yaw;
        /// <summary>On an island: how high the ground is there.</summary>
        internal float Floor { get; init; }
        public ShopPhase Phase { get; internal set; }
        public StandIs Stand { get; private set; }
        public readonly (ItemStack Item, int Cost)?[] Lots = new (ItemStack, int)?[ShopShape.Room(kind)];
        public Offered? Offer { get; private set; }
        public ItemStack Carries { get; internal set; }
        /// <summary>What they are on their way to fetch. It is no longer among their other goods, and nobody sees it yet.</summary>
        internal ItemStack Fetches;
        /// <summary>What they bought, and have not put away yet.</summary>
        public readonly List<ItemStack> Bought = [];
        public readonly List<(Job Job, uint By)> Notes = [];
        /// <summary>Goes up whenever anyone could see that something is different.</summary>
        public uint Version { get; private set; } = 1;
        /// <summary>Whether they are about to leave.</summary>
        internal bool Closes;
        internal uint AloneSince, Next;
        internal IEnumerator<int> Does = null!;
        /// <summary>For those who hold out one thing: whether someone would rather see another one, and what they have shown already.</summary>
        internal bool Another;
        internal readonly HashSet<string> Shown = [];
        /// <summary>Someone attacked them since they came here.</summary>
        internal bool Disturbed;

        /// <summary>The way from the trader to whoever stands in front.</summary>
        internal Vector2 Front => new(MathF.Sin(Yaw), MathF.Cos(Yaw));
        /// <summary>Where the trader stands or sits.</summary>
        internal Vector2 Place => At - Front * ShopShape.BehindOf(Kind);
        /// <summary>Where the pack of one without an animal is.</summary>
        internal Vector2 PackAt => Place + new Vector2(-Front.Y, Front.X) * 0.72f;

        public void Changed() => Version++;

        internal void Move(StandIs to)
        {
            Stand = to;
            Changed();
        }

        public void Look(Offered? at)
        {
            Offer = at;
            Changed();
        }
    }

    private const uint AloneTicks = 5 * SimConfig.TickRate;
    /// <summary>Somebody is still interested within this distance.</summary>
    private const float Interested = 11f;
    /// <summary>What they lay out is worth about this much, if one alone isn't worth more.</summary>
    private const float LotWorth = 12f;
    private const float FetchWalk = 1.25f;
    /// <summary>How long they need to let go of something and straighten up, before they turn around.</summary>
    private const int LetsGo = 12;

    private static ObjectForm Dyed(Party party, CampThing thing) => ObjectForm.TradeOf(thing, party.Caravan!.Main, party.Caravan.Second);

    /// <summary>Whether one animal at least carries their goods.</summary>
    private static bool HasMule(Party party) => party.Carrying.Count > 0;

    /// <summary>Someone wants to trade. Returns false if there is no room for that.</summary>
    /// <param name="with">Where that person is.</param>
    public bool OpenShop(Party party, Vector2 with, uint tick)
    {
        if (party.Trader is not { } trader)
            return false;
        if (party.Shop is { } open)
        {
            (open.Closes, open.AloneSince) = (open.Disturbed, 0);
            return true;
        }
        bool rug = !HasMule(party);
        var here = trader.Trail.At(tick);
        Vector2 on = Spot(party, 1f, 0f) - Spot(party, -1f, 0f), along = on.LengthSquared() > 0.01f ? Vector2.Normalize(on) : Vector2.UnitX, side = new(-along.Y, along.X);
        if (Vector2.Dot(with - here, side) < 0f)
            side = -side;
        // On the side where someone waits for them, unless that person is in the way.
        (Vector2 At, float Yaw)? best = null;
        float least = 0.55f;
        foreach (float way in (ReadOnlySpan<float>)[1f, -1f])
            foreach (float off in (ReadOnlySpan<float>)[0f, 1.2f, -1.2f, 1.7f, -1.7f])
            {
                Vector2 front = side * way, at = here + front * (rug ? 1.35f : 1.15f) + along * off;
                if (_seen.Any(p => Vector2.Distance(p.Flat, at) < 1.7f && OutsideOf(at, front, p.Flat) < 0.45f) || Unevenness(at, front) is var uneven && !(uneven < least))
                    continue;
                // Better not where an animal stands
                if (party.Mules.Any(m => Vector2.Distance(m.Trail.At(tick), at - front * 0.6f) < 2.1f) && (uneven += 0.3f) >= least)
                    continue;
                (least, best) = (MathF.Max(0f, uneven - 0.2f), (at, MathF.Atan2(front.X, front.Y)));
            }
        if (best is not var (place, yaw))
            return false;
        party.Shop = new Shop(rug ? ShopKind.Rug : ShopKind.Stand, place, yaw);
        party.Shop.Does = Keep(party, party.Shop, trader).GetEnumerator();
        return true;
    }

    /// <summary>How far someone is from the edge of a stand.</summary>
    private static float OutsideOf(Vector2 at, Vector2 front, Vector2 who)
    {
        Vector2 off = who - at;
        float x = MathF.Max(0f, MathF.Abs(Vector2.Dot(off, new Vector2(front.Y, -front.X))) - 0.95f), z = MathF.Max(0f, MathF.Abs(Vector2.Dot(off, front)) - 0.5f);
        return MathF.Sqrt(x * x + z * z);
    }

    /// <summary>How much higher one corner of a stand would be than another. Infinite where none can stand.</summary>
    private float Unevenness(Vector2 at, Vector2 front)
    {
        var aside = new Vector2(front.Y, -front.X);
        float low = float.MaxValue, high = float.MinValue;
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(0f, 0f), (0.9f, 0.4f), (-0.9f, 0.4f), (0.9f, -0.4f), (-0.9f, -0.4f)])
        {
            if (!CanStand(at + aside * x + front * z, null, out float height))
                return float.PositiveInfinity;
            (low, high) = (MathF.Min(low, height), MathF.Max(high, height));
        }
        return high - low;
    }

    /// <summary>They are gone, or somebody else, so nothing of theirs is left.</summary>
    private void ClearAway(Party party)
    {
        if (party.Shop is { } shop)
            TakeIn(party, shop);
        (party.Shop, party.Camp) = (null, null);
        party.Things.Clear();
    }

    /// <summary>Nobody is left who sells anything there. What they put up stays for now.</summary>
    public void Abandon(Party party) => party.Shop = null;

    /// <summary>What was laid out is with their other goods again.</summary>
    private static void TakeIn(Party party, Shop shop)
    {
        for (int i = 0; i < shop.Lots.Length; i++)
        {
            if (shop.Lots[i] is { } lot)
                PutBack(party, lot.Item);
            shop.Lots[i] = null;
        }
        if (shop.Phase != ShopPhase.Folds && !shop.Carries.Empty)
            PutBack(party, shop.Carries);
        if (!shop.Fetches.Empty)
            PutBack(party, shop.Fetches);
        (shop.Carries, shop.Fetches) = (default, default);
    }

    private static void PutBack(Party party, in ItemStack item)
    {
        if (item.Find.Made)
        {
            if (party.Rare.Empty)
                party.Rare = item;
            return;
        }
        ushort kind = item.Item;
        int line = party.Stock.FindIndex(s => s.Item.Index == kind);
        if (line >= 0)
            party.Stock[line] = (party.Stock[line].Item, party.Stock[line].Count + item.Count);
        else if (party.Sells.TryGetValue(kind, out var sold))
            party.Stock.Add((sold, item.Count));
    }

    /// <summary>What they lay out next, which is no longer among their other goods then.</summary>
    private (ItemStack Item, int Cost)? NextLot(Party party, Shop shop)
    {
        if (!party.Rare.Empty)
        {
            var rare = party.Rare;
            party.Rare = default;
            return (rare, PriceOf?.Invoke(rare) ?? 0);
        }
        if (party.Stock.Count == 0)
            return null;
        // Something that doesn't lie there yet, as long as there is anything.
        var others = Enumerable.Range(0, party.Stock.Count).Where(i => !shop.Lots.Any(l => l is { } lot && lot.Item.Item == party.Stock[i].Item.Index)).ToList();
        return TakeOut(party, others.Count > 0 ? others[_random.Next(others.Count)] : _random.Next(party.Stock.Count));
    }

    /// <summary>As much of one of their goods as they sell at once.</summary>
    private static (ItemStack Item, int Cost) TakeOut(Party party, int line)
    {
        var (kind, left) = party.Stock[line];
        int count = 1;
        foreach (int some in (ReadOnlySpan<int>)[20, 10, 5, 2])
            if (some <= left && some <= kind.Stack && kind.Value * some <= LotWorth)
            {
                count = some;
                break;
            }
        party.Sells[kind.Index] = kind;
        if (left > count)
            party.Stock[line] = (kind, left - count);
        else
            party.Stock.RemoveAt(line);
        return (GameData.New(kind, count), TradeRules.Cost(kind, count));
    }

    /// <summary>What something found costs.</summary>
    public Func<ItemStack, int>? PriceOf { get; set; }

    private void Tend(Party party, Shop shop, uint tick)
    {
        if (tick < party.ScaredUntil || party.Fights)
        {
            if (shop.Offer != null)
                shop.Look(null);
            shop.Disturbed = true;
            return;
        }
        if (party.Trader is not { } trader)
            return;
        if (shop.Disturbed && !shop.Closes)
        {
            // They only want to get away from here.
            (shop.Closes, shop.Next) = (true, 0);
            shop.Does = Fold(party, shop, trader).GetEnumerator();
        }
        if (Nearest(_seen, shop.At, Interested) != null)
            shop.AloneSince = 0;
        else if (shop.AloneSince == 0)
            shop.AloneSince = tick;
        if (_night || shop.AloneSince != 0 && tick - shop.AloneSince > AloneTicks)
            shop.Closes = true;
        if (tick < shop.Next)
            return;
        if (shop.Does.MoveNext())
            shop.Next = tick + (uint)shop.Does.Current;
        else
            party.Shop = null;
    }

    private void Do(Creature c, Vector2 looksAt, Stance stance)
    {
        var here = c.Trail.At(_now);
        Go(c, Leg.Standing(_now, here, Leg.FacingTo(here, looksAt), stance));
    }

    private IEnumerable<int> WalkTo(Creature c, Vector2 to, float speed)
    {
        var here = c.Trail.At(_now);
        if (Vector2.Distance(here, to) < 0.12f)
            yield break;
        var leg = Leg.Between(_now, here, to, speed);
        Go(c, leg);
        yield return (int)MathF.Ceiling(leg.Ticks);
    }

    /// <summary>To the goods and back: an animal beside which someone stands, or the pack on the ground.</summary>
    private IEnumerable<int> GoToGoods(Party party, Shop shop, Creature trader)
    {
        if (shop.Rug)
        {
            Do(trader, shop.PackAt, Stance.Kneels);
            yield return 25;
            yield break;
        }
        if (shop.Kind == ShopKind.Stall)
        {
            // Down behind the counter, where all the rest is
            Do(trader, shop.At, Stance.Kneels);
            yield return 32;
            yield break;
        }
        if (party.Mule is not { } mule || mule.Trail.At(_now) is var there && Vector2.Distance(there, shop.Place) > 14f)
            yield break;
        Vector2 back = shop.Place - there, aside = new(-shop.Front.X, -shop.Front.Y);
        // Beside it, on the side away from the stand, and never through it.
        var to = there + (back.LengthSquared() > 0.01f ? Vector2.Normalize(back) * 0.55f : default) + (Vector2.Dot(aside, there - shop.At) > 0f ? aside : -aside) * 0.75f;
        yield return LetsGo;
        foreach (int wait in WalkTo(trader, to, FetchWalk))
            yield return wait;
        Do(trader, there, Stance.Works);
        yield return 35;
    }

    /// <summary>To the side of the animal where the folded stand hangs, or from there to somewhere else, but never through the animal.</summary>
    /// <param name="to">Where to, or null for that side.</param>
    private IEnumerable<int> PassMule(Party party, Creature trader, Vector2? to, float speed)
    {
        if (party.Mule is not { } mule)
            yield break;
        var at = mule.Trail.At(_now);
        float yaw = mule.Trail.Latest.Facing;
        Vector2 ahead = new(-MathF.Sin(yaw), -MathF.Cos(yaw)), right = new(-ahead.Y, ahead.X), goal = to ?? at + right * 1.12f - ahead * 0.05f, from = trader.Trail.At(_now), way = goal - from;
        float along = way.LengthSquared() < 0.01f ? 0f : Math.Clamp(Vector2.Dot(at - from, way) / way.LengthSquared(), 0f, 1f);
        if (Vector2.Distance(from + way * along, at) < 0.85f)
        {
            // Around whichever end is nearer
            Vector2 Corner(float end) => at + ahead * end + right * MathF.Sign(Vector2.Dot((to == null ? from : goal) - at, right)) * 0.35f;
            var corner = Vector2.Distance(from, Corner(1.75f)) + Vector2.Distance(Corner(1.75f), goal) < Vector2.Distance(from, Corner(-1.55f)) + Vector2.Distance(Corner(-1.55f), goal) ? Corner(1.75f) : Corner(-1.55f);
            foreach (int wait in WalkTo(trader, corner, speed))
                yield return wait;
        }
        foreach (int wait in WalkTo(trader, goal, speed))
            yield return wait;
        if (to != null)
            yield break;
        Do(trader, trader.Trail.At(_now) - right, Stance.Works);
        yield return 35;
    }

    private IEnumerable<int> GoBack(Shop shop, Creature trader)
    {
        if (shop.Kind == ShopKind.Stand)
            foreach (int wait in WalkTo(trader, shop.Place, FetchWalk))
                yield return wait;
        Do(trader, shop.At, shop.Rug ? Stance.Kneels : Stance.Works);
        yield return 15;
    }

    /// <summary>How long they need to lift the folded stand from an animal, to lay it down, and the other way around.</summary>
    private static readonly int Lifts = HandMotion.Ticks(HandMotion.CaseGrip + HandMotion.CaseTakes + 0.15f);
    private static int TakesUp(Shop shop) => HandMotion.Ticks(HandMotion.GoodsGrip + HandMotion.GoodsTake(shop.Rug));

    /// <summary>They unfold their stand or fold it up, going from one side of it to the other. See <see cref="StandMotion"/>.</summary>
    private IEnumerable<int> Handle(Shop shop, Creature trader, bool up)
    {
        var stops = StandMotion.Stops;
        var along = new Vector2(shop.Front.Y, -shop.Front.X);
        // Closer than when they sell, to reach all of it
        Vector2 To(int stop) => shop.Place + shop.Front * 0.17f + along * stops[stop].Aside;
        uint began = _now;
        int Until(float seconds) => Math.Max(1, HandMotion.Ticks(up ? seconds : (StandMotion.Unfolds - seconds) / StandMotion.Faster) - (int)(_now - began));
        for (int k = 0; k < stops.Count; k++)
        {
            int i = up ? k : stops.Count - 1 - k;
            var (here, to) = (trader.Trail.At(_now), To(i));
            if (Vector2.Distance(here, to) > 0.12f)
            {
                // A step to the side, without turning away from their work
                var step = Leg.Between(_now, here, to, StandMotion.Steps);
                Go(trader, step with { Facing = Leg.FacingTo(default, shop.Front * 1.2f + Vector2.Normalize(to - here)) });
                yield return (int)MathF.Ceiling(step.Ticks);
            }
            Do(trader, To(i) + shop.Front, Stance.Works);
            yield return Until(up ? i + 1 < stops.Count ? stops[i + 1].Leaves : StandMotion.Unfolds : stops[i].Arrives);
        }
        foreach (int wait in WalkTo(trader, shop.Place, FetchWalk))
            yield return wait;
        Do(trader, shop.At, Stance.Works);
    }

    /// <summary>What they do at their goods as long as there is nobody to leave: fetch something, look at what others offer, and put away what they bought.</summary>
    private IEnumerable<int> Serve(Party party, Shop shop, Creature trader)
    {
        while (!shop.Closes)
        {
            int free = Array.IndexOf(shop.Lots, null);
            if (shop.Bought.Count > 0)
            {
                Do(trader, shop.At, shop.Rug ? Stance.Kneels : Stance.Works);
                yield return 15;
                shop.Carries = shop.Bought[0];
                shop.Bought.RemoveAt(0);
                shop.Changed();
                yield return TakesUp(shop);
                foreach (int wait in GoToGoods(party, shop, trader))
                    yield return wait;
                shop.Carries = default;
                shop.Changed();
                yield return 14;
                foreach (int wait in GoBack(shop, trader))
                    yield return wait;
            }
            else if (shop.Offer is { } offer)
            {
                if (!offer.Seen)
                {
                    Do(trader, Nearest(_seen, shop.At, Interested) is { } who && shop.Rug ? who.Flat : shop.At, shop.Rug ? Stance.Reaches : Stance.Free);
                    yield return 25;
                    if (shop.Offer is { Seen: false } still)
                        shop.Look(still with { Seen = true });
                }
                yield return 5;
            }
            else if (free >= 0 && NextLot(party, shop) is { } lot)
            {
                shop.Fetches = lot.Item;
                foreach (int wait in GoToGoods(party, shop, trader))
                    yield return wait;
                (shop.Carries, shop.Fetches) = (lot.Item, default);
                shop.Changed();
                yield return 14;
                foreach (int wait in GoBack(shop, trader))
                    yield return wait;
                (shop.Lots[free], shop.Carries) = (lot, default);
                shop.Changed();
                yield return HandMotion.Ticks(HandMotion.GoodsTake(shop.Rug)) + 5;
            }
            else
            {
                // Nothing to do but to look at whoever is there.
                Eye(trader, _now, trader.Trail.At(_now), Nearest(_seen, shop.At, Interested)?.Flat ?? shop.At, shop.Rug ? Stance.Sits : Stance.Free);
                yield return 10;
            }
        }
    }

    /// <summary>Everything they do from when they stop until they walk on. Each number is how many ticks that takes.</summary>
    private IEnumerable<int> Keep(Party party, Shop shop, Creature trader)
    {
        // Their notes stay pinned to the board of the stand, or lie rolled up in the rug, so they come out along with it.
        void Pinned()
        {
            shop.Notes.AddRange(party.Offers.Take(ShopShape.Notes).Select(job => (job, 0u)));
            shop.Changed();
        }
        if (shop.Rug)
            foreach (int wait in WalkTo(trader, shop.Place, 1f))
                yield return wait;
        if (shop.Rug)
        {
            // Off with the pack, and then everything at leisure.
            Do(trader, shop.PackAt, Stance.Works);
            yield return 22;
            party.Things.Add(new Furnishing(Dyed(party, CampThing.Pack), shop.PackAt, shop.Yaw));
            shop.Changed();
            yield return HandMotion.Ticks(HandMotion.PackAll + 0.3f);
            Do(trader, shop.At, Stance.Kneels);
            yield return 32;
            party.Things.Add(new Furnishing(Dyed(party, CampThing.Rug), shop.At, shop.Yaw, Leans: true));
            Pinned();
            yield return HandMotion.Ticks(HandMotion.RugAll + 0.3f);
        }
        else
        {
            // It hangs folded at the side of their animal. They untie it, hoist it onto a shoulder, and lay it down where it will stand.
            foreach (int wait in PassMule(party, trader, null, FetchWalk))
                yield return wait;
            shop.Move(StandIs.Carried);
            yield return Lifts;
            foreach (int wait in PassMule(party, trader, shop.Place, 1f))
                yield return wait;
            // They face the place before they set it down.
            Do(trader, shop.At, Stance.Works);
            yield return 38;
            shop.Move(StandIs.Down);
            yield return Lifts;
            shop.Move(StandIs.Up);
            party.Things.Add(new Furnishing(Dyed(party, CampThing.Stand), shop.At, shop.Yaw));
            Pinned();
            foreach (int wait in Handle(shop, trader, up: true))
                yield return wait;
        }
        while (true)
        {
            shop.Phase = ShopPhase.Open;
            shop.Changed();
            foreach (int wait in Serve(party, shop, trader))
                yield return wait;
            if (shop.Offer != null)
                shop.Look(null);
            shop.Phase = ShopPhase.Folds;
            shop.Changed();
            for (int i = shop.Lots.Length - 1; i >= 0 && shop.Closes; i--)
                if (shop.Lots[i] is { } lies)
                {
                    Do(trader, shop.At, shop.Rug ? Stance.Kneels : Stance.Works);
                    yield return 8;
                    // Someone may have bought it at the last moment, or not left after all.
                    if (shop.Lots[i] == null || !shop.Closes)
                        continue;
                    PutBack(party, lies.Item);
                    (shop.Lots[i], shop.Carries) = (null, lies.Item);
                    shop.Changed();
                    yield return TakesUp(shop) + 12;
                }
            if (!shop.Carries.Empty)
            {
                foreach (int wait in GoToGoods(party, shop, trader))
                    yield return wait;
                shop.Carries = default;
                shop.Changed();
            }
            if (!shop.Closes)
                continue;
            foreach (int wait in Fold(party, shop, trader))
                yield return wait;
            yield break;
        }
    }

    /// <summary>Puts away whatever is still there, and the stand itself.</summary>
    private IEnumerable<int> Fold(Party party, Shop shop, Creature trader)
    {
        TakeIn(party, shop);
        shop.Phase = ShopPhase.Folds;
        shop.Bought.Clear();
        shop.Changed();
        foreach (int wait in WalkTo(trader, shop.Place, FetchWalk))
            yield return wait;
        Do(trader, shop.At, shop.Rug ? Stance.Kneels : Stance.Works);
        yield return shop.Rug ? 30 : 15;
        int put = party.Things.RemoveAll(t => (CampThing)t.Form.Variant is CampThing.Stand or CampThing.Rug);
        if (shop.Rug && put > 0)
            yield return HandMotion.Ticks(HandMotion.RugAll);
        if (shop.Rug || shop.Stand != StandIs.Up)
            Unpinned();
        void Unpinned()
        {
            shop.Notes.Clear();
            shop.Changed();
        }
        if (!shop.Rug && shop.Stand != StandIs.Packed)
        {
            // Back to the animal with it
            if (shop.Stand == StandIs.Up)
            {
                shop.Move(StandIs.Down);
                foreach (int wait in Handle(shop, trader, up: false))
                    yield return wait;
                Unpinned();
                yield return 10;
            }
            Do(trader, shop.At, Stance.Works);
            yield return 8;
            shop.Move(StandIs.Carried);
            yield return Lifts;
            foreach (int wait in PassMule(party, trader, null, 1f))
                yield return wait;
            shop.Move(StandIs.Packed);
            yield return Lifts;
        }
        yield return 20;
        if (shop.Rug)
        {
            Do(trader, shop.PackAt, Stance.Works);
            yield return 30;
            party.Things.Clear();
            yield return HandMotion.Ticks(HandMotion.PackAll + 0.2f);
        }
    }
}
