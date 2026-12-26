using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>
/// Shapes a new mainland: five regions side by side like slices, rivers running to the edge, and a
/// start point in each region.
/// </summary>
public static class LandGenerator
{
    /// <summary>Clockwise order of the regions, chosen so that neighbors contrast.</summary>
    private static readonly Biome[] Slices = [Biome.Meadow, Biome.Forest, Biome.Mountains, Biome.Highlands, Biome.Canyon];

    private const float EdgeSpacing = 2.5f;
    /// <summary>Heights are also worked out this far past the edge, so the rim can be drawn.</summary>
    private const float Beyond = 14f;
    private const float BedrockWidth = 9f;
    private const float CenterHeight = 30f;
    private const float ValleyReach = 100f;

    private readonly record struct RiverPoint(Vector2 At, Vector2 Along, float Level, float Width, float Speed);

    public static LandData Create(uint seed, float radius)
    {
        int half = (int)MathF.Ceiling((radius + Beyond + 2f) / 64f) * 64;
        var d = new LandData(half);
        int n = d.Stride;
        var shape = new Shape(seed, radius);

        d.Edge = new float[(int)(MathF.Tau * radius / EdgeSpacing)];
        for (int i = 0; i < d.Edge.Length; i++)
        {
            (float sin, float cos) = MathF.SinCos(MathF.Tau * i / d.Edge.Length);
            d.Edge[i] = shape.EdgeRadius(cos, sin);
        }

        var height = new float[n * n];
        var biome = new Biome[n * n];
        Parallel.For(0, n, zi =>
        {
            for (int xi = 0; xi < n; xi++)
            {
                float x = xi - half, z = zi - half;
                (height[zi * n + xi], biome[zi * n + xi]) = shape.At(x, z);
            }
        });

        float At(Vector2 p) => height[Math.Clamp((int)MathF.Round(p.Y) + half, 0, n - 1) * n + Math.Clamp((int)MathF.Round(p.X) + half, 0, n - 1)];
        // Small maps, used by tests, have no room for rivers.
        var rivers = radius < 500f ? [] : MakeRivers(shape, radius, At);
        var (outside, nearest) = Carve(height, n, half, rivers);
        d.Starts = PlaceStarts(shape, radius, height, n, half, rivers);

        Array.Fill(d.Water, LandMap.Dry);
        Parallel.For(0, n, zi =>
        {
            for (int xi = 0; xi < n; xi++)
            {
                int i = zi * n + xi;
                float x = xi - half, z = zi - half, r = MathF.Sqrt(x * x + z * z);
                float edge = r < 1f ? radius : shape.EdgeRadius(x / r, z / r);
                d.Height[i] = (short)Math.Clamp(MathF.Round(height[i] / LandMap.Step), short.MinValue + 1, short.MaxValue);
                if (r >= edge)
                    continue;
                d.Kind[i] = (byte)((byte)biome[i] | (r > edge - BedrockWidth ? LandMap.Bedrock : 0));
                // Water reaches a little into the banks, so no gap shows along them.
                if (nearest[i] is not { } river || outside[i] > 2.5f)
                    continue;
                d.Water[i] = (short)MathF.Round(river.Level / LandMap.Step);
                var flow = river.Along * river.Speed * Math.Clamp(1.2f - MathF.Max(0f, (river.Width + outside[i]) / river.Width), 0.2f, 1f);
                d.FlowX[i] = (sbyte)MathF.Round(flow.X * 16f);
                d.FlowZ[i] = (sbyte)MathF.Round(flow.Y * 16f);
            }
        });

        var places = new List<Landmark>();
        for (int i = 0; i < rivers.Count; i++)
        {
            var lake = rivers[i][0];
            places.Add(new Landmark($"Lake {i + 1}", lake.At.X, lake.At.Y));
            var mouth = rivers[i].Last(p => p.At.Length() < shape.EdgeRadius(p.At.X / p.At.Length(), p.At.Y / p.At.Length()) - 1f);
            places.Add(new Landmark($"River mouth {i + 1}", mouth.At.X, mouth.At.Y));
        }
        d.Places = [.. places];
        return d;
    }

