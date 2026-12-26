using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>A lake, and the way its river leaves it.</summary>
/// <param name="Heading">In turns, clockwise from the X axis as seen from above.</param>
/// <param name="From">How far from the middle the lake is, as a part of the radius.</param>
internal readonly record struct RiverPlan(float Heading, float From, float LakeWidth, float LeastWidth, float MostWidth);

/// <summary>Where new players should arrive, if there is a flat place near there.</summary>
internal readonly record struct StartPlan(string Name, Biome Biome, Vector2 Near);

/// <summary>The land before rivers, roads and start points: which region is where, and how it rises and falls.</summary>
internal abstract class LandShape(uint seed, float radius)
{
    protected readonly Noise Hills = new(seed), EdgeNoise = new(seed ^ 0x5bd1e995u), Border = new(seed + 3), Cut = new(seed + 4);
    public readonly Noise Rivers = new(seed + 5);
    protected float Radius => radius;

    /// <summary>The surface of pools in swamps.</summary>
    public const float PoolLevel = 20f;

    public abstract float EdgeRadius(float dirX, float dirZ);
    public abstract (float Height, Biome Biome) At(float x, float z);
    public abstract IReadOnlyList<RiverPlan> RiverPlans { get; }

    public static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    protected float Meadow(float x, float z) => 26f + Hills.Fractal(x * 0.005f, z * 0.005f, 4) * 15f;
    protected float Forest(float x, float z) => 32f + Hills.Fractal(x * 0.008f + 20f, z * 0.008f, 4) * 20f;

    protected float Highlands(float x, float z)
    {
        const float terrace = 14f;
        float t = (58f + Hills.Fractal(x * 0.0045f + 40f, z * 0.0045f, 3) * 48f) / terrace;
        float step = MathF.Floor(t), part = t - step;
        return (step + part * 0.18f + 0.82f * Smooth(0.90f, 0.97f, part)) * terrace;
    }

    protected float Canyon(float x, float z)
    {
        float vein = MathF.Abs(Cut.Fractal(x * 0.0042f, z * 0.0042f, 3));
        // Two ledges on the way down
        float up = 0.45f * Smooth(0.045f, 0.075f, vein) + 0.55f * Smooth(0.13f, 0.165f, vein);
        return 12f + up * 44f + Hills.Fractal(x * 0.012f, z * 0.012f, 3) * 4f;
    }
}

/// <summary>The first test land of 2 km, and the tiny ones that automated tests use: five regions side by side like slices.</summary>
internal sealed class SlicedLand(uint seed, float radius) : LandShape(seed, radius)
{
    /// <summary>Clockwise order of the regions, chosen so that neighbors contrast.</summary>
    public static readonly Biome[] Slices = [Biome.Meadow, Biome.Forest, Biome.Mountains, Biome.Highlands, Biome.Canyon];
    private const float CenterHeight = 30f;

    // One river through the meadow, one between the forest and the mountains, one through the highlands. Tiny lands have no room for any.
    public override IReadOnlyList<RiverPlan> RiverPlans => Radius < 500f ? []
        : [.. new[] { 0.3f, 2.0f, 3.35f }.Select(h => new RiverPlan(h / Slices.Length, 0.3f, 30f, 4.5f, 10.5f))];

    public override float EdgeRadius(float dirX, float dirZ) => Radius * (0.89f
        + 0.08f * EdgeNoise.Fractal(dirX * 2.2f + 11f, dirZ * 2.2f + 5f, 3)
        + 0.03f * EdgeNoise.Fractal(dirX * 13f - 4f, dirZ * 13f + 9f, 3));

    public override (float Height, Biome Biome) At(float x, float z)
    {
        float r = MathF.Sqrt(x * x + z * z);
        // Bend the borders between regions so they don't run dead straight.
        float bend = MathF.Min(r * 0.25f, 60f);
        float bx = x + Border.Fractal(x * 0.006f, z * 0.006f, 3) * bend, bz = z + Border.Fractal(x * 0.006f + 70f, z * 0.006f, 3) * bend;
        float angle = MathF.Atan2(bz, bx) / MathF.Tau;
        float around = (angle < 0f ? angle + 1f : angle) * Slices.Length;

        float sum = 0f, total = 0f, strongest = -1f;
        var biome = Biome.Void;
        for (int s = 0; s < Slices.Length; s++)
        {
            float off = MathF.Abs(around - (s + 0.5f));
            off = MathF.Min(off, Slices.Length - off);
            // How far inside the slice this is, in meters, blended over 90 m across the border
            float inside = (0.5f - off) * MathF.Tau / Slices.Length * r;
            float weight = Smooth(-45f, 45f, inside);
            if (inside > strongest || biome == Biome.Void)
                (strongest, biome) = (inside, Slices[s]);
            if (weight <= 0f)
                continue;
            sum += Height(Slices[s], x, z, r) * weight;
            total += weight;
        }
        float h = sum / total;
        // The regions meet in a calm plain.
        float plain = CenterHeight + Hills.Fractal(x * 0.01f, z * 0.01f, 3) * 3f;
        h = plain + (h - plain) * Smooth(MathF.Min(60f, Radius * 0.1f), MathF.Min(200f, Radius * 0.45f), r);
        return (h + Hills.Fractal(x * 0.05f + 90f, z * 0.05f, 2) * 0.6f, biome);
    }

