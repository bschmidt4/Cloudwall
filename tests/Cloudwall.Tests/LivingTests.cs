using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

public sealed class LivingTests : IDisposable
{
    internal static string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    internal static readonly GameData Real = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"), At("dishes.json"));
    private static readonly LivingRules Rules = Real.Living!;
    private static readonly LandMap Land = GatherTests.Land;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-living").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>The real rules, with some numbers changed.</summary>
    internal static GameData With(params (string Name, string Value)[] changes)
    {
        string rules = At("rules.json");
        foreach (var (name, value) in changes)
            rules = System.Text.RegularExpressions.Regex.Replace(rules, $"\"{name}\": [0-9.]+", $"\"{name}\": {value}");
        return GameData.Parse(At("items.json"), rules, At("recipes.json"), At("pieces.json"), At("dishes.json"));
    }

    internal sealed class World
    {
        public readonly FakeNetwork Net = new(1);
        public readonly GameServer Server;
        public readonly TerrainMap Map = new(Land);
        public readonly GatherTests.Ground Ground;
        public readonly List<ClientSession> Clients = [];
        private int _tick;
        /// <summary>What each player does. Nothing if left out.</summary>
        public Func<ClientSession, (float X, float Y, float Yaw, Buttons Buttons)>? Play;
        public double Now => _tick * (double)SimConfig.TickDelta;

        public World(Vector3 spawn, GameData data, IWorldStore? store = null, float? time = 0.3f, bool shortcuts = true, SkyKind? sky = SkyKind.Clear)
        {
            Ground = new GatherTests.Ground(Map);
            Server = new GameServer(Net.ServerEnd, Ground, new ServerOptions
            {
                Terrain = Map, Store = store, Data = data, ObjectPhysics = new FakeObjectPhysics(), AllowShortcuts = shortcuts,
                VoidHeight = -850f, SpawnPoint = (_, _) => spawn, TimeOfDay = time, Sky = sky, Tame = true, Islands = false,
            });
        }

        public ClientSession Join(string name)
        {
            var c = new ClientSession(Net.AddClient(), name, null, Land);
            Clients.Add(c);
            Run(10);
            return c;
        }

