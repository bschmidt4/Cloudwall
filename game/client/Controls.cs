using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Which keys the player chose. Everything else goes on calling a key by where it is at first: <see cref="Held"/> looks at the one that was chosen
/// instead, <see cref="Meaning"/> tells what a pressed key stands for, and <see cref="Say"/> puts the chosen names into a hint.
/// </summary>
public static class Controls
{
    /// <param name="Usual">The key it is on at first, by where it lies on the keyboard.</param>
    public readonly record struct Deed(Key Usual, string What);

    public static readonly IReadOnlyList<Deed> All =
    [
        new(Key.W, "Forward"), new(Key.S, "Back"), new(Key.A, "Left"), new(Key.D, "Right"), new(Key.Space, "Jump, glide, climb higher"), new(Key.Shift, "Sprint"), new(Key.Ctrl, "Roll, let go, go lower"),
        new(Key.Q, "Thrust with a weapon"), new(Key.V, "Strike from above, hold to wait with it"),
        new(Key.E, "Use, pick up, open"), new(Key.X, "Take down, take out, the other choice"), new(Key.R, "Turn a piece, fire a cannon"), new(Key.F, "Raise the ground"), new(Key.C, "Crouch and sneak, or stand up again"), new(Key.G, "Use your power, once you have one"), new(Key.B, "Build airships"), new(Key.H, "Call your flying animal"), new(Key.Alt, "Wave, bow, sit down and so on"),
        new(Key.Tab, "Pack and making things"), new(Key.T, "Talk"), new(Key.O, "Microphone open or closed"), new(Key.Y, "Whisper, talk or shout"), new(Key.M, "Mute someone"),
        new(Key.Quoteleft, "Report someone, or keep order as an admin"), new(Key.Minus, "Tell about a problem with the game"), new(Key.Slash, "Show the keys"),
    ];

    /// <summary>Only those that were moved: where from and where to, and the other way around.</summary>
    private static readonly Dictionary<Key, Key> Moved = [], Means = [];
    private static readonly Dictionary<string, Key> ByName = All.ToDictionary(d => UsualName(d.Usual), d => d.Usual);
    private static readonly Dictionary<string, string> Said = [];

    /// <summary>Where the key lies that now does this.</summary>
    public static Key At(Key usual) => Moved.GetValueOrDefault(usual, usual);

    public static bool Held(Key usual) => Input.IsPhysicalKeyPressed(At(usual));

    /// <summary>What a key stands for that was pressed, or none if what it did at first is somewhere else now.</summary>
    public static Key Meaning(Key pressed) => Means.TryGetValue(pressed, out var usual) ? usual : Moved.ContainsKey(pressed) ? Key.None : pressed;

    /// <summary>These always do the same, so that nobody can lock themselves out, and the numbers belong to what they hold.</summary>
    public static bool CanTake(Key key) => key is not (Key.None or Key.Unknown or Key.Escape or Key.Print or Key.Meta or Key.Capslock or Key.Numlock or Key.Scrolllock or (>= Key.Key1 and <= Key.Key8) or (>= Key.F1 and <= Key.F12));

    /// <summary>Puts something on another key. Returns what was there before, which takes the old key in exchange.</summary>
    public static Deed? Put(Key usual, Key to)
    {
        var from = At(usual);
        if (from == to || !CanTake(to))
            return null;
        Deed? other = All.Where(d => At(d.Usual) == to).Cast<Deed?>().FirstOrDefault();
        Set(usual, to);
        if (other is { } them)
            Set(them.Usual, from);
        Know();
        return other;
    }

    private static void Set(Key usual, Key to)
    {
        if (usual == to)
            Moved.Remove(usual);
        else
            Moved[usual] = to;
    }

    private static void Know()
    {
        Means.Clear();
        foreach (var (usual, at) in Moved)
            Means[at] = usual;
        Said.Clear();
    }

    /// <summary>Takes the keys from a file. Whatever makes no sense stays where it is at first.</summary>
    public static void Load(ConfigFile file)
    {
        Moved.Clear();
        foreach (var (usual, _) in All)
            if (OS.FindKeycodeFromString(file.GetValue("keys", OS.GetKeycodeString(usual), "").AsString()) is var to && CanTake(to))
                Set(usual, to);
        // What is new since that file was written may usually be on a key that they chose for something else. It goes to one that is free.
        foreach (var (usual, _) in All)
            if (!file.HasSectionKey("keys", OS.GetKeycodeString(usual)) && Moved.ContainsValue(usual) && !Moved.ContainsKey(usual))
                foreach (var free in (Key[])[Key.V, Key.N, Key.J, Key.K, Key.L, Key.U, Key.I, Key.P, Key.Z, Key.Q])
                    if (All.All(d => At(d.Usual) != free))
                    {
                        Set(usual, free);
                        break;
                    }
        // Someone may have written into it by hand. Two on one key would leave one of them without any.
        if (All.Select(d => At(d.Usual)).Distinct().Count() < All.Count)
            Moved.Clear();
        Know();
    }

    public static void Save(ConfigFile file)
    {
        foreach (var (usual, _) in All)
            file.SetValue("keys", OS.GetKeycodeString(usual), OS.GetKeycodeString(At(usual)));
    }

    public static void Reset()
    {
        Moved.Clear();
        Know();
    }

    private static string UsualName(Key key) => key switch { Key.Slash => "/", Key.Quoteleft => "Left of 1", Key.Minus => "-", _ => OS.GetKeycodeString(key) };

    /// <summary>What is written on the key that does this, which depends on the keyboard: where one has a W, another has a Z.</summary>
    public static string NameOf(Key usual)
    {
        var at = At(usual);
        if (at == Key.Quoteleft)
            return UsualName(at);
        if (at is Key.Space or > Key.Special)
            return OS.GetKeycodeString(at);
        // Without a window there is no keyboard to ask.
        var label = DisplayServer.GetName() == "headless" ? at : DisplayServer.KeyboardGetLabelFromPhysical(at);
        return label is > Key.Space and < Key.Special ? ((char)label).ToString().ToUpperInvariant() : UsualName(at);
    }

    /// <summary>The same for the name it has at first, such as "Tab". Anything else is left as it is.</summary>
    public static string NameOf(string usual) => ByName.TryGetValue(usual, out var key) ? NameOf(key) : usual;

    /// <summary>A hint with the names of the keys that were chosen.</summary>
    public static string Say(string text)
    {
        if (text == "" || Said.TryGetValue(text, out var said))
            return text == "" ? text : Said[text];
        // Many of them hold numbers that change.
        if (Said.Count > 300)
            Said.Clear();
        return Said[text] = KeyHints.Say(text, NameOf);
    }
}
