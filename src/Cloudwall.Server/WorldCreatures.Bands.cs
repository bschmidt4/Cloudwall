using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Hostile people, who are always together with others: in a camp, in wait beside a road, or with what they stole. While nobody is
/// near they are only a list of who is still alive.
/// </summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>Whom it belongs to, or null for an ordinary animal.</summary>
        public Band? Band { get; internal init; }
        /// <summary>When it began to go in for a blow, or 0 while it leaves that to others.</summary>
        internal uint ClosesSince;
        /// <summary>Someone hurt one of them from afar, so they come after whoever it was much further than usual.</summary>
        internal bool Enraged;
        /// <summary>For one of a crew: which way they look at their post.</summary>
        internal float Faces;
        /// <summary>For one of a crew: at the helm or a cannon. They leave those on other ships to the rest.</summary>
        internal bool Works;
        /// <summary>Whether they are at their post and have nothing else to do.</summary>
        public bool AtPost(uint tick) => Mood == Mood.Calm && tick >= Busy && Vector2.Distance(Trail.At(tick), Home) < 0.8f;
    }

    public enum BandKind : byte
    {
        Camp, Ambush, Robbers,
        /// <summary>A single animal that is stronger than others.</summary>
        Beast,
        /// <summary>Those who fly a ship. Each has a post.</summary>
        Crew,
    }

    /// <param name="size">For a camp, 0 to 2.</param>
    /// <param name="strength">How many times as strong they are, or null if that goes by the place.</param>
    public sealed class Band(BandKind kind, int size, IReadOnlyList<CreatureRules> crew, float? strength = null)
    {
        public readonly BandKind Kind = kind;
        public readonly int Size = size;
        internal IReadOnlyList<CreatureRules> Crew = crew;
        internal readonly float? Strength = strength;
        public Vector2 At { get; internal set; }
        public float Turn { get; internal set; }
        /// <summary>Those who are alive while nobody is near.</summary>
        internal readonly List<CreatureRules> Waiting = [.. crew];
        private readonly List<Creature> _members = [];
        internal List<Creature> Living => _members;
        public IReadOnlyList<Creature> Members => _members;
        /// <summary>Whether someone is near enough for them to be there.</summary>
        public bool Appeared { get; internal set; }
        /// <summary>When others take their place, or 0 while some of them are alive.</summary>
        public uint BackAt { get; internal set; }
        public bool Beaten => BackAt != 0;
        /// <summary>Others came since someone last asked.</summary>
        public bool Fresh { get; set; } = true;
        /// <summary>It won't come back once it is over.</summary>
        internal bool Once;
        /// <summary>For an ambush: whether no place was found for it yet, and when they look for another one.</summary>
        internal bool Lost;
        public bool IsLost => Lost;
        /// <summary>For an ambush: where each of them hides.</summary>
        internal Vector2[] Hideouts = [];
        internal uint MovesAt;
        /// <summary>When others take the place of the dead, while some are still alive.</summary>
        internal uint FullAt;
        /// <summary>What stands there, where everything is at a height of 0.</summary>
        internal IReadOnlyList<(ObjectForm Form, ObjectPose Pose)> Solid = [];

        /// <summary>What belongs there, measured from its middle.</summary>
        public List<(ObjectForm Form, Vector2 At, float Yaw)> Things => Kind switch { BandKind.Camp => CampPlan.Of(Size, Turn), BandKind.Robbers => CampPlan.Halt(Turn), _ => [] };
        internal float Radius => Kind switch { BandKind.Camp => CampPlan.RadiusOf(Size), BandKind.Robbers => 5f, _ => 0f };
    }

    /// <summary>How far from their camp they go after whoever shot at them from out of reach. People have to stay near enough that nobody vanishes meanwhile.</summary>
    private const float RageChase = 160f;
    /// <summary>Ambushes stay this far from camps, and from each other.</summary>
    private const float FromCamps = 90f, FromAmbushes = 250f;
    /// <summary>With more of them than this, two attack someone at the same time instead of one.</summary>
    private const int ManyFighters = 6;
    private const uint CloseTicks = 4 * SimConfig.TickRate;
    private const float BrawlRing = 3.4f, TooCloseToShoot = 5f;

    private readonly List<Band> _bands = [];
    private BanditRules? _bandits;

    public IReadOnlyList<Band> Bands => _bands;
    /// <summary>Someone came near a band, or everyone left it.</summary>
    public event Action<Band>? Came, Went;
    /// <summary>The last one of a band was killed.</summary>
    public event Action<Band>? Beaten;
    /// <summary>Whether people have built this close to a place.</summary>
    public Func<Vector2, float, bool>? Settled { get; set; }
    /// <summary>Whether an arrow that is shot from one place at another would hit something on its way, such as a hill, a tree or a tent. Without it only walls count.</summary>
    public Func<Vector3, Vector3, bool>? Shields { get; set; }
    /// <summary>Players who build this close to a camp or ambush keep others from coming there.</summary>
    private const float Homestead = 40f;

    /// <summary>From now on there are camps, and some lie in wait beside the roads.</summary>
    public void SettleBands(RoadMap roads, BanditRules bandits)
    {
        if (tame)
            return;
        (_roads, _bandits) = (roads, bandits);
        foreach (var site in roads.Camps)
            _bands.Add(new Band(BandKind.Camp, site.Size, bandits.Of(bandits.Camps.Sizes[site.Size])) { At = site.At, Turn = site.Turn });
        for (int i = 0; i < bandits.Ambushes.Count && roads.Ways.Count > 0; i++)
            _bands.Add(new Band(BandKind.Ambush, 0, []) { Lost = true });
        foreach (var band in _bands)
            Furnish(band);
    }

    /// <summary>Lets some come to a place, once.</summary>
    /// <param name="now">Whether they are there at once, even before someone's eyes.</param>
    public Band Gather(BandKind kind, Vector2 at, float turn, IReadOnlyList<CreatureRules> crew, uint tick, float? strength = null, int size = 0, bool now = false)
    {
        var band = new Band(kind, size, crew, strength) { At = at, Turn = turn, Once = true };
        _bands.Add(band);
        Furnish(band);
        if (now)
            Appear(band, tick);
        return band;
    }

    /// <summary>Puts a crew on the deck.</summary>
    /// <param name="posts">Where each of them belongs, and which way they look there.</param>
    internal Band Man(IReadOnlyList<(CreatureRules Kind, Vector2 At, float Faces)> posts, uint tick, float strength)
    {
        var band = new Band(BandKind.Crew, 0, [.. posts.Select(p => p.Kind)], strength) { Once = true, Appeared = true, Fresh = false };
        band.Waiting.Clear();
        foreach (var (kind, at, faces) in posts)
        {
            var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (0, 0), Leg.Standing(tick, at, faces), strength) { Band = band, Frame = frame, Faces = faces };
            _all[c.Id] = c;
            band.Living.Add(c);
        }
        return band;
    }

    /// <summary>One of a crew takes over another post.</summary>
    internal static void Post(Creature c, Vector2 at, float faces, bool works) => (c.Home, c.Faces, c.Works) = (at, faces, works);

    /// <summary>Kills those who have nothing left to stand on.</summary>
    internal void DropOff(uint tick)
    {
        foreach (var c in _all.Values.Where(c => float.IsNaN(OnGround(c.Trail.At(tick)).Y)).ToList())
            Remove(c, killed: true, tick);
    }

    private static void Furnish(Band band) =>
        band.Solid = [.. band.Things.Select(t => (t.Form, new ObjectPose(new Vector3(band.At.X + t.At.X, 0f, band.At.Y + t.At.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, t.Yaw))))];

    /// <summary>A band that came only once is over.</summary>
    public void Dismiss(Band band, uint tick)
    {
        if (!_bands.Remove(band))
            return;
        Vanish(band, tick);
    }

    private void Vanish(Band band, uint tick)
    {
        foreach (var c in band.Living.ToList())
            Remove(c, killed: false, tick);
        if (!band.Appeared)
            return;
        band.Appeared = false;
        Went?.Invoke(band);
    }

    private bool IsSettled(Band band) => Settled?.Invoke(band.At, Homestead) == true
        || band.Kind == BandKind.Camp && map.Cellars.Any(c => c.DistanceTo(band.At.X, band.At.Y) < CampPlan.RoomOf(band.Size) + 2f);

    /// <summary>Call once a second.</summary>
    private void UpdateBands(uint tick, IReadOnlyList<Vector3> people)
    {
        for (int i = 0; i < _bands.Count; i++)
        {
            var band = _bands[i];
            if (band.Appeared)
            {
                if (NearestTo(band.At, people).Distance > Forget && band.Members.All(c => NearestTo(c.Trail.At(tick), people).Distance > Forget))
                    Vanish(band, tick);
                continue;
            }
            float nearest = band.Lost ? float.MaxValue : NearestTo(band.At, people).Distance;
            if (nearest < Appears)
            {
                // Who is beaten is, but what stood there is still there, whatever has been built beside it. Only others don't come.
                if (band.Once || band.Beaten && tick < band.BackAt || !IsSettled(band))
                    Appear(band, tick);
                continue;
            }
            if (band.Once)
                continue;
            bool renews = band.Beaten ? tick >= band.BackAt : band.Waiting.Count < band.Crew.Count && tick >= band.FullAt;
            if (band.Kind == BandKind.Ambush && (renews || band.Lost || tick >= band.MovesAt))
                LieInWait(band, tick, people);
            else if (renews)
                Refill(band);
        }
    }

    private static void Refill(Band band)
    {
        band.Waiting.Clear();
        band.Waiting.AddRange(band.Crew);
        (band.BackAt, band.Fresh) = (0, true);
    }

    /// <summary>Looks for another place beside a road.</summary>
    private void LieInWait(Band band, uint tick, IReadOnlyList<Vector3> people)
    {
        var rules = _bandits!.Ambushes;
        band.Lost = true;
        band.Crew = _bandits.Of(rules.Crews[_random.Next(rules.Crews.Count)]);
        float all = _roads!.Ways.Sum(w => w.Length);
        for (int tries = 0; tries < 10; tries++)
        {
            float along = _random.NextSingle() * all;
            var way = _roads.Ways.FirstOrDefault(w => (along -= w.Length) <= 0f) ?? _roads.Ways[^1];
            along = Math.Clamp(along + way.Length, 0f, way.Length);
            var at = way.At(along);
            if (map.Land.Starts.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), at) < rules.FromStart) || NearestTo(at, people).Distance < Appears * 1.5f
                || _bands.Any(b => b != band && !b.Lost && Vector2.Distance(b.At, at) < (b.Kind == BandKind.Ambush ? FromAmbushes : FromCamps)))
                continue;
            var on = way.At(MathF.Min(along + 1f, way.Length)) - way.At(MathF.Max(0f, along - 1f));
            (band.At, band.Turn) = (at, MathF.Atan2(on.X, on.Y));
            if (IsSettled(band))
                continue;
            var hideouts = Enumerable.Range(0, band.Crew.Count).Select(i => Hideout(band, i)).OfType<Vector2>().ToArray();
            if (hideouts.Length < band.Crew.Count)
                continue;
            (band.Lost, band.Hideouts) = (false, hideouts);
            band.MovesAt = tick + (uint)(rules.ReturnMinutes * 60f * SimConfig.TickRate * (1f + _random.NextSingle()));
            Refill(band);
            return;
        }
    }

    /// <summary>A place beside the road for one of an ambush, on both sides in turn.</summary>
    private Vector2? Hideout(Band band, int number)
    {
        for (int tries = 0; tries < 12; tries++)
        {
            (float sin, float cos) = MathF.SinCos(band.Turn);
            Vector2 on = new(sin, cos), aside = new Vector2(cos, -sin) * ((number & 1) == 0 ? 1f : -1f);
            var at = band.At + on * ((number / 2 - 0.5f) * 2.5f + (_random.NextSingle() - 0.5f) * 3f) + aside * (5f + _random.NextSingle() * 3f);
            if (CanStand(at, null, out float height) && MathF.Abs(height - OnGround(band.At).Y) < 3f)
                return at;
        }
        return null;
    }

    private void Appear(Band band, uint tick)
    {
        band.Appeared = true;
        // An animal may have strayed here since.
        if (band.Radius > 0f)
            foreach (var c in _all.Values.Where(c => c is { Band: null, Party: null, Cave: 0 } && Vector2.Distance(c.Trail.At(tick), band.At) < band.Radius + 2f).ToList())
                Remove(c, killed: false, tick);
        // First, so that nobody ends up inside a tent.
        foreach (var kind in band.Waiting.ToList())
        {
            var at = band.At;
            float ground = OnGround(band.At).Y;
            if (band.Kind == BandKind.Ambush)
                at = band.Members.Count < band.Hideouts.Length && band.Hideouts[band.Members.Count] is var hideout && CanStand(hideout, null, out _) ? hideout : Hideout(band, band.Members.Count) ?? at;
            else if (band.Kind != BandKind.Beast)
                for (int tries = 0; tries < 40; tries++)
                {
                    (float sin, float cos) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
                    at = band.At + new Vector2(sin, cos) * (2.4f + _random.NextSingle() * (band.Radius - 3.6f));
                    if (CanStand(at, null, out float height) && MathF.Abs(height - ground) < 2.5f)
                        break;
                }
            float strength = band.Strength ?? 1f + (rules.Danger?.Stronger ?? 0f) * DangerAt(at);
            var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (0, 0), Leg.Standing(tick, at, Leg.FacingTo(at, band.At), band.Kind == BandKind.Ambush ? Stance.Lurks : Stance.Free), strength) { Band = band, Frame = frame };
            c.Until = tick + (uint)_random.Next(30, 200);
            _all[c.Id] = c;
            band.Living.Add(c);
        }
        band.Waiting.Clear();
        Came?.Invoke(band);
    }

    private void Lose(Band band, Creature c, bool killed, uint tick)
    {
        band.Living.Remove(c);
        if (!killed)
        {
            band.Waiting.Add(c.Rules);
            return;
        }
        float minutes = band.Kind == BandKind.Camp ? _bandits?.Camps.ReturnMinutes ?? 1f : _bandits?.Ambushes.ReturnMinutes ?? 1f;
        // Leaving one alive must not be a way to have the others back sooner.
        band.FullAt = tick + Math.Max(1, (uint)(minutes * 60f * SimConfig.TickRate));
        if (band.Members.Count + band.Waiting.Count > 0)
            return;
        band.BackAt = band.FullAt;
        Beaten?.Invoke(band);
    }

    /// <summary>Whether something that belongs to a camp is in the way of someone at a place.</summary>
    private bool InCamp(Vector2 at)
    {
        foreach (var band in _bands)
            if (band.Appeared && band.Solid.Count > 0 && Vector2.DistanceSquared(band.At, at) is var distance && distance < (band.Radius + 3f) * (band.Radius + 3f))
                foreach (var (form, pose) in band.Solid)
                    if (form.DistanceOutside(pose, new Vector3(at.X, 0.3f, at.Y)) < 0.45f)
                        return true;
        return false;
    }

    /// <summary>Animals don't live where people have their camp, even while nobody is near enough to see it.</summary>
    private bool NearCamp(Vector2 at) => _bands.Any(b => b.Kind is BandKind.Camp or BandKind.Robbers && Vector2.Distance(b.At, at) < b.Radius + 15f);

    // --- What they do ---------------------------------------------------------------------------

    private bool IsPerson(Creature c) => c.Band is { Kind: not BandKind.Beast };

    /// <summary>One that has nobody to fight. They stay around their fire, or hidden beside the road.</summary>
    private void Idle(Creature c, Band band, uint tick, Vector2 here, IReadOnlyList<Person> people, bool night)
    {
        bool waits = band.Kind == BandKind.Ambush, mans = band.Kind == BandKind.Crew;
        if (tick - c.CalmSince > HealTicks)
            c.Health = c.Most;
        if (tick >= c.NextStrike && Notices(c, here, people, waits ? _bandits?.Ambushes.Notice ?? c.Rules.Alarm : c.Rules.Alarm * (night ? c.Rules.Attack!.AtNight : 1f)) is { } near)
        {
            if (waits)
            {
                Rouse(c, near.Id, tick, here);
                return;
            }
            (c.Prey, c.Mood, c.Busy) = (near.Id, Mood.Warning, tick + WarnTicks);
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, near.Flat), Stance.Warns));
            return;
        }
        float far = Vector2.Distance(here, c.Home);
        if (far > (waits ? 1f : mans ? 0.5f : 6f))
        {
            if (c.Trail.Latest.Over(tick))
                Head(c, tick, here, MathF.Atan2(c.Home.Y - here.Y, c.Home.X - here.X), c.Rules.Flee * 0.6f, MathF.Min(8f, far));
        }
        else if (mans)
        {
            if (c.Trail.Latest.Over(tick) && MathF.Abs(MathF.IEEERemainder(c.Faces - c.Trail.Latest.Facing, MathF.Tau)) > 0.1f)
                Go(c, Leg.Standing(tick, here, c.Faces));
        }
        else if (!waits)
            Wander(c, tick, here);
        else if (c.Trail.Latest.Over(tick) && c.Trail.Latest.Stance != Stance.Lurks)
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, band.At), Stance.Lurks));
    }

    /// <summary>Whom one of a band goes for: still the same, unless they are gone or someone else is much closer.</summary>
    private void Choose(Creature c, Vector2 here, IReadOnlyList<Person> people, uint tick)
    {
        float chase = ChaseOf(c);
        bool Fits(in Person p) => !p.Safe && Minds(c, p) && p.Cave == c.Cave && Vector2.Distance(p.Flat, c.Home) <= chase;
        float limit = Find(people, c.Prey) is { } prey && Fits(prey) ? Vector2.Distance(prey.Flat, here) * 0.5f : c.Rules.Alarm * 1.5f;
        foreach (var p in people)
            if (p.Id != c.Prey && !p.Glides && Fits(p) && Vector2.Distance(p.Flat, here) is var distance && distance < limit)
                (c.Prey, c.Reached, c.Nearest, limit) = (p.Id, tick, distance, distance);
    }

    /// <summary>They stand around someone, and one after another goes in for a blow.</summary>
    private void Brawl(Creature c, uint tick, Vector2 here, in Person prey, float distance, bool level)
    {
        if (c.ClosesSince != 0 && tick - c.ClosesSince > CloseTicks)
            (c.ClosesSince, c.NextStrike) = (0, tick + (uint)_random.Next(20, 60));
        if (c.ClosesSince == 0 && tick >= c.NextStrike)
        {
            int busy = 0;
            foreach (var other in c.Band!.Members)
                busy += other != c && other.Prey == c.Prey && (other.ClosesSince != 0 || other.StrikeAt != 0) && other.Rules.Attack!.Range == 0f ? 1 : 0;
            if (busy < (c.Band.Members.Count > ManyFighters ? 2 : 1))
                c.ClosesSince = tick;
        }
        if (c.ClosesSince != 0)
        {
            float reach = c.Rules.Attack!.Reach;
            if (level && distance < reach * 0.85f && !WallBetween(here, prey.Flat, c.Cave))
                Ready(c, tick, here, prey);
            else
                Follow(c, tick, here, prey.Flat, reach * 0.6f, c.Rules.Flee, Stance.Free);
            return;
        }
        if (distance > BrawlRing + 2f)
        {
            Follow(c, tick, here, prey.Flat, BrawlRing, c.Rules.Flee, Stance.Free);
            return;
        }
        if (!c.Trail.Latest.Over(tick))
            return;
        float around = MathF.Atan2(here.Y - prey.At.Z, here.X - prey.At.X) + ((c.Id & 1) == 0 ? 0.6f : -0.6f);
        Vector2 to = prey.Flat + new Vector2(MathF.Cos(around), MathF.Sin(around)) * BrawlRing - here;
        Head(c, tick, here, MathF.Atan2(to.Y, to.X), c.Rules.Walk * 1.6f, MathF.Max(0.8f, to.Length()));
    }

    /// <summary>One with a bow keeps away from people, and shoots whenever nothing is in between.</summary>
    private void Snipe(Creature c, uint tick, Vector2 here, in Person prey, float distance)
    {
        bool sees = SeesPerson(c, here, prey);
        if (!sees || distance > c.Rules.Attack!.Range * 0.85f)
            Follow(c, tick, here, prey.Flat, sees ? c.Rules.Attack!.Range * 0.7f : 2f, c.Rules.Flee, Stance.Free);
        else if (tick >= c.NextStrike)
            Ready(c, tick, here, prey);
        else if (distance < TooCloseToShoot && here != prey.Flat)
        {
            if (c.Trail.Latest.Over(tick))
                Head(c, tick, here, MathF.Atan2(here.Y - prey.At.Z, here.X - prey.At.X), c.Rules.Flee * 0.75f, 5f);
        }
        else if (c.Trail.Latest.Over(tick) && MathF.Abs(MathF.IEEERemainder(Leg.FacingTo(here, prey.Flat) - c.Trail.Latest.Facing, MathF.Tau)) > 0.3f)
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, prey.Flat)));
    }

    /// <summary>Only those with a bow care about people who aren't on the same deck.</summary>
    private static bool Minds(Creature c, in Person p) => !p.Elsewhere || c.Rules.Attack!.Range > 0f && !c.Works;

    /// <summary>Whether an arrow would get to someone.</summary>
    private bool SeesPerson(Creature c, Vector2 here, in Person p) => !(Shields ?? wall)(OnGround(here, c.Cave) + new Vector3(0f, 1.4f, 0f), p.At + new Vector3(0f, 1.1f, 0f));

    private static float ChaseOf(Creature c) => c.Enraged ? RageChase : c.Rules.Attack!.Chase;

    /// <summary>Nobody just stands there while someone out of their usual reach shoots them one by one. Call once they are after someone, as they forget it when they give up.</summary>
    private void Enrage(Creature c, in Person by)
    {
        if (IsPerson(c) && Vector2.Distance(by.Flat, c.Home) > c.Rules.Attack!.Chase * 0.8f)
            foreach (var other in c.Band!.Members)
                other.Enraged |= other.Mood == Mood.Hunting;
    }
}
