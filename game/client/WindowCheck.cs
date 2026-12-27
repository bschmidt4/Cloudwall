using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>An automated check that uses the real windows of the game like a person, with their buttons and with keys.</summary>
/// <param name="tag">What each line of it begins with.</param>
public abstract partial class WindowCheck(LaunchArgs args, string tag) : Node
{
    private bool _bad;

    protected LaunchArgs Args => args;

    protected static bool Windowed => DisplayServer.GetName() != "headless";

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception e)
        {
            Is("ran to the end", false, e.ToString());
        }
        GD.Print($"[{tag}] {(_bad ? "FAIL" : "PASS")}");
        GetTree().Quit(_bad ? 1 : 0);
    }

    protected abstract Task Run();

    protected bool Joined => GetTree().Root.FindChildren("*", "", true, false).OfType<Hud>().Any(h => h.Status.Text.Contains("shows the keys"));
    protected ClientMain Client => GetTree().Root.FindChildren("*", "", true, false).OfType<ClientMain>().Last();

    protected void Is(string what, bool right, string but = "")
    {
        GD.Print($"[{tag}] {(right ? "ok" : "PROBLEM")}: {what}{(right || but == "" ? "" : $", but {but}")}");
        _bad |= !right;
    }

    protected void Is<T>(string what, T wanted, T found) => Is(what, Equals(wanted, found), $"it is {found} and not {wanted}");

    protected async Task Wait(double seconds)
    {
        // A frame at least, so that whatever was pressed has been heard.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    }

    protected T Find<T>(string name) where T : Node =>
        GetTree().Root.FindChildren(name, "", true, false).OfType<T>().LastOrDefault(n => !n.IsQueuedForDeletion() && n.IsInsideTree()) ?? throw new InvalidOperationException($"there is no {name}");

    protected void Press(string name)
    {
        var button = Find<Button>(name);
        if (button.ToggleMode)
            button.SetPressedNoSignal(true);
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    protected void Choose(string name, int which)
    {
        var list = Find<OptionButton>(name);
        list.Select(which);
        list.EmitSignal(OptionButton.SignalName.ItemSelected, which);
    }

    protected async Task Type(Key key, double held = 0)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });
        await Wait(held);
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
        await Wait(0.05);
    }

    protected async Task Picture(string name)
    {
        if (!Windowed || args.Get("pictures", "") is not { Length: > 0 } folder)
            return;
        await Wait(1.5);
        GetViewport().GetTexture().GetImage().SavePng($"{folder}/{name}.png");
    }

}
