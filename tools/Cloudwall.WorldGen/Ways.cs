using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>Finds the ways between places along the roads of a finished map.</summary>
internal static class Ways
{
    private const int Grid = 2;

    public static RoadMap Find(LandMap map)
    {
        int half = (int)map.Radius / Grid + 2, n = half * 2 + 1;
        var road = new bool[n * n];
        for (int k = 0; k < n * n; k++)
        {
            int x = (k % n - half) * Grid, z = (k / n - half) * Grid;
            road[k] = map.IsRoad(x, z);
        }
        // In the middle of the road rather than at its side
        var toll = new float[n * n];
        for (int k = 0; k < n * n; k++)
            for (int dz = -1; road[k] && dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    toll[k] += road[k + dz * n + dx] ? 0f : 0.4f;

        float HeightOf(int k) => map.SurfaceAt((k % n - half) * Grid, (k / n - half) * Grid);

        int Of(Vector2 at, float within)
        {
            (int Cell, float Away) best = (-1, within);
            for (int k = 0; k < n * n; k++)
                if (road[k] && Vector2.Distance(at, new Vector2(k % n - half, k / n - half) * Grid) is var away && away < best.Away)
                    best = (k, away);
            return best.Cell;
        }
        var places = new List<Landmark>();
        var cells = new List<int>();
        foreach (var place in map.Starts.Concat(map.Places.Where(p => !p.Name.StartsWith("Lake") && !p.Name.StartsWith("River")).OrderBy(p => new Vector2(p.X, p.Z).Length())))
        {
            // Mountains and volcanoes are passed at their foot.
            int cell = Of(new Vector2(place.X, place.Z), 760f);
            if (cell < 0 || cells.Contains(cell))
            {
                Console.WriteLine($"[ways] no road of its own to {place.Name}");
                continue;
            }
            // Where the road ends, so that everyone who is sent there can get there.
            places.Add(places.Count < map.Starts.Count ? place : place with { X = (cell % n - half) * Grid, Z = (cell / n - half) * Grid });
            cells.Add(cell);
        }
        var ways = new List<RoadWay>();
        var ring = Enumerable.Range(0, map.Starts.Count).OrderBy(i => MathF.Atan2(map.Starts[i].Z, map.Starts[i].X)).ToList();
        for (int i = 0; i < ring.Count; i++)
            Add(ring[i], [ring[(i + 1) % ring.Count]]);
        for (int i = map.Starts.Count; i < places.Count; i++)
            Add(i, [.. Enumerable.Range(0, i)]);
        return RoadMap.Create(map.Id, places, map.Starts.Count, ways);

        // To whichever of these is nearest
        void Add(int from, int[] to)
        {
            var cost = new Dictionary<int, float> { [cells[from]] = 0f };
            var back = new Dictionary<int, int> { [cells[from]] = -1 };
            var queue = new PriorityQueue<int, float>([(cells[from], 0f)]);
            while (queue.TryDequeue(out int at, out float so))
            {
                if (so > cost[at])
                    continue;
                if (to.FirstOrDefault(t => cells[t] == at, -1) is >= 0 and var end)
                {
                    var way = new List<Vector2>();
                    for (int k = at; k >= 0; k = back[k])
                        way.Add(new Vector2(k % n - half, k / n - half) * Grid);
                    // The other way round, because it was followed backward. Every few meters is enough, and rounds off the corners.
                    var points = Enumerable.Range(0, way.Count).Where(i => i % 3 == 0 || i == way.Count - 1)
                        .Select(i => Enumerable.Range(Math.Max(0, i - 2), Math.Min(way.Count - 1, i + 2) - Math.Max(0, i - 2) + 1).Aggregate(Vector2.Zero, (sum, j) => sum + way[j]) / (Math.Min(way.Count - 1, i + 2) - Math.Max(0, i - 2) + 1));
                    var found = new RoadWay(end, from, [.. points]);
                    // In a few places in the mountains the road itself drops off. Nobody gets any further there.
                    for (float s = 2f; s < found.Length; s += 1f)
                        if (MathF.Abs(map.SurfaceAt(found.At(s).X, found.At(s).Y) - map.SurfaceAt(found.At(s - 1f).X, found.At(s - 1f).Y)) > 2.4f)
                        {
                            float until = s - 8f;
                            found = new RoadWay(end, from, [.. found.Points.TakeWhile(p => found.Nearest(p, 0f, found.Length) < until)]);
                            var stop = found.Points[^1];
                            places[from] = places[from] with { X = MathF.Round(stop.X), Z = MathF.Round(stop.Y) };
                            cells[from] = Of(stop, 10f);
                            Console.WriteLine($"[ways] {places[from].Name} can only be reached up to {stop}");
                            break;
                        }
                    ways.Add(found);
                    Console.WriteLine($"[ways] {places[end].Name} to {places[from].Name}: {ways[^1].Length:0} m");
                    return;
                }
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int next = at + dz * n + dx;
                        if (next == at || !road[next])
                            continue;
                        // Around the bends of a road up a mountain, and not down the slopes between them
                        float length = MathF.Sqrt(dx * dx + dz * dz), steep = MathF.Abs(HeightOf(next) - HeightOf(at)) / (length * Grid);
                        float price = so + length * (1f + toll[next] + 60f * MathF.Max(0f, steep - 0.5f));
                        if (cost.TryGetValue(next, out float known) && known <= price)
                            continue;
                        (cost[next], back[next]) = (price, at);
                        queue.Enqueue(next, price);
                    }
            }
            Console.WriteLine($"[ways] no way from {places[from].Name}");
        }
    }
}
