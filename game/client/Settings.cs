using System;
using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What the player set, for all servers. It lies in the same file as the name they play with.</summary>
public static class Settings
{
    public const string Usual = "user://settings.cfg";

    /// <summary>Where they are kept. Empty for automated checks, which must not depend on how someone likes to play.</summary>
    public static string File { get; private set; } = Usual;

    // Each is a share, and 1 is as it was made.
    public static float Volume { get; set; }
    public static float Voices { get; set; }
    /// <summary>Everything but voices of others and music.</summary>
    public static float Sounds { get; set; }
    public static float Music { get; set; }
    public static float MouseSpeed { get; set; }
    public static bool MouseUpsideDown { get; set; }

    public static float Brightness { get; set; }
    /// <summary>How much of an old console's screen lies over the world: its few colors and pattern of dots. 0 for nothing.</summary>
    public static float Filter { get; set; }
    /// <summary>See <see cref="Sward.Density"/>.</summary>
    public static float Grass { get; set; }
    public static bool Rays { get; set; }
    /// <summary>0 to 2.</summary>
    public static int Edges { get; set; }
    /// <summary>0 to 3.</summary>
    public static int Shadows { get; set; }
    /// <summary>See <see cref="Retro.Lines"/>. 0 for as many as the window has.</summary>
    public static float Lines { get; set; }

    public static bool FullScreen { get; set; }
    public static bool WaitForScreen { get; set; }
    /// <summary>Pictures per second at most, or 0.</summary>
    public static int MostPictures { get; set; }
    /// <summary>How large text and windows are, on top of what suits the screen.</summary>
    public static float Interface { get; set; }

    /// <summary>After any of them was changed.</summary>
    public static event Action? Changed;

    static Settings() => Reset();

    /// <summary>As they are at first.</summary>
    public static void Reset()
    {
        (Volume, Voices, Sounds, Music, MouseSpeed, MouseUpsideDown) = (1f, 1f, 1f, 1f, 1f, false);
        (Brightness, Filter, Grass, Rays, Edges, Shadows, Lines) = (1f, 1f, 0.8f, true, 1, 2, Retro.Classic);
        (FullScreen, WaitForScreen, MostPictures, Interface) = (false, true, 0, 1f);
        Controls.Reset();
    }

    public static ConfigFile Open()
    {
        var file = new ConfigFile();
        if (File != "")
            file.Load(File);
        return file;
    }

    /// <summary>Uses what a file says, or an empty name for what is there at first.</summary>
    public static void Load(string file)
    {
        File = file;
        Reset();
        var from = Open();
        float Number(string section, string name, float usual, float least, float most) =>
            from.GetValue(section, name, usual) is { VariantType: Variant.Type.Float or Variant.Type.Int } v && float.IsFinite(v.AsSingle()) ? Mathf.Clamp(v.AsSingle(), least, most) : usual;
        bool Yes(string section, string name, bool usual) => from.GetValue(section, name, usual) is { VariantType: Variant.Type.Bool } v ? v.AsBool() : usual;
        Volume = Number("sound", "volume", Volume, 0f, 1f);
        Voices = Number("sound", "voices", Voices, 0f, 2f);
        Sounds = Number("sound", "sounds", Sounds, 0f, 2f);
        Music = Number("sound", "music", Music, 0f, 2f);
        MouseSpeed = Number("mouse", "speed", MouseSpeed, 0.1f, 4f);
        MouseUpsideDown = Yes("mouse", "upside_down", MouseUpsideDown);
        Brightness = Number("graphics", "brightness", Brightness, 0.6f, 1.6f);
        Filter = Number("graphics", "filter", Filter, 0f, 3f);
        Grass = Number("graphics", "grass", Grass, 0f, 1.5f);
        Rays = Yes("graphics", "rays", Rays);
        Edges = (int)Number("graphics", "edges", Edges, 0, 2);
        Shadows = (int)Number("graphics", "shadows", Shadows, 0, 3);
        Lines = Number("graphics", "lines", Lines, 0f, 4320f);
        FullScreen = Yes("window", "full_screen", FullScreen);
        WaitForScreen = Yes("window", "wait_for_screen", WaitForScreen);
        MostPictures = (int)Number("window", "most_pictures", MostPictures, 0, 1000);
        Interface = Number("window", "interface", Interface, 0.7f, 1.5f);
        // So few that nobody could find their way back to these settings
        if (MostPictures is > 0 and < 20)
            MostPictures = 20;
        if (Lines is > 0f and < 240f)
            Lines = 240f;
        Controls.Load(from);
    }

