using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Cloudwall.WorldGen;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Mistakes found by reviewing Milestone 1, kept here so they can't come back.</summary>
public sealed class ReviewTests : IDisposable
{
    private static readonly LandMap Land = new(LandGenerator.Create(4, 220));
    private static readonly Vector3 Open = new(Land.Starts[0].X, 0, Land.Starts[0].Z);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-test").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class MemoryStore(params PlayerRecord[] players) : IWorldStore
    {
        public readonly List<PlayerRecord> Saved = [];
        public WorldChanges Load()
        {
            var w = new WorldChanges { LandId = Land.Id };
            w.Players.AddRange(players);
            return w;
        }
        public void Save(WorldChanges changes) => Saved.AddRange(changes.Players);
        public void Flush() { }
        public void Dispose() { }
    }

    /// <summary>Ground that only holds up characters who are above it, like the engine's.</summary>
    private sealed class Ground(TerrainMap map) : ICollisionWorld
    {
        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
        {
            hit = default;
            float h = map.HeightAt(feet.X, feet.Z);
            return feet.Y >= h - 0.05f && new FlatCollision(h).Sweep(feet, motion, out hit);
        }
        public float GroundAt(Vector3 feet) => map.DiggableHeightAt(feet.X, feet.Z);
    }

    private sealed class Game
    {
        public readonly TerrainMap Map = new(Land);
        public readonly GameServer Server;
        private readonly FakeNetwork _net = new();
        private readonly List<ClientSession> _clients = [];
        private int _tick;
        public double Now => _tick / 30.0;

        public Game(IWorldStore? store = null, Func<uint, Vector3>? spawn = null) => Server = new GameServer(_net.ServerEnd, new Ground(Map), new ServerOptions
        {
            Terrain = Map, Store = store, VoidHeight = -850f, AllowShortcuts = true,
            SpawnPoint = (id, _) => (spawn?.Invoke(id) ?? Open) is var p ? p with { Y = Map.StandingHeightAt(p.X, p.Z) + 0.1f } : default,
        });

        public ClientSession Join(string name, Figure figure = Figure.Man) => Join(name, Guise.Plain(figure));

        public ClientSession Join(string name, Guise guise)
        {
            var c = new ClientSession(_net.AddClient(), name, null, Land) { Guise = guise };
            _clients.Add(c);
            Run(6);
            return c;
        }

        public void Run(int ticks, Action<int>? drive = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                _net.Advance();
                Server.Tick();
                foreach (var c in _clients) c.Poll(Now);
                drive?.Invoke(i);
            }
        }

