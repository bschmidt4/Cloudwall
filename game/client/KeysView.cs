using System.Linq;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What every key does, for as long as someone wants to see it.</summary>
public partial class KeysView : PanelContainer
{
    private static readonly (string Keys, string What)[] Usual =
    [
        ("W A S D", "Move"), ("Shift", "Sprint. Strike while you run for a hard blow that goes far, but a miss leaves you open"), ("C", "Crouch and sneak, and stand up again. Animals and enemies notice you later, above all from behind and in grass, and a blow they never saw coming does three times as much"), ("Space", "Jump. In the air, open and fold a glider"), ("Ctrl", "Roll the way you move. Also lets go of a cliff, dives and flies down"), ("1 to 8", "Choose what to hold"),
        ("Left click", "Slash or punch, use a tool, eat, drink or fish. Hold it to draw a bow"), ("Q", "Thrust: far and straight ahead"), ("V", "Strike from above: slow, and no guard stops it. Hold it to wait for the right moment"), ("Right click", "Guard, lower a bow, dig or plant. Raised in the last moment, a guard throws the other off balance. Jump while you run with a shield up, and you slide downhill on it"),
        ("E", "Pick up, harvest, feed, ride, drink, open, exchange names, or put what you hold on a fire or into a pot"), ("F", "Raise the ground"), ("G", "Use the power that a strange fruit gave you"), ("R", "Turn a piece, or load and fire a cannon"), ("B", "Build airships, and save designs of your own"), ("X", "Take down with a hammer, pull up a plant, lift a boat, or take food out of a pot"),
        ("Space and Ctrl", "At the helm of an airship: up and down. W and S set how fast it goes, A and D turn the wheel, which stays where it is, X ties it up"),
        ("H", "Call your flying animal. Whistling into the microphone does the same"), ("Alt", "Wave, bow, dance, sit down and so on: hold it, move the mouse, and let go"), ("Tab", "Pack and making things"), ("T", "Talk, while the microphone is closed"), ("Y", "Whisper, talk or shout"), ("O", "Open or close the microphone"), ("M", "Mute whoever you look at"),
        ("Wheel", "Zoom"), ("Right mouse, at the helm", "Move the view aside"), ("/", "Show or hide these keys"), ("Esc", "Settings, and leaving"),
    ];

    private static readonly (string Keys, string What)[] Tests =
    [
        ("[", "God mode: nothing hurts you, nothing runs out, and you make anything out of nothing"), ("9", "Call a pirate ship"), ("0", "Call an airship of your own, and go aboard"),
        ("Z", "Fly fast through everything, and land again. Press Shift to go faster"), ("I", "Go to the edge of the land"),
        ("F1 to F5", "Go to where people start"), ("F6 to F10", "Go to other places"), ("F11", "Go to the next of the remaining places"), ("F12", "Go to the next island"), ("L", "Drop a log"), ("K, U", "Make a cart or a cannon"), ("Comma", "Make the next kind of boat"),
        (". and P", "Make a horse, or something that flies"), ("Semicolon", "Dig a cellar"), ("'", "Get items"), ("N", "Skip an eighth of the day"), ("]", "Change the weather"), ("J", "Call the next kind of animal, an ambush, a camp or an event"),
    ];

    /// <param name="tests">Whether to show the keys that only work on a server for testing too.</param>
    /// <param name="admin">And the one for admins.</param>
    public KeysView(bool tests, bool admin)
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        Skin.Glass(this, 24f);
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

    /// <summary>Smaller if the screen has no room for all of it.</summary>
    public override void _Process(double delta)
    {
        if (!Visible)
            return;
        var room = GetViewportRect().Size - new Vector2(24f, 24f);
        PivotOffset = Size / 2f;
        Scale = Vector2.One * Mathf.Min(1f, Mathf.Min(room.X / Size.X, room.Y / Size.Y));
    }

    /// <summary>Such as "K, U" or "F1 to F5", with each key as one, and the words between them left as they are.</summary>
    private static HBoxContainer Caps(string keys)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        if (keys.EndsWith(" click") || keys.StartsWith("Left of"))
        {
            row.AddChild(Skin.Cap(keys));
            return row;
        }
        foreach (string word in keys.Replace(",", "").Split(' '))
            row.AddChild(word is "to" or "and" ? Skin.Caption(word) : Skin.Cap(Controls.NameOf(word)));
        return row;
    }

    private static VBoxContainer Column(string head, (string Keys, string What)[] lines)
    {
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 10);
        var title = new Label { Text = head };
        Skin.Head(title, 19);
        box.AddChild(title);
        var grid = new GridContainer { Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 4);
        foreach (var (keys, what) in lines)
        {
            grid.AddChild(Caps(keys));
            var does = new Label { Text = Controls.Say(what) };
            does.AddThemeFontSizeOverride("font_size", 15);
            grid.AddChild(does);
        }
        box.AddChild(grid);
        return box;
    }
}
