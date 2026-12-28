using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Building;

/// <summary>
/// Where creatures walk on a ship. They only know places on a map, so in every place it is the highest deck, or the stairs that lead up to it. Everyone
/// works that out alike from the pieces. All places are along the axes of the ship.
/// </summary>
public static class Decks
{
    private const int Highest = 8;

    /// <summary>How high someone stands there, or NaN where nothing carries them.</summary>
    public static float TopAt(Building hull, float x, float z)
    {
        float gx = (x - ShipFrame.Corner.X) / PieceForm.Grid, gz = (z - ShipFrame.Corner.Z) / PieceForm.Grid;
        int cx = (int)MathF.Floor(gx), cz = (int)MathF.Floor(gz);
        for (int level = Highest; level >= 0; level--)
        {
            if (hull.At(new Slot(SlotKind.Volume, cx, level, cz)) is { Shape: PieceShape.Stairs } stairs)
                return (level + Up(stairs.At.Turn, gx - cx - 0.5f, gz - cz - 0.5f)) * PieceForm.Grid;
            if (hull.At(new Slot(SlotKind.Cell, cx, level, cz)) is { Shape: PieceShape.Keel or PieceShape.Floor })
                return level * PieceForm.Grid;
        }
        return float.NaN;
    }

    /// <summary>How far up the stairs a place is, from 0 to 1, measured from their middle in cells.</summary>
    private static float Up(int turn, float x, float z)
    {
        (float sin, float cos) = MathF.SinCos(turn * MathF.PI / 2f);
        return Math.Clamp(0.5f - (x * sin + z * cos), 0f, 1f);
    }

    /// <summary>Whether something solid is this close to someone who stands there.</summary>
    public static bool Covers(Building hull, Vector2 at, float reach)
    {
        float ground = TopAt(hull, at.X, at.Y);
        if (float.IsNaN(ground))
            return false;
        var here = new Vector3(at.X, ground + 0.9f, at.Y);
        foreach (var piece in hull.Around(here, reach + 0.1f))
            if (piece.Shape is not (PieceShape.Keel or PieceShape.Floor or PieceShape.Stairs))
                foreach (var box in hull.BoxesOf(piece))
                    if (box.DistanceTo(here) < reach)
                        return true;
        return false;
    }
}
