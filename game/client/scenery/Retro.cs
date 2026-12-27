using System;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the world with as few lines as an old console on a good day, and shows it in few colors. Text and lists stay sharp.</summary>
public partial class Retro : CanvasLayer
{
    public const float Classic = 720f;

    private readonly ShaderMaterial _look = Look.Material("retro");

    /// <summary>How many lines the world is drawn with, whatever the size of the window.</summary>
    public float Lines { get; init; } = Classic;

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

    public override void _Process(double delta)
    {
        float tall = GetViewport().GetVisibleRect().Size.Y;
        float scale = Mathf.Clamp(Lines / Mathf.Max(tall, 1f), 0.25f, 2f);
        if (Mathf.IsEqualApprox(scale, GetViewport().Scaling3DScale) && delta > 0)
            return;
        GetViewport().Scaling3DScale = scale;
        // One dot for each point that was drawn, or it would be too fine to see on a large screen.
        _look.SetShaderParameter("dot_size", MathF.Max(1f, MathF.Round(1f / scale)));
    }
}
