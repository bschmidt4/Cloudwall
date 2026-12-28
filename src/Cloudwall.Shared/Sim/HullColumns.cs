using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Shared.Sim;

/// <summary>A ship as something that runs into things: one box for each of its cells, from the lowest part to the highest.</summary>
public static class HullColumns
{
    /// <summary>Room for whoever stands on deck, so that nobody is swept off by a branch or a bridge.</summary>
    private const float Headroom = 1.9f;
    /// <summary>Things may touch it by this much, or a ship could never lie on the ground.</summary>
    private const float Slack = 0.1f;

    /// <summary>Along the axes of the ship.</summary>
    public static SolidBox[] Of(Building.Building hull)
    {
        var columns = new Dictionary<(int, int), (Vector3 Middle, float Low, float High)>();
        void Reach((int, int) cell, Piece piece, float room)
        {
            var it = columns[cell];
            foreach (var box in hull.BoxesOf(piece))
            {
                float half = (Vector3.Abs(Vector3.Transform(Vector3.UnitX, box.Turn)) * box.Size.X + Vector3.Abs(Vector3.Transform(Vector3.UnitY, box.Turn)) * box.Size.Y + Vector3.Abs(Vector3.Transform(Vector3.UnitZ, box.Turn)) * box.Size.Z).Y / 2f;
                it = it with { Low = MathF.Min(it.Low, box.Center.Y - half), High = MathF.Max(it.High, box.Center.Y + half + room) };
            }
            columns[cell] = it;
        }
        bool Fills(Piece p) => p.Shape != PieceShape.Balloon && PieceForm.SlotOf(p.Shape, p.At).Kind is SlotKind.Cell or SlotKind.Volume;
        foreach (var piece in hull.Pieces.Where(Fills))
        {
            foreach (var at in Prow.CellsOf(piece.Shape, piece.At))
            {
                var cell = (at.X, at.Z);
                columns.TryAdd(cell, (hull.MiddleOf(PieceShape.Floor, at with { Level = 0, Turn = 0 }), float.MaxValue, float.MinValue));
                // People climb onto roofs as well.
                Reach(cell, piece, Prow.Is(piece.Shape) || piece.Shape is PieceShape.Floor or PieceShape.Keel or PieceShape.Stairs or PieceShape.Roof ? Headroom : 0f);
            }
        }
        if (columns.Count == 0)
            return [];
        // Walls and pillars stand between cells, and balloons float anywhere.
        foreach (var piece in hull.Pieces.Where(p => !Fills(p)))
        {
            var at = hull.MiddleOf(piece);
            Reach(columns.MinBy(c => new Vector2(c.Value.Middle.X - at.X, c.Value.Middle.Z - at.Z).LengthSquared()).Key, piece, 0f);
        }
        return [.. columns.Values.Select(c => new SolidBox(new Vector3(c.Middle.X, (c.Low + c.High) / 2f, c.Middle.Z), new Vector3(PieceForm.Grid - Slack, c.High - c.Low - Slack, PieceForm.Grid - Slack), Quaternion.Identity))];
    }
}
