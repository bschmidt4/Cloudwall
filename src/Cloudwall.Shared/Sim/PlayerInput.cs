using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

[Flags]
public enum Buttons : ushort
{
    None = 0,
    Jump = 1,
    Sprint = 2,
    Attack = 4,
    /// <summary>Let go of a wall.</summary>
    Drop = 8,
    /// <summary>Hold a weapon or shield in front of oneself.</summary>
    Guard = 16,
    /// <summary>A quick step to one side.</summary>
    Dodge = 32,
}

/// <summary>One tick of what a player is pressing. This is the only way a client can influence movement.</summary>
public readonly record struct PlayerInput(uint Sequence, sbyte MoveX, sbyte MoveY, ushort Yaw, Buttons Buttons)
{
    public const float YawToRadians = MathF.Tau / 65536f;

    public float YawRadians => Yaw * YawToRadians;

    /// <summary>Rounds analog input exactly as it travels over the network, so prediction and server agree.</summary>
    public static PlayerInput Create(uint sequence, float moveX, float moveY, float yawRadians, Buttons buttons) => new(
        sequence,
        (sbyte)MathF.Round(Math.Clamp(moveX, -1f, 1f) * 127f),
        (sbyte)MathF.Round(Math.Clamp(moveY, -1f, 1f) * 127f),
        (ushort)(int)MathF.Round(yawRadians / YawToRadians),
        buttons);

    public void Write(PacketWriter w)
    {
        w.SByte(MoveX);
        w.SByte(MoveY);
        w.UInt16(Yaw);
        w.UInt16((ushort)Buttons);
    }

    public static PlayerInput Read(ref PacketReader r, uint sequence) =>
        new(sequence, r.SByte(), r.SByte(), r.UInt16(), (Buttons)r.UInt16());
}
