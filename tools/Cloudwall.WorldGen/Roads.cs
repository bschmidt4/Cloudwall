using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>Lays old roads over a land: around between the start points, and from there out into every region. They look for gentle ways, and ford rivers.</summary>
internal static class Roads
{
    /// <summary>Meters between the points on which a way is searched.</summary>
    private const int Grid = 16;
    private const float HalfWidth = 2.6f, Shoulder = 10f;
    /// <summary>How deep a ford is. Carts get through 80 cm of water, and boats need less than this.</summary>
    private const float FordDepth = 0.65f;
    /// <summary>The steepest a road gets, as rise over run. Carts can't be pulled up anything over 0.44.</summary>
    private const float Steepest = 0.24f;

    public static void Build(LandGenerator.Draft draft, GreatLand land, IReadOnlyList<Landmark> starts, IReadOnlyList<Landmark> places)
    {
        int half = draft.Half / Grid, n = half * 2 + 1;
        var height = new float[n * n];
        var toll = new float[n * n];
        Parallel.For(0, n, zi =>
        {
            for (int xi = 0; xi < n; xi++)
            {
                int x = (xi - half) * Grid, z = (zi - half) * Grid, i = draft.IndexOf(x, z), k = zi * n + xi;
                float r = MathF.Sqrt(x * x + z * z);
                height[k] = draft.Height[i];
                bool lake = draft.Nearest[i] >= 0 && draft.River[draft.Nearest[i]].Width > 20f && draft.Outside[i] < 15f;
                if (r > 1f && r > land.EdgeRadius(x / r, z / r) - 45f || lake)
                    toll[k] = float.PositiveInfinity;
                else if (draft.Outside[i] < 6f)
                    toll[k] = 14f;
                else if (draft.Biome[i] == Biome.Swamp && draft.Height[i] < LandShape.PoolLevel + 0.3f)
                    toll[k] = 3f;
            }
        });
        var paved = new bool[n * n];

        // A ring through all starts, then spokes outward, nearest places first so that later ones branch off from them.
        var ends = new List<(Vector2 From, Vector2 To)>();
        static Vector2 At(Landmark p) => new(p.X, p.Z);
        var ring = starts.OrderBy(s => MathF.Atan2(s.Z, s.X)).ToList();
        for (int i = 0; i < ring.Count; i++)
            ends.Add((At(ring[i]), At(ring[(i + 1) % ring.Count])));
        foreach (var place in places.OrderBy(p => At(p).Length()))
        {
            // A volcano and a mountain are passed at their foot.
            float stop = place.Name.StartsWith("Volcanic") ? 640f : place.Name.StartsWith("Mountains") ? 450f : 0f;
            var to = At(place);
            ends.Add((Vector2.Zero, stop > 0f ? to - Vector2.Normalize(to) * stop : to));
        }
        foreach (var (from, to) in ends)
        {
            var way = Search(height, toll, paved, n, half, from, to);
            if (way == null)
                throw new InvalidOperationException($"No way for a road to {to}. Try another seed.");
            Lay(draft, way, starts);
            foreach (var p in way)
                paved[((int)MathF.Round(p.Y / Grid) + half) * n + (int)MathF.Round(p.X / Grid) + half] = true;
        }
    }

