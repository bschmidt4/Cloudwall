using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>For finding what is slow: leaves out one part of the picture after the other and tells how much faster it is without.</summary>
public partial class BenchmarkParts(string older) : Node, IPilot
{
    public BenchmarkParts() : this("") { }

    private const int Ways = 3, Draws = 14, Warm = 6;
    private int _part = -1, _way;
    private bool _without;
    private readonly List<double> _usuals = [], _less = [];
    private double _clock, _next = 14, _all, _card, _usual;
    private bool _over;
    private readonly List<(string Name, Action Without, Action Back)> _parts = [];
    private readonly Dictionary<string, double> _steps = [];
    private int _stepped;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock) => (Vector2.Zero, Mathf.Tau * _way / Ways, Buttons.None);
    public float? Pitch => -0.05f;
    public bool Observe(double tick, NVector3 local, ushort frame) => _over;
    public int Report() => 0;

    public override void _Ready()
    {
        ProcessPriority = int.MaxValue;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        RenderingServer.DirectionalShadowAtlasSetSize(4096, true);
    }

    private IEnumerable<Node> Everything(Node? from = null)
    {
        from ??= GetTree().Root;
        yield return from;
        foreach (var child in from.GetChildren(true))
            foreach (var one in Everything(child))
                yield return one;
    }

    private void Hide(string name, Func<Node3D, bool> which)
    {
        List<Node3D> hidden = [];
        _parts.Add((name, () =>
        {
            hidden = [.. Everything().OfType<Node3D>().Where(n => n.IsVisibleInTree() && which(n))];
            GD.Print($"[parts]   ({hidden.Count} of {name})");
            foreach (var n in hidden)
                n.Visible = false;
        }, () => hidden.ForEach(n => { if (IsInstanceValid(n)) n.Visible = true; })));
    }

    private static string Shader(Node3D node)
    {
        var material = (node as GeometryInstance3D)?.MaterialOverride;
        if (material == null && node is MeshInstance3D { Mesh: { } mesh } && mesh.GetSurfaceCount() > 0)
            material = ((MeshInstance3D)node).GetActiveMaterial(0);
        if (material == null && node is MultiMeshInstance3D { Multimesh.Mesh: { } many } && many.GetSurfaceCount() > 0)
            material = many.SurfaceGetMaterial(0);
        return material is ShaderMaterial { Shader: { } shader } ? shader.ResourcePath.GetFile().GetBaseName() : material?.GetType().Name ?? "none";
    }

    private void Set(string name, Action without, Action back) => _parts.Add((name, without, back));

    private readonly Dictionary<Shader, (string Now, string Was)> _changed = [];

    /// <summary>Puts older shaders in the place of those that have changed since, to compare both how fast they are and what they draw.</summary>
    private void Older()
    {
        foreach (string path in System.IO.Directory.GetFiles(older, "*.gdshader"))
            if (ResourceLoader.Load<Shader>("res://shaders/" + System.IO.Path.GetFileName(path)) is { } shader && System.IO.File.ReadAllText(path) is var was && was.ReplaceLineEndings() != shader.Code.ReplaceLineEndings())
                _changed[shader] = (shader.Code, was);
        foreach (var (shader, (now, was)) in _changed)
            Set("NEW " + shader.ResourcePath.GetFile(), () => shader.Code = was, () => shader.Code = now);
        Set("ALL NEW", () => Swap(false), () => Swap(true));
    }

    private void Swap(bool now)
    {
        foreach (var (shader, both) in _changed)
            shader.Code = now ? both.Now : both.Was;
    }

    /// <summary>The same moment, drawn with the new and with the old ones. Only without rays, as those differ from picture to picture.</summary>
    private void Compare()
    {
        Settings.Rays = false;
        Settings.Apply(GetWindow());
        GetTree().Paused = true;
        var window = GetWindow();
        Image Look()
        {
            for (int i = 0; i < 40; i++)
            {
                RenderingServer.ForceDraw(false, 0.0);
                OS.DelayMsec(20);
            }
            return window.GetTexture().GetImage();
        }
        void Tell(string what, Image a, Image b)
        {
            byte[] x = a.GetData(), y = b.GetData();
            int differ = 0, most = 0;
            for (int i = 0; i < x.Length; i++)
                if (Math.Abs(x[i] - y[i]) is > 0 and var by)
                    (differ, most) = (differ + 1, Math.Max(most, by));
            GD.Print($"[same] {what}: {differ} of {x.Length} numbers differ, by {most} of 255 at most");
        }
        Look();
        var first = Look();
        Tell("new and new again", first, Look());
        Swap(false);
        var old = Look();
        Tell("new and old", first, old);
        Swap(true);
        Tell("new, after both", first, Look());
        first.SavePng(older + "/new.png");
        old.SavePng(older + "/old.png");
        GetTree().Paused = false;
    }

    private void List()
    {
        var window = GetWindow();
        void Apply() => Settings.Apply(window);
        var air = Everything().OfType<WorldEnvironment>().First().Environment;
        Set("nothing", () => { }, () => { });
        if (older != "")
        {
            Older();
            return;
        }
        Set("rays", () => { Settings.Rays = false; Apply(); }, () => { Settings.Rays = true; Apply(); });
        Hide("blades of grass", n => n is Scenery.Sward);
        Set("shadows of the sun", () => Settings.Shadows = 0, () => Settings.Shadows = 2);
        Set("msaa", () => window.Msaa3D = Viewport.Msaa.Disabled, () => window.Msaa3D = Viewport.Msaa.Msaa2X);
        Set("fxaa", () => window.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, () => window.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Fxaa);
        Set("glow", () => air.GlowEnabled = false, () => air.GlowEnabled = true);
        Set("haze", () => air.FogEnabled = false, () => air.FogEnabled = true);
        Set("sky", () => air.BackgroundMode = Godot.Environment.BGMode.Color, () => air.BackgroundMode = Godot.Environment.BGMode.Sky);
        List<(OmniLight3D L, float R)> lamps = [];
        Set("lamps", () => { lamps = [.. Everything().OfType<OmniLight3D>().Select(l => (l, l.OmniRange))]; lamps.ForEach(l => l.L.OmniRange = 0.001f); }, () => lamps.ForEach(l => l.L.OmniRange = l.R));
        Hide("flames", n => Shader(n) == "flame");
        Hide("embers and smoke", n => Shader(n) == "sparks");
        Hide("streaks", n => n is CpuParticles3D);
        Hide("leaves", n => Shader(n) == "leaves");
        Hide("ground", n => Shader(n) == "ground");
        Hide("sea of clouds", n => Shader(n) == "cloud_sea");
        Hide("flare", n => Shader(n) == "flare");
        Hide("animals and birds", n => Shader(n) is "beast" or "bird" or "coat" or "hide");
        Hide("houses", n => Shader(n) is "built" or "boarded");
        Hide("small plants", n => Shader(n) is "grass" or "card" or "mushroom" or "vine");
        List<CanvasLayer> layers = [];
        Set("interface and filter", () => { layers = [.. Everything().OfType<CanvasLayer>().Where(l => l.Visible)]; layers.ForEach(l => l.Visible = false); }, () => layers.ForEach(l => l.Visible = true));
        GD.Print("[parts] by shader: " + string.Join(", ", Everything().OfType<GeometryInstance3D>().Where(n => n.IsVisibleInTree()).GroupBy(Shader).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
        GD.Print($"[parts] lamps {Everything().OfType<OmniLight3D>().Count(l => l.IsVisibleInTree())}, scripted nodes {Everything().Count(n => n.GetScript().Obj != null)}, nodes {Everything().Count()}");
        GD.Print($"[parts] draw calls {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)}, corners {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}, objects {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame)}");
    }

    public override void _Process(double delta)
    {
        if (_over || (_clock += delta) < _next)
            return;
        if (_part < 0)
        {
            if (_parts.Count == 0)
            {
                // The usual settings, at 1080 lines
                (Settings.Grass, Settings.Rays, Settings.Edges, Settings.Shadows, Settings.Lines) = (0.8f, true, 1, 2, 1080);
                Settings.Apply(GetWindow());
                List();
                _next = _clock + 2;
                return;
            }
            _part = 0;
            _next = _clock + 1;
            return;
        }
        for (int i = 0; i < Warm; i++)
            RenderingServer.ForceDraw(false);
        double best = double.MaxValue;
        for (int again = 0; again < 2; again++)
        {
            long from = Stopwatch.GetTimestamp();
            for (int i = 0; i < Draws; i++)
                RenderingServer.ForceDraw(false);
            best = Math.Min(best, Stopwatch.GetElapsedTime(from).TotalMilliseconds / Draws);
        }
        _all += best / Ways;
        _card += RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()) / Ways;
        if (!_without && RenderingServer.GetRenderingDevice() is { } card)
        {
            _stepped++;
            for (uint i = 0, all = card.GetCapturedTimestampsCount(); i + 1 < all; i++)
            {
                string step = card.GetCapturedTimestampName(i);
                _steps[step] = _steps.GetValueOrDefault(step) + (card.GetCapturedTimestampGpuTime(i + 1) - (double)card.GetCapturedTimestampGpuTime(i)) / 1e6;
            }
        }
        if (++_way < Ways)
        {
            _next = _clock + 0.35;
            return;
        }
        _way = 0;
        (_without ? _less : _usuals).Add(_all);
        _all = _card = 0;
        // With and without in turn, so that a card that gets faster or slower meanwhile doesn't matter
        if (_without)
            _parts[_part].Back();
        else if (_usuals.Count > 1 && _less.Count == _usuals.Count - 1)
        {
            double usual = (_usuals[^1] + _usuals[^2]) / 2;
            GD.Print(FormattableString.Invariant($"[parts] {_parts[_part].Name,-22} takes {usual - _less[^1],5:+0.00;-0.00} of {usual,5:0.00} ms  (the usual wavers by {Math.Abs(_usuals[^1] - _usuals[^2]):0.00})"));
            _part++;
        }
        if (_part >= _parts.Count)
        {
            foreach (var (step, took) in _steps.OrderByDescending(s => s.Value).Where(s => s.Value / _stepped > 0.03))
                GD.Print(FormattableString.Invariant($"[steps] {took / _stepped:0.00} ms {step}"));
            if (_changed.Count > 0)
                Compare();
            Scripts();
            _over = true;
            return;
        }
        _without = !_without;
        if (_without)
            _parts[_part].Without();
        _next = _clock + 0.8;
    }

    /// <summary>What each sort of node does for a picture, done ten times over.</summary>
    private void Scripts()
    {
        var took = new Dictionary<string, (double Ms, int Count, long Bytes)>();
        foreach (var node in Everything().Where(n => n != this && n.IsProcessing() && n.GetScript().Obj != null).ToList())
        {
            if (!IsInstanceValid(node))
                continue;
            long bytes = GC.GetAllocatedBytesForCurrentThread(), from = Stopwatch.GetTimestamp();
            for (int i = 0; i < 10; i++)
                node._Process(0.0001);
            var was = took.GetValueOrDefault(node.GetType().Name);
            took[node.GetType().Name] = (was.Ms + Stopwatch.GetElapsedTime(from).TotalMilliseconds / 10, was.Count + 1, was.Bytes + (GC.GetAllocatedBytesForCurrentThread() - bytes) / 10);
        }
        foreach (var (name, (ms, count, bytes)) in took.OrderByDescending(t => t.Value.Ms).Take(14))
            GD.Print(FormattableString.Invariant($"[scripts] {ms:0.000} ms, {bytes / 1024.0:0.0} KB, {count} of {name}"));
        GD.Print(FormattableString.Invariant($"[scripts] {took.Values.Sum(t => t.Ms):0.00} ms in all; handing over {RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid()):0.00}, setting up {RenderingServer.GetFrameSetupTimeCpu():0.00}, engine process {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:0.00}, physics {Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000:0.00}"));
    }
}
