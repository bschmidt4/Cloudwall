using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The window with all settings. Each counts at once, and is saved a moment later.</summary>
public partial class SettingsView : PanelContainer
{
    private static readonly string[] Pages = ["Sound", "Mouse", "Keys", "Graphics", "Window"];

    private readonly Dictionary<string, Control> _pages = [];
    private readonly Dictionary<Key, Button> _keys = [];
    private readonly Label _says = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 48), Modulate = new Color(1f, 0.85f, 0.4f) };
    /// <summary>Show what is set, after it was changed from elsewhere.</summary>
    private readonly List<Action> _show = [];
    private Key _asks;
    private double _saveIn = -1;
    private bool _showing;

    /// <summary>Someone is done here.</summary>
    public event Action? Done;

    /// <summary>Whether the next key is meant for a choice here, and nothing else may take it.</summary>
    public bool Asks => _asks != Key.None;

    public SettingsView()
    {
        SetAnchorsPreset(LayoutPreset.Center);
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
    }

    public override void _Ready()
    {
        Skin.Glass(this, 28f);
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 12);
        AddChild(all);
        var head = new Label { Text = "Settings" };
        Skin.Head(head, 24);
        all.AddChild(head);
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 8);
        all.AddChild(tabs);
        var either = new ButtonGroup();
        foreach (string page in Pages)
        {
            var tab = new Button { Name = "Tab" + page, Text = page, ToggleMode = true, ButtonGroup = either, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(114, 40) };
            tab.Pressed += () => Open(page);
            tabs.AddChild(tab);
            var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(610, 400), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Visible = false };
            var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 8);
            scroll.AddChild(rows);
            all.AddChild(scroll);
            _pages[page] = scroll;
        }
        Sound();
        Mouse();
        Keys();
        Graphics();
        Screen();
        all.AddChild(_says);
        var last = new HBoxContainer();
        last.AddThemeConstantOverride("separation", 12);
        var reset = new Button { Name = "Reset", Text = "All as it was at first", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(220, 44) };
        reset.Pressed += () =>
        {
            Settings.Reset();
            Take();
            ShowAll();
            _says.Text = "Everything is as it was at first.";
        };
        var done = new Button { Name = "Done", Text = "Done", ThemeTypeVariation = "Main", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(160, 44) };
        done.Pressed += () => Done?.Invoke();
        last.AddChild(reset);
        last.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        last.AddChild(done);
        all.AddChild(last);
        tabs.GetChild<Button>(0).ButtonPressed = true;
        Open(Pages[0]);
        ShowAll();
        VisibilityChanged += () =>
        {
            Stop();
            _says.Text = "";
            SaveNow();
        };
    }

    public override void _ExitTree() => SaveNow();

    public override void _Process(double delta)
    {
        if (_saveIn >= 0 && (_saveIn -= delta) < 0)
            Settings.Save();
    }

    private void SaveNow()
    {
        if (_saveIn >= 0)
            Settings.Save();
        _saveIn = -1;
    }

    private void Open(string page)
    {
        Stop();
        _says.Text = "";
        foreach (var (name, its) in _pages)
            its.Visible = name == page;
    }

    /// <summary>Something was changed.</summary>
    private void Take()
    {
        Settings.Apply(GetWindow());
        // Not for each step of a slider
        _saveIn = 0.5;
    }

    private void ShowAll()
    {
        _showing = true;
        foreach (var show in _show)
            show();
        _showing = false;
    }

    // --- Rows -------------------------------------------------------------------------------------

    private void Row(string page, string text, Control choice, string more = "")
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 14);
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(290, 0), VerticalAlignment = VerticalAlignment.Center });
        row.AddChild(choice);
        var rows = _pages[page].GetChild(0);
        rows.AddChild(row);
        if (more == "")
            return;
        var small = new Label { Text = more, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(580, 0), Modulate = new Color(1f, 1f, 1f, 0.65f) };
        small.AddThemeFontSizeOverride("font_size", 13);
        rows.AddChild(small);
    }

    private void Slide(string page, string name, string text, float least, float most, Func<float> get, Action<float> set, string more = "")
    {
        var both = new HBoxContainer { CustomMinimumSize = new Vector2(280, 34) };
        both.AddThemeConstantOverride("separation", 12);
        var slider = new HSlider { Name = name, MinValue = least, MaxValue = most, Step = 0.05, Scrollable = false, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(200, 24), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var number = new Label { CustomMinimumSize = new Vector2(60, 0) };
        both.AddChild(slider);
        both.AddChild(number);
        slider.ValueChanged += value =>
        {
            number.Text = $"{value * 100:0}%";
            if (_showing)
                return;
            set((float)value);
            Take();
        };
        _show.Add(() =>
        {
            slider.Value = get();
            number.Text = $"{slider.Value * 100:0}%";
        });
        Row(page, text, both, more);
    }

    private void Choose<T>(string page, string name, string text, Func<T> get, Action<T> set, (string Text, T Value)[] choices, string more = "")
    {
        var list = new OptionButton { Name = name, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(270, 38) };
        foreach (var (called, _) in choices)
            list.AddItem(called);
        list.ItemSelected += i =>
        {
            set(choices[i].Value);
            Take();
        };
        // -1 shows nothing, if someone wrote another one into the file.
        _show.Add(() => list.Select(Array.FindIndex(choices, c => EqualityComparer<T>.Default.Equals(c.Value, get()))));
        Row(page, text, list, more);
    }

    private static readonly (string, bool)[] YesNo = [("On", true), ("Off", false)];

    private void Sound()
    {
        Slide("Sound", "Volume", "Everything", 0f, 1f, () => Settings.Volume, v => Settings.Volume = v);
        Slide("Sound", "Sounds", "Sounds of the world", 0f, 2f, () => Settings.Sounds, v => Settings.Sounds = v);
        Slide("Sound", "Music", "Music", 0f, 2f, () => Settings.Music, v => Settings.Music = v, "It only plays now and then, and never in a fight.");
        Slide("Sound", "Voices", "Voices of others", 0f, 2f, () => Settings.Voices, v => Settings.Voices = v, "How far a voice can be heard stays the same.");
    }

    private void Mouse()
    {
        Slide("Mouse", "MouseSpeed", "Speed", 0.1f, 4f, () => Settings.MouseSpeed, v => Settings.MouseSpeed = v);
        Choose("Mouse", "UpsideDown", "Up and down", () => Settings.MouseUpsideDown, v => Settings.MouseUpsideDown = v, [("Up looks up", false), ("Up looks down", true)]);
    }

    private void Graphics()
    {
        Choose("Graphics", "Lines", "Sharpness", () => Settings.Lines, v => Settings.Lines = v,
            [("Very rough (480 lines)", 480f), ("As it is meant (720 lines)", Retro.Classic), ("Finer (1080 lines)", 1080f), ("As fine as the window", 0f)], "Fewer lines are also faster. Text always stays sharp.");
        Choose("Graphics", "Edges", "Smooth edges", () => Settings.Edges, v => Settings.Edges = v, [("Off", 0), ("On", 1), ("Smoother", 2)]);
        Slide("Graphics", "Brightness", "Brightness", 0.6f, 1.6f, () => Settings.Brightness, v => Settings.Brightness = v);
        Slide("Graphics", "Filter", "Old screen filter", 0f, 3f, () => Settings.Filter, v => Settings.Filter = v, "The few colors and dots of an old console. 0% is a clean picture. Sharpness above decides how coarse it is.");
        Choose("Graphics", "Grass", "Grass", () => Settings.Grass, v => Settings.Grass = v, [("Pictures of grass", 0f), ("Thin", 0.35f), ("Normal", 0.8f), ("Thick", 1.2f)], Sward.Can ? "" : "Your graphics card can only show pictures of grass.");
        Choose("Graphics", "Rays", "Rays of light", () => Settings.Rays, v => Settings.Rays = v, YesNo,
            Rays.Can ? "Follows real rays for shade, light that comes back from things, and mirrors in water. Off is a lot faster." : "Your graphics card can't follow rays, so this changes nothing.");
        Choose("Graphics", "Shadows", "Shadows of the sun", () => Settings.Shadows, v => Settings.Shadows = v, [("Off", 0), ("Rough", 1), ("Normal", 2), ("Fine", 3)]);
    }

    private void Screen()
    {
        Choose("Window", "FullScreen", "Size", () => Settings.FullScreen, v => Settings.FullScreen = v, [("Window", false), ("Full screen", true)]);
        Choose("Window", "Interface", "Text and windows", () => Settings.Interface, v => Settings.Interface = v, [("Small", 0.8f), ("Normal", 1f), ("Large", 1.2f)], "Normal suits the size of your screen.");
        Choose("Window", "WaitForScreen", "Wait for the screen", () => Settings.WaitForScreen, v => Settings.WaitForScreen = v, YesNo, "Without it pictures can tear, but come a little sooner.");
        Choose("Window", "MostPictures", "Pictures per second", () => Settings.MostPictures, v => Settings.MostPictures = v, [("As many as possible", 0), ("At most 30", 30), ("At most 60", 60), ("At most 90", 90), ("At most 120", 120), ("At most 144", 144), ("At most 240", 240)], "Fewer keep the computer cooler and quieter.");
    }

    // --- Keys -------------------------------------------------------------------------------------

    private void Keys()
    {
        foreach (var deed in Controls.All)
        {
            var key = new Button { Name = "Key" + deed.Usual, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(180, 36) };
            _keys[deed.Usual] = key;
            key.Pressed += () =>
            {
                Stop();
                _asks = deed.Usual;
                key.Text = "Press a key";
                _says.Text = $"Press the key for \"{deed.What}\", or Esc to leave it as it is.";
            };
            Row("Keys", deed.What, key);
        }
        _show.Add(ShowKeys);
    }

    private void ShowKeys()
    {
        foreach (var (usual, button) in _keys)
            button.Text = Controls.NameOf(usual);
    }

    private void Stop()
    {
        _asks = Key.None;
        ShowKeys();
    }

    /// <summary>Before anything else hears of the key.</summary>
    public override void _Input(InputEvent e)
    {
        if (!Asks || !IsVisibleInTree() || e is not InputEventKey { Pressed: true, Echo: false } pressed)
            return;
        GetViewport().SetInputAsHandled();
        var (usual, to) = (_asks, pressed.PhysicalKeycode);
        if (to == Key.Escape)
        {
            Stop();
            _says.Text = "";
            return;
        }
        if (!Controls.CanTake(to))
        {
            _says.Text = "That key always does the same. Press another one, or Esc to leave it as it is.";
            return;
        }
        var other = Controls.Put(usual, to);
        Stop();
        _says.Text = other is { } them ? $"\"{them.What}\" was there, and is on {Controls.NameOf(them.Usual)} now." : "";
        Take();
    }
}

