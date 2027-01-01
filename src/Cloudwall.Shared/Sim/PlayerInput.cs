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
    /// <summary>A roll the way they move.</summary>
    Dodge = 32,
    /// <summary>The power from a strange fruit.</summary>
    Gift = 64,
    /// <summary>A strike straight ahead. <see cref="Attack"/> is a slash with a weapon in hand.</summary>
    Thrust = 128,
    /// <summary>A strike from above. Held, the weapon stays up a little longer.</summary>
    Overhead = 256,
    /// <summary>Turn to where they look while they stand, to show something to whoever is there.</summary>
    Face = 512,
    /// <summary>Stay low, for as long as it is down. The client turns it on and off with one key.</summary>
    Crouch = 1024,
}

/// <summary>One tick of what a player is pressing. This is the only way a client can influence movement.</summary>
public readonly record struct PlayerInput(uint Sequence, sbyte MoveX, sbyte MoveY, ushort Yaw, Buttons Buttons, short Pitch = 0)
{
    public const float YawToRadians = MathF.Tau / 65536f;

    public float YawRadians => Yaw * YawToRadians;
    /// <summary>How far up they look. Only matters to arrows.</summary>
    public float PitchRadians => Pitch * YawToRadians;

    /// <summary>Rounds analog input exactly as it travels over the network, so prediction and server agree.</summary>
    public static PlayerInput Create(uint sequence, float moveX, float moveY, float yawRadians, Buttons buttons, float pitchRadians = 0f) => new(
        sequence,
        (sbyte)MathF.Round(Math.Clamp(moveX, -1f, 1f) * 127f),
        (sbyte)MathF.Round(Math.Clamp(moveY, -1f, 1f) * 127f),
        (ushort)(int)MathF.Round(yawRadians / YawToRadians),
        buttons,
        (short)MathF.Round(Math.Clamp(pitchRadians, -MathF.PI / 2f, MathF.PI / 2f) / YawToRadians));

    public void Write(PacketWriter w)
    {
        w.SByte(MoveX);
        w.SByte(MoveY);
        w.UInt16(Yaw);
        w.UInt16((ushort)Buttons);
        w.Int16(Pitch);
    }

    public static PlayerInput Read(ref PacketReader r, uint sequence) =>
        new(sequence, r.SByte(), r.SByte(), r.UInt16(), (Buttons)r.UInt16(), r.Int16());
}
