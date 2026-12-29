using System;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Asks for a name and a server. The name stands in for an account until Steam login exists.</summary>
public partial class JoinMenu(string message, Action<string, string, string> join) : CanvasLayer
{
    /// <summary>What whoever plays here wants to look like.</summary>
    public static Guise Chosen { get; private set; } = Guise.Plain(Figure.Man);
    /// <summary>Whether they ever made a character. Nobody joins without one, because they couldn't change it later.</summary>
    private static bool _made;
    private readonly LineEdit _name = new() { PlaceholderText = "Your name", MaxLength = SimConfig.MaxNameLength, CustomMinimumSize = new Vector2(360, 44) };
    private readonly LineEdit _host = new() { PlaceholderText = "Server address", CustomMinimumSize = new Vector2(360, 44) };
    private readonly LineEdit _password = new() { PlaceholderText = "Only if the server has one", Secret = true, MaxLength = 100, CustomMinimumSize = new Vector2(360, 44) };
    private readonly Label _message = new() { Text = message, HorizontalAlignment = HorizontalAlignment.Center };

    public JoinMenu() : this("", (_, _, _) => { }) { }

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var settings = Settings.Open();
        _name.Text = settings.GetValue("join", "name", "").AsString();
        _host.Text = settings.GetValue("join", "host", "127.0.0.1").AsString();
        _password.Text = settings.GetValue("join", "password", "").AsString();


        // Before there was more to choose, only the figure was kept.
        string look = settings.GetValue("join", "look", "").AsString();
        if (Guise.Parse(look) is { } made)
            (Chosen, _made) = (made, true);
        else if (!_made)
            Chosen = Guise.Plain(settings.GetValue("join", "figure", "").AsString() == "woman" ? Figure.Woman : Figure.Man);
        var scene = new TitleScene();
        AddChild(scene);
        // Dark on the left and clear on the right, where whoever is about to play is seen
        var left = new PanelContainer { AnchorBottom = 1f };
        left.AddThemeStyleboxOverride("panel", new StyleBoxTexture
        {
            Texture = new GradientTexture2D { Width = 256, Height = 4, Gradient = new Gradient { Offsets = [0f, 0.45f, 0.7f, 0.88f, 1f], Colors = [new Color(0f, 0f, 0f, 0.80f), new Color(0f, 0f, 0f, 0.66f), new Color(0f, 0f, 0f, 0.30f), new Color(0f, 0f, 0f, 0.07f), new Color(0f, 0f, 0f, 0f)] } },
            ContentMarginLeft = 80f, ContentMarginRight = 320f,
        });
        AddChild(left);
        var both = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        both.AddThemeConstantOverride("separation", 28);
        left.AddChild(both);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        var title = new Label { Text = "CLOUDWALL" };
        Skin.Head(title, 56);
        title.RemoveThemeStyleboxOverride("normal");
        title.AddThemeColorOverride("font_color", Colors.White);
        both.AddChild(title);
        both.AddChild(box);
        if (Diary.Crash is { } crash && !Diary.SendCrash)
            both.AddChild(AboutCrash(crash));
        var looks = new Button { Name = "Character", Text = _made ? "Your character" : "Make your character", CustomMinimumSize = new Vector2(360, 44) };
        looks.Pressed += Create;
        _create = Create;
        void Create()
        {
            var creator = new CreatorView(scene, Chosen);
            left.Visible = false;
            AddChild(creator);
            creator.Done += chosen =>
            {
                creator.QueueFree();
                scene.Studio = null;
                left.Visible = true;
                if (chosen != null)
                    Keep(chosen);
                looks.Text = _made ? "Your character" : "Make your character";
                scene.Show(Chosen);
            };
        }
        var button = new Button { Name = "JoinNow", Text = "Join", ThemeTypeVariation = "Main", CustomMinimumSize = new Vector2(360, 56) };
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
        foreach (var child in new Control[] { Skin.Caption("Name"), _name, looks, Skin.Caption("Server"), _host, Skin.Caption("Password"), _password, new Control { CustomMinimumSize = new Vector2(0, 10) }, button, set, _message })
            box.AddChild(child);
        _name.GrabFocus();
    }

    private Action? _create;

    private void Keep(Guise chosen)
    {
        (Chosen, _made) = (chosen, true);
        _message.Text = "Press Join when you are ready.";
        var settings = Settings.Open();
        settings.SetValue("join", "look", chosen.ToString());
        settings.SetValue("join", "figure", chosen.Figure == Figure.Woman ? "woman" : "man");
        if (Settings.File != "")
            settings.Save(Settings.File);
    }

    /// <summary>Asks whether to send what happened before the game stopped by itself.</summary>
    private static PanelContainer AboutCrash(string crash)
    {
        var window = new PanelContainer { Name = "Crash", SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        window.AddThemeStyleboxOverride("panel", Skin.Box(new Color(0f, 0f, 0f, 0.4f), 4f, 16f, 16f, 1f, Skin.Bright with { A = 0.26f }));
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
        string name = PlayerName.Tidy(_name.Text), host = _host.Text.Trim();
        if (host == "" || !PlayerName.IsValid(name))
        {
            _message.Text = host == "" ? "Enter a server address." : PlayerName.Rule;
            return;
        }
        if (!_made)
        {
            _create?.Invoke();
            return;
        }
        var settings = Settings.Open();
        settings.SetValue("join", "name", name);
        settings.SetValue("join", "host", host);
        settings.SetValue("join", "password", _password.Text.Trim());
        if (Settings.File != "")
            settings.Save(Settings.File);
        join(name, host, _password.Text.Trim());
    }
}
