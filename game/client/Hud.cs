using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Stamina bar, messages, and the screen fades around dying.</summary>
public partial class Hud : CanvasLayer
{
    private readonly ColorRect _fade = new() { Color = Colors.Transparent, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ProgressBar _stamina = new() { MaxValue = Locomotion.MaxStamina, ShowPercentage = false };
    private readonly StyleBoxFlat _fill = new();
    private readonly Label _message = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private float _messageTime, _flash;
    private Color _flashColor;

    public Label Status { get; } = new() { Position = new Vector2(16, 12) };
    /// <summary>What a key would do right now.</summary>
    public Label Prompt { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>What a new player could do next.</summary>
    public Label Advice { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    public override void _Ready()
    {
        _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_fade);
        // Long lines wrap instead of running off the screen.
        Status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        (Status.AnchorRight, Status.OffsetRight) = (1f, -16f);
        AddChild(Status);
        _fill.SetCornerRadiusAll(4);
        _stamina.AddThemeStyleboxOverride("fill", _fill);
        Place(_stamina, 0.5f, 1f, new Rect2(-140, -112, 280, 12));
        _message.AddThemeFontSizeOverride("font_size", 26);
        Place(_message, 0.5f, 0.72f, new Rect2(-500, 0, 1000, 40));
        Advice.AddThemeFontSizeOverride("font_size", 18);
        Advice.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        Place(Advice, 0.5f, 0f, new Rect2(-700, 140, 1400, 30));
        Prompt.AddThemeFontSizeOverride("font_size", 20);
        Place(Prompt, 0.5f, 0.6f, new Rect2(-400, 0, 800, 30));
    }

    private void Place(Control c, float x, float y, Rect2 at)
    {
        (c.AnchorLeft, c.AnchorRight, c.AnchorTop, c.AnchorBottom) = (x, x, y, y);
        (c.OffsetLeft, c.OffsetTop, c.OffsetRight, c.OffsetBottom) = (at.Position.X, at.Position.Y, at.End.X, at.End.Y);
        AddChild(c);
    }

    public void Say(string text, float seconds = 5f)
    {
        _message.Text = text;
        _messageTime = seconds;
    }

    public void ShowDeath(DeathCause cause)
    {
        _flash = 1f;
        _flashColor = cause == DeathCause.Void ? Colors.Black : new Color(0.02f, 0.1f, 0.18f);
        Say(cause == DeathCause.Void ? "You were lost to the void." : "You drowned.");
    }

    /// <param name="height">The character's height in the world. Far below the clouds, all light fades.</param>
    public void Show(in MoveState state, float height, float delta)
    {
        _stamina.Value = state.Stamina;
        _stamina.Visible = state.Stamina < Locomotion.MaxStamina;
        _fill.BgColor = state.Has(MoveFlags.Exhausted) ? new Color(0.85f, 0.25f, 0.2f) : new Color(0.45f, 0.8f, 0.3f);

        _messageTime -= delta;
        _message.Visible = _messageTime > 0f;
        _flash = Mathf.MoveToward(_flash, 0f, delta * 0.5f);
        float dark = Mathf.SmoothStep(-250f, -800f, height);
        _fade.Color = _flash > 0f ? _flashColor with { A = _flash } : Colors.Black with { A = dark };
    }
}