    /// <summary>The easiest way to a place. From the middle it may begin at any road there is already.</summary>
    private static List<Vector2>? Search(float[] height, float[] toll, bool[] paved, int n, int half, Vector2 from, Vector2 to)
    {
        int Of(Vector2 p) => ((int)MathF.Round(p.Y / Grid) + half) * n + (int)MathF.Round(p.X / Grid) + half;
        int start = Of(to), goal = Of(from);
        bool anyRoad = from == Vector2.Zero;
        var cost = new float[n * n];
        Array.Fill(cost, float.MaxValue);
        var back = new int[n * n];
        var queue = new PriorityQueue<int, float>();
        cost[start] = 0f;
        back[start] = -1;
        queue.Enqueue(start, 0f);
        int end = -1;
        while (queue.TryDequeue(out int at, out float so))
        {
            if (so > cost[at])
                continue;
            if (anyRoad ? paved[at] : at == goal)
            {
                end = at;
                break;
            }
            int x = at % n, z = at / n;
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dx == 0 && dz == 0 || dx % 2 == 0 && dz % 2 == 0 || x + dx < 0 || z + dz < 0 || x + dx >= n || z + dz >= n)
                        continue;
                    int next = (z + dz) * n + x + dx;
                    float run = MathF.Sqrt(dx * dx + dz * dz), slope = MathF.Abs(height[next] - height[at]) / (run * Grid);
                    float price = cost[at] + run * (1f + slope * slope * 220f + toll[next]) * (paved[next] && paved[at] ? 0.35f : 1f);
                    if (price >= cost[next])
                        continue;
                    cost[next] = price;
                    back[next] = at;
                    queue.Enqueue(next, price);
                }
        }
        if (end < 0)
            return null;
        var way = new List<Vector2>();
        for (int at = end; at >= 0; at = back[at])
            way.Add(new Vector2(at % n - half, at / n - half) * Grid);
        return way;
    }

    private static void Lay(LandGenerator.Draft draft, List<Vector2> way, IReadOnlyList<Landmark> starts)
    {
        if (way.Count < 3)
            return;
        // Round off the corners.
        var line = way;
        for (int round = 0; round < 3; round++)
        {
            var next = new List<Vector2> { line[0] };
            for (int i = 0; i + 1 < line.Count; i++)
            {
                next.Add(Vector2.Lerp(line[i], line[i + 1], 0.25f));
                next.Add(Vector2.Lerp(line[i], line[i + 1], 0.75f));
            }
            next.Add(line[^1]);
            line = next;
        }
        var points = new List<Vector2>();
        for (int i = 0; i + 1 < line.Count; i++)
            for (float t = 0, length = Vector2.Distance(line[i], line[i + 1]); t < length; t += 1f)
                points.Add(Vector2.Lerp(line[i], line[i + 1], t / length));

        // How high the road is: like the ground, but even, and never steep.
        int count = points.Count;
        var level = new float[count];
        for (int i = 0; i < count; i++)
        {
            int k = draft.IndexOf(points[i]);
            level[i] = draft.Outside[k] < 0f ? draft.River[draft.Nearest[k]].Level - FordDepth
                : draft.Biome[k] == Biome.Swamp ? MathF.Max(draft.Height[k], LandShape.PoolLevel + 0.6f) : draft.Height[k];
        }
        var even = new float[count];
        for (int i = 0; i < count; i++)
        {
            float sum = 0f;
            int first = Math.Max(0, i - 10), last = Math.Min(count - 1, i + 10);
            for (int j = first; j <= last; j++)
                sum += level[j];
            even[i] = sum / (last - first + 1);
        }
        // Cut into what is too steep rather than building it up, from both sides.
        for (int i = 1; i < count; i++)
            even[i] = MathF.Min(even[i], even[i - 1] + Steepest * Vector2.Distance(points[i], points[i - 1]));
        for (int i = count - 2; i >= 0; i--)
            even[i] = MathF.Min(even[i], even[i + 1] + Steepest * Vector2.Distance(points[i], points[i + 1]));

        // Every point of the ground goes by the nearest point of the road.
        var nearest = new Dictionary<int, (float Away, int Point)>();
        const int reach = (int)(HalfWidth + Shoulder) + 1;
        for (int i = 0; i < count; i++)
        {
            int cx = (int)MathF.Round(points[i].X), cz = (int)MathF.Round(points[i].Y);
            for (int dz = -reach; dz <= reach; dz++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    float away = Vector2.Distance(points[i], new Vector2(cx + dx, cz + dz));
                    int k = draft.IndexOf(cx + dx, cz + dz);
                    if (away < HalfWidth + Shoulder && !(nearest.TryGetValue(k, out var known) && known.Away <= away))
                        nearest[k] = (away, i);
                }
        }
        foreach (var (k, (away, point)) in nearest)
        {
            var p = points[point];
            // The clearings where people arrive stay flat, and an older road stays as it is.
            if (starts.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), p) < 30f) || draft.Road[k])
            {
                draft.Road[k] |= away < HalfWidth;
                continue;
            }
            float keep = LandShape.Smooth(HalfWidth, HalfWidth + Shoulder, away);
            float h = even[point] + (draft.Height[k] - even[point]) * keep;
            if (draft.Outside[k] < 0f)
                // A ford, never a dam
                h = MathF.Min(MathF.Max(h, draft.Height[k]), MathF.Max(draft.River[draft.Nearest[k]].Level - FordDepth, draft.Height[k]));
            draft.Height[k] = h;
            draft.Road[k] |= away < HalfWidth;
        }
    }
}
