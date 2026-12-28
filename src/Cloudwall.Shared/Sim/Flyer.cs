using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// What makes one flying animal different from all others. Everything about it comes from one number of 24 bits, so that it looks
/// and flies the same for everyone, and that number is all that has to be sent and saved.
/// </summary>
public readonly record struct FlyerKind(uint Seed)
{
    /// <summary>Written out by hand, as its form names it again and that would never end.</summary>
    public override string ToString() => $"{Name} ({Seed})";

    public const uint Seeds = 1 << 24;
    public const float LeastSpeed = 14f, MostSpeed = 22f;

    /// <param name="salt">Which of its traits.</param>
    private float Roll(uint salt)
    {
        uint h = Seed * 0x9E3779B1u ^ (salt + 1) * 0x85EBCA6Bu;
        h = (h ^ h >> 15) * 0xC2B2AE35u;
        h = (h ^ h >> 13) * 0x27D4EB2Fu;
        return ((h ^ h >> 16) & 0xFFFF) / 65536f;
    }

    /// <summary>How fast it flies in a hurry, and how fast it rises, in meters per second.</summary>
    public float Speed => LeastSpeed + (MostSpeed - LeastSpeed) * Roll(1);
    public float Climb => 3f + 4f * Roll(2);
    /// <summary>For how many ticks it can fly before it has to rest.</summary>
    public ushort Breath => (ushort)(SimConfig.TickRate * (int)(60f + 120f * Roll(3)));
    public int Health => (int)(80f + 120f * Roll(4));
    /// <summary>How large it is.</summary>
    public float Size => 0.85f + 0.4f * Roll(5);
    /// <summary>What it looks like: its color and that of its wings from 0 to 1, how bright it is, and which pattern, crest and tail it has.</summary>
    public float Hue => Roll(6);
    public float WingHue => Roll(7);
    public float Bright => Roll(8);
    public int Pattern => (int)(Roll(9) * 3f);
    public int Crest => (int)(Roll(10) * 3f);
    public int Tail => (int)(Roll(11) * 3f);

    private static readonly string[] First = ["Ash", "Brim", "Cael", "Dusk", "Ember", "Fen", "Gale", "Hale", "Iri", "Kest", "Lum", "Mist", "Nim", "Ory", "Pell", "Quill", "Rime", "Sol", "Tarn", "Umber", "Vesp", "Wisp", "Yarr", "Zeph"],
        Second = ["a", "bel", "dan", "dor", "eth", "fin", "ion", "kin", "lark", "mar", "na", "or", "ra", "rin", "sey", "thorn", "wen", "yra"];

    public string Name => First[(int)(Roll(12) * First.Length)] + Second[(int)(Roll(13) * Second.Length)];

    public ObjectForm Form => new(ObjectKind.Flyer, (PropKind)(byte)Seed, (byte)(Seed >> 8), (byte)(Seed >> 16));

    /// <summary>Which way whoever sits on it has to lean while it tries to throw them off: x is right, and y ahead.</summary>
    /// <param name="turn">How many times it has thrown itself around already.</param>
    public Vector2 LeanAt(int turn)
    {
        // Each time 1 to 3 on from the last, as nobody could tell that anything changed if it were the same way twice.
        int way = (int)(Roll(99) * 4f);
        for (uint i = 0; i < turn; i++)
            way += 1 + (int)(Roll(100 + i) * 3f);
        return (way % 4) switch { 0 => new(-1f, 0f), 1 => new(1f, 0f), 2 => new(0f, 1f), _ => new(0f, -1f) };
    }
}

/// <summary>
/// A flying animal that belongs to nobody. It circles around a cloud island or in front of the cliffs, up and down, by a formula, just like
/// islands drift. So everyone knows where it is without being told, and can meet it in the air.
/// </summary>
/// <param name="Frame">The island it circles around, or 0.</param>
/// <param name="Middle">The middle of its circle, measured from there.</param>
/// <param name="Radius">How wide its circle is. Below 0 it flies the other way around.</param>
/// <param name="Phase">Where on it the animal is at tick 0, in turns.</param>
/// <param name="Away">How far from its usual way it was at <paramref name="Since"/>, such as when it just threw someone off. It gets back there in time.</param>
public sealed record WildFlyer(uint Id, uint Seed, ushort Frame, Vector3 Middle, float Radius, float Phase, uint Since = 0, Vector3 Away = default)
{
    public const float Speed = 9f;
    /// <summary>How far it goes up and down, and how long that takes. While it sinks, a glider sinks just as fast.</summary>
    public const float Rise = 16f;
    private const float RisePeriod = 60f, ReturnSpeed = 7f;

    public FlyerKind Kind => new(Seed);

    private Vector3 Circle(double tick)
    {
        double seconds = tick * SimConfig.TickDelta;
        float turn = MathF.Tau * (float)((seconds * Speed / (MathF.Tau * Radius) + Phase) % 1.0), up = MathF.Tau * (float)((seconds / RisePeriod + Phase * 5f) % 1.0);
        return Middle + new Vector3(MathF.Cos(turn) * MathF.Abs(Radius), MathF.Sin(up) * Rise, MathF.Sin(turn) * MathF.Abs(Radius));
    }

