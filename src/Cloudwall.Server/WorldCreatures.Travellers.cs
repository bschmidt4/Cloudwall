using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Traders who wander along the old roads, with guards and pack animals as it suits what they sell. See <see cref="Caravan"/>. Far from everyone they are only a number that
/// says how far along they are. They become creatures shortly before someone could see them.
/// </summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>Whom it travels with, or null for an animal.</summary>
        public Party? Party { get; internal init; }
        /// <summary>What it looks like and what it wears follows from this, or 0. See <see cref="Caravan.Of"/>.</summary>
        public uint Look { get; internal init; }
        /// <summary>Which one of those with that look it is.</summary>
        public byte Number { get; internal init; }
    }

    /// <summary>A trader with whoever and whatever comes along.</summary>
    public sealed partial class Party
    {
        internal RoadWay Way = null!;
        /// <summary>For those who live on an island: where the trader always stands, and which way they look. Null for those on the road.</summary>
        internal (Vector2 At, float Yaw)? Post;
        /// <summary>For a trader on an island: how high the foot of their stall is, or null if they have none.</summary>
        internal float? Counter;
        /// <summary>The island they live on, or 0.</summary>
        public ushort Frame { get; internal init; }
        /// <summary>For those on an island: how they treat strangers, and what goes on there.</summary>
        public Cloudwall.Shared.World.Towns.IslandFolk Folk { get; internal init; }
        public Cloudwall.Shared.World.Towns.IslandEvent Event { get; internal init; }
        /// <summary>Villagers, who run when someone is attacked.</summary>
        internal readonly List<Creature> Villagers = [];
        /// <summary>Whether they walk from its end to its beginning.</summary>
        internal bool Back;
        internal float Along;
        /// <summary>Where they are on the road, or on their island as measured from its middle.</summary>
        public Vector2 At => Post?.At ?? Way.At(Along);
        public Creature? Trader { get; internal set; }
        internal readonly List<Creature> Guarding = [], Carrying = [];
        /// <summary>Those who are alive and not far from everyone.</summary>
        public IReadOnlyList<Creature> Guards => Guarding;
        public IReadOnlyList<Creature> Mules => Carrying;
        /// <summary>The first of them.</summary>
        public Creature? Guard
        {
            get => Guarding.Count > 0 ? Guarding[0] : null;
            internal set
            {
                Guarding.Clear();
                if (value != null)
                    Guarding.Add(value);
            }
        }
        public Creature? Mule => Carrying.Count > 0 ? Carrying[0] : null;
        /// <summary>Who they are, or null for those who live on an island.</summary>
        public Caravan? Caravan { get; internal set; }
        internal bool Appeared;
        /// <summary>The numbers of those who were killed.</summary>
        internal readonly HashSet<int> DeadGuards = [], DeadMules = [];
        /// <summary>They had a rest since someone of them was killed, so somebody new comes along once nobody sees it.</summary>
        internal bool Renewed;
        internal IEnumerable<Creature> Members => (Trader != null ? [Trader] : Array.Empty<Creature>()).Concat(Guarding).Concat(Carrying).Concat(Villagers);
        /// <summary>When another trader takes their place, or 0 while they are alive.</summary>
        public uint GoneUntil { get; internal set; }
        internal uint RestsUntil, BlockedSince, WalledAt, WaitsSince, RetryAt;
        internal bool Rested;
        /// <summary>Whether a guard is after someone.</summary>
        internal bool Fights => Guarding.Exists(g => g.Mood != Mood.Calm);
        internal Vector2 Threat;
        /// <summary>Until when they run from someone.</summary>
        public uint ScaredUntil { get; internal set; }

        /// <summary>What they have with them. The coins are on the trader and everything else on the pack animals, if there are any.</summary>
        public int Purse;
        public readonly List<(ItemKind Item, int Count)> Stock = [];
        /// <summary>Something found that they sell, which hardly any of them have. It is where the rest is.</summary>
        public ItemStack Rare;
        public readonly List<ItemKind> Wants = [];
        public readonly List<Job> Offers = [];
    }

    /// <summary>They become creatures once someone is this close, which is further away than anyone sees them.</summary>
    private const float Appears = 150f;
    /// <summary>How far ahead each stretch of their way leads, and when the next one begins. It must begin earlier, or they would stop in between.</summary>
    private const float StretchSeconds = 3f;
    private const uint StretchTicks = 75;
    /// <summary>How long they run after the last blow, wait in front of a wall before they turn around, and wait for one who fell behind.</summary>
    private const uint ScareTicks = 10 * SimConfig.TickRate, BlockTicks = 20 * SimConfig.TickRate, WaitTicks = 25 * SimConfig.TickRate;
    /// <summary>They don't rest where new players arrive, because nobody can be robbed there.</summary>
    private const float RestFromStart = 90f;

    private readonly List<Party> _parties = [];
    private RoadMap? _roads;
    private TradeRules? _trade;

    public IReadOnlyList<Party> Parties => _parties;
    /// <summary>Who comes along the road, by the region they set out from.</summary>
    public Func<Biome, uint> Setting { get; set; } = biome => Caravan.Any(biome, Random.Shared);
    /// <summary>They set out, or had a rest, so they have new things.</summary>
    public event Action<Party>? Stocked;

    /// <summary>Lets traders wander along the roads from now on.</summary>
    public void SendTraders(RoadMap roads, TradeRules trade)
    {
        (_roads, _trade) = (roads, trade);
        for (int i = 0; i < trade.Parties && roads.Ways.Count > 0; i++)
        {
            var party = new Party();
            _parties.Add(party);
            SetOut(party);
        }
    }

    private void SetOut(Party party)
    {
        // Long ways have more traders on them than short ones.
        float at = _random.NextSingle() * _roads!.Ways.Sum(w => w.Length);
        party.Way = _roads.Ways[^1];
        foreach (var way in _roads.Ways)
            if ((at -= way.Length) <= 0f)
            {
                party.Way = way;
                break;
            }
        (party.Along, party.Back) = (_random.NextSingle() * party.Way.Length, _random.Next(2) == 0);
        (party.GoneUntil, party.ScaredUntil, party.RestsUntil, party.BlockedSince, party.WaitsSince, party.Rested) = (0, 0, 0, 0, 0, false);
        ClearAway(party);
        Become(party, Setting(BiomeOf(party)));
    }

    private Biome BiomeOf(Party party) => map.Land.BiomeAt((int)MathF.Floor(party.At.X), (int)MathF.Floor(party.At.Y));

    /// <summary>Others take their place, with everything they have.</summary>
    private void Become(Party party, uint look)
    {
        (party.Caravan, party.Purse, party.Renewed) = (new Caravan(look), 0, false);
        party.DeadGuards.Clear();
        party.DeadMules.Clear();
        Stocked?.Invoke(party);
    }

    private void UpdateParties(uint tick, IReadOnlyList<Vector3> people)
    {
        for (int i = 0; i < _parties.Count; i++)
        {
            if ((tick + i) % ThinkEvery != 0)
                continue;
            var party = _parties[i];
            if (party.Post != null)
            {
                Dwell(party, tick, people);
                continue;
            }
            if (party.Appeared && !party.Members.Any(c => NearestTo(c.Trail.At(tick), people).Distance < Forget) && NearestTo(party.At, people).Distance > Forget)
            {
                foreach (var c in party.Members.ToList())
                    Remove(c, killed: false, tick);
                party.Appeared = false;
                // Whoever comes by later finds them on the road again, or in their camp.
                if (party.Shop != null || party.GoneUntil != 0)
                    ClearAway(party);
                else if (party.Camp is { } camp)
                {
                    party.Things.Clear();
                    (camp.Ready, camp.Does, camp.Next) = (true, null, 0);
                }
            }
            if (party.GoneUntil != 0)
            {
                if (party.Shop is { } left)
                    TakeIn(party, left);
                party.Shop = null;
                // Whoever is left of them stays around until nobody looks.
                foreach (var c in party.Members)
                    if (c.Mood == Mood.Calm)
                        if (tick < party.ScaredUntil && !party.Guarding.Contains(c))
                            RunScared(party, c, tick);
                        else
                            Wander(c, tick, c.Trail.At(tick));
                if (tick >= party.GoneUntil && !party.Appeared)
                {
                    SetOut(party);
                    // Nor do new ones appear before anyone's eyes.
                    for (int tries = 0; tries < 10 && NearestTo(party.At, people).Distance < Appears; tries++)
                        SetOut(party);
                }
                continue;
            }
            if (!party.Appeared && party.Renewed)
            {
                party.DeadGuards.Clear();
                party.DeadMules.Clear();
                party.Renewed = false;
            }
            if (_night && party.Camp == null && party.Shop == null && tick >= party.ScaredUntil && !party.Fights && (tick + i) / ThinkEvery % 6 == 0)
                Settle(party, tick, ready: !party.Appeared);
            else if (!_night && !party.Appeared)
                party.Camp = null;
            if (!party.Appeared && NearestTo(party.At, people).Distance < Appears && !IsBuilt(party))
                Appear(party, tick);
            bool goes = party.Shop == null && party.Camp == null && Advance(party, tick);
            if (!party.Appeared)
                continue;
            Recover(party, tick);
            if (party.Camp is { } night)
                Rest(party, night, tick);
            else
            {
                if (party.Shop is { } shop)
                    Tend(party, shop, tick);
                Lead(party, tick, goes);
            }
        }
    }

    /// <summary>Whether someone built where they are. As long as nobody sees them they just walk on.</summary>
    private bool IsBuilt(Party party) => Enumerable.Range(0, party.Caravan!.Guards).Select(i => PlaceOfGuard(party, i)).Concat(Enumerable.Range(0, party.Caravan.Mules).Select(PlaceOfMule)).Append((0f, 0f)).Select(p => Spot(party, p.Item1, p.Item2)).Any(at =>
        (int)MathF.Floor(at.X) is var x && (int)MathF.Floor(at.Y) is var z && (map.BuiltAbove?.Invoke(x, z) == true || map.BuiltOver?.Invoke(x, z) == true));

    /// <summary>How far ahead of the trader each guard walks, and how far to the side. The third and fourth come last.</summary>
    private static (float Ahead, float Aside) PlaceOfGuard(Party party, int number)
    {
        float last = -2.6f * party.Caravan!.Mules - 2f;
        return number switch { 0 => (3f, 0.8f), 1 => (3.8f, -1f), 2 => (last, 0.7f), _ => (last - 0.8f, -0.9f) };
    }

    private static (float Ahead, float Aside) PlaceOfMule(int number) => (-2.8f - 2.6f * number, -0.3f);

    private static (float Ahead, float Aside) PlaceOf(Party party, Creature c) =>
        c.Rules.Kind switch { CreatureKind.Guard => PlaceOfGuard(party, c.Number), CreatureKind.Mule => PlaceOfMule(c.Number), _ => (0f, 0f) };

    private void Appear(Party party, uint tick)
    {
        party.Appeared = true;
        var who = party.Caravan!;
        Creature Join(CreatureRules kind, (float, float) place, int number = 0)
        {
            var (ahead, aside) = place;
            var at = Spot(party, ahead, aside);
            float strength = 1f + (kind.Attack != null ? (rules.Danger?.Stronger ?? 0f) * DangerAt(at) : 0f);
            var before = Spot(party, ahead + 1f, aside);
            var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (0, 0), Leg.Standing(tick, at, Leg.FacingTo(at, before)), strength) { Party = party, Look = who.Seed, Number = (byte)number };
            return _all[c.Id] = c;
        }
        party.Trader = Join(_trade!.Trader, (0f, 0f));
        party.Trader.Until = tick;
        for (int i = 0; i < who.Guards; i++)
            if (!party.DeadGuards.Contains(i))
                party.Guarding.Add(Join(who.GuardRules(_trade.Guard, i), PlaceOfGuard(party, i), i));
        for (int i = 0; i < who.Mules; i++)
            if (!party.DeadMules.Contains(i))
                party.Carrying.Add(Join(_trade.Mule, PlaceOfMule(i), i));
        if (party.Camp is not { Ready: true } camp)
            return;
        // They have been there for a while.
        (camp.Does, camp.SitsUntil) = (null, tick);
        Pitch(party, camp);
        Kindle(party, camp);
        foreach (var c in party.Members)
            Go(c, Leg.Standing(tick, NightPlace(party, camp, c), Leg.FacingTo(NightPlace(party, camp, c), camp.At), c.Rules.Kind == CreatureKind.Mule || c == Watch(party, tick) ? Stance.Free : Stance.Sleeps));
    }

    /// <summary>A place on the road ahead of the trader or behind them, and to the side.</summary>
    private static Vector2 Spot(Party party, float ahead, float aside)
    {
        float sign = party.Back ? -1f : 1f, along = Math.Clamp(party.Along + ahead * sign, 0f, party.Way.Length);
        Vector2 at = party.Way.At(along), on = party.Way.At(MathF.Min(along + 1f, party.Way.Length)) - party.Way.At(MathF.Max(0f, along - 1f));
        return on.LengthSquared() < 1e-4f ? at : at + new Vector2(-on.Y, on.X) / on.Length() * aside;
    }

    /// <summary>Moves on along the road. Returns whether they do walk.</summary>
    private bool Advance(Party party, uint tick)
    {
        if (tick < party.RestsUntil || tick < party.ScaredUntil || party.Fights)
            return false;
        if (party.BlockedSince != 0)
        {
            if (tick - party.WalledAt > 5 * SimConfig.TickRate)
                party.BlockedSince = 0;
            else if (tick - party.BlockedSince > BlockTicks)
                (party.Back, party.BlockedSince, party.RetryAt) = (!party.Back, 0, 0);
            else if (tick < party.RetryAt)
                return false;
        }
        if (party.Appeared && Straggles(party, tick))
        {
            if (party.WaitsSince == 0)
                party.WaitsSince = tick;
            if (tick - party.WaitsSince < WaitTicks)
                return false;
        }
        else
            party.WaitsSince = 0;
        party.Along += _trade!.Trader.Walk * ThinkEvery * SimConfig.TickDelta * (party.Back ? -1f : 1f);
        int end = party.Back ? party.Way.From : party.Way.To;
        float left = party.Back ? party.Along : party.Way.Length - party.Along;
        if (!party.Rested && left < MathF.Min(end < _roads!.Starts ? RestFromStart : 2f, party.Way.Length / 2f))
        {
            party.Rested = party.Renewed = true;
            party.RestsUntil = tick + (uint)(_trade.HaltMinutes * 60f * SimConfig.TickRate);
            Stocked?.Invoke(party);
            return false;
        }
        if (left <= 0f)
        {
            var next = _roads!.Ways.Where(w => w != party.Way && (w.From == end || w.To == end)).ToList();
            if (next.Count > 0)
                party.Way = next[_random.Next(next.Count)];
            party.Back = party.Way.From != end;
            party.Along = party.Back ? party.Way.Length : 0f;
            party.Rested = false;
        }
        return true;
    }

    private bool Straggles(Party party, uint tick) => party.Members.Any(c => PlaceOf(party, c) is var (ahead, aside) && Vector2.Distance(c.Trail.At(tick), Spot(party, ahead, aside)) > 7f);

    private static void Recover(Party party, uint tick)
    {
        if (tick >= party.ScaredUntil && tick - party.ScaredUntil > HealTicks)
            foreach (var c in party.Members)
                if (c.Mood == Mood.Calm)
                    c.Health = c.Most;
    }

    private void Lead(Party party, uint tick, bool goes)
    {
        bool scared = tick < party.ScaredUntil;
        foreach (var c in party.Members)
        {
            if (c.Mood != Mood.Calm || tick < c.Busy || c == party.Trader && party.Shop != null && !scared)
                continue;
            if (scared && c.Rules.Kind != CreatureKind.Guard)
            {
                RunScared(party, c, tick);
                continue;
            }
            var here = c.Trail.At(tick);
            var latest = c.Trail.Latest;
            var (ahead, aside) = PlaceOf(party, c);
            var place = Spot(party, ahead + (goes ? _trade!.Trader.Walk * StretchSeconds : 0f), aside);
            float distance = Vector2.Distance(here, place);
            if (!goes && distance < 1.5f || distance < 0.3f)
            {
                float facing = latest.Facing;
                if (!latest.Over(tick) || latest.Stance != Stance.Free || MathF.Abs(MathF.IEEERemainder(facing - latest.Facing, MathF.Tau)) > 0.3f)
                    Go(c, Leg.Standing(tick, here, facing));
                c.Until = 0;
                continue;
            }
            if (tick < c.Until && !latest.Over(tick))
                continue;
            c.Until = tick + StretchTicks;
            // Someone who had to run finds the way back like any animal. On the road they go straight on, even through a ford.
            if (distance > 12f)
                Head(c, tick, here, MathF.Atan2(place.Y - here.Y, place.X - here.X), c.Rules.Flee * 0.6f, 8f);
            else if (IsWalled(here, place))
            {
                if (party.BlockedSince == 0)
                    party.BlockedSince = tick;
                (party.WalledAt, party.RetryAt) = (tick, tick + 2 * SimConfig.TickRate);
                if (!latest.Over(tick))
                    Go(c, Leg.Standing(tick, here, latest.Facing));
            }
            else
                Go(c, Leg.Between(tick, here, place, Math.Clamp(distance / StretchSeconds, 0.4f, c.Rules.Walk * 2f)));
        }
    }

    private bool IsWalled(Vector2 from, Vector2 to)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(from, to) / 1.5f));
        for (int i = 0; i < steps; i++)
            if (WallBetween(Vector2.Lerp(from, to, (float)i / steps), Vector2.Lerp(from, to, (i + 1f) / steps)))
                return true;
        return false;
    }

    private void RunScared(Party party, Creature c, uint tick)
    {
        if (tick < c.Until && !c.Trail.Latest.Over(tick))
            return;
        c.Until = tick + SimConfig.TickRate / 2;
        var here = c.Trail.At(tick);
        Flee(c, tick, here, here == party.Threat ? Vector2.UnitX : Vector2.Normalize(here - party.Threat));
    }

    /// <summary>Someone attacked one of them. The guards go after that person, and the others run.</summary>
    public void Alarm(Party party, in Person by, uint tick)
    {
        if (party.ScaredUntil <= tick)
            foreach (var c in party.Members)
                c.Until = 0;
        (party.ScaredUntil, party.Threat) = (tick + ScareTicks, by.Flat);
        foreach (var guard in party.Guarding.ToList())
            if (guard.Mood == Mood.Calm)
                Provoke(guard, by, heavy: false, tick);
    }

    /// <summary>For testing: some that nobody sees come along the nearest road, a little away from a place.</summary>
    /// <param name="look">Who they are, or someone with one guard and one pack animal if left out.</param>
    public Party? Fetch(Vector2 to, float away, uint tick, uint look = 0)
    {
        if (_parties.Find(p => p is { Appeared: false }) is not { } party)
            return null;
        float nearest = float.MaxValue;
        foreach (var way in _roads!.Ways)
            for (float along = 0f; along < way.Length; along += 4f)
                if (MathF.Abs(Vector2.Distance(way.At(along), to) - away) is var off && off < nearest)
                    (nearest, party.Way, party.Along) = (off, way, along);
        ClearAway(party);
        while (look == 0)
            if (Caravan.Any(BiomeOf(party), _random) is var any && new Caravan(any) is { Guards: 1, Mules: 1, Wealth: 1 })
                look = any;
        Become(party, look);
        (party.GoneUntil, party.ScaredUntil, party.RestsUntil, party.BlockedSince, party.Rested) = (0, 0, 0, 0, false);
        party.Back = Vector2.Distance(party.Way.At(MathF.Max(0f, party.Along - 10f)), to) < Vector2.Distance(party.Way.At(MathF.Min(party.Way.Length, party.Along + 10f)), to);
        Appear(party, tick);
        return party;
    }

    private void Lose(Party party, Creature c, bool killed, uint tick)
    {
        if (party.Villagers.Remove(c))
            return;
        if (party.Guarding.Remove(c))
        {
            if (killed)
                party.DeadGuards.Add(c.Number);
        }
        else if (party.Carrying.Remove(c))
        {
            if (killed)
                party.DeadMules.Add(c.Number);
        }
        else
        {
            party.Trader = null;
            if (killed)
                party.GoneUntil = tick + (uint)Math.Max(1f, _trade!.ReturnMinutes * 60f * SimConfig.TickRate);
        }
    }
}
