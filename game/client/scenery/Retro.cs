using System;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the world with as few lines as an old console on a good day, and shows it in few colors. Text and lists stay sharp.</summary>
public partial class Retro : CanvasLayer
{
    public const float Classic = 720f;

    private readonly ShaderMaterial _look = Look.Material("retro");

    /// <summary>How many lines the world is drawn with, whatever the size of the window. 0 for as many as that has. What the player set if not given.</summary>
    public float? Lines { get; init; }

    public override void _Ready()
    {
        // Above the world and below everything that is written over it
        Layer = -1;
        var all = new ColorRect { Material = _look, MouseFilter = Control.MouseFilterEnum.Ignore };
        all.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(all);
        GetViewport().Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        _Process(0);
    }

    /// <summary>Which part of the picture is under water. See <see cref="Underwater"/>.</summary>
    public static Vector3 Wet { get; set; } = new(0f, 0f, 1f);
    private Vector3 _wet = new(0f, 0f, 1f);

    private float _bright = 1f, _filter = 1f;

    public override void _Process(double delta)
    {
        if (_bright != Settings.Brightness)
            _look.SetShaderParameter("brightness", _bright = Settings.Brightness);
        if (_wet != Wet)
            _look.SetShaderParameter("wet", _wet = Wet);
        if (_filter != Settings.Filter)
            _look.SetShaderParameter("filter_share", _filter = Settings.Filter);
        float tall = GetViewport().GetVisibleRect().Size.Y;
        float lines = Lines ?? Settings.Lines, scale = lines <= 0f ? 1f : Mathf.Clamp(lines / Mathf.Max(tall, 1f), 0.25f, 2f);
        if (Mathf.IsEqualApprox(scale, GetViewport().Scaling3DScale) && delta > 0)
            return;
        GetViewport().Scaling3DScale = scale;
        // One dot for each point that was drawn, or it would be too fine to see on a large screen.
        _look.SetShaderParameter("dot_size", MathF.Max(1f, MathF.Round(1f / scale)));
    }
}
