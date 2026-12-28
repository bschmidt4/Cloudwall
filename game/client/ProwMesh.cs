using System;
using System.Linq;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What the rounded ends of hulls look like: a deck with bent planks around it, which go on where the walls beside them end.</summary>
internal static class ProwMesh
{
    private const float Out = PieceForm.Thick / 2f;

    /// <param name="low">Whether it is at the bottom of a ship, with a keel below it.</param>
    /// <param name="box">Adds a beam: its middle, its size, and how it is turned.</param>
    public static void Build(PieceShape shape, bool low, SurfaceTool planks, Action<Vector3, Vector3, Basis> box)
    {
        int wide = Prow.Wide(shape);
        float top = Prow.Tall(shape);
        bool half = top < PieceForm.Grid;
        var line = Prow.Side(wide);
        int last = line.Length - 1;
        Vector3 Away(int i, float side)
        {
            if (i == last)
                return Vector3.Forward;
            // Straight on from the wall behind it
            if (i == 0)
                return new Vector3(side, 0f, 0f);
            var way = line[i + 1] - line[i - 1];
            return new Vector3(-way.Y * side, 0f, way.X).Normalized();
        }
        Vector3 At(int i, float side, float high, float off) => new Vector3(line[i].X * side, high, line[i].Y) + Away(i, side) * off;
        // Below the lowest deck it gets smaller toward the keel.
        (float High, float Size)[] rows = [(0f, 1f), (-0.3f, 0.99f), (-0.6f, 0.84f), (-0.85f, 0.5f), (-1f, 0.08f)];
        Vector3 Below(int row, int i, float side)
        {
            var (high, size) = rows[row];
            var at = At(i, side, high, Out);
            return new Vector3(at.X * size, high, PieceForm.Grid / 2f - (PieceForm.Grid / 2f - at.Z) * Mathf.Lerp(1f, size, 0.7f));
        }
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i < last; i++)
            {
                Quad(planks, At(i, side, top, Out), At(i + 1, side, top, Out), At(i + 1, side, 0f, Out), At(i, side, 0f, Out), Away(i, side), Away(i + 1, side));
                Quad(planks, At(i, side, top, -Out), At(i + 1, side, top, -Out), At(i + 1, side, 0f, -Out), At(i, side, 0f, -Out), -Away(i, side), -Away(i + 1, side));
                Quad(planks, At(i, side, top, -Out), At(i + 1, side, top, -Out), At(i + 1, side, top, Out), At(i, side, top, Out), Vector3.Up, Vector3.Up);
                if (low)
                    for (int row = 0; row + 1 < rows.Length; row++)
                        Quad(planks, Below(row, i, side), Below(row, i + 1, side), Below(row + 1, i + 1, side), Below(row + 1, i, side), Away(i, side) + Vector3.Down * 0.4f * row, Away(i + 1, side) + Vector3.Down * 0.4f * row);
                else
                    Quad(planks, At(i, side, 0f, 0f), At(i + 1, side, 0f, 0f), At(i + 1, side, -PieceForm.Thick, 0f), At(i, side, -PieceForm.Thick, 0f), Away(i, side), Away(i + 1, side));
                // The same dark frame as walls have
                foreach (float y in new[] { 0.06f, top - 0.06f })
                    Beam(box, At(i, side, y, 0f), At(i + 1, side, y, 0f), PieceForm.Thick + 0.04f, 0.12f);
            }
        for (int i = 0; i < last; i++)
            foreach (float y in new[] { 0f, -PieceForm.Thick })
            {
                Vector3 up = y == 0f ? Vector3.Up : Vector3.Down;
                Quad(planks, new Vector3(-line[i].X, y, line[i].Y), new Vector3(line[i].X, y, line[i].Y), new Vector3(line[i + 1].X, y, line[i + 1].Y), new Vector3(-line[i + 1].X, y, line[i + 1].Y), up, up);
            }
        // The beam at the very front, in one line with those above and below it
        float tip = -PieceForm.Grid / 2f - Out, head = half ? top + 0.45f : top;
        box(new Vector3(0f, head / 2f, tip), new Vector3(0.28f, head, 0.26f), Basis.Identity);
        if (low)
        {
            Beam(box, new Vector3(0f, 0.05f, tip), new Vector3(0f, -0.95f, tip + 0.95f), 0.28f, 0.26f);
            box(new Vector3(0f, -0.9f, 0.45f), new Vector3(0.4f, 0.3f, 2.1f), Basis.Identity);
        }
        if (half)
            // A pole far ahead
            Beam(box, new Vector3(0f, top - 0.35f, tip + 0.8f), new Vector3(0f, top + 0.75f, tip - 1.5f - 0.4f * wide), 0.2f, 0.2f);
    }

    private static void Beam(Action<Vector3, Vector3, Basis> box, Vector3 from, Vector3 to, float wide, float tall)
    {
        var way = to - from;
        box((from + to) / 2f, new Vector3(wide, tall, way.Length() + 0.05f), Basis.LookingAt(way, Mathf.Abs(way.Normalized().Y) > 0.9f ? Vector3.Back : Vector3.Up));
    }

    /// <summary>Seen from the side that its normals point to.</summary>
    private static void Quad(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 first, Vector3 second)
    {
        (Vector3 At, Vector3 Normal)[] all = [(a, first), (b, second), (c, second), (a, first), (c, second), (d, first)];
        // Godot shows the side from which the corners go around clockwise.
        bool turned = (b - a).Cross(c - a).Dot(first + second) > 0f;
        foreach (var (at, normal) in turned ? all.Reverse() : all)
        {
            tool.SetNormal(normal.Normalized());
            tool.AddVertex(at);
        }
    }
}
