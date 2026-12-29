using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>How a ship is doing, for whoever steers it and for how it looks.</summary>
/// <param name="Throttle">In percent, from full ahead down to backwards.</param>
/// <param name="Rudder">How far its wheel is turned, from -<see cref="ShipWheel.Most"/> for left to <see cref="ShipWheel.Most"/> for right.</param>
/// <param name="Height">Whether it is meant to climb, 1, or to sink, -1.</param>
/// <param name="Lift">How many kilograms its balloons carry, and what it weighs with all that is aboard.</param>
/// <param name="Burning">How many of its engines burn right now.</param>
/// <param name="Minutes">For how long all engines still have fuel.</param>
/// <param name="Shore">Whether it could be tied up where it is.</param>
/// <param name="Moored">Whether it is tied up at a post in the base of its owner.</param>
/// <param name="Wind">How much of what they could do its sails get out of the wind, in percent.</param>
public readonly record struct ShipState(sbyte Throttle, sbyte Rudder, sbyte Height, int Lift, int Weight, byte Burning, byte Engines, ushort Minutes, byte Wind, bool Tied, bool Steered, bool Shore, bool Moored = false)
{
    public void Write(PacketWriter w)
    {
        w.SByte(Throttle);
        w.SByte(Rudder);
        w.Byte((byte)(Height + 1 << 2 | (Tied ? 16 : 0) | (Steered ? 32 : 0) | (Shore ? 64 : 0) | (Moored ? 128 : 0)));
        w.VarUInt((uint)Lift);
        w.VarUInt((uint)Weight);
        w.Byte(Burning);
        w.Byte(Engines);
        w.UInt16(Minutes);
        w.Byte(Wind);
    }

    public static ShipState Read(ref PacketReader r)
    {
        sbyte throttle = r.SByte(), rudder = r.SByte();
        byte flags = r.Byte();
        return new ShipState(throttle, rudder, (sbyte)((flags >> 2 & 3) - 1), (int)Math.Min(r.VarUInt(), int.MaxValue), (int)Math.Min(r.VarUInt(), int.MaxValue), r.Byte(), r.Byte(), r.UInt16(), r.Byte(),
            (flags & 16) != 0, (flags & 32) != 0, (flags & 64) != 0, (flags & 128) != 0);
    }
}
