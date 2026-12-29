using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>One step of a stream: its middle, half of its width, and how high its surface is.</summary>
public readonly record struct StreamStep(Vector2 At, float Half, float Level);

/// <summary>Streams that run off an island, and fires that never go out. See <see cref="World.Wonders"/>.</summary>
public sealed partial class IslandShape
{
    /// <summary>How deep streams are in the middle. Shallow enough to wade through.</summary>
    private const float StreamDepth = 1f;
    /// <summary>Over how many meters the bank goes back to the ground around it, and how much higher than the water it is.</summary>
    private const float BankWide = 7f, BankOver = 0.3f;
    private const float StreamStepLength = 2f;
    /// <summary>How far it falls at most over a meter.</summary>
    private const float Steepest = 0.7f;

    public Wonders Wonders { get; }

    /// <summary>An island that was already worked out, or null. For what can wait until it is there.</summary>
    public static IslandShape? Seen(uint seed, float radius) => Known.TryGetValue((seed, radius), out var known) && known.TryGetTarget(out var shape) ? shape : null;

    /// <summary>From where it springs to where it falls, or empty. The last step is just past the edge.</summary>
    public IReadOnlyList<StreamStep> Stream => _stream;
    private StreamStep[] _stream = [];

    private Lazy<Wildfire?> _embers = null!;
    /// <summary>What burns there for good, measured from the middle of the island, or null.</summary>
    public Wildfire? Embers => _embers.Value;

    private StreamStep[] PlanStream()
    {
        for (int i = 0; i < 150; i++)
        {
            var dice = DiceFor(20, i);
            Vector2 from = Landform == Landform.Volcano ? dice.InDisc(1f) : dice.InDisc(Radius * 0.75f);
            (float sin, float cos) = MathF.SinCos(MathF.Atan2(from.Y, from.X) + dice.Between(-1.1f, 1.1f));
            // Far enough beyond the edge that it surely gets there
            Vector2 to = new Vector2(cos, sin) * Radius * 1.1f, along = to - from, aside = Vector2.Normalize(new Vector2(-along.Y, along.X));
            float length = along.Length(), sway = MathF.Min(length * 0.14f, 13f) * dice.Between(0.5f, 1f), turns = length / dice.Between(45f, 80f), phase = dice.Between(0f, MathF.Tau), wide = dice.Between(2.6f, Far ? 6f : 4.2f);
            if (length < Radius * 0.45f)
                continue;
            var steps = new List<StreamStep>();
            var lands = new List<float>();
            float level = float.MaxValue;
            // Rather around the hills than through them, as long as there is a way.
            float cuts = i < 60 ? 3.5f : i < 110 ? 7f : float.MaxValue;
            bool clear = true, over = false;
            for (float far = 0f; far < length && clear && !over; far += StreamStepLength)
            {
                float t = far / length;
                Vector2 at = from + along * t + aside * (MathF.Sin(phase + turns * t * MathF.Tau) - MathF.Sin(phase)) * sway * MathF.Min(1f, t * 4f);
                over = at.Length() is var out2 && out2 > EdgeAt(at.X / out2, at.Y / out2);
                // It springs from a small pool, and widens on its way.
                float half = wide * (0.75f + 0.45f * t);
                // In a crater it is a lake that leaves room for the walls.
                half = Landform == Landform.Volcano ? MathF.Max(half, Crater * 0.6f * Smooth(1.6f - far / (Crater * 0.7f))) : half + 2.2f * Smooth(1f - far / 9f);
                lands.Add(Wild(at.X, at.Y));
                level = MathF.Min(level - 0.012f * StreamStepLength, lands[^1] - 0.5f);
                clear = Array.TrueForAll((IslandSite[])Sites, s => Vector2.Distance(at, Flat(s.At)) > s.Radius + SiteRoom + half + 3f);
                steps.Add(new StreamStep(at, half, level));
            }
            // Down a cliff it runs in rapids. The ground could not follow anything steeper.
            for (int k = steps.Count - 2; k >= 0; k--)
                steps[k] = steps[k] with { Level = MathF.Min(steps[k].Level, steps[k + 1].Level + (Landform == Landform.Volcano ? 1.5f : Steepest) * StreamStepLength) };
            if (over && steps.Count > 2)
            {
                // Straight over the edge rather than along it, and far enough to fall free of the rock
                var way = Vector2.Normalize(steps[^1].At - steps[^2].At);
                clear &= Vector2.Dot(way, Vector2.Normalize(steps[^1].At)) > 0.6f;
                steps[^1] = steps[^1] with { At = steps[^1].At + way * 0.8f };
            }
            clear = clear && !steps.Where((s, k) => lands[k] - s.Level > cuts).Any();
            if (clear && over && steps.Count * StreamStepLength > Radius * 0.3f)
                return [.. steps];
        }
        return [];
    }

