namespace Cloudwall.Shared.Sim;

/// <summary>What someone says without words. Everyone near them sees it, and people on islands may answer. Only add to the end.</summary>
public enum Gesture : byte { None, Wave, Bow, Point, Clap, Cheer, Sit, Kneel, Dance }

public static class Gestures
{
    /// <summary>Those that can be chosen, in the order of the wheel, the first one at the top.</summary>
    public static readonly IReadOnlyList<Gesture> All = [Gesture.Wave, Gesture.Cheer, Gesture.Dance, Gesture.Clap, Gesture.Sit, Gesture.Kneel, Gesture.Bow, Gesture.Point];

    /// <summary>How soon after one gesture the next one can begin.</summary>
    public const int RestTicks = SimConfig.TickRate / 2;
    /// <summary>Faster than this someone walks on, and that ends it. In meters per second.</summary>
    public const float Still = 0.6f;

    /// <summary>For how many ticks it goes on by itself, or 0 for as long as they stay where they are.</summary>
    public static int Ticks(this Gesture gesture) => gesture switch
    {
        Gesture.Wave => 75,
        Gesture.Bow => 66,
        Gesture.Point => 105,
        Gesture.Clap => 90,
        Gesture.Cheer => 78,
        _ => 0,
    };

    /// <summary>How it looks.</summary>
    public static Stance Stance(this Gesture gesture) => gesture switch
    {
        Gesture.Wave => Sim.Stance.Waves,
        Gesture.Bow => Sim.Stance.Bows,
        Gesture.Point => Sim.Stance.Points,
        Gesture.Clap => Sim.Stance.Claps,
        Gesture.Cheer => Sim.Stance.Cheers,
        Gesture.Sit => Sim.Stance.Sits,
        Gesture.Kneel => Sim.Stance.Kneels,
        Gesture.Dance => Sim.Stance.Dances,
        _ => Sim.Stance.Free,
    };

    /// <summary>Whether someone has both feet on the ground, their hands free, and nothing better to do.</summary>
    public static bool Allows(in MoveState s) =>
        s.Grounded && s.Burden == Burden.None && s.Down == 0 && s.Dodge == 0 && s.Stagger == 0 && s.Windup == 0 && s.Rope == 0f && s.Hex == Hex.None
        && (s.Flags & (MoveFlags.Climbing | MoveFlags.Swimming | MoveFlags.Guarding | MoveFlags.Winding | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Dodging | MoveFlags.AttackHeld | MoveFlags.JumpHeld)) == 0
        && s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z < Still * Still;
}