    private static List<List<RiverPoint>> MakeRivers(Shape shape, float radius, Func<Vector2, float> heightAt)
    {
        const float step = 0.5f, maxFall = 0.12f, lakeWidth = 30f;
        var rivers = new List<List<RiverPoint>>();
        // One river through the meadow, one between the forest and the mountains, one through the highlands.
        float[] headings = [0.3f, 2.0f, 3.35f];
        for (int k = 0; k < headings.Length; k++)
        {
            float slice = MathF.Tau / Slices.Length;
            float heading = headings[k] * slice;
            var p = new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * radius * 0.3f;
            var path = new List<Vector2>();
            float outAt = float.MaxValue;
            for (int i = 0; i < 20000; i++)
            {
                path.Add(p);
                float r = p.Length();
                var radial = p / r;
                if (outAt == float.MaxValue && r > shape.EdgeRadius(radial.X, radial.Y))
                    outAt = i;
                if (r > shape.EdgeRadius(radial.X, radial.Y) + Beyond)
                    break;
                float bend = shape.Rivers.Fractal(i * step * 0.007f + 50f * k, k * 17f, 2) * 1.5f;
                // Straighten out near the end, so the river leaves the land squarely.
                bend *= Math.Clamp((radius * 0.88f - r) / 80f, 0f, 1f);
                (float sin, float cos) = MathF.SinCos(bend);
                p += new Vector2(radial.X * cos - radial.Y * sin, radial.X * sin + radial.Y * cos) * step;
            }

            int count = path.Count;
            var level = new float[count];
            var width = new float[count];
            for (int i = 0; i < count; i++)
            {
                width[i] = i == 0 ? lakeWidth : 4.5f + 6f * i / count;
                var along = Vector2.Normalize(path[Math.Min(i + 1, count - 1)] - path[Math.Max(i - 1, 0)]);
                var side = new Vector2(-along.Y, along.X);
                float low = float.MaxValue;
                if (i == 0)
                    for (float a = 0; a < MathF.Tau; a += 0.1f)
                        for (float r = 0; r <= lakeWidth + 6f; r += 4f)
                            low = MathF.Min(low, heightAt(path[0] + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r));
                else
                    for (float s = -1f; s <= 1f; s += 0.25f)
                        low = MathF.Min(low, heightAt(path[i] + side * s * (width[i] + 5f)));
                level[i] = MathF.Min(low - 0.8f, i == 0 ? float.MaxValue : level[i - 1]);
            }
            // No waterfalls inland: cut a gorge upstream of any sudden drop instead.
            for (int i = count - 2; i >= 0; i--)
                level[i] = MathF.Min(level[i], level[i + 1] + maxFall * step);

            var river = new List<RiverPoint>(count);
            for (int i = 0; i < count; i++)
            {
                var along = Vector2.Normalize(path[Math.Min(i + 8, count - 1)] - path[Math.Max(i - 8, 0)]);
                // Gentle everywhere, right up to the edge.
                river.Add(new RiverPoint(path[i], along, level[i], width[i], i == 0 ? 0f : 0.9f));
            }
            rivers.Add(river);
        }
        return rivers;
    }

    /// <summary>Cuts valleys. Returns how far each point is outside its nearest river (negative inside).</summary>
    private static (float[] Outside, RiverPoint?[] Nearest) Carve(float[] height, int n, int half, List<List<RiverPoint>> rivers)
    {
        var outside = new float[n * n];
        Array.Fill(outside, float.MaxValue);
        var nearest = new RiverPoint?[n * n];
        foreach (var p in rivers.SelectMany(r => r))
        {
            float reach = p.Width + ValleyReach;
            int x0 = Math.Max(0, (int)(p.At.X - reach) + half), x1 = Math.Min(n - 1, (int)(p.At.X + reach) + half);
            int z0 = Math.Max(0, (int)(p.At.Y - reach) + half), z1 = Math.Min(n - 1, (int)(p.At.Y + reach) + half);
            Parallel.For(z0, z1 + 1, zi =>
            {
                for (int xi = x0; xi <= x1; xi++)
                {
                    float dx = xi - half - p.At.X, dz = zi - half - p.At.Y;
                    float e = MathF.Sqrt(dx * dx + dz * dz) - p.Width;
                    int i = zi * n + xi;
                    if (e >= outside[i] || e > ValleyReach)
                        continue;
                    outside[i] = e;
                    nearest[i] = p;
                }
            });
        }
        for (int i = 0; i < height.Length; i++)
        {
            if (nearest[i] is not { } p)
                continue;
            float e = outside[i];
            if (e < 0f)
            {
                float across = (p.Width + e) / p.Width, deep = p.Width > 20f ? 5f : 2.6f;
                height[i] = p.Level - deep * (1f - across * across);
                continue;
            }
            // Gentle beaches that steepen into valley walls
            float wall = p.Level + e * 0.4f + e * e * e / 15625f;
            height[i] = MathF.Max(MathF.Min(height[i], wall), p.Level + MathF.Min(e * 0.3f, 0.6f) * Math.Clamp((8f - e) / 4f, 0f, 1f));
        }
        return (outside, nearest);
    }

