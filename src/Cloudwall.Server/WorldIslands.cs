using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>
/// The islands that drift past the mainland. Each comes once, on a straight line, and is then gone for good. The larger it is, the longer
/// it stays. Some drift out of sight, and others break loose and fall. Large ones pass far out, where only mounts and ships get to.
/// </summary>
public sealed class WorldIslands
{
    /// <summary>How far apart two of them always stay.</summary>
    private const float Apart = 60f;
    /// <summary>For how many seconds one step of looking ahead counts.</summary>
    private const int LookAhead = 5;
    private const int LongestTrip = 16 * 3600;
    /// <summary>Those that fall in the end are so much slower that they would have stayed this many times as long.</summary>
    private const float FallsEarly = 1.6f;
    /// <summary>Nobody finds the world with an island that falls sooner than this, in seconds.</summary>
    private const float SoonestFall = 240f;
    /// <param name="LeavesAt">The tick from which on nobody gets home any more.</param>
    /// <param name="LostAt">The tick from which on nobody aboard is still alive.</param>
    public sealed record Island(MovingFrame Frame, ulong Secret, uint LeavesAt, uint LostAt, uint GoneAt)
    {
        public ushort Id => Frame.Id;
        public IslandShape Shape { get; } = IslandShape.Of(Frame.ShapeSeed, Frame.Radius);
        /// <summary>What was picked there.</summary>
        public GoneProps Gone { get; set; }
        /// <summary>Whether its chests were filled.</summary>
        public bool Stocked { get; set; }
        /// <summary>Whether its chests are known to stand where this version of the game wants them.</summary>
        public bool Arranged { get; set; }
        /// <summary>Whether something was put into its vault.</summary>
        public bool Vaulted { get; set; }
        public required IslandPuzzle Puzzle { get; init; }
    }

    private readonly LandMap _land;
    private readonly IslandRules _rules;
    private readonly Random _random;
    private readonly Dictionary<ushort, Island> _islands = [];
    private readonly Vector2[] _rim;
    /// <summary>How many places next to each other on the edge make one stretch, and a circle around all of each. Most of them are quickly ruled out.</summary>
    private const int Stretch = 64;
    private readonly (Vector2 Middle, float Wide)[] _stretches;
    private readonly float[] _rimHeight;
    /// <summary>Where someone can stand at each of those.</summary>
    private readonly Vector3[] _ledges;

    private readonly IReadOnlyList<PuzzleKind>? _kinds;
    private readonly IReadOnlyList<IslandTheme>? _themes;
    private Task<Island?>? _planned;
    private readonly bool _waits;
    private readonly float _poorestGlide;
    /// <summary>How many there are at once. A larger land has longer cliffs.</summary>
    private readonly int _wanted, _wantedFar;
    private readonly float _usualCliff;
    /// <summary>How far the farthest of the cliffs is from the middle of the land.</summary>
    private readonly float _farthest;

    public ushort NextId { get; private set; } = 1;
    public IReadOnlyDictionary<ushort, Island> All => _islands;

