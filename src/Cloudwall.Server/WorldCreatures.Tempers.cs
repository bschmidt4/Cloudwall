using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>How the animals of one island differ from those of another, see <see cref="Temper"/>, and what those in pens do.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>For one behind a fence: how far around its home it goes, or 0.</summary>
        public float Penned { get; internal init; }
        /// <summary>Until when it runs with all others, and where to.</summary>
        internal uint StampedesUntil;
        internal Vector2 Stampedes;
        /// <summary>The animal that a hunter is after, and when it is hungry again.</summary>
        internal uint Quarry, HungryAt;
        /// <summary>When people last hurt it, or 0.</summary>
        internal uint HurtAt;
    }

    private readonly Temper _temper = island?.Temper ?? Temper.Usual;

    /// <summary>How far away animals look at someone they aren't afraid of, and how near they come.</summary>
    private const float Marvels = 18f, Sniffs = 2.6f;
    /// <summary>How far a fright spreads from one animal to the next, and how long all of them run.</summary>
    private const float Spreads = 26f;
    private const uint StampedeTicks = 7 * SimConfig.TickRate;
    /// <summary>From how far away a hunter smells a harmless animal, how near it must be to bring it down, and how long that lasts.</summary>
    private const float Smells = 32f, Bites = 1.4f;
    private const uint FedTicks = 90 * SimConfig.TickRate, EatTicks = 12 * SimConfig.TickRate;
    /// <summary>How near someone must come to a hunter that sleeps.</summary>
    private const float Stirred = 3f, Touched = 0.8f;
    /// <summary>The least room a pen has for something large, and for a hunter.</summary>
    private const float LargePen = 1.5f, HunterPen = 3f;

    /// <summary>Animals where people keep them.</summary>
    private void FillPens(Town town, uint tick)
    {
        var harmless = Kinds.Where(k => k.Attack == null).ToList();
        var small = harmless.Where(k => k.Kind is CreatureKind.Rabbit or CreatureKind.Fowl).ToList();
        var large = harmless.Where(k => k.Tame != null).ToList();
        // One that needs its pack is nothing but afraid without it.
        var hunters = Kinds.Where(k => k.Attack is { InCaves: 0, PackLeast: <= 1 }).ToList();
        int number = 0;
        foreach (var (at, reach) in town.Pens)
        {
            // Those who keep animals to be looked at have every other pen for something with teeth.
            var from = reach < LargePen ? small : town.Theme == IslandTheme.Menagerie && reach >= HunterPen && number++ % 2 == 0 && hunters.Count > 0 ? hunters : large.Count > 0 ? large : harmless;
            if (from.Count == 0)
                continue;
            var kind = from[_random.Next(from.Count)];
            for (int left = reach < LargePen || kind.Attack != null ? 1 : reach < 5f ? 2 : 3, tries = 40; left > 0 && tries > 0; tries--)
                if (at + Around(0f, reach) is var spot && !float.IsNaN(_on!.GroundAt(spot.X, spot.Y)))
                {
                    var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (400 + number, 0), Leg.Standing(tick, spot, _random.NextSingle() * MathF.Tau), 1f) { Frame = frame, Penned = reach, Home = at };
                    c.Until = tick + (uint)_random.Next(30, 200);
                    _all[c.Id] = c;
                    left--;
                }
        }
    }

    /// <summary>One in a pen keeps to the far side of it when someone comes, and walks about otherwise.</summary>
    private void Amble(Creature c, uint tick, Vector2 here, Vector2? threat)
    {
        if (tick < c.Until && (threat == null || !c.Trail.Latest.Over(tick)))
            return;
        c.Until = tick + (uint)_random.Next(60, 260);
        // There is only room to turn around in a cage.
        if (c.Penned < 1f)
        {
            Go(c, Leg.Standing(tick, here, threat is { } who ? Leg.FacingTo(here, who) : _random.NextSingle() * MathF.Tau));
            return;
        }
        var goal = c.Home + (threat is { } from && Vector2.Distance(from, c.Home) > 0.1f ? Vector2.Normalize(c.Home - from) * c.Penned * 0.8f + Around(0f, c.Penned * 0.2f) : Around(0f, c.Penned));
        // In a straight line, as any way around something could lead out through the gate
        if (Vector2.Distance(goal, here) is > 0.7f and var far && (goal - here) / far is var way && Clear(c, here, way, far) is > 0.4f and var clear)
            Go(c, Leg.Between(tick, here, here + way * clear, threat != null ? c.Rules.Walk * 2.5f : c.Rules.Walk));
    }

    /// <summary>What a hunter behind a fence does. Only whoever climbs in to it has to fear anything. Returns false while it goes for someone.</summary>
    private bool Caged(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        Person? inside = null;
        foreach (var p in people)
            if (p is { Safe: false, Glides: false } && Vector2.Distance(p.Flat, c.Home) < c.Penned + 0.6f)
                inside = p;
        if (inside is { } prey)
        {
            if (c.Mood is Mood.Calm or Mood.Warning)
            {
                c.Prey = prey.Id;
                Rouse(c, prey, tick, here);
            }
            return false;
        }
        if (c.Mood != Mood.Calm)
            CalmDown(c, tick, here);
        c.Leaves = false;
        if (Nearest(people, here, c.Rules.Alarm * 0.8f) is { } watcher && tick >= c.NextStrike)
        {
            // It shows its teeth to them for a moment, and then has enough of it.
            (c.NextStrike, c.Until) = (tick + (uint)_random.Next(200, 500), tick + WarnTicks);
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, watcher.Flat), Stance.Warns));
        }
        else if (tick >= c.Until)
            Amble(c, tick, here, null);
        return true;
    }

    /// <summary>A harmless animal that has never seen people comes and has a look. False if it is like any other.</summary>
    private bool Marvel(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (_temper != Temper.Bold || c.HurtAt != 0 || c.RunsSince != 0 || Nearest(people, here, Marvels) is not { } who)
            return false;
        float distance = Vector2.Distance(here, who.Flat);
        // Not everyone is that brave at the same time.
        if (distance < Sniffs + 0.5f || (tick / 300 + c.Id) % 3 == 0)
            Eye(c, tick, here, who.Flat, slack: 0.5f);
        else if (c.Trail.Latest.Over(tick))
            Head(c, tick, here, AngleFrom(here, who.Flat), c.Rules.Walk * 1.4f, MathF.Min(distance - Sniffs, 4f));
        return true;
    }

    /// <summary>All harmless animals around one run off with it, the same way, and so do those around them.</summary>
    private void Spook(Creature c, uint tick, Vector2 here, Vector2 away)
    {
        (c.StampedesUntil, c.Stampedes, c.Until, c.RunsSince) = (tick + StampedeTicks, away, 0, c.RunsSince != 0 ? c.RunsSince : tick);
        foreach (var other in _all.Values)
            if (other.Rules.Attack == null && other is { Party: null, Penned: 0f } && tick >= other.StampedesUntil && Vector2.Distance(other.Trail.At(tick), here) < Spreads)
                Spook(other, tick, other.Trail.At(tick), away);
    }

    /// <summary>Runs with the others. False if nothing frightened them.</summary>
    private bool Stampede(Creature c, uint tick, Vector2 here)
    {
        if (tick >= c.StampedesUntil)
            return false;
        if (tick >= c.Until)
        {
            c.Until = tick + SimConfig.TickRate / 2;
            Head(c, tick, here, MathF.Atan2(c.Stampedes.Y, c.Stampedes.X) + (_random.NextSingle() - 0.5f) * 0.3f, c.Rules.Flee * 0.9f, c.Rules.Flee * 0.9f);
        }
        return true;
    }

    /// <summary>The hunter nearest to an animal that is after one of them just now.</summary>
    private (Vector2 Where, float Distance) Hunted(Creature c, uint tick, Vector2 here)
    {
        (Vector2 Where, float Distance) best = (default, float.MaxValue);
        if (_temper == Temper.Preying)
            foreach (var other in _all.Values)
                if (other.Quarry != 0 && other.Trail.At(tick) is var at && Vector2.Distance(at, here) is var distance && distance < best.Distance)
                    best = (at, distance);
        return best;
    }

    /// <summary>Goes after the harmless animals of the island. False if it isn't hungry, or there are none.</summary>
    private bool Preys(Creature c, uint tick, Vector2 here)
    {
        if (_temper != Temper.Preying || tick < c.HungryAt || c.Rules.Attack == null)
        {
            c.Quarry = 0;
            return false;
        }
        if (c.Quarry == 0 || !_all.TryGetValue(c.Quarry, out var quarry) || Vector2.Distance(quarry.Trail.At(tick), here) > Smells * 1.5f)
        {
            quarry = _all.Values.Where(o => o.Rules.Attack == null && o is { Party: null, Penned: 0f } && Vector2.Distance(o.Trail.At(tick), here) < Smells).MinBy(o => Vector2.Distance(o.Trail.At(tick), here));
            c.Quarry = quarry?.Id ?? 0;
            // It tries for a while, and then rests.
            c.Reached = tick;
        }
        if (quarry == null || tick - c.Reached > 25 * SimConfig.TickRate)
        {
            (c.Quarry, c.HungryAt) = (0, tick + 20 * SimConfig.TickRate);
            return false;
        }
        var there = quarry.Trail.At(tick);
        if (Vector2.Distance(here, there) > Bites)
        {
            Follow(c, tick, here, there, 0.4f, MathF.Max(c.Rules.Flee, quarry.Rules.Flee * 0.75f), Stance.Free);
            return true;
        }
        (c.Quarry, c.HungryAt, c.Until, c.Busy, c.Home) = (0, tick + FedTicks + (uint)_random.Next((int)FedTicks), tick + EatTicks, tick + EatTicks, here);
        Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, there), Stance.Rests));
        Remove(quarry, killed: true, tick);
        return true;
    }

    /// <summary>A hunter that comes out at night lies there by day. False as long as it is awake.</summary>
    private bool SleepsByDay(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people, bool night)
    {
        if (_temper != Temper.Nocturnal || c.Cursed)
            return false;
        if (night || tick < c.NextStrike || Nearest(people, here, Stirred) is { } near && (!near.Sneaks || Vector2.Distance(near.Flat, here) < Touched))
        {
            c.Asleep = false;
            return false;
        }
        c.Asleep = true;
        if (c.Trail.Latest.Stance != Stance.Sleeps)
            Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Sleeps));
        return true;
    }
}
