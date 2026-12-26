using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>The first eight are also sent to everyone who can see the character.</summary>
[Flags]
public enum MoveFlags : ushort
{
    None = 0,
    Grounded = 1,
    Sprinting = 2,
    /// <summary>Lies on the ground after a heavy blow, and can do nothing until <see cref="MoveState.Down"/> is over.</summary>
    Down = 4,
    AttackHeld = 8,
    /// <summary>Holding on to a wall. Facing points into it.</summary>
    Climbing = 16,
    Swimming = 32,
    JumpHeld = 256,
    /// <summary>Ran out of stamina: no sprinting or climbing until some of it is back.</summary>
    Exhausted = 512,
    /// <summary>Ate something that brings stamina back faster. Set by the server.</summary>
    Tireless = 1024,
}

/// <summary>
/// Everything needed to simulate one character's next tick. Position and velocity are relative to
/// <see cref="Frame"/>: 0 is the mainland, anything else is a moving island or ship.
/// </summary>
public struct MoveState()
{
    public ushort Frame;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Facing;
    public MoveFlags Flags;
    /// <summary>Ticks until the character may attack again.</summary>
    public byte AttackCooldown;
    public ushort Stamina = Locomotion.MaxStamina;
    /// <summary>Percent slower than usual, because of a heavy pack. Set by the server.</summary>
    public byte Slow;
    /// <summary>Ticks since standing on something, or 255 if jumping is no longer allowed.</summary>
    public byte AirTicks;
    /// <summary>For this many more ticks, the character still jumps as soon as it can.</summary>
    public byte JumpWait;
    /// <summary>What they have hold of. The server decides when that starts. It can end by itself, such as in deep water.</summary>
    public Burden Burden;
    /// <summary>The cart they pull, and where its wheels are. Meaningless otherwise.</summary>
    public uint Cart;
    public Vector3 Axle;

    /// <summary>For this many more ticks they lie on the ground.</summary>
    public byte Down;

    /// <summary>Throws someone off their feet.</summary>
    public void Knock(Vector3 velocity, byte ticks)
    {
        Velocity += velocity;
        Down = Math.Max(Down, ticks);
        Set(MoveFlags.Down, true);
        Set(MoveFlags.Climbing | MoveFlags.Sprinting, false);
        if (velocity.Y > 0f)
        {
            Set(MoveFlags.Grounded, false);
            AirTicks = byte.MaxValue;
        }
    }

    /// <summary>Forgets what someone was doing, such as when they log in again.</summary>
    public void Calm()
    {
        Flags &= MoveFlags.Grounded | MoveFlags.Climbing | MoveFlags.Swimming;
        Set(MoveFlags.Exhausted, Stamina < Locomotion.MaxStamina / 3);
        Down = 0;
    }

    public void LetGo() => (Burden, Cart, Axle) = (Burden.None, 0, default);

    /// <summary>1 is full speed.</summary>
    public readonly float Pace => 1f - Slow / 100f;
    public readonly bool Grounded => Has(MoveFlags.Grounded);
    public readonly bool Climbing => Has(MoveFlags.Climbing);
    public readonly bool Swimming => Has(MoveFlags.Swimming);

    public readonly bool Has(MoveFlags flag) => (Flags & flag) != 0;
    public void Set(MoveFlags flag, bool on) => Flags = on ? Flags | flag : Flags & ~flag;

    /// <summary>Uses stamina. At zero the character is exhausted.</summary>
    internal void Spend(int amount)
    {
        Stamina = (ushort)Math.Max(0, Stamina - amount);
        if (Stamina == 0)
            Set(MoveFlags.Exhausted, true);
    }

    internal void Recover(int amount)
    {
        Stamina = (ushort)Math.Min(Locomotion.MaxStamina, Stamina + (Has(MoveFlags.Tireless) ? 2 * amount : amount));
        if (Stamina >= Locomotion.MaxStamina / 3)
            Set(MoveFlags.Exhausted, false);
    }

    public readonly void Write(PacketWriter w)
    {
        w.UInt16(Frame);
        w.Vector3(Position);
        w.Vector3(Velocity);
        w.Single(Facing);
        w.UInt16((ushort)Flags);
        w.Byte(AttackCooldown);
        w.UInt16(Stamina);
        w.Byte(Slow);
        w.Byte(AirTicks);
        w.Byte(JumpWait);
        w.Byte(Down);
        w.Byte((byte)Burden);
        if (Burden != Burden.Cart)
            return;
        w.VarUInt(Cart);
        w.Vector3(Axle);
    }

    public static MoveState Read(ref PacketReader r)
    {
        var s = ReadBasics(ref r);
        s.Burden = (Burden)r.Byte();
        if (s.Burden == Burden.Cart)
            (s.Cart, s.Axle) = (r.VarUInt(), r.Vector3());
        return s;
    }

    private static MoveState ReadBasics(ref PacketReader r) => new()
    {
        Frame = r.UInt16(),
        Position = r.Vector3(),
        Velocity = r.Vector3(),
        Facing = r.Single(),
        Flags = (MoveFlags)r.UInt16(),
        AttackCooldown = r.Byte(),
        Stamina = r.UInt16(),
        Slow = r.Byte(),
        AirTicks = r.Byte(),
        JumpWait = r.Byte(),
        Down = r.Byte(),
    };
}
