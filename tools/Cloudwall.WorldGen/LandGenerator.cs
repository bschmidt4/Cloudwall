using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>Makes a new land: its shape, then rivers running to the edge, start points, and roads.</summary>
public static class LandGenerator
{
    private const float EdgeSpacing = 2.5f;
    /// <summary>Heights are also worked out this far past the edge, so the rim can be drawn.</summary>
    private const float Beyond = 14f;
    private const float BedrockWidth = 9f;
    private const float ValleyReach = 100f;

    internal readonly record struct RiverPoint(Vector2 At, Vector2 Along, float Level, float Width, float Speed);

    /// <summary>A land while it is being made.</summary>
    internal sealed class Draft(int half)
    {
        public readonly int Half = half, N = half * 2 + 1;
        public readonly float[] Height = new float[(half * 2 + 1) * (half * 2 + 1)];
        public readonly Biome[] Biome = new Biome[(half * 2 + 1) * (half * 2 + 1)];
        /// <summary>How far each point is outside its nearest river (negative inside), and which point of all rivers that is, or -1.</summary>
        public readonly float[] Outside = new float[(half * 2 + 1) * (half * 2 + 1)];
        public readonly int[] Nearest = new int[(half * 2 + 1) * (half * 2 + 1)];
        public readonly bool[] Road = new bool[(half * 2 + 1) * (half * 2 + 1)];
        public RiverPoint[] River = [];

        public int IndexOf(int x, int z) => (Math.Clamp(z, -Half, Half) + Half) * N + Math.Clamp(x, -Half, Half) + Half;
        public int IndexOf(Vector2 p) => IndexOf((int)MathF.Round(p.X), (int)MathF.Round(p.Y));
        public float At(Vector2 p) => Height[IndexOf(p)];
    }

    /// <summary>The first test land of 2 km, or a tiny one for automated tests.</summary>
    public static LandData Create(uint seed, float radius)
    {
        var shape = new SlicedLand(seed, radius);
        return Create(shape, radius, draft => PlaceSlicedStarts(draft, radius));
    }

    /// <summary>The full mainland.</summary>
    public static LandData Mainland(uint seed, float radius = 4000f)
    {
        var shape = new GreatLand(seed, radius);
        return Create(shape, radius, draft => [.. shape.StartPlans.Select(plan => PlaceStart(draft, plan))], shape);
    }

