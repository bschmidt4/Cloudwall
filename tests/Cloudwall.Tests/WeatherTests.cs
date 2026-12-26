using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

public sealed class WeatherTests
{
    private static readonly LandMap Land = GatherTests.Land;
    private static readonly GameData Real = LivingTests.Real;
    private static readonly Vector3 Meadow = LivingTests.In(Land.Starts.First(s => Land.BiomeAt((int)s.X, (int)s.Z) == Biome.Meadow).Name);

    private static LivingTests.World World(Vector3 at, SkyKind? sky, GameData? data = null) => new(at, data ?? Real, sky: sky);

    [Fact]
    public void A_sky_changes_little_by_little_and_stays()
    {
        var sky = new RegionSky(SkyKind.Clear, SkyKind.Storm, 300);
        Assert.Equal(default, sky.At(100));
        Assert.Equal(default, sky.At(300));
        Assert.Equal(0.5f, sky.At(600).Falling, 3);
        Assert.Equal(SkyState.Of(SkyKind.Storm), sky.At(1e9));
    }

    [Fact]
    public void Each_sky_comes_as_often_as_the_rules_say()
    {
        var region = new RegionWeather(5, 3, 1.5f, 0.5f);
        var count = Enumerable.Range(0, 1000).GroupBy(i => region.Pick(i / 1000f)).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal([500, 300, 150, 50], [count[SkyKind.Clear], count[SkyKind.Cloudy], count[SkyKind.Rain], count[SkyKind.Storm]]);
        Assert.Equal(SkyKind.Rain, new RegionWeather(0, 0, 1, 0).Pick(1f));
        Assert.Equal(SkyKind.Clear, new RegionWeather(1, 0, 0, 0).Pick(1f));
    }

    [Theory]
    [InlineData("\"longestMinutes\": 40", "\"longestMinutes\": 4", "longestMinutes")]
    [InlineData("\"clear\": 6, \"cloudy\": 3, \"rain\": 1.5, \"storm\": 0.5", "\"clear\": 0, \"cloudy\": 0, \"rain\": 0, \"storm\": 0", "meadow")]
    [InlineData("\"canyon\": { \"clear\"", "\"desert\": { \"clear\"", "canyon")]
    [InlineData("\"windChill\": 0.4", "\"windChill\": -1", "windChill")]
    public void Bad_weather_rules_are_refused(string good, string bad, string about)
    {
        string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
        string rules = At("rules.json");
        Assert.Contains(good, rules);
        var e = Assert.Throws<InvalidDataException>(() => GameData.Parse(At("items.json"), rules.Replace(good, bad), At("recipes.json"), At("pieces.json"), At("dishes.json")));
        Assert.Contains(about, e.Message);
    }

    [Fact]
    public void Everyone_sees_the_same_rain_begin_also_who_joins_later()
    {
        var w = World(Meadow, SkyKind.Clear);
        var a = w.Join("a");
        var b = w.Join("b");
        a.ChangeSky(SkyKind.Rain);
        w.Run(150);
        var c = w.Join("c");
        var begun = a.SkyTurning(Biome.Meadow);
        Assert.Equal(SkyKind.Rain, begun!.Value.To);
        Assert.Equal(begun, b.SkyTurning(Biome.Meadow));
        Assert.Equal(begun, c.SkyTurning(Biome.Meadow));
        Assert.InRange(a.SkyOver(Biome.Meadow, w.Server.CurrentTick).Falling, 0.05f, 0.3f);
        // Only there
        Assert.Equal(default, a.SkyOver(Biome.Forest, w.Server.CurrentTick));
    }

    [Fact]
    public void Rain_wets_whoever_has_no_roof_and_they_dry_under_one()
    {
        var w = World(Meadow, SkyKind.Rain, LivingTests.With(("wetSeconds", "3")));
        var a = w.Join("a");
        w.Run(60);
        Assert.True(a.Weather.Wet);
        Assert.True(a.Weather.Feels < -0.4f);
        // Only looking straight up meets a roof.
        w.Ground.Wall = (from, to) => to.Y > from.Y + 5f;
        w.Run(150);
        Assert.False(a.Weather.Wet);
        w.Ground.Wall = null;
        w.Run(60);
        Assert.True(a.Weather.Wet);
    }

