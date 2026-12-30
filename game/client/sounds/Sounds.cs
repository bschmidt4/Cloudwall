using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Everything that can be heard, by the name of its files in assets/sounds. Most have several recordings, of which another one is heard each time.
/// What plays them are the <see cref="Speakers"/>. Without those, as on a server, nothing happens.
/// </summary>
public static class Sounds
{
    /// <summary>
    /// What is heard in the world goes through the first of these, which echoes in caves, and what is behind walls through the second before that.
    /// All sounds together, with those of windows, go through the third.
    /// </summary>
    public const string World = "World sounds", Muffled = "Muffled world sounds", All = "Sounds", Music = "Music";

    /// <param name="Size">Up to how many meters away it is as loud as it was recorded. From there on it gets quieter.</param>
    /// <param name="Heard">How far away it can be heard at all.</param>
    /// <param name="Db">How much louder than recorded.</param>
    /// <param name="Spread">How much higher or lower it may sound each time.</param>
    /// <param name="Rest">For how many seconds the same doesn't start again close by.</param>
    internal readonly record struct Way(float Size, float Heard, float Db = 0f, float Spread = 0.06f, float Rest = 0.03f);

    /// <summary>Whatever is not here itself is like the longest of these that its name begins with.</summary>
    private static readonly Dictionary<string, Way> Ways = new()
    {
        [""] = new(5f, 40f),
        ["step-"] = new(3.2f, 26f, -4f, 0.08f), ["step-grass"] = new(3.2f, 22f, -6f, 0.08f), ["step-leaves"] = new(3.2f, 24f, -6f, 0.08f), ["swim"] = new(4f, 30f, -2f), ["splash"] = new(6f, 60f),
        ["climb"] = new(3f, 20f, -5f), ["land"] = new(4f, 30f, -2f), ["roll"] = new(4f, 25f), ["slide"] = new(5f, 45f, -4f, 0f), ["slide-swish"] = new(5f, 45f, -6f, 0f), ["hoof"] = new(5f, 45f, -2f, 0.08f), ["wings"] = new(8f, 70f, -2f), ["glider-opens"] = new(7f, 50f),
        ["chop"] = new(7f, 90f), ["mine"] = new(7f, 90f), ["tree-cracks"] = new(9f, 110f), ["tree-falls"] = new(14f, 160f), ["rock-breaks"] = new(8f, 90f), ["boulder-breaks"] = new(12f, 140f),
        ["dig"] = new(5f, 45f, 0f, 0.06f, 0.25f), ["take"] = new(4f, 18f, -3f), ["pluck"] = new(4f, 18f), ["put-down"] = new(4f, 25f), ["hammer"] = new(6f, 60f), ["anvil"] = new(7f, 80f), ["craft"] = new(4f, 30f),
        ["build"] = new(7f, 70f), ["take-down"] = new(6f, 60f), ["piece-hit"] = new(9f, 110f), ["piece-breaks"] = new(13f, 160f), ["tool-breaks"] = new(5f, 30f),
        ["door-"] = new(5f, 45f), ["chest-"] = new(5f, 30f), ["chest-tune"] = new(9f, 60f, 2f, 0f, 1f), ["lock"] = new(5f, 30f), ["puzzle-"] = new(9f, 70f, 0f, 0.02f), ["page"] = new(4f, 15f, 0f, 0.04f),
        ["swing"] = new(4f, 28f, -1f), ["hit"] = new(6f, 50f), ["block"] = new(7f, 60f), ["parry"] = new(8f, 70f), ["draw-weapon"] = new(3f, 15f, -4f), ["bow-draw"] = new(4f, 25f),
        ["bow-shot"] = new(6f, 60f), ["arrow-hit"] = new(5f, 45f),
        ["spell-"] = new(10f, 70f), ["spell-fire"] = new(12f, 90f), ["spell-wind"] = new(14f, 90f, 0f, 0.08f), ["spell-pull"] = new(14f, 90f), ["spell-quake"] = new(18f, 120f, 2f), ["spell-light"] = new(8f, 45f),
        ["ward-"] = new(10f, 80f, -2f), ["ward-hit"] = new(8f, 60f, -4f, 0.1f, 0.08f), ["charm-wakes"] = new(4f, 20f, -4f), ["ball-"] = new(6f, 55f, 0f, 0.08f),
        ["flute"] = new(7f, 90f, 1f, 0f, 0f),
        ["engine-"] = new(8f, 90f, 0f, 0f), ["engine-kick"] = new(10f, 90f, 0f, 0.06f),
        ["cannon"] = new(60f, 700f, 4f, 0.05f, 0f), ["cannon-hits-"] = new(40f, 450f, 3f, 0.05f, 0f), ["cannon-splash"] = new(25f, 250f, 2f), ["gun"] = new(35f, 350f, 3f), ["blast"] = new(60f, 700f, 5f),
        ["ship-breaks"] = new(40f, 400f, 4f), ["ships-meet"] = new(30f, 260f, 2f, 0.05f, 1f), ["balloon-pops"] = new(40f, 350f, 3f), ["thunder"] = new(120f, 1500f, 4f, 0.08f, 0f), ["thunder-far"] = new(300f, 3000f, 2f, 0.1f, 0f),
        ["ship-creaks"] = new(8f, 60f, -5f, 0.12f), ["ship-groans"] = new(9f, 70f, -4f, 0.1f), ["sail-flaps"] = new(10f, 90f, -3f, 0.1f),
        ["man-"] = new(5f, 45f, -2f, 0.03f), ["woman-"] = new(5f, 45f, -2f, 0.03f), ["man-falls"] = new(8f, 120f, 0f, 0.02f, 3f), ["woman-falls"] = new(8f, 120f, 0f, 0.02f, 3f),
        ["man-breath"] = new(3f, 12f, -6f, 0f), ["woman-breath"] = new(3f, 12f, -6f, 0f),
        ["rough-"] = new(8f, 80f, 0f, 0.05f, 0.2f), ["chief-"] = new(11f, 110f, 2f, 0.03f, 0.2f),
        ["boar-"] = new(8f, 80f), ["wolf-"] = new(8f, 80f), ["wolf-howls"] = new(60f, 500f, -3f, 0.08f, 6f), ["bear-"] = new(10f, 110f, 2f), ["cat-"] = new(8f, 80f), ["bug-"] = new(7f, 60f), ["toad-"] = new(7f, 60f),
        ["lizard-"] = new(8f, 80f), ["horse-"] = new(7f, 80f, -3f, 0.06f, 2f), ["mule-calls"] = new(7f, 80f, -4f, 0.05f, 4f), ["fowl-calls"] = new(5f, 45f, -5f, 0.1f, 1f), ["small-hurt"] = new(5f, 35f),
        ["flyer-calls"] = new(25f, 250f, 0f, 0.05f, 1f), ["gulls"] = new(40f, 350f, -4f, 0.1f, 2f), ["bat-calls"] = new(10f, 60f, -6f, 0.1f, 1f), ["frog-calls"] = new(9f, 70f, -5f, 0.1f, 0.5f), ["crow-calls"] = new(30f, 250f, -5f, 0.08f, 2f),
        ["fire"] = new(3.5f, 28f, 0f, 0f), ["boiling"] = new(2.5f, 14f, -2f, 0f), ["frying"] = new(2.5f, 14f, -2f, 0f), ["stream"] = new(6f, 45f, -2f, 0f), ["lava"] = new(6f, 45f, 0f, 0f), ["falls"] = new(18f, 170f, 0f, 0f),
        ["fire-"] = new(5f, 30f), ["pot-drop"] = new(4f, 25f), ["pan-drop"] = new(4f, 25f), ["fish-bites"] = new(6f, 30f, 2f), ["coins"] = new(4f, 20f),
        ["around-"] = new(1f, 1f, -2f, 0f), ["ui-"] = new(1f, 1f, -4f, 0f), ["ui-over"] = new(1f, 1f, -10f, 0f),
    };

