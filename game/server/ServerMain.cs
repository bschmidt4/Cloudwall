using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>Runs the authoritative world inside Godot, using its physics.</summary>
public partial class ServerMain(LaunchArgs given) : Node3D
{
    /// <summary>With those from the settings file.</summary>
    private static uint Any(Biome from, string sort)
    {
        while (true)
            if (Caravan.Any(from, System.Random.Shared) is var seed && new Caravan(seed) is var who && sort switch { "solo" => who.Mules == 0, "rich" => who.Wealth == 3, _ => who.Mules == 1 && who.Guards > 0 })
                return seed;
    }

    private LaunchArgs args = given;
    private readonly System.Collections.Generic.List<PosixSignalRegistration> _signals = [];
    /// <summary>The computer asked it to end, for example because it shuts down itself.</summary>
    private volatile bool _ends;
    private const int ReportSeconds = 10;
    /// <summary>What it ends with if starting again can't help before someone changes the settings.</summary>
    private const int WrongSettings = 2;

    private LiteNetTransport? _net;
    private GameServer? _server;
    private GodotCollision _collision = null!;
    private SqliteWorldStore? _store;
    private ObjectPhysics? _objects;
    private BuildingCollision? _buildings;
    private LogTest? _logTest;
    private double _slowestStep;
    private StreamWriter? _log;
    private readonly System.Threading.ManualResetEventSlim _saved = new();
    private LandMap? _land;
    private int _ticks, _attacksLanded;

    public ServerMain() : this(new LaunchArgs([])) { }

