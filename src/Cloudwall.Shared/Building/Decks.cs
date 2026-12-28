using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Building;

/// <summary>
/// Where creatures walk on a ship: on every deck, and on the stairs between them. They only know places on a map, so how high they are follows from
/// where they set out. Everyone works that out alike from the pieces. All places are along the axes of the ship.
/// </summary>
public static class Decks
{
    private const int Highest = 8;
    /// <summary>How many levels there are at most.</summary>
    public const int Levels = Highest + 1;
    /// <summary>How finely a way is followed, and how much room is needed to stand.</summary>
    private const float Stride = 0.3f, Room = 1.7f;

    /// <summary>How high someone stands there on one level, or NaN if nothing on it carries them. Nobody gets below its stairs.</summary>
    public static float OnLevel(Building hull, float x, float z, int level)
    {
        float gx = (x - ShipFrame.Corner.X) / PieceForm.Grid, gz = (z - ShipFrame.Corner.Z) / PieceForm.Grid;
        int cx = (int)MathF.Floor(gx), cz = (int)MathF.Floor(gz);
        if (hull.At(new Slot(SlotKind.Volume, cx, level, cz)) is { Shape: PieceShape.Stairs } stairs)
            return (level + Up(stairs.At.Turn, gx - cx - 0.5f, gz - cz - 0.5f)) * PieceForm.Grid;
        return hull.At(new Slot(SlotKind.Cell, cx, level, cz)) is { Shape: PieceShape.Keel or PieceShape.Floor } ? level * PieceForm.Grid : float.NaN;
    }

    /// <summary>How high someone stands there on the highest deck, or NaN where nothing carries them.</summary>
    public static float TopAt(Building hull, float x, float z)
    {
        for (int level = Highest; level >= 0; level--)
            if (OnLevel(hull, x, z, level) is var height && !float.IsNaN(height))
                return height;
        return float.NaN;
    }

    /// <summary>How high someone stands there who comes from a place that is this high: on the deck or the stairs closest to it.</summary>
    public static float NearAt(Building hull, float x, float z, float near)
    {
        if (float.IsNaN(near))
            return TopAt(hull, x, z);
        float best = float.NaN;
        for (int level = Highest; level >= 0; level--)
            if (OnLevel(hull, x, z, level) is var height && !float.IsNaN(height) && !(MathF.Abs(height - near) >= MathF.Abs(best - near)))
                best = height;
        return best;
    }

    /// <summary>How high someone is on their way, or NaN if nothing carries them there.</summary>
    public static float Follow(Building hull, in Leg leg, double tick)
    {
        Vector2 to = leg.At(tick);
        float height = leg.Height;
        if (float.IsNaN(height))
            return TopAt(hull, to.X, to.Y);
        int strides = (int)MathF.Ceiling(Vector2.Distance(leg.From, to) / Stride);
        for (int i = 0; i < strides; i++)
            if (Vector2.Lerp(leg.From, to, (float)i / strides) is var at && NearAt(hull, at.X, at.Y, height) is var next && !float.IsNaN(next))
                height = next;
        return NearAt(hull, to.X, to.Y, height);
    }

    /// <summary>How far up the stairs a place is, from 0 to 1, measured from their middle in cells.</summary>
    private static float Up(int turn, float x, float z)
    {
        (float sin, float cos) = MathF.SinCos(turn * MathF.PI / 2f);
        return Math.Clamp(0.5f - (x * sin + z * cos), 0f, 1f);
    }

    /// <summary>Whether something solid is this close to someone who stands there, or right above them.</summary>
    public static bool Covers(Building hull, Vector2 at, float ground, float reach)
    {
        if (float.IsNaN(ground))
            return false;
        int above = (int)MathF.Floor(ground / PieceForm.Grid + 0.01f) + 1;
        if (above * PieceForm.Grid - ground < Room && OnLevel(hull, at.X, at.Y, above) == above * PieceForm.Grid)
            return true;
        var here = new Vector3(at.X, ground + 0.9f, at.Y);
        foreach (var piece in hull.Around(here, reach + 0.1f))
            if (piece.Shape is not (PieceShape.Keel or PieceShape.Floor or PieceShape.Stairs))
                foreach (var box in hull.BoxesOf(piece))
                    if (box.DistanceTo(here) < reach)
                        return true;
        return false;
    }
}
