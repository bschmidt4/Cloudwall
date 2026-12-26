using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// A two-wheeled cart. Its position is the spot on the ground between the wheels, and it points along -Z toward whoever
/// pulls it.
/// </summary>
public static class CartShape
{
    public const float Width = 1.4f, Length = 3f, Bottom = 0.3f, Height = 0.9f;
    /// <summary>From between the wheels to whoever pulls it. The shafts are long enough to turn on the spot.</summary>
    public const float Longest = 2.8f, Shortest = 2.2f;
    /// <summary>How close to the end of the shafts someone must stand to take them.</summary>
    public const float GrabReach = 1.2f;

    /// <param name="feet">Where the person pulling it stands.</param>
    public static ObjectPose Pose(Vector3 axle, Vector3 feet)
    {
        Vector3 to = feet - axle;
        float flat = MathF.Max(0.1f, new Vector2(to.X, to.Z).Length());
        return new ObjectPose(axle, Quaternion.CreateFromYawPitchRoll(MathF.Atan2(-to.X, -to.Z), Math.Clamp(MathF.Atan2(to.Y, flat), -0.8f, 0.8f), 0f));
    }

    /// <summary>The ground below the end of the shafts, where whoever pulls it stands.</summary>
    public static Vector3 ShaftsEnd(in ObjectPose pose)
    {
        // The distance is measured along the ground, whatever the tilt.
        Vector3 along = Vector3.Transform(-Vector3.UnitZ, pose.Rotation);
        return pose.Position + along * (Longest / MathF.Max(0.1f, new Vector2(along.X, along.Z).Length()));
    }

    /// <summary>From a horse, the shafts can be this much further away.</summary>
    public const float HitchSlack = 0.8f;

    /// <summary>Whether someone stands where they can take hold of the shafts: anywhere in front of the body, and not far above or below the wheels.</summary>
    public static bool AtShafts(in ObjectPose pose, Vector3 feet, float slack)
    {
        Vector3 whole = ShaftsEnd(pose) - pose.Position, to = feet - pose.Position;
        Vector2 shafts = new(whole.X, whole.Z), from = new(to.X, to.Z);
        // Not only at the end, which may hang over a drop.
        float k = Math.Clamp(Vector2.Dot(from, shafts) / shafts.LengthSquared(), (Length / 2f + 0.4f) / Longest, 1f);
        return Vector2.Distance(from, shafts * k) < GrabReach + slack && from.Length() > Length / 2f + 0.2f - slack && MathF.Abs(feet.Y - pose.Position.Y) < 2f;
    }

    /// <summary>How far a point is from the outside of the cart's body.</summary>
    public static float DistanceTo(in ObjectPose pose, Vector3 point)
    {
        Vector3 local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)) - new Vector3(0f, Bottom + Height / 2f, 0f);
        var outside = Vector3.Max(Vector3.Abs(local) - new Vector3(Width, Height, Length) / 2f, Vector3.Zero);
        return outside.Length();
    }
}
