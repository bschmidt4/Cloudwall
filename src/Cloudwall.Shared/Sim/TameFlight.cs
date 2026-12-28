using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// How a tame flying animal gets from one place to another without a rider. It is a formula like everything else that nobody steers, so everyone
/// draws the same flight, even onto a ship that moves away in the meantime.
/// </summary>
/// <param name="Id">The animal. It goes on with another flight if it is sent elsewhere on the way.</param>
/// <param name="From">The island or ship it leaves, and <paramref name="Start"/> where from there, or 0 for the land.</param>
/// <param name="To">The same for where it goes.</param>
/// <param name="Facing">Which way it looks once it is there, measured from there.</param>
/// <param name="Rise">How far it goes up above the straight way.</param>
public sealed record TameFlight(uint Id, uint Seed, ushort From, Vector3 Start, ushort To, Vector3 End, float Facing, uint Since, ushort Ticks, float Rise)
{
    /// <summary>How fast it is on average, in meters per second, and how many ticks the shortest and longest flights take.</summary>
    public const float Speed = 13f;
    public const int Least = 45, Most = 40 * SimConfig.TickRate;

    public FlyerKind Kind => new(Seed);
    public uint Ends => Since + Ticks;

    /// <summary>How long it takes for some way. Beyond a certain distance it hurries, as nobody waits for minutes.</summary>
    public static ushort TicksFor(float distance) => (ushort)Math.Clamp(distance / Speed * SimConfig.TickRate, Least, Most);

    public Vector3 PositionAt(FrameTable frames, double tick)
    {
        float e = Math.Clamp((float)(tick - Since) / Math.Max((ushort)1, Ticks), 0f, 1f), along = e * e * (3f - 2f * e);
        Vector3 end = frames.At(To, tick).ToWorld(End);
        // What it left may be gone by now.
        Vector3 start = frames.Has(From) ? frames.At(From, tick).ToWorld(Start) : end;
        // Up at once and down at last, so that it neither runs into what it sat on nor into what it lands on.
        return Vector3.Lerp(start, end, along) + new Vector3(0f, Rise * 4f * e * (1f - e), 0f);
    }

    /// <summary>Which way it looks: where it flies, and where it will look in the end once it is about to land.</summary>
    public float FacingAt(FrameTable frames, double tick)
    {
        Vector3 way = PositionAt(frames, tick + 2.0) - PositionAt(frames, tick - 2.0);
        float last = frames.At(To, tick).FacingOut(Facing);
        return Ends - tick < 12 || way.X * way.X + way.Z * way.Z < 0.01f ? last : MathF.Atan2(-way.X, -way.Z);
    }

    public void Write(PacketWriter w)
    {
        w.VarUInt(Id);
        w.VarUInt(Seed);
        w.UInt16(From);
        w.Vector3(Start);
        w.UInt16(To);
        w.Vector3(End);
        w.Single(Facing);
        w.UInt32(Since);
        w.UInt16(Ticks);
        w.Single(Rise);
    }

    /// <summary>Null if it makes no sense.</summary>
    public static TameFlight? Read(ref PacketReader r)
    {
        var one = new TameFlight(r.VarUInt(), r.VarUInt(), r.UInt16(), r.Vector3(), r.UInt16(), r.Vector3(), r.Single(), r.UInt32(), r.UInt16(), r.Single());
        return r.Failed || !float.IsFinite(one.Start.LengthSquared() + one.End.LengthSquared() + one.Facing + one.Rise) ? null : one;
    }
}
