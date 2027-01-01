using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Takes a picture of every window and of the signs around the world, with the real game on a server for testing. "--ui-show" with "menus", "windows", "ship", "cracks" or "speed", and "--pictures" with a folder.</summary>
public partial class UiShow(LaunchArgs args, Action<Node> show, Action<string, string, string> join) : WindowCheck(args, "ui")
{
    public UiShow() : this(new LaunchArgs([]), _ => { }, (_, _, _) => { }) { }

    private async Task Snap(string name, double after = 0.5)
    {
        await Wait(after);
        if (Windowed && Args.Get("pictures", "") is { Length: > 0 } folder)
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{name}.png");
    }

    protected override async Task Run()
    {
        string part = Args.Get("ui-show", "");
        if (part == "menus")
        {
            await Menus();
            return;
        }
        if (part == "cracks")
        {
            await CrackSheet();
            return;
        }
        join("Painter " + part, "127.0.0.1", "");
        for (int i = 0; i < 150 && !Joined; i++)
            await Wait(0.2);
        Is("joined", Joined);
        await Wait(2);
        var hud = GetTree().Root.FindChildren("*", "", true, false).OfType<Hud>().Last();
        await (part == "ship" ? Ship(hud) : part == "speed" ? Speed(hud) : Windows(hud));
    }

    /// <summary>Everything that cracks, at each hit and while it comes apart.</summary>
    private async Task CrackSheet()
    {
        var sheet = new ColorRect { Color = new Color(0.36f, 0.47f, 0.28f) };
        sheet.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        show(sheet);
        var breaking = new System.Collections.Generic.List<(CrackIcon Icon, WorkSeen Last)>();
        foreach (var look in Enum.GetValues<CrackLook>())
            for (int i = 0; i < 9; i++)
            {
                var icon = new CrackIcon { Position = new Vector2(40 + i * 115, 50 + (int)look * 150), Scale = new Vector2(2f, 2f) };
                sheet.AddChild(icon);
                var seen = new WorkSeen(new WorkKey(Object: (uint)(look + 1) * 77), look, Math.Min(0.99f, (i + 1) / 8f));
                icon.Show(seen);
                if (i == 8)
                    breaking.Add((icon, seen));
            }
        await Snap("20-cracks", 1);
        // White on snow is the hardest to see.
        sheet.Color = new Color(0.90f, 0.93f, 0.97f);
        await Snap("20-cracks-snow");
        for (int i = 0; i < 3; i++)
        {
            foreach (var (icon, last) in breaking)
                icon.Break(last);
            await Snap("21-breaks-" + i, 0.1 + i * 0.17);
            await Wait(1);
        }
        Is("what broke is gone", breaking.All(b => !b.Icon.Visible));
        sheet.QueueFree();
    }