    /// <summary>The recordings of a name, and which was heard last.</summary>
    internal sealed class Sound(string name, AudioStream[] takes, Way way)
    {
        public readonly string Name = name;
        public readonly AudioStream[] Takes = takes;
        public readonly Way Way = way;
        private int _last = -1;

        public AudioStream Next()
        {
            int next = Takes.Length == 1 ? 0 : (int)(GD.Randi() % (Takes.Length - 1));
            if (Takes.Length > 1 && next >= _last && _last >= 0)
                next++;
            return Takes[_last = next];
        }
    }

    private static readonly Dictionary<string, Sound?> Known = [];

    internal static Sound? Of(string name)
    {
        if (Known.TryGetValue(name, out var known))
            return known;
        List<AudioStream> takes = [];
        if (Load(name) is { } only)
            takes.Add(only);
        else
            for (int i = 1; Load($"{name}-{i}") is { } take; i++)
                takes.Add(take);
        if (takes.Count == 0)
            GD.PushWarning($"There is no sound called {name}");
        return Known[name] = takes.Count == 0 ? null : new Sound(name, [.. takes], WayOf(name));
    }

    /// <summary>Lets go of all of them at the end, or the engine complains.</summary>
    internal static void Forget() => Known.Clear();

    private static AudioStream? Load(string file)
    {
        foreach (string end in (ReadOnlySpan<string>)["wav", "ogg"])
            if ($"res://assets/sounds/{file}.{end}" is var path && ResourceLoader.Exists(path))
                return GD.Load<AudioStream>(path);
        return null;
    }