    /// <param name="poorestGlide">How far everyone gets for each meter down at the very least.</param>
    /// <param name="random">For tests, so that the same happens every time.</param>
    /// <param name="kinds">For checks: the puzzles that islands get, by turns.</param>
    /// <param name="themes">For checks: what they are about, by turns.</param>
    public WorldIslands(LandMap land, IslandRules rules, WorldChanges? saved, uint tick, float poorestGlide, Random? random = null, IReadOnlyList<PuzzleKind>? kinds = null, IReadOnlyList<IslandTheme>? themes = null)
    {
        (_kinds, _themes) = (kinds, themes);
        (_land, _rules, _random, _waits, _poorestGlide) = (land, rules, random ?? new Random(), random != null, poorestGlide);
        float larger = MathF.Max(1f, land.Radius / 1000f);
        (_wanted, _wantedFar) = ((int)MathF.Round(rules.Count * larger), (int)MathF.Round((rules.Far?.Count ?? 0) * larger));
        // About every 4 m
        int count = (int)(land.Radius * MathF.Tau / 4f);
        _rim = new Vector2[count];
        _rimHeight = new float[count];
        _ledges = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float a = MathF.Tau * i / count, x = MathF.Cos(a), z = MathF.Sin(a), far = land.EdgeRadius(x, z);
            _rim[i] = new Vector2(x, z) * far;
            // A little inside, where someone can stand
            while (far > 0f && !land.IsLand((int)MathF.Round(x * far), (int)MathF.Round(z * far)))
                far -= 1f;
            _rimHeight[i] = land.SurfaceAt(x * (far - 2f), z * (far - 2f));
            _ledges[i] = new Vector3(x * (far - 2f), _rimHeight[i], z * (far - 2f));
        }
        _usualCliff = _rimHeight.Average();
        _farthest = _rim.Max(r => r.Length());
        _stretches = new (Vector2, float)[(count + Stretch - 1) / Stretch];
        for (int s = 0; s < _stretches.Length; s++)
        {
            var part = _rim.AsSpan(s * Stretch, Math.Min(Stretch, count - s * Stretch));
            Vector2 middle = part[part.Length / 2];
            float wide = 0f;
            foreach (var rim in part)
                wide = MathF.Max(wide, Vector2.Distance(rim, middle));
            _stretches[s] = (middle, wide);
        }
        NextId = saved?.NextIsland is >= 1 and < ShipFrame.FirstId and var next ? next : (ushort)1;
        foreach (var s in saved?.Islands ?? [])
        {
            // One that was falling is as deep and as fast as it was, and goes on from there.
            int fell = Math.Clamp(-(s.FallsIn ?? 0), 0, (int)MovingFrame.FallTicks);
            var (down, speed) = MovingFrame.Fallen(fell * SimConfig.TickDelta);
            var frame = FrameOf(s.Id, s.Seed, s.At - new Vector3(0f, down, 0f) + (s.HeldFor > 0 ? s.Velocity * (MovingFrame.Easing / 2f * SimConfig.TickDelta) : default), s.Velocity - new Vector3(0f, speed, 0f), s.Radius, s.Wind, tick)
                with { Held = s.HeldFor > 0 ? ((int)tick - MovingFrame.Easing, (int)tick + s.HeldFor) : default, Open = s.Open, FallsAt = s.FallsIn is { } left ? Math.Max(1u, tick + (uint)Math.Max(0, left)) : 0 };
            var island = _islands[s.Id] = Timed(frame, s.Secret, tick, s.Puzzle, (uint)fell);
            (island.Gone, island.Stocked, island.Vaulted) = (s.Gone, s.Stocked, s.Puzzle != null);
            if (island.Puzzle.Solved && !s.Open)
                Refresh(s.Id);
        }
        // The first time, some are already on their way.
        bool young = saved is not { Islands.Count: > 0 };
        for (int i = Near; i < _wanted; i++)
            for (int attempt = 0; attempt < 60; attempt++)
                if (Begin(tick, !young ? 0f : i == 0 ? 0.4f : (float)_random.NextDouble() * 0.8f, far: false))
                    break;
        for (int i = _islands.Count - Near; i < _wantedFar; i++)
            for (int attempt = 0; attempt < 60; attempt++)
                // Worlds from before there were any get some that are already here too.
                if (Begin(tick, (float)_random.NextDouble() * 0.6f, far: true))
                    break;
    }

    /// <summary>How many of them come close to the cliffs.</summary>
    private int Near => _islands.Values.Count(i => i.Frame.Radius <= IslandShape.FarFrom);

    private static MovingFrame FrameOf(ushort id, uint seed, Vector3 at, Vector3 velocity, float radius, float wind, uint tick)
    {
        var shape = IslandShape.Of(seed, radius);
        var from = shape.Site(SiteKind.Wind).At;
        return new MovingFrame(id, at, velocity, tick, radius, shape.Depth * 1.3f, MathF.Max(from.Y + wind, shape.Highest) + 15f, seed, from, wind, Top: shape.Highest);
    }

    /// <summary>Call once a second. Returns whether any came or went.</summary>
    public bool Update(uint tick)
    {
        bool changed = false;
        foreach (var island in _islands.Values.Where(i => tick >= i.GoneAt).ToList())
            changed |= _islands.Remove(island.Id);
        if (_planned is { IsCompleted: true })
        {
            // A little time went by meanwhile, but not enough to matter.
            // But someone may have held another one in its way.
            if (_planned.IsFaulted)
                // One that nobody has ever seen should not take everything else with it. Another one is tried instead.
                Console.Error.WriteLine($"An island could not be made: {_planned.Exception.InnerException}");
            else if (_planned.Result is { } island && !_islands.Values.Any(o => Meet(island, o, tick)))
            {
                Add(island);
                changed = true;
            }
            _planned = null;
        }
        else if (_planned == null && (Near < _wanted || _islands.Count - Near < _wantedFar))
        {
            bool far = Near >= _wanted;
            // Thinking of a way takes about as long as a whole tick, so it happens on the side.
            var others = _islands.Values.ToList();
            ushort id = NextId;
            _planned = Task.Run(() => Plan(id, others, tick, 0f, far));
            if (_waits)
                Task.WaitAny(_planned);
        }
        return changed;
    }

    /// <summary>Someone changed something on an island since the last save.</summary>
    public bool Changed { get; set; }

    public void Collect(WorldChanges changes, uint tick)
    {
        Changed = false;
        changes.NextIsland = NextId;
        changes.Islands = [.. _islands.Values.Select(i =>
        {
            // How long it has been falling, also before a restart
            int? falls = i.Frame.FallsAt == 0 ? null : tick <= i.Frame.FallsAt ? (int)(i.Frame.FallsAt - tick) : (int)Math.Max((long)i.LostAt - tick, 0) - (int)MovingFrame.FallTicks;
            Vector3 at = i.Frame.RouteAt(tick);
            at.Y += MovingFrame.Fallen(Math.Max(0, -(falls ?? 0)) * SimConfig.TickDelta).Down;
            return new SavedIsland(i.Id, i.Frame.ShapeSeed, i.Secret, at, i.Frame.Velocity with { Y = 0f }, i.Frame.Radius, i.Frame.Wind, i.Gone, i.Stocked,
                // A copy, because it is written on the side while people go on touching stones
                i.Vaulted ? [.. i.Puzzle.State] : null, i.Frame.Open, falls, Math.Max(0, i.Frame.Held.Until - (int)tick));
        })];
    }

    /// <summary>
    /// Holds an island in its place for a while. All that would then drift into it is held too, and what would drift into those.
    /// </summary>
    /// <returns>Which ones that are, or null if it falls already or someone holds it.</returns>
    public IReadOnlyCollection<ushort>? Hold(ushort id, uint from, uint ticks)
    {
        var held = new Dictionary<ushort, Island>();
        var next = new Queue<ushort>([id]);
        while (next.TryDequeue(out ushort one))
        {
            var was = _islands[one];
            if (was.Frame.FallsAt != 0 && from >= was.Frame.FallsAt || from >= was.LostAt || was.Frame.Held is var (first, last) && last > first && last + MovingFrame.Easing > from)
            {
                // Those that nobody meant fall past it, or are held long enough.
                if (one == id)
                    return null;
                continue;
            }
            // An earlier time is over, and counts as if it had set out that much later.
            var (began, ended) = was.Frame.Held;
            held[one] = was with
            {
                LeavesAt = was.LeavesAt + ticks, LostAt = was.LostAt + ticks, GoneAt = was.GoneAt + ticks,
                Frame = was.Frame with
                {
                    StartTick = was.Frame.StartTick + (uint)(ended - began), Held = ((int)from, (int)(from + ticks)), LeavesAt = was.Frame.LeavesAt + ticks, FallsAt = was.Frame.FallsAt == 0 ? 0 : was.Frame.FallsAt + ticks,
                },
            };
            foreach (var other in _islands.Values)
                if (!held.ContainsKey(other.Id) && !next.Contains(other.Id) && held.Values.Any(h => Meet(h, other, from)))
                    next.Enqueue(other.Id);
        }
        foreach (var (one, island) in held)
            _islands[one] = island;
        Changed = true;
        return held.Keys;
    }

    /// <summary>Whether two islands ever come too close to each other from now on.</summary>
    private static bool Meet(Island a, Island b, uint tick)
    {
        uint end = Math.Min(a.Frame.FallsAt != 0 ? a.Frame.FallsAt : a.GoneAt, b.Frame.FallsAt != 0 ? b.Frame.FallsAt : b.GoneAt);
        for (uint then = tick; then < end; then += LookAhead * 2 * SimConfig.TickRate)
            if (a.Frame.PositionAt(then) is var one && b.Frame.PositionAt(then) is var other && Vector2.Distance(new(one.X, one.Z), new(other.X, other.Z)) < a.Frame.Radius + b.Frame.Radius + Apart - 1f)
                return true;
        return false;
    }

    /// <summary>For checks: makes an island fall, whatever its way was.</summary>
    internal Island Drop(ushort id, uint tick) => _islands[id] = _islands[id] with
    {
        Frame = _islands[id].Frame with { FallsAt = tick, LeavesAt = tick }, LeavesAt = tick, LostAt = tick + MovingFrame.FallTicks, GoneAt = tick + MovingFrame.FallTicks + 5 * SimConfig.TickRate,
    };

    /// <summary>The puzzle of an island changed, and with that perhaps where its balls lie and whether its vault is open.</summary>
    public Island Refresh(ushort id) => _islands[id] = Refreshed(_islands[id]);

    private static Island Refreshed(Island i) => i with { Frame = i.Frame with { Open = i.Puzzle.Solved, Balls = i.Shape.BallsAt(i.Puzzle.State, i.Puzzle.Moves) } };

    /// <summary>How far the nearest cliff is from the edge of an island.</summary>
    public float GapAt(Vector2 at, float radius)
    {
        // One of them is at least this close, so whatever is further away than that doesn't matter.
        float close = float.MaxValue;
        foreach (var (middle, _) in _stretches)
            close = MathF.Min(close, Vector2.Distance(middle, at));
        float least = float.MaxValue;
        for (int s = 0; s < _stretches.Length; s++)
        {
            if (Vector2.Distance(_stretches[s].Middle, at) - _stretches[s].Wide > close + 0.01f)
                continue;
            foreach (var rim in _rim.AsSpan(s * Stretch, Math.Min(Stretch, _rim.Length - s * Stretch)))
                least = MathF.Min(least, Vector2.DistanceSquared(rim, at));
            close = MathF.Min(close, MathF.Sqrt(least));
        }
        return MathF.Sqrt(least) - radius;
    }

    /// <summary>The nearest place where someone could land who glides from somewhere, and which island that is on, or null if there is none.</summary>
    /// <param name="ratio">How far the glider flies for each meter down.</param>
    /// <returns>The place in the world, and the island that it is on.</returns>
    /// <param name="stays">How many ticks an island must still be within reach of the mainland, or 0 if that doesn't matter.</param>
    public (ushort Frame, Vector3 At)? LandingFrom(Vector3 from, float ratio, int stamina, uint tick, uint stays = 0)
    {
        // Beyond this they are out of breath, and sink faster.
        float fresh = stamina / (float)Locomotion.GlideCost * SimConfig.TickDelta * Locomotion.GlideSpeed, nearest = float.MaxValue;
        (ushort, Vector3)? best = null;
        void Try(ushort frame, Vector3 at)
        {
            float far = new Vector2(at.X - from.X, at.Z - from.Z).Length();
            float sinks = (MathF.Min(far, fresh) + MathF.Max(0f, far - fresh) * Locomotion.GlideTired) / ratio;
            // One that falls would take them with it, or be gone before they get there.
            if (frame != 0 && _islands[frame].Frame.FallsAt is > 0 and var falls && tick + far / Locomotion.GlideSpeed * SimConfig.TickRate >= falls)
                return;
            if (far < nearest && from.Y - sinks > at.Y)
                (best, nearest) = ((frame, at), far);
        }
        foreach (var ledge in _ledges)
            Try(0, ledge);
        foreach (var island in _islands.Values.Where(i => tick < i.LostAt && (stays == 0 || tick + stays < i.LeavesAt)))
        {
            Vector3 middle = island.Frame.PositionAt(tick);
            var shape = IslandShape.Of(island.Frame.ShapeSeed, island.Frame.Radius);
            for (int i = 0; i < 48; i++)
            {
                (float sin, float cos) = MathF.SinCos(MathF.Tau * i / 48f);
                for (float far = 0.75f; far > 0f; far -= 0.25f)
                    if (shape.GroundAt(cos * far * shape.Radius, sin * far * shape.Radius) is var y && !float.IsNaN(y))
                        Try(island.Id, middle + new Vector3(cos * far * shape.Radius, y, sin * far * shape.Radius));
            }
        }
        return best;
    }

    /// <summary>The highest and lowest cliff that an island comes close to on all of its way.</summary>
    internal (float Low, float High) CliffsBy(MovingFrame frame, uint until)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (uint t = frame.StartTick; t < until; t += LookAhead * SimConfig.TickRate)
        {
            Vector3 at = frame.PositionAt(t);
            for (int i = 0; i < _rim.Length; i++)
                if (Vector2.Distance(_rim[i], new(at.X, at.Z)) - frame.Radius < _rules.Reach)
                    (low, high) = (MathF.Min(low, _rimHeight[i]), MathF.Max(high, _rimHeight[i]));
        }
        return (low, high);
    }

    /// <summary>Works out when an island is out of reach, for good.</summary>
    /// <param name="puzzle">How the stones of its puzzle stood, or null for a new one.</param>
    /// <param name="fell">For how many ticks it has been falling already.</param>
    private Island Timed(MovingFrame frame, ulong secret, uint tick, byte[]? puzzle = null, uint fell = 0)
    {
        uint leaves = tick, lost = tick, gone = tick;
        var (reach, lostAt, goneAt) = frame.Radius > IslandShape.FarFrom && _rules.Far is { } far ? (far.Reach, far.LostAt, far.GoneAt) : (_rules.Reach, _rules.LostAt, _rules.GoneAt);
        // Hidden before anyone could have come aboard, and again only once nobody aboard is still alive.
        const float shown = 20f, away = 10f;
        var sinks = (From: WayTo(frame, lostAt + shown, 1f), Until: WayTo(frame, goneAt - away, 1f));
        frame = frame with { Rises = (WayTo(frame, goneAt - away, -1f), WayTo(frame, lostAt + shown, -1f)), Sinks = frame.FallsAt != 0 ? default : sinks };
        for (int s = 0; s < LongestTrip; s += frame.Radius > IslandShape.FarFrom ? LookAhead * 4 : LookAhead)
        {
            uint then = tick + (uint)(s * SimConfig.TickRate);
            if (frame.FallsAt != 0 && then >= frame.FallsAt)
            {
                (leaves, lost) = (frame.FallsAt, frame.FallsAt + MovingFrame.FallTicks - fell);
                gone = lost + 5 * SimConfig.TickRate;
                break;
            }
            Vector3 at = frame.PositionAt(then);
            float gap = GapAt(new(at.X, at.Z), frame.Radius);
            if (gap <= reach)
                leaves = then;
            if (gap <= lostAt)
                lost = then;
            if (gap <= goneAt)
                gone = then;
            // Straight lines only come close once, but uneven cliffs may come close again. It stays until it has sunk for good.
            else if (Vector2.Dot(new(at.X, at.Z), new(frame.Velocity.X, frame.Velocity.Z)) > 0f && frame.WayAt(then) >= sinks.Until)
            {
                gone = Math.Max(gone, then);
                break;
            }
        }
        var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
        var island = new Island(frame with { LeavesAt = leaves }, secret, leaves, lost, gone) { Puzzle = IslandPuzzle.For(shape, secret, puzzle, frame.Open) };
        return island with { Frame = island.Frame with { Balls = shape.BallsAt(island.Puzzle.State, island.Puzzle.Moves) } };
    }

    /// <summary>When an island on its way comes closer to the cliffs than this for the first time, or was that close for the last time, in ticks along its way.</summary>
    /// <param name="side">-1 for the first time, and 1 for the last.</param>
    private int WayTo(MovingFrame frame, float gap, float side)
    {
        Vector2 from = new(frame.Origin.X, frame.Origin.Z), way = new(frame.Velocity.X, frame.Velocity.Z);
        float speed = way.Length();
        if (speed < 1e-3f)
            return 0;
        way /= speed;
        float middle = -Vector2.Dot(from, way), far = _farthest + frame.Radius + gap + 1f;
        // From far outside, never by more than what is still missing, so that nothing closer is ever passed over.
        for (int i = 0; i < 2000 && far > 0f && GapAt(from + way * (middle + side * far), frame.Radius) - gap is > 0f and var missing; i++)
            far -= MathF.Max(missing, 0.02f);
        return (int)MathF.Round((middle + side * far) / speed * SimConfig.TickRate);
    }

    /// <summary>Tries to add a new island. That often fails, because it would come too close to another one.</summary>
    /// <param name="part">How much of its way it has already come.</param>
    private bool Begin(uint tick, float part, bool far)
    {
        if (Plan(NextId, [.. _islands.Values], tick, part, far) is not { } island)
            return false;
        Add(island);
        return true;
    }

    private void Add(Island island)
    {
        _islands[island.Id] = island;
        do
            // Ships have the numbers above these.
            NextId = NextId >= ShipFrame.FirstId - 1 ? (ushort)1 : (ushort)(NextId + 1);
        while (_islands.ContainsKey(NextId));
    }

    private Island? Plan(ushort id, List<Island> others, uint tick, float part, bool distant)
    {
        float Between(float least, float most) => least + (most - least) * _random.NextSingle();
        var r = distant && _rules.Far is { } f ? (f.LeastRadius, f.MostRadius, f.LeastStay, f.MostStay, f.Falls, f.LeastGap, f.MostGap, f.Reach, f.GoneAt)
            : (_rules.LeastRadius, _rules.MostRadius, _rules.LeastStay, _rules.MostStay, _rules.Falls, _rules.LeastGap, _rules.MostGap, _rules.Reach, _rules.GoneAt);
        // What is after the point tells whether it has a theme, see IslandShape.ThemeOf. Those with a certain puzzle all have a vault.
        float angle = Between(0f, MathF.Tau), radius = MathF.Floor(Between(r.LeastRadius, r.MostRadius - 0.01f)) + (_kinds is { Count: > 0 } ? 0.5f : IslandShape.Themed), wanted = Between(r.LeastGap, r.MostGap);
        Vector2 outward = new(MathF.Cos(angle), MathF.Sin(angle)), along = new Vector2(-outward.Y, outward.X) * (_random.Next(2) == 0 ? 1f : -1f);
        // Move the line out or in until it passes the cliffs at the right distance. They are uneven, so that takes a few tries.
        float step = distant ? 60f : 10f;
        float far = _land.EdgeRadius(outward.X, outward.Y) + radius + wanted;
        int half = (int)((_land.Radius + r.GoneAt + 200f) / step);
        var gaps = new float[half * 2 + 1];
        for (int i = 0; i < 4; i++)
        {
            for (int k = -half; k <= half; k++)
                gaps[k + half] = GapAt(outward * far + along * (k * step), radius);
            if (MathF.Abs(gaps.Min() - wanted) < 2f)
                break;
            far += wanted - gaps.Min();
        }
        if (gaps.Min() < r.LeastGap - 2f || gaps.Min() > r.MostGap + 2f)
            return null;
        int first = Array.FindIndex(gaps, g => g < r.GoneAt), last = Array.FindLastIndex(gaps, g => g < r.GoneAt);
        int near = Array.FindIndex(gaps, g => g < r.Reach), away = Array.FindLastIndex(gaps, g => g < r.Reach);
        // The larger it is the longer it stays, whatever way it takes.
        bool falls = _random.NextSingle() < r.Falls;
        float size = r.MostRadius > r.LeastRadius ? (radius - r.LeastRadius) / (r.MostRadius - r.LeastRadius) : 0f;
        float stay = (r.LeastStay + (r.MostStay - r.LeastStay) * size) * 60f, speed = (away - near + 1) * step / (stay * (falls ? FallsEarly : 1f));
        float gone = (last - first) * part * step / speed, fallsIn = (near - first) * step / speed + stay - gone;
        if (falls && fallsIn < SoonestFall)
            return null;
        // Lower than all of the cliffs it passes, so that someone can glide to it from any of them, with wind that carries them back up onto any.
        var (low, high) = distant ? (_usualCliff, _usualCliff) : CliffsAlong(gaps, k => outward * far + along * ((k - half) * step), radius);
        // Neither the same place nor the same people twice at one time. If that can't be had, at least not the same place.
        uint seed = 0;
        bool any = _kinds is not { Count: > 0 } && _themes is not { Count: > 0 }, hideout = distant && any && others.Count(o => o.Shape.Hideout != null) < (_wantedFar + 2) / (int)IslandShape.HideoutsEach;
        var there = any ? others.Select(o => IslandTraits.Of(o.Frame.ShapeSeed, o.Frame.Radius)).ToList() : [];
        for (int tries = 0; tries == 0 || any && tries < TriesToDiffer && !IslandTraits.Of(seed, radius).Differs(there, 2 - tries * 3 / TriesToDiffer); tries++)
        {
            do
                seed = (uint)_random.NextInt64(1, uint.MaxValue);
            while (_kinds is { Count: > 0 } && new IslandShape(seed, radius).Puzzle != _kinds[id % _kinds.Count]
                || _themes is { Count: > 0 } && IslandShape.ThemeOf(seed, radius) != _themes[id % _themes.Count]);
            if (distant && _themes == null)
                seed = ForPirates(seed, radius, hideout);
        }
        var shape = IslandShape.Of(seed, radius);
        if (any && others.Any(o => o.Shape.Name == shape.Name))
            return null;
        float y = distant ? low + Between(_rules.Far!.Lowest, _rules.Far.Highest) : low - _rules.Below - shape.Heart.Y - (shape.Lay?.Highest ?? 0f);
        Vector2 start = outward * far + along * ((first - half + (last - first) * part) * step);
        // High enough to get home even at the last moment, from a column on the far side.
        var wind = shape.Site(SiteKind.Wind).At;
        float above = MathF.Max(_rules.WindAbove, (_rules.Reach + radius + new Vector2(wind.X, wind.Z).Length()) / _poorestGlide + 3f);
        // The land is too far away for that from there, so their wind only carries people over the island itself.
        float rises = distant ? shape.Highest - wind.Y + _rules.WindAbove : high + above - y - wind.Y;
        var frame = FrameOf(id, seed, new Vector3(start.X, y, start.Y), new Vector3(along.X, 0f, along.Y) * speed, radius, rises, tick)
            with { FallsAt = falls ? tick + (uint)(fallsIn * SimConfig.TickRate) : 0 };
        if (!Clear(frame, others, tick))
            return null;
        // Worked out here, on the side, rather than when someone first asks.
        _ = shape.Rooted.Count + shape.Walls.Count;
        // Not from the same numbers as its shape, which everyone knows.
        ulong secret = _waits ? (ulong)_random.NextInt64() : BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        return Timed(frame, secret, tick);
    }

    /// <summary>How often another island is thought of, if there already is one like it.</summary>
    private const int TriesToDiffer = 400;

    /// <summary>The next seed that gives an island a hideout, or none. Without one it is still about the same thing.</summary>
    private static uint ForPirates(uint seed, float radius, bool hideout)
    {
        uint each = IslandShape.HideoutsEach;
        if (!hideout)
        {
            var theme = IslandShape.ThemeOf(seed, radius);
            while (IslandShape.WantsHideout(seed) || IslandShape.ThemeOf(seed, radius) != theme)
                seed = seed == uint.MaxValue ? 1 : seed + 1;
            return seed;
        }
        seed = Math.Max(each, seed - seed % each);
        void Next()
        {
            // Pirates only hide where nobody else lives. Finding out what an island is about is quick, but its shape is not.
            do
                seed = unchecked(seed + each) is var next && next != 0 ? next : each;
            while (!CouldHide());
        }
        bool CouldHide() => !IslandShape.HasTheme(radius) || IslandShape.CouldHide(seed, radius);
        if (!CouldHide())
            Next();
        // Not each has room for one.
        for (int tries = 0; tries < 12 && new IslandShape(seed, radius).Hideout == null; tries++)
            Next();
        return seed;
    }

    /// <summary>The lowest and highest cliff within reach along the way.</summary>
    private (float Low, float High) CliffsAlong(float[] gaps, Func<int, Vector2> place, float radius)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i < _rim.Length; i++)
            for (int k = 0; k < gaps.Length; k++)
                if (gaps[k] < _rules.Reach && Vector2.Distance(_rim[i], place(k)) - radius < _rules.Reach)
                {
                    (low, high) = (MathF.Min(low, _rimHeight[i]), MathF.Max(high, _rimHeight[i]));
                    break;
                }
        return (low, high);
    }

    /// <summary>Whether an island never comes too close to another one.</summary>
    private static bool Clear(MovingFrame frame, List<Island> others, uint tick)
    {
        foreach (var other in others)
            for (int s = 0; s < LongestTrip; s += LookAhead * 2)
            {
                uint then = tick + (uint)(s * SimConfig.TickRate);
                // Nothing is in the way of one that falls.
                if (then > other.GoneAt || frame.FallsAt != 0 && then > frame.FallsAt)
                    break;
                Vector3 a = frame.PositionAt(then), b = other.Frame.PositionAt(then);
                if (Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z)) < frame.Radius + other.Frame.Radius + Apart)
                    return false;
            }
        return true;
    }
}
