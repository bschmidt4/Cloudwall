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
    [InlineData("\"clear\": 6, \"cloudy\": 3, \"rain\": 1.5, \"storm\": 0.5, \"fog\": 0.4", "\"clear\": 0, \"cloudy\": 0, \"rain\": 0, \"storm\": 0", "meadow")]
    [InlineData("\"canyon\": { \"clear\": 10", "\"canyon\": { \"blizzard\": 1, \"clear\": 10", "blizzard")]
    [InlineData("\"boltReach\": 3.5", "\"boltReach\": 0", "boltReach")]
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

    // --- Strong weather ---------------------------------------------------------------------------

    [Fact]
    public void Strong_weather_is_announced_a_minute_before_and_a_storm_is_not()
    {
        var sand = new RegionSky(SkyKind.Clear, SkyKind.Sandstorm, 300);
        Assert.True(sand.IsComing(300 + 59 * 30));
        Assert.Equal(default, sand.At(300 + 59 * 30));
        Assert.False(sand.IsComing(300 + 61 * 30));
        Assert.Equal(0.5f, sand.At(300 + 70 * 30).Sand, 3);
        Assert.Equal(SkyState.Of(SkyKind.Sandstorm), sand.At(1e9));
        Assert.False(new RegionSky(SkyKind.Clear, SkyKind.Storm, 300).IsComing(301));
        // It goes away at once, and is there at once if a server begins with it.
        Assert.Equal(0.5f, new RegionSky(SkyKind.Sandstorm, SkyKind.Clear, 300).At(600).Sand, 3);
        Assert.Equal(1f, new RegionSky(SkyKind.Fog, SkyKind.Fog, 0).At(0).Mist);
    }

    [Fact]
    public void Every_region_has_weather_of_its_own()
    {
        Assert.True(Real.Weather!.Regions[Biome.Canyon].Sandstorm > 0f && Real.Weather.Regions[Biome.Mountains].Blizzard > 0f && Real.Weather.Regions[Biome.Swamp].Fog > 0f);
        Assert.True(Real.Weather.Regions[Biome.Volcanic] is { Ash: > 0f, Eruption: > 0f });
        Assert.All(Real.Weather.Regions, r => Assert.True(r.Key == Biome.Volcanic || r.Value is { Ash: 0f, Eruption: 0f }));
        Assert.Equal(SkyKind.Eruption, Real.Weather.Regions[Biome.Volcanic].Pick(1f));
    }

    private static readonly Vector3 Canyon = LivingTests.In("Canyon");
    private static Vector3 Upwind => -new Vector3(SkyState.WindWay.X, 0f, SkyState.WindWay.Y);

    [Theory]
    [InlineData(SkyKind.Sandstorm, Trouble.Sand)]
    [InlineData(SkyKind.Ash, Trouble.Ash)]
    public void Sand_and_ash_hurt_in_the_open_but_not_with_a_mask(SkyKind sky, Trouble trouble)
    {
        var w = World(Canyon, sky);
        var a = w.Join("a");
        w.Run(30 * 20);
        Assert.Equal(trouble, a.Trouble);
        Assert.InRange(a.Vitals!.Value.Health, 86f, 92f);
        a.GiveItem(Real.Find("reed_mask")!.Index, 1);
        w.Run(5);
        a.Wear(0);
        w.Run(60);
        Assert.Equal(Trouble.None, a.Trouble);
        float before = a.Vitals!.Value.Health;
        w.Run(30 * 20);
        Assert.True(a.Vitals!.Value.Health >= before);
    }

    [Fact]
    public void A_wall_against_the_wind_keeps_off_sand_and_a_roof_ash()
    {
        foreach (var (sky, trouble) in new[] { (SkyKind.Sandstorm, Trouble.Sand), (SkyKind.Ash, Trouble.Ash) })
        {
            var w = World(Canyon, sky);
            var a = w.Join("a");
            Func<Vector3, Vector3, bool> roof = (from, to) => to.Y > from.Y + 5f, wall = (from, to) => Vector3.Dot(Vector3.Normalize(to - from), Upwind) > 0.95f,
                behind = (from, to) => Vector3.Dot(Vector3.Normalize(to - from), Upwind) < -0.95f;
            foreach (var (stands, helps) in new[] { (roof, sky == SkyKind.Ash), (wall, sky == SkyKind.Sandstorm), (behind, false) })
            {
                w.Ground.Wall = stands;
                w.Run(65);
                Assert.Equal(helps ? Trouble.None : trouble, a.Trouble);
            }
        }
    }

    [Fact]
    public void Whoever_stays_in_a_sandstorm_dies_of_it()
    {
        var w = World(Canyon, SkyKind.Sandstorm);
        var a = w.Join("a");
        var died = new List<DeathCause>();
        a.Died += (cause, _) => died.Add(cause);
        w.Server.VitalsOf(1, new Vitals { Health = 2f });
        w.Run(30 * 6);
        Assert.Equal([DeathCause.Sand], died);
    }

    /// <summary>By day. A fur cloak alone is not enough, but whoever is dressed for it has the time to find shelter.</summary>
    [Fact]
    public void A_blizzard_is_much_colder_than_a_storm()
    {
        float Feels(SkyKind sky, string? wears = null)
        {
            var w = World(LivingTests.In("Mountains"), sky);
            var a = w.Join("a");
            if (wears != null)
            {
                a.GiveItem(Real.Find(wears)!.Index, 1);
                w.Run(5);
                a.Wear(0);
            }
            w.Run(90);
            return a.Weather.Feels;
        }
        float bare = Feels(SkyKind.Blizzard);
        Assert.Equal(Real.Weather!.Strong.FrostChill, Feels(SkyKind.Storm) - bare, 1);
        Assert.InRange(bare, -2.54f, -2.2f);
        Assert.InRange(Feels(SkyKind.Blizzard, "bear_cloak"), -1.5f, -1f);
    }

    [Fact]
    public void Fog_makes_the_poison_air_swell()
    {
        var land = MainlandTests.Land;
        var swamp = land.Places.First(p => p.Name == "Swamp 1");
        var air = new TerrainMap(land).Flora.Air;
        var hollow = air.Near(swamp.X, swamp.Z, 900f).Select(h => h.Hollow).First();
        bool Alone(Vector3 p, float swell) => air.Near(p.X, p.Z, 60f).Count(h => h.Hollow.Holds(p, swell)) == 1;
        var beside = Enumerable.Range(0, 16).Select(i => hollow.At + new Vector3(MathF.Cos(i * 0.39f), 0f, MathF.Sin(i * 0.39f)) * hollow.Radius * 1.5f).First(p => Alone(p, 2f));
        Assert.False(air.Holds(beside));
        Assert.True(air.Holds(beside, SkyState.Of(SkyKind.Fog).Swell));
        Assert.All(air.Near(swamp.X, swamp.Z, 900f), h => Assert.True(h.Hollow.Radius * 2f <= BadAir.Cell / 2f));
    }

    /// <summary>Runs until something comes down right where someone stands.</summary>
    private static (ClientSession Who, LivingTests.World World, List<(StrikeKind Kind, Vector3 At, uint Lands)> Seen, List<DeathCause> Hurt) Under(StrikeKind kind, Vector3 at, Func<Vector3, Vector3, bool>? wall = null, string? wears = null)
    {
        // Rarely by itself, so that only the one below counts.
        var w = World(at, SkyKind.Cloudy);
        var a = w.Join("a");
        w.Ground.Wall = wall;
        var seen = new List<(StrikeKind, Vector3, uint)>();
        var hurt = new List<DeathCause>();
        a.Strike += (k, p, t) => seen.Add((k, p, t));
        a.Hurt += (cause, _, _) => hurt.Add(cause);
        if (wears != null)
        {
            a.GiveItem(Real.Find(wears)!.Index, 1);
            w.Run(5);
            a.Wear(0);
            w.Run(5);
        }
        w.Server.Aim(kind, a.Here.X + 1f, a.Here.Z);
        w.Run(100);
        return (a, w, seen, hurt);
    }

    /// <summary>Far from any start and any tree.</summary>
    private static Vector3 Bare()
    {
        var flora = new TerrainMap(Land).Flora;
        return (from r in Enumerable.Range(40, 80) from i in Enumerable.Range(0, 12)
            let x = Canyon.X + r * 4f * MathF.Cos(i * 0.52f) let z = Canyon.Z + r * 4f * MathF.Sin(i * 0.52f)
            where flora.TreeNear(x, z, 25f) == null && Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(x, z)) > 120f) && Land.WaterAt(x, z, out _) is var water && !(water > Land.SurfaceAt(x, z)) && Land.BiomeAt((int)x, (int)z) == Biome.Canyon
            select new Vector3(x, Land.SurfaceAt(x, z), z)).First();
    }

    [Theory]
    [InlineData(StrikeKind.Lightning, DeathCause.Lightning)]
    [InlineData(StrikeKind.Rock, DeathCause.Rock)]
    public void What_comes_from_the_sky_is_seen_first_and_hurts_whoever_stays(StrikeKind kind, DeathCause cause)
    {
        var (a, w, seen, hurt) = Under(kind, Bare());
        var strike = Assert.Single(seen);
        Assert.Equal(kind, strike.Kind);
        Assert.InRange((int)(w.Server.CurrentTick - strike.Lands), 10, 60);
        Assert.Equal([cause], hurt);
        float harm = kind == StrikeKind.Rock ? Real.Weather!.Strong.RockHarm : Real.Weather!.Strong.BoltHarm;
        Assert.InRange(a.Vitals!.Value.Health, 100f - harm - 1f, 100f - harm + 1f);
        // Armor helps against a rock, but not against lightning.
        (a, _, _, _) = Under(kind, Bare(), wears: "hide_vest");
        Assert.Equal(kind == StrikeKind.Rock, a.Vitals!.Value.Health > 100f - harm + 5f);
        // Below a roof nobody is hurt.
        (a, _, seen, hurt) = Under(kind, Bare(), (from, to) => to.Y > from.Y + 5f);
        Assert.Single(seen);
        Assert.Empty(hurt);
    }

    [Fact]
    public void Nobody_asleep_is_struck_and_neither_is_whoever_stands_below_a_high_house()
    {
        // On what is built, for whoever stands on it. Those beside it are far enough below.
        var at = Bare();
        var w = World(at, SkyKind.Cloudy);
        var a = w.Join("a");
        var hurt = new List<DeathCause>();
        a.Hurt += (cause, _, _) => hurt.Add(cause);
        w.Server.AddBuilding(at + new Vector3(3f, 0.2f, 0f), 0f, [(Real.PieceOf(Real.Find("stone_foundation"))!, default)], "ben");
        float roof = at.Y + 9f;
        w.Ground.Wall = (from, to) => from.Y > roof && to.Y <= roof && from.X == to.X && from.Z == to.Z;
        w.Server.Aim(StrikeKind.Rock, at.X + 1f, at.Z);
        Assert.InRange(Assert.Single(w.Server.Strikes).At.Y, roof - 4f, roof + 1f);
        w.Run(100);
        Assert.Empty(hurt);
        w.Ground.Wall = null;
        w.Net.ServerEnd.RaiseDisconnected(0, "");
        w.Clients.Remove(a);
        w.Run(30 * 20);
        var health = w.Server.StateOf(1);
        w.Server.Aim(StrikeKind.Rock, at.X + 1f, at.Z);
        w.Run(100);
        Assert.Equal(health, w.Server.StateOf(1));
    }

    [Fact]
    public void Slopes_and_boulders_keep_off_sand_too()
    {
        // Somewhere with a steep slope against the wind
        var place = (from r in Enumerable.Range(5, 100) from i in Enumerable.Range(0, 16)
            let x = Canyon.X + r * 4f * MathF.Cos(i * 0.39f) let z = Canyon.Z + r * 4f * MathF.Sin(i * 0.39f)
            where Land.BiomeAt((int)x, (int)z) == Biome.Canyon && Land.SurfaceAt(x + Upwind.X * 3f, z + Upwind.Z * 3f) > Land.SurfaceAt(x, z) + 3f
                && Land.WaterAt(x, z, out _) is var water && !(water > Land.SurfaceAt(x, z))
            select new Vector3(x, Land.SurfaceAt(x, z), z)).First();
        var w = World(place, SkyKind.Sandstorm);
        var a = w.Join("a");
        w.Run(65);
        Assert.Equal(Trouble.None, a.Trouble);
    }

    [Fact]
    public void Strong_weather_never_comes_twice_in_a_row()
    {
        foreach (var region in Real.Weather!.Regions.Values)
            foreach (var sky in Enum.GetValues<SkyKind>().Where(k => k > SkyKind.Storm))
                for (float roll = 0f; roll <= 1f; roll += 0.05f)
                    Assert.NotEqual(sky, region.Pick(roll, sky));
    }

    [Fact]
    public void Lightning_goes_into_a_tree_nearby_and_never_to_where_people_arrive()
    {
        var w = World(Bare(), SkyKind.Cloudy);
        var a = w.Join("a");
        var flora = w.Map.Flora;
        var tree = (from x in Enumerable.Range(-12, 24) from z in Enumerable.Range(-12, 24) from p in flora.InTile((x, z))
            where p.Kind == PropKind.Pine && Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(p.Position.X, p.Position.Z)) > 200f) select p).First();
        w.Server.Aim(StrikeKind.Lightning, tree.Position.X + 0.6f, tree.Position.Z);
        Assert.Equal(tree.Position.X, Assert.Single(w.Server.Strikes).At.X);
        w.Server.Aim(StrikeKind.Rock, Meadow.X + 20f, Meadow.Z);
        Assert.Single(w.Server.Strikes);
        // Not two in the same place either
        w.Server.Aim(StrikeKind.Lightning, tree.Position.X, tree.Position.Z + 0.5f);
        Assert.Single(w.Server.Strikes);
    }

    [Fact]
    public void Lightning_strikes_around_people_in_a_storm_more_closely_if_they_bear_iron()
    {
        (int Count, float Away) Watch(SkyKind sky, string? wears)
        {
            var at = Bare();
            var w = World(at, sky, LivingTests.With(("boltSeconds", "2"), ("boltHarm", "0")));
            var a = w.Join("a");
            var seen = new List<float>();
            a.Strike += (_, p, _) => seen.Add(Vector2.Distance(new(p.X, p.Z), new(a.Here.X, a.Here.Z)));
            if (wears != null)
            {
                a.GiveItem(Real.Find(wears)!.Index, 1);
                w.Run(5);
                a.Wear(0);
            }
            w.Run(30 * 90);
            return (seen.Count, seen.Count == 0 ? 0f : seen.Skip(3).Max());
        }
        Assert.Equal(0, Watch(SkyKind.Rain, null).Count);
        var bare = Watch(SkyKind.Storm, null);
        var iron = Watch(SkyKind.Storm, "iron_vest");
        Assert.True(bare.Count > 15 && iron.Count > 8, $"{bare} {iron}");
        // A tree may draw it a little further away.
        Assert.InRange(bare.Away, 14f, 38.5f);
        Assert.InRange(iron.Away, 1f, 10.5f);
    }

    [Fact]
    public void Some_rocks_leave_black_glass()
    {
        var w = World(Bare(), SkyKind.Eruption, LivingTests.With(("rockSeconds", "1"), ("rockHarm", "0"), ("rockGlass", "1"), ("ashHarm", "0")));
        var a = w.Join("a");
        w.Run(30 * 20);
        var glass = Real.Find("black_glass")!.Index;
        Assert.True(a.Objects.Values.Count(o => o.Items.Item == glass) >= 3);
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
