using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>A workbench. Its position is the spot on the ground below its middle, and its long side is along X.</summary>
public static class BenchShape
{
    public const float Width = 1.8f, Height = 0.9f, Depth = 0.8f;
    /// <summary>How close someone must be to work at it.</summary>
    public const float Reach = 2.5f;

    /// <summary>How far a point is from the outside of it.</summary>
    public static float DistanceTo(in ObjectPose pose, Vector3 point)
    {
        Vector3 local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)) - new Vector3(0f, Height / 2f, 0f);
        return Vector3.Max(Vector3.Abs(local) - new Vector3(Width, Height, Depth) / 2f, Vector3.Zero).Length();
    }

    public static bool InReach(in ObjectPose pose, Vector3 feet, float slack = 0f) => DistanceTo(pose, feet + new Vector3(0f, 0.9f, 0f)) <= Reach + slack;
}
