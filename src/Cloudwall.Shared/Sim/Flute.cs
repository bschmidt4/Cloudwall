namespace Cloudwall.Shared.Sim;

/// <summary>How a flute is played: for as long as the button is held, and how high depends on how far up someone looks. All of its notes go together, so that friends can't play a wrong one.</summary>
public static class Flute
{
    /// <summary>The highest note. The lowest is 1, and 0 is none.</summary>
    public const byte Notes = 10;
    /// <summary>Between two notes that others are told of, at least.</summary>
    public const int EveryTicks = 2;
    /// <summary>After this many notes, people on islands within so many meters begin to dance. They stop this long after the last one.</summary>
    public const int Tune = 8;
    public const float Pleases = 16f;
    public const int LingersTicks = 3 * SimConfig.TickRate;
    /// <summary>Faster than this nobody has breath left for it. In meters per second.</summary>
    public const float Slow = 5f;
    /// <summary>How far down and up someone looks for the lowest and the highest note.</summary>
    private const float Lowest = -0.75f, Highest = 0.55f;

    /// <summary>The note for how far up someone looks. The one that sounds stays until they clearly want another one.</summary>
    public static byte At(float pitch, byte now = 0)
    {
        float at = Math.Clamp((pitch - Lowest) / (Highest - Lowest), 0f, 1f) * Notes;
        return now is > 0 and <= Notes && MathF.Abs(at - (now - 0.5f)) < 0.65f ? now : (byte)Math.Clamp((int)at + 1, 1, Notes);
    }

    /// <summary>Where someone looks for a note.</summary>
    public static float PitchOf(byte note) => Lowest + (note - 0.5f) / Notes * (Highest - Lowest);

    /// <summary>Whether someone has both hands and enough breath for it. They can walk meanwhile, and sit.</summary>
    public static bool Allows(in MoveState s) =>
        s.Burden == Burden.None && s.Down == 0 && s.Dodge == 0 && s.Stagger == 0 && s.Windup == 0 && s.Rope == 0f && s.Hex == Hex.None
        && (s.Flags & (MoveFlags.Climbing | MoveFlags.Swimming | MoveFlags.Guarding | MoveFlags.Winding | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Dodging)) == 0
        && s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z < Slow * Slow;
}
