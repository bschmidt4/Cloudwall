using System;
using System.IO;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Server;

/// <summary>Runs the authoritative world inside Godot, using its physics.</summary>
public partial class ServerMain(LaunchArgs args) : Node3D
{
    private const int ReportSeconds = 10;

    private LiteNetTransport _net = null!;
    private GameServer _server = null!;
    private StreamWriter? _log;
    private int _ticks;

    public ServerMain() : this(new LaunchArgs([])) { }

    public override void _Ready()
    {
        Engine.MaxFps = 120;
        int port = args.Get("port", SimConfig.DefaultPort);
        AddFloor();
        _net = LiteNetTransport.Listen(port, args.Get("max-players", 250));
        _server = new GameServer(_net, new GodotCollision(GetWorld3D().Space), new ServerOptions
        {
            // Scatter arrivals over a small disc.
            SpawnPoint = id => new(MathF.Cos(id * 2.4f) * MathF.Sqrt(id), 0.05f, MathF.Sin(id * 2.4f) * MathF.Sqrt(id)),
        });
        if (args.Get("metrics", "") is { Length: > 0 } path)
        {
            _log = new StreamWriter(path) { AutoFlush = true };
            _log.WriteLine("seconds,players,p50_ms,p99_ms,max_ms,within_budget_percent,down_kbps_per_player,disconnects");
        }
        GD.Print($"[server] listening on port {port}");
    }

    public override void _PhysicsProcess(double delta)
    {
        _server.Tick();
        if (++_ticks % (ReportSeconds * SimConfig.TickRate) != 0)
            return;
        var m = _server.Metrics.Take(_server.PlayerCount, 1000.0 / SimConfig.TickRate);
        FormattableString line = $"{_ticks / SimConfig.TickRate},{m.Players},{m.P50Ms:0.00},{m.P99Ms:0.00},{m.MaxMs:0.00},{m.WithinBudgetPercent:0.00},{m.DownKBpsPerPlayer:0.0},{m.Disconnects}";
        _log?.WriteLine(FormattableString.Invariant(line));
        GD.Print($"[server] players={m.Players} tick p50={m.P50Ms:0.00}ms p99={m.P99Ms:0.00}ms max={m.MaxMs:0.00}ms " +
                 $"on-time={m.WithinBudgetPercent:0.00}% down={m.DownKBpsPerPlayer:0.0}KB/s/player lost={m.Disconnects}");
    }

    public override void _ExitTree()
    {
        _net?.Dispose();
        _log?.Dispose();
    }

    /// <summary>A flat floor with scattered blocks, until there is real terrain.</summary>
    private void AddFloor()
    {
        AddBox(new Vector3(0, -1, 0), new Vector3(2400, 2, 2400));
        var random = new Random(1);
        for (int i = 0; i < 400; i++)
        {
            float height = 0.3f + random.NextSingle() * 3f;
            AddBox(new Vector3(random.Next(-900, 900), height / 2f, random.Next(-900, 900)), new Vector3(4, height, 4));
        }
    }

    private void AddBox(Vector3 center, Vector3 size)
    {
        var body = new StaticBody3D { Position = center, CollisionLayer = GodotCollision.WorldLayer };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(body);
    }
}
