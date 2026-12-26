using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The islands that drift past the mainland. Each comes once, on a straight line, and is then gone for good.</summary>
public sealed class WorldIslands
{
    /// <summary>How far apart two of them always stay.</summary>
    private const float Apart = 60f;
    /// <summary>For how many seconds one step of looking ahead counts.</summary>
    private const int LookAhead = 5;
    private const int LongestTrip = 6 * 3600;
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
        /// <summary>Whether something was put into its vault.</summary>
        public bool Vaulted { get; set; }
        public required IslandPuzzle Puzzle { get; init; }
    }

    private readonly LandMap _land;
    private readonly IslandRules _rules;
    private readonly Random _random;
    private readonly Dictionary<ushort, Island> _islands = [];
    private readonly Vector2[] _rim;
    private readonly float[] _rimHeight;
    /// <summary>Where someone can stand at each of those.</summary>
    private readonly Vector3[] _ledges;

    private Task<Island?>? _planned;
    private readonly bool _waits;
    private readonly float _poorestGlide;
    /// <summary>How many there are at once. A larger land has longer cliffs.</summary>
    private readonly int _wanted;

    public ushort NextId { get; private set; } = 1;
    public IReadOnlyDictionary<ushort, Island> All => _islands;

    /// <param name="poorestGlide">How far everyone gets for each meter down at the very least.</param>
    /// <param name="random">For tests, so that the same happens every time.</param>
    public WorldIslands(LandMap land, IslandRules rules, WorldChanges? saved, uint tick, float poorestGlide, Random? random = null)
    {
        (_land, _rules, _random, _waits, _poorestGlide) = (land, rules, random ?? new Random(), random != null, poorestGlide);
        _wanted = (int)MathF.Round(rules.Count * MathF.Max(1f, land.Radius / 1000f));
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
        NextId = Math.Max((ushort)1, saved?.NextIsland ?? 1);
        foreach (var s in saved?.Islands ?? [])
        {
            var frame = FrameOf(s.Id, s.Seed, s.At, s.Velocity, s.Radius, s.Wind, tick) with { Open = s.Open };
            var island = _islands[s.Id] = Timed(frame, s.Secret, tick, s.Puzzle);
            (island.Gone, island.Stocked, island.Vaulted) = (s.Gone, s.Stocked, s.Puzzle != null);
            if (island.Puzzle.Solved && !s.Open)
                Open(s.Id);
        }
        // The first time, some are already on their way.
        for (int i = _islands.Count; i < _wanted; i++)
            for (int attempt = 0; attempt < 60; attempt++)
                if (Begin(tick, saved is { Islands.Count: > 0 } ? 0f : i == 0 ? 0.4f : (float)_random.NextDouble() * 0.8f))
                    break;
    }

    private static MovingFrame FrameOf(ushort id, uint seed, Vector3 at, Vector3 velocity, float radius, float wind, uint tick)
    {
        var shape = IslandShape.Of(seed, radius);
        var from = shape.Site(SiteKind.Wind).At;
        return new MovingFrame(id, at, velocity, tick, radius, shape.Depth * 1.3f, MathF.Max(from.Y + wind, shape.Highest) + 15f, seed, from, wind);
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
            if (_planned.Result is { } island)
            {
                Add(island);
                changed = true;
            }
            _planned = null;
        }
        else if (_planned == null && _islands.Count < _wanted)
        {
            // Thinking of a way takes about as long as a whole tick, so it happens on the side.
            var others = _islands.Values.ToList();
            ushort id = NextId;
            _planned = Task.Run(() => Plan(id, others, tick, 0f));
            if (_waits)
                _planned.Wait();
        }
        return changed;
    }

    /// <summary>Someone changed something on an island since the last save.</summary>
    public bool Changed { get; set; }

    public void Collect(WorldChanges changes, uint tick)
    {
        Changed = false;
        changes.NextIsland = NextId;
        changes.Islands = [.. _islands.Values.Select(i => new SavedIsland(i.Id, i.Frame.ShapeSeed, i.Secret, i.Frame.PositionAt(tick), i.Frame.Velocity, i.Frame.Radius, i.Frame.Wind, i.Gone, i.Stocked, 
            // A copy, because it is written on the side while people go on touching stones
            i.Vaulted ? [.. i.Puzzle.State] : null, i.Frame.Open))];
    }

    /// <summary>Someone solved the puzzle of an island.</summary>
    public Island Open(ushort id) => _islands[id] = _islands[id] with { Frame = _islands[id].Frame with { Open = true } };

    /// <summary>How far the nearest cliff is from the edge of an island.</summary>
    public float GapAt(Vector2 at, float radius)
    {
        float least = float.MaxValue;
        foreach (var rim in _rim)
            least = MathF.Min(least, Vector2.DistanceSquared(rim, at));
        return MathF.Sqrt(least) - radius;
    }

    /// <summary>The nearest place where someone could land who glides from somewhere, and which island that is on, or null if there is none.</summary>
    /// <param name="ratio">How far the glider flies for each meter down.</param>
    public (ushort Frame, Vector3 At)? LandingFrom(Vector3 from, float ratio, int stamina, uint tick)
    {
        // Beyond this they are out of breath, and sink faster.
        float fresh = stamina / (float)Locomotion.GlideCost * SimConfig.TickDelta * Locomotion.GlideSpeed, nearest = float.MaxValue;
        (ushort, Vector3)? best = null;
        void Try(ushort frame, Vector3 at)
        {
            float far = new Vector2(at.X - from.X, at.Z - from.Z).Length();
            float sinks = (MathF.Min(far, fresh) + MathF.Max(0f, far - fresh) * Locomotion.GlideTired) / ratio;
            if (far < nearest && from.Y - sinks > at.Y)
                (best, nearest) = ((frame, at), far);
        }
        foreach (var ledge in _ledges)
            Try(0, ledge);
        foreach (var island in _islands.Values.Where(i => tick < i.LostAt))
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
    private Island Timed(MovingFrame frame, ulong secret, uint tick, byte[]? puzzle = null)
    {
        uint leaves = tick, lost = tick, gone = tick;
        for (int s = 0; s < LongestTrip; s += LookAhead)
        {
            uint then = tick + (uint)(s * SimConfig.TickRate);
            Vector3 at = frame.PositionAt(then);
            float gap = GapAt(new(at.X, at.Z), frame.Radius);
            if (gap <= _rules.Reach)
                leaves = then;
            if (gap <= _rules.LostAt)
                lost = then;
            if (gap <= _rules.GoneAt)
                gone = then;
            // Straight lines only come close once.
            else if (Vector2.Dot(new(at.X, at.Z), new(frame.Velocity.X, frame.Velocity.Z)) > 0f)
                break;
        }
        return new Island(frame with { LeavesAt = leaves }, secret, leaves, lost, gone) { Puzzle = new IslandPuzzle(IslandShape.Of(frame.ShapeSeed, frame.Radius), secret, puzzle, frame.Open) };
    }

    /// <summary>Tries to add a new island. That often fails, because it would come too close to another one.</summary>
    /// <param name="part">How much of its way it has already come.</param>
    private bool Begin(uint tick, float part)
    {
        if (Plan(NextId, [.. _islands.Values], tick, part) is not { } island)
            return false;
        Add(island);
        return true;
    }

    private void Add(Island island)
    {
        _islands[island.Id] = island;
        do
            NextId = NextId == ushort.MaxValue ? (ushort)1 : (ushort)(NextId + 1);
        while (_islands.ContainsKey(NextId));
    }

    private Island? Plan(ushort id, List<Island> others, uint tick, float part)
    {
        float Between(float least, float most) => least + (most - least) * _random.NextSingle();
        float angle = Between(0f, MathF.Tau), radius = MathF.Round(Between(_rules.LeastRadius, _rules.MostRadius)), wanted = Between(_rules.LeastGap, _rules.MostGap);
        Vector2 outward = new(MathF.Cos(angle), MathF.Sin(angle)), along = new Vector2(-outward.Y, outward.X) * (_random.Next(2) == 0 ? 1f : -1f);
        // Move the line out or in until it passes the cliffs at the right distance. They are uneven, so that takes a few tries.
        const float step = 10f;
        float far = _land.EdgeRadius(outward.X, outward.Y) + radius + wanted;
        int half = (int)((_land.Radius + _rules.GoneAt) / step);
        var gaps = new float[half * 2 + 1];
        for (int i = 0; i < 4; i++)
        {
            for (int k = -half; k <= half; k++)
                gaps[k + half] = GapAt(outward * far + along * (k * step), radius);
            if (MathF.Abs(gaps.Min() - wanted) < 2f)
                break;
            far += wanted - gaps.Min();
        }
        if (gaps.Min() < _rules.LeastGap - 2f || gaps.Min() > _rules.MostGap + 2f)
            return null;
        int first = Array.FindIndex(gaps, g => g < _rules.GoneAt), last = Array.FindLastIndex(gaps, g => g < _rules.GoneAt);
        // Lower than all of the cliffs it passes, so that someone can glide to it from any of them, with wind that carries them back up onto any.
        var (low, high) = CliffsAlong(gaps, k => outward * far + along * ((k - half) * step), radius);
        uint seed = (uint)_random.NextInt64(1, uint.MaxValue);
        var shape = IslandShape.Of(seed, radius);
        float y = low - _rules.Below - shape.Site(SiteKind.Vault).At.Y;
        Vector2 start = outward * far + along * ((first - half + (last - first) * part) * step);
        // High enough to get home even at the last moment, from a column on the far side.
        var wind = shape.Site(SiteKind.Wind).At;
        float above = MathF.Max(_rules.WindAbove, (_rules.Reach + radius + new Vector2(wind.X, wind.Z).Length()) / _poorestGlide + 3f);
        var frame = FrameOf(id, seed, new Vector3(start.X, y, start.Y), new Vector3(along.X, 0f, along.Y) * _rules.Speed, radius, high + above - y - wind.Y, tick);
        if (!Clear(frame, others, tick))
            return null;
        // Worked out here, on the side, rather than when someone first asks.
        _ = shape.Rooted.Count + shape.Walls.Count;
        // Not from the same numbers as its shape, which everyone knows.
        ulong secret = _waits ? (ulong)_random.NextInt64() : BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        return Timed(frame, secret, tick);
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
                if (then > other.GoneAt)
                    break;
                Vector3 a = frame.PositionAt(then), b = other.Frame.PositionAt(then);
                if (Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z)) < frame.Radius + other.Frame.Radius + Apart)
                    return false;
            }
        return true;
    }
}