    /// <summary>How much of <see cref="Away"/> is left.</summary>
    private float Left(double tick)
    {
        float far = Away.Length();
        if (far < 0.01f)
            return 0f;
        float part = Math.Clamp((float)(tick - Since) * SimConfig.TickDelta * ReturnSpeed / far, 0f, 1f);
        return 1f - part * part * (3f - 2f * part);
    }

    /// <summary>Where its middle is, measured from its island.</summary>
    public Vector3 LocalAt(double tick) => Circle(tick) + Away * Left(tick);

    public Vector3 PositionAt(FrameTable frames, double tick) => frames.At(Frame, tick).ToWorld(LocalAt(tick));

    /// <summary>How it moves, measured from its island.</summary>
    public Vector3 VelocityAt(double tick) => (LocalAt(tick + 1.0) - LocalAt(tick - 1.0)) * (SimConfig.TickRate / 2f);

    public float FacingAt(double tick) => VelocityAt(tick) is var v ? MathF.Atan2(-v.X, -v.Z) : 0f;

    /// <summary>The same animal, which goes back to its circle from somewhere else.</summary>
    public WildFlyer ReturnsFrom(Vector3 world, FrameTable frames, uint tick) => this with { Since = tick, Away = frames.At(Frame, tick).ToLocal(world) - Circle(tick) };

    public void Write(PacketWriter w)
    {
        w.VarUInt(Id);
        w.VarUInt(Seed);
        w.UInt16(Frame);
        w.Vector3(Middle);
        w.Single(Radius);
        w.Single(Phase);
        w.UInt32(Since);
        w.Vector3(Away);
    }

    public static WildFlyer Read(ref PacketReader r) => new(r.VarUInt(), r.VarUInt(), r.UInt16(), r.Vector3(), r.Single(), r.Single(), r.UInt32(), r.Vector3());
}

/// <summary>How many flying animals there are, and what it takes to win one over. Lengths are in meters.</summary>
/// <param name="AtIslands">How many of the islands near the cliffs have one, from 0 to 1. Those far out always do.</param>
/// <param name="AtCliffs">How many circle in front of the cliffs, for each kilometer from the middle of the land to them.</param>
/// <param name="ReturnMinutes">How long it takes until another one comes to the cliffs instead of one that was won.</param>
/// <param name="RaceSeconds">For how long someone has to stay beside one to win a race against it.</param>
/// <param name="TrustSeconds">For how long it lets the winner get on without a fight.</param>
/// <param name="HealPerMinute">How much health a tame one gets back while nobody rides it.</param>
public sealed record FlyerRules(float AtIslands, int AtCliffs, float ReturnMinutes, int RaceSeconds, int TrustSeconds, float HealPerMinute)
{
    /// <summary>Whoever is this close to one races it, and whoever is further away than <see cref="Lost"/> has lost.</summary>
    public const float Beside = 14f, Lost = 60f;
    /// <summary>Slower than this nobody races.</summary>
    public const float RaceSpeed = 5f;
    /// <summary>From how far away someone in the air can get hold of one, and how much further the server allows, because of lag.</summary>
    public const float Grab = 4f, GrabSlack = 2.5f;

    public string? Problem =>
        AtIslands is not (>= 0f and <= 1f) ? "atIslands must be 0 to 1"
        : AtCliffs is not (>= 0 and <= 10) ? "atCliffs must be 0 to 10"
        : ReturnMinutes is not (> 0f and <= 1440f) ? "returnMinutes must be above 0 and at most 1440"
        : RaceSeconds is not (>= 3 and <= 60) ? "raceSeconds must be 3 to 60"
        : TrustSeconds is not (>= 5 and <= 600) ? "trustSeconds must be 5 to 600"
        : HealPerMinute is not (>= 0f and <= 200f) ? "healPerMinute must be 0 to 200"
        : null;
}

public enum FlyerNews : byte
{
    /// <summary>Someone races one, and for how many seconds they have been beside it.</summary>
    Race,
    /// <summary>They fell too far behind.</summary>
    RaceLost,
    /// <summary>They won, and may get on.</summary>
    RaceWon,
    /// <summary>It threw them off.</summary>
    Thrown,
    /// <summary>It is theirs.</summary>
    Tamed,
    /// <summary>The one they rode or own was killed.</summary>
    Killed,
    /// <summary>It flew off to where it can wait for them.</summary>
    Waits,
    /// <summary>There was nowhere for it to go.</summary>
    Gone,
    /// <summary>It only lets its owner and their clan ride it.</summary>
    NotYours,
    /// <summary>They hurt one, and how many percent of its health are left.</summary>
    Struck,
    /// <summary>The one they called is on its way, and how many seconds that takes.</summary>
    Comes,
    /// <summary>They called, but none of theirs is near enough to hear it.</summary>
    Unheard,
    /// <summary>They called from somewhere it can't land.</summary>
    NoRoom,
}