    public static void Save()
    {
        if (File == "")
            return;
        // It also holds what others put there.
        var to = Open();
        foreach (var (section, name, value) in new (string, string, Variant)[]
        {
            ("sound", "volume", Volume), ("sound", "voices", Voices), ("sound", "sounds", Sounds), ("sound", "music", Music), ("mouse", "speed", MouseSpeed), ("mouse", "upside_down", MouseUpsideDown),
            ("graphics", "brightness", Brightness), ("graphics", "filter", Filter), ("graphics", "grass", Grass), ("graphics", "rays", Rays), ("graphics", "edges", Edges), ("graphics", "shadows", Shadows), ("graphics", "lines", Lines),
            ("window", "full_screen", FullScreen), ("window", "wait_for_screen", WaitForScreen), ("window", "most_pictures", MostPictures), ("window", "interface", Interface),
        })
            to.SetValue(section, name, value);
        Controls.Save(to);
        if (to.Save(File) is not Error.Ok and var error)
            GD.PrintErr($"The settings could not be saved: {error}");
    }

    /// <summary>Makes all of them count, now.</summary>
    public static void Apply(Window window)
    {
        ApplySound();
        window.Msaa3D = Edges switch { 0 => Viewport.Msaa.Disabled, 1 => Viewport.Msaa.Msaa2X, _ => Viewport.Msaa.Msaa4X };
        window.ScreenSpaceAA = Edges == 0 ? Viewport.ScreenSpaceAAEnum.Disabled : Viewport.ScreenSpaceAAEnum.Fxaa;
        RenderingServer.DirectionalShadowAtlasSetSize(Shadows switch { <= 1 => 2048, 2 => 4096, _ => 8192 }, true);
        Sward.Density = Grass;
        Scenery.Rays.On = Rays;
        // Checks have windows of their own size, and measure how fast things are.
        if (File != "")
        {
            var mode = FullScreen ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
            if (FullScreen != window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen)
                window.Mode = mode;
            var wait = WaitForScreen ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
            if (DisplayServer.WindowGetVsyncMode() != wait)
                DisplayServer.WindowSetVsyncMode(wait);
            Engine.MaxFps = MostPictures;
            Fit(window);
            if (_fits != window)
            {
                _fits = window;
                window.SizeChanged += () => Fit(window);
            }
        }
        Changed?.Invoke();
    }

    private static Window? _fits;

    /// <summary>Everything is made for 1080 lines. It would be tiny with twice as many, and not fit on a small laptop.</summary>
    public static float Suits(Vector2I window)
    {
        float room = Mathf.Min(window.Y, window.X * 0.6f);
        return room > 1440f ? room / 1440f : room < 900f ? Mathf.Max(room / 900f, 0.6f) : 1f;
    }

    /// <summary>What everything is drawn with in a window of this size. Never so large that the widest thing, the choice of parts for ships, has no room.</summary>
    public static float Scale(Vector2I window) => Mathf.Max(Mathf.Min(Suits(window) * Interface, Mathf.Min(window.X / 1500f, window.Y / 850f)), 0.4f);

    private static void Fit(Window window)
    {
        if (Scale(window.Size) is var wanted && !Mathf.IsEqualApprox(window.ContentScaleFactor, wanted))
            window.ContentScaleFactor = wanted;
    }

    /// <summary>Also needed once there are buses for voices, which only the game itself makes.</summary>
    public static void ApplySound()
    {
        Loud("Master", Volume);
        Loud(Client.Sounds.All, Sounds);
        Loud(Client.Sounds.Music, Music);
        for (int i = 0; i < AudioServer.BusCount; i++)
            if (AudioServer.GetBusName(i) is var name && name.Contains("oices"))
                Loud(name, Voices);
    }

    private static void Loud(string name, float share)
    {
        int bus = AudioServer.GetBusIndex(name);
        if (bus < 0)
            return;
        AudioServer.SetBusMute(bus, share < 0.005f);
        // Twice as loud to the ear is about ten decibels, so that the middle of the slider also sounds like it.
        AudioServer.SetBusVolumeDb(bus, share < 0.005f ? -80f : 10f * MathF.Log2(share));
    }
}
