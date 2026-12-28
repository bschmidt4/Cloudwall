using System.Collections.Frozen;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>What a power is about. The later it comes here, the rarer it is, and the stronger. Of each legendary one there is only one in the whole world, it changes that for good, and it rests for hours.</summary>
public enum Nature : byte { Body, Mind, Force, Element, Legend }

/// <summary>Where a deed happens.</summary>
public enum DeedShape : byte
{
    /// <summary>It changes whoever does it for a while.</summary>
    Self,
    /// <summary>It moves whoever does it.</summary>
    Move,
    /// <summary>Something that no other deed is like. See GameServer.Deeds.cs.</summary>
    Trick,
    /// <summary>Everyone around, at once.</summary>
    Around,
    /// <summary>Everyone in front, at once.</summary>
    Cone,
    /// <summary>The one they look at.</summary>
    One,
    /// <summary>A strip along the ground in front of them.</summary>
    Line,
    /// <summary>A place where they look, at once.</summary>
    Aimed,
    /// <summary>A place where they stand, for a while.</summary>
    Field,
    /// <summary>A place where they look, for a while.</summary>
    Far,
    /// <summary>All around them for a while, wherever they go.</summary>
    Cloak,
    /// <summary>It runs along the ground ahead.</summary>
    Runner,
}

/// <summary>What sets a power off. Saved as a number, so only ever add to the end.</summary>
public enum Cue : byte
{
    /// <summary>They press its button.</summary>
    Press,
    /// <summary>The same, but several times before it has to rest.</summary>
    Stored,
    /// <summary>Someone's blow is about to land. It misses, a few times before it has to rest.</summary>
    Struck,
    /// <summary>They roll out of the way of a blow.</summary>
    Dodge,
    /// <summary>They strike three times in a row.</summary>
    Third,
    /// <summary>They have less than a quarter of their health left.</summary>
    Low,
    /// <summary>They kill something.</summary>
    Kill,
}

/// <summary>Which way a deed throws people.</summary>
public enum Throws : byte { None, Out, In, Up, Along }

/// <summary>What a deed is like, apart from its numbers. Those are in rules.json.</summary>
/// <param name="Call">A few words for the button.</param>
/// <param name="Tells">What it does, to go after "you can". Numbers in it: {hurts}, {reach}, {far}, {seconds}, {holds}, {strength}.</param>
/// <param name="Low">Whether only those who stand on the ground feel it, so that a jump helps.</param>
/// <param name="Color">What it looks like from afar.</param>
public sealed record Deed(Spell Does, Nature Nature, DeedShape Shape, string Call, string Tells, uint Color, Throws Throws = Throws.None, Hex Hex = Hex.None, bool Low = false)
{
    /// <summary>How often something that stays hurts one person at most.</summary>
    public const int MostHits = 4;
    /// <summary>What lasts acts on people this often, in ticks.</summary>
    public const uint Every = 18;
    /// <summary>How often a power can be used in a row that is stored, or that lets blows miss.</summary>
    public const int Charges = 3;
    /// <summary>How long nothing holds someone again who was just held.</summary>
    public const float FreeSeconds = 6f;

    /// <summary>Whether it stays for a while on whoever does it.</summary>
    public bool Clings => Shape == DeedShape.Self;
    public bool Lasts => Shape is DeedShape.Self or DeedShape.Field or DeedShape.Far or DeedShape.Cloak or DeedShape.Runner;
    /// <summary>Whether they have to look at where it should happen.</summary>
    public bool Aims => Shape is DeedShape.Cone or DeedShape.One or DeedShape.Line or DeedShape.Aimed or DeedShape.Far or DeedShape.Runner;
    /// <summary>Whether it happens at once to others.</summary>
    public bool Bursts => Shape is DeedShape.Around or DeedShape.Cone or DeedShape.One or DeedShape.Line or DeedShape.Aimed;

    /// <summary>Whether it gets people out of the way of a blow.</summary>
    public static bool Evades(Spell deed) => deed is Spell.Blink or Spell.Sidestep or Spell.Backflip or Spell.Shadow or Spell.Decoy or Spell.Vanish or Spell.Shade or Spell.Swap;
    /// <summary>Whether others can hardly see them.</summary>
    public static bool Hides(Spell deed) => deed is Spell.Vanish or Spell.Decoy;
    /// <summary>What can be seen on someone: the shape they are in before what others did to them, and that before anything else. A hex is shown as <see cref="Spell.Hexed"/> and its number.</summary>
    public static Spell Seen(in MoveState s) => Hides(s.Now) || Handless(s.Now) || s.Now is Spell.Giant or Spell.Tiny or Spell.Stone ? s.Now
        : s.HexFor > 0 ? (Spell)((byte)Spell.Hexed + (byte)s.Hex) : s.Now != Spell.None ? s.Now : s.Thrusting || Locomotion.JustKicked(s) ? Spell.Thrust : Spell.None;
    /// <summary>The hex that is shown like that, if it is one.</summary>
    public static Hex HexOf(Spell shown) => shown > Spell.Hexed ? (Hex)(shown - Spell.Hexed) : Hex.None;
    /// <summary>How large someone is, as a part of what they usually are.</summary>
    public static float Size(Spell shown) => shown switch { Spell.Giant => 1.5f, Spell.Tiny => 0.5f, _ => 1f };

