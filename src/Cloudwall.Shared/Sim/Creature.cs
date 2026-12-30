using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using System.Text.Json.Serialization;

namespace Cloudwall.Shared.Sim;

public enum CreatureKind : byte { Rabbit, Fowl, Boar, Wolf, Bear, Scorpion, Crawler, Cat, Toad, Lizard, Horse, Trader, Guard, Mule, Bandit, Archer, Chief, Villager, Mimic, Snapper }

/// <summary>What a creature is up to, which everyone near it can see.</summary>
public enum Stance : byte
{
    Free,
    /// <summary>Tells someone to come no closer.</summary>
    Warns,
    /// <summary>A blow comes in a moment. It can be stopped, dodged or walked away from.</summary>
    Readies,
    /// <summary>Strikes, or rushes at someone.</summary>
    Strikes,
    /// <summary>Has struck, and can't do anything for a moment.</summary>
    Rests,
    /// <summary>Lost its balance, for longer than that.</summary>
    Stunned,
    /// <summary>Holds up its claws, so that hardly anything gets through from in front.</summary>
    Guards,
    /// <summary>Waits on the ceiling of a cave.</summary>
    Hangs,
    /// <summary>Falls from there onto someone.</summary>
    Drops,
    /// <summary>Lies low and waits for someone to come by.</summary>
    Lurks,
    /// <summary>Sits on the ground, such as at a fire.</summary>
    Sits,
    /// <summary>Dances, on the spot or on its way.</summary>
    Dances,
    /// <summary>Works on something in front of it.</summary>
    Works,
    Kneels,
    Sleeps,
    /// <summary>Doesn't move a finger, even while it moves.</summary>
    Stone,
    /// <summary>Sits, and holds out a hand for something.</summary>
    Reaches,
    /// <summary>Stands, and holds out both: something to sell in the left hand, and the right one empty.</summary>
    Shows,
    /// <summary>What people also say to each other without words. See <see cref="Gesture"/>.</summary>
    Waves, Bows, Points, Claps, Cheers,
}

/// <summary>
/// One straight stretch of a creature's way, or a place where it stands. The server only tells when a new one begins, and
/// everyone works out the rest. That costs far less than sending where each creature is all the time.
/// </summary>
/// <param name="Start">The tick at which it begins.</param>
/// <param name="Speed">In meters per second.</param>
/// <param name="Facing">The way it looks, like that of a player.</param>
/// <param name="Strike">How people strike, while they get ready to and do it.</param>
/// <param name="Height">For one on a ship: how high the deck is where it begins, as there may be several. Otherwise NaN.</param>
public readonly record struct Leg(uint Start, Vector2 From, Vector2 To, float Speed, float Facing, Stance Stance = Stance.Free, float Height = float.NaN, Strike Strike = Strike.Slash)
{
    private const float Step = 100f, SpeedStep = 10f, HeightStep = 8f;
    /// <summary>Marks one that also says how high it begins.</summary>
    private const byte Aloft = 0x80;
    /// <summary>The two bits below that say which strike it is.</summary>
    private const int StrikeAt = 5;
    /// <summary>How long a crawler falls, and from how high above the floor.</summary>
    public const int DropTicks = 18;
    public const float Ceiling = 1.9f;

    /// <summary>One that ends where rounding for the network puts it, so that everyone has exactly the same.</summary>
    public static Leg Between(uint start, Vector2 from, Vector2 to, float speed, Stance stance = Stance.Free)
    {
        to = from + new Vector2(MathF.Round((to.X - from.X) * Step), MathF.Round((to.Y - from.Y) * Step)) / Step;
        return new Leg(start, from, to, MathF.Round(speed * SpeedStep) / SpeedStep, FacingTo(from, to), stance);
    }

    public static Leg Standing(uint start, Vector2 at, float facing, Stance stance = Stance.Free) => new(start, at, at, 0f, facing, stance);

    public static float FacingTo(Vector2 from, Vector2 to) => MathF.Atan2(from.X - to.X, from.Y - to.Y);

    /// <summary>The same way, from a deck this high.</summary>
    public Leg OnDeck(float height) => this with { Height = MathF.Round(Math.Clamp(height, 0f, 255f / HeightStep) * HeightStep) / HeightStep };

    /// <summary>How high above the ground it is.</summary>
    public float LiftAt(double tick) => Stance switch
    {
        Stance.Hangs => Ceiling,
        Stance.Drops => Ceiling * (1f - MathF.Pow((float)Math.Clamp((tick - Start) / DropTicks, 0, 1), 2f)),
        _ => 0f,
    };

    /// <summary>How many ticks it takes.</summary>
    public float Ticks => Speed > 0f ? Vector2.Distance(From, To) / Speed * SimConfig.TickRate : 0f;
    public bool Over(double tick) => tick >= Start + (double)Ticks;

    public Vector2 At(double tick) => Ticks is > 0f and var ticks ? Vector2.Lerp(From, To, (float)Math.Clamp((tick - Start) / ticks, 0, 1)) : To;

    public void Write(PacketWriter w)
    {
        w.UInt32(Start);
        w.Single(From.X);
        w.Single(From.Y);
        w.Int16((short)Math.Clamp(MathF.Round((To.X - From.X) * Step), short.MinValue, short.MaxValue));
        w.Int16((short)Math.Clamp(MathF.Round((To.Y - From.Y) * Step), short.MinValue, short.MaxValue));
        w.Byte((byte)Math.Clamp(MathF.Round(Speed * SpeedStep), 0f, 255f));
        w.Byte((byte)(int)MathF.Round(Facing / MathF.Tau * 256f));
        w.Byte((byte)((byte)Stance | (byte)Strike << StrikeAt | (float.IsNaN(Height) ? 0 : Aloft)));
        if (!float.IsNaN(Height))
            w.Byte((byte)MathF.Round(Height * HeightStep));
    }

    public static Leg Read(ref PacketReader r)
    {
        uint start = r.UInt32();
        var from = new Vector2(r.Single(), r.Single());
        var to = from + new Vector2(r.Int16(), r.Int16()) / Step;
        float speed = r.Byte() / SpeedStep, facing = r.Byte() / 256f * MathF.Tau;
        byte stance = r.Byte();
        return new Leg(start, from, to, speed, facing, (Stance)(stance & 0x1F), (stance & Aloft) != 0 ? r.Byte() / HeightStep : float.NaN, (Strike)(stance >> StrikeAt & 3));
    }
}

