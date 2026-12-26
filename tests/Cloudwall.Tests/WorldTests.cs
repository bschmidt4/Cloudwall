using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Cloudwall.WorldGen;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Checks the mainland that ships with the game.</summary>
public class LandTests
{
    private static readonly LandMap Land = LandMap.Load(Path.Combine(AppContext.BaseDirectory, "mainland.cwmap"));

    [Fact]
    public void Every_region_has_a_level_dry_start_point_of_its_own()
    {
        Assert.Equal(5, Land.Starts.Count);
        Assert.Equal(5, Land.Starts.Select(s => Land.BiomeAt((int)s.X, (int)s.Z)).Distinct().Count());
        foreach (var s in Land.Starts)
            for (int dz = -8; dz <= 8; dz++)
                for (int dx = -8; dx <= 8; dx++)
                {
                    Assert.True(MathF.Abs(Land.HeightAt((int)s.X + dx, (int)s.Z + dz) - Land.HeightAt((int)s.X, (int)s.Z)) < 1.5f, s.Name);
                    Assert.False(Land.HasWater((int)s.X + dx, (int)s.Z + dz));
                }
    }

    [Fact]
    public void Rivers_reach_the_edge_and_never_flow_uphill()
    {
        var mouths = Land.Places.Where(p => p.Name.StartsWith("River mouth")).ToList();
        Assert.Equal(3, mouths.Count);
        foreach (var mouth in mouths)
            Assert.True(Land.IsBedrock((int)mouth.X, (int)mouth.Z) && Land.HasWater((int)mouth.X, (int)mouth.Z));
        for (int z = -1000; z < 1000; z += 3)
            for (int x = -1000; x < 1000; x += 3)
            {
                float here = Land.WaterAt(x, (float)z, out var flow);
                if (!(flow.Length() > 0.5f))
                    continue;
                Assert.True(flow.Length() < 1.2f);
                var along = Vector3.Normalize(flow) * 2f;
                float next = Land.WaterAt(x + along.X, z + along.Z, out _);
                Assert.False(next > here + 0.05f, $"water rises at {x},{z}: {here} to {next}");
            }
    }

    [Fact]
    public void The_land_stays_well_above_the_clouds_and_saves_exactly()
    {
        for (int i = 0; i < Land.Edge.Count; i++)
        {
            float a = MathF.Tau * i / Land.Edge.Count, r = Land.Edge[i] - 3f;
            float h = Land.HeightAt((int)(MathF.Cos(a) * r), (int)(MathF.Sin(a) * r));
            Assert.True(h > 0f, $"edge is at {h} m");
        }
        var small = new LandMap(LandGenerator.Create(7, 220));
        string path = Path.GetTempFileName();
        small.Save(path);
        Assert.Equal(small.Id, LandMap.Load(path).Id);
        File.Delete(path);
    }

    [Fact]
    public void Trees_keep_clear_of_starts_water_and_the_edge()
    {
        var flora = new Flora(Land);
        int count = 0;
        for (int z = -16; z < 16; z++)
            for (int x = -16; x < 16; x++)
                foreach (var p in flora.InTile((x, z)))
                {
                    count++;
                    Assert.False(Land.HasWater((int)p.Position.X, (int)p.Position.Z));
                    Assert.False(Land.IsBedrock((int)p.Position.X, (int)p.Position.Z));
                    Assert.All(Land.Starts, s => Assert.True(Vector2.Distance(new(s.X, s.Z), new(p.Position.X, p.Position.Z)) >= 30f));
                    Assert.True(flora.Covers((int)p.Position.X, (int)p.Position.Z));
                }
        Assert.InRange(count, 5000, 40000);
    }
}

