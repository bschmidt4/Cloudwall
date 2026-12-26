using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Building;

public enum PieceShape : byte { Foundation, Floor, Wall, Window, Doorway, Door, Stairs, Roof, Gable, Pillar, Chest, Hatch, Bed }

public enum PieceMaterial : byte { Wood, Stone }

/// <summary>Something that can be built, made from the item of the same kind.</summary>
/// <param name="Index">Its place in the list. Used on the network, but never in saves.</param>
public sealed record PieceKind(byte Index, ItemKind Item, PieceShape Shape, PieceMaterial Material);

/// <summary>How much of its strength a piece loses compared with the one that holds it up. Foundations have 100, and 0 falls.</summary>
/// <param name="Up">Standing on top of it.</param>
/// <param name="Side">Reaching out beside it.</param>
/// <param name="Hang">Hanging below it.</param>
public sealed record MaterialRules(int Up, int Side, int Hang);

/// <param name="ClaimReach">Nobody else may build or dig this many meters around a piece.</param>
/// <param name="StartClear">Nobody at all may this close to a start point.</param>
/// <param name="FullRefundMinutes">A piece taken down this soon comes back whole. Later, only half of its materials do.</param>
public sealed record BuildRules(int ClaimReach, int StartClear, int FullRefundMinutes, int ChestSlots, MaterialRules Wood, MaterialRules Stone)
{
    public MaterialRules For(PieceMaterial material) => material == PieceMaterial.Stone ? Stone : Wood;
}

/// <summary>Why something can't be built, taken down or used.</summary>
public enum BuildProblem : byte { None, Taken, Unsupported, NeedsDoorway, NeedsFloor, Uneven, Blocked, TooFar, Claimed, NearStart, Full, Private, NotEmpty, NeedsHammer, HandsFull, Soil, TooManyCrops, TreesTooClose, Materials, TooThin, BuiltAbove, NotYours, TunnelsFull, PackFull, NearCave, Littered, TakenBed, JustHit, NotHere, NearArrivals }

/// <summary>Which place in a building's grid something takes. Only one thing fits in each.</summary>
public enum SlotKind : byte { Cell, Edge, Volume, Corner, Door, Against }

public readonly record struct Slot(SlotKind Kind, int X, int Level, int Z, int Side = 0);

/// <summary>Where a piece is in the grid of its building, and how it is turned.</summary>
/// <param name="Turn">
/// For stairs and roofs, which way they rise, and for chests, which side they stand against: 0 is -Z, 1 is -X, 2 is +Z
/// and 3 is +X. For anything on an edge, the lowest bit says which edge (0 is -Z, 1 is -X) and the next flips it around.
/// </param>
public readonly record struct Place(int X, int Level, int Z, int Turn = 0)
{
    public const int MaxCell = 60, MaxLevel = 20;
    /// <summary>Only for stairs, which can lead up from the ground to a foundation.</summary>
    public const int Below = -1;

    public bool InRange => Math.Abs(X) <= MaxCell && Math.Abs(Z) <= MaxCell && Level is >= Below and <= MaxLevel && Turn is >= 0 and <= 3;

    public void Write(PacketWriter w)
    {
        w.Byte((byte)(X + 128));
        w.Byte((byte)(Level - Below));
        w.Byte((byte)(Z + 128));
    }

    public static Place Read(ref PacketReader r, int turn) => new(r.Byte() - 128, r.Byte() + Below, r.Byte() - 128, turn);
}

