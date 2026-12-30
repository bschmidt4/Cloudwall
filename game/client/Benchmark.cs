using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Measures how fast this computer draws the game: with --benchmark it starts a world of its own for each scene, looks around in it at several resolutions and
/// qualities, and writes what came out into "benchmark-results.txt" beside the game. No saved world or setting is touched, and nothing is sent to anyone.
/// </summary>
public partial class Benchmark(string only) : Node
{
    public const string Results = "benchmark-results.txt";
    private static readonly (string Name, string World)[] Scenes =
    [
        ("Meadow", "--map mainland --start 0 --weather clear --time 0.4"),
        ("Storm", "--map mainland --start 0 --weather storm --time 0.4"),
        ("Large town", "--map testland --start 0 --pieces 2000 --apart 16 --weather clear --time 0.4"),
        ("Forty fires at night", "--map testland --start 0 --pieces 2000 --apart 16 --fires 40 --fire-radius 12 --weather clear --time 0.95"),
    ];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cloudwall-benchmark-" + System.Environment.ProcessId);
    private Process? _server, _client;
    private string _file = "", _ready = "";
    private int _scene = -1, _failed;
    private double _waits;

    public Benchmark() : this("") { }

    public override void _Ready()
    {
        Directory.CreateDirectory(_folder);
        _file = Path.Combine(OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("user://") : Path.GetDirectoryName(OS.GetExecutablePath())!, Results);
        try
        {
            File.WriteAllText(_file, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.WriteAllText(_file = Path.Combine(ProjectSettings.GlobalizePath("user://"), Results), "");
        }
        GD.Print("Measuring. This takes a few minutes. Please leave the computer alone until it is done, and close other games.");
        Next();
    }

    private Process? Run(IEnumerable<string> args, bool headless)
    {
        var start = new ProcessStartInfo(OS.GetExecutablePath()) { UseShellExecute = false };
        if (OS.HasFeature("editor"))
            foreach (string a in new[] { "--path", ProjectSettings.GlobalizePath("res://") })
                start.ArgumentList.Add(a);
        foreach (string a in headless ? new[] { "--headless" } : ["--resolution", "1920x1080"])
            start.ArgumentList.Add(a);
        start.ArgumentList.Add("--");
        foreach (string a in args)
            start.ArgumentList.Add(a);
        return Process.Start(start);
    }

    private const int Port = 7871;

    private void Next()
    {
        Stop();
        do
            _scene++;
        while (_scene < Scenes.Length && only != "" && !Scenes[_scene].Name.Contains(only, StringComparison.OrdinalIgnoreCase));
        if (_scene >= Scenes.Length)
        {
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // Someone still reads it. It is in the folder for things that nobody needs for long.
            }
            GD.Print($"Done. The results are in {_file}");
            GetTree().Quit(_failed);
            return;
        }
        GD.Print($"{Scenes[_scene].Name}...");
        _ready = Path.Combine(_folder, $"ready{_scene}");
        _waits = 0;
        _server = Run([.. "--server --shortcuts --no-pirates --port".Split(' '), $"{Port + _scene}", "--world", Path.Combine(_folder, $"world{_scene}.db"), "--tell-ready", _ready, .. Scenes[_scene].World.Split(' ')], true);
    }

    private void Stop()
    {
        foreach (var p in new[] { _client, _server })
            if (p is { HasExited: false })
            {
                p.Kill();
                p.WaitForExit(5000);
            }
        (_client, _server) = (null, null);
    }

    public override void _Process(double delta)
    {
        _waits += delta;
        if (_client == null && File.Exists(_ready))
        {
            _waits = 0;
            _client = Run(["--autopilot", "--role", "benchmark", "--name", "Benchmark", "--port", $"{Port + _scene}", "--scene", Scenes[_scene].Name, "--results", _file], false);
        }
        else if (_client is { HasExited: true } || _server is { HasExited: true } || _waits > 400)
        {
            if (_client is not { HasExited: true, ExitCode: 0 })
            {
                _failed = 1;
                GD.Print("  that did not work");
            }
            Next();
        }
    }

    public override void _ExitTree() => Stop();
}

/// <summary>
/// The one who looks around in a scene. A screen or a driver may hold pictures back, so each view is drawn several times without being shown, and that is timed.
/// What the scripts take for each picture is measured beside it, and counts wherever the processor is slower than the card.
/// </summary>
public partial class BenchmarkPilot(string scene, string file, string pictures) : Node, IPilot
{
    private readonly record struct Quality(string Name, float Grass, bool Rays, int Edges, int Shadows);
    private static readonly Quality Low = new("low", 0.3f, false, 0, 0), Usual = new("normal", 0.8f, true, 1, 2), High = new("high", 1.5f, true, 2, 3);
    private static readonly (Quality How, int Lines)[] Rounds = [(Usual, 720), (Usual, 1080), (Usual, 1440), (Usual, 2160), (High, 1080), (High, 1440), (Low, 1080), (Low, 720)];
    private const int Ways = 8, Draws = 12, Warm = 6;
    /// <summary>Until everything around has come, until what grows has grown again, and until the camera has turned.</summary>
    private const double Loads = 14, Settles = 3, Turns = 0.4;

