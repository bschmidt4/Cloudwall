using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Animals that attack people. Each warns whoever comes too close, and leaves them alone if they go away. Every blow can be
/// seen coming, and leaves the animal open for a moment afterwards.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>Someone who could be attacked.</summary>
    /// <param name="Safe">Out of reach for every animal: swimming, or where new players arrive.</param>
    /// <param name="Cave">The cellar or cave they are in, or 0.</param>
    /// <param name="Glides">No animal starts to care about someone who glides past. One that hunts them already goes on for as long as it can reach them.</param>
    /// <param name="Hidden">Which part closer they can come before they are noticed. Below 0 if they are noticed from further away than others.</param>
    /// <param name="Facing">Where they look, or null if that is not known.</param>
    /// <param name="Offers">What they hold out, unless they run.</param>
    /// <param name="Elsewhere">Whether they are near the ship of a crew, but not on it.</param>
    /// <param name="Does">What they are doing that others in a fight should know.</param>
    /// <param name="Pace">How fast they move over the ground they are on.</param>
    /// <param name="Says">What they say without words, and since when.</param>
    /// <param name="Sneaks">Whether they stay low, and whether they do that in grass.</param>
    public readonly record struct Person(uint Id, Vector3 At, bool Safe = false, uint Cave = 0, bool Glides = false, float Hidden = 0f, float? Facing = null, ItemKind? Offers = null, bool Elsewhere = false, Act Does = Act.None, float Pace = 0f, Gesture Says = Gesture.None, uint SaysSince = 0, bool Sneaks = false, bool InGrass = false)
    {
        /// <summary>Whether they look roughly at a place.</summary>
        public bool Watches(Vector2 at)
        {
            Vector2 to = at - Flat;
            if (Facing is not { } facing || to.Length() < 0.1f)
                return false;
            (float sin, float cos) = MathF.SinCos(facing);
            return Vector2.Dot(to, new Vector2(-sin, -cos)) > WatchCos * to.Length();
        }

        private const float WatchCos = 0.64f;
        public Vector2 Flat => new(At.X, At.Z);
    }

    public enum Mood : byte { Calm, Warning, Hunting, Fleeing }

    public sealed partial class Creature
    {
        public Mood Mood { get; internal set; }
        /// <summary>The cave it lives in, or 0.</summary>
        public uint Cave { get; internal init; }
        /// <summary>Whom it hunts.</summary>
        public uint Prey { get; internal set; }
        /// <summary>Everyone its present blow has reached already.</summary>
        public readonly HashSet<uint> Struck = [];
        /// <summary>Whether its present blow comes from above, so that it hits on all sides.</summary>
        public bool Lands { get; internal set; }
        /// <summary>For people: how its present blow comes.</summary>
        public Strike Strike { get; internal set; }
        /// <summary>When a blow may push it back again.</summary>
        internal uint NextReel;
        /// <summary>Whether it only comes out at night.</summary>
        internal bool AtNight;
        /// <summary>Whether it came out of nowhere. Then no other one takes its place once it is gone.</summary>
        internal bool Conjured;
        /// <summary>It does nothing else until then.</summary>
        internal uint Busy;
        /// <summary>When its blow comes, or 0.</summary>
        internal uint StrikeAt;
        /// <summary>Until when it rushes, or 0, and whether something is in its way at the end.</summary>
        internal uint RushesUntil;
        internal bool Thrusts, RunsIntoSomething;
        /// <summary>Whether it slips away as soon as it can.</summary>
        internal bool Leaves;
        /// <summary>Someone hurt it, so being looked at no longer keeps it back.</summary>
        internal bool Angry;
        /// <summary>When it last got anywhere with its hunt, and how far away the other was then.</summary>
        internal uint Reached;
        internal float Nearest;
        internal uint NextStrike, NextStun, CalmSince;
        internal Vector2 Threat;
        /// <summary>When no fire last kept it from someone.</summary>
        internal uint FirePatience;
    }

    /// <summary>This close to where new players arrive, none of them live.</summary>
    private const float FromStart = 180f;
    private const float FireReach = 7f;
    /// <summary>For how long it tries to reach someone, runs from someone it can't reach, and leaves everyone alone after that.</summary>
    private const uint PatienceTicks = 8 * SimConfig.TickRate, FleeTicks = 5 * SimConfig.TickRate, ShunTicks = 8 * SimConfig.TickRate;
    /// <summary>For how long a crew leaves someone alone whom nobody could get at.</summary>
    private const uint CrewShuns = 40 * SimConfig.TickRate;
    private const uint WarnTicks = 45, WarnTicksAtNight = 20, HealTicks = 20 * SimConfig.TickRate;
    /// <summary>How far mates hear each other.</summary>
    private const float PackReach = 60f;
    /// <summary>How far away wolves run around someone, and how close someone must pass below a crawler.</summary>
    private const float Ring = 4.5f, Below = 2.2f;
    private const float LungeSpeed = 11f;
    /// <summary>From how far away a cat leaps, how fast, and how close someone who watches it can come before it leaps all the same.</summary>
    private const float PounceFrom = 7f, PounceSpeed = 14f, Cornered = 3.5f;
    /// <summary>How much higher or lower people can still be reached.</summary>
    public const float Tall = 1.6f;

    private readonly HashSet<Creature> _fighting = [];
    private readonly Dictionary<uint, List<(CreatureRules Kind, uint From)>> _missingInCaves = [];
    private IReadOnlyList<CreatureRules>? _kinds;

    private IReadOnlyList<CreatureRules> Kinds => _kinds ??= [.. rules.Kinds.Where(k => !IsMimic(k.Kind) && !(tame && k.Attack != null))];

    /// <summary>One strikes. Called in every tick of a rush.</summary>
    public event Action<Creature>? Strikes;

    private bool NearStart((int X, int Z) tile) => map.Land.Starts.Any(s =>
        Vector2.Distance(new Vector2(s.X, s.Z), (new Vector2(tile.X, tile.Z) + Half) * TerrainMap.TileSize) < FromStart);

    private void FillCaves(uint tick, IReadOnlyList<Vector3> people)
    {
        foreach (var kind in Kinds)
        {
            if (kind.Attack is not { InCaves: > 0 and var most })
                continue;
            foreach (var cave in map.Cellars)
            {
                if (!cave.Natural || !people.Any(p => cave.DistanceTo(p.X, p.Z) < 100f))
                    continue;
                if (!_missingInCaves.TryGetValue(cave.Id, out var missing))
                    _missingInCaves[cave.Id] = missing = [.. Enumerable.Repeat((kind, 0u), most)];
                var cells = map.DugFrom(cave.Id).Where(c => !c.IsStairs).ToList();
                for (int i = missing.Count - 1; i >= 0 && cells.Count > 0; i--)
                {
                    if (missing[i].From > tick)
                        continue;
                    var middle = Tunnels.MiddleOf(cave, cells[_random.Next(cells.Count)]);
                    var at = new Vector2(middle.X, middle.Z);
                    // Neither beside another nor where someone could see it appear.
                    if (people.Any(p => p.Y < cave.Height - 1f && Vector2.Distance(new Vector2(p.X, p.Z), at) < 20f)
                        || _all.Values.Any(c => c.Cave == cave.Id && Vector2.Distance(c.Trail.At(tick), at) < 5f))
                        continue;
                    Add(kind, at, tick, cave: cave.Id);
                    missing.RemoveAt(i);
                }
            }
        }
    }

    // --- What it does ---------------------------------------------------------------------------

    private int Mates(Creature c)
    {
        int mates = 0;
        foreach (var other in _all.Values)
            if (IsMate(c, other))
                mates++;
        return mates;
    }

    private bool IsMate(Creature c, Creature other) => _temper == Temper.United && c.Band == null && other.Band == null && c.Rules.Attack != null && other.Rules.Attack != null ? other != c && other.Cave == c.Cave && Vector2.DistanceSquared(c.Trail.Latest.To, other.Trail.Latest.To) < PackReach * PackReach : c.Band != null || other.Band != null ? other != c && other.Band == c.Band : other != c && other.Rules == c.Rules && other.Tile == c.Tile
        && Vector2.DistanceSquared(c.Trail.Latest.To, other.Trail.Latest.To) < PackReach * PackReach;

    /// <summary>A wolf that lost its pack runs from people like any other animal.</summary>
    private bool IsShy(Creature c) => !IsMimic(c.Rules.Kind) && (c.Band == null && c.Penned == 0f && (_temper == Temper.Skittish || Leaderless) && c is { Cursed: false, Mood: Mood.Calm, StrikeAt: 0, RushesUntil: 0 } || c.Rules.Attack is { PackLeast: > 1 } && c is { Mood: Mood.Calm, StrikeAt: 0, RushesUntil: 0 } && Mates(c) == 0);

    private void ThinkFierce(Creature c, uint tick, IReadOnlyList<Person> people, bool night)
    {
        c.High = HeightOf(c, tick);
        if (c.StrikeAt != 0 || c.RushesUntil != 0 || tick < c.Busy)
            return;
        var here = c.Trail.At(tick);
        var attack = c.Rules.Attack!;
        if (c.Penned > 0f && Caged(c, tick, here, people))
            return;
        if (c.Mood != Mood.Calm && ShutOut(c, tick, here, ThinkEvery + 1))
            Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing));
        if (c.Mood == Mood.Fleeing)
        {
            if (tick >= c.Until)
            {
                if (!Rallies(c, tick, here, people))
                    CalmDown(c, tick, here);
            }
            else if (tick - c.Trail.Latest.Start >= SimConfig.TickRate / 2 || c.Trail.Latest.Over(tick))
                Flee(c, tick, here, here == c.Threat ? Vector2.UnitX : Vector2.Normalize(here - c.Threat));
            return;
        }
        if (c.Mood == Mood.Calm && IsPerson(c))
        {
            Idle(c, c.Band!, tick, here, people, night);
            return;
        }
        if (c.Mood == Mood.Calm && IsMimic(c.Rules.Kind))
        {
            Hide(c, tick, here, people);
            return;
        }
        if (c.Mood == Mood.Calm)
        {
            if (tick - c.CalmSince > HealTicks)
                c.Health = c.Most;
            if (SleepsByDay(c, tick, here, people, night))
                return;
            float notice = c.Cave != 0 ? Below : c.Rules.Alarm * (night ? attack.AtNight : 1f) * (_temper == Temper.Nocturnal && night ? 1.6f : 1f);
            if (Prowls(c, tick, here, people, notice))
                return;
            if (tick >= c.NextStrike && !AtRest(tick) && Notices(c, here, people, notice) is { } near)
            {
                c.Prey = near.Id;
                if (c.Cave != 0)
                    Drop(c, tick, here, near);
                else
                {
                    if (c.Rules.Kind == CreatureKind.Cat && !near.Watches(here))
                    {
                        // Nobody sees it coming, unless they turn around.
                        Rouse(c, near, tick, here);
                        return;
                    }
                    (c.Mood, c.Busy) = (Mood.Warning, tick + (night ? WarnTicksAtNight : _temper == Temper.Territorial ? WarnTicks * 3 : WarnTicks));
                    Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, near.Flat), Stance.Warns));
                }
            }
            else if (c.Cave == 0 && !Preys(c, tick, here))
            {
                Wander(c, tick, here);
                if (c.Rules.Kind == CreatureKind.Cat && c.Trail.Latest.Over(tick) && c.Trail.Latest.Stance != Stance.Lurks)
                {
                    c.Until = tick + (uint)_random.Next(300, 1200);
                    Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Lurks));
                }
            }
            return;
        }
        if (c.Mood == Mood.Hunting && IsPerson(c))
            Choose(c, here, people, tick);
        if (Find(people, c.Prey) is not { Safe: false } prey || !Minds(c, prey) || prey.Cave != c.Cave || Vector2.Distance(prey.Flat, c.Home) > ChaseOf(c))
        {
            CalmDown(c, tick, here);
            return;
        }
        float distance = Vector2.Distance(here, prey.Flat);
        if (c.Mood == Mood.Warning)
        {
            if (c.Rules.Kind == CreatureKind.Cat && Notices(c, here, people, c.Rules.Alarm * (night ? attack.AtNight : 1f)) is { } careless && !careless.Watches(here))
                // Being watched by one doesn't keep it from another.
                Rouse(c, careless, tick, here);
            else if (distance > c.Rules.Alarm * (night ? attack.AtNight : 1f) * 1.1f)
                CalmDown(c, tick, here);
            else if (c.Rules.Kind == CreatureKind.Cat && distance > Cornered && prey.Watches(here))
            {
                // It only growls at whoever keeps an eye on it.
                if (MathF.Abs(MathF.IEEERemainder(Leg.FacingTo(here, prey.Flat) - c.Trail.Latest.Facing, MathF.Tau)) > 0.3f)
                    Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat), Stance.Warns));
            }
            else
                Rouse(c, prey, tick, here);
            return;
        }
        // Those on other ships are looked for from the deck that one is on.
        _goalHeight = prey.Elsewhere ? c.High : prey.At.Y;
        // Nobody gives up someone who is on their own ship, wherever they hide.
        bool aboard = c.Band?.Kind == BandKind.Crew && !prey.Elsewhere;
        if (aboard)
            c.Band!.Seen[prey.Id] = (prey.Flat, tick);
        else if (IsPerson(c) && LostThem(c, tick, here, prey))
            return;
        bool level = IsLevel(c, here, prey);
        if (CanGetAt(c, here, prey) || distance < c.Nearest - 0.5f && Attainable(c, prey))
            (c.Reached, c.Nearest) = (tick, distance);
        if (tick - c.Reached > PatienceTicks * (Tireless(tick) ? 4u : 1u))
        {
            // Someone who shut themselves in, or sits on a mast. The ship needs its crew.
            if (aboard)
                c.Band!.Shuns[prey.Id] = tick + CrewShuns;
            CalmDown(c, tick, here);
            return;
        }
        if (attack.FearsFire && fire?.Invoke(prey.At, FireReach) == true)
        {
            // It waits for a while at the edge of the light.
            c.Reached = Math.Min(c.Reached, tick - 1);
            c.Nearest = 0f;
            if (distance < FireReach + 1f)
                Head(c, tick, here, MathF.Atan2(here.Y - prey.At.Z, here.X - prey.At.X), c.Rules.Flee, 3f);
            else if (c.Trail.Latest.Over(tick) && c.Trail.Latest.Stance != Stance.Warns)
                Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat), Stance.Warns));
            if (tick - c.FirePatience > PatienceTicks)
                CalmDown(c, tick, here);
            return;
        }
        c.FirePatience = tick;
        if (c.Leaves)
        {
            c.Leaves = false;
            RunFrom(c, tick, prey.Flat);
            return;
        }
        switch (c.Rules.Kind)
        {
            case CreatureKind.Cat when !c.Angry && distance > Cornered && prey.Watches(here):
                (c.Mood, c.Busy) = (Mood.Warning, tick + WarnTicks / 2);
                Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat), Stance.Warns));
                break;
            case CreatureKind.Cat:
                if (level && distance < PounceFrom && Clears(c, here, prey.Flat, distance, 1f))
                    Ready(c, tick, here, prey);
                else
                    Follow(c, tick, here, prey.Flat, distance > PounceFrom ? PounceFrom - 1.5f : 0.9f, c.Rules.Flee, Stance.Free);
                break;
            case CreatureKind.Boar:
                if (level && distance is > 1f and < 13f && Clears(c, here, prey.Flat, distance, 1f))
                    Ready(c, tick, here, prey);
                else if (distance <= 1f || level && distance < attack.Reach + ThrustReach * 0.95f && !WallBetween(here, prey.Flat, c))
                    // Too close to charge, or they stand where it can't, such as beside a tree or an edge. So it turns its tusks on them.
                    Ready(c, tick, here, prey);
                else
                    // It needs room to charge, unless something is in the way that it has to walk around.
                    Follow(c, tick, here, prey.Flat, distance > 13f ? 9f : 0.9f, c.Rules.Flee * 0.6f, Stance.Free);
                break;
            case CreatureKind.Snapper:
                if (tick >= c.NextStrike && level && distance < 3.2f && Clears(c, here, prey.Flat, distance, 1f))
                    Ready(c, tick, here, prey);
                else
                    Follow(c, tick, here, prey.Flat, distance > 3.2f ? 2.4f : 1.2f, c.Rules.Flee, Stance.Free);
                break;
            case CreatureKind.Wolf:
                Circle(c, tick, here, prey, distance, level);
                break;
            case CreatureKind.Bandit or CreatureKind.Chief:
                Brawl(c, tick, here, prey, distance, level);
                break;
            case CreatureKind.Archer or CreatureKind.Guard when attack.Range > 0f:
                Snipe(c, tick, here, prey, distance);
                break;
            case CreatureKind.Guard when c.Party is { Guards.Count: > 1 } party:
                // Several surround someone, but only two strike at a time.
                if (level && distance < c.Reach * 0.85f && !WallBetween(here, prey.Flat, c))
                {
                    if (party.Guards.Count(g => g != c && g.Trail.Latest is { Stance: Stance.Readies or Stance.Strikes }) < 2)
                        Ready(c, tick, here, prey);
                    else
                        Eye(c, tick, here, prey.Flat, slack: 0.3f);
                }
                else
                {
                    (float sin, float cos) = MathF.SinCos(c.Number * MathF.Tau / 3f);
                    var beside = prey.Flat + new Vector2(sin, cos) * MathF.Min(1.3f, c.Reach * 0.5f);
                    Follow(c, tick, here, distance < 5f && !WallBetween(beside, prey.Flat, c) ? beside : prey.Flat, attack.Reach * 0.4f, c.Rules.Flee, Stance.Free);
                }
                break;
            default:
                if (level && distance < attack.Reach * 0.85f && !WallBetween(here, prey.Flat, c))
                    Ready(c, tick, here, prey);
                else
                    Follow(c, tick, here, prey.Flat, attack.Reach * 0.6f, c.Rules.Flee, c.Rules.Kind == CreatureKind.Scorpion ? Stance.Guards : Stance.Free);
                break;
        }
    }

    /// <summary>Whether someone is about as high as it is. On the slopes of an island they may also be further up or down, as long as it could walk there.</summary>
    private bool IsLevel(Creature c, Vector2 here, in Person p)
    {
        float off = MathF.Abs(p.At.Y - OnGround(here, c).Y), distance = Vector2.Distance(p.Flat, here);
        return off < Tall || island != null && off < distance && Attainable(c, p) && Clears(c, here, p.Flat, distance, 0.5f);
    }

    /// <summary>Whether someone is where it could stand as well, and not on a roof or on the stairs of a cave.</summary>
    private bool Attainable(Creature c, in Person p) => p.Cave == c.Cave && (c.Rules.Attack!.Range > 0f || MathF.Abs(p.At.Y - OnGround(p.Flat, c.Cave, p.At.Y).Y) < Tall && (c.Cave == 0 || map.InTunnel(c.Cave, p.Flat, 0.1f)));

    /// <summary>Whether nothing keeps it from someone, as far as it can see: no wall, water, tree or height.</summary>
    private bool CanGetAt(Creature c, Vector2 here, in Person p)
    {
        if (!Attainable(c, p))
            return false;
        if (c.Rules.Attack!.Range is > 0f and var range)
            return Vector2.Distance(p.Flat, here) < range && SeesPerson(c, here, p);
        float distance = Vector2.Distance(p.Flat, here), but = c.Rules.Kind is CreatureKind.Boar or CreatureKind.Wolf or CreatureKind.Cat ? 1f : c.Reach * 0.85f;
        if (distance <= but)
            return IsLevel(c, here, p) && !WallBetween(here, p.Flat, c);
        float length = MathF.Min(distance - but, 8f);
        return Clear(c, here, (p.Flat - here) / distance, length) >= length - 0.05f && (distance > but + 1f || IsLevel(c, here, p) && !WallBetween(here, p.Flat, c));
    }

    /// <summary>Whether something was put in its way since it set off, such as a door that was closed.</summary>
    private bool ShutOut(Creature c, uint tick, Vector2 here, int ahead) => c.Trail.Latest is { Speed: > 0f } leg && !leg.Over(tick) && WallBetween(here, leg.At(tick + ahead), c);

    private static Person? Find(IReadOnlyList<Person> people, uint id)
    {
        foreach (var p in people)
            if (p.Id == id)
                return p;
        return null;
    }

    private Person? Notices(Creature c, Vector2 here, IReadOnlyList<Person> people, float within)
    {
        Person? best = null;
        float limit = within;
        foreach (var p in people)
            if (!p.Safe && (!p.Glides || p.Elsewhere) && Minds(c, p) && p.Cave == c.Cave && Seems(c, here, p) is var distance && distance < limit
                // A cat goes for whoever isn't looking first. Someone behind a wall must not hide the others from it.
                && !(c.Rules.Kind == CreatureKind.Cat && wall(OnGround(here, c) + new Vector3(0f, 0.8f, 0f), p.At + new Vector3(0f, 1f, 0f)))
                && (c.Rules.Kind == CreatureKind.Cat && best is { } other && p.Watches(here) != other.Watches(here) ? other.Watches(here) : distance < within))
                (best, within) = (p, distance);
        // The entire crew looks out for other ships, and tells those with bows about them.
        return best is { } near && (near.Elsewhere || !wall(OnGround(here, c) + new Vector3(0f, 0.8f, 0f), near.At + new Vector3(0f, 1f, 0f))) ? best : null;
    }

    /// <summary>Whether the way to someone is free, except for the last bit.</summary>
    private bool Clears(Creature c, Vector2 here, Vector2 there, float distance, float but) =>
        distance <= but || Clear(c, here, (there - here) / distance, distance - but) >= distance - but - 0.05f;

    private void CalmDown(Creature c, uint tick, Vector2 here)
    {
        (c.Mood, c.Prey, c.CalmSince, c.NextStrike, c.RunsSince, c.ClosesSince) = (Mood.Calm, 0, tick, tick + (Tireless(tick) ? ShunTicks / 4 : ShunTicks), 0, 0);
        c.Leaves = c.Angry = c.Enraged = false;
        (c.Combo, c.Feints, c.Errand, c.Waits) = (0, false, 0, 0);
        c.Until = tick + (uint)_random.Next(10, 40);
        // A crawler climbs up again wherever it is.
        Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, c.Cave != 0 ? Stance.Hangs : Stance.Free));
        if (c.Cave != 0)
            c.Home = here;
    }

    /// <summary>How far away others wake from a fight.</summary>
    private const float Shouts = 14f;

    /// <summary>It goes after someone, and so do its mates.</summary>
    private void Rouse(Creature c, in Person prey, uint tick, Vector2 here)
    {
        // Whatever they knew about them from before is long out of date.
        if (c.Band != null)
            c.Band.Seen[prey.Id] = (prey.Flat, tick);
        foreach (var other in _all.Values)
            if (other == c || other.Mood is Mood.Calm or Mood.Warning && c.Band?.Kind != BandKind.Order && (c.Band != null || c.Rules.Attack!.PackMost > 1 || _temper == Temper.United) && IsMate(c, other) && Minds(other, prey) && Cares(other, prey, tick)
                // Only those close by wake from the noise.
                && !(other.Asleep && Vector2.Distance(other.Trail.At(tick), here) > Shouts))
            {
                other.Asleep = false;
                (other.Mood, other.Prey, other.Reached, other.Nearest, other.FirePatience) = (Mood.Hunting, prey.Id, tick, float.MaxValue, tick);
                // People go back to where they came from.
                if (!IsPerson(other) && !IsMimic(other.Rules.Kind) && other.Penned == 0f && _temper != Temper.Territorial)
                    other.Home = other.Trail.At(tick);
                other.Busy = other == c ? 0 : tick + (uint)_random.Next(c.Band?.Kind is BandKind.Camp or BandKind.Crew ? 36 : 20);
                (other.Errand, other.Waits) = (0, 0);
                other.NextStrike = tick + (uint)_random.Next(20, 60);
            }
    }

    /// <summary>How high the one is that whoever thinks now goes for. Only matters on ships.</summary>
    private float _goalHeight;

    private void Follow(Creature c, uint tick, Vector2 here, Vector2 prey, float stop, float speed, Stance stance)
    {
        if (GoAround(c, tick, here, prey, _goalHeight, speed, prey) || GoRound(c, tick, here, prey, stop, speed, stance))
            return;
        float distance = Vector2.Distance(here, prey), length = MathF.Min(distance - stop, 8f);
        var latest = c.Trail.Latest;
        if (length < 0.4f)
        {
            // Close enough. It only turns.
            if (!latest.Over(tick) || latest.Stance != stance || MathF.Abs(MathF.IEEERemainder(Leg.FacingTo(here, prey) - latest.Facing, MathF.Tau)) > 0.5f)
                Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey), stance));
            return;
        }
        // Every change of mind has to be told to everyone near, so a way that is nearly right will do.
        if (!latest.Over(tick) && latest.Stance == stance && (tick - latest.Start < 10 || Vector2.Distance(latest.To, prey) < stop + 1f && tick - latest.Start < 30))
            return;
        Head(c, tick, here, MathF.Atan2(prey.Y - here.Y, prey.X - here.X), speed, length, stance);
    }

    /// <summary>Wolves run around someone, and one after another darts in.</summary>
    private void Circle(Creature c, uint tick, Vector2 here, in Person prey, float distance, bool level)
    {
        if (Mates(c) == 0)
        {
            RunFrom(c, tick, prey.Flat);
            return;
        }
        if (distance > Ring + 2.5f)
        {
            Follow(c, tick, here, prey.Flat, Ring, c.Rules.Flee, Stance.Free);
            return;
        }
        bool turn = tick >= c.NextStrike;
        if (turn)
            foreach (var other in _all.Values)
                turn &= !IsMate(c, other) || other is { StrikeAt: 0, RushesUntil: 0 };
        if (turn && level && Clears(c, here, prey.Flat, distance, 1f))
        {
            Ready(c, tick, here, prey);
            return;
        }
        if (!c.Trail.Latest.Over(tick))
            return;
        float around = MathF.Atan2(here.Y - prey.At.Z, here.X - prey.At.X) + ((c.Id & 1) == 0 ? 0.7f : -0.7f);
        Vector2 to = prey.Flat + new Vector2(MathF.Cos(around), MathF.Sin(around)) * Ring - here;
        Head(c, tick, here, MathF.Atan2(to.Y, to.X), c.Rules.Walk * 2.5f, MathF.Max(1f, to.Length()));
    }

    private void RunFrom(Creature c, uint tick, Vector2 threat)
    {
        // One that is dazed stays so, and runs afterwards.
        bool dazed = c.Trail.Latest.Stance == Stance.Stunned && tick < c.Busy;
        (c.Mood, c.Threat, c.Until, c.StrikeAt, c.RushesUntil) = (Mood.Fleeing, threat, (dazed ? c.Busy : tick) + FleeTicks, 0, 0);
        (c.ClosesSince, c.Combo, c.Feints) = (0, 0, false);
        _fighting.Remove(c);
        if (dazed)
            return;
        (c.Busy, c.High) = (0, HeightOf(c, tick));
        var here = c.Trail.At(tick);
        Flee(c, tick, here, here == threat ? Vector2.UnitX : Vector2.Normalize(here - threat));
    }

    /// <param name="quick">For a blow right after another.</param>
    private void Ready(Creature c, uint tick, Vector2 here, in Person prey, bool quick = false)
    {
        (c.Lands, c.Reached) = (false, tick);
        c.ClosesSince = 0;
        c.Strike = StrikeOf(c, quick);
        c.StrikeAt = tick + Math.Max(1, (uint)(c.Rules.Attack!.Ready * (quick ? 0.7f : c.Feints ? 0.6f : 1f) * (c.Strike == Strike.Overhead ? 1.4f : 1f) * SimConfig.TickRate));
        c.Struck.Clear();
        _fighting.Add(c);
        Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat), Stance.Readies) with { Strike = c.Strike });
    }

    /// <summary>What someone has in their hands. Without this everyone has a blade.</summary>
    internal Func<Creature, FindSort>? Wields { get; set; }
    /// <summary>How much further people get with a thrust, and how much harder they hit from above.</summary>
    internal const float SpearFurther = 0.4f, OverheadDamage = 1.4f;

    /// <summary>People choose how they strike, mostly the way their weapon was made for. Whoever goes on striking does it from side to side.</summary>
    private Strike StrikeOf(Creature c, bool quick)
    {
        // From above, a bite that no guard stops, or both arms from side to side
        if (c.Rules.Kind == CreatureKind.Mimic)
            return _random.NextSingle() < 0.45f ? Strike.Overhead : Strike.Slash;
        if (!IsPerson(c) || c.Rules.Attack!.Range > 0f)
            return Strike.Slash;
        if (quick)
            return c.Strike == Strike.Slash ? Strike.Backslash : Strike.Slash;
        var best = c.Rules.Kind == CreatureKind.Chief ? FindSort.Club : Wields?.Invoke(c) ?? FindSort.Blade;
        var (thrusts, above) = best switch { FindSort.Spear => (0.65f, 0.15f), FindSort.Club => (0.1f, 0.45f), _ => (0.25f, 0.2f) };
        float roll = _random.NextSingle();
        return roll < thrusts ? Strike.Thrust : roll < thrusts + above ? Strike.Overhead : Strike.Slash;
    }

    private void Drop(Creature c, uint tick, Vector2 here, in Person? onto)
    {
        (c.Mood, c.Reached, c.Nearest, c.StrikeAt) = (Mood.Hunting, tick, float.MaxValue, tick + Leg.DropTicks);
        c.Lands = true;
        c.Struck.Clear();
        _fighting.Add(c);
        Vector2 to = onto?.Flat - here ?? default;
        float length = to.Length() is > 0.1f and var far ? Clear(c, here, to / far, MathF.Min(far, Below)) : 0f;
        Go(c, length > 0.1f ? Leg.Between(tick, here, here + to / to.Length() * length, length * SimConfig.TickRate / Leg.DropTicks + 0.05f, Stance.Drops)
            : Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Drops));
    }

    // --- Blows ----------------------------------------------------------------------------------

    /// <summary>Carries out the blows that are due in this very tick.</summary>
    private void Fight(uint tick, IReadOnlyList<Person> people)
    {
        if (_fighting.Count == 0)
            return;
        foreach (var c in _fighting.ToList())
        {
            var here = c.Trail.At(tick);
            c.High = HeightOf(c, tick);
            if (c.StrikeAt != 0 && tick >= c.StrikeAt)
            {
                c.StrikeAt = 0;
                if (c.Feints)
                {
                    // It only wanted to see what they would do. The real one comes in a moment.
                    (c.Feints, c.Busy, c.NextStrike, c.ClosesSince) = (false, tick + (uint)_random.Next(5, 14), 0, tick);
                    _fighting.Remove(c);
                    Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing));
                    continue;
                }
                if (c.Rules.Kind is CreatureKind.Boar or CreatureKind.Wolf or CreatureKind.Cat or CreatureKind.Snapper)
                    Rush(c, tick, here, Find(people, c.Prey));
                else
                {
                    // Someone with a bow follows people with it.
                    float facing = c.Rules.Attack!.Range > 0f && Find(people, c.Prey) is { } aimed ? Leg.FacingTo(here, aimed.Flat) : c.Trail.Latest.Facing;
                    Go(c, Leg.Standing(tick, here, facing, Stance.Strikes) with { Strike = c.Strike });
                    Strikes?.Invoke(c);
                    // Unless that blow was turned back on it.
                    if (c.Trail.Latest.Stance == Stance.Strikes)
                        c.Busy = tick + (c.Combo > 0 ? ComboTicks : RestTicks(c));
                    if (IsPerson(c))
                        c.NextStrike = c.Busy + (uint)_random.Next(15, 55);
                    _fighting.Remove(c);
                }
            }
            if (c.RushesUntil == 0)
                continue;
            if (tick < c.RushesUntil && ShutOut(c, tick, here, 3))
                (c.RushesUntil, c.RunsIntoSomething) = (tick, c.Rules.Kind == CreatureKind.Boar);
            Strikes?.Invoke(c);
            if (c.RushesUntil == 0 || tick < c.RushesUntil)
                continue;
            (c.RushesUntil, c.Reached) = (0, tick);
            _fighting.Remove(c);
            if (c.RunsIntoSomething)
                Stun(c, tick, 90);
            else
            {
                c.Busy = tick + RestTicks(c);
                Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing, Stance.Rests));
            }
            c.Leaves = c.Rules.Kind == CreatureKind.Cat;
            c.NextStrike = c.Busy + (uint)_random.Next(40, 100);
        }
    }

    /// <summary>How long a blow takes that another one follows.</summary>
    private const uint ComboTicks = 11;
    private static uint RestTicks(Creature c) => Math.Max(1, (uint)(c.Rules.Attack!.Rest * SimConfig.TickRate));

    /// <summary>In a straight line at where someone is now. Whoever steps aside in time is missed.</summary>
    /// <summary>How much further a boar reaches with its tusks when it has no room to charge.</summary>
    internal const float ThrustReach = 0.3f;

    private void Rush(Creature c, uint tick, Vector2 here, Person? prey)
    {
        bool boar = c.Rules.Kind == CreatureKind.Boar, cat = c.Rules.Kind == CreatureKind.Cat;
        (float sin, float cos) = MathF.SinCos(c.Trail.Latest.Facing);
        Vector2 direction = new(-sin, -cos);
        float length = 4f;
        if (prey?.Flat - here is { } to && to.Length() is > 0.1f and var distance)
            (direction, length) = (to / distance, boar ? distance + 5f : Math.Clamp(distance - 0.6f, 0.5f, cat ? PounceFrom : 5f));
        float clear = Clear(c, here, direction, length);
        var leg = Leg.Between(tick, here, here + direction * clear, boar ? c.Rules.Flee : cat ? PounceSpeed : LungeSpeed, Stance.Strikes);
        // Only a boar is fast enough to hurt itself, and not on every little slope.
        c.RunsIntoSomething = boar && clear < length - 1f;
        c.Thrusts = boar && clear < 0.3f;
        c.RushesUntil = tick + Math.Max(1, (uint)MathF.Ceiling(leg.Ticks));
        Go(c, clear > 0.05f ? leg : Leg.Standing(tick, here, Leg.FacingTo(here, here + direction), Stance.Strikes));
    }

    /// <summary>It can't do anything for a while.</summary>
    public void Stun(Creature c, uint tick, uint ticks)
    {
        if (!_all.ContainsKey(c.Id))
            return;
        c.High = HeightOf(c, tick);
        (c.StrikeAt, c.RushesUntil, c.Busy, c.Combo, c.Feints) = (0, 0, tick + ticks, 0, false);
        _fighting.Remove(c);
        Go(c, Leg.Standing(tick, c.Trail.At(tick), c.Trail.Latest.Facing, Stance.Stunned));
    }

    /// <summary>Throws it back as far as nothing is in the way. It needs a moment to get up again.</summary>
    public void Shove(Creature c, uint tick, Vector2 direction, float distance)
    {
        Stun(c, tick, 40);
        if (!_all.ContainsKey(c.Id) || direction.LengthSquared() < 1e-4f)
            return;
        var here = c.Trail.At(tick);
        Vector2 way = Vector2.Normalize(direction);
        if (Clear(c, here, way, distance) is > 0.1f and var clear)
            Go(c, Leg.Between(tick, here, here + way * clear, 12f, Stance.Stunned));
    }

    /// <summary>
    /// A blow pushes it back a little, and it needs a moment to find its feet. That doesn't keep it from a blow of its own that is on its way,
    /// and doesn't happen over and over. Nothing moves the largest.
    /// </summary>
    public void Reel(Creature c, uint tick, Vector2 direction, in StrikeWay by)
    {
        if (!_all.ContainsKey(c.Id) || c.Rules.Attack is not { Breaks: false } || c.StrikeAt != 0 || c.RushesUntil != 0 || c.Asleep || c.Mood != Mood.Hunting || tick < c.NextReel || c.Trail.Latest.Stance is Stance.Drops or Stance.Hangs)
            return;
        c.NextReel = tick + 40;
        c.High = HeightOf(c, tick);
        var here = c.Trail.At(tick);
        uint ticks = by.Reels + 4u;
        (c.Busy, c.Combo) = (Math.Max(c.Busy, tick + ticks), 0);
        Vector2 way = direction.LengthSquared() > 1e-4f ? Vector2.Normalize(direction) : default;
        float clear = way == default ? 0f : Clear(c, here, way, by.Shove * 0.17f);
        Go(c, (clear > 0.1f ? Leg.Between(tick, here, here + way * clear, by.Shove, Stance.Stunned) : Leg.Standing(tick, here, 0f, Stance.Stunned)) with { Facing = c.Trail.Latest.Facing });
    }

    /// <summary>Whether its claws, or its shield, are between it and someone.</summary>
    public static bool Guards(Creature c, Vector2 from, double tick)
    {
        if (c.Rules.Kind is not (CreatureKind.Scorpion or CreatureKind.Chief) || c.Trail.LegAt(tick) is not { Stance: Stance.Guards or Stance.Warns or Stance.Readies } leg || c.Rules.Kind == CreatureKind.Chief && leg.Stance != Stance.Guards)
            return false;
        Vector2 to = from - leg.At(tick);
        (float sin, float cos) = MathF.SinCos(leg.Facing);
        return Vector2.Dot(to, new Vector2(-sin, -cos)) >= CombatRules.GuardCos * to.Length();
    }

    /// <summary>Someone hurt it. It goes after them, or runs if it can't get at them.</summary>
    /// <param name="heavy">Whether the blow was hard enough to spoil what it was about to do.</param>
    public void Provoke(Creature c, in Person by, bool heavy, uint tick)
    {
        if (c.Rules.Attack is not { } attack || !_all.ContainsKey(c.Id))
            return;
        c.Angry = true;
        c.Asleep = false;
        if ((_temper == Temper.Skittish || Leaderless) && !IsMimic(c.Rules.Kind) && c is { Band: null, Cave: 0, Penned: 0f, Cursed: false })
        {
            RunFrom(c, tick, by.Flat);
            return;
        }
        c.High = HeightOf(c, tick);
        var here = c.Trail.At(tick);
        // Whoever hits them can be got at.
        if (!by.Elsewhere)
            c.Band?.Shuns.Remove(by.Id);
        if (c.Band is { Greedy: true } greedy)
        {
            greedy.Paid.Remove(by.Id);
            greedy.Foes.Add(by.Id);
        }
        if (attack.PackLeast > 1 && Mates(c) == 0)
        {
            RunFrom(c, tick, by.Flat);
            return;
        }
        if (heavy && c.StrikeAt != 0 && c.Trail.Latest.Stance == Stance.Readies && !attack.Breaks && tick >= c.NextStun)
        {
            // Not over and over, or it would never get to do anything.
            c.NextStun = tick + 5 * SimConfig.TickRate;
            Stun(c, tick, 30);
        }
        bool reachable = !by.Safe && Attainable(c, by) && Vector2.Distance(by.Flat, here) < (IsPerson(c) && c.Band!.Kind != BandKind.Gunners ? RageChase : ChaseOf(c));
        // It had no time to look while it was striking.
        if (reachable && CanGetAt(c, here, by))
            c.Reached = tick;
        if (c.Mood == Mood.Hunting && c.Prey == by.Id && tick - c.Reached > 2 * SimConfig.TickRate)
            reachable = false;
        // A crew stays at its posts while someone shoots at it from elsewhere.
        if (!reachable && c.Band?.Kind is BandKind.Crew or BandKind.Gunners)
            return;
        if (!reachable)
        {
            // One on the ceiling has to come down first.
            if (c.Cave != 0 && c.Mood == Mood.Calm)
                Drop(c, tick, here, null);
            else if (c.Trail.Latest.Stance != Stance.Drops)
                RunFrom(c, tick, by.Flat);
            return;
        }
        if (c.Mood is Mood.Hunting or Mood.Fleeing)
        {
            if (c.Band != null)
                c.Band.Seen[by.Id] = (by.Flat, tick);
            Enrage(c, by);
            return;
        }
        if (c.Cave != 0)
        {
            c.Prey = by.Id;
            Drop(c, tick, here, by);
        }
        else
        {
            Rouse(c, by, tick, here);
            Enrage(c, by);
        }
    }
}
