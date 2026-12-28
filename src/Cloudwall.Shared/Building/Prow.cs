using System.Numerics;

namespace Cloudwall.Shared.Building;

/// <summary>
/// The rounded end of a hull, one to three cells wide: a deck with a side around it that is as high as a wall, or as half a wall. It hangs on the
/// edge of the deck behind it and carries nothing itself. Those above each other make one tall bow.
/// </summary>
public static class Prow
{
    /// <summary>How far the hull goes down below the lowest deck, before the keel.</summary>
    public const float Shell = 0.55f;
    private const float Half = PieceForm.Grid / 2f;

    /// <summary>How many cells wide, or 0 for anything else.</summary>
    public static int Wide(PieceShape shape) => shape switch
    {
        PieceShape.Prow or PieceShape.HalfProw => 1, PieceShape.WideProw or PieceShape.HalfWideProw => 2, PieceShape.GreatProw or PieceShape.HalfGreatProw => 3, _ => 0,
    };
    public static float Tall(PieceShape shape) => shape is PieceShape.HalfProw or PieceShape.HalfWideProw or PieceShape.HalfGreatProw ? PieceForm.HalfHeight : PieceForm.Grid;
    public static bool Is(PieceShape shape) => Wide(shape) > 0;
    /// <summary>Whether it is at the bottom of a ship, where it goes on down to the keel.</summary>
    public static bool Low(PieceShape shape, in Place p) => Is(shape) && p.Level == 0;

    /// <summary>To the next of its cells, from the first one on.</summary>
    internal static (int X, int Z) Along(int turn) => turn switch { 0 => (1, 0), 1 => (0, -1), 2 => (-1, 0), _ => (0, 1) };

    /// <summary>Every place that a piece fills. Only these take more than one.</summary>
    public static IEnumerable<Place> CellsOf(PieceShape shape, Place p)
    {
        var (x, z) = Along(p.Turn);
        for (int i = 0; i < Math.Max(1, Wide(shape)); i++)
            yield return p with { X = p.X + i * x, Z = p.Z + i * z };
    }

    /// <summary>The line of its side from the deck behind it to its tip, seen from above, on the right. The left side is the same.</summary>
    public static Vector2[] Side(int wide)
    {
        int steps = 3 + wide;
        var line = new Vector2[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            // Closer together where it bends the most
            float t = MathF.Sin(i * MathF.PI / 2f / steps);
            line[i] = new Vector2(wide * Half * (1f - MathF.Pow(t, 1.35f + 0.25f * wide)), Half - t * PieceForm.Grid);
        }
        return line;
    }

    internal static IReadOnlyList<SolidBox> Boxes(PieceShape shape, bool low)
    {
        var all = new List<SolidBox>();
        var line = Side(Wide(shape));
        float top = Tall(shape), bottom = low ? -Shell : -PieceForm.Thick;
        for (int i = 1; i < line.Length; i++)
        {
            Vector2 a = line[i - 1], b = line[i], middle = (a + b) / 2f, way = b - a;
            float across = MathF.Min(a.X, middle.X + 0.05f);
            all.Add(new SolidBox(new Vector3(0f, -PieceForm.Thick / 2f, middle.Y), new Vector3(across * 2f, PieceForm.Thick, a.Y - b.Y), Quaternion.Identity));
            foreach (float side in new[] { 1f, -1f })
            {
                // Its -Z along the line
                float yaw = MathF.Atan2(-way.X * side, -way.Y);
                all.Add(new SolidBox(new Vector3(middle.X * side, (top + bottom) / 2f, middle.Y), new Vector3(PieceForm.Thick, top - bottom, way.Length() + 0.06f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));
            }
        }
        if (low)
            all.Add(new SolidBox(new Vector3(0f, -(Shell + PieceForm.KeelDepth) / 2f, 0.4f), new Vector3(0.6f, PieceForm.KeelDepth - Shell, 2.2f), Quaternion.Identity));
        return all;
    }
}
