using System;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Asks for a name and a server. The name stands in for an account until Steam login exists.</summary>
public partial class JoinMenu(string message, Action<string, string> join) : CanvasLayer
{
    private const string SettingsFile = "user://settings.cfg";
    /// <summary>The body that whoever plays here chose last.</summary>
    public static Figure Chosen { get; private set; }
    private readonly LineEdit _name = new() { PlaceholderText = "Your name", MaxLength = SimConfig.MaxNameLength, CustomMinimumSize = new Vector2(360, 44) };
    private readonly LineEdit _host = new() { PlaceholderText = "Server address", CustomMinimumSize = new Vector2(360, 44) };
    private readonly Label _message = new() { Text = message, HorizontalAlignment = HorizontalAlignment.Center };

    public JoinMenu() : this("", (_, _) => { }) { }

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var settings = new ConfigFile();
        settings.Load(SettingsFile);
        _name.Text = settings.GetValue("join", "name", "").AsString();
        _host.Text = settings.GetValue("join", "host", "127.0.0.1").AsString();

        var back = new ColorRect { Color = new Color(0.55f, 0.72f, 0.86f) };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(back);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        center.AddChild(box);
        var title = new Label { Text = "Cloudwall", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 56);
        Chosen = settings.GetValue("join", "figure", "").AsString() == "woman" ? Figure.Woman : Figure.Man;
        var figures = new HBoxContainer();
        figures.AddThemeConstantOverride("separation", 12);
        var either = new ButtonGroup();
        foreach (var figure in new[] { Figure.Man, Figure.Woman })
        {
            var choice = new Button { Text = figure.ToString(), ToggleMode = true, ButtonGroup = either, ButtonPressed = figure == Chosen, CustomMinimumSize = new Vector2(174, 44) };
            choice.Pressed += () => Chosen = figure;
            figures.AddChild(choice);
        }
        var button = new Button { Text = "Join", CustomMinimumSize = new Vector2(360, 48) };
        button.Pressed += Join;
        _name.TextSubmitted += _ => Join();
        _host.TextSubmitted += _ => Join();
        foreach (var child in new Control[] { title, _name, figures, _host, button, _message })
            box.AddChild(child);
        _name.GrabFocus();
    }

    private void Join()
    {
        string name = _name.Text.Trim(), host = _host.Text.Trim();
        if (host == "" || !PlayerName.IsValid(name))
        {
            _message.Text = host == "" ? "Enter a server address." : PlayerName.Rule;
            return;
        }
        var settings = new ConfigFile();
        settings.Load(SettingsFile);
        settings.SetValue("join", "name", name);
        settings.SetValue("join", "host", host);
        settings.SetValue("join", "figure", Chosen == Figure.Woman ? "woman" : "man");
        settings.Save(SettingsFile);
        join(name, host);
    }
}