    public override void _Ready()
    {
        Engine.MaxFps = 120;
        foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGHUP })
            _signals.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = _ends = true;
                // When its window is closed or someone logs out, Windows ends a program as soon as this returns, and after 5 seconds in any case.
                if (OperatingSystem.IsWindows() && signal is (PosixSignal.SIGHUP or PosixSignal.SIGTERM))
                    _saved.Wait(TimeSpan.FromSeconds(10));
            }));
        try
        {
            if (args.Get("config", "") is { Length: > 0 } config)
                try
                {
                    args = args.With(ServerConfig.Read(File.ReadAllText(config), Path.GetDirectoryName(Path.GetFullPath(config))!));
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    GD.PrintErr($"[server] {e.Message}");
                    SetPhysicsProcess(false);
                    GetTree().Quit(WrongSettings);
                    return;
                }
            Start();
        }
        catch (Exception e)
        {
            // The next start would only end the same way if the world or what was asked for is wrong.
            Stop("could not start", e, e is ArgumentException or InvalidDataException ? WrongSettings : 1);
        }
    }

    private void Start()
    {
        var copies = new WorldBackups(WorldPath);
        if (args.Has("backups"))
        {
            foreach (var (name, _) in copies.All)
                GD.Print($"[server] {name}");
            GD.Print($"[server] {copies.All.Count} copies in {copies.Folder}. Times are in UTC");
            GetTree().Quit();
            SetPhysicsProcess(false);
            return;
        }
        // Then ends, or a server that starts again by itself would go back each time.
        if (args.Has("go-back"))
        {
            string which = args.Get("go-back", "");
            if (which == "" || which.StartsWith('-'))
                throw new ArgumentException("Say which copy to go back to: --go-back latest, or the beginning of a name. --backups lists them.");
            GD.Print($"[server] the world is as it was at {copies.GoBackTo(which)} (UTC). What it was before is kept in {copies.Folder}. Now start the server as usual");
            GetTree().Quit();
            SetPhysicsProcess(false);
            return;
        }
        int port = args.Get("port", SimConfig.DefaultPort);
        // Some room beyond the line, so that admins and those who only lost their connection can still say who they are.
        int most = args.Get("max-players", 200), waiting = new ServerOptions().MostWaiting;
        _net = LiteNetTransport.Listen(port, most > 0 ? most + waiting + 20 : int.MaxValue, args.Get("max-per-address", 4));
        _collision = new GodotCollision(GetWorld3D().Space);
        string map = args.Get("map", "");
        _server = map switch
        {
            // A saved world opens with the land it began on, and a new one gets the full mainland.
            "" => LandMap(SqliteWorldStore.LandOf(WorldPath) is { } saved && Mainland.Find(saved) is { } land ? land : Mainland.Map),
            "mainland" => LandMap(Mainland.Map),
            "testland" => LandMap(Mainland.TestLand),
            "island" => IslandMap(),
            "flat" => FlatMap(),
            _ => throw new ArgumentException($"There is no map called \"{map}\". Use mainland, testland, island or flat."),
        };
        _server.HitLanded += (_, _) => _attacksLanded++;
        if (args.Get("metrics", "") is { Length: > 0 } path)
        {
            _log = new StreamWriter(path) { AutoFlush = true };
            _log.WriteLine("seconds,players,p50_ms,p99_ms,max_ms,within_budget_percent,down_kbps_per_player,disconnects,slowest_step_ms,logs,rolling");
        }
        GD.Print($"[server] map {(_land == null ? map : _land == Mainland.Map ? "mainland" : "testland")} on port {port}, " + (_store == null ? "not saved" : $"saved to {Path.GetFullPath(WorldPath)}") + (Password == null ? ", without a password" : ", with a password"));
        // For whoever started this server and waits for it
        if (args.Get("tell-ready", "") is { Length: > 0 } told)
            File.WriteAllText(told, "ready");
    }

    /// <summary>A server that can't run properly must end, not linger half working.</summary>
    private void Stop(string what, Exception e, int code = 1)
    {
        GD.PrintErr($"[server] {what}: {e.Message}{(e.InnerException is { } inner ? $" ({inner.Message})" : "")}\n{e.StackTrace}");
        SetPhysicsProcess(false);
        _server?.DisconnectAll("The server ran into a problem and had to stop.");
        GetTree().Quit(code);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_ends)
        {
            GD.Print("[server] was asked to stop, and saves the world");
            SetPhysicsProcess(false);
            _server?.DisconnectAll("The server was stopped. Everything is saved.");
            GetTree().Quit();
            return;
        }
        try
        {
            if (args.Get("ground-test", 0) is > 0 and var islands)
            {
                GetTree().Quit(GroundTest.Run(_collision, islands, args.Get("each", 100)) ? 0 : 1);
                return;
            }
            if (args.Has("ship-trial"))
            {
                GetTree().Quit(TestShip.Try(_collision, LoadData()) ? 0 : 1);
                SetPhysicsProcess(false);
                return;
            }
            _logTest?.Tick();
            _server!.Tick();
        }
        catch (Exception e)
        {
            Stop("stopped", e);
            return;
        }
        // How long everything took, physics included. The engine updates this once a second with the slowest step.
        if (_ticks % SimConfig.TickRate == 0)
            _slowestStep = Math.Max(_slowestStep, Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000);
        if (++_ticks % (ReportSeconds * SimConfig.TickRate) != 0)
            return;
        var m = _server.Metrics.Take(_server.PlayerCount, 1000.0 / SimConfig.TickRate);
        _log?.WriteLine(FormattableString.Invariant(
            $"{_ticks / SimConfig.TickRate},{m.Players},{m.P50Ms:0.00},{m.P99Ms:0.00},{m.MaxMs:0.00},{m.WithinBudgetPercent:0.00},{m.DownKBpsPerPlayer:0.0},{m.Disconnects},{_slowestStep:0.00},{_server.Objects?.Count ?? 0},{_server.Objects?.MovingCount ?? 0}"));
        GD.Print($"[server] players={m.Players} tick p50={m.P50Ms:0.00}ms p99={m.P99Ms:0.00}ms max={m.MaxMs:0.00}ms " +
                 $"on-time={m.WithinBudgetPercent:0.00}% down={m.DownKBpsPerPlayer:0.0}KB/s/player left={m.Disconnects} hits={_attacksLanded}" +
                 (_server.Creatures is { All.Count: > 0 } c ? $" animals={c.All.Count}" : "") + (_server.Objects is { Count: > 0 } o ? $" logs={o.Count} rolling={o.MovingCount}" : "") + $" slowest-step={_slowestStep:0.00}ms");
        _slowestStep = 0;
    }

    public override void _ExitTree()
    {
        try
        {
            _store?.StopCopying();
            _server?.SaveNow();
        }
        catch (Exception e)
        {
            GD.PrintErr($"[server] the last changes could not be saved: {e.Message}");
        }
        finally
        {
            _store?.Dispose();
            _net?.Dispose();
            _objects?.Free();
            _buildings?.Free();
            _collision?.Free();
            _log?.Dispose();
            GD.Print("[server] ended");
            _saved.Set();
            foreach (var signal in _signals)
                signal.Dispose();
        }
    }

    /// <summary>From the environment rather than the command line if possible, where every program can read it.</summary>
    private string? Password => args.Get("password", System.Environment.GetEnvironmentVariable("CLOUDWALL_PASSWORD") ?? "") is { Length: > 0 } word ? word : null;

    private string WorldPath => args.Get("world", "../saves/mainland.db");

    /// <summary>Items and rules. "--data folder" uses other files than the ones that come with the game.</summary>
    private GameData LoadData()
    {
        string folder = args.Get("data", "res://data");
        string Read(string name)
        {
            string text = Godot.FileAccess.GetFileAsString($"{folder}/{name}");
            return text != "" ? text : throw new InvalidDataException($"{folder}/{name} is missing or empty.");
        }
        return GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
    }

    /// <summary>A land. Changes are saved to --world. "--start N" puts everyone at one start point.</summary>
    private GameServer LandMap(LandMap land)
    {
        _land = land;
        var map = new TerrainMap(land);
        string path = WorldPath;
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder)
            Directory.CreateDirectory(folder);
        _store = new SqliteWorldStore(path, backups: new WorldBackups(path), tell: what => GD.Print($"[server] {what}"));
        _collision.Ground = new GroundCollision(map, GetWorld3D().Space);
        int only = args.Get("start", -1);
        _objects = new ObjectPhysics(GetWorld3D().Space, _collision.Ground);
        System.Numerics.Vector2? meadow = args.Has("meadow") ? TestMeadow.Plan(map.Land, LoadData()).Arrive : null;
        var server = new GameServer(_net!, _collision, new ServerOptions
        {
            Password = Password,
            MostPlayers = args.Get("max-players", 200),
            Admins = args.Get("admins", System.Environment.GetEnvironmentVariable("CLOUDWALL_ADMINS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
            NamesNeedKeys = true,
            Terrain = map,
            Roads = Mainland.RoadsOf(map.Land),
            ObjectPhysics = _objects,
            Data = LoadData(),
            Store = _store,
            AllowShortcuts = args.Has("shortcuts"),
            TimeOfDay = args.Get("time", -1f) is >= 0f and <= 1f and var time ? time : null,
            // Checks that choose the time also need the same weather each time.
            Sky = args.Get("weather", args.Has("time") ? "clear" : "") is { Length: > 0 } sky ? Enum.Parse<SkyKind>(sky, ignoreCase: true) : null,
            BuildAnywhere = args.Has("build-anywhere"),
            TestMeadow = args.Has("meadow"),
            Tame = args.Has("tame"),
            // Only traders of one sort, for checks: solo, stand, or rich.
            Caravans = args.Get("traders", "") is { Length: > 0 } sort ? from => Any(from, sort) : null,
            Pirates = args.Has("pirates") ? true : null,
            Caves = !args.Has("no-caves"),
            Islands = !args.Has("no-islands"),
            Mimics = args.Get("mimics", 0) is > 0 and var many ? many : null,
            IslandSeed = args.Get("island-seed", -1) is >= 0 and var islands ? islands : null,
            Puzzles = args.Get("puzzles", "") is { Length: > 0 } kinds ? [.. kinds.Split(',').Select(k => Enum.Parse<PuzzleKind>(k, ignoreCase: true))] : null,
            Themes = args.Get("themes", "") is { Length: > 0 } themes ? [.. themes.Split(',').Select(t => Enum.Parse<Cloudwall.Shared.World.Towns.IslandTheme>(t, ignoreCase: true))] : null,
            BuildingsLoaded = builds => _buildings = new BuildingCollision(builds, GetWorld3D().Space),
            // Far below the clouds, so the fall lasts about 17 seconds.
            VoidHeight = -850f,
            StartPoints = map.Land.Starts.Count,
            SpawnPoint = (id, start) =>
            {
                var place = map.Land.Starts[only >= 0 ? only : start];
                float x = (meadow?.X ?? place.X) + MathF.Cos(id * 2.4f) * (meadow == null ? 5f : 1f), z = (meadow?.Y ?? place.Z) + MathF.Sin(id * 2.4f) * (meadow == null ? 5f : 1f);
                return new NVector3(x, map.StandingHeightAt(x, z) + 1f, z);
            },
        });
        server.Reported += what => GD.Print($"[report] {what}");
        var problems = new ProblemFolder(path);
        // Writing takes a while, and the world doesn't wait for it.
        server.ProblemSent += problem => System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                GD.Print($"[problem] {problem.By} sent {Path.Combine(problems.Folder, problems.Keep(problem))}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.PrintErr($"[server] what {problem.By} sent about a problem could not be kept: {e.Message}");
            }
        });
        server.AdminDid += (by, what) => GD.Print($"[admin] {by} {what}");
        foreach (string name in server.UnknownAdmins)
            GD.Print($"[server] {name} can't be an admin yet, because nobody has played with that name. Play as {name} for half a minute, then start the server again");
        foreach (var cave in map.Cellars.Where(c => c.Natural))
            GD.Print($"[server] cave at {cave.X},{cave.Z}");
        if (server.FellOnLoad > 0)
            GD.Print($"[server] {server.FellOnLoad} built pieces fell, because the building rules are stricter now");
        if (args.Get("pieces", 0) is > 0 and var pieces)
            HouseTest.Build(server, map, LoadData(), pieces, args.Get("apart", 22), doors: !args.Has("no-doors"), owner: args.Get("house-owner", "load test"));
        // For checks: all islands near the cliffs break loose this many seconds after the start.
        if (args.Get("falls-in", 0) is > 0 and var falls)
            server.DropIslands(server.CurrentTick + (uint)(falls * SimConfig.TickRate));
        // For checks: ships that fly by themselves, this many of them.
        for (int i = 0; i < args.Get("test-ships", 0); i++)
        {
            var from = map.Land.Starts[0];
            // With "careful-ships" they keep clear of each other and all else, as if someone steered them, and start where they may be.
            bool careful = args.Has("careful-ships");
            var at = careful ? new NVector3(from.X + (i % 5 - 2) * 60f, map.HeightAt(from.X, from.Z) + 120f, from.Z - 130f - i / 5 * 60f) : new NVector3(from.X + i * 28f, map.HeightAt(from.X, from.Z) + 120f, from.Z);
            var ship = server.Launch(i % 2 == 0 ? TestShip.Plan(LoadData()) : TestShip.Small(LoadData()), at, 0.4f * i, "check");
            (ship.Steered, ship.Careful) = (TestShip.Fly, careful);
        }
        // For checks: ships with fuel that wait in the air for someone to steer them, beside the circle where people arrive, which is closed to them.
        for (int i = 0; i < args.Get("idle-ships", 0); i++)
        {
            var from = map.Land.Starts[0];
            var ship = server.Launch(TestShip.Small(LoadData()), new NVector3(from.X + i * 28f, map.HeightAt(from.X, from.Z) + 60f, from.Z - 100f), 0.4f, "check");
            server.Fill(ship.Home.Pieces.First(p => p.Shape == PieceShape.Engine).Id, new ItemStack(LoadData().Find("charcoal")!.Index, 20));
        }
        // For checks: a ship with a cannon beside another one, both in the air, and a mooring post on the ground.
        if (args.Has("broadside"))
        {
            var data = LoadData();
            PieceKind Of(string item) => data.PieceOf(data.Find(item))!;
            var from = map.Land.Starts[0];
            var middle = new NVector3(from.X, map.HeightAt(from.X, from.Z) + 70f, from.Z - 130f);
            server.Launch(TestShip.Small(data).Append((Of("ship_cannon"), new Place(1, 0, 1, 3))), middle, 0f, "check").Afloat = true;
            server.Launch(TestShip.Small(data), middle + new NVector3(45f, 0f, 0f), 0f, "carpenter").Afloat = true;
            var ground = new NVector3(from.X + 90f, 0f, from.Z);
            ground.Y = Enumerable.Range(0, 16).Max(i => map.HeightAt(ground.X + i % 4, ground.Z + i / 4)) + 0.3f;
            server.AddBuilding(ground, 0f, [(Of("wood_foundation"), default), (Of("mooring_post"), default)], "carpenter");
        }
        // For checks: a ship with a bow for figureheads, and another one ahead of it.
        if (args.Has("figures"))
        {
            var data = LoadData();
            var from = map.Land.Starts[0];
            var middle = new NVector3(from.X, map.HeightAt(from.X, from.Z) + 70f, from.Z - 130f);
            server.Launch(TestShip.Small(data).Append((data.PieceOf(data.Find("hull_1"))!, new Place(0, 0, -1))), middle, 0f, "figurer").Afloat = true;
            server.Launch(TestShip.Small(data), middle + new NVector3(7f, 0f, -25f), MathF.PI, "figured").Afloat = true;
        }
        // For checks: a wreck on every island that has room for one.
        if (args.Has("wrecks"))
            foreach (ushort island in server.Islands!.All.Keys.ToList())
                server.AddWreck(island);
        // For checks: a ship with a ballista beside another one that has walls.
        if (args.Has("harpoon"))
        {
            var data = LoadData();
            PieceKind Of(string item) => data.PieceOf(data.Find(item))!;
            var from = map.Land.Starts[0];
            var middle = new NVector3(from.X, map.HeightAt(from.X, from.Z) + 70f, from.Z - 130f);
            server.Launch(TestShip.Small(data).Append((Of("ship_ballista"), new Place(1, 0, 1, 3))), middle, 0f, "check").Afloat = true;
            server.Launch(TestShip.Small(data).Append((Of("wood_wall"), new Place(-1, 0, 0, 1))).Append((Of("balloon"), new Place(1, 0, 0))), middle + new NVector3(38f, 0f, 0f), 0f, "check").Afloat = true;
        }
        // For checks: a ship full of loot out beyond the cliffs, for sky pirates to find.
        if (args.Has("pirates"))
        {
            var from = map.Land.Starts[0];
            var away = NVector3.Normalize(new NVector3(from.X, 0f, from.Z));
            var at = away * (map.Land.EdgeRadius(away.X, away.Z) + 420f) + new NVector3(0f, map.HeightAt(from.X, from.Z) + 60f, 0f);
            var ship = server.Launch(args.Has("film-ship") ? PirateFleet.PiecesOf("show", LoadData()) : TestShip.Small(LoadData()), at, MathF.Atan2(-away.X, -away.Z), "check");
            ship.Afloat = true;
            GD.Print(FormattableString.Invariant($"[server] loot ship at {at.X:0},{at.Z:0}"));
        }
        // For checks: the same, but its bow points at the side of an island.
        if (args.Has("ship-by-island") && server.Islands?.All.Values.Where(i => !i.Shape.Far).MinBy(i => i.Id) is { } near)
        {
            var middle = near.Frame.PositionAt(server.CurrentTick);
            var away = NVector3.Normalize(middle with { Y = 0f });
            float rim = near.Shape.GroundAt(away.X * near.Frame.Radius * 0.7f, away.Z * near.Frame.Radius * 0.7f);
            var ship = server.Launch(TestShip.Small(LoadData()), middle + away * (near.Frame.Radius + 60f) + new NVector3(0f, (float.IsFinite(rim) ? rim : 0f) - 3f, 0f), MathF.Atan2(away.X, away.Z), "check");
            server.Fill(ship.Home.Pieces.First(p => p.Shape == PieceShape.Engine).Id, new ItemStack(LoadData().Find("charcoal")!.Index, 20));
        }
        // Risk test: scatter logs around the first start point and keep some of them rolling.
        if (args.Get("logs", 0) is > 0 and var logs)
            _logTest = new LogTest(server.Objects!, map, logs, args.Get("rolling", 30), args.Get("log-radius", 90));
        // Load test: animals around the first start point.
        if (args.Get("animals", 0) is > 0 and var animals)
            server.Creatures?.Scatter(new(map.Land.Starts[0].X, map.Land.Starts[0].Z), args.Get("log-radius", 90), animals, server.CurrentTick);
        if (args.Get("fires", 0) is > 0 and var fires)
            ScatterFires(server, map, fires, args.Get("fire-radius", 90));
        return server;
    }

    /// <summary>For load tests: burning fires spread evenly around the first start point.</summary>
    private static void ScatterFires(GameServer server, TerrainMap map, int count, float radius)
    {
        var middle = map.Land.Starts[0];
        int placed = 0;
        for (int i = 0; placed < count && i < count * 4; i++)
        {
            float a = i * 2.4f, r = MathF.Sqrt((i + 0.5f) / count) * radius, x = middle.X + MathF.Cos(a) * r, z = middle.Z + MathF.Sin(a) * r;
            if (!float.IsFinite(map.HeightAt(x, z)) || map.Land.HasWater((int)x, (int)z))
                continue;
            server.AddFire(new NVector3(x, map.HeightAt(x, z), z));
            placed++;
        }
        GD.Print($"[server] lit {placed} fires");
    }

    /// <summary>One large island drifting at 1 m/s over nothing at all.</summary>
    private GameServer IslandMap()
    {
        const float radius = 60f;
        uint seed = (uint)args.Get("seed", 1);
        var shape = IslandShape.Of(seed, radius);
        var start = new NVector3(0, 100, 0);
        GameServer server = null!;
        server = new GameServer(_net!, _collision, new ServerOptions
        {
            SpawnFrame = 1,
            SpawnPoint = (id, _) =>
            {
                float x = MathF.Cos(id * 2.4f) * 6f, z = MathF.Sin(id * 2.4f) * 6f;
                return server.Frames.At(1, server.CurrentTick).Middle + new NVector3(x, shape.GroundAt(x, z) + 1f, z);
            },
            VoidHeight = 0f,
        });
        server.SetFrame(new MovingFrame(1, start, new NVector3(0.8f, 0, 0.6f), server.CurrentTick, radius,
            Below: shape.Depth * 1.3f, Above: 40f, ShapeSeed: seed));
        return server;
    }

    /// <summary>A flat floor with scattered blocks, for load tests.</summary>
    private GameServer FlatMap()
    {
        AddBox(new Vector3(0, -1, 0), new Vector3(2400, 2, 2400));
        var random = new Random(1);
        for (int i = 0; i < 400; i++)
        {
            float height = 0.3f + random.NextSingle() * 3f;
            AddBox(new Vector3(random.Next(-900, 900), height / 2f, random.Next(-900, 900)), new Vector3(4, height, 4));
        }
        // Scatter arrivals evenly over a disc. A wide one is used for load tests.
        float scatter = args.Get("scatter", 1);
        return new GameServer(_net!, _collision, new ServerOptions
        {
            SpawnPoint = (id, _) => new(MathF.Cos(id * 2.4f) * MathF.Sqrt(id) * scatter, 0.05f, MathF.Sin(id * 2.4f) * MathF.Sqrt(id) * scatter),
        });
    }

    private void AddBox(Vector3 center, Vector3 size)
    {
        var body = new StaticBody3D { Position = center, CollisionLayer = GodotCollision.WorldLayer };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(body);
    }
}