        public void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in Clients)
                {
                    c.Poll(Now);
                    var (x, y, yaw, buttons) = Play?.Invoke(c) ?? default;
                    c.Tick(x, y, yaw, buttons, Now);
                }
            }
        }

        public float TimeFor(ClientSession c) => c.DayTimeAt(c.ServerTick(Now))!.Value;
    }

    internal static Vector3 In(string region) => Land.Starts.Concat(Land.Places).First(p => p.Name == region) is var p ? new Vector3(p.X, Land.SurfaceAt(p.X, p.Z), p.Z) : default;
    private static readonly Vector3 Meadow = new(Land.Starts[0].X, Land.SurfaceAt(Land.Starts[0].X, Land.Starts[0].Z), Land.Starts[0].Z);

    /// <summary>Dry ground right beside a lake.</summary>
    internal static Vector3 Shore()
    {
        var lake = Land.Places.First(p => p.Name == "Lake 1");
        float r = 0;
        while (Land.WaterAt(lake.X + r, lake.Z, out _) > Land.SurfaceAt(lake.X + r, lake.Z) + 0.05f)
            r += 0.5f;
        r += 0.8f;
        return new Vector3(lake.X + r, Land.SurfaceAt(lake.X + r, lake.Z), lake.Z);
    }

    // --- Rules ----------------------------------------------------------------------------------

    [Fact]
    public void Day_and_night_follow_each_other_without_jumps()
    {
        Assert.Equal(0f, DayTime.At(3600.0 * 500_000, 60));
        Assert.Equal(0.5f, DayTime.At(3600.0 * 500_000 + 1800, 60));
        Assert.Equal(1f, DayTime.Daylight(0.3f));
        Assert.Equal(0f, DayTime.Daylight(0.9f));
        float before = DayTime.Daylight(1f);
        for (int i = 0; i <= 1000; i++)
        {
            float now = DayTime.Daylight(i / 1000f);
            Assert.InRange(now - before, -0.04f, 0.04f);
            before = now;
        }
        Assert.InRange(Enumerable.Range(0, 1000).Average(i => DayTime.Daylight(i / 1000f)), 0.65, 0.75);
    }

    private static (int Seconds, Vitals End) LiveUntilDead(Vitals v, float feels)
    {
        int seconds = 0;
        for (; !v.Dead && seconds < 20_000; seconds++)
            v.Pass(1f, feels, Rules);
        return (seconds, v);
    }

    [Fact]
    public void Neglect_kills_in_the_time_the_plan_says()
    {
        // Water is empty after 40 minutes, food after 60. Between them only one of the two hurts, which takes all health in 10.
        Assert.InRange(LiveUntilDead(new Vitals(), 0f).Seconds, 49 * 60, 51 * 60);
        Assert.InRange(LiveUntilDead(new Vitals { Food = 0f, Water = 0f }, 0f).Seconds, 295, 305);
        Assert.InRange(LiveUntilDead(new Vitals(), -1f).Seconds, 7 * 60 - 5, 7 * 60 + 5);
        Assert.InRange(LiveUntilDead(new Vitals(), 1f).Seconds, 7 * 60 - 5, 7 * 60 + 5);
        Assert.InRange(LiveUntilDead(new Vitals(), -1.3f).Seconds, 6 * 60, 7 * 60);
        var hurt = new Vitals { Health = 1f };
        for (int i = 0; i < 300; i++)
            hurt.Pass(1f, 0f, Rules);
        Assert.Equal(100f, hurt.Health);
    }

    [Fact]
    public void Cold_and_heat_fade_in_pleasant_weather_and_never_flip_over()
    {
        var v = new Vitals { Exposure = -90f };
        for (int i = 0; i < 10; i++)
            v.Pass(1f, 0f, Rules);
        Assert.InRange(v.Exposure, -80f, -70f);
        // Warming up in the heat stops at pleasant before it gets too hot.
        for (int i = 0; i < 44; i++)
            v.Pass(1f, 0.9f, Rules);
        Assert.InRange(v.Exposure, -10f, 0f);
        for (int i = 0; i < 100; i++)
            v.Pass(1f, 0.1f, Rules);
        Assert.Equal(0f, v.Exposure);
    }

    [Fact]
    public void Shelter_shade_and_water_change_what_the_weather_feels_like()
    {
        static float Feels(Biome biome, float light, bool wet = false, bool shade = false, bool indoors = false) =>
            Vitals.Feels(new Surroundings(biome, light, wet, shade, indoors), Rules);
        Assert.Equal(0f, Feels(Biome.Meadow, 1f));
        Assert.Equal(0f, Feels(Biome.Void, 0f));
        Assert.Equal(-1.3f, Feels(Biome.Mountains, 0f), 3);
        Assert.Equal(-0.65f, Feels(Biome.Mountains, 0f, shade: true, indoors: true), 3);
        // A roof alone keeps off the sun but not the cold.
        Assert.Equal(-1.3f, Feels(Biome.Mountains, 0f, shade: true), 3);
        Assert.Equal(0.45f, Feels(Biome.Canyon, 1f, shade: true), 3);
        Assert.Equal(0.4f, Feels(Biome.Canyon, 1f, wet: true), 3);
        Assert.Equal(-1.8f, Feels(Biome.Mountains, 0f, wet: true), 3);
        // A night in the meadow harms nobody, as long as they are dry.
        Assert.InRange(Feels(Biome.Meadow, 0f), -Vitals.Pleasant, 0f);
    }

    [Theory]
    [InlineData("\"dayMinutes\": 60", "\"dayMinutes\": 0", "dayMinutes")]
    [InlineData("\"waterMinutes\": 40", "\"waterMinutes\": 0", "waterMinutes")]
    [InlineData("\"waterMinutes\": 40,", "", "waterMinutes")]
    [InlineData("\"canyon\"", "\"desert\"", "canyon")]
    [InlineData("\"climate\": {", "\"climate\": { \"moon\": { \"day\": 0, \"night\": 0 },", "moon")]
    [InlineData("\"night\": -1.3", "\"night\": -9", "mountains")]
    public void Wrong_rules_are_refused(string find, string replace, string reason)
    {
        Assert.Contains(find, At("rules.json"));
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GameData.Parse(At("items.json"), At("rules.json").Replace(find, replace), At("recipes.json"), At("pieces.json"), At("dishes.json"))).Message);
    }

    // --- Server ---------------------------------------------------------------------------------

    [Fact]
    public void Everyone_sees_the_same_time_whenever_they_join()
    {
        var w = new World(Meadow, Real, time: 0.7f);
        var ann = w.Join("Ann");
        w.Run(3000);
        var ben = w.Join("Ben");
        // 100 seconds of 3600
        Assert.Equal(0.7f + 100f / 3600f, w.TimeFor(ann), 3);
        Assert.Equal(w.TimeFor(ann), w.TimeFor(ben), 4);
        ben.SkipTime(0.5f);
        w.Run(5);
        Assert.Equal(0.2f + 100f / 3600f, w.TimeFor(ann), 2);
        Assert.Equal(w.TimeFor(ann), w.TimeFor(ben), 4);

        var strict = new World(Meadow, Real, shortcuts: false);
        var cat = strict.Join("Cat");
        cat.SkipTime(0.5f);
        strict.Run(5);
        Assert.Equal(0.3f, strict.TimeFor(cat), 2);
    }

    [Fact]
    public void Without_a_fixed_time_the_day_follows_the_real_clock()
    {
        var w = new World(Meadow, Real, time: null);
        var ann = w.Join("Ann");
        float real = DayTime.At(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0, Rules.DayMinutes);
        float apart = MathF.Abs(w.TimeFor(ann) - real);
        Assert.True(MathF.Min(apart, 1f - apart) < 0.01f, $"{w.TimeFor(ann)} instead of {real}");
    }

    [Fact]
    public void Thirst_kills_leaves_a_bag_and_gives_a_fresh_start()
    {
        var data = With(("waterMinutes", "0.1"), ("starveMinutes", "0.1"));
        var w = new World(Meadow, data);
        var ann = w.Join("Ann");
        ann.GiveItem(data.Find("stone")!.Index, 3);
        DeathCause? cause = null;
        ann.Died += (c, _) => cause = c;
        w.Run(30 * 10);
        Assert.True(ann.Vitals is { Water: 0f, Health: > 0f and < 100f });
        Assert.Null(cause);
        w.Run(30 * 3);
        Assert.Equal(DeathCause.Thirst, cause);
        Assert.True(ann.Vitals is { Water: > 60f, Health: 100f });
        Assert.True(ann.Pack.Empty);
        w.Run(30);
        Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop);
    }

    [Theory]
    [InlineData("Mountains", DeathCause.Cold)]
    [InlineData("Canyon", DeathCause.Heat)]
    public void Weather_kills(string region, DeathCause expected)
    {
        var w = new World(In(region), With(("exposeMinutes", "0.1"), ("exposedMinutes", "0.1")));
        var ann = w.Join("Ann");
        DeathCause? cause = null;
        ann.Died += (c, _) => cause ??= c;
        w.Run(30 * 16);
        Assert.Equal(expected, cause);
    }

    [Fact]
    public void A_house_helps_against_the_cold_even_with_one_side_open()
    {
        var w = new World(In("Mountains"), Real);
        var ann = w.Join("Ann");
        w.Run(30);
        Assert.Equal(-0.8f, ann.Weather.Feels, 2);
        var walls = new List<Vector3> { Vector3.UnitY };
        w.Ground.Wall = (from, to) => walls.Contains(Vector3.Normalize(to - from));
        w.Run(60);
        Assert.Equal(-0.8f, ann.Weather.Feels, 2);
        walls.AddRange([Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ]);
        w.Run(60);
        Assert.Equal(-0.4f, ann.Weather.Feels, 2);
        // Windows all around, open between 1 and 2.2 m above the floor
        w.Ground.Wall = (from, to) => to.Y > from.Y || from.Y - ann.Predicted.Position.Y is < 1f or > 2.2f;
        w.Run(60);
        Assert.Equal(-0.4f, ann.Weather.Feels, 2);
    }

    [Fact]
    public void Drinking_needs_water_in_reach_and_takes_time()
    {
        var data = With(("waterMinutes", "0.5"));
        var w = new World(Shore(), data);
        var ann = w.Join("Ann");
        w.Run(30 * 15);
        float before = ann.Vitals!.Value.Water;
        Assert.InRange(before, 40f, 60f);
        for (int i = 0; i < 5; i++)
            ann.Drink();
        w.Run(5);
        Assert.InRange(ann.Vitals!.Value.Water, before + 20f, before + 25f);

        var dry = new World(Meadow, data);
        var ben = dry.Join("Ben");
        dry.Run(30 * 15);
        before = ben.Vitals!.Value.Water;
        ben.Drink();
        dry.Run(5);
        Assert.True(ben.Vitals!.Value.Water <= before);
    }

    [Fact]
    public void Nobody_drinks_through_a_wall_or_with_full_hands()
    {
        var w = new World(Shore(), With(("waterMinutes", "0.5")));
        var ann = w.Join("Ann");
        w.Run(30 * 15);
        bool walled = true;
        w.Ground.Wall = (_, _) => walled;
        float before = ann.Vitals!.Value.Water;
        ann.Drink();
        w.Run(5);
        Assert.True(ann.Vitals!.Value.Water <= before);
        walled = false;
        Assert.NotNull(Drinking.WaterNear(w.Map, ann.Predicted, w.Ground));
        Assert.Null(Drinking.WaterNear(w.Map, ann.Predicted with { Burden = Burden.Shoulder }, w.Ground));
    }

    [Fact]
    public void From_a_floor_over_water_they_drink_what_is_beside_it()
    {
        var w = new World(Shore(), With(("waterMinutes", "0.5")));
        var ann = w.Join("Ann");
        w.Run(30 * 15);
        var nearest = Drinking.WaterNear(w.Map, ann.Predicted, null)!.Value;
        w.Ground.Wall = (_, to) => Vector3.Distance(to, nearest) < 0.1f;
        float before = ann.Vitals!.Value.Water;
        ann.Drink();
        w.Run(5);
        Assert.True(ann.Vitals!.Value.Water > before + 20f);
    }

    [Fact]
    public void Joining_again_and_again_neither_stops_time_nor_dries_anyone()
    {
        var w = new World(In("Highlands"), With(("waterMinutes", "1")));
        void Again()
        {
            w.Clients.Clear();
            w.Join("Ann");
        }
        Again();
        // Long enough to be remembered
        w.Run(30 * 11);
        w.Server.VitalsOf(1, new Vitals { WetFor = 30f });
        float before = 100f;
        // Each visit lasts less than a second.
        for (int i = 0; i < 60; i++)
            Again();
        var after = w.Clients[0].Vitals!.Value;
        // 600 ticks are 20 seconds of 60.
        Assert.InRange(after.Water, before - 37f, before - 28f);
        Assert.True(w.Clients[0].Weather.Wet);
        w.Run(30 * 15);
        Assert.False(w.Clients[0].Weather.Wet);
    }

    [Fact]
    public void Needs_wait_while_logged_out_and_survive_a_restart()
    {
        string path = Path.Combine(_folder, "world.db");
        var data = With(("waterMinutes", "1"), ("foodMinutes", "2"));
        Vitals left;
        using (var store = new SqliteWorldStore(path))
        {
            var w = new World(In("Mountains"), data, store);
            var ann = w.Join("Ann");
            w.Run(30 * 20);
            left = ann.Vitals!.Value;
            w.Net.ServerEnd.RaiseDisconnected(0, "");
            w.Clients.Clear();
            w.Run(30 * 30);
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var ann = new World(In("Mountains"), data, store).Join("Ann");
            Assert.InRange(ann.Vitals!.Value.Water, left.Water - 4f, left.Water);
            Assert.InRange(ann.Vitals!.Value.Food, left.Food - 3f, left.Food);
            Assert.InRange(ann.Vitals!.Value.Exposure, left.Exposure - 2f, left.Exposure + 1f);
            Assert.True(left is { Water: < 80f, Exposure: < -5f });
        }
    }

    [Fact]
    public void Worlds_without_living_rules_have_no_needs_and_no_days()
    {
        var w = new World(Meadow, GatherTests.Data);
        var ann = w.Join("Ann");
        w.Run(100);
        Assert.Null(ann.Vitals);
        Assert.Null(ann.DayTimeAt(100));
    }
}
