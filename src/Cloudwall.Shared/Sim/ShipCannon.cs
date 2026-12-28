using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Shared.Sim;

/// <summary>A cannon that is built on a ship, against one side of its deck, and points out over that. Everything here is within the hull.</summary>
public static class ShipCannon
{
    /// <summary>What the barrel turns around, high enough to fire through a window or over half a wall, from the middle of its cell.</summary>
    public static readonly Vector3 Pivot = new(0f, 1.68f, -0.7f);
    /// <summary>How far the end of the barrel is from there.</summary>
    public const float Muzzle = 1.5f;
    /// <summary>How near its solid parts someone has to be to use it.</summary>
    public const float Reach = 1.6f;
    /// <summary>For how many meters nothing of the ship itself may be in the way.</summary>
    private const float Clear = 9f;

    public static Vector3 Middle(Building.Building hull, Piece cannon)
    {
        var (at, turn) = hull.PoseOf(cannon.Shape, cannon.At);
        return at + Vector3.Transform(Pivot, turn);
    }

    /// <summary>The way it points while nobody aims it.</summary>
    public static float Straight(Piece cannon) => cannon.At.Turn * MathF.PI / 2f;

    /// <summary>Whether a shot would hit the ship that it comes from.</summary>
    public static bool Blocked(Building.Building hull, Piece cannon, Vector3 way)
    {
        Vector3 from = Middle(hull, cannon), to = from + way * Clear;
        foreach (var piece in hull.Around(from, Clear))
            if (piece != cannon)
                foreach (var box in hull.BoxesOf(piece))
                    if (box.Meets(from, to) != null)
                        return true;
        return false;
    }
}
