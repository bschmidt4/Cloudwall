using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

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
        public bool AtPost(uint tick) => Mood == Mood.Calm && tick >= Busy && Vector2.Distance(Trail.At(tick), Home) < 0.8f && !(MathF.Abs(High - HomeHigh) > 1f);
        /// <summary>How high the deck is at its post, which is always the highest there.</summary>
        internal float HomeHigh = float.NaN;
    }

    public enum BandKind : byte
    {
        Camp, Ambush, Robbers,
        /// <summary>A single animal that is stronger than others.</summary>
        Beast,
        /// <summary>Those who fly a ship. Each has a post.</summary>
        Crew,
        /// <summary>Those who took over the buildings of an island. They stay near its square.</summary>
        Garrison,
        /// <summary>Warriors who fight strangers one after the other, while the others watch. Their chief comes last.</summary>
        Order,
        /// <summary>Those who fire the guns of an island. Each stays at theirs, and only fights whoever comes up to them.</summary>
        Gunners,
    }

    /// <param name="size">For a camp, 0 to 2. For a garrison, how many meters around its middle they stand.</param>
    /// <param name="strength">How many times as strong they are, or null if that goes by the place.</param>
    public sealed partial class Band(BandKind kind, int size, IReadOnlyList<CreatureRules> crew, float? strength = null)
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
        /// <summary>What all of them look like, and how many of them there have been. On islands they look like those who live there.</summary>
        internal uint Look = Caravan.Any(Biome.Void, Random.Shared);
        private byte _numbers;
        internal byte NextNumber() => _numbers++;
        /// <summary>Others came since someone last asked.</summary>
        public bool Fresh { get; set; } = true;
        /// <summary>It won't come back once it is over.</summary>
        internal bool Once;
        /// <summary>They sleep, as long as nobody wakes them.</summary>
        internal bool Sleeps;
        /// <summary>They only fight whoever hurts them.</summary>
        internal bool Peaceful;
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
        internal float Radius => Kind switch { BandKind.Camp => CampPlan.RadiusOf(Size), BandKind.Robbers => 5f, BandKind.Garrison or BandKind.Order => Size, _ => 0f };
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
            var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (0, 0), Leg.Standing(tick, at, faces), strength) { Band = band, Frame = frame, Faces = faces, Look = band.Look, Number = band.NextNumber() };
            _all[c.Id] = c;
            band.Living.Add(c);
        }
        return band;
    }

    /// <summary>Puts someone behind each gun of an island.</summary>
    internal Band ManGuns(IReadOnlyList<(CreatureRules Kind, Vector2 At, float Faces)> posts, uint tick, float strength, bool peaceful, bool sleeps)
    {
        var band = new Band(BandKind.Gunners, 0, [.. posts.Select(p => p.Kind)], strength) { At = posts[0].At, Once = true, Appeared = true, Fresh = false, Peaceful = peaceful, Sleeps = sleeps };
        band.Waiting.Clear();
        foreach (var (kind, at, faces) in posts)
        {
            var (id, size) = Next(kind);
            var c = new Creature(id, kind, (0, 0), Leg.Standing(tick, at, faces), strength * Islanders.MightOf(size)) { Band = band, Frame = frame, Faces = faces, Works = true, Size = size, Look = LookIn(band), Number = band.NextNumber() };
            _all[c.Id] = c;
            band.Living.Add(c);
        }
        _bands.Add(band);
        return band;
    }

    /// <summary>How close someone has to come to a gun before those behind it care, and how far they go for it.</summary>
    private const float GunnersMind = 4.2f;

    /// <summary>One more joins a crew, with a jump if that is how they get there.</summary>
    internal Creature Recruit(Band band, CreatureRules kind, Vector2 at, float faces, uint tick, float strength, int health, Stance stance = Stance.Free, uint look = 0, byte number = 0)
    {
        var leg = Leg.Standing(tick, at, faces, stance);
        var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (0, 0), deck?.GroundAt(at.X, at.Y) is { } high && !float.IsNaN(high) ? leg.OnDeck(high) : leg, strength) { Band = band, Frame = frame, Faces = faces, Look = look != 0 ? look : band.Look, Number = look != 0 ? number : band.NextNumber() };
        c.Health = Math.Clamp(health, 1, c.Most);
        c.Busy = stance == Stance.Drops ? tick + Leg.DropTicks : 0;
        _all[c.Id] = c;
        band.Living.Add(c);
        return c;
    }

    /// <summary>On an island they look like those who live there.</summary>
    private uint LookIn(Band band) => island != null ? 0 : band.Look;

    /// <summary>One of a crew leaves this ship for another.</summary>
    internal void Dispatch(Creature c, uint tick) => Remove(c, killed: false, tick);

    /// <summary>One of a crew takes over another post.</summary>
    internal static void Post(Creature c, Vector2 at, float faces, bool works) => (c.Home, c.Faces, c.Works) = (at, faces, works);

    /// <summary>Kills those who have nothing left to stand on.</summary>
    internal void DropOff(uint tick)
    {
        foreach (var c in _all.Values.Where(c => float.IsNaN(PositionOf(c, tick).Y)).ToList())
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
        // Others than before
        if (band.BackAt != 0)
            band.Look = Caravan.Any(Biome.Void, Random.Shared);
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
                for (int tries = 0; tries < 120; tries++)
                {
                    (float sin, float cos) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
                    at = band.At + new Vector2(sin, cos) * (2.4f + _random.NextSingle() * (band.Radius - 3.6f));
                    if (CanStand(at, null, out float height, tall: Tallest) && MathF.Abs(height - ground) < 2.5f)
                        break;
                }
            float strength = band.Strength ?? 1f + (rules.Danger?.Stronger ?? 0f) * DangerAt(at);
            var (id, size) = Next(kind);
            var c = new Creature(id, kind, (0, 0), Leg.Standing(tick, at, Leg.FacingTo(at, band.At), band.Kind == BandKind.Ambush ? Stance.Lurks : Stance.Free), strength * Islanders.MightOf(size)) { Band = band, Frame = frame, Size = size, Look = LookIn(band), Number = band.NextNumber() };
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
            if (band.Kind != BandKind.Crew)
                band.Waiting.Add(c.Rules);
            return;
        }
        float minutes = band.Kind == BandKind.Camp ? _bandits?.Camps.ReturnMinutes ?? 1f : _bandits?.Ambushes.ReturnMinutes ?? 1f;
        // Leaving one alive must not be a way to have the others back sooner.
        band.FullAt = tick + Math.Max(1, (uint)(minutes * 60f * SimConfig.TickRate));
        Falter(band, c, tick);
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
        if (mans)
            foreach (var p in people)
                if (p is { Elsewhere: false, Safe: false, Glides: false } && !band.IsShunned(p.Id, tick) && (!p.Sneaks || Discovers(c, here, p)))
                {
                    // Someone is aboard. That is everyone's business, whatever they were doing.
                    Rouse(c, p, tick, here);
                    return;
                }
        if (band.Sleeps && Dozes(c, band, tick, here, people))
            return;
        if (band.Kind == BandKind.Gunners)
        {
            foreach (var p in people)
                if (!band.Peaceful && p is { Safe: false, Glides: false } && (p.Sneaks ? Seems(c, here, p) : Vector2.Distance(p.Flat, here)) < GunnersMind && IsLevel(c, here, p))
                {
                    Rouse(c, p, tick, here);
                    return;
                }
            if (Vector2.Distance(here, c.Home) <= 0.5f)
                KeepWatch(c, tick, here);
            else if (c.Trail.Latest.Over(tick))
                Head(c, tick, here, AngleFrom(here, c.Home), c.Rules.Flee * 0.6f, Vector2.Distance(here, c.Home));
            return;
        }
        if (band.Hides && Hidden(c, tick, here, people))
            return;
        if (band.Greedy && tick >= c.NextStrike && Asks(c, band, tick, here, people))
            return;
        if (band.Kind == BandKind.Order && Stands(c, band, tick, here))
            return;
        if (tick >= c.NextStrike && Notices(c, here, people, waits ? _bandits?.Ambushes.Notice ?? c.Rules.Alarm : c.Rules.Alarm * (band.Kind == BandKind.Order ? Challenge : night ? c.Rules.Attack!.AtNight : 1f)) is { } near && Cares(c, near, tick))
        {
            if (waits)
            {
                Rouse(c, near, tick, here);
                return;
            }
            (c.Prey, c.Mood, c.Busy) = (near.Id, Mood.Warning, tick + WarnTicks);
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, near.Flat), Stance.Warns));
            return;
        }
        bool camps = band.Kind is BandKind.Camp or BandKind.Robbers or BandKind.Garrison or BandKind.Order;
        float far = camps ? MathF.Max(0f, Vector2.Distance(here, band.At) - Grounds(band)) : Vector2.Distance(here, c.Home);
        // On another deck, right below its post for example
        if (mans && (c.HomeHigh = OnGround(c.Home).Y) is var post && MathF.Abs(c.High - post) > 1f)
            far += 1f;
        if (far > (waits ? 1f : mans ? 0.5f : camps ? 0f : 6f))
        {
            far = Vector2.Distance(here, c.Home);
            c.Errand = 0;
            if (mans && GoAround(c, tick, here, c.Home, c.HomeHigh, c.Rules.Flee * 0.75f, c.Home))
                return;
            if (c.Trail.Latest.Over(tick))
                Head(c, tick, here, MathF.Atan2(c.Home.Y - here.Y, c.Home.X - here.X), c.Rules.Flee * 0.6f, MathF.Min(8f, far));
        }
        else if (mans)
            KeepWatch(c, tick, here);
        else if (camps)
            LiveInCamp(c, band, tick, here, people);
        else if (!waits)
            Wander(c, tick, here);
        else if (c.Trail.Latest.Over(tick) && c.Trail.Latest.Stance != Stance.Lurks)
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, band.At), Stance.Lurks));
    }

    /// <summary>From how many times as far as usual warriors come toward someone.</summary>
    private const float Challenge = 2f;

    /// <summary>Whether it is not the turn of one of the warriors, who then watches the one who fights.</summary>
    private bool Stands(Creature c, Band band, uint tick, Vector2 here)
    {
        var fights = band.Members.FirstOrDefault(o => o != c && o.Mood != Mood.Calm);
        if (fights == null)
            return c.Rules.Kind == CreatureKind.Chief && band.Members.Any(o => o.Rules.Kind != CreatureKind.Chief) && KeepsOut(c, tick, here);
        var there = fights.Trail.At(tick);
        if (Vector2.Distance(here, there) < 4f)
            Head(c, tick, here, MathF.Atan2(here.Y - there.Y, here.X - there.X), c.Rules.Walk, 2.5f);
        else if (c.Trail.Latest.Over(tick))
            Eye(c, tick, here, there);
        c.Errand = 0;
        return true;
    }

    private bool KeepsOut(Creature c, uint tick, Vector2 here)
    {
        Wander(c, tick, here);
        return true;
    }

    /// <summary>Whom one of a band goes for: still the same, unless they are gone or someone else is much closer.</summary>
    private void Choose(Creature c, Vector2 here, IReadOnlyList<Person> people, uint tick)
    {
        float chase = ChaseOf(c);
        bool Fits(in Person p) => !p.Safe && Minds(c, p) && Cares(c, p, tick) && p.Cave == c.Cave && Vector2.Distance(p.Flat, c.Home) <= chase;
        // Whoever is aboard comes before everyone on another ship.
        float Far(in Person p) => Vector2.Distance(p.Flat, here) + (p.Elsewhere ? 1000f : 0f);
        float limit = Find(people, c.Prey) is { } prey && Fits(prey) ? Vector2.Distance(prey.Flat, here) * 0.5f + (prey.Elsewhere ? 1000f : 0f) : c.Rules.Alarm * 1.5f + (c.Band?.Kind == BandKind.Crew ? 1000f : 0f);
        foreach (var p in people)
            if (p.Id != c.Prey && !p.Glides && Fits(p) && Far(p) is var distance && distance < limit)
                (c.Prey, c.Reached, c.Nearest, limit) = (p.Id, tick, distance, distance);
    }

    /// <summary>Whether they go for someone aboard. Whom nobody could get at only matters to those with a bow who see them.</summary>
    private bool Cares(Creature c, in Person p, uint tick) => p.Elsewhere || c.Band?.IsShunned(p.Id, tick) != true || Shoots(c) && SeesPerson(c, c.Trail.At(tick), p);

    /// <summary>Only those with a bow care about people who aren't on the same deck.</summary>
    private static bool Minds(Creature c, in Person p) => c.Band?.Paid.Contains(p.Id) != true && (!p.Elsewhere || c.Rules.Attack!.Range > 0f && !c.Works);

    /// <summary>From how high up someone shoots. On a ship they stretch, to get over the half walls.</summary>
    public static float ShootsFrom(Creature c) => c.Band?.Kind == BandKind.Crew ? 1.75f : 1.4f * c.Size;

    /// <summary>Whether an arrow would get to someone.</summary>
    private bool SeesPerson(Creature c, Vector2 here, in Person p) => !(Shields ?? wall)(OnGround(here, c) + new Vector3(0f, ShootsFrom(c), 0f), p.At + new Vector3(0f, 1.1f, 0f));

    private float ChaseOf(Creature c) => c.Band?.Kind == BandKind.Gunners ? GunnersMind + 1.5f : c.Enraged ? RageChase : c.Rules.Attack!.Chase * (c.Band != null ? 1f : _temper == Temper.Territorial ? 0.4f : Tireless(_now) ? 4f : 1f);

    /// <summary>Nobody just stands there while someone out of their usual reach shoots them one by one. Call once they are after someone, as they forget it when they give up.</summary>
    private void Enrage(Creature c, in Person by)
    {
        if (IsPerson(c) && Vector2.Distance(by.Flat, c.Home) > c.Rules.Attack!.Chase * 0.8f)
            foreach (var other in c.Band!.Members)
                other.Enraged |= other.Mood == Mood.Hunting;
    }
}