    private static LandData Create(LandShape shape, float radius, Func<Draft, Landmark[]> placeStarts, GreatLand? great = null)
    {
        var draft = new Draft((int)MathF.Ceiling((radius + Beyond + 2f) / 64f) * 64);
        int half = draft.Half, n = draft.N;
        var d = new LandData(half) { Edge = new float[(int)(MathF.Tau * radius / EdgeSpacing)] };
        for (int i = 0; i < d.Edge.Length; i++)
        {
            (float sin, float cos) = MathF.SinCos(MathF.Tau * i / d.Edge.Length);
            d.Edge[i] = shape.EdgeRadius(cos, sin);
        }
        // Nobody ever sees the ground beyond the rim.
        bool Matters(float x, float z) => great == null || MathF.Sqrt(x * x + z * z) is var r && (r < 1f || r < shape.EdgeRadius(x / r, z / r) + Beyond * 2f + 4f);
        Parallel.For(0, n, zi =>
        {
            for (int xi = 0; xi < n; xi++)
                if (Matters(xi - half, zi - half))
                    (draft.Height[zi * n + xi], draft.Biome[zi * n + xi]) = shape.At(xi - half, zi - half);
        });

        var courses = shape.RiverPlans.Select((plan, k) => CourseOf(shape, radius, plan, k)).ToList();
        foreach (var course in courses)
            KeepPoolsAway(draft, course);
        var rivers = courses.Select((course, k) => MakeRiver(course, shape.RiverPlans[k], draft)).ToList();
        draft.River = [.. rivers.SelectMany(r => r)];
        Carve(draft, great);
        d.Starts = placeStarts(draft);

        var places = new List<Landmark>();
        if (great != null)
        {
            foreach (var kind in new[] { Biome.Mountains, Biome.Canyon, Biome.Swamp, Biome.Jungle, Biome.Volcanic })
                foreach (var (middle, i) in great.Of(kind).Select((p, i) => (p, i)))
                    places.Add(new Landmark($"{kind} {i + 1}", MathF.Round(middle.X), MathF.Round(middle.Y)));
            // The first of each kind first, which is where the keys for testing lead.
            places = [.. places.OrderBy(p => int.Parse(p.Name[^1..]))];
            Roads.Build(draft, great, d.Starts, places);
        }

        Array.Fill(d.Water, LandMap.Dry);
        Parallel.For(0, n, zi =>
        {
            for (int xi = 0; xi < n; xi++)
            {
                int i = zi * n + xi;
                float x = xi - half, z = zi - half, r = MathF.Sqrt(x * x + z * z);
                float edge = r < 1f ? radius : shape.EdgeRadius(x / r, z / r);
                d.Height[i] = (short)Math.Clamp(MathF.Round(draft.Height[i] / LandMap.Step), short.MinValue + 1, short.MaxValue);
                if (r >= edge)
                    continue;
                d.Kind[i] = (byte)((byte)draft.Biome[i] | (r > edge - BedrockWidth ? LandMap.Bedrock : 0) | (draft.Road[i] ? LandMap.Road : 0));
                // Water reaches a little into the banks, so no gap shows along them.
                if (draft.Nearest[i] >= 0 && draft.Outside[i] <= 2.5f)
                {
                    var river = draft.River[draft.Nearest[i]];
                    d.Water[i] = (short)MathF.Round(river.Level / LandMap.Step);
                    var flow = river.Along * river.Speed * Math.Clamp(1.2f - MathF.Max(0f, (river.Width + draft.Outside[i]) / river.Width), 0.2f, 1f);
                    d.FlowX[i] = (sbyte)MathF.Round(flow.X * 16f);
                    d.FlowZ[i] = (sbyte)MathF.Round(flow.Y * 16f);
                }
                else if (draft.Biome[i] == Biome.Swamp && draft.Outside[i] > ValleyReach && InPool(draft, xi - half, zi - half))
                    d.Water[i] = (short)MathF.Round(LandShape.PoolLevel / LandMap.Step);
            }
        });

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

    private static bool InPool(Draft draft, int x, int z)
    {
        for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
                if (draft.Height[draft.IndexOf(x + dx, z + dz)] < LandShape.PoolLevel)
                    return true;
        return false;
    }

    private const float Stride = 0.5f;

    private static List<Vector2> CourseOf(LandShape shape, float radius, RiverPlan plan, int k)
    {
        float heading = plan.Heading * MathF.Tau;
        var p = new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * radius * plan.From;
        var path = new List<Vector2>();
        for (int i = 0; i < 40000; i++)
        {
            path.Add(p);
            float r = p.Length();
            var radial = p / r;
            if (r > shape.EdgeRadius(radial.X, radial.Y) + Beyond)
                break;
            float bend = shape.Rivers.Fractal(i * Stride * 0.007f + 50f * k, k * 17f, 2) * 1.5f;
            // Straighten out near the end, so the river leaves the land squarely.
            bend *= Math.Clamp((radius * 0.88f - r) / 80f, 0f, 1f);
            (float sin, float cos) = MathF.SinCos(bend);
            p += new Vector2(radial.X * cos - radial.Y * sin, radial.X * sin + radial.Y * cos) * Stride;
        }
        return path;
    }

    /// <summary>Pools beside a river would stand above it like walls of water, so there are none.</summary>
    private static void KeepPoolsAway(Draft draft, List<Vector2> course)
    {
        const int reach = (int)ValleyReach + 30;
        for (int i = 0; i < course.Count; i += 16)
            for (int z = -reach; z <= reach; z++)
                for (int x = -reach; x <= reach; x++)
                    if (x * x + z * z < reach * reach && draft.IndexOf((int)course[i].X + x, (int)course[i].Y + z) is var k && draft.Biome[k] == Biome.Swamp)
                        draft.Height[k] = MathF.Max(draft.Height[k], LandShape.PoolLevel + 0.8f);
    }

    private static List<RiverPoint> MakeRiver(List<Vector2> path, RiverPlan plan, Draft draft)
    {
        const float maxFall = 0.12f;
        int count = path.Count;
        var level = new float[count];
        var width = new float[count];
        for (int i = 0; i < count; i++)
        {
            width[i] = i == 0 ? plan.LakeWidth : plan.LeastWidth + (plan.MostWidth - plan.LeastWidth) * i / count;
            var along = Vector2.Normalize(path[Math.Min(i + 1, count - 1)] - path[Math.Max(i - 1, 0)]);
            var side = new Vector2(-along.Y, along.X);
            float low = float.MaxValue;
            if (i == 0)
                for (float a = 0; a < MathF.Tau; a += 0.1f)
                    for (float r = 0; r <= plan.LakeWidth + 6f; r += 4f)
                        low = MathF.Min(low, draft.At(path[0] + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r));
            else
                for (float s = -1f; s <= 1f; s += 0.25f)
                    low = MathF.Min(low, draft.At(path[i] + side * s * (width[i] + 5f)));
            level[i] = MathF.Min(low - 0.8f, i == 0 ? float.MaxValue : level[i - 1]);
        }
        // No waterfalls inland: cut a gorge upstream of any sudden drop instead.
        for (int i = count - 2; i >= 0; i--)
            level[i] = MathF.Min(level[i], level[i + 1] + maxFall * Stride);

        var river = new List<RiverPoint>(count);
        for (int i = 0; i < count; i++)
        {
            var along = Vector2.Normalize(path[Math.Min(i + 8, count - 1)] - path[Math.Max(i - 8, 0)]);
            // Gentle everywhere, right up to the edge.
            river.Add(new RiverPoint(path[i], along, level[i], width[i], i == 0 ? 0f : 0.9f));
        }
        return river;
    }

    /// <summary>Cuts valleys.</summary>
    private static void Carve(Draft draft, LandShape? great)
    {
        int n = draft.N, half = draft.Half;
        var (height, outside, nearest) = (draft.Height, draft.Outside, draft.Nearest);
        Array.Fill(outside, float.MaxValue);
        Array.Fill(nearest, -1);
        for (int k = 0; k < draft.River.Length; k++)
        {
            var p = draft.River[k];
            float reach = p.Width + ValleyReach;
            int x0 = Math.Max(0, (int)(p.At.X - reach) + half), x1 = Math.Min(n - 1, (int)(p.At.X + reach) + half);
            int z0 = Math.Max(0, (int)(p.At.Y - reach) + half), z1 = Math.Min(n - 1, (int)(p.At.Y + reach) + half);
            int which = k;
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
                    nearest[i] = which;
                }
            });
        }
        for (int i = 0; i < height.Length; i++)
        {
            if (nearest[i] < 0)
                continue;
            var p = draft.River[nearest[i]];
            float e = outside[i];
            if (e < 0f)
            {
                float across = (p.Width + e) / p.Width, deep = p.Width > 20f ? 5f : 2.6f;
                height[i] = p.Level - deep * (1f - across * across);
                continue;
            }
            // Gentle beaches that steepen into valley walls
            float wall = p.Level + e * 0.4f + e * e * e / 15625f;
            if (great != null && e > 12f)
            {
                // Buttresses and clefts, or a gorge would be as straight as if it had been cut with a knife.
                int x = i % n - half, z = i / n - half;
                float rough = great.Rivers.Fractal(x * 0.016f + 300f, z * 0.016f, 3) * 0.8f + great.Rivers.Fractal(x * 0.07f, z * 0.07f + 300f, 2) * 0.2f;
                float f = 12f + (e - 12f) * (1f + rough * 0.75f);
                wall = p.Level + f * 0.4f + f * f * f / 15625f;
                // At the end of the valley it must reach the ground beside it.
                wall += LandShape.Smooth(80f, ValleyReach, e) * MathF.Max(0f, height[i] - wall);
            }
            height[i] = MathF.Max(MathF.Min(height[i], wall), p.Level + MathF.Min(e * 0.3f, 0.6f) * Math.Clamp((8f - e) / 4f, 0f, 1f));
        }
    }

    // --- Start points ---------------------------------------------------------------------------

    /// <summary>Finds the flattest open spot in each region, then levels it.</summary>
    private static Landmark[] PlaceSlicedStarts(Draft draft, float radius)
    {
        var starts = new List<Landmark>();
        var slices = SlicedLand.Slices;
        float apart = MathF.Min(110f, radius * 0.2f), flat = MathF.Min(28f, radius * 0.06f);
        for (int s = 0; s < slices.Length; s++)
        {
            var spots = new List<Vector2>();
            for (float r = 0.42f; r <= 0.68f; r += 0.02f)
                for (float a = -0.28f; a <= 0.28f; a += 0.04f)
                {
                    float angle = (s + 0.5f + a) * MathF.Tau / slices.Length;
                    spots.Add(new Vector2(MathF.Round(MathF.Cos(angle) * r * radius), MathF.Round(MathF.Sin(angle) * r * radius)));
                }
            starts.Add(Flattest(draft, slices[s].ToString(), spots, apart, flat));
        }
        return [.. starts];
    }

    private static Landmark PlaceStart(Draft draft, StartPlan plan)
    {
        var spots = from x in Enumerable.Range(-14, 29)
                    from z in Enumerable.Range(-14, 29)
                    let at = new Vector2(MathF.Round(plan.Near.X), MathF.Round(plan.Near.Y)) + new Vector2(x, z) * 25f
                    where Enumerable.Range(0, 8).All(i => draft.Biome[draft.IndexOf(at + new Vector2(MathF.Cos(i * MathF.PI / 4f), MathF.Sin(i * MathF.PI / 4f)) * 100f)] == plan.Biome)
                    select at;
        return Flattest(draft, plan.Name, spots, 110f, 28f);
    }

    private static Landmark Flattest(Draft draft, string name, IEnumerable<Vector2> spots, float apart, float flat)
    {
        float fade = flat * 3f;
        (float Rough, Vector2 At) best = (float.MaxValue, default);
        foreach (var p in spots)
        {
            if (draft.River.Any(q => Vector2.Distance(q.At, p) < apart + q.Width))
                continue;
            float low = float.MaxValue, high = float.MinValue;
            for (float t = 0; t < MathF.Tau; t += 0.4f)
                for (float away = 0; away <= fade; away += flat / 2f)
                {
                    float h = draft.Height[draft.IndexOf((int)(p.X + MathF.Cos(t) * away), (int)(p.Y + MathF.Sin(t) * away))];
                    (low, high) = (MathF.Min(low, h), MathF.Max(high, h));
                }
            if (high - low < best.Rough)
                best = (high - low, p);
        }
        if (best.Rough == float.MaxValue)
            throw new InvalidOperationException($"No room for the start point \"{name}\". Try another seed.");

        var (cx, cz) = ((int)best.At.X, (int)best.At.Y);
        float level = draft.Height[draft.IndexOf(cx, cz)];
        for (int dz = -(int)fade; dz <= fade; dz++)
            for (int dx = -(int)fade; dx <= fade; dx++)
            {
                float keep = LandShape.Smooth(flat, fade, MathF.Sqrt(dx * dx + dz * dz));
                int i = draft.IndexOf(cx + dx, cz + dz);
                draft.Height[i] = level + (draft.Height[i] - level) * keep;
            }
        return new Landmark(name, cx, cz);
    }
}
