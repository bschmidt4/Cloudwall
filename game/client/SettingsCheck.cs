using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// An automated check that uses the settings like a person, with the buttons and keys of the real windows. "--settings-check change" changes every one of
/// them, first before joining and then in the world, and looks whether it counts at once. "--settings-check again" is for the next start, and only looks.
/// </summary>
public partial class SettingsCheck(LaunchArgs args, Action<Node> show, Action<string, string, string> join) : WindowCheck(args, "settings")
{
    public SettingsCheck() : this(new LaunchArgs([]), _ => { }, (_, _, _) => { }) { }

    protected override Task Run() => Args.Get("settings-check", "") == "again" ? Again() : Change();

    private static float Loud(string bus) => AudioServer.GetBusVolumeDb(AudioServer.GetBusIndex(bus));

    /// <summary>What the engine itself does now.</summary>
    private void Counts()
    {
        var window = GetWindow();
        Is("everything is half as loud", Mathf.IsEqualApprox(Loud("Master"), -10f, 0.01f), $"{Loud("Master")} dB");
        Is("the world is half as loud", Mathf.IsEqualApprox(Loud(Sounds.All), -10f, 0.01f), $"{Loud(Sounds.All)} dB");
        Is("no music", AudioServer.IsBusMute(AudioServer.GetBusIndex(Sounds.Music)));
        Is("walls and caves are part of it", $"{Sounds.All} {Sounds.World}", $"{AudioServer.GetBusSend(AudioServer.GetBusIndex(Sounds.World))} {AudioServer.GetBusSend(AudioServer.GetBusIndex(Sounds.Muffled))}");
        Is("the mouse is faster and the other way around", Settings.MouseSpeed is > 1.99f and < 2.01f && Settings.MouseUpsideDown);
        Is("brighter", Settings.Brightness is > 1.19f and < 1.21f);
        Is("no filter", 0f, Settings.Filter);
        Is("smoother edges", Viewport.Msaa.Msaa4X, window.Msaa3D);
        Is("thin grass", Sward.Density is > 0.34f and < 0.36f, $"{Sward.Density}");
        Is("no rays", false, Rays.On);
        Is("rough shadows", 1, Settings.Shadows);
        Is("finer picture", 1080f, Settings.Lines);
        Is("at most 90 pictures", 90, Engine.MaxFps);
        Is("larger text", Mathf.IsEqualApprox(window.ContentScaleFactor, Settings.Scale(window.Size)) && Settings.Scale(new(1920, 1080)) is > 1.19f and < 1.21f, $"{window.ContentScaleFactor}");
        Is("text suits every screen", (1f, 1f, 1.5f, true), (Settings.Suits(new(1920, 1080)), Settings.Suits(new(2560, 1440)), Settings.Suits(new(3840, 2160)), Settings.Suits(new(1366, 768)) is > 0.8f and < 0.9f));
        if (Windowed)
            Is("does not wait for the screen", DisplayServer.VSyncMode.Disabled, DisplayServer.WindowGetVsyncMode());
        Is("E is on G, and what was there on E", (Key.G, Key.E, Key.G), (Controls.At(Key.E), Controls.Meaning(Key.G), Controls.Meaning(Key.E)));
        Is("forward and raising the ground changed places", (Key.F, Key.W, Key.W, Key.F), (Controls.At(Key.W), Controls.At(Key.F), Controls.Meaning(Key.F), Controls.Meaning(Key.W)));
        Is("hints name the new keys", "G: open the door. F and S", Controls.Say("E: open the door. ") + Controls.Say("W and S: ")[..^2]);
        Is("the pack stays on Tab", Key.Tab, Controls.At(Key.Tab));
    }