/// <summary>The latest stretches of a creature's way, because players are always shown a moment in the past.</summary>
public sealed class Trail(Leg first)
{
    private const int Most = 6;
    private readonly List<Leg> _legs = [first];

    public Leg Latest => _legs[^1];

    public void Add(in Leg leg)
    {
        _legs.Add(leg);
        if (_legs.Count > Most)
            _legs.RemoveAt(0);
    }

    public Leg LegAt(double tick)
    {
        for (int i = _legs.Count - 1; i > 0; i--)
            if (_legs[i].Start <= tick)
                return _legs[i];
        return _legs[0];
    }

    public Vector2 At(double tick) => LegAt(tick).At(tick);
}

/// <summary>One kind of creature.</summary>
/// <param name="Health">On the same scale as that of people, who have 100.</param>
/// <param name="Walk">Meters per second, as is <paramref name="Flee"/>.</param>
/// <param name="Flee">How fast it runs away, or after someone.</param>
/// <param name="Alarm">How close people can come before it runs or, for one that attacks, before it warns them.</param>
/// <param name="Gives">What it leaves behind.</param>
/// <param name="Lives">How many there are, on average, in each 64 m square of a region.</param>
public sealed record CreatureRules(CreatureKind Kind, int Health, float Walk, float Flee, float Alarm,
    IReadOnlyList<(ItemKind Item, int Count)> Gives, IReadOnlyDictionary<Biome, float> Lives, FierceRules? Attack = null, TameRules? Tame = null);

/// <summary>How a creature gets used to people.</summary>
/// <param name="Eats">Whoever holds one of these and doesn't run can get closer to it.</param>
/// <param name="Meals">How many it takes until it lets people ride it.</param>
/// <param name="Seconds">How long it chews on each.</param>
public sealed record TameRules(IReadOnlyList<ItemKind> Eats, int Meals, float Seconds)
{
    /// <summary>How far away someone can feed it.</summary>
    public const float Reach = 3.6f;
    /// <summary>With food in hand they can come this close before it runs. Once it has eaten something, closer still.</summary>
    public const float Wary = 2.4f, Used = 1f;
    /// <summary>It looks at food from this far away.</summary>
    public const float Sees = 14f;
}

/// <summary>How a creature fights.</summary>
/// <param name="Reach">In meters, from the middle of its body.</param>
/// <param name="Ready">For how many seconds a blow can be seen coming.</param>
/// <param name="Rest">For how many seconds it can do nothing after a blow.</param>
/// <param name="Chase">How far from its home it follows someone.</param>
/// <param name="AtNight">How much further away it notices people at night.</param>
/// <param name="Poison">How much health its poison takes in the seconds after a blow.</param>
/// <param name="Breaks">Its blows go through a guard like heavy ones.</param>
/// <param name="FearsFire">It doesn't come close to a burning fire.</param>
/// <param name="PackLeast">How many live together, up to <paramref name="PackMost"/>.</param>
/// <param name="OnlyAtNight">Which part of them only comes out at night.</param>
/// <param name="InCaves">How many there are in each natural cave.</param>
/// <param name="Range">How far it shoots arrows, or 0 if it strikes.</param>
public sealed record FierceRules(
    [property: JsonRequired] int Damage, [property: JsonRequired] float Reach, [property: JsonRequired] float Ready, [property: JsonRequired] float Rest, [property: JsonRequired] float Chase,
    float AtNight = 1f, int Poison = 0, bool Breaks = false, bool FearsFire = false, int PackLeast = 1, int PackMost = 1, float OnlyAtNight = 0f, int InCaves = 0, float Range = 0f);

/// <summary>How much worse it gets toward the edge of the land.</summary>
/// <param name="From">Up to this far from the middle of the land nothing changes.</param>
/// <param name="To">From here on it is as bad as it gets.</param>
/// <param name="More">Which part more of the animals that attack live there.</param>
/// <param name="Stronger">Which part more health they have, and more harm they do.</param>
public sealed record DangerRules([property: JsonRequired] float From, [property: JsonRequired] float To, [property: JsonRequired] float More, [property: JsonRequired] float Stronger)
{
    /// <summary>What fits in a message.</summary>
    public const float MostStronger = 2.5f;

    /// <summary>From 0 where it is calm to 1.</summary>
    public float At(float x, float z) => Math.Clamp((MathF.Sqrt(x * x + z * z) - From) / (To - From), 0f, 1f);
}

/// <param name="ReturnMinutes">How long after one is killed another comes to live there.</param>
public sealed record AnimalRules(float ReturnMinutes, IReadOnlyList<CreatureRules> Kinds, DangerRules? Danger = null)
{
    public uint ReturnTicks => (uint)Math.Max(1f, ReturnMinutes * 60f * SimConfig.TickRate);
}
