using Cloudwall.Shared.World;

namespace Cloudwall.WorldGen;

/// <summary>Draws a shaded map from above, for checking a new land at a glance.</summary>
internal static class Preview
{
    public static void Save(LandMap map, string path)
    {
        int half = (int)map.Radius + 8, size = half * 2 / 2 / 4 * 4;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("BM"u8);
        w.Write(54 + size * size * 3);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(size);
        w.Write(-size);
        w.Write((short)1);
        w.Write((short)24);
        for (int i = 0; i < 6; i++)
            w.Write(0);
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
            {
                int x = column * 2 - half, z = row * 2 - half;
                (float R, float G, float B) c = map.BiomeAt(x, z) switch
                {
                    Biome.Meadow => (120, 190, 80), Biome.Forest => (50, 120, 55), Biome.Highlands => (170, 160, 90),
                    Biome.Mountains => (190, 195, 205), Biome.Canyon => (205, 125, 75), _ => (235, 240, 245),
                };
                if (map.IsLand(x, z))
                {
                    float slope = map.SurfaceAt(x - 1, z - 1) - map.SurfaceAt(x + 1, z + 1);
                    float light = Math.Clamp(0.75f + slope * 0.18f, 0.25f, 1.25f) * (0.7f + map.SurfaceAt(x, z) / 350f);
                    if (map.WaterAt(x, z) > map.HeightAt(x, z))
                        c = (60, 130, 220);
                    c = (c.R * light, c.G * light, c.B * light);
                }
                foreach (var s in map.Starts.Concat(map.Places))
                    if (Math.Abs(s.X - x) + Math.Abs(s.Z - z) < 12)
                        c = (230, 30, 30);
                w.Write((byte)Math.Clamp(c.B, 0, 255));
                w.Write((byte)Math.Clamp(c.G, 0, 255));
                w.Write((byte)Math.Clamp(c.R, 0, 255));
            }
    }
}