    private int _round = -1, _way;
    private double _next = Loads, _clock, _worst, _all, _scripts, _byCard;
    private int _pictures;
    private long _began;
    private Node? _first;

    public BenchmarkPilot() : this("", "", "") { }

    private partial class First(Action begins) : Node
    {
        public First() : this(() => { }) { }
        public override void _Ready() => ProcessPriority = int.MinValue;
        public override void _Process(double delta) => begins();
    }

    public override void _Ready()
    {
        ProcessPriority = int.MaxValue;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, _first = new First(() => _began = Stopwatch.GetTimestamp()));
    }

    public override void _ExitTree() => _first?.QueueFree();

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock) => (Vector2.Zero, Mathf.Tau * _way / Ways, Buttons.None);
    public float? Pitch => -0.05f;
    public bool Observe(double tick, NVector3 local, ushort frame) => _round >= Rounds.Length;
    public int Report() => 0;

    public override void _Process(double delta)
    {
        if (_round >= Rounds.Length)
            return;
        double scripts = Stopwatch.GetElapsedTime(_began).TotalMilliseconds;
        _clock += delta;
        if (_clock > 2 && _round >= 0)
            (_scripts, _pictures) = (_scripts + scripts, _pictures + 1);
        if (_clock < _next)
            return;
        if (_round >= 0)
        {
            Measure();
            Keep();
            if (++_way < Ways)
            {
                _next = _clock + Turns;
                return;
            }
            Tell();
        }
        else
            Head();
        _way = 0;
        (_worst, _all, _scripts, _byCard, _pictures) = (0, 0, 0, 0, 0);
        if (++_round >= Rounds.Length)
            return;
        var (how, lines) = Rounds[_round];
        (Settings.Grass, Settings.Rays, Settings.Edges, Settings.Shadows, Settings.Lines) = (how.Grass, how.Rays, how.Edges, how.Shadows, lines);
        Settings.Apply(GetWindow());
        _next = _clock + Settles;
    }

    /// <summary>With --pictures: what was measured, to see that it is what it should be.</summary>
    private void Keep()
    {
        if (pictures != "" && _way % 4 == 0 && _round is 1)
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(pictures, $"{scene}-{_way}.png"));
    }

    private void Measure()
    {
        for (int i = 0; i < Warm; i++)
            RenderingServer.ForceDraw(false);
        // Twice, and the better one counts: anything else on the computer can get in between once.
        double took = double.MaxValue;
        for (int again = 0; again < 2; again++)
        {
            long from = Stopwatch.GetTimestamp();
            for (int i = 0; i < Draws; i++)
                RenderingServer.ForceDraw(false);
            took = Math.Min(took, Stopwatch.GetElapsedTime(from).TotalMilliseconds / Draws);
        }
        _all += took / Ways;
        _byCard += RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()) / Ways;
        _worst = Math.Max(_worst, took);
    }

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private void Write(string line)
    {
        GD.Print("[benchmark] " + line);
        if (file != "")
            File.AppendAllText(file, line + "\r\n");
    }

    private void Head()
    {
        if (file != "" && new FileInfo(file) is { Exists: true, Length: > 0 })
            return;
        Write($"Cloudwall benchmark, version {Cloudwall.Shared.SimConfig.ProtocolVersion}");
        Write($"Card:      {RenderingServer.GetVideoAdapterName()} ({string.Join(" ", OS.GetVideoAdapterDriverInfo().Skip(1))}, {RenderingServer.GetVideoAdapterApiVersion()})");
        Write($"Processor: {OS.GetProcessorName().Trim()}, {OS.GetProcessorCount()} threads");
        Write($"Rays:      {(Scenery.Rays.Can ? "yes" : "this card can't follow rays, so normal and high are drawn without them")}");
        Write("");
        Write("Pictures per second on average, in the slowest direction, and how long one takes: to draw, and for the processor to prepare");
    }

    private void Tell()
    {
        var (how, _) = Rounds[_round];
        var size = GetWindow().Size;
        float scale = GetViewport().Scaling3DScale;
        double scripts = _scripts / Math.Max(1, _pictures), submits = RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid()) + RenderingServer.GetFrameSetupTimeCpu();
        double Rate(double draws) => 1000.0 / Math.Max(draws, scripts + submits);
        Write(Say($"{scene,-22} {how.Name,-6} {MathF.Round(size.X * scale),4}x{MathF.Round(size.Y * scale),-4} {Rate(_all),4:0} average {Rate(_worst),4:0} slowest   {_all,5:0.0} ms drawing ({_byCard:0.0} by the card's own clock) {scripts + submits,5:0.0} ms processor"));
    }
}