    private float Height(Biome biome, float x, float z, float r)
    {
        switch (biome)
        {
            case Biome.Meadow: return Meadow(x, z);
            case Biome.Forest: return Forest(x, z);
            case Biome.Highlands: return Highlands(x, z);
            case Biome.Mountains:
                float ridge = 1f - MathF.Abs(Hills.Fractal(x * 0.004f - 60f, z * 0.004f, 4));
                float tall = Smooth(Radius * 0.12f, Radius * 0.45f, r) * (1f - 0.75f * Smooth(Radius * 0.7f, Radius * 0.88f, r));
                return 34f + ridge * ridge * ridge * 165f * tall;
            default: return Canyon(x, z);
        }
    }
}

/// <summary>
/// The full mainland of 8 km. Every region comes in several patches around chosen places: calm ones in the middle, and the
/// harshest only close to the cliffs.
/// </summary>
internal sealed class GreatLand(uint seed, float radius) : LandShape(seed, radius)
{
    /// <summary>Where the patches are: how many turns around the middle, and how far out as a part of the radius.</summary>
    private static readonly (Biome Biome, float Turn, float Out)[] Patches =
    [
        (Biome.Meadow, 0f, 0f),
        (Biome.Meadow, 0.02f, 0.25f), (Biome.Forest, 0.18f, 0.24f), (Biome.Highlands, 0.35f, 0.26f),
        (Biome.Meadow, 0.52f, 0.24f), (Biome.Forest, 0.68f, 0.26f), (Biome.Highlands, 0.85f, 0.25f),
        (Biome.Forest, 0.04f, 0.50f), (Biome.Mountains, 0.15f, 0.53f), (Biome.Swamp, 0.26f, 0.50f), (Biome.Canyon, 0.37f, 0.54f), (Biome.Meadow, 0.48f, 0.50f),
        (Biome.Mountains, 0.59f, 0.54f), (Biome.Swamp, 0.70f, 0.52f), (Biome.Highlands, 0.80f, 0.50f), (Biome.Canyon, 0.91f, 0.53f),
        (Biome.Jungle, 0.00f, 0.80f), (Biome.Mountains, 0.085f, 0.80f), (Biome.Forest, 0.165f, 0.82f), (Biome.Jungle, 0.245f, 0.82f), (Biome.Volcanic, 0.33f, 0.76f),
        (Biome.Canyon, 0.415f, 0.82f), (Biome.Jungle, 0.50f, 0.80f), (Biome.Highlands, 0.575f, 0.83f), (Biome.Mountains, 0.65f, 0.80f), (Biome.Swamp, 0.73f, 0.82f),
        (Biome.Volcanic, 0.82f, 0.76f), (Biome.Canyon, 0.90f, 0.82f),
    ];

    private static readonly int Kinds = Enum.GetValues<Biome>().Length;
    private readonly (Biome Biome, Vector2 At)[] _patches = [.. Patches.Select(p => (p.Biome, new Vector2(MathF.Cos(p.Turn * MathF.Tau), MathF.Sin(p.Turn * MathF.Tau)) * p.Out * radius))];

    /// <summary>The middle of every patch of a region.</summary>
    public IEnumerable<Vector2> Of(Biome biome) => _patches.Where(p => p.Biome == biome).Select(p => p.At);

    // Between the volcanoes and the highest mountains, or they would cut them in two.
    public override IReadOnlyList<RiverPlan> RiverPlans { get; } =
    [
        new(0.06f, 0.16f, 45f, 5f, 13f), new(0.215f, 0.30f, 60f, 6f, 14f), new(0.285f, 0.55f, 50f, 5f, 11f), new(0.44f, 0.22f, 45f, 5f, 13f),
        new(0.535f, 0.40f, 70f, 6f, 13f), new(0.705f, 0.20f, 50f, 5f, 14f), new(0.765f, 0.45f, 55f, 5f, 12f), new(0.955f, 0.35f, 60f, 6f, 13f),
    ];

    public IReadOnlyList<StartPlan> StartPlans =>
    [
        new("Meadow", Biome.Meadow, Around(0.02f, 0.20f)), new("Forest", Biome.Forest, Around(0.18f, 0.21f)), new("Highlands", Biome.Highlands, Around(0.35f, 0.23f)),
        new("Western meadow", Biome.Meadow, Around(0.52f, 0.21f)), new("Northern forest", Biome.Forest, Around(0.68f, 0.23f)),
    ];

