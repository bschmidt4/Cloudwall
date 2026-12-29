using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.World;

public static class Convert
{
    public static Vector3 ToGodot(this NVector3 v) => new(v.X, v.Y, v.Z);
    public static Quaternion ToGodot(this System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    public static NVector3 ToShared(this Vector3 v) => new(v.X, v.Y, v.Z);

    public static Transform3D ToGodot(this in ObjectPose p) =>
        new(new Basis(new Quaternion(p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W)), p.Position.ToGodot());

    public static ObjectPose ToPose(this Transform3D t)
    {
        var q = t.Basis.GetRotationQuaternion();
        return new ObjectPose(t.Origin.ToShared(), new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W));
    }
}
