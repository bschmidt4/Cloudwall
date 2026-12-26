using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Shows where an arrow would go, less what it falls on the way. The marks close in while a bow is drawn.</summary>
public partial class Crosshair : Control
{
    private float _drawn;

    public Crosshair()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <param name="drawn">How far the bow is drawn, from 0 to 1, or null without a bow.</param>
    public void Show(float? drawn)
    {
        Visible = drawn != null;
        if (drawn is not { } much || much == _drawn)
            return;
        _drawn = much;
        QueueRedraw();
    }

    public override void _Draw()
    {
        Vector2 middle = Size / 2f;
        float gap = Mathf.Lerp(22f, 5f, _drawn);
        var color = _drawn >= 1f ? new Color(1f, 0.85f, 0.45f) : new Color(1f, 1f, 1f, 0.85f);
        DrawCircle(middle, 2f, color);
        foreach (var way in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
        {
            DrawLine(middle + way * gap, middle + way * (gap + 10f), new Color(0f, 0f, 0f, 0.5f), 4f);
            DrawLine(middle + way * gap, middle + way * (gap + 10f), color, 2f);
        }
    }
}
