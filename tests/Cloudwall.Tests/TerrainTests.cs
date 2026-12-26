using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Cloudwall.WorldGen;
using Xunit;

namespace Cloudwall.Tests;

public sealed class TerrainTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-test").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly LandMap Land = new(LandGenerator.Create(4, 220));
    /// <summary>The middle of a level, open spot.</summary>
    private static readonly Vector3 Open = new(Land.Starts[0].X, 0, Land.Starts[0].Z);
    private static TerrainMap NewMap() => new(Land);

    [Fact]
    public void Digging_stops_at_the_limit_and_adds_no_data()
    {
        var map = NewMap();
        float before = map.HeightAt(0, 0);
        for (int i = 0; i < 500; i++) map.Dig(Vector3.Zero, raise: false);
        Assert.Equal(before - 8f, map.HeightAt(0, 0), 0.01f);
        Assert.True(map.ChangedTiles.Count() <= 4);
    }

    [Fact]
    public void Cellars_open_the_ground_and_cannot_be_dug_into()
    {
        var map = NewMap();
        int X = (int)Open.X - 1, Z = (int)Open.Z - 6;
        Assert.True(map.TryPlaceCellar(1, new Vector3(X, 0, Z), out var c, out _));
        Assert.True(float.IsNaN(map.HeightAt(X + 1, Z + 2)));
        float roof = map.HeightAt(X + 1, Z + 8);
        for (int i = 0; i < 50; i++) map.Dig(new Vector3(X + 1, 0, Z + 8), raise: false);
        Assert.Equal(roof, map.HeightAt(X + 1, Z + 8));
        Assert.Equal(c.Height, roof, 0.02f);
        Assert.False(map.TryPlaceCellar(2, new Vector3(X + 2, 0, Z + 4), out _, out _));
    }

    [Fact]
    public void Nothing_can_be_built_past_the_cliff_edge()
    {
        var map = NewMap();
        Assert.False(map.TryPlaceCellar(1, new Vector3(400, 0, 0), out _, out _));
        Assert.True(map.Dig(new Vector3(400, 0, 0), false).Empty);
    }

    [Fact]
    public void Two_players_digging_together_end_up_with_the_same_ground_and_it_survives_a_restart()
    {
        string path = Path.Combine(_folder, "world.db");
        ulong expected;
        using (var store = new SqliteWorldStore(path))
        {
            var net = new FakeNetwork(delay: 4, lossPercent: 5);
            var map = NewMap();
            var server = new GameServer(net.ServerEnd, new DugGround(map), new ServerOptions { Terrain = map, Store = store, AllowShortcuts = true, SpawnPoint = (_, _) => Open with { Y = map.HeightAt(Open.X, Open.Z) } });
            var a = new ClientSession(net.AddClient(), "Ann", null, Land);
            var b = new ClientSession(net.AddClient(), "Ben", null, Land);
            ClientSession? late = null;
            var random = new Random(2);
            double now = 0;
            for (int i = 0; i < 700; i++)
            {
                now += 1 / 30.0;
                net.Advance();
                server.Tick();
                a.Poll(now); b.Poll(now); late?.Poll(now);
                if (i == 300) late = new ClientSession(net.AddClient(), "Late", null, Land);
                if (i is < 40 or > 600) continue;
                if (i == 100) a.PlaceCellar(Open + new Vector3(1, 0, 1));
                Vector3 Near() => Open + new Vector3(random.NextSingle() * 6 - 3, 0, random.NextSingle() * 6 - 5);
                a.Dig(Near(), random.Next(3) == 0);
                b.Dig(Near(), random.Next(3) == 0);
            }
            expected = map.Fingerprint();
            Assert.Single(map.Cellars);
            Assert.NotEqual(NewMap().Fingerprint(), expected);
            Assert.Equal(expected, a.Terrain!.Fingerprint());
            Assert.Equal(expected, b.Terrain!.Fingerprint());
            Assert.Equal(expected, late!.Terrain!.Fingerprint());
            server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var map = NewMap();
            _ = new GameServer(new FakeNetwork().ServerEnd, new FlatCollision(), new ServerOptions { Terrain = map, Store = store });
            Assert.Equal(expected, map.Fingerprint());
        }
    }

    private sealed class DugGround(TerrainMap map) : ICollisionWorld
    {
        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit) =>
            // Like the engine, only stops characters that are still above the surface.
            feet.Y < map.HeightAt(feet.X, feet.Z) - 0.05f
                ? (hit = default).Travel.X > 0
                : new FlatCollision(map.HeightAt(feet.X, feet.Z)).Sweep(feet, motion, out hit);
        public float GroundAt(Vector3 feet) => map.DiggableHeightAt(feet.X, feet.Z);
    }

    [Fact]
    public void Raising_the_ground_under_someone_lifts_them()
    {
        var map = NewMap();
        var world = new DugGround(map);
        var s = new MoveState { Position = new Vector3(0, map.HeightAt(0, 0), 0) };
        for (int i = 0; i < 120; i++)
        {
            if (i % 10 == 0 && i < 50)
                for (int players = 0; players < 3; players++)
                    map.Dig(Vector3.Zero, raise: true);
            Locomotion.Step(ref s, new PlayerInput((uint)i, 0, 0, 0, Buttons.None), world, new FrameTable(), i);
        }
        Assert.Equal(map.HeightAt(0f, 0f), s.Position.Y, 0.05f);
    }
}