    /// <summary>Finds the flattest open spot in each region, then levels it.</summary>
    private static Landmark[] PlaceStarts(Shape shape, float radius, float[] height, int n, int half, List<List<RiverPoint>> rivers)
    {
        var starts = new List<Landmark>();
        float apart = MathF.Min(110f, radius * 0.2f), flat = MathF.Min(28f, radius * 0.06f), fade = flat * 3f;
        float At(float x, float z) => height[((int)z + half) * n + (int)x + half];
        for (int s = 0; s < Slices.Length; s++)
        {
            (float Rough, Vector2 At) best = (float.MaxValue, default);
            for (float r = 0.42f; r <= 0.68f; r += 0.02f)
                for (float a = -0.28f; a <= 0.28f; a += 0.04f)
                {
                    float angle = (s + 0.5f + a) * MathF.Tau / Slices.Length;
                    var p = new Vector2(MathF.Round(MathF.Cos(angle) * r * radius), MathF.Round(MathF.Sin(angle) * r * radius));
                    if (rivers.Any(river => river.Any(q => Vector2.Distance(q.At, p) < apart + q.Width)))
                        continue;
                    float low = float.MaxValue, high = float.MinValue;
                    for (float t = 0; t < MathF.Tau; t += 0.4f)
                        for (float away = 0; away <= fade; away += flat / 2f)
                        {
                            float h = At(p.X + MathF.Cos(t) * away, p.Y + MathF.Sin(t) * away);
                            (low, high) = (MathF.Min(low, h), MathF.Max(high, h));
                        }
                    if (high - low < best.Rough)
                        best = (high - low, p);
                }
            if (best.Rough == float.MaxValue)
                throw new InvalidOperationException($"No room for a start point in {Slices[s]}. Try another seed.");

            var (cx, cz) = ((int)best.At.X, (int)best.At.Y);
            float level = At(cx, cz);
            for (int dz = -(int)fade; dz <= fade; dz++)
                for (int dx = -(int)fade; dx <= fade; dx++)
                {
                    float away = MathF.Sqrt(dx * dx + dz * dz);
                    float keep = Shape.Smooth(flat, fade, away);
                    int i = (cz + dz + half) * n + cx + dx + half;
                    height[i] = level + (height[i] - level) * keep;
                }
            starts.Add(new Landmark(Slices[s].ToString(), cx, cz));
        }
        return [.. starts];
    }

    /// <summary>The land before rivers and start points: which region is where, and how it rises and falls.</summary>
    private sealed class Shape(uint seed, float radius)
    {
        private readonly Noise _hills = new(seed), _edge = new(seed ^ 0x5bd1e995u), _border = new(seed + 3), _cut = new(seed + 4);
        public readonly Noise Rivers = new(seed + 5);

        public static float Smooth(float from, float to, float v)
        {
            float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        public float EdgeRadius(float dirX, float dirZ) => radius * (0.89f
            + 0.08f * _edge.Fractal(dirX * 2.2f + 11f, dirZ * 2.2f + 5f, 3)
            + 0.03f * _edge.Fractal(dirX * 13f - 4f, dirZ * 13f + 9f, 3));

        public (float Height, Biome Biome) At(float x, float z)
        {
            float r = MathF.Sqrt(x * x + z * z);
            // Bend the borders between regions so they don't run dead straight.
            float bend = MathF.Min(r * 0.25f, 60f);
            float bx = x + _border.Fractal(x * 0.006f, z * 0.006f, 3) * bend, bz = z + _border.Fractal(x * 0.006f + 70f, z * 0.006f, 3) * bend;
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
            float plain = CenterHeight + _hills.Fractal(x * 0.01f, z * 0.01f, 3) * 3f;
            h = plain + (h - plain) * Smooth(MathF.Min(60f, radius * 0.1f), MathF.Min(200f, radius * 0.45f), r);
            return (h + _hills.Fractal(x * 0.05f + 90f, z * 0.05f, 2) * 0.6f, biome);
        }

        private float Height(Biome biome, float x, float z, float r)
        {
            switch (biome)
            {
                case Biome.Meadow:
                    return 26f + _hills.Fractal(x * 0.005f, z * 0.005f, 4) * 15f;
                case Biome.Forest:
                    return 32f + _hills.Fractal(x * 0.008f + 20f, z * 0.008f, 4) * 20f;
                case Biome.Highlands:
                {
                    const float terrace = 14f;
                    float t = (58f + _hills.Fractal(x * 0.0045f + 40f, z * 0.0045f, 3) * 48f) / terrace;
                    float step = MathF.Floor(t), part = t - step;
                    return (step + part * 0.18f + 0.82f * Smooth(0.90f, 0.97f, part)) * terrace;
                }
                case Biome.Mountains:
                {
                    float ridge = 1f - MathF.Abs(_hills.Fractal(x * 0.004f - 60f, z * 0.004f, 4));
                    float tall = Smooth(radius * 0.12f, radius * 0.45f, r) * (1f - 0.75f * Smooth(radius * 0.7f, radius * 0.88f, r));
                    return 34f + ridge * ridge * ridge * 165f * tall;
                }
                default:
                {
                    float vein = MathF.Abs(_cut.Fractal(x * 0.0042f, z * 0.0042f, 3));
                    // Two ledges on the way down
                    float up = 0.45f * Smooth(0.045f, 0.075f, vein) + 0.55f * Smooth(0.13f, 0.165f, vein);
                    return 12f + up * 44f + _hills.Fractal(x * 0.012f, z * 0.012f, 3) * 4f;
                }
            }
        }
    }
}