    /// <summary>How far a place is from the middle of the stream, and how wide and high it is there.</summary>
    private (float Away, float Half, float Level) ToStream(Vector2 at)
    {
        (float Away, float Half, float Level) best = (float.MaxValue, 0f, 0f);
        for (int i = 1; i < _stream.Length; i++)
        {
            var (a, b) = (_stream[i - 1], _stream[i]);
            Vector2 way = b.At - a.At;
            float t = Math.Clamp(Vector2.Dot(at - a.At, way) / way.LengthSquared(), 0f, 1f), away = Vector2.Distance(at, a.At + way * t);
            if (away < best.Away)
                best = (away, a.Half + (b.Half - a.Half) * t, a.Level + (b.Level - a.Level) * t);
        }
        return best;
    }

    /// <summary>Cuts the bed of the stream into the ground, and raises its banks where the land falls away beside it.</summary>
    private float Cut(float x, float z, float height)
    {
        if (_stream.Length == 0)
            return height;
        var (away, half, level) = ToStream(new Vector2(x, z));
        if (away >= half + BankWide)
            return height;
        if (away < half)
            return level - StreamDepth + (StreamDepth + BankOver) * MathF.Pow(away / half, 3f);
        return level + BankOver + (height - level - BankOver) * Smooth((away - half) / BankWide);
    }

    /// <summary>How high the surface of its stream is above the island's origin, or NaN where there is none.</summary>
    /// <param name="flow">Which way it runs, in meters per second.</param>
    public float StreamAt(float x, float z, out Vector3 flow)
    {
        flow = default;
        if (_stream.Length == 0)
            return float.NaN;
        var at = new Vector2(x, z);
        var (away, half, level) = ToStream(at);
        if (away > half + 0.5f || !(GroundAt(x, z) < level - 0.02f))
            return float.NaN;
        int near = 1;
        for (int i = 2; i < _stream.Length; i++)
            if (Vector2.DistanceSquared(_stream[i].At, at) < Vector2.DistanceSquared(_stream[near].At, at))
                near = i;
        var way = Vector2.Normalize(_stream[near].At - _stream[near - 1].At) * 1.6f;
        flow = new Vector3(way.X, 0f, way.Y);
        return level;
    }

    /// <summary>The same for water only. Nobody can drink or swim in lava.</summary>
    public float WaterAt(float x, float z, out Vector3 flow)
    {
        flow = default;
        if (ByCove(new Vector2(x, z), 1f) && GroundAt(x, z) < CoveLevel - 0.02f)
            return CoveLevel;
        return Wonders.Stream == StreamKind.Water ? StreamAt(x, z, out flow) : float.NaN;
    }

    /// <summary>Whether a place is this close to the bed of the stream.</summary>
    public bool ByStream(Vector2 at, float reach) => _stream.Length > 0 && ToStream(at) is var (away, half, _) && away < half + reach;

    /// <summary>Whether someone who stands there would get burned, now and always.</summary>
    public bool Scorches(Vector2 at) =>
        Wonders.Stream == StreamKind.Lava && !float.IsNaN(StreamAt(at.X, at.Y, out _)) || Embers is { } fire && fire.Squares.ContainsKey(Wildfire.SquareAt(at.X, at.Y));

    private Wildfire? LayFires()
    {
        if (!Wonders.Burns)
            return null;
        var fire = new Wildfire();
        for (int i = Far ? 46 : 22; i > 0; i--)
        {
            var dice = DiceFor(21, i);
            for (int tries = 0; tries < 12; tries++)
            {
                var middle = dice.InDisc(Radius * 0.82f);
                // Each is a patch that wanders a little.
                if (Stand(middle, 1.8f, 4f) is null)
                    continue;
                for (int left = 4 + dice.Next(15), k = 0; k < left; k++)
                {
                    var square = Wildfire.SquareAt(middle.X + dice.Between(-1f, 1f) * MathF.Sqrt(left) * 1.3f, middle.Y + dice.Between(-1f, 1f) * MathF.Sqrt(left) * 1.3f);
                    var at = Wildfire.MiddleOf(square);
                    if (Stand(at, 1.8f, 3f) is { } place && Array.TrueForAll((IslandSite[])Sites, s => s.Kind is not (SiteKind.Chest or SiteKind.Wind) || Vector2.Distance(Flat(s.At), at) > s.Radius + 7f))
                        fire.Set(square, new Blaze(0, uint.MaxValue, place.Y));
                }
                break;
            }
        }
        return fire;
    }
}