public sealed class PlayerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-test").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class Session(ServerOptions options, ICollisionWorld? collision = null)
    {
        public readonly FakeNetwork Net = new();
        public readonly List<ClientSession> Clients = [];
        private readonly ICollisionWorld _collision = collision ?? new FlatCollision();
        private GameServer? _server;
        private int _tick;
        public GameServer Server => _server ??= new GameServer(Net.ServerEnd, _collision, options);
        public double Now => _tick / 30.0;

        public ClientSession Join(string name)
        {
            _ = Server;
            var c = new ClientSession(Net.AddClient(), name, _collision);
            Clients.Add(c);
            Run(6);
            return c;
        }

        public void Run(int ticks, Action? drive = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in Clients) c.Poll(Now);
                drive?.Invoke();
            }
        }
    }

    private static Vector3 Spread(uint id, int start) => new(start * 500f + id, 0, 0);

    [Fact]
    public void Players_return_where_they_left_even_after_a_crash_and_keep_their_start_point()
    {
        string path = Path.Combine(_folder, "world.db");
        Vector3 left;
        float start;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(new ServerOptions { Store = store, StartPoints = 5, SpawnPoint = Spread });
            var ann = s.Join("Ann");
            start = MathF.Round(ann.Predicted.Position.X / 500f);
            s.Run(300, () => ann.Tick(0, 1, 0.5f, Buttons.Sprint, s.Now));
            s.Run(70, () => ann.Tick(0, 0, 0, Buttons.None, s.Now));
            left = s.Server.StateOf(ann.LocalId)!.Value.Position;
            // No clean shutdown: only what was already queued is on disk.
            store.Flush();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(new ServerOptions { Store = store, StartPoints = 5, SpawnPoint = Spread, VoidHeight = -5f });
            var ann = s.Join("ANN");
            Assert.True(Vector3.Distance(left, ann.Predicted.Position) < 0.01f);
            Assert.True(left.Length() > 20f);
            Assert.Equal(start, MathF.Round(new PlayerStart(store).Of("ann")));
        }
    }

    private sealed class PlayerStart(SqliteWorldStore store)
    {
        public float Of(string key) => store.Load().Players.Single(p => PlayerRecord.KeyOf(p.Name) == key).Start;
    }

    [Fact]
    public void Leaving_and_coming_straight_back_loses_nothing()
    {
        var s = new Session(new ServerOptions());
        var ann = s.Join("Ann");
        s.Run(330, () => ann.Tick(0, 1, 0, Buttons.None, s.Now));
        var left = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Clients.Remove(ann);
        // Joining under the same name takes over from the old connection.
        var again = s.Join("Ann");
        Assert.True(Vector3.Distance(left, again.Predicted.Position) < 0.6f);
        Assert.Equal(1, s.Server.PlayerCount);
        Assert.Empty(again.Entities);
    }

    [Fact]
    public void Names_stay_secret_until_both_agree_and_are_remembered()
    {
        string path = Path.Combine(_folder, "names.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(new ServerOptions { Store = store });
            var ann = s.Join("Ann");
            var ben = s.Join("Ben");
            s.Run(10);
            Assert.Equal("", Assert.Single(ann.Entities).Value.Name);
            uint offered = 0;
            ben.Greeted += id => offered = id;
            ann.Greet(ben.LocalId);
            s.Run(20);
            Assert.Equal(ann.LocalId, offered);
            Assert.Equal("", ann.Entities[ben.LocalId].Name);
            Assert.Equal("", ben.Entities[ann.LocalId].Name);
            ben.Greet(ann.LocalId);
            s.Run(5);
            Assert.Equal("Ben", ann.Entities[ben.LocalId].Name);
            Assert.Equal("Ann", ben.Entities[ann.LocalId].Name);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(new ServerOptions { Store = store });
            var ann = s.Join("Ann");
            var eve = s.Join("Eve");
            var ben = s.Join("Ben");
            s.Run(15);
            Assert.Equal("Ben", ann.Entities[ben.LocalId].Name);
            Assert.Equal("", ann.Entities[eve.LocalId].Name);
        }
    }

    [Fact]
    public void Tired_swimmers_drown_and_respawn()
    {
        var water = new BoxCollision((new(-500, -1, -500), new(500, 0, 500))) { Water = 5f };
        var s = new Session(new ServerOptions { SpawnPoint = (_, _) => new Vector3(0, 3.6f, 0) }, water);
        var ann = s.Join("Ann");
        DeathCause? cause = null;
        ann.Died += (c, _) => cause = c;
        s.Run(700, () =>
        {
            if (cause == null) ann.Tick(0, 1, 0, Buttons.None, s.Now);
        });
        Assert.Equal(DeathCause.Drowned, cause);
        Assert.True(s.Server.StateOf(ann.LocalId)!.Value.Position.Length() < 10f);
    }

    [Fact]
    public void Shortcuts_are_refused_on_normal_servers()
    {
        var map = new TerrainMap(new LandMap(LandGenerator.Create(4, 220)));
        foreach (bool allowed in new[] { false, true })
        {
            var s = new Session(new ServerOptions { Terrain = map, AllowShortcuts = allowed });
            var ann = s.Join("Ann");
            Assert.Equal(allowed, ann.ShortcutsAllowed);
            ann.Teleport(100, 50);
            s.Run(3);
            Assert.Equal(allowed, s.Server.StateOf(ann.LocalId)!.Value.Position.X > 90f);
        }
    }

    [Fact]
    public void A_saved_world_refuses_to_open_on_a_different_map()
    {
        string path = Path.Combine(_folder, "map.db");
        ServerOptions On(uint seed, SqliteWorldStore store) => new() { Terrain = new TerrainMap(new LandMap(LandGenerator.Create(seed, 220))), Store = store };
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(On(4, store));
            var ann = s.Join("Ann");
            s.Run(330, () => ann.Tick(0, 0, 0, Buttons.None, s.Now));
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
            Assert.Throws<InvalidDataException>(() => new Session(On(5, store)).Server);
        using (var store = new SqliteWorldStore(path))
            _ = new Session(On(4, store)).Server;
    }
}
