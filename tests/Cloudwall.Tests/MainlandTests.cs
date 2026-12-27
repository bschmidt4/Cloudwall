using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.WorldGen;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>The full mainland of 8 km, and how it is kept.</summary>
public class MainlandTests
{
    internal static readonly LandMap Land = LandMap.Load(Path.Combine(AppContext.BaseDirectory, "mainland.cwmap"));

    [Fact]
    public void Looking_at_one_place_unpacks_only_that()
    {
        var land = LandMap.Load(Path.Combine(AppContext.BaseDirectory, "mainland.cwmap"));
        Assert.Equal(0, land.Unpacked);
        Assert.True(float.IsFinite(land.HeightAt(500, 500)));
        Assert.Equal(1, land.Unpacked);
        for (int i = 0; i < 500; i++)
            land.RoughlyAt(i * 14 - 3500, 0);
        Assert.Equal(1, land.Unpacked);
    }

    [Fact]
    public void The_rough_picture_is_the_same_land()
    {
        var random = new Random(5);
        for (int i = 0; i < 3000; i++)
        {
            int x = random.Next(-500, 500) * LandMap.OverviewStep, z = random.Next(-500, 500) * LandMap.OverviewStep;
            var (height, biome, wet) = Land.RoughlyAt(x, z);
            Assert.Equal(Land.BiomeAt(x, z), biome);
            if (biome == Biome.Void)
                continue;
            Assert.Equal(Land.HeightAt(x, z), height);
            Assert.Equal(Land.WaterAt(x, z) > height, wet);
        }
    }

    [Fact]
    public void A_new_land_is_the_same_before_and_after_saving()
    {
        var made = new LandMap(LandGenerator.Create(9, 220));
        string path = Path.GetTempFileName();
        try
        {
            made.Save(path);
            var loaded = LandMap.Load(path);
            Assert.Equal(made.Id, loaded.Id);
            for (int z = -256; z <= 256; z += 3)
                for (int x = -256; x <= 256; x++)
                {
                    Assert.Equal(made.HeightAt(x, z), loaded.HeightAt(x, z));
                    Assert.Equal((made.BiomeAt(x, z), made.IsBedrock(x, z), made.IsRoad(x, z)), (loaded.BiomeAt(x, z), loaded.IsBedrock(x, z), loaded.IsRoad(x, z)));
                }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_damaged_map_is_refused_rather_than_played()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "testland.cwmap"));
        LandMap.Load(file);
        var cut = file[..^10];
        Assert.Throws<InvalidDataException>(() => LandMap.Load(cut));
        file[file.Length / 2] ^= 1;
        Assert.Throws<InvalidDataException>(() => LandMap.Load(file));
        Assert.Throws<InvalidDataException>(() => LandMap.Load([1, 2, 3]));
    }

    [Fact]
    public void Harsh_regions_are_far_from_where_people_start()
    {
        Assert.Equal(5, Land.Starts.Count);
        foreach (var start in Land.Starts)
        {
            Assert.True(new Vector2(start.X, start.Z).Length() < 1300f);
            for (int i = 0; i < 300; i++)
            {
                float a = i * 2.4f, r = MathF.Sqrt(i / 300f) * 300f;
                Assert.Contains(Land.BiomeAt((int)(start.X + MathF.Cos(a) * r), (int)(start.Z + MathF.Sin(a) * r)), new[] { Biome.Meadow, Biome.Forest, Biome.Highlands });
            }
            // Level enough to arrive on
            for (int i = 0; i < 50; i++)
                Assert.InRange(Land.SurfaceAt(start.X + MathF.Cos(i) * i * 0.4f, start.Z + MathF.Sin(i) * i * 0.4f) - Land.SurfaceAt(start.X, start.Z), -1f, 1f);
        }
        var regions = new HashSet<Biome>();
        for (int z = -3900; z < 3900; z += 50)
            for (int x = -3900; x < 3900; x += 50)
            {
                var biome = Land.RoughlyAt(x, z).Biome;
                regions.Add(biome);
                if (biome is Biome.Volcanic or Biome.Jungle)
                    Assert.True(x * x + z * z > 1500 * 1500);
            }
        Assert.Equal(9, regions.Count);
    }

    [Fact]
    public void Carts_can_follow_every_road()
    {
        int seen = 0;
        for (int z = -3900; z < 3900; z += 2)
            for (int x = -3900; x < 3900; x += 32)
            {
                if (!Land.IsRoad(x, z))
                    continue;
                seen++;
                // Fords are shallow enough for wheels.
                if (Land.WaterAt(x, z) - Land.HeightAt(x, z) is var deep && !float.IsNaN(deep))
                    Assert.True(deep < 0.8f, $"{deep} m deep at {x},{z}");
            }
        Assert.True(seen > 500, $"{seen}");
    }

    [Fact]
    public void A_larger_land_has_more_islands()
    {
        var rules = GatherTests.Data.Islands ?? LivingTests.Real.Islands!;
        var islands = new WorldIslands(Land, rules, null, 0, 6f, new Random(3));
        Assert.InRange(islands.All.Values.Count(i => !i.Shape.Far), rules.Count * 3, rules.Count * 4);
        Assert.InRange(islands.All.Values.Count(i => i.Shape.Far), rules.Far!.Count * 2, rules.Far.Count * 4);
    }
}
