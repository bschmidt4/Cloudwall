using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>What sets the people of one island apart from those of another: what they do all day, and what they do when someone comes. To add another way, give it a line in <see cref="Live"/>.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Party
    {
        /// <summary>The open place that they gather at, and how large it is.</summary>
        internal Vector2 Middle;
        internal float Round = 8f;
        /// <summary>Where they work, and which way they look there.</summary>
        internal IReadOnlyList<(Vector2 At, float Yaw)> Works = [];
        /// <summary>For those who play catch: which of them has to catch someone, or 0, and which visitor has to, and who had to before. Nobody catches them back at once.</summary>
        internal uint It, ItIs, WasIt;
        /// <summary>Nobody is caught again before this.</summary>
        internal uint FreeUntil;
        /// <summary>For those who show people around: who does, whom, and where to.</summary>
        internal uint Guide, Guest;
        internal Vector2? Leads;
        /// <summary>When they look for another place to show.</summary>
        internal uint LeadsAgain;
        /// <summary>For those who are wolves now: who they are by day.</summary>
        internal List<(CreatureKind Was, Creature Now)>? Wolves;
    }

    public sealed partial class Creature
    {
        /// <summary>Which place it works at, and from when on it looks for another one.</summary>
        internal int Job = -1;
        internal uint JobUntil;
        /// <summary>For a sleeping bandit, or a hunter by day.</summary>
        public bool Asleep { get; internal set; }
        /// <summary>For a hunter that is someone by day.</summary>
        internal bool Cursed;
    }

    /// <summary>How near curious people come, from how far away, and how near someone must be before they mind being looked at.</summary>
    private const float Close = 2.3f, Curiosity = 26f, Caught = 16f;
    /// <summary>From how far away stone figures come for someone, how far they go, and how near they must be to touch them.</summary>
    private const float Haunts = 32f, HauntsFrom = 55f, Touch = 1.3f;
    /// <summary>From how far away someone who plays catch runs, and how near one must be to catch them.</summary>
    private const float Chased = 9f, Catches = 1.5f;
    private const float ShownFrom = 16f, WaitsAt = 7f;
    private const uint ProcessionTicks = 40 * SimConfig.TickRate, KneelTicks = 14 * SimConfig.TickRate, GraceTicks = 3 * SimConfig.TickRate, TouchTicks = 4 * SimConfig.TickRate;
    /// <summary>From how far away someone wakes who sleeps: from anybody who stands still, walks, or runs.</summary>
    private const float WakesStill = 1.1f, WakesWalk = 2.4f, WakesRun = 11f;

    /// <summary>Someone who doesn't look at a stone figure was touched by it.</summary>
    internal event Action<Creature, uint>? Touches;
    /// <summary>In a game of catch: a visitor was caught, or caught someone.</summary>
    internal event Action<Party, uint, bool>? Tagged;
    /// <summary>The nearest chest on the ground with something in it.</summary>
    internal Func<Vector2, Vector2?>? Finds { get; set; }

    private bool _night;
    private IReadOnlyList<Person> _seen = [];

    private static Person? Nearest(IReadOnlyList<Person> people, Vector2 at, float within)
    {
        Person? best = null;
        foreach (var p in people)
            if (!p.Elsewhere && Vector2.Distance(p.Flat, at) is var distance && distance < within)
                (best, within) = (p, distance);
        return best;
    }

    /// <summary>Lets one of them do what people do there. False if they are like everyone else.</summary>
    private bool Live(Party party, Creature c, uint tick, Vector2 here)
    {
        switch (party.Folk)
        {
            case IslandFolk.Curious: Gather(party, c, tick, here); return true;
            case IslandFolk.Devout:
                Pray(party, c, tick, here);
                JoinsIn(party, c, tick, Gesture.Kneel, c.Trail.Latest.Stance == Stance.Kneels, PrayAlongTicks, TradeResult.PrayedAlong);
                return true;
            case IslandFolk.Merry:
                Dance(party, c, tick, here);
                JoinsIn(party, c, tick, Gesture.Dance, true, DanceAlongTicks, TradeResult.DancedAlong);
                return true;
            case IslandFolk.Busy: Work(party, c, tick, here); return true;
            case IslandFolk.Helpful: return Show(party, c, tick, here);
            case IslandFolk.Playful: Play(party, c, tick, here); return true;
            case IslandFolk.Haunted: Haunt(c, tick, here); return true;
            case IslandFolk.Adoring: Adore(party, c, tick, here); return true;
            case IslandFolk.Hiding: Hide(party, c, tick, here); return true;
            case IslandFolk.Racing: Race(party, c, tick, here); return true;
            case IslandFolk.Stalling: Creep(party, c, tick, here); return true;
            case IslandFolk.Mimicking: Mimic(c, tick, here); return true;
            case IslandFolk.Marching: March(party, c, tick, here); return true;
            case IslandFolk.Gossiping: Whisper(party, c, tick, here); return true;
            case IslandFolk.Quarreling: Quarrel(party, c, tick, here); return true;
            case IslandFolk.Telling: Narrate(party, c, tick, here); return true;
            case IslandFolk.Begging: return Beg(party, c, tick, here);
            case IslandFolk.Backward when Nearest(_seen, here, Greets) is { } guest: Eye(c, tick, here, here * 2f - guest.Flat); return true;
            default: return false;
        }
    }

    /// <summary>They come from everywhere, but act as if they didn't as soon as someone looks.</summary>
    private void Gather(Party party, Creature c, uint tick, Vector2 here)
    {
        if (Nearest(_seen, here, Curiosity) is not { } guest)
        {
            Wander(c, tick, here);
            return;
        }
        float distance = Vector2.Distance(here, guest.Flat);
        if (distance < Close + 0.5f || distance < Caught && guest.Watches(here))
            Eye(c, tick, here, guest.Flat);
        else
            Follow(c, tick, here, guest.Flat, Close, distance > Caught ? c.Rules.Walk * 2.2f : c.Rules.Walk * 1.5f, Stance.Free);
    }

    /// <summary>All of them walk around the middle in a line, and kneel down together from time to time.</summary>
    private void Pray(Party party, Creature c, uint tick, Vector2 here, bool kneels = true)
    {
        int many = Math.Max(1, party.Villagers.Count), number = party.Villagers.IndexOf(c);
        uint into = tick % (ProcessionTicks + KneelTicks), round = tick / (ProcessionTicks + KneelTicks);
        float ring = MathF.Max(MathF.Max(3f, party.Round * 0.72f), many * 0.9f / MathF.Tau), pace = c.Rules.Walk * 0.6f;
        // Everyone kneels where they are just then.
        float walked = (round * (ulong)ProcessionTicks + Math.Min(into, ProcessionTicks)) * SimConfig.TickDelta * pace;
        var place = party.Middle + Toward(walked / ring % MathF.Tau + MathF.Min(MathF.Tau / many, 1.6f / ring) * number) * ring;
        float distance = Vector2.Distance(here, place);
        if (into >= ProcessionTicks && (distance < 3f || into > ProcessionTicks + 60))
            Eye(c, tick, here, party.Middle, kneels ? Stance.Kneels : Stance.Free);
        else if (distance > 0.7f)
        {
            // To where that place will be soon, so that they walk on without a stop
            var ahead = place + (into < ProcessionTicks - 45 ? Toward(AngleFrom(party.Middle, place) + MathF.PI / 2f) * pace : default);
            Follow(c, tick, here, ahead, 0f, Math.Clamp(distance * 0.8f, pace, c.Rules.Walk * 2f), Stance.Free);
        }
    }

    /// <summary>Half of them dance around the middle, and the others around whoever comes near.</summary>
    private void Dance(Party party, Creature c, uint tick, Vector2 here)
    {
        if (!c.Trail.Latest.Over(tick) || tick < c.Until)
            return;
        int number = party.Villagers.IndexOf(c), many = Math.Max(1, party.Villagers.Count);
        var guest = number % 2 == 0 ? Nearest(_seen, party.Middle, party.Round + 12f) : null;
        var middle = guest?.Flat ?? party.Middle;
        float ring = guest != null ? MathF.Max(2.3f, many * 0.45f / MathF.Tau) : MathF.Max(2.6f, party.Round * 0.55f);
        float way = number % 4 < 2 ? 1f : -1f;
        if (MathF.Abs(Vector2.Distance(here, middle) - ring) > 3f)
        {
            Follow(c, tick, here, middle, ring, c.Rules.Walk * 1.8f, Stance.Free);
            return;
        }
        // Now and then they stay where they are and turn to each other.
        if ((tick / 90 + (uint)number) % 4 == 0)
        {
            c.Until = tick + 45;
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, middle), Stance.Dances));
            return;
        }
        var goal = middle + Toward(AngleFrom(middle, here) + way * MathF.Min(1.1f, 1.7f / ring) + MathF.Tau / many * 0.05f) * ring;
        Head(c, tick, here, AngleFrom(here, goal), 1.5f, MathF.Max(0.6f, Vector2.Distance(here, goal)), Stance.Dances);
        if (c.Trail.Latest.Over(tick))
            c.Until = tick + 20;
    }

    /// <summary>They go from one piece of work to another, and look at nobody.</summary>
    private void Work(Party party, Creature c, uint tick, Vector2 here)
    {
        if (party.Works.Count == 0)
        {
            Wander(c, tick, here);
            return;
        }
        if (c.Job < 0 || tick >= c.JobUntil)
        {
            // The closest of a few, as nobody walks across the whole island after each piece of work
            int next = -1;
            for (int tries = 0, found = 0; tries < 12 && found < 4; tries++)
                if (_random.Next(party.Works.Count) is var job && job != c.Job && !party.Villagers.Exists(v => v != c && v.Job == job))
                {
                    found++;
                    if (next < 0 || Vector2.DistanceSquared(party.Works[job].At, here) < Vector2.DistanceSquared(party.Works[next].At, here))
                        next = job;
                }
            // They give up on what they can't get to.
            (c.Job, c.JobUntil) = (next, tick + 40 * SimConfig.TickRate);
            if (next < 0)
            {
                c.JobUntil = tick + 5 * SimConfig.TickRate;
                Wander(c, tick, here);
                return;
            }
        }
        var (at, yaw) = party.Works[c.Job];
        if (Vector2.Distance(here, at) > 0.8f)
            Follow(c, tick, here, at, 0f, c.Rules.Walk * 1.4f, Stance.Free);
        else if (c.Trail.Latest.Stance != Stance.Works)
        {
            Go(c, Leg.Standing(tick, here, yaw + MathF.PI, Stance.Works));
            c.JobUntil = tick + (uint)_random.Next(8, 22) * SimConfig.TickRate;
        }
    }

    /// <summary>One of them leads whoever comes to something worth having.</summary>
    private bool Show(Party party, Creature c, uint tick, Vector2 here)
    {
        if (party.Guide != 0 && !party.Villagers.Exists(v => v.Id == party.Guide))
            party.Guide = 0;
        if (party.Guide == 0 && tick >= party.LeadsAgain && Nearest(_seen, here, ShownFrom) is { } someone && Finds?.Invoke(someone.Flat) is { } spot)
            (party.Guide, party.Guest, party.Leads) = (c.Id, someone.Id, spot);
        if (party.Guide != c.Id)
            return false;
        if (Find(_seen, party.Guest) is not { } guest || party.Leads is not { } goal || Vector2.Distance(guest.Flat, here) > 45f)
        {
            (party.Guide, party.Leads, party.LeadsAgain) = (0, null, tick + 5 * SimConfig.TickRate);
            return false;
        }
        if ((tick + c.Id) % (2 * SimConfig.TickRate) < ThinkEvery && Finds?.Invoke(goal) is var still && !(still is { } same && Vector2.Distance(same, goal) < 0.5f))
        {
            // It is empty by now, so they show them the next one, after a while.
            (party.Guide, party.Leads, party.LeadsAgain) = (0, null, tick + 8 * SimConfig.TickRate);
            return false;
        }
        float away = Vector2.Distance(here, guest.Flat), left = Vector2.Distance(here, goal);
        if (left < 2.4f)
            Eye(c, tick, here, away < 5f ? goal : guest.Flat);
        else if (away > WaitsAt)
        {
            // Waits, or goes back for whoever doesn't come
            if (away > WaitsAt * 2f)
                Follow(c, tick, here, guest.Flat, 3f, c.Rules.Walk * 2f, Stance.Free);
            else
                Eye(c, tick, here, guest.Flat);
        }
        else
            Follow(c, tick, here, goal, 1.8f, c.Rules.Walk * 1.9f, Stance.Free);
        return true;
    }

    /// <summary>One of them has to catch another, and then it is the other's turn. Visitors play as well.</summary>
    private void Play(Party party, Creature c, uint tick, Vector2 here)
    {
        if (party.ItIs != 0 && (Find(_seen, party.ItIs) is not { } they || Vector2.Distance(they.Flat, party.Middle) > party.Round + 50f))
            party.ItIs = 0;
        if (party.ItIs == 0 && !party.Villagers.Exists(v => v.Id == party.It))
            party.It = party.Villagers[_random.Next(party.Villagers.Count)].Id;
        if (party.ItIs != 0)
        {
            var catcher = Find(_seen, party.ItIs)!.Value;
            float distance = Vector2.Distance(catcher.Flat, here);
            if (distance < Catches && tick >= party.FreeUntil)
            {
                (party.It, party.ItIs, party.FreeUntil) = (c.Id, 0, tick + GraceTicks);
                Tagged?.Invoke(party, catcher.Id, true);
                return;
            }
            Evade(c, tick, here, catcher.Flat, distance);
            return;
        }
        if (party.It != c.Id)
        {
            var other = party.Villagers.Find(v => v.Id == party.It)!.Trail.At(tick);
            Evade(c, tick, here, other, Vector2.Distance(other, here));
            return;
        }
        if (tick < party.FreeUntil)
        {
            // Counts to three
            if (!c.Trail.Latest.Over(tick))
                Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing));
            return;
        }
        var guest = Nearest(_seen, here, 22f);
        var near = party.Villagers.Where(v => v != c && (v.Id != party.WasIt || party.Villagers.Count < 3)).MinBy(v => Vector2.Distance(v.Trail.At(tick), here));
        Vector2 goal;
        if (guest is { } visitor && (near == null || Vector2.Distance(visitor.Flat, here) < Vector2.Distance(near.Trail.At(tick), here) * 1.5f))
        {
            goal = visitor.Flat;
            if (Vector2.Distance(goal, here) < Catches)
            {
                (party.It, party.ItIs, party.FreeUntil) = (0, visitor.Id, tick + GraceTicks);
                Tagged?.Invoke(party, visitor.Id, false);
                return;
            }
        }
        else if (near != null)
        {
            goal = near.Trail.At(tick);
            if (Vector2.Distance(goal, here) < Catches)
            {
                (party.It, party.WasIt, party.FreeUntil) = (near.Id, c.Id, tick + GraceTicks);
                return;
            }
        }
        else
            return;
        Follow(c, tick, here, goal, 0.5f, 4.8f, Stance.Free);
    }

    private void Evade(Creature c, uint tick, Vector2 here, Vector2 from, float distance)
    {
        if (distance > Chased)
        {
            // Not out of breath, but they look where the other one is.
            if (Vector2.Distance(here, c.Home) > Roam * 0.6f)
                Wander(c, tick, here);
            else
                Eye(c, tick, here, from, slack: 0.6f);
            return;
        }
        if (tick < c.Until && !c.Trail.Latest.Over(tick))
            return;
        c.Until = tick + SimConfig.TickRate / 2;
        var away = distance > 0.01f ? (here - from) / distance : Vector2.UnitX;
        // In a curve, back to where the others are
        var back = c.Home - here;
        if (back.Length() > 12f)
            away = Vector2.Normalize(away + back / back.Length() * 0.9f);
        Head(c, tick, here, MathF.Atan2(away.Y, away.X) + (_random.NextSingle() - 0.5f) * 0.6f, 3.7f, 3.7f);
    }

    /// <summary>Figures of stone, as long as anyone sees them.</summary>
    private void Haunt(Creature c, uint tick, Vector2 here)
    {
        bool seen = false;
        foreach (var p in _seen)
            seen |= !p.Elsewhere && Vector2.Distance(p.Flat, here) < Haunts * 1.5f && p.Watches(here) && !wall(p.At + new Vector3(0f, 1.6f, 0f), OnGround(here, c) + new Vector3(0f, 1.4f, 0f));
        var latest = c.Trail.Latest;
        if (seen || Nearest(_seen, here, Haunts) is not { Safe: false } prey || Vector2.Distance(here, c.Home) > HauntsFrom)
        {
            if (!latest.Over(tick) && (seen || latest.Stance != Stance.Stone))
                Go(c, Leg.Standing(tick, here, latest.Facing, Stance.Stone));
            else if (!seen && Vector2.Distance(here, c.Home) > 3f && Nearest(_seen, here, Haunts * 1.5f) == null)
                Follow(c, tick, here, c.Home, 1f, c.Rules.Walk, Stance.Stone);
            else if (latest.Over(tick) && latest.Stance != Stance.Stone)
                Go(c, Leg.Standing(tick, here, latest.Facing, Stance.Stone));
            return;
        }
        float distance = Vector2.Distance(here, prey.Flat);
        if (distance > Touch)
            Follow(c, tick, here, prey.Flat, Touch * 0.6f, distance > 10f ? 3.4f : 2.4f, Stance.Stone);
        else
        {
            Eye(c, tick, here, prey.Flat, Stance.Stone);
            if (tick >= c.NextStrike && MathF.Abs(prey.At.Y - OnGround(here, c).Y) < Tall && !WallBetween(here, prey.Flat, c))
            {
                c.NextStrike = tick + TouchTicks;
                Touches?.Invoke(c, prey.Id);
            }
        }
    }

    /// <summary>A guard goes after the stranger closest to them, not near enough to be rude. False if there is nobody.</summary>
    private bool Shadow(Party party, Creature c, uint tick, Vector2 here)
    {
        if (Nearest(_seen, c.Home, 34f) is not { } stranger)
            return false;
        // Only the one that is nearest, or all of them would walk behind the same person.
        foreach (var other in _parties)
            if (other.Guard is { Mood: Mood.Calm } guard && guard != c && Vector2.Distance(guard.Trail.At(tick), stranger.Flat) is var theirs && (theirs, guard.Id).CompareTo((Vector2.Distance(here, stranger.Flat), c.Id)) < 0)
                return false;
        if (Vector2.Distance(here, stranger.Flat) is > 3f and < 5f)
            Eye(c, tick, here, stranger.Flat);
        else if (Vector2.Distance(here, stranger.Flat) >= 5f)
            Follow(c, tick, here, stranger.Flat, 3.6f, c.Rules.Walk * 2.2f, Stance.Free);
        else if (c.Trail.Latest.Over(tick))
            Eye(c, tick, here, stranger.Flat);
        return true;
    }

    /// <summary>Where people can work who have no particular place for it: at whatever stands around.</summary>
    private List<(Vector2 At, float Yaw)> WorksIn(Town town)
    {
        var all = town.Works.Where(w => CanStand(w.At, null, out _)).ToList();
        foreach (var plot in town.Plots)
        {
            if (all.Count >= 24)
                break;
            if (all.Count >= 5 && town.Works.Count >= 5)
                break;
            for (int side = 0; side < 4; side++)
            {
                float yaw = plot.Yaw + side * MathF.PI / 2f;
                var at = plot.At + new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)) * ((side % 2 == 0 ? plot.Half.Y : plot.Half.X) + 0.7f);
                if (!CanStand(at, null, out _))
                    continue;
                all.Add((at, yaw + MathF.PI));
                break;
            }
        }
        return all;
    }

    // --- By night -------------------------------------------------------------------------------

    /// <summary>Makes wolves of people at dusk, and people of wolves at dawn.</summary>
    private void Turn(Party party, uint tick)
    {
        if (party.Folk != IslandFolk.Moonstruck || _night == (party.Wolves != null) || Kinds.FirstOrDefault(k => k.Kind == CreatureKind.Wolf) is not { } wolf)
            return;
        if (_night)
        {
            // Nobody changes who is in a fight or runs from one.
            if (party.Fights)
                return;
            party.Wolves = [];
            foreach (var c in party.Members.ToList())
            {
                var at = c.Trail.At(tick);
                Remove(c, killed: false, tick);
                var beast = Add(wolf, at, tick, site: 300);
                (beast.Cursed, beast.Home) = (true, c.Home);
                beast.Busy = tick + (uint)_random.Next(10, 60);
                party.Wolves.Add((c.Rules.Kind, beast));
            }
            return;
        }
        var wolves = party.Wolves!;
        party.Wolves = null;
        foreach (var (was, beast) in wolves)
        {
            bool lives = _all.ContainsKey(beast.Id);
            var at = beast.Trail.At(tick);
            if (lives)
                Remove(beast, killed: false, tick);
            var kind = was switch { CreatureKind.Trader => _trade!.Trader, CreatureKind.Guard => _trade!.Guard, _ => _trade!.Villager };
            // Whoever keeps a stall is back at it, and someone else if need be.
            if (!lives && was == CreatureKind.Villager)
                continue;
            var (id, size) = Next(kind);
            var c = new Creature(id, kind, (0, 0), Leg.Standing(tick, lives ? at : beast.Home, beast.Trail.Latest.Facing), Islanders.MightOf(size)) { Party = party, Frame = frame, Home = beast.Home, Size = size };
            _all[c.Id] = c;
            if (was == CreatureKind.Trader)
                party.Trader = c;
            else if (was == CreatureKind.Guard)
                party.Guard = c;
            else
                party.Villagers.Add(c);
        }
    }

    // --- Bandits who sleep ----------------------------------------------------------------------

    /// <summary>From how far away someone who sleeps hears a person.</summary>
    private static float WakesFrom(in Person p) => (p.Pace > 5.5f && !p.Sneaks ? WakesRun : p.Pace > 0.6f && !p.Sneaks ? WakesWalk : WakesStill) * (1f - p.Hidden);

    private bool Stirs(Creature c, Vector2 here, IReadOnlyList<Person> people)
    {
        foreach (var p in people)
            if (p is { Safe: false, Glides: false, Elsewhere: false } && p.Cave == c.Cave && Vector2.Distance(p.Flat, here) < WakesFrom(p) && MathF.Abs(p.At.Y - OnGround(here, c).Y) < 3f)
                return true;
        return false;
    }

    /// <summary>One that sleeps, or lies down again. True as long as nothing wakes it.</summary>
    private bool Dozes(Creature c, Band band, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (!c.Asleep)
        {
            // They need a while without any trouble, and nobody lies down before a stranger.
            if (tick - c.CalmSince < 30 * SimConfig.TickRate && c.CalmSince != 0 || Nearest(people, here, 25f) != null && c.CalmSince != 0)
                return false;
            if (Vector2.Distance(here, c.Home) > 1.5f)
                return false;
            c.Asleep = true;
        }
        if (Stirs(c, here, people))
        {
            Wake(c, tick, here);
            return false;
        }
        if (c.Trail.Latest.Stance != Stance.Sleeps)
            Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Sleeps));
        return true;
    }

    private void Wake(Creature c, uint tick, Vector2 here)
    {
        (c.Asleep, c.CalmSince, c.Busy) = (false, tick, tick + 18);
        Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Sits));
    }
}