/// <summary>What Esc opens while playing.</summary>
public partial class GameMenu : Control
{
    private readonly PanelContainer _choices = new();
    private readonly SettingsView _settings = new() { Visible = false };

    public event Action? GoOn, ShowKeys, TellProblem, Leave;

    public GameMenu()
    {
        (Name, Visible) = ("GameMenu", false);
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Ready()
    {
        Skin.Glass(_choices, 28f);
        _choices.SetAnchorsPreset(LayoutPreset.Center);
        (_choices.GrowHorizontal, _choices.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        _choices.AddChild(box);
        var head = new Label { Text = "CLOUDWALL", HorizontalAlignment = HorizontalAlignment.Center };
        Skin.Head(head, 26);
        box.AddChild(head);
        void Add(string name, string text, Action does)
        {
            var button = new Button { Name = name, Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(280, 46) };
            button.Pressed += does;
            box.AddChild(button);
        }
        Add("GoOn", "Go on playing", () => GoOn?.Invoke());
        box.GetNode<Button>("GoOn").ThemeTypeVariation = "Main";
        Add("Settings", "Settings", () => (_choices.Visible, _settings.Visible) = (false, true));
        Add("ShowKeys", "Show the keys", () => ShowKeys?.Invoke());
        Add("TellProblem", "Something is wrong", () => TellProblem?.Invoke());
        Add("Leave", "Leave", () => Leave?.Invoke());
        box.AddChild(new Label { Text = "The world goes on meanwhile. If you leave,\nyour body sleeps where it is.", HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1f, 1f, 1f, 0.65f) });
        AddChild(_choices);
        AddChild(_settings);
        _settings.Done += () => Back();
    }

    public void Open()
    {
        (Visible, _choices.Visible, _settings.Visible) = (true, true, false);
    }

    public void Close()
    {
        _settings.Visible = false;
        Visible = false;
    }

    /// <summary>One step back. Returns false from the first page, from which there is none.</summary>
    public bool Back()
    {
        if (!_settings.Visible)
            return false;
        (_choices.Visible, _settings.Visible) = (true, false);
        return true;
    }
}
