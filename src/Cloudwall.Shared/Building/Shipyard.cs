using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Building;

/// <summary>Where ships can be built. The server and whoever builds one go by the same rules.</summary>
public static class Shipyard
{
    /// <summary>How uneven the ground below a first keel can be, and how far hills may come up between the pieces of a deck.</summary>
    private const float MostUneven = 1.2f, Buried = 0.3f;
    private const int Steps = 3;

    /// <summary>Corners and points between them of a cell, along the axes of the ship.</summary>
    private static IEnumerable<Vector3> PointsOf(Place cell)
    {
        for (int x = 0; x <= Steps; x++)
            for (int z = 0; z <= Steps; z++)
                yield return ShipFrame.Corner + new Vector3(cell.X + (float)x / Steps, cell.Level, cell.Z + (float)z / Steps) * PieceForm.Grid;
    }

    /// <summary>Where a new ship would lie that begins at a spot: on the ground, with its bow the way that someone looks.</summary>
    /// <returns>The middle of its first keel, or null if there is no ground at all.</returns>
    public static Placed? Lay(TerrainMap ground, Vector3 aim, float yaw, out BuildProblem problem)
    {
        problem = BuildProblem.None;
        var on = new Placed(aim, MathF.IEEERemainder(yaw, MathF.Tau), default, 0f);
        float highest = float.NegativeInfinity, lowest = float.PositiveInfinity;
        foreach (var point in PointsOf(default))
        {
            var at = on.ToWorld(point);
            float height = ground.HeightAt(at.X, at.Z);
            if (!float.IsFinite(height))
                return null;
            (highest, lowest) = (MathF.Max(highest, height), MathF.Min(lowest, height));
            if (ground.Land.WaterAt(at.X, at.Z, out _) > height)
                problem = BuildProblem.Uneven;
        }
        if (highest - lowest > MostUneven)
            problem = BuildProblem.Uneven;
        return on with { Middle = aim with { Y = highest + PieceForm.KeelDepth + 0.02f } };
    }

    /// <summary>A ship of which nothing is there yet.</summary>
    public static Building Empty(BuildRules hulls) => new(0, ShipFrame.Corner, 0f, hulls);

    /// <summary>The solid parts of a piece of a ship, in the world.</summary>
    public static SolidBox[] BoxesOf(Building hull, in Placed on, PieceShape shape, in Place place)
    {
        var boxes = hull.BoxesOf(shape, place);
        for (int i = 0; i < boxes.Length; i++)
            boxes[i] = on.ToWorld(boxes[i]);
        return boxes;
    }

    /// <summary>Whether a piece can go there, going by the ship itself, the ground, trees and boulders.</summary>
    public static BuildProblem Check(Building hull, in Placed on, PieceKind kind, in Place place, TerrainMap ground)
    {
        if (hull.Fits(kind, place) is not BuildProblem.None and var problem)
            return problem;
        return Room(hull, on, kind, place, ground);
    }

    /// <summary>The same, but only going by the ground, trees and boulders. For pieces that nothing could hold up yet.</summary>
    public static BuildProblem Room(Building hull, in Placed on, PieceKind kind, in Place place, TerrainMap ground)
    {
        if (PieceForm.SlotOf(kind.Shape, place).Kind == SlotKind.Cell)
        {
            foreach (var point in Prow.CellsOf(kind.Shape, place).SelectMany(PointsOf))
                if (on.ToWorld(point) is var at && ground.HeightAt(at.X, at.Z) > at.Y - Buried)
                    return BuildProblem.Uneven;
        }
        else if (on.ToWorld(hull.MiddleOf(kind.Shape, place)) is var middle && ground.HeightAt(middle.X, middle.Z) > middle.Y)
        {
            return BuildProblem.Uneven;
        }
        return BuildingMap.InTheWay([.. BoxesOf(hull, on, kind.Shape, place)], ground) ? BuildProblem.Blocked : BuildProblem.None;
    }

    /// <summary>Whether something new would run into a house or another ship.</summary>
    /// <param name="boxes">Its solid parts in the world.</param>
    public static bool Meets(PieceShape shape, SolidBox[] boxes, IEnumerable<(BuildingMap Map, Placed On)> others)
    {
        if (shape == PieceShape.Door)
            return false;
        foreach (var (map, on) in others)
            if (map.Overlaps([.. boxes.Select(b => on.ToLocal(b))], 0))
                return true;
        return false;
    }
}
