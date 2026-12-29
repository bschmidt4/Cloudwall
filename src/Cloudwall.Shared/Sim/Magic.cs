using System.Text.Json.Serialization;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.Sim;

/// <summary>What a staff does, or someone who ate a strange fruit. Saved as a number, so only ever add to the end.</summary>
public enum Spell : byte
{
    None,
    /// <summary>A ball of fire that flies like an arrow, and hurts people, animals and wood.</summary>
    Bolt,
    /// <summary>Throws everyone in front back, and turns arrows aside.</summary>
    Gust,
    /// <summary>A dome that takes the next blows for everyone in it.</summary>
    Ward,
    /// <summary>A jump through the air to where someone looks, as far as nothing is in the way.</summary>
    Blink,
    // From here on only strange fruits, see Gifts.cs.
    /// <summary>Drags everyone in front closer.</summary>
    Pull,
    /// <summary>Throws everyone around over.</summary>
    Quake,
    /// <summary>They can't move, and hardly feel blows.</summary>
    Stone,
    /// <summary>They jump high and fall slowly.</summary>
    Feather,
    /// <summary>They walk on water.</summary>
    Tread,
    /// <summary>A jump far higher than any other.</summary>
    Leap,
    /// <summary>Heals everyone around.</summary>
    Mend,
    /// <summary>Throws what is in hand, see <see cref="Items.OrbKind"/>.</summary>
    Toss,
    /// <summary>Only for showing that an engine pushes someone.</summary>
    Thrust,
    // From here on what else strange fruits teach. Each is described in Deeds.cs.
    Giant, Tiny, Swift, Soar, Skywalk, Spider, Skate, Wolf, Bear, Hare, Fish, Bounce, Dash, Sidestep, Backflip, Airstep, Slam, Zip,
    Vanish, Fury, Keen, Shade, Leech, Swap, Rewind, Recall, Shadow, Decoy, Confuse, Silence, Weaken, Mark, Siphon, Sap, Darken, Bind, Dread, Rally,
    Repel, Shockwave, Uplift, Crush, Drift, Vortex, Fling, Halt, Magnet, Airshot, Ram, Whirl,
    Thunder, Chain, Frost, Freeze, Icefield, Hail, Firering, Firewall, Meteor, Spikes, Mire, Sandstorm, Flood, Tornado, Miasma, Flare, Moonwell,
    /// <summary>What the legendary fruits teach: raising the land, and holding an island in its place.</summary>
    Landrise, Anchor,
    /// <summary>Not a deed: whoever is under a hex is shown as this and the number of the hex.</summary>
    Hexed = 100,
}

/// <summary>What someone else's power does to a person for a while. One at a time.</summary>
public enum Hex : byte
{
    None,
    /// <summary>They walk at half their pace, and can't run.</summary>
    Slowed,
    /// <summary>They can do nothing until the ice breaks.</summary>
    Frozen,
    /// <summary>They can't leave the spot, but fight.</summary>
    Rooted,
    /// <summary>They can neither jump, roll nor run.</summary>
    Heavy,
    /// <summary>They float.</summary>
    Adrift,
    /// <summary>They go the other way than they want to.</summary>
    Confused,
    /// <summary>They can use neither powers nor staffs.</summary>
    Silenced,
    /// <summary>They hardly see anything.</summary>
    Blind,
    /// <summary>Their blows do half.</summary>
    Weak,
    /// <summary>Everyone sees them through walls.</summary>
    Marked,
    /// <summary>Their feet find no hold.</summary>
    Slippery,
}

/// <param name="Cost">How much stamina it takes, in percent of what everyone has.</param>
/// <param name="Rest">Seconds until any staff can be used again.</param>
/// <param name="Strength">The damage of a bolt, how fast a gust throws people in meters a second, or how much damage a ward takes.</param>
/// <param name="Reach">How far a gust or a jump goes, or how large a ward is, in meters.</param>
/// <param name="Speed">How fast a bolt flies, in meters a second.</param>
/// <param name="Seconds">How long a ward stays.</param>
/// <param name="Burns">What a bolt does to something built of wood.</param>
/// <param name="Far">From how far away it can be done, or how far something runs. This and the rest only matter to strange fruits.</param>
/// <param name="Hurts">What it does to whoever it hits, each time.</param>
/// <param name="Holds">For how many seconds a hex stays on them.</param>
/// <param name="Warns">How many seconds before it happens everyone can see that it will.</param>
public sealed record SpellKind(
    [property: JsonRequired] Spell Does, [property: JsonRequired] int Cost, [property: JsonRequired] float Rest,
    float Strength = 0f, float Reach = 0f, float Speed = 0f, float Seconds = 0f, float Burns = 0f, float Far = 0f, float Hurts = 0f, float Holds = 0f, float Warns = 0f, float Hours = 0f)
{
    [JsonIgnore]
    public byte RestTicks => (byte)MathF.Round(Rest * SimConfig.TickRate);
    /// <summary>What throws the bolt, as if it were a bow that is always drawn.</summary>
    [JsonIgnore]
    public BowKind? Bolt { get; } = Does == Spell.Bolt ? new BowKind(0, Speed, 0.5f) : null;
    [JsonIgnore]
    public bool Fine => Cost is >= 1 and <= 100 && Rest is >= 0.2f and <= 8f && Does switch
    {
        Spell.Bolt => Strength is >= 1f and <= 100f && Speed is >= 10f and <= 200f && Burns is >= 0f and <= 1000f && Reach == 0f && Seconds == 0f,
        Spell.Gust => Strength is >= 1f and <= 30f && Reach is >= 1f and <= 20f && Speed == 0f && Seconds == 0f && Burns == 0f,
        Spell.Ward => Strength is >= 1f and <= 10_000f && Reach is >= 1f and <= 10f && Seconds is >= 1f and <= 120f && Speed == 0f && Burns == 0f,
        // Hits are checked against where people were, and nobody may get further than that allows.
        Spell.Blink => Reach is >= 1f and <= 10f && Strength == 0f && Speed == 0f && Seconds == 0f && Burns == 0f,
        _ => false,
    };

    /// <summary>What half of a gust's cone is, seen from its middle.</summary>
    public const float GustCos = 0.77f;
    /// <summary>How far up and down someone can jump through the air: 30 degrees up and 45 down.</summary>
    public const float BlinkUp = MathF.PI / 6f, BlinkDown = -MathF.PI / 4f;
}
