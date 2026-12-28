using System.Linq;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What every key does, for as long as someone wants to see it.</summary>
public partial class KeysView : PanelContainer
{
    private static readonly (string Keys, string What)[] Usual =
    [
        ("W A S D", "Move"), ("Shift", "Sprint"), ("Space", "Jump. In the air, open and fold a glider"), ("Ctrl", "Roll the way you move. Also lets go of a cliff, dives and flies down"), ("1 to 8", "Choose what to hold"),
        ("Left click", "Attack, use a tool, eat, drink or fish. Hold it to strike harder or to draw a bow"), ("Right click", "Guard, lower a bow, dig or plant"),
        ("E", "Pick up, harvest, feed, ride, drink, open, exchange names, or put what you hold on a fire or into a pot"), ("F", "Raise the ground"), ("C", "Use the power that a strange fruit gave you"), ("R", "Turn a piece, or load and fire a cannon"), ("B", "Build airships, and save designs of your own"), ("X", "Take down with a hammer, pull up a plant, lift a boat, or take food out of a pot"),
        ("H", "Call your flying animal. Whistling into the microphone does the same"), ("Tab", "Pack and making things"), ("T", "Talk, while the microphone is closed"), ("Y", "Whisper, talk or shout"), ("O", "Open or close the microphone"), ("M", "Mute whoever you look at"),
        ("Wheel", "Zoom"), ("/", "Show or hide these keys"), ("Esc", "Settings, and leaving"),
    ];

    private static readonly (string Keys, string What)[] Tests =
    [
        ("Q", "God mode: nothing hurts you, nothing runs out, and you make anything out of nothing"), ("9", "Call a pirate ship"), ("0", "Call an airship of your own, and go aboard"),
        ("Z", "Fly fast through everything, and land again. Press Shift to go faster"), ("I", "Go to the edge of the land"),
        ("F1 to F5", "Go to where people start"), ("F6 to F10", "Go to other places"), ("F11", "Go to the next of the remaining places"), ("F12", "Go to the next island"), ("L", "Drop a log"), ("K, U", "Make a cart or a cannon"), ("Comma", "Make the next kind of boat"),
        (". and P", "Make a horse, or something that flies"), ("Semicolon", "Dig a cellar"), ("G", "Get items"), ("N", "Skip an eighth of the day"), ("V", "Change the weather"), ("J", "Call the next kind of animal, an ambush, a camp or an event"),
    ];

    /// <param name="tests">Whether to show the keys that only work on a server for testing too.</param>
    /// <param name="admin">And the one for admins.</param>
    public KeysView(bool tests, bool admin)
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", Skin.Window(20f));
        SetAnchorsPreset(LayoutPreset.Center);
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        var both = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        both.AddThemeConstantOverride("separation", 36);
        AddChild(both);
        both.AddChild(Column("Keys", [.. Usual, (Controls.NameOf(Key.Quoteleft), admin ? "Keep order as an admin" : "Report someone to the admins"), (Controls.NameOf(Key.Minus), "Tell about a problem with the game")]));
        if (tests)
            both.AddChild(Column("For testing", Tests));
    }

    public KeysView() : this(false, false) { }

    private static VBoxContainer Column(string head, (string Keys, string What)[] lines)
    {
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 10);
        var title = new Label { Text = head };
        Skin.Head(title, 19);
        box.AddChild(title);
        var grid = new GridContainer { Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 3);
        foreach (var (keys, what) in lines)
        {
            var name = new Label { Text = string.Join(' ', keys.Split(' ').Select(Controls.NameOf)) };
            name.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
            var does = new Label { Text = Controls.Say(what) };
            foreach (var label in new[] { name, does })
            {
                label.AddThemeFontSizeOverride("font_size", 14);
                grid.AddChild(label);
            }
        }
        box.AddChild(grid);
        return box;
    }
}
