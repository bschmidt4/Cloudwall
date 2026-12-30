using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>A campfire. Its position is the spot on the ground below its middle. Low enough to step onto.</summary>
public static class FireShape
{
    public const float Width = 0.9f, Height = 0.3f;
    /// <summary>How close someone must be to put wood on it.</summary>
    public const float Reach = 2.2f;
    /// <summary>The part of it, above its position, that must be in sight.</summary>
    public static readonly Vector3 Seen = new(0f, 0.6f, 0f);

    /// <summary>How high above it the hot air still carries a glider, how far around, and how fast.</summary>
    public const float LiftHeight = 8f, LiftReach = 2f, Lift = 5f;

    /// <summary>How fast the air above a burning one lifts a glider at a place, or 0. A roof between them has to be looked for as well.</summary>
    public static float LiftAt(Vector3 fire, Vector3 at)
    {
        Vector3 off = at - fire;
        return off.X * off.X + off.Z * off.Z < LiftReach * LiftReach && off.Y is > -0.5f and < LiftHeight ? Lift * MathF.Min(1f, (LiftHeight - off.Y) / 3f) : 0f;
    }

    /// <summary>How far a point is from the outside of it.</summary>
    public static float DistanceTo(in ObjectPose pose, Vector3 point)
    {
        Vector3 local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)) - new Vector3(0f, Height / 2f, 0f);
        return Vector3.Max(Vector3.Abs(local) - new Vector3(Width, Height, Width) / 2f, Vector3.Zero).Length();
    }

    public static bool InReach(in ObjectPose pose, Vector3 feet, float slack = 0f) => DistanceTo(pose, feet + new Vector3(0f, 0.9f, 0f)) <= Reach + slack;
}

/// <summary>How campfires work.</summary>
/// <param name="StartMinutes">How long a new one burns.</param>
/// <param name="MostMinutes">How much wood one can hold, as time.</param>
/// <param name="Warmth">How much of the cold it takes away up close, in the numbers of the climate. It never makes anyone hot.</param>
/// <param name="Reach">How far away it can still be felt.</param>
public sealed record FireRules(float StartMinutes, float MostMinutes, float Warmth, float Reach)
{
    public int StartSeconds => (int)MathF.Round(StartMinutes * 60f);
    public int MostSeconds => (int)MathF.Round(MostMinutes * 60f);

    /// <summary>All of the warmth in the nearer half, then less and less.</summary>
    public float WarmthAt(float distance) => Warmth * Math.Clamp(2f - 2f * distance / Reach, 0f, 1f);

    /// <summary>Whether there is room for more wood on a fire.</summary>
    public bool Takes(int secondsLeft, int more) => more > 0 && secondsLeft + more <= MostSeconds;
}
