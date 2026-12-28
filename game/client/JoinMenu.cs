using System;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Asks for a name and a server. The name stands in for an account until Steam login exists.</summary>
public partial class JoinMenu(string message, Action<string, string, string> join) : CanvasLayer
{
    /// <summary>The body that whoever plays here chose last.</summary>
    public static Figure Chosen { get; private set; }
    private readonly LineEdit _name = new() { PlaceholderText = "Your name", MaxLength = SimConfig.MaxNameLength, CustomMinimumSize = new Vector2(360, 44) };
    private readonly LineEdit _host = new() { PlaceholderText = "Server address", CustomMinimumSize = new Vector2(360, 44) };
    private readonly LineEdit _password = new() { PlaceholderText = "Password, if the server has one", Secret = true, MaxLength = 100, CustomMinimumSize = new Vector2(360, 44) };
    private readonly Label _message = new() { Text = message, HorizontalAlignment = HorizontalAlignment.Center };

    public JoinMenu() : this("", (_, _, _) => { }) { }

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var settings = Settings.Open();
        _name.Text = settings.GetValue("join", "name", "").AsString();
        _host.Text = settings.GetValue("join", "host", "127.0.0.1").AsString();
        _password.Text = settings.GetValue("join", "password", "").AsString();

        Chosen = settings.GetValue("join", "figure", "").AsString() == "woman" ? Figure.Woman : Figure.Man;
        var scene = new TitleScene();
        AddChild(scene);
        // On the left, so that whoever is about to play is seen on the right
        var left = new MarginContainer { AnchorBottom = 1f, OffsetLeft = 70f };
        AddChild(left);
        var both = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        both.AddThemeConstantOverride("separation", 18);
        left.AddChild(both);
        var window = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        window.AddThemeStyleboxOverride("panel", Skin.Window(22f));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        window.AddChild(box);
        var title = new Label { Text = "CLOUDWALL" };
        Skin.Head(title, 68);
        title.AddThemeColorOverride("font_color", Colors.White);
        title.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.22f, 0.62f));
        title.AddThemeConstantOverride("outline_size", 18);
        title.AddThemeColorOverride("font_shadow_color", new Color(0.02f, 0.05f, 0.2f, 0.55f));
        title.AddThemeConstantOverride("shadow_offset_x", 5);
        title.AddThemeConstantOverride("shadow_offset_y", 6);
        both.AddChild(title);
        both.AddChild(window);
        if (Diary.Crash is { } crash && !Diary.SendCrash)
            both.AddChild(AboutCrash(crash));
        var figures = new HBoxContainer();
        figures.AddThemeConstantOverride("separation", 12);
        var either = new ButtonGroup();
        foreach (var figure in new[] { Figure.Man, Figure.Woman })
        {
            var choice = new Button { Text = figure.ToString(), ToggleMode = true, ButtonGroup = either, ButtonPressed = figure == Chosen, CustomMinimumSize = new Vector2(174, 44) };
            choice.Pressed += () =>
            {
                Chosen = figure;
                scene.Show(figure);
            };
            figures.AddChild(choice);
        }
        var button = new Button { Text = "Join", CustomMinimumSize = new Vector2(360, 48) };
        button.AddThemeFontOverride("font", Skin.Title);
        button.AddThemeFontSizeOverride("font_size", 20);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Pressed += Join;
        _name.TextSubmitted += _ => Join();
        _host.TextSubmitted += _ => Join();
        _password.TextSubmitted += _ => Join();
        var view = new SettingsView { Visible = false };
        AddChild(view);
        var set = new Button { Name = "Settings", Text = "Settings", CustomMinimumSize = new Vector2(360, 40) };
        set.Pressed += () => (view.Visible, left.Visible) = (true, false);
        view.Done += () => (view.Visible, left.Visible) = (false, true);
        foreach (var child in new Control[] { _name, figures, _host, _password, button, set, _message })
            box.AddChild(child);
        _name.GrabFocus();
    }

    /// <summary>Asks whether to send what happened before the game stopped by itself.</summary>
    private static PanelContainer AboutCrash(string crash)
    {
        var window = new PanelContainer { Name = "Crash", SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        window.AddThemeStyleboxOverride("panel", Skin.Window(16f));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        window.AddChild(box);
        var says = new Label { Text = "The game stopped by itself the last time. Send what happened to whoever runs the server that you join next?", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(360, 0) };
        var text = new TextEdit { Text = crash, Editable = false, Visible = false, CustomMinimumSize = new Vector2(360, 170), WrapMode = TextEdit.LineWrappingMode.Boundary };
        text.AddThemeFontSizeOverride("font_size", 12);
        box.AddChild(says);
        box.AddChild(text);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        box.AddChild(row);
        void Add(string name, string label, Action does)
        {
            var button = new Button { Name = name, Text = label, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 38) };
            button.Pressed += does;
            row.AddChild(button);
        }
        Add("CrashSend", "Send", () =>
        {
            Diary.SendCrash = true;
            (says.Text, row.Visible, text.Visible) = ("Thank you. It goes along as soon as you join.", false, false);
        });
        Add("CrashNot", "Don't send", () =>
        {
            Diary.ForgetCrash();
            window.QueueFree();
        });
        Add("CrashShow", "Show", () => text.Visible = !text.Visible);
        return window;
    }

    private void Join()
    {
        string name = _name.Text.Trim(), host = _host.Text.Trim();
        if (host == "" || !PlayerName.IsValid(name))
        {
            _message.Text = host == "" ? "Enter a server address." : PlayerName.Rule;
            return;
        }
        var settings = Settings.Open();
        settings.SetValue("join", "name", name);
        settings.SetValue("join", "host", host);
        settings.SetValue("join", "password", _password.Text.Trim());
        settings.SetValue("join", "figure", Chosen == Figure.Woman ? "woman" : "man");
        if (Settings.File != "")
            settings.Save(Settings.File);
        join(name, host, _password.Text.Trim());
    }
}
