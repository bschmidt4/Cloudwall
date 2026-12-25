using System.IO;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Visits fixed viewpoints without a server, saves a picture at each and measures the frame rate.
/// Run with: -- --photos some/folder
/// </summary>
public partial class PhotoTour(string folder) : Node3D
{
    private const int SettleFrames = 150, MeasureFrames = 240;

    private readonly Camera3D _camera = new() { Fov = 65, Far = 5000 };
    private (string Name, Vector3 At, Vector3 Toward)[] _stops = [];
    private int _stop, _frame;
    private double _gpuMs, _cpuMs;

    public PhotoTour() : this("") { }

    public override void _Ready()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        // The window can be shorter than asked for, so render at 1440 lines whatever its size.
        GetViewport().Scaling3DScale = Mathf.Max(1f, 1440f / GetViewport().GetVisibleRect().Size.Y);
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        var map = new TerrainMap(new LandShape(4, 220));
        var land = map.Land;
        AddChild(new Atmosphere());
        AddChild(new GroundView(map));
        AddChild(new LandScenery(map));
        AddChild(_camera);

        Vector3 Ground(float degrees, float inward)
        {
            float a = Mathf.DegToRad(degrees), c = Mathf.Cos(a), s = Mathf.Sin(a), r = land.EdgeRadius(c, s) - inward;
            return new Vector3(c * r, land.SurfaceAt(c * r, s * r), s * r);
        }
        var stand = Ground(20, 9);
        var hero = new CharacterView(new Color(0.16f, 0.42f, 0.66f), "") { Position = stand, RotationDegrees = new Vector3(0, -110, 0) };
        AddChild(hero);
        _stops =
        [
            ("1-cliff-edge", Ground(20, 14.5f) + new Vector3(0, 2.4f, 0), Ground(20, -60) + new Vector3(0, 4, 0)),
            ("2-meadow", Ground(200, 60) + new Vector3(0, 1.8f, 0), Ground(20, 60) + new Vector3(0, 6, 0)),
            ("3-over-the-edge", Ground(62, -16) + new Vector3(0, 9, 0), Ground(105, -6) + new Vector3(0, -42, 0)),
            ("4-from-the-sky", Ground(20, -190) + new Vector3(0, 35, 0), new Vector3(0, -12, 0)),
        ];
        Directory.CreateDirectory(folder);
    }

    public override void _Process(double delta)
    {
        if (_stop == _stops.Length)
        {
            GetTree().Quit();
            return;
        }
        var (name, at, toward) = _stops[_stop];
        _camera.LookAtFromPosition(at, toward);
        _frame++;
        if (_frame > SettleFrames)
        {
            _gpuMs += RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid());
            _cpuMs += RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid());
        }
        if (_frame != SettleFrames + MeasureFrames)
            return;
        var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(folder, name + ".png"));
        float scale = GetViewport().Scaling3DScale;
        GD.Print($"[photos] {name}: gpu {_gpuMs / MeasureFrames:0.0} ms, cpu {_cpuMs / MeasureFrames:0.0} ms per frame at {image.GetWidth() * scale:0}x{image.GetHeight() * scale:0}, " +
                 $"{Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:0.0}M triangles");
        _stop++;
        _frame = 0;
        _gpuMs = _cpuMs = 0;
    }
}
