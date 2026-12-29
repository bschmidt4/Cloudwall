using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>More ways of animals: herds that never rest, or walk behind people, or play dead, and hunters that stalk, lie in wait, hate each other, have a leader, or take revenge.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>Where something frightened another animal, and until when it wants to know what.</summary>
        internal Vector2 Heard;
        internal uint HeardUntil;
        /// <summary>For one that fights other animals: when it bites again.</summary>
        internal uint BitesAt;
    }

    /// <summary>The strongest hunter of the island, if it has such a one, and until when all of them take revenge.</summary>
    private uint _leader, _avengesUntil;

    /// <summary>From how far away animals walk behind someone, hunters stalk them, and hear why others run.</summary>
    private const float Trails = 22f, Stalks = 1.8f, Listens = 45f;
    /// <summary>How near someone must be to one that plays dead, or lies in wait, and from how far away hunters go for each other.</summary>
    private const float Exposed = 1.4f, Jumps = 6f, Hates = 28f;
    /// <summary>How many times as strong a leader is.</summary>
    private const float LeaderStrength = 1.7f;
    private const uint RevengeTicks = 180 * SimConfig.TickRate;

    private bool Avenges(uint tick) => tick < _avengesUntil;
    /// <summary>Whether hunters leave people alone just now.</summary>
    private bool AtRest(uint tick) => _temper == Temper.Peaceful || _temper == Temper.Lunar && !_night || _temper == Temper.Vengeful && !Avenges(tick);
    /// <summary>Whether they never give up just now.</summary>
    private bool Tireless(uint tick) => _temper == Temper.Relentless || _temper == Temper.Lunar && _night || Avenges(tick);
    private uint _now;

    /// <summary>Whether there was a leader, who is dead.</summary>
    private bool Leaderless => _leader != 0 && !_all.ContainsKey(_leader);

    /// <summary>Lets the strongest kind among the hunters have a leader.</summary>
    private void Crown(uint tick)
    {
        if (_temper != Temper.Led || _all.Values.Where(c => c.Rules.Attack != null && c is { Penned: 0f, Party: null, Band: null }).MaxBy(c => c.Rules.Health) is not { } best)
            return;
        var at = best.Trail.At(tick);
        var (rules, tile) = (best.Rules, best.Tile.X);
        Remove(best, killed: false, tick);
        _leader = Add(rules, at, tick, site: tile, times: LeaderStrength).Id;
    }

    /// <summary>All harmless animals go around the island together. False if that isn't their way.</summary>
    private bool Migrate(Creature c, uint tick, Vector2 here)
    {
        if (_temper != Temper.Migrating || c.Rules.Attack != null)
            return false;
        float ring = island!.Radius * 0.42f, pace = 1.1f;
        var middle = Toward(tick * SimConfig.TickDelta * pace / ring % MathF.Tau) * ring;
        var place = middle + Toward(c.Id * 2.4f) * (1.5f + c.Id % 6);
        float distance = Vector2.Distance(here, place);
        if (distance < 2.5f || !c.Trail.Latest.Over(tick) && tick < c.Until)
            return true;
        c.Until = tick + 60;
        c.Home = here;
        Head(c, tick, here, AngleFrom(here, place), MathF.Min(distance > 12f ? c.Rules.Flee * 0.6f : pace * 1.6f, c.Rules.Flee), MathF.Min(distance, 8f));
        return true;
    }

    /// <summary>Walks behind someone, in a line with the others. False if there is nobody, or it was hurt.</summary>
    private bool TagAlong(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (_temper != Temper.Trailing || c.HurtAt != 0 || c.RunsSince != 0 || Nearest(people, here, Trails) is not { } who)
            return false;
        int before = 0;
        foreach (var other in _all.Values)
            if (other.Id < c.Id && other is { Penned: 0f, HurtAt: 0, Rules.Attack: null, Party: null } && Vector2.Distance(other.Trail.At(tick), who.Flat) < Trails)
                before++;
        float stop = 2.4f + before * 1.3f, distance = Vector2.Distance(here, who.Flat);
        c.Home = here;
        if (distance < stop + 1f)
            Eye(c, tick, here, who.Flat, slack: 0.6f);
        else if (c.Trail.Latest.Over(tick) || tick - c.Trail.Latest.Start > 20)
            Head(c, tick, here, AngleFrom(here, who.Flat), Math.Clamp(who.Pace, c.Rules.Walk * 1.5f, c.Rules.Flee), MathF.Min(distance - stop, 6f));
        return true;
    }

    /// <summary>Drops to the ground until the danger is over. False if someone is so close that only running helps.</summary>
    private bool Feign(Creature c, uint tick, Vector2 here, float distance)
    {
        if (_temper != Temper.Feigning || c.Rules.Attack != null || c.RunsSince != 0 || distance < Exposed || c.HurtAt != 0 && tick - c.HurtAt < 20 * SimConfig.TickRate)
            return false;
        if (c.Trail.Latest.Stance != Stance.Sleeps)
            Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Sleeps));
        c.Until = tick + 90;
        return true;
    }

    /// <summary>Something harmless runs from someone, and the hunters around it hear that.</summary>
    private void CallOut(Creature c, uint tick, Vector2 here)
    {
        if (_temper != Temper.Alarming)
            return;
        foreach (var other in _all.Values)
            if (other.Rules.Attack != null && other is { Mood: Mood.Calm, Penned: 0f, Party: null, Band: null } && Vector2.Distance(other.Trail.At(tick), here) < Listens)
                (other.Heard, other.HeardUntil) = (here, tick + 20 * SimConfig.TickRate);
    }

    /// <summary>What a hunter does on islands where it has a way of its own, while it hunts nobody. False if it is like any other.</summary>
    private bool Prowls(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people, float notice)
    {
        if (c.Cave != 0 || c.Cursed || c.Band != null || c.Penned > 0f)
            return false;
        switch (_temper)
        {
            case Temper.Vengeful when Avenges(tick):
                if (tick < c.NextStrike || Nearest(people, here, 150f) is not { Safe: false, Glides: false } killer)
                    return false;
                if (Vector2.Distance(here, killer.Flat) < 30f)
                    Rouse(c, killer, tick, here);
                else
                {
                    c.Home = here;
                    if (c.Trail.Latest.Over(tick) || tick - c.Trail.Latest.Start > 40)
                        Head(c, tick, here, AngleFrom(here, killer.Flat), c.Rules.Flee * 0.8f, 8f);
                }
                return true;
            case Temper.Stalking when tick >= c.NextStrike && Nearest(people, here, notice * Stalks) is { Safe: false, Glides: false } prey:
                float distance = Vector2.Distance(here, prey.Flat);
                if (prey.Watches(here))
                {
                    if (distance < Exposed * 1.5f)
                        Rouse(c, prey, tick, here);
                    else
                        Eye(c, tick, here, prey.Flat, Stance.Warns);
                }
                else if (distance < 5f)
                    Rouse(c, prey, tick, here);
                else if (c.Trail.Latest.Over(tick) || c.Trail.Latest.Stance == Stance.Warns || tick - c.Trail.Latest.Start > 30)
                    Head(c, tick, here, AngleFrom(here, prey.Flat), MathF.Max(c.Rules.Walk * 1.6f, prey.Pace * 0.9f), MathF.Min(distance - 4f, 6f));
                return true;
            case Temper.Ambushing:
                if (tick >= c.NextStrike && Notices(c, here, people, MathF.Min(notice, Jumps)) is { } careless)
                    Rouse(c, careless, tick, here);
                else if (Vector2.Distance(here, c.Home) > 3f)
                {
                    if (c.Trail.Latest.Over(tick))
                        Head(c, tick, here, AngleFrom(here, c.Home), c.Rules.Walk * 1.5f, MathF.Min(8f, Vector2.Distance(here, c.Home)));
                }
                else if (c.Trail.Latest.Over(tick) && c.Trail.Latest.Stance != Stance.Lurks)
                    Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Lurks));
                return true;
            case Temper.Feuding: return Feud(c, tick, here);
            case Temper.Alarming when tick < c.HeardUntil:
                if (Vector2.Distance(here, c.Heard) < 4f)
                    c.HeardUntil = 0;
                else if (c.Trail.Latest.Over(tick) || tick - c.Trail.Latest.Start > 45)
                {
                    c.Home = here;
                    Head(c, tick, here, AngleFrom(here, c.Heard), c.Rules.Flee * 0.7f, MathF.Min(8f, Vector2.Distance(here, c.Heard)));
                }
                return false;
            default: return false;
        }
    }

    /// <summary>Goes for the nearest hunter that isn't of its own pack, until one of them has enough. False if there is none.</summary>
    private bool Feud(Creature c, uint tick, Vector2 here)
    {
        if (tick < c.HungryAt)
            return false;
        Creature? rival = null;
        float nearest = Hates;
        foreach (var o in _all.Values)
            if (o != c && o.Rules.Attack != null && o is { Band: null, Party: null, Penned: 0f, Cave: 0, Mood: Mood.Calm } && (o.Rules != c.Rules || o.Tile != c.Tile) && tick >= o.HungryAt && Vector2.Distance(o.Trail.At(tick), here) is var away && away < nearest)
                (rival, nearest) = (o, away);
        if (rival == null)
            return false;
        var there = rival.Trail.At(tick);
        if (nearest > 1.7f)
        {
            Follow(c, tick, here, there, 1.3f, c.Rules.Flee * 0.75f, Stance.Free);
            return true;
        }
        if (tick < c.BitesAt)
        {
            if (tick >= c.BitesAt - 20)
                Eye(c, tick, here, there);
            return true;
        }
        c.BitesAt = tick + 35 + (uint)_random.Next(20);
        Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, there), Stance.Strikes));
        rival.Health = Math.Max(1, rival.Health - Math.Max(1, c.Rules.Attack!.Damage));
        rival.CalmSince = tick;
        Bitten?.Invoke(rival);
        if (rival.Health > rival.Most * 0.4f)
            return true;
        // It has lost, and keeps away for a while. Neither wants to die.
        (rival.HungryAt, c.HungryAt) = (tick + 60 * SimConfig.TickRate, tick + 15 * SimConfig.TickRate);
        RunFrom(rival, tick, here);
        return true;
    }

    /// <summary>One animal was hurt by another.</summary>
    internal event Action<Creature>? Bitten;
}
