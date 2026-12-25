using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.World;

public static class Convert
{
    public static Vector3 ToGodot(this NVector3 v) => new(v.X, v.Y, v.Z);
    public static NVector3 ToShared(this Vector3 v) => new(v.X, v.Y, v.Z);
}