    private async Task Again()
    {
        Counts();
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.2);
        Press("Settings");
        Is("the window shows what is set", (0.5, 2, 1), (Find<HSlider>("Volume").Value, Find<OptionButton>("Lines").Selected, Find<OptionButton>("Grass").Selected));
        Is("and the keys", "G", Find<Button>("KeyE").Text);
        Press("Reset");
        await Wait(0.7);
        Is("all of it can be undone", (1f, 0.8f, Key.E), (Settings.Volume, Sward.Density, Controls.At(Key.E)));
        Is("and is", "E", Find<Button>("KeyE").Text);
        // Written before anything was on Alt: nobody loses their keys because of what is new.
        var older = new ConfigFile();
        older.SetValue("keys", OS.GetKeycodeString(Key.Shift), OS.GetKeycodeString(Key.Alt));
        older.SetValue("keys", OS.GetKeycodeString(Key.E), OS.GetKeycodeString(Key.Q));
        Controls.Load(older);
        Is("keys from an older version stay, and what is new goes elsewhere", (Key.Alt, Key.Q, Key.N, Key.J), (Controls.At(Key.Shift), Controls.At(Key.E), Controls.At(Key.Q), Controls.At(Key.Alt)));
        Controls.Reset();
    }

    private async Task Change()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.2);
        await Picture("menu");
        Press("Settings");
        await Picture("sound");
        Find<HSlider>("Volume").Value = 0.5;
        Find<HSlider>("Sounds").Value = 0.5;
        Find<HSlider>("Music").Value = 0.0;
        Find<HSlider>("MouseSpeed").Value = 2.0;
        Find<HSlider>("Brightness").Value = 1.2;
        Find<HSlider>("Filter").Value = 0.0;
        Choose("UpsideDown", 1);
        Choose("Lines", 2);
        Choose("Edges", 2);
        Choose("Grass", 1);
        Choose("Rays", 1);
        Choose("Shadows", 1);
        Choose("MostPictures", 3);
        Choose("WaitForScreen", 1);
        Choose("Interface", 2);
        foreach (string page in new[] { "Keys", "Graphics", "Window", "Mouse" })
        {
            Press("Tab" + page);
            await Picture(page.ToLowerInvariant());
        }
        Press("TabKeys");
        Press("KeyE");
        await Type(Key.F5);
        Is("a key that can't be taken", Key.E, Controls.At(Key.E));
        await Type(Key.G);
        Press("KeyW");
        await Type(Key.F);
        Press("KeyTab");
        await Type(Key.Escape);
        Counts();
        if (Windowed)
        {
            Choose("FullScreen", 1);
            await Wait(1);
            Is("full screen", Window.ModeEnum.Fullscreen, GetWindow().Mode);
            Choose("FullScreen", 0);
            await Wait(1);
            Is("a window again", Window.ModeEnum.Windowed, GetWindow().Mode);
        }

        join("Tinker", "127.0.0.1", "");
        for (int i = 0; i < 100 && !Joined; i++)
            await Wait(0.2);
        Is("joined", Joined);
        Is("voices have buses", AudioServer.GetBusIndex("Voices") >= 0);
        await Wait(2);
        if (Windowed)
            await Walk();
        await Gods();
        await Type(Key.Escape);
        Is("Esc opens the menu", Find<GameMenu>("GameMenu").Visible);
        await Picture("game");
        Press("Settings");
        await Wait(0.1);
        Find<HSlider>("Voices").Value = 2.0;
        Is("voices are twice as loud", Mathf.IsEqualApprox(Loud("Muffled voices indoors"), 10f, 0.01f), $"{Loud("Muffled voices indoors")} dB");
        await World();
        // Back to the first page, and then to the world
        await Type(Key.Escape);
        Is("Esc goes back a page", Find<GameMenu>("GameMenu").Visible);
        await Type(Key.Escape);
        Is("and then to the world", !Find<GameMenu>("GameMenu").Visible);
        Counts();
    }

    /// <summary>In god mode everything can be made, with the buttons that a player presses.</summary>
    private async Task Gods()
    {
        var client = Client;
        // Keys do nothing without a mouse to capture.
        if (Windowed)
            await Type(Key.Q);
        else
            client.Session.SetGod(true);
        await Wait(1);
        await Type(Key.Tab);
        await Wait(0.5);
        Is("a god", client.Session.God);
        var making = GetTree().Root.FindChildren("*", "", true, false).OfType<CraftView>().Last();
        var (barred, press) = making.Offers();
        Is("a god can make everything", barred.Count == 0, "not " + string.Join(", ", barred));
        var data = client.Session.Data;
        int made = 0;
        List<string> not = [];
        foreach (var recipe in data.Recipes.Where(r => !r.Makes.Large))
        {
            int before = client.Session.Pack.Slots.Where(i => !i.Empty && i.Item == recipe.Makes.Index).Sum(i => i.Count);
            press(recipe);
            await Wait(0.5);
            if (client.Session.Pack.Slots.Where(i => !i.Empty && i.Item == recipe.Makes.Index).Sum(i => i.Count) > before)
                made++;
            else
                not.Add(recipe.Makes.Name);
            if (made + not.Count == 12)
                break;
        }
        Is("and does", not.Count == 0, "not " + string.Join(", ", not));
        await Picture("god");
        await Type(Key.Tab);
        client.Session.SetGod(false);
        await Wait(0.5);
    }

    /// <summary>With the key that was chosen, and not with the one that did it before.</summary>
    private async Task Walk()
    {
        Vector3 Here() => GetViewport().GetCamera3D().GlobalPosition with { Y = 0f };
        Input.MouseMode = Input.MouseModeEnum.Captured;
        await Wait(0.5);
        var from = Here();
        await Type(Key.W, 1);
        float still = Here().DistanceTo(from);
        from = Here();
        await Type(Key.F, 1);
        Is("walks with the new key only", still < 0.3f && Here().DistanceTo(from) > 2f, $"{still:0.0} m with the old one and {Here().DistanceTo(from):0.0} m with the new one");
    }

    /// <summary>What takes the most to change while the world is drawn.</summary>
    private async Task World()
    {
        var air = GetTree().Root.FindChildren("*", "", true, false).OfType<Atmosphere>().Last();
        await Picture("thin");
        if (Rays.Can)
        {
            Is("nothing follows rays", 0, air.RayThings);
            for (int i = 0; i < 3; i++)
            {
                Choose("Rays", 0);
                await Wait(i == 2 ? 6 : 0.3);
                if (i == 2)
                    Is("rays follow the world", air.RayThings > 20, $"only {air.RayThings} things");
                await Picture("rays" + i);
                Choose("Rays", 1);
                await Wait(0.3);
            }
        }
        foreach (float much in new[] { 1f, 3f, 0f })
        {
            Find<HSlider>("Filter").Value = much;
            await Wait(0.2);
            await Picture("filter" + much);
        }
        foreach (int much in new[] { 0, 3, 1 })
        {
            Choose("Grass", much);
            await Wait(0.5);
            await Picture("grass" + much);
        }
        foreach (int lines in new[] { 0, 3, 2 })
        {
            Choose("Lines", lines);
            await Wait(0.2);
            await Picture("lines" + lines);
            float tall = GetWindow().Size.Y, wanted = lines switch { 0 => 480f, 3 => tall, _ => 1080f };
            if (Windowed)
                Is($"drawn with {wanted} lines", Mathf.Abs(GetViewport().Scaling3DScale * tall - wanted) < 2f, $"{GetViewport().Scaling3DScale * tall:0}");
        }
        foreach (int shadows in new[] { 0, 3, 1 })
        {
            Choose("Shadows", shadows);
            await Wait(0.2);
            await Picture("shadows" + shadows);
            Is(shadows == 0 ? "no shadows" : "shadows", shadows > 0, air.GetChildren().OfType<DirectionalLight3D>().First().ShadowEnabled);
        }
    }
}
