using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

public enum CreatureKind : byte { Rabbit, Fowl }

/// <summary>
/// One straight stretch of a creature's way, or a place where it stands. The server only tells when a new one begins, and
/// everyone works out the rest. That costs far less than sending where each creature is all the time.
/// </summary>
/// <param name="Start">The tick at which it begins.</param>
/// <param name="Speed">In meters per second.</param>
/// <param name="Facing">The way it looks, like that of a player.</param>
public readonly record struct Leg(uint Start, Vector2 From, Vector2 To, float Speed, float Facing)
{
    private const float Step = 100f, SpeedStep = 10f;

    /// <summary>One that ends where rounding for the network puts it, so that everyone has exactly the same.</summary>
    public static Leg Between(uint start, Vector2 from, Vector2 to, float speed)
    {
        to = from + new Vector2(MathF.Round((to.X - from.X) * Step), MathF.Round((to.Y - from.Y) * Step)) / Step;
        return new Leg(start, from, to, MathF.Round(speed * SpeedStep) / SpeedStep, MathF.Atan2(from.X - to.X, from.Y - to.Y));
    }

    public static Leg Standing(uint start, Vector2 at, float facing) => new(start, at, at, 0f, facing);

    /// <summary>How many ticks it takes.</summary>
    public float Ticks => Speed > 0f ? Vector2.Distance(From, To) / Speed * SimConfig.TickRate : 0f;
    public bool Over(double tick) => tick >= Start + Ticks;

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
    }

    public static Leg Read(ref PacketReader r)
    {
        uint start = r.UInt32();
        var from = new Vector2(r.Single(), r.Single());
        var to = from + new Vector2(r.Int16(), r.Int16()) / Step;
        return new Leg(start, from, to, r.Byte() / SpeedStep, r.Byte() / 256f * MathF.Tau);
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
/// <param name="Health">How many hits it takes. One with a tool counts double.</param>
/// <param name="Walk">Meters per second, as is <paramref name="Flee"/>.</param>
/// <param name="Alarm">How close people can come before it runs.</param>
/// <param name="Gives">What it leaves behind.</param>
/// <param name="Lives">How many there are, on average, in each 64 m square of a region.</param>
public sealed record CreatureRules(CreatureKind Kind, int Health, float Walk, float Flee, float Alarm,
    IReadOnlyList<(ItemKind Item, int Count)> Gives, IReadOnlyDictionary<Biome, float> Lives);

/// <param name="ReturnMinutes">How long after one is killed another comes to live there.</param>
public sealed record AnimalRules(float ReturnMinutes, IReadOnlyList<CreatureRules> Kinds)
{
    public uint ReturnTicks => (uint)Math.Max(1f, ReturnMinutes * 60f * SimConfig.TickRate);
}