    /// <summary>Which animal they are, if they are one.</summary>
    public static CreatureKind? Beast(Spell deed) => deed switch { Spell.Wolf => CreatureKind.Wolf, Spell.Bear => CreatureKind.Bear, Spell.Hare => CreatureKind.Rabbit, _ => null };
    /// <summary>Whether their hands are free to fight with.</summary>
    public static bool Handless(Spell deed) => Beast(deed) != null || deed is Spell.Shade or Spell.Soar;
    /// <summary>How fast someone may come down unharmed who moves like that.</summary>
    public static float Softens(Spell deed) => deed switch { Spell.Soar or Spell.Skywalk or Spell.Airstep or Spell.Zip or Spell.Hare => 15f, Spell.Slam or Spell.Bounce => 60f, _ => 0f };
    /// <summary>What a pressed button does in the water or on a wall, where most do nothing.</summary>
    public static bool Anywhere(Spell deed, bool swims) => swims ? deed is Spell.Fish or Spell.Blink or Spell.Vanish : deed is Spell.Spider or Spell.Blink or Spell.Vanish;

    public static readonly FrozenDictionary<Spell, Deed> All = new Deed[]
    {
        // Those that there were first
        new(Spell.Bolt, Nature.Element, DeedShape.Trick, "throw fire", "", 0xFF8A30), new(Spell.Gust, Nature.Force, DeedShape.Trick, "push everyone back", "", 0xE8F4FF),
        new(Spell.Ward, Nature.Mind, DeedShape.Trick, "raise a dome", "", 0x74BFFF), new(Spell.Blink, Nature.Body, DeedShape.Move, "jump through the air", "", 0x98BFFF),
        new(Spell.Pull, Nature.Force, DeedShape.Trick, "pull everyone closer", "", 0xE8F4FF), new(Spell.Quake, Nature.Force, DeedShape.Trick, "stamp", "", 0xC8B8A0),
        new(Spell.Stone, Nature.Body, DeedShape.Self, "turn to stone", "", 0xA0A0A8), new(Spell.Feather, Nature.Body, DeedShape.Self, "become light", "", 0xFFFFFF),
        new(Spell.Tread, Nature.Body, DeedShape.Self, "walk on water", "", 0x59CCFF), new(Spell.Leap, Nature.Body, DeedShape.Move, "leap", "", 0xFFFFFF),
        new(Spell.Mend, Nature.Mind, DeedShape.Trick, "heal", "", 0x8CFF99),

        // Body
        new(Spell.Giant, Nature.Body, DeedShape.Self, "grow huge", "grow half again as tall for {seconds} seconds. Your blows do 35% more, others do a third less to you, and you are slower", 0xFFC46B),
        new(Spell.Tiny, Nature.Body, DeedShape.Self, "shrink", "shrink to half your size for {seconds} seconds. You are quicker and hard to hit, but your blows do half", 0xB6FF6B),
        new(Spell.Swift, Nature.Body, DeedShape.Self, "run like the wind", "run half again as fast for {seconds} seconds", 0xFFF27A),
        new(Spell.Soar, Nature.Body, DeedShape.Self, "fly", "fly where you look for {seconds} seconds, with empty hands", 0xBFE8FF),
        new(Spell.Skywalk, Nature.Body, DeedShape.Self, "walk on air", "walk on air as if it was a floor for {seconds} seconds. A jump takes you a step higher", 0xE6F2FF),
        new(Spell.Spider, Nature.Body, DeedShape.Self, "climb like a spider", "climb twice as fast for {seconds} seconds, without getting tired", 0x9C7BFF),
        new(Spell.Skate, Nature.Body, DeedShape.Self, "skate", "skate over any ground for {seconds} seconds, very fast, but hard to steer", 0xA8F0FF),
        new(Spell.Wolf, Nature.Body, DeedShape.Self, "become a wolf", "be a wolf for {seconds} seconds, which runs fast and bites", 0x9AA0AA),
        new(Spell.Bear, Nature.Body, DeedShape.Self, "become a bear", "be a bear for {seconds} seconds, which strikes hard and feels less of blows, but is slow", 0x8A5A38),
        new(Spell.Hare, Nature.Body, DeedShape.Self, "become a hare", "be a hare for {seconds} seconds, tiny and fast, which jumps very high but can't fight", 0xD8B48A),
        new(Spell.Fish, Nature.Body, DeedShape.Self, "swim like a fish", "swim three times as fast for {seconds} seconds, without getting tired", 0x4FA8FF),
        new(Spell.Bounce, Nature.Body, DeedShape.Self, "become rubber", "be of rubber for {seconds} seconds. Falls throw you back up instead of hurting you, and blows do a quarter less", 0xFF7AC0),
        new(Spell.Dash, Nature.Body, DeedShape.Move, "dash", "dash {reach} meters ahead, also in the air", 0xFFF27A),
        new(Spell.Sidestep, Nature.Body, DeedShape.Move, "slip aside", "slip {reach} meters to the side in an instant", 0x98BFFF),
        new(Spell.Backflip, Nature.Body, DeedShape.Move, "flip back", "flip backwards, far out of reach", 0xFFFFFF),
        new(Spell.Airstep, Nature.Body, DeedShape.Move, "jump off the air", "jump once more in the middle of the air", 0xE6F2FF),
        new(Spell.Slam, Nature.Body, DeedShape.Move, "plunge down", "plunge down from the air, which hurts nobody but those below: {hurts} to everyone within {reach} meters, who are thrown back", 0xC8B8A0, Throws.Out, Low: true),
        new(Spell.Zip, Nature.Body, DeedShape.Move, "fling out an arm", "stretch an arm up to {far} meters and pull yourself to where you look", 0xFFB08A),

        // Mind and tricks
        new(Spell.Vanish, Nature.Mind, DeedShape.Self, "vanish", "be almost unseen for {seconds} seconds, until you strike or are hurt", 0xC8D8E8),
        new(Spell.Fury, Nature.Mind, DeedShape.Self, "rage", "rage for {seconds} seconds. Your blows do 30% more, but others hurt you 15% more", 0xFF4A3A),
        new(Spell.Keen, Nature.Mind, DeedShape.Self, "see through walls", "see everyone within {reach} meters through walls for {seconds} seconds", 0xFFE05A),
        new(Spell.Shade, Nature.Mind, DeedShape.Self, "become a shade", "be a shade for {seconds} seconds. Nothing hurts or holds you, but you can't fight either", 0x5A4A80),
        new(Spell.Leech, Nature.Mind, DeedShape.Self, "drink from wounds", "get {strength} health from each blow you land for {seconds} seconds", 0xC03050),
        new(Spell.Swap, Nature.Mind, DeedShape.Trick, "trade places", "trade places with whoever you look at, up to {far} meters away", 0xFFE05A),
        new(Spell.Rewind, Nature.Mind, DeedShape.Trick, "turn back time", "go back to where you were {seconds} seconds ago, with the health you had, but at most {strength} more", 0xFFD88A),
        new(Spell.Recall, Nature.Mind, DeedShape.Trick, "leave a mark, then return", "leave a mark where you stand, and jump back to it with the next use, from up to {far} meters away", 0xFFD88A),
        new(Spell.Shadow, Nature.Mind, DeedShape.Trick, "step out of a shadow", "step out behind the back of whoever you look at, up to {far} meters away", 0x5A4A80),
        new(Spell.Decoy, Nature.Mind, DeedShape.Self, "leave a decoy", "leave a likeness of yourself behind while you are almost unseen for {seconds} seconds", 0xC8D8E8),
        new(Spell.Confuse, Nature.Mind, DeedShape.Cone, "confuse", "confuse everyone in front of you up to {reach} meters away, so that they walk the wrong way for {holds} seconds", 0xFF8AF0, Hex: Hex.Confused),
        new(Spell.Silence, Nature.Mind, DeedShape.Around, "silence", "silence everyone within {reach} meters. They can use neither powers nor staffs for {holds} seconds", 0x8080C0, Hex: Hex.Silenced),
        new(Spell.Weaken, Nature.Mind, DeedShape.One, "weaken", "weaken whoever you look at up to {far} meters away. Their blows do half for {holds} seconds", 0xA0C060, Hex: Hex.Weak),
        new(Spell.Mark, Nature.Mind, DeedShape.Around, "mark", "mark everyone within {reach} meters. All see them through walls for {holds} seconds", 0xFFE05A, Hex: Hex.Marked),
        new(Spell.Siphon, Nature.Mind, DeedShape.One, "steal health", "steal {hurts} health from whoever you look at up to {far} meters away", 0xC03050),
        new(Spell.Sap, Nature.Mind, DeedShape.One, "steal breath", "steal half of the breath of whoever you look at up to {far} meters away", 0xB0E0D0),
        new(Spell.Darken, Nature.Mind, DeedShape.One, "darken", "darken the eyes of whoever you look at up to {far} meters away, for {holds} seconds", 0x302048, Hex: Hex.Blind),
        new(Spell.Bind, Nature.Mind, DeedShape.One, "bind", "bind the feet of whoever you look at up to {far} meters away to the ground, for {holds} seconds. They can still fight", 0x70B050, Hex: Hex.Rooted),
        new(Spell.Dread, Nature.Mind, DeedShape.Around, "frighten", "frighten everyone within {reach} meters. Animals run, and the knees of people shake for {holds} seconds", 0x5A3050, Hex: Hex.Slowed),
        new(Spell.Rally, Nature.Mind, DeedShape.Trick, "rally", "give all their breath back to everyone within {reach} meters, who then run faster for {seconds} seconds", 0xFFC040),

        // Force
        new(Spell.Repel, Nature.Force, DeedShape.Cloak, "repel", "throw back whoever comes within {reach} meters of you, for {seconds} seconds, and arrows too", 0xA8D8FF, Throws.Out),
        new(Spell.Shockwave, Nature.Force, DeedShape.Runner, "send a shockwave", "send a wave through the ground that runs {far} meters ahead, throws people up and does {hurts}. A jump gets over it", 0xD0C0A0, Throws.Up, Low: true),
        new(Spell.Uplift, Nature.Force, DeedShape.Aimed, "throw up", "throw everyone high into the air within {reach} meters of where you look, up to {far} meters away", 0xD8F0FF, Throws.Up),
        new(Spell.Crush, Nature.Force, DeedShape.Far, "make heavy", "make everything heavy within {reach} meters of where you look, for {seconds} seconds. Nobody there can jump, roll or run", 0x7060A0, Hex: Hex.Heavy),
        new(Spell.Drift, Nature.Force, DeedShape.Aimed, "take away weight", "take away the weight of everyone within {reach} meters of where you look, so that they float for {holds} seconds", 0xD0B8FF, Hex: Hex.Adrift),
        new(Spell.Vortex, Nature.Force, DeedShape.Far, "open a vortex", "open a vortex where you look, which drags everyone within {reach} meters into its middle for {seconds} seconds", 0x6030A0, Throws.In),
        new(Spell.Fling, Nature.Force, DeedShape.One, "fling", "grab whoever you look at up to {far} meters away and fling them over yourself, which does {hurts}", 0xD8F0FF, Throws.In),
        new(Spell.Halt, Nature.Force, DeedShape.Field, "stop everything that flies", "stop everything that flies within {reach} meters of here, for {seconds} seconds. It drops to the ground", 0xB0C8E0),
        new(Spell.Magnet, Nature.Force, DeedShape.Trick, "draw things in", "draw everything that lies around within {reach} meters to your feet", 0xE05050),
        new(Spell.Airshot, Nature.Force, DeedShape.One, "punch the air", "punch the air so hard that whoever you look at is hit up to {far} meters away, for {hurts}", 0xE8F4FF, Throws.Along),
        new(Spell.Ram, Nature.Force, DeedShape.Move, "ram", "rush {reach} meters ahead and throw over whoever is in the way, for {hurts}", 0xFFB060, Throws.Along),
        new(Spell.Whirl, Nature.Force, DeedShape.Cloak, "whirl", "whirl for {seconds} seconds. Everyone within {reach} meters is dragged in, again and again, and hurt for {hurts}", 0xE8F4FF, Throws.In),

        // Elements
        new(Spell.Thunder, Nature.Element, DeedShape.Aimed, "call lightning", "call down lightning where you look, up to {far} meters away. It does {hurts} within {reach} meters, a moment after its mark appears", 0xA6D1FF),
        new(Spell.Chain, Nature.Element, DeedShape.Cone, "throw sparks", "throw lightning that jumps to everyone in front of you up to {reach} meters away, does {hurts} and makes them stumble", 0xA6D1FF),
        new(Spell.Frost, Nature.Element, DeedShape.Cone, "breathe frost", "breathe frost on everyone in front of you up to {reach} meters away. It does {hurts} and slows them for {holds} seconds", 0xB8F0FF, Hex: Hex.Slowed),
        new(Spell.Freeze, Nature.Element, DeedShape.One, "freeze", "freeze whoever you look at up to {far} meters away for {holds} seconds. The next blow breaks the ice", 0x90E0FF, Hex: Hex.Frozen),
        new(Spell.Icefield, Nature.Element, DeedShape.Far, "make ice", "cover the ground with ice within {reach} meters of where you look, for {seconds} seconds. All others slip on it", 0xC8F4FF, Hex: Hex.Slippery, Low: true),
        new(Spell.Hail, Nature.Element, DeedShape.Far, "let it hail", "let it hail within {reach} meters of where you look, for {seconds} seconds. Each hit does {hurts}", 0xD8ECFF),
        new(Spell.Firering, Nature.Element, DeedShape.Field, "raise a ring of fire", "raise a ring of fire {reach} meters around you for {seconds} seconds. Whoever goes through is burned for {hurts}", 0xFF8A30),
        new(Spell.Firewall, Nature.Element, DeedShape.Far, "raise a wall of fire", "raise a wall of fire where you look, for {seconds} seconds. Whoever goes through is burned for {hurts}", 0xFF8A30),
        new(Spell.Meteor, Nature.Element, DeedShape.Aimed, "call down a rock", "call down a glowing rock where you look, up to {far} meters away. It does {hurts} within {reach} meters, two seconds after its mark appears", 0xFF6020, Throws.Out),
        new(Spell.Spikes, Nature.Element, DeedShape.Line, "raise spikes", "let spikes of stone shoot out of the ground up to {far} meters ahead. They do {hurts} and throw people up", 0xB0A898, Throws.Up, Low: true),
        new(Spell.Mire, Nature.Element, DeedShape.Far, "make mud", "turn the ground into deep mud within {reach} meters of where you look, for {seconds} seconds. All others are stuck in it", 0x6A4A2A, Hex: Hex.Slowed, Low: true),
        new(Spell.Sandstorm, Nature.Element, DeedShape.Cloak, "raise a sandstorm", "be in the middle of a sandstorm for {seconds} seconds. Nobody else within {reach} meters can see", 0xE0C080, Hex: Hex.Blind),
        new(Spell.Flood, Nature.Element, DeedShape.Runner, "send a wave", "send a wave of water {far} meters ahead, which carries people off, does {hurts} and puts out fires", 0x4FA8FF, Throws.Along),
        new(Spell.Tornado, Nature.Element, DeedShape.Runner, "send a tornado", "send a tornado {far} meters ahead, which throws people high up and does {hurts}", 0xD0D8E0, Throws.Up),
        new(Spell.Miasma, Nature.Element, DeedShape.Far, "raise poison", "let poison rise within {reach} meters of where you look, for {seconds} seconds", 0x90D040),
        new(Spell.Flare, Nature.Element, DeedShape.Around, "blaze like the sun", "blaze up like the sun. Everyone within {reach} meters who looks at you is blinded for {holds} seconds", 0xFFF8C0, Hex: Hex.Blind),
        new(Spell.Landrise, Nature.Legend, DeedShape.Trick, "raise the land", "make the land rise where you look for as long as you hold the button, for up to {seconds} seconds and from up to {far} meters away. Hold still for a hill, sweep along for a wall, or begin in a gap and sweep across it for a bridge. It stays for good", 0xC89B5A),
        new(Spell.Anchor, Nature.Legend, DeedShape.Trick, "hold the island", "hold the sky island that you stand on, or look at from up to {far} meters away, in its place for an hour, however fast it drifts", 0x7AD8C8),
        new(Spell.Moonwell, Nature.Element, DeedShape.Field, "call the moonlight", "call down moonlight for {seconds} seconds, which gives {strength} health again and again to everyone within {reach} meters", 0xC0D8FF),
    }.ToFrozenDictionary(d => d.Does);

    public static bool Legendary(Spell deed) => Of(deed) is { Nature: Nature.Legend };
    public static Deed? Of(Spell deed) => All.GetValueOrDefault(deed);
}

/// <summary>Something that a power does at a place, as everyone near is told.</summary>
/// <param name="By">Who does it. What goes along with them is wherever they are.</param>
/// <param name="Frame">The island it is on, and <paramref name="At"/> where on that.</param>
/// <param name="Warns">How many seconds until it happens, and <paramref name="Lasts"/> how many it then stays.</param>
/// <param name="Stood">Whether it has been there for a while.</param>
public readonly record struct DeedInfo(uint Id, Deed Deed, uint By, ushort Frame, System.Numerics.Vector3 At, float Yaw, float Reach, float Far, float Warns, float Lasts, bool Stood);