    private async Task Menus()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(1.5);
        await Snap("01-menu");
        Press("Settings");
        await Snap("02-sound");
        foreach (string page in new[] { "Keys", "Graphics" })
        {
            Find<Button>("Tab" + page).ButtonPressed = true;
            Press("Tab" + page);
            await Snap("03-" + page.ToLowerInvariant());
        }
    }

    private async Task Windows(Hud hud)
    {
        await Type(Key.Slash);
        await Snap("04-keys");
        await Type(Key.Slash);
        for (int i = 0; i < 3; i++)
            await Type(Key.G);
        await Type(Key.Key2);
        await Wait(1);
        await Snap("05-world");
        hud.Say("You could make 6 new things. Press Tab", 8f);
        hud.Announce("The server restarts at nine");
        await Snap("06-says");
        hud.ShowHurt(30, 1f);
        await Snap("07-hurt", 0.15);
        await Wait(1);
        await Type(Key.Tab);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = GetViewport().GetVisibleRect().Size / 2f - new Vector2(172, 100), GlobalPosition = GetViewport().GetVisibleRect().Size / 2f - new Vector2(172, 100) });
        await Snap("08-pack");
        await Still();
        await Type(Key.Tab);
        Client.ShowBuilder(true);
        await Snap("09-build");
        Client.ShowBuilder(false);
        await Type(Key.Minus);
        await Snap("10-problem");
        await Type(Key.Escape);
        await Type(Key.Quoteleft);
        await Snap("11-admin");
        await Type(Key.Escape);
        await Type(Key.Escape);
        await Snap("12-game");
        await Type(Key.Escape);
    }

    /// <summary>Pointing at things must not move or resize any window.</summary>
    private async Task Still()
    {
        var pack = GetTree().Root.FindChildren("*", "", true, false).OfType<PackView>().Last();
        string Places() => string.Join(" ", pack.FindChildren("*", "PanelContainer", true, false).OfType<PanelContainer>().Where(p => p.IsVisibleInTree()).Select(p => p.GetGlobalRect()));
        string before = Places(), longest = "";
        int moved = 0;
        for (int i = 0; i < Client.Session.Pack.Slots.Count; i++)
        {
            var at = pack.CenterOf(i);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.06);
            if (Places() != before)
                (moved, longest) = (moved + 1, longest == "" ? Client.Session.Data.NameOf(Client.Session.Pack.Slots[i]) : longest);
            if (i == 0 || i == 7 || i == 18)
                await Snap($"08-pack-{i}", 0.1);
        }
        Is($"windows stay where they are, moved by {moved} slots {longest}", moved == 0);
    }

    /// <summary>How long the graphics card needs for a picture, without anything over the world, with it, and with the pack open.</summary>
    private async Task Speed(Hud hud)
    {
        var screen = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(screen, true);
        async Task Measure(string what)
        {
            await Wait(0.8);
            var times = new System.Collections.Generic.List<double>();
            for (int i = 0; i < 150; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                times.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(screen));
            }
            times.Sort();
            GD.Print($"[ui] ok: {what}: {times[times.Count / 2]:0.00} ms");
        }
        for (int i = 1; i <= 2; i++)
        {
            hud.Visible = false;
            await Measure($"{i} world alone");
            hud.Visible = true;
            await Measure($"{i} with signs");
            await Type(Key.Tab);
            await Measure($"{i} with the pack");
            await Type(Key.Tab);
        }
    }

    private async Task Ship(Hud hud)
    {
        // Out of breath, so that the wheel is seen, and hurt
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.W, Keycode = Key.W, Pressed = true });
        await Snap("13-wheel", 4);
        foreach (var key in new[] { Key.Shift, Key.W })
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
        await Type(Key.Key0);
        await Wait(1.5);
        await Snap("13-ship");
        // In small steps, until they reach the wheel
        for (int i = 0; i < 25 && !hud.Prompt.Text.Contains("let go"); i++)
        {
            if (Client.Session.Frames.Ship(Client.Session.Predicted.Frame)?.Hull is { } hull)
                Client.Session.UsePiece(hull.Buildings.Values.Single().Pieces.First(p => p.Shape == Shared.Building.PieceShape.Helm).Id);
            await Wait(0.25);
            if (!hud.Prompt.Text.Contains("let go"))
                await Type(Key.W, 0.08);
        }
        Is("at the helm", hud.Prompt.Text.Contains("let go"));
        await Type(Key.W, 1);
        await Snap("14-helm");
        // What is rarely seen: hurt with more hearts than usual, out of breath, with a second ring, and freezing
        var some = new HBoxContainer { Position = new Vector2(500, 330) };
        some.AddThemeConstantOverride("separation", 30);
        var hearts = new Hearts();
        hearts.Show(100f, 170f, false);
        Wheel tired = new(), more = new(), cold = new("cold", 16f, 4f);
        tired.Show(0.2f, 1f, Skin.Bad, true);
        more.Show(1.3f, 1.6f, Skin.Good, false);
        cold.Show(0.7f, 1f, new Color(0.68f, 0.90f, 1f), true);
        var dial = new WarmthDial { Feels = -0.8f };
        foreach (var part in new Control[] { hearts, tired, more, cold, dial })
            some.AddChild(part);
        hud.AddChild(some);
        var card = new Card();
        hud.AddChild(card);
        card.Show("Whispering blade of the drowned lantern", PackView.RelicColor, "Relic. Does 48, or 61 a second, and reaches 2.1 m with both hands. It was forged where the clouds are thin and hums when a storm is near. Its shape makes it hard to block. Never wears out. Right-click to wear it. There is no room in your pack to take it off.", new Rect2(1500, 640, 92, 92));
        hud.AddChild(new Sign { Position = new Vector2(1250, 480), FontSize = 15, Plate = null, Side = 0f, Widest = 330f, Brief = true, Text = "In the pot: trout, berries. There is no water in it\nE: throw in mushroom\nClick: set the powder keg here and light it. It goes off after 4 seconds   R: turn it" });
        await Wait(1);
        hearts.Show(63f, 170f, true);
        await Snap("15-parts", 0.1);
    }
}