        public MoveState Of(ClientSession c) => Server.StateOf(c.LocalId)!.Value;
    }

    [Fact]
    public void Coming_back_under_the_cliff_edge_does_not_lift_you_onto_the_land()
    {
        float ground = Land.HeightAt((int)Open.X, (int)Open.Z);
        // Six meters below the surface when they left, as when climbing where the cliff cuts back.
        var state = new MoveState { Position = Open with { Y = ground - 6f }, Flags = MoveFlags.Climbing };
        var game = new Game(new MemoryStore(new PlayerRecord("Ann", 0, state, ground, [])));
        var ann = game.Join("Ann");
        Assert.True(ann.Confirmed.Position.Y < ground - 5f);
    }

    [Fact]
    public void Coming_back_to_raised_ground_or_a_new_cellar_puts_you_on_top()
    {
        float ground = Land.HeightAt((int)Open.X, (int)Open.Z);
        var record = new PlayerRecord("Ann", 0, new MoveState { Position = Open with { Y = ground }, Flags = MoveFlags.Grounded }, ground, []);
        foreach (bool cellar in new[] { false, true })
        {
            var game = new Game(new MemoryStore(record));
            for (int i = 0; i < 200; i++)
                for (int x = -8; x <= 8; x += 2)
                    for (int z = -8; z <= 14; z += 2)
                        game.Map.Dig(Open + new Vector3(x, 0, z), raise: true);
            // The hatch opens right where they logged out.
            if (cellar)
                Assert.True(game.Map.TryPlaceCellar(1, Open + new Vector3(-1, 0, -2), out _, out _));
            var ann = game.Join("Ann");
            float top = game.Map.StandingHeightAt(Open.X, Open.Z);
            Assert.True(top > ground + 5f);
            Assert.True(ann.Confirmed.Position.Y > top - 1f, $"at {ann.Confirmed.Position.Y}, ground {top}");
        }
    }

    [Fact]
    public void Everyone_sees_the_body_that_someone_chose_and_it_is_saved()
    {
        var store = new MemoryStore();
        var game = new Game(store);
        var ann = game.Join("Ann", Figure.Woman);
        var ben = game.Join("Ben");
        Assert.Equal(Figure.Woman, ben.Entities[ann.LocalId].Guise.Figure);
        Assert.Equal(Figure.Man, ann.Entities[ben.LocalId].Guise.Figure);
        game.Run(SimConfig.TickRate * 12, _ => ann.Tick(0, 0, 0, Buttons.None, game.Now));
        game.Server.SaveNow();
        Assert.Equal(Figure.Woman, store.Saved.Last(p => p.Name == "Ann").Figure);
    }

    private static void Stay(Game game, ClientSession who) => game.Run(SimConfig.TickRate * 12, _ => who.Tick(0, 0, 0, Buttons.None, game.Now));

    [Fact]
    public void Someone_stays_who_they_first_came_as()
    {
        var store = new MemoryStore();
        var game = new Game(store);
        Guise first = Guise.Any(Figure.Woman, new Random(1)), other = Guise.Any(Figure.Man, new Random(2));
        var ben = game.Join("Ben");
        var ann = game.Join("Ann", first);
        Assert.Equal(first, ann.Guise);
        Assert.Equal(first, ben.Entities[ann.LocalId].Guise);
        // Whoever leaves at once was never there.
        Stay(game, ann);
        // Back again as somebody else, while the first one is still there
        ann = game.Join("ann", other);
        Assert.Equal(first, ann.Guise);
        Assert.Equal(first, ben.Entities[ann.LocalId].Guise);
        game.Server.SaveNow();
        Assert.Equal(first, store.Saved.Last(p => p.Name == "Ann").Guise);
    }

    [Fact]
    public void Someone_from_before_there_was_more_to_choose_chooses_once()
    {
        var old = new PlayerRecord("Ann", 0, new MoveState { Position = Open }, float.NaN, [], Figure: Figure.Woman);
        var game = new Game(new MemoryStore(old));
        var chosen = Guise.Any(Figure.Man, new Random(3));
        var ann = game.Join("Ann", chosen);
        Assert.Equal(chosen, ann.Guise);
        Stay(game, ann);
        Assert.Equal(chosen, game.Join("Ann", Guise.Any(Figure.Man, new Random(4))).Guise);
    }

    [Fact]
    public void Earth_and_cellars_never_bury_someone_whose_connection_has_stalled()
    {
        var game = new Game(spawn: id => Open + new Vector3(id * 2f - 4f, 0, 0));
        var victim = game.Join("Ann");
        var a = game.Join("Ben");
        var b = game.Join("Cid");
        var at = game.Of(victim).Position;
        game.Run(200, i =>
        {
            a.Tick(0, 0, 0, Buttons.None, game.Now);
            b.Tick(0, 0, 0, Buttons.None, game.Now);
            if (i % 7 != 0) return;
            a.Dig(at, raise: true);
            b.Dig(at, raise: true);
            // Checked every time, not only at the end.
            Assert.True(game.Of(victim).Position.Y > game.Map.StandingHeightAt(at.X, at.Z) - 0.6f);
        });
        Assert.True(game.Map.HeightAt(at.X, at.Z) > at.Y + 5f);
        Assert.Equal(game.Map.HeightAt(at.X, at.Z), game.Of(victim).Position.Y, 0.3f);
    }

    [Fact]
    public void Holding_back_inputs_does_not_slow_a_fall()
    {
        var game = new Game();
        var honest = game.Join("Ann");
        var cheat = game.Join("Ben");
        // Past the edge of the land there is nothing to stand on.
        var state = new Vector3(2000, 0, 2000);
        var game2 = new Game(new MemoryStore(
            new PlayerRecord("Ann", 0, new MoveState { Position = state }, float.NaN, []), new PlayerRecord("Ben", 0, new MoveState { Position = state }, float.NaN, [])));
        honest = game2.Join("Ann");
        cheat = game2.Join("Ben");
        game2.Run(240, i =>
        {
            honest.Tick(0, 0, 0, Buttons.None, game2.Now);
            if (i % 15 == 0) cheat.Tick(0, 0, 0, Buttons.None, game2.Now);
        });
        float fell = -game2.Of(honest).Position.Y, hung = -game2.Of(cheat).Position.Y;
        Assert.True(fell > 200f && hung > fell * 0.85f, $"honest fell {fell:0} m, cheat {hung:0} m");
    }

    [Fact]
    public void Cellars_far_away_stay_secret_and_near_ones_arrive()
    {
        var game = new Game();
        Assert.True(game.Map.TryPlaceCellar(1, Open + new Vector3(-1, 0, -5), out _, out _));
        var far = Land.Starts.OrderByDescending(s => Vector2.Distance(new(s.X, s.Z), new(Open.X, Open.Z))).First();
        var near = game.Join("Ann");
        Assert.Single(near.Terrain!.Cellars);

        // The small test map is only three tiles from side to side, so stand off the map entirely.
        var away = new Game(new MemoryStore(new PlayerRecord("Ben", 0, new MoveState { Position = new Vector3(1500, 0, 0) }, float.NaN, [])));
        Assert.True(away.Map.TryPlaceCellar(1, Open + new Vector3(-1, 0, -5), out _, out _));
        Assert.Empty(away.Join("Ben").Terrain!.Cellars);
    }

    [Fact]
    public void Visitors_who_never_play_are_not_saved()
    {
        var store = new MemoryStore();
        var game = new Game(store);
        game.Join("Ann");
        var ben = game.Join("Ben");
        game.Run(400, _ => ben.Tick(0, 0, 0, Buttons.None, game.Now));
        game.Server.SaveNow();
        Assert.Contains(store.Saved, p => p.Name == "Ben");
        Assert.DoesNotContain(store.Saved, p => p.Name == "Ann");
    }

    [Theory]
    [InlineData("Ann", true)]
    [InlineData("Zoë O'Neil-2", true)]
    [InlineData("雪", true)]
    [InlineData("Bob\u200B", false)]
    [InlineData("\u202EboB", false)]
    [InlineData("A  B", false)]
    [InlineData("...", false)]
    [InlineData("Ben\uFE0F", false)]
    [InlineData("Be\u3164n", false)]
    [InlineData("Zoe\u0308", false)]
    [InlineData("मेरी", true)]
    [InlineData("ปิ่น", true)]
    [InlineData("a\nb", false)]
    public void Names_cannot_hide_invisible_characters(string name, bool valid) => Assert.Equal(valid, PlayerName.IsValid(name));

    [Fact]
    public void A_world_cannot_be_opened_twice()
    {
        string path = Path.Combine(_folder, "world.db");
        using (new SqliteWorldStore(path))
            Assert.Throws<InvalidOperationException>(() => new SqliteWorldStore(path));
        new SqliteWorldStore(path).Dispose();
    }

    [Fact]
    public void Saving_survives_a_short_hiccup_and_reports_a_lasting_one()
    {
        string path = Path.Combine(_folder, "world.db");
        var record = new PlayerRecord("Ann", 0, new MoveState(), float.NaN, []);
        WorldChanges Changes() { var c = new WorldChanges(); c.Players.Add(record); return c; }
        void Break(string sql)
        {
            using var db = new SqliteConnection($"Data Source={path};Pooling=False");
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        using (var store = new SqliteWorldStore(path, TimeSpan.FromSeconds(20)))
        {
            Break("ALTER TABLE players RENAME TO hidden");
            store.Save(Changes());
            Thread.Sleep(700);
            Break("ALTER TABLE hidden RENAME TO players");
            store.Flush();
            Assert.Single(store.Load().Players);
        }
        using (var store = new SqliteWorldStore(path, TimeSpan.Zero))
        {
            Break("ALTER TABLE players RENAME TO hidden");
            store.Save(Changes());
            Assert.Throws<InvalidOperationException>(store.Flush);
            Assert.Throws<InvalidOperationException>(() => store.Save(Changes()));
        }
    }

    [Fact]
    public void An_unknown_server_address_gives_a_reason()
    {
        using var net = LiteNetTransport.Connect("no such address", 7777);
        string? reason = null;
        net.PeerDisconnected += (_, r) => reason = r;
        for (int i = 0; i < 200 && reason == null; i++)
        {
            net.Poll();
            Thread.Sleep(20);
        }
        Assert.False(string.IsNullOrEmpty(reason));
    }

    /// <summary>What was taken away in the same moment as the one who was watched left, the watcher never heard of, and the server stopped soon after.</summary>
    [Fact]
    public void Things_may_disappear_while_someone_who_is_watched_leaves()
    {
        var land = GatherTests.Land.Starts[0];
        var s = new GatherTests.Session(new System.Numerics.Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z), data: LivingTests.Real, keys: true);
        var ann = s.Join("Ann");
        var boss = s.Join("Boss");
        ann.GiveItem(LivingTests.Real.Find("stone")!.Index, 5);
        s.Run(5);
        ann.DropItem(ann.Pack.Slots.ToList().FindIndex(i => !i.Empty), 5);
        s.Run(40);
        boss.Ask(AdminWish.Watch, "Ann");
        s.Run(60);
        uint drop = Assert.Single(boss.Objects.Values, o => o.Kind == Shared.Sim.ObjectKind.Drop).Id;
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Objects.Remove(drop);
        s.Run(120);
        Assert.Equal(0u, boss.Watching.Id);
        Assert.DoesNotContain(drop, boss.Objects.Keys);
    }

    /// <summary>A save can't hold that, and the server stops when saving fails.</summary>
    [Fact]
    public void Whoever_is_nowhere_goes_back_to_where_they_were()
    {
        var land = GatherTests.Land.Starts[0];
        var s = new GatherTests.Session(new System.Numerics.Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z), data: LivingTests.Real);
        var ann = s.Join("Ann");
        s.Run(20);
        var before = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Server.MoveTo(ann.LocalId, before with { Y = float.NaN });
        s.Run(20);
        Assert.InRange(System.Numerics.Vector3.Distance(before, s.Server.StateOf(ann.LocalId)!.Value.Position), 0f, 0.5f);
    }

    [Fact]
    public void Whoever_is_nowhere_puts_down_what_they_carry_where_they_were()
    {
        var land = GatherTests.Land.Starts[0];
        var start = new System.Numerics.Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z);
        var s = new GatherTests.Session(start, data: LivingTests.Real);
        var ann = s.Join("Ann");
        uint log = s.Objects.Add(new Cloudwall.Shared.Sim.ObjectPose(start + new System.Numerics.Vector3(0f, 0.5f, 1f), System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, 1.57f)), resting: true);
        s.Run(20);
        ann.Lift(log);
        s.Run(10);
        Assert.Equal(Cloudwall.Shared.Sim.Burden.Shoulder, ann.Predicted.Burden);
        s.Server.MoveTo(ann.LocalId, start with { Y = float.NaN });
        s.Run(30);
        Assert.Contains(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == Cloudwall.Shared.Sim.ObjectKind.Log && System.Numerics.Vector3.Distance(s.Objects.PoseOf(id)!.Value.Position, start) < 6f);
    }

    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1", 7777)]
    [InlineData(" example.org:7800 ", "example.org", 7800)]
    [InlineData("example.org:", "example.org:", 7777)]
    [InlineData("example.org:0", "example.org:0", 7777)]
    [InlineData("::1", "::1", 7777)]
    [InlineData("[::1]", "::1", 7777)]
    [InlineData("[::1]:7800", "::1", 7800)]
    [InlineData("2001:db8::7800", "2001:db8::7800", 7777)]
    public void An_address_may_have_a_port(string address, string host, int port) => Assert.Equal((host, port), LiteNetTransport.Split(address, 7777));

    /// <summary>The guides for hosts say so as well.</summary>
    [Fact]
    public void The_usual_port_is_the_one_in_the_guides() => Assert.Equal(7777, SimConfig.DefaultPort);
}