/// <summary>A solid box, turned any way.</summary>
public readonly record struct SolidBox(Vector3 Center, Vector3 Size, Quaternion Turn)
{
    public float DistanceTo(Vector3 point)
    {
        Vector3 local = Vector3.Abs(Vector3.Transform(point - Center, Quaternion.Conjugate(Turn)));
        return Vector3.Max(local - Size / 2f, Vector3.Zero).Length();
    }

    /// <summary>The point of it that is closest to another.</summary>
    public Vector3 Nearest(Vector3 point) => Center + Vector3.Transform(Vector3.Clamp(Vector3.Transform(point - Center, Quaternion.Conjugate(Turn)), Size / -2f, Size / 2f), Turn);

    /// <summary>Where a line first meets it, from 0 at its beginning to 1 at its end, or null if it misses.</summary>
    public float? Meets(Vector3 from, Vector3 to)
    {
        Vector3 start = Vector3.Transform(from - Center, Quaternion.Conjugate(Turn)), way = Vector3.Transform(to - from, Quaternion.Conjugate(Turn));
        float enter = 0f, leave = 1f;
        for (int i = 0; i < 3; i++)
        {
            float half = Size[i] / 2f;
            if (MathF.Abs(way[i]) < 1e-6f)
            {
                if (MathF.Abs(start[i]) > half)
                    return null;
                continue;
            }
            float a = (-half - start[i]) / way[i], b = (half - start[i]) / way[i];
            (enter, leave) = (MathF.Max(enter, MathF.Min(a, b)), MathF.Min(leave, MathF.Max(a, b)));
        }
        return enter <= leave ? enter : null;
    }

    /// <summary>Whether two boxes run into each other by more than this in every direction. Merely touching doesn't count.</summary>
    public bool Overlaps(in SolidBox other, float slack)
    {
        Span<Vector3> a = [Vector3.Transform(Vector3.UnitX, Turn), Vector3.Transform(Vector3.UnitY, Turn), Vector3.Transform(Vector3.UnitZ, Turn)];
        Span<Vector3> b = [Vector3.Transform(Vector3.UnitX, other.Turn), Vector3.Transform(Vector3.UnitY, other.Turn), Vector3.Transform(Vector3.UnitZ, other.Turn)];
        Vector3 apart = other.Center - Center;
        for (int i = 0; i < 15; i++)
        {
            Vector3 axis = i < 3 ? a[i] : i < 6 ? b[i - 3] : Vector3.Cross(a[(i - 6) / 3], b[(i - 6) % 3]);
            // Two edges in the same direction add nothing new.
            if (axis.LengthSquared() < 1e-4f)
                continue;
            axis = Vector3.Normalize(axis);
            float mine = MathF.Abs(Vector3.Dot(a[0], axis)) * Size.X + MathF.Abs(Vector3.Dot(a[1], axis)) * Size.Y + MathF.Abs(Vector3.Dot(a[2], axis)) * Size.Z;
            float theirs = MathF.Abs(Vector3.Dot(b[0], axis)) * other.Size.X + MathF.Abs(Vector3.Dot(b[1], axis)) * other.Size.Y + MathF.Abs(Vector3.Dot(b[2], axis)) * other.Size.Z;
            if ((mine + theirs) / 2f - MathF.Abs(Vector3.Dot(apart, axis)) <= slack)
                return false;
        }
        return true;
    }

    public SolidBox Within(Vector3 origin, Quaternion turn) => new(origin + Vector3.Transform(Center, turn), Size, Quaternion.Normalize(turn * Turn));
}

/// <summary>The size and solid parts of every shape. Distances are in meters and the grid is 3 m in every direction.</summary>
public static class PieceForm
{
    public const float Grid = 3f, Thick = 0.2f;
    /// <summary>How far foundations reach down, so that they can stand on a slope. Less over a cellar.</summary>
    public const float FoundationDepth = 2.5f, ShallowDepth = 0.55f;
    public const float DoorWidth = 1.2f, DoorHeight = 2.3f;
    public static readonly Vector3 ChestSize = new(1.2f, 0.8f, 0.6f), BedSize = new(2f, 0.5f, 0.9f);
    private const float Half = Grid / 2f;

    public static bool OnEdge(PieceShape shape) => shape is PieceShape.Wall or PieceShape.Window or PieceShape.Doorway or PieceShape.Gable or PieceShape.Door;

    /// <summary>Whether it stands on a floor, against one of its sides.</summary>
    public static bool OnFloor(PieceShape shape) => shape is PieceShape.Chest or PieceShape.Bed;

    /// <summary>Whether turning it makes any difference.</summary>
    public static bool Turns(PieceShape shape) => OnEdge(shape) || OnFloor(shape) || shape is PieceShape.Stairs or PieceShape.Roof;

    public static Slot SlotOf(PieceShape shape, in Place p) => shape switch
    {
        PieceShape.Foundation or PieceShape.Floor => new Slot(SlotKind.Cell, p.X, p.Level, p.Z),
        PieceShape.Stairs or PieceShape.Roof => new Slot(SlotKind.Volume, p.X, p.Level, p.Z),
        PieceShape.Pillar => new Slot(SlotKind.Corner, p.X, p.Level, p.Z),
        PieceShape.Chest or PieceShape.Bed => new Slot(SlotKind.Against, p.X, p.Level, p.Z, p.Turn),
        PieceShape.Door => new Slot(SlotKind.Door, p.X, p.Level, p.Z, p.Turn & 1),
        _ => new Slot(SlotKind.Edge, p.X, p.Level, p.Z, p.Turn & 1),
    };