    private static Way WayOf(string name)
    {
        for (int i = name.Length; i > 0; i--)
            if (Ways.TryGetValue(name[..i], out var way))
                return way;
        return Ways[""];
    }

    /// <summary>Every name that anything can ask for, for the check that there is a recording of each.</summary>
    internal static IEnumerable<string> Named => Ways.Keys;

    /// <summary>What is between two places, for how much of a sound gets through. Set while there is a world.</summary>
    public static Func<Vector3, Vector3, bool>? Blocked { get; set; }

    /// <summary>Whether the player has been where they are for a moment. Before that, whatever appears was there all along.</summary>
    public static bool Settled { get; set; }

    /// <summary>What kind of ground there is at a place, as the sounds of steps are called. Set while there is a world.</summary>
    public static Func<Vector3, string>? Underfoot { get; set; }

    /// <summary>Lets something be heard at a place in the world.</summary>
    /// <param name="louder">In decibels.</param>
    public static void At(string name, Vector3 at, float louder = 0f, float pitch = 1f)
    {
        BirdField.Bang(name, at);
        if (Speakers.Now is { } speakers && Of(name) is { } sound)
            speakers.Play(sound, at, louder, pitch);
    }

    /// <summary>The same for a sound that is not from a file.</summary>
    public static void Made(AudioStream sound, Vector3 at, float size, float heard) => Speakers.Now?.Play(new Sound("", [sound], new Way(size, heard, 4f, 0.03f, 0f)), at, 0f, 1f);

    /// <summary>Lets something be heard that is nowhere in the world, such as in a window.</summary>
    public static void Flat(string name, float louder = 0f, float pitch = 1f)
    {
        if (Speakers.Now is { } speakers && Of(name) is { } sound)
            speakers.Flat(sound, louder, pitch);
    }

    /// <summary>Goes on for as long as this is called again at least every half second. Then it fades.</summary>
    /// <param name="key">Whatever it belongs to.</param>
    /// <param name="at">Where, or null for all around.</param>
    /// <param name="share">How much of it, from 0 to 1.</param>
    public static void Keep(object key, string name, Vector3? at, float share, float pitch = 1f)
    {
        if (Speakers.Now is { } speakers && Of(name) is { } sound)
            speakers.Keep(key, sound, at, share, pitch);
    }

    /// <summary>How much it echoes, from 0 to 1.</summary>
    public static void Echo(float much)
    {
        int bus = AudioServer.GetBusIndex(World);
        if (bus < 0 || AudioServer.GetBusEffect(bus, 0) is not AudioEffectReverb echo)
            return;
        bool on = much > 0.01f;
        if (AudioServer.IsBusEffectEnabled(bus, 0) != on)
            AudioServer.SetBusEffectEnabled(bus, 0, on);
        if (on)
            echo.Wet = 0.28f * much;
    }

    /// <summary>Makes everything in the world sound dull, as it does under water, or no more.</summary>
    public static void Sink(bool under)
    {
        if (AudioServer.GetBusIndex(World) is >= 0 and var bus && AudioServer.GetBusEffectCount(bus) > 1)
            AudioServer.SetBusEffectEnabled(bus, 1, under);
    }

    public static void MakeBuses()
    {
        if (AudioServer.GetBusIndex(All) >= 0)
            return;
        void Add(string name, string to)
        {
            int bus = AudioServer.BusCount;
            AudioServer.AddBus(bus);
            AudioServer.SetBusName(bus, name);
            AudioServer.SetBusSend(bus, to);
        }
        Add(Music, "Master");
        Add(All, "Master");
        Add(World, All);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(World), new AudioEffectReverb { RoomSize = 0.72f, Damping = 0.45f, Spread = 0.9f, Dry = 1f, Wet = 0f, PredelayMsec = 45f, PredelayFeedback = 0.25f });
        AudioServer.SetBusEffectEnabled(AudioServer.GetBusIndex(World), 0, false);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(World), new AudioEffectLowPassFilter { CutoffHz = 520f, Resonance = 0.5f });
        AudioServer.SetBusEffectEnabled(AudioServer.GetBusIndex(World), 1, false);
        Add(Muffled, World);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(Muffled), new AudioEffectLowPassFilter { CutoffHz = 850f, Resonance = 0.4f });
        // Many cannons at once would be too much for any speaker.
        AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.5f, Release = 0.12f });
    }
}
