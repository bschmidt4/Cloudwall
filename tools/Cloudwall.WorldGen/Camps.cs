using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>Finds places for the camps of hostile people on a finished map: level and free ground, in every region, not far from a road.</summary>
internal static class Camps
{
    /// <summary>Which sizes each region should have, and how dangerous it must be there for each size.</summary>
    private static readonly int[] Wanted = [2, 1, 1, 0, 0];
    private static readonly float[] Wildest = [0f, 0.12f, 0.45f];
    private const float Apart = 420f, FromStart = 420f, Calm = 1200f, Wild = 3400f;

    public static List<CampSite> Find(LandMap map, RoadMap roads)
    {
        var flora = new TerrainMap(map).Flora;
        // The same every time
        var random = new Random(4711);
        var road = new HashSet<(int, int)>();
        foreach (var way in roads.Ways)
            for (float s = 0f; s < way.Length; s += 8f)
                road.Add(Cell(way.At(s)));
        var tries = new List<(Vector2 At, Biome Region, float Order)>();
        for (float z = -map.Radius; z <= map.Radius; z += 24f)
            for (float x = -map.Radius; x <= map.Radius; x += 24f)
            {
                var at = new Vector2(MathF.Round(x + random.NextSingle() * 20f), MathF.Round(z + random.NextSingle() * 20f));
                if (at.Length() > map.Radius - 150f || map.Starts.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), at) < FromStart))
                    continue;
                // Those near a road come first, but nobody lives on one.
                float away = RoadNear(at);
                tries.Add((at, map.BiomeAt((int)at.X, (int)at.Y), (away < 260f ? 0f : 1f) + random.NextSingle()));
            }
        var found = new List<CampSite>();
        foreach (var region in tries.Where(t => t.Region != Biome.Void).GroupBy(t => t.Region).OrderBy(g => g.Key))
        {
            int here = 0;
            var ordered = region.OrderBy(t => t.Order).ToList();
            // The large ones need the most room, so those are found first. In thick forest there may only be room for small ones.
            foreach (int wanted in Wanted)
                for (int size = wanted, before = here; size >= 0 && here == before; size--)
                    foreach (var (at, _, _) in ordered)
                    {
                        float danger = Math.Clamp((at.Length() - Calm) / (Wild - Calm), 0f, 1f);
                        if (danger < Wildest[size] || found.Any(c => Vector2.Distance(c.At, at) < Apart) || !Fits(at, CampPlan.RoomOf(size)))
                            continue;
                        found.Add(new CampSite(at, MathF.Round(Opening(at) * 100f) / 100f, size));
                        here++;
                        break;
                    }
            Console.WriteLine($"[camps] {region.Key}: {here}, of which {found.TakeLast(here).Count(c => c.Size == 2)} large and {found.TakeLast(here).Count(c => c.Size == 1)} middling");
        }
        return found;

        static (int, int) Cell(Vector2 at) => ((int)MathF.Floor(at.X / 32f), (int)MathF.Floor(at.Y / 32f));

        float RoadNear(Vector2 at)
        {
            var (cx, cz) = Cell(at);
            float best = float.MaxValue;
            for (int dz = -9; dz <= 9; dz++)
                for (int dx = -9; dx <= 9; dx++)
                    if (road.Contains((cx + dx, cz + dz)))
                        best = MathF.Min(best, Vector2.Distance(at, new Vector2(cx + dx + 0.5f, cz + dz + 0.5f) * 32f));
            return best;
        }

        bool Fits(Vector2 at, float room)
        {
            (float low, float high) = (float.MaxValue, float.MinValue);
            for (float z = -room - 4f; z <= room + 4f; z += 2f)
                for (float x = -room - 4f; x <= room + 4f; x += 2f)
                {
                    var there = at + new Vector2(x, z);
                    float away = new Vector2(x, z).Length();
                    if (away > room + 4f)
                        continue;
                    float height = map.SurfaceAt(there.X, there.Y);
                    if (!float.IsFinite(height) || map.IsRoad((int)there.X, (int)there.Y) || map.WaterAt(there.X, there.Y, out _) > height - 0.2f || map.IsBedrock((int)there.X, (int)there.Y))
                        return false;
                    if (away > room)
                        continue;
                    (low, high) = (MathF.Min(low, height), MathF.Max(high, height));
                    if (high - low > 2.6f)
                        return false;
                }
            var (x0, z0) = TerrainMap.TileOf((int)(at.X - room - 2f), (int)(at.Y - room - 2f));
            var (x1, z1) = TerrainMap.TileOf((int)(at.X + room + 2f), (int)(at.Y + room + 2f));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    foreach (var p in flora.InTile((x, z)))
                        if (Vector2.Distance(new Vector2(p.Position.X, p.Position.Z), at) < room + p.Footprint)
                            return false;
            return true;
        }

        // Toward the nearest road
        float Opening(Vector2 at)
        {
            var best = new Vector2(0f, 1f);
            float nearest = float.MaxValue;
            foreach (var way in roads.Ways)
                for (float s = 0f; s < way.Length; s += 8f)
                    if (Vector2.Distance(way.At(s), at) is var away && away < nearest)
                        (nearest, best) = (away, way.At(s) - at);
            return MathF.Atan2(best.X, best.Y);
        }
    }
}