    [Fact]
    public void Clouds_wet_nobody_and_neither_does_snow()
    {
        var w = World(Meadow, SkyKind.Cloudy);
        var a = w.Join("a");
        w.Run(90);
        Assert.False(a.Weather.Wet);
        w = World(LivingTests.In("Mountains"), SkyKind.Storm);
        a = w.Join("a");
        w.Run(90);
        Assert.False(a.Weather.Wet);
        float storm = a.Weather.Feels;
        w = World(LivingTests.In("Mountains"), SkyKind.Clear);
        a = w.Join("a");
        w.Run(90);
        Assert.Equal(Real.Weather!.WindChill, a.Weather.Feels - storm, 1);
    }

    [Theory]
    [InlineData(SkyKind.Rain, false)]
    [InlineData(SkyKind.Storm, true)]
    public void A_tree_keeps_rain_off_but_not_a_storm(SkyKind sky, bool wet)
    {
        var flora = new TerrainMap(Land).Flora;
        var tree = (from x in Enumerable.Range(-12, 24) from z in Enumerable.Range(-12, 24) from p in flora.InTile((x, z))
            where p.Kind == PropKind.Broadleaf && Land.BiomeAt((int)p.Position.X, (int)p.Position.Z) == Biome.Meadow select p).First();
        var beside = tree.Position + new Vector3(1.2f, 0f, 0f);
        Assert.NotNull(flora.CrownOver(beside));
        Assert.Null(flora.CrownOver(tree.Position + new Vector3(0f, 10f, 0f)));
        var w = World(beside with { Y = Land.SurfaceAt(beside.X, beside.Z) }, sky);
        var a = w.Join("a");
        w.Run(90);
        Assert.Equal(wet, a.Weather.Wet);
        Assert.Equal(wet, a.Weather.Feels < -Vitals.Pleasant);
        if (sky == SkyKind.Rain)
        {
            var (x, z) = TerrainMap.TileOf((int)tree.Position.X, (int)tree.Position.Z);
            w.Map.Flora.Remove(new PropId((short)x, (short)z, tree.Index));
            w.Run(60);
            Assert.True(a.Weather.Wet);
        }
    }

    /// <summary>The meadow is safe for whoever is dry, whatever the hour, and clouds alone do no harm.</summary>
    [Fact]
    public void Shelter_from_the_rain_and_a_cloudy_sky_are_never_too_cold()
    {
        foreach (var (place, sky, time, roof) in new[]
        {
            (Meadow, SkyKind.Cloudy, 0.9f, false), (LivingTests.In("Highlands"), SkyKind.Cloudy, 0.3f, false), (Meadow, SkyKind.Rain, 0.9f, true),
        })
        {
            var w = new LivingTests.World(place, Real, time: time, sky: sky);
            if (roof)
                w.Ground.Wall = (from, to) => to.Y > from.Y + 5f;
            var a = w.Join("a");
            w.Run(60);
            Assert.False(a.Weather.Wet);
            Assert.InRange(a.Weather.Feels, -Vitals.Pleasant, 0f);
        }
    }

    [Fact]
    public void The_weather_changes_by_itself_and_never_too_soon()
    {
        var w = World(Meadow, null, LivingTests.With(("shortestMinutes", "0.05"), ("longestMinutes", "0.1")));
        var a = w.Join("a");
        var seen = new List<RegionSky>();
        for (int i = 0; i < 9000; i++)
        {
            w.Run(1);
            if (a.SkyTurning(Biome.Meadow) is { } sky && (seen.Count == 0 || seen[^1] != sky))
                seen.Add(sky);
        }
        Assert.True(seen.Count > 10, $"only {seen.Count} changes");
        for (int i = 2; i < seen.Count; i++)
        {
            Assert.Equal(seen[i - 1].To, seen[i].From);
            Assert.True(seen[i].Since - seen[i - 1].Since >= 0.05f * 60 * SimConfig.TickRate);
        }
    }

    [Fact]
    public void Only_test_servers_let_players_change_it()
    {
        var w = new LivingTests.World(Meadow, Real, shortcuts: false);
        var a = w.Join("a");
        a.ChangeSky(SkyKind.Storm);
        w.Run(30);
        Assert.Equal(SkyKind.Clear, a.SkyTurning(Biome.Meadow)!.Value.To);
    }
}
