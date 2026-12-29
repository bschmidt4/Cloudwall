using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// How hostile people fight. They spread around someone and keep their eyes on them while they move, take turns, and react to what the other does. Hurt
/// ones hang back, and some lose heart when their chief falls. Every blow can still be seen coming.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>What someone does that others in a fight react to.</summary>
    [Flags]
    public enum Act : byte
    {
        None = 0, Guards = 1,
        /// <summary>Raises a weapon.</summary>
        Winds = 2,
        /// <summary>Has a bow or gun ready.</summary>
        Aims = 4,
        /// <summary>Lies on the ground.</summary>
        Lies = 8,
    }

    public sealed partial class Creature
    {
        /// <summary>When it may react to someone again.</summary>
        internal uint NextReact;
        /// <summary>How many more blows follow the present one, and whether the present one is only meant to draw a guard.</summary>
        internal int Combo;
        internal bool Feints;
        /// <summary>Whether it lost heart once. That happens to nobody twice.</summary>
        internal bool Panicked;
        /// <summary>Which way around it goes, 1 or -1, and until when it stands and waits.</summary>
        internal int Way = (id & 1) == 0 ? 1 : -1;
        internal uint Waits;
    }

    public sealed partial class Band
    {
        /// <summary>Where they last saw each of those they are after, and when.</summary>
        internal readonly Dictionary<uint, (Vector2 At, uint Tick)> Seen = [];
        /// <summary>How many there were at first.</summary>
        internal int Full => Crew.Count;
        /// <summary>For a crew: whom nobody aboard could get at, and until when they leave them alone.</summary>
        internal readonly Dictionary<uint, uint> Shuns = [];
        /// <summary>Whether they leave someone on their own ship alone for now.</summary>
        public bool IsShunned(uint id, uint tick) => tick < Shuns.GetValueOrDefault(id);
    }

    private const float Hurt3 = 0.3f, StepBack = 2.2f;
    /// <summary>After not seeing someone for this long they look where they last saw them, and give up after the other.</summary>
    private const uint OutOfSight = 45, Searches = 10 * SimConfig.TickRate;
    /// <summary>Slower than running, so that everyone sees them step around.</summary>
    private const float Sidles = 2.9f;

    private static Vector2 Toward(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));
    private static float AngleFrom(Vector2 middle, Vector2 at) => MathF.Atan2(at.Y - middle.Y, at.X - middle.X);
    private static float Between(float from, float to) => MathF.IEEERemainder(to - from, MathF.Tau);
    private static bool Shoots(Creature c) => c.Rules.Attack!.Range > 0f;

    /// <summary>Goes somewhere and keeps looking at someone.</summary>
    /// <returns>Whether there is a way.</returns>
    private bool Sidle(Creature c, uint tick, Vector2 here, Vector2 to, float speed, Vector2 eyes, Stance stance = Stance.Free)
    {
        float length = Vector2.Distance(here, to);
        if (length < 0.3f)
            return false;
        float clear = Clear(c, here, (to - here) / length, length);
        if (clear < 0.4f)
            return false;
        Vector2 free = here + (to - here) / length * clear;
        var leg = Leg.Between(tick, here, free, speed, stance);
        if (EndsBehindWall(c, here, free, leg.To, _ends))
            return false;
        Go(c, leg with { Facing = Leg.FacingTo((here + leg.To) / 2f, eyes) });
        return true;
    }

    private void Eye(Creature c, uint tick, Vector2 here, Vector2 at, Stance stance = Stance.Free, float slack = 0.25f)
    {
        var latest = c.Trail.Latest;
        if (!latest.Over(tick) || latest.Stance != stance || MathF.Abs(Between(latest.Facing, Leg.FacingTo(here, at))) > slack)
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, at), stance));
    }

    /// <summary>They stand around someone, and one after another goes in for a blow.</summary>
    private void Brawl(Creature c, uint tick, Vector2 here, in Person prey, float distance, bool level)
    {
        var band = c.Band!;
        float reach = c.Reach;
        bool chief = c.Rules.Kind == CreatureKind.Chief, hurt = !chief && c.Health < c.Most * Hurt3 && band.Members.Count > 1;
        // The next blow of several, for as long as the other is still there.
        if (c.Combo > 0)
        {
            c.Combo--;
            if (level && distance < reach * 0.95f && !WallBetween(here, prey.Flat, c))
            {
                Ready(c, tick, here, prey, quick: true);
                return;
            }
            c.Combo = 0;
        }
        if (React(c, tick, here, prey, distance))
            return;
        if (c.ClosesSince != 0 && tick - c.ClosesSince > CloseTicks)
            (c.ClosesSince, c.NextStrike) = (0, tick + (uint)_random.Next(20, 60));
        if (c.ClosesSince == 0 && tick >= c.NextStrike)
        {
            int busy = 0;
            bool unseen = false;
            foreach (var other in band.Members)
                if (other != c && other.Prey == c.Prey && !Shoots(other) && other.Mood == Mood.Hunting)
                {
                    busy += other.ClosesSince != 0 || other.StrikeAt != 0 || other.Combo > 0 ? 1 : 0;
                    unseen |= tick >= other.NextStrike && !prey.Watches(other.Trail.At(tick));
                }
            if (busy < (band.Members.Count > ManyFighters ? 2 : 1) + (prey.Does.HasFlag(Act.Lies) ? 1 : 0))
                // Whoever is in front leaves it to one behind them now and then, and a hurt one leaves it to anyone.
                if (hurt && _random.Next(3) != 0 || unseen && prey.Watches(here) && _random.Next(2) == 0)
                    c.NextStrike = tick + (uint)_random.Next(15, 40);
                else
                    c.ClosesSince = tick;
        }
        if (c.ClosesSince != 0)
        {
            if (level && distance < reach * 0.85f && !WallBetween(here, prey.Flat, c))
            {
                c.Combo = chief ? _random.Next(3) : _random.Next(5) == 0 ? 1 : 0;
                c.Feints = prey.Does.HasFlag(Act.Guards) && _random.Next(5) < 2;
                Ready(c, tick, here, prey);
            }
            else
                Follow(c, tick, here, prey.Flat, reach * 0.6f, c.Rules.Flee, Stance.Free);
            return;
        }

        // Its place around them: as far from its mates as there is room, and some behind their back.
        float ring = BrawlRing + c.Id % 3 * 0.45f + (hurt ? 2.6f : 0f), angle = AngleFrom(prey.Flat, here), shift = 0f;
        int fighters = 1, rank = 0;
        float nearest = MathF.PI;
        foreach (var other in band.Members)
        {
            if (other == c || other.Prey != c.Prey || Shoots(other))
                continue;
            fighters++;
            rank += other.Id < c.Id ? 1 : 0;
            float away = Between(AngleFrom(prey.Flat, other.Trail.At(tick)), angle);
            if (MathF.Abs(away) < MathF.Abs(nearest))
                nearest = away;
        }
        float room = MathF.Min(1.9f, MathF.Tau / fighters * 0.8f);
        if (fighters > 1 && MathF.Abs(nearest) < room)
            shift = (nearest == 0f ? c.Way : MathF.Sign(nearest)) * (room - MathF.Abs(nearest)) * 0.6f;
        else if ((rank & 1) == 1 && prey.Facing is { } facing)
        {
            // Facing is a yaw, where 0 looks along -Z.
            (float sin, float cos) = MathF.SinCos(facing);
            float behind = Between(AngleFrom(default, new Vector2(sin, cos)), angle);
            if (MathF.Abs(behind) > 1f)
                shift = -MathF.Sign(behind) * 0.7f;
        }
        if (distance > ring + 2.5f)
        {
            // Nobody runs straight at someone who aims at them.
            float weaves = prey.Does.HasFlag(Act.Aims) && prey.Watches(here) && distance > 6f ? ((tick / 20 + c.Id) & 1) == 0 ? 0.55f : -0.55f : 0f;
            var place = prey.Flat + Toward(angle + shift + weaves) * ring;
            Follow(c, tick, here, place, 0.5f, c.Rules.Flee, Stance.Free);
            return;
        }
        if (distance < ring - 1.2f && c.Trail.Latest.Over(tick) && Sidle(c, tick, here, prey.Flat + Toward(angle + shift * 0.5f) * ring, Sidles, prey.Flat))
            return;
        if (!c.Trail.Latest.Over(tick))
            return;
        if (tick < c.Waits)
        {
            Eye(c, tick, here, prey.Flat);
            return;
        }
        if (MathF.Abs(shift) < 0.15f)
        {
            // Now and then it stops, or turns around, so that nobody knows which way it goes next.
            if (_random.Next(3) == 0)
            {
                c.Waits = tick + (uint)_random.Next(8, 30);
                Eye(c, tick, here, prey.Flat);
                return;
            }
            if (_random.Next(4) == 0)
                c.Way = -c.Way;
            shift = c.Way * (0.3f + 0.3f * _random.NextSingle());
        }
        if (!Sidle(c, tick, here, prey.Flat + Toward(angle + Math.Clamp(shift, -0.8f, 0.8f)) * ring, Sidles, prey.Flat))
        {
            c.Way = -c.Way;
            Eye(c, tick, here, prey.Flat);
        }
    }

    /// <summary>Steps back from a raised weapon, or holds up a shield. Not always, and nobody who is about to strike.</summary>
    private bool React(Creature c, uint tick, Vector2 here, in Person prey, float distance)
    {
        if (!prey.Does.HasFlag(Act.Winds) || prey.Does.HasFlag(Act.Aims) || tick < c.NextReact || distance > 4.2f || !prey.Watches(here))
            return false;
        c.NextReact = tick + (uint)_random.Next(45, 110);
        if (c.Rules.Kind == CreatureKind.Chief)
        {
            if (_random.Next(2) == 0)
                return false;
            c.Busy = tick + 24;
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat), Stance.Guards));
            return true;
        }
        if (_random.Next(5) < 3 || here == prey.Flat || !Sidle(c, tick, here, here + Toward(AngleFrom(prey.Flat, here) + (_random.NextSingle() - 0.5f)) * StepBack, c.Rules.Flee * 0.8f, prey.Flat))
            return false;
        (c.ClosesSince, c.Busy) = (0, tick + (uint)c.Trail.Latest.Ticks);
        return true;
    }

    /// <summary>One with a bow keeps away from people, looks for another place after a shot, and never shoots through a mate.</summary>
    private void Snipe(Creature c, uint tick, Vector2 here, in Person prey, float distance)
    {
        bool sees = SeesPerson(c, here, prey);
        if (!sees || distance > c.Rules.Attack!.Range * 0.85f)
        {
            // From a deck they can't get any closer to someone on another ship.
            if (prey.Elsewhere)
                ToTheRail(c, tick, here, prey, sees);
            else
                Follow(c, tick, here, prey.Flat, sees ? c.Rules.Attack!.Range * 0.7f : 2f, c.Rules.Flee, Stance.Free);
            return;
        }
        if (tick >= c.NextStrike && MateInTheWay(c, tick, here, prey, distance))
        {
            if (c.Trail.Latest.Over(tick) && !Sidle(c, tick, here, here + Across(here, prey.Flat) * c.Way * 2f, Sidles, prey.Flat))
                c.Way = -c.Way;
            return;
        }
        if (tick >= c.NextStrike)
        {
            c.Waits = 0;
            Ready(c, tick, here, prey);
            return;
        }
        if (!c.Trail.Latest.Over(tick))
            return;
        if (distance < TooCloseToShoot && here != prey.Flat)
            Head(c, tick, here, AngleFrom(prey.Flat, here), c.Rules.Flee * 0.75f, 5f);
        else if (c.Waits == 0 && c.Band?.Kind != BandKind.Ambush)
        {
            // Once after each shot
            c.Waits = 1;
            c.Way = _random.Next(3) == 0 ? -c.Way : c.Way;
            var aside = Across(here, prey.Flat) * c.Way * (1f + 2f * _random.NextSingle()) + (distance < TooCloseToShoot * 2f && here != prey.Flat ? Vector2.Normalize(here - prey.Flat) * 1.5f : default);
            if (_random.Next(4) == 0 || !Sidle(c, tick, here, here + aside, Sidles, prey.Flat))
                Eye(c, tick, here, prey.Flat);
        }
        else
            Eye(c, tick, here, prey.Flat, slack: 0.3f);
    }

    private static Vector2 Across(Vector2 here, Vector2 there) => Vector2.Normalize(there - here) is var to && float.IsFinite(to.X) ? new Vector2(-to.Y, to.X) : Vector2.UnitX;

    /// <summary>Whether one of their own stands in the line of a shot.</summary>
    private static bool MateInTheWay(Creature c, uint tick, Vector2 here, in Person prey, float distance)
    {
        if (distance < 0.5f)
            return false;
        Vector2 way = (prey.Flat - here) / distance;
        foreach (var other in c.Band?.Members ?? c.Party!.Guards)
        {
            Vector2 to = other.Trail.At(tick) - here;
            float along = Vector2.Dot(to, way);
            // Beside whoever they fight there is always someone, so only those further from them count.
            if (other != c && along > 0.5f && along < distance - 2.5f && MathF.Abs(to.X * way.Y - to.Y * way.X) < 0.55f)
                return true;
        }
        return false;
    }

    /// <summary>What they know about where someone is. Whoever sees them tells the others.</summary>
    /// <returns>Whether it did something else than fight, as it doesn't know where they are.</returns>
    private bool LostThem(Creature c, uint tick, Vector2 here, in Person prey)
    {
        var seen = c.Band!.Seen;
        if (!seen.TryGetValue(prey.Id, out var last) || Vector2.Distance(here, prey.Flat) < 3f || SeesPerson(c, here, prey))
            seen[prey.Id] = last = (prey.Flat, tick);
        uint since = tick - last.Tick;
        if (since < OutOfSight)
            return false;
        if (since > Searches)
        {
            CalmDown(c, tick, here);
            return true;
        }
        // Once someone sees them again, it has as much patience as at first.
        c.Reached = tick;
        if (!c.Trail.Latest.Over(tick))
            return true;
        c.ClosesSince = 0;
        if (Vector2.Distance(here, last.At) > 3f + c.Id % 3)
            Follow(c, tick, here, last.At, 1.5f, c.Rules.Flee * 0.8f, Stance.Free);
        else if (tick >= c.Waits)
        {
            // It looks around, each in another direction.
            c.Waits = tick + (uint)_random.Next(20, 50);
            if (_random.Next(2) == 0)
                Go(c, Leg.Standing(tick, here, _random.NextSingle() * MathF.Tau));
            else
                Head(c, tick, here, c.Id * 2.4f + _random.NextSingle() * 1.5f, c.Rules.Walk * 1.4f, 3f + 3f * _random.NextSingle());
        }
        return true;
    }

    /// <summary>One of them fell. If that was their chief, or there are few left, some of the others run for a moment.</summary>
    private void Falter(Band band, Creature fallen, uint tick)
    {
        if (band.Cowards)
        {
            Scare(band, fallen, tick);
            return;
        }
        bool chief = fallen.Rules.Kind == CreatureKind.Chief;
        if (band.Kind is BandKind.Beast or BandKind.Order or BandKind.Gunners || band.Full < 3 || !chief && band.Members.Count * 2 > band.Full)
            return;
        foreach (var c in band.Members.ToList())
        {
            if (c.Panicked || c.Mood != Mood.Hunting || c.Rules.Kind == CreatureKind.Chief || !band.Seen.TryGetValue(c.Prey, out var threat) || _random.NextSingle() > (chief ? 0.6f : 0.35f))
                continue;
            c.Panicked = true;
            uint prey = c.Prey;
            RunFrom(c, tick, threat.At);
            c.Prey = prey;
            c.Until = tick + (uint)_random.Next(60, 120);
        }
    }

    /// <summary>One that ran comes back, if there is still someone to fight.</summary>
    private bool Rallies(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (c.Band == null || !c.Panicked || Find(people, c.Prey) is not { Safe: false } prey || Vector2.Distance(prey.Flat, c.Home) > ChaseOf(c))
            return false;
        (c.Mood, c.Reached, c.Nearest, c.NextStrike) = (Mood.Hunting, tick, float.MaxValue, tick + (uint)_random.Next(20, 60));
        Eye(c, tick, here, prey.Flat);
        return true;
    }
}