    /// <summary>Where the piece's own middle bottom is within its building, and how it is turned there.</summary>
    public static (Vector3 At, Quaternion Turn) Pose(PieceShape shape, in Place p)
    {
        Vector3 corner = new(p.X * Grid, p.Level * Grid, p.Z * Grid);
        if (shape == PieceShape.Pillar)
            return (corner, Quaternion.Identity);
        if (OnEdge(shape))
            return (corner + ((p.Turn & 1) == 0 ? new Vector3(Half, 0f, 0f) : new Vector3(0f, 0f, Half)), Yaw((p.Turn & 1) + (p.Turn & 2)));
        return (corner + new Vector3(Half, 0f, Half), Yaw(p.Turn));
    }

    private static Quaternion Yaw(int quarters) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, quarters * MathF.PI / 2f);

    /// <summary>The point that is closest to where someone looks when they mean this piece.</summary>
    public static Vector3 Middle(PieceShape shape) => shape switch
    {
        PieceShape.Foundation or PieceShape.Floor => Vector3.Zero,
        PieceShape.Chest => new Vector3(0f, ChestSize.Y / 2f, -Half + ChestSize.Z / 2f + 0.15f),
        PieceShape.Bed => new Vector3(0f, BedSize.Y / 2f, -Half + BedSize.Z / 2f + 0.15f),
        PieceShape.Door => new Vector3(0f, DoorHeight / 2f, 0f),
        _ => new Vector3(0f, Half, 0f),
    };

    /// <summary>The solid parts, measured from the piece's own middle bottom.</summary>
    /// <param name="open">For doors.</param>
    /// <param name="shallow">For foundations over a cellar.</param>
    public static IReadOnlyList<SolidBox> Boxes(PieceShape shape, bool open = false, bool shallow = false)
    {
        static SolidBox Box(float x0, float x1, float y0, float y1, float z = 0f, float depth = Thick) =>
            new(new((x0 + x1) / 2f, (y0 + y1) / 2f, z), new(x1 - x0, y1 - y0, depth), Quaternion.Identity);
        const float door = DoorWidth / 2f;
        switch (shape)
        {
            case PieceShape.Foundation:
                return [Box(-Half, Half, shallow ? -ShallowDepth : -FoundationDepth, 0f, 0f, Grid)];
            case PieceShape.Floor:
                return [Box(-Half, Half, -Thick, 0f, 0f, Grid)];
            case PieceShape.Wall:
                return [Box(-Half, Half, 0f, Grid)];
            case PieceShape.Window:
                return [Box(-Half, Half, 0f, 1f), Box(-Half, -0.5f, 1f, 2.2f), Box(0.5f, Half, 1f, 2.2f), Box(-Half, Half, 2.2f, Grid)];
            case PieceShape.Doorway:
                return [Box(-Half, -door, 0f, Grid), Box(door, Half, 0f, Grid), Box(-door, door, DoorHeight, Grid)];
            case PieceShape.Door:
                // It turns around its -X side, and swings toward +Z.
                return [open ? Box(-door, -door + 0.1f, 0f, DoorHeight, door + 0.05f, DoorWidth) : Box(-door, door, 0f, DoorHeight, 0f, 0.1f)];
            case PieceShape.Stairs:
            case PieceShape.Roof:
                // A ramp whose upper side runs from the bottom at +Z to the top at -Z.
                float thick = shape == PieceShape.Roof ? Thick : 0.35f;
                var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4f);
                return [new SolidBox(new Vector3(0f, Half, 0f) - Vector3.Transform(Vector3.UnitY, tilt) * (thick / 2f), new Vector3(Grid, thick, Grid * MathF.Sqrt(2f)), tilt)];
            case PieceShape.Gable:
                // A triangle that is highest at +X, in strips that stay below the slope
                const int strips = 6;
                var all = new SolidBox[strips - 1];
                for (int i = 1; i < strips; i++)
                    all[i - 1] = Box(-Half + i * Grid / strips, -Half + (i + 1) * Grid / strips, 0f, i * Grid / strips);
                return all;
            case PieceShape.Pillar:
                return [Box(-Thick, Thick, 0f, Grid, 0f, 2f * Thick)];
            case PieceShape.Chest:
            case PieceShape.Bed:
                return [new SolidBox(Middle(shape), shape == PieceShape.Bed ? BedSize : ChestSize, Quaternion.Identity)];
            default:
                return [];
        }
    }
}