    private Vector2 Around(float turn, float part) => new Vector2(MathF.Cos(turn * MathF.Tau), MathF.Sin(turn * MathF.Tau)) * part * Radius;

    // The headlands are a few hundred meters wide, like on the small land.
    public override float EdgeRadius(float dirX, float dirZ) => Radius * (0.92f
        + 0.085f * EdgeNoise.Fractal(dirX * 3.1f + 11f, dirZ * 3.1f + 5f, 3)
        + 0.012f * EdgeNoise.Fractal(dirX * 17f - 4f, dirZ * 17f + 9f, 3)
        + 0.003f * EdgeNoise.Fractal(dirX * 70f + 31f, dirZ * 70f - 8f, 2));

    public override (float Height, Biome Biome) At(float x, float z)
    {
        float r = MathF.Sqrt(x * x + z * z);
        // Borders wind over long distances and also up close.
        var at = new Vector2(
            x + Border.Fractal(x * 0.0014f, z * 0.0014f, 2) * 260f + Border.Fractal(x * 0.007f + 13f, z * 0.007f, 3) * 60f,
            z + Border.Fractal(x * 0.0014f + 70f, z * 0.0014f, 2) * 260f + Border.Fractal(x * 0.007f + 83f, z * 0.007f, 3) * 60f);
        Span<float> nearest = stackalloc float[Kinds];
        nearest.Fill(1e9f);
        foreach (var (kind, middle) in _patches)
            nearest[(int)kind] = MathF.Min(nearest[(int)kind], Vector2.Distance(at, middle));
        int first = 0, second = 0;
        for (int i = 1; i < Kinds; i++)
            if (nearest[i] < nearest[first])
                (first, second) = (i, first);
            else if (nearest[i] < nearest[second] || second == first)
                second = i;

        float toEdge = r < 1f ? Radius : EdgeRadius(x / r, z / r) - r, sum = 0f, total = 0f;
        for (int i = 1; i < Kinds; i++)
        {
            // How far inside the region this is, in meters, blended over 120 m across the border
            float inside = ((i == first ? nearest[second] : nearest[first]) - nearest[i]) / 2f;
            float weight = Smooth(-60f, 60f, inside);
            if (weight <= 0f)
                continue;
            sum += Height((Biome)i, x, z, inside, toEdge) * weight;
            total += weight;
        }
        return (sum / total + Hills.Fractal(x * 0.05f + 90f, z * 0.05f, 2) * 0.6f, (Biome)first);
    }

    /// <param name="inside">How far inside its region this is.</param>
    /// <param name="toEdge">How far it is to the cliffs. What is high goes down toward them, because the wind of an island has to carry people above all of it.</param>
    private float Height(Biome biome, float x, float z, float inside, float toEdge)
    {
        float calm = 0.25f + 0.75f * Smooth(40f, 600f, toEdge);
        switch (biome)
        {
            case Biome.Meadow: return Meadow(x, z) + Hills.Fractal(x * 0.0015f + 5f, z * 0.0015f, 2) * 14f;
            case Biome.Forest: return Forest(x, z) + Hills.Fractal(x * 0.0018f + 15f, z * 0.0018f, 2) * 18f;
            case Biome.Highlands: return Highlands(x, z);
            case Biome.Mountains:
            {
                float ridge = 1f - MathF.Abs(Hills.Fractal(x * 0.0026f - 60f, z * 0.0026f, 5));
                return 34f + ridge * ridge * ridge * 270f * calm * Smooth(-60f, 420f, inside);
            }
            case Biome.Canyon: return Canyon(x, z);
            case Biome.Swamp:
            {
                float h = PoolLevel + 0.9f + Hills.Fractal(x * 0.018f + 33f, z * 0.018f, 3) * 3.4f;
                // Its pools must not run out over the border.
                return inside < 75f ? MathF.Max(h, PoolLevel + 0.8f) : h;
            }
            case Biome.Jungle:
            {
                // Steep hills, and now and then a tower of rock
                float tower = Smooth(0.30f, 0.37f, Cut.Fractal(x * 0.0085f + 7f, z * 0.0085f, 2));
                return 38f + Hills.Fractal(x * 0.0065f + 120f, z * 0.0065f, 4) * 26f + tower * 34f * calm;
            }
            default:
            {
                float far = float.MaxValue;
                foreach (var (kind, middle) in _patches)
                    if (kind == Biome.Volcanic)
                        far = MathF.Min(far, Vector2.Distance(new(x, z), middle));
                // Rough lava fields around a cone with a crater
                float rough = 1f - MathF.Abs(Cut.Fractal(x * 0.011f + 50f, z * 0.011f, 3));
                float cone = far < 560f ? MathF.Pow(1f - far / 560f, 1.35f) * 235f : 0f;
                float crater = 235f * MathF.Pow(1f - 80f / 560f, 1.35f);
                if (far < 80f)
                    cone = crater - 55f * (1f - far * far / 6400f);
                return 40f + rough * rough * 13f + cone;
            }
        }
    }
}
