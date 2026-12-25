using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

[Flags]
public enum MoveFlags : byte
{
    None = 0,
    Grounded = 1,
    Sprinting = 2,
    JumpHeld = 4,
    AttackHeld = 8,
}

/// <summary>
/// Everything needed to simulate one character's next tick. Position and velocity are relative to
/// <see cref="Frame"/>: 0 is the mainland, anything else is a moving island or ship.
/// </summary>
public struct MoveState
{
    public ushort Frame;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Facing;
    public MoveFlags Flags;
    /// <summary>Ticks until the character may attack again.</summary>
    public byte AttackCooldown;

    public readonly bool Grounded => (Flags & MoveFlags.Grounded) != 0;

    public void Set(MoveFlags flag, bool on) => Flags = on ? Flags | flag : Flags & ~flag;

    public readonly void Write(PacketWriter w)
    {
        w.UInt16(Frame);
        w.Vector3(Position);
        w.Vector3(Velocity);
        w.Single(Facing);
        w.Byte((byte)Flags);
        w.Byte(AttackCooldown);
    }

    public static MoveState Read(ref PacketReader r) => new()
    {
        Frame = r.UInt16(),
        Position = r.Vector3(),
        Velocity = r.Vector3(),
        Facing = r.Single(),
        Flags = (MoveFlags)r.Byte(),
        AttackCooldown = r.Byte(),
    };
}
