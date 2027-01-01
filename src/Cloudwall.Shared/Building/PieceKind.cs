using System.Numerics;
using System.Text.Json.Serialization;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Building;

public enum PieceShape : byte { Foundation, Floor, Wall, Window, Doorway, Door, Stairs, Roof, Gable, Pillar, Chest, Hatch, Bed, Keel, Balloon, Sail, Engine, Helm, Post, Cannon, Prow, WideProw, GreatProw, HalfProw, HalfWideProw, HalfGreatProw, HalfWall, MastSail, Ballista, QuarterWall, TopSail, GreatSail, LateenSail, GaffSail, BattenSail, JibSail, TallSail,
    /// <summary>Hangs on the tip of a bow. Its turn is not a direction, but how many cells wide that bow is, less one.</summary>
    Figurehead }

public enum PieceMaterial : byte { Wood, Stone }

/// <summary>Something that can be built, made from the item of the same kind.</summary>
/// <param name="Index">Its place in the list. Used on the network, but never in saves.</param>
/// <param name="OnLand">Whether it can be part of a house, and of a ship.</param>
/// <param name="Lift">How many kilograms a balloon carries.</param>
/// <param name="Push">How hard a sail or an engine pushes. With as much as the ship weighs in tons, it reaches half of the top speed.</param>
/// <param name="Look">For chests, which of them it is.</param>
/// <param name="Like">For what is only found: the plain piece that can stand in for it, and that repairs go by. Null if there is none.</param>
public sealed record PieceKind(byte Index, ItemKind Item, PieceShape Shape, PieceMaterial Material, bool OnLand = true, bool OnShips = false, int Lift = 0, float Push = 0f, PieceKind? Like = null, ChestLook Look = default)
{
    /// <summary>What makes it different from all others, for what was found.</summary>
    public Find Find => Item.Find;
    /// <summary>What anyone could build in its place. Null for a find that nothing stands in for.</summary>
    public PieceKind? Plain => Item.Found ? Like : this;
}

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
    /// <summary>For what is built as a ship. Null for houses.</summary>
    [JsonIgnore]
    public ShipRules? Ship { get; init; }

    public MaterialRules For(PieceMaterial material) => material == PieceMaterial.Stone ? Stone : Wood;
}

/// <summary>Why something can't be built, taken down or used.</summary>
public enum BuildProblem : byte { None, Taken, Unsupported, NeedsDoorway, NeedsFloor, Uneven, Blocked, TooFar, Claimed, NearStart, Full, Private, NotEmpty, NeedsHammer, HandsFull, Soil, TooManyCrops, TreesTooClose, Materials, TooThin, BuiltAbove, NotYours, TunnelsFull, PackFull, NearCave, Littered, TakenBed, JustHit, NotHere, NearArrivals, OnlyOnShips, NotOnShips, ShipTooLarge, OneHelm, FirstKeel, TooManyShips, HelmTaken, OnlyFuel, NoShore, OwnShip, Crewed, NeedsMast, NeedsTallMast, NeedsProw, OneFigurehead, NeedsSky, Moves, NotAboard }

/// <summary>Which place in a building's grid something takes. Only one thing fits in each.</summary>
public enum SlotKind : byte { Cell, Edge, Volume, Corner, Door, Against, Mast, Bow }

public readonly record struct Slot(SlotKind Kind, int X, int Level, int Z, int Side = 0);

/// <summary>Where a piece is in the grid of its building, and how it is turned.</summary>
/// <param name="Turn">
/// For stairs and roofs, which way they rise, and for chests, which side they stand against: 0 is -Z, which is ahead on ships, 1 is -X, 2 is +Z
/// and 3 is +X. For anything on an edge, the lowest bit says which edge (0 is -Z, 1 is -X) and the next flips it around.
/// Masts and what hangs on them can stand on nine points of a cell. For those, 4 times <see cref="Spot"/> is added.
/// </param>
public readonly record struct Place(int X, int Level, int Z, int Turn = 0)
{
    public const int MaxCell = 60, MaxLevel = 20;
    /// <summary>Only for stairs, which can lead up from the ground to a foundation.</summary>
    public const int Below = -1;

    /// <summary>How many points there are in each cell that the next ones don't have too: its corner, the middle of its edges at -Z and at -X, and its own middle.</summary>
    public const int Spots = 4;
    /// <summary>Which of those points something upright stands on, in the order above.</summary>
    public int Spot => Turn >> 2;
    /// <summary>Which way it looks, without its point.</summary>
    public int Facing => Turn & 3;

    public bool InRange => Math.Abs(X) <= MaxCell && Math.Abs(Z) <= MaxCell && Level is >= Below and <= MaxLevel && Turn is >= 0 and < 4 * Spots;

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
    public static readonly Vector3 ChestSize = new(1.2f, 0.8f, 0.6f), BedSize = new(2f, 0.5f, 0.9f), HelmSize = new(0.8f, 1.1f, 0.4f), EngineSize = new(1.4f, 1.2f, 1.4f), PostSize = new(0.45f, 1.5f, 0.45f), CannonSize = new(1f, 1.2f, 1.2f), BallistaSize = new(1f, 0.8f, 1.2f);
    /// <summary>How thick a keel is, and how far the beam below it reaches down.</summary>
    /// <summary>How large the part of a figurehead is that anyone runs into, and how high above the deck its middle is.</summary>
    public static readonly Vector3 FigureSize = new(0.7f, 1.2f, 1.3f);
    public const float FigureHeight = 0.7f;
    public const float KeelThick = 0.4f, KeelDepth = 0.9f;
    public const float BalloonWidth = 2.5f;
    /// <summary>How high half a wall is, and how wide a sail on a mast.</summary>
    public const float HalfHeight = Grid / 2f, SailWidth = 5.7f;
    private const float Half = Grid / 2f;

    public static bool OnEdge(PieceShape shape) => shape is PieceShape.Wall or PieceShape.Window or PieceShape.Doorway or PieceShape.Gable or PieceShape.Door || IsLow(shape);

    /// <summary>Whether it is a wall that people see and shoot over, and that holds up nothing.</summary>
    public static bool IsLow(PieceShape shape) => shape is PieceShape.HalfWall or PieceShape.QuarterWall;

    /// <summary>How high a wall is.</summary>
    public static float WallHeight(PieceShape shape) => shape switch { PieceShape.HalfWall => HalfHeight, PieceShape.QuarterWall => HalfHeight / 2f, _ => Grid };

    /// <summary>Whether it stands on a floor, against one of its sides.</summary>
    public static bool OnFloor(PieceShape shape) => shape is PieceShape.Chest or PieceShape.Bed or PieceShape.Helm or PieceShape.Cannon or PieceShape.Ballista;

    /// <summary>Whether someone aims and fires it from beside it.</summary>
    public static bool IsGun(PieceShape shape) => shape is PieceShape.Cannon or PieceShape.Ballista;

    /// <summary>Whether it stands in the middle of a floor, and on nothing else.</summary>
    public static bool MidFloor(PieceShape shape) => shape is PieceShape.Sail or PieceShape.Engine or PieceShape.Post;

    public static bool IsSail(PieceShape shape) => shape == PieceShape.Sail || OnMast(shape);
    /// <summary>Whether it is a sail that hangs on a pillar.</summary>
    public static bool OnMast(PieceShape shape) => shape is PieceShape.MastSail or (>= PieceShape.TopSail and <= PieceShape.TallSail);
    /// <summary>Whether it hangs from one pillar and also takes up the one below.</summary>
    public static bool TwoHigh(PieceShape shape) => shape is PieceShape.GreatSail or PieceShape.TallSail;
    /// <summary>Whether it is on one of the nine points of a cell: a corner, the middle of an edge or its own middle.</summary>
    public static bool OnPoint(PieceShape shape) => shape == PieceShape.Pillar || OnMast(shape);
    /// <summary>Whether a piece of this shape can be turned like that.</summary>
    public static bool MayTurn(PieceShape shape, int turn) => OnPoint(shape) ? OnMast(shape) || (turn & 3) == 0 : turn <= (Turns(shape) ? 3 : 0);

    /// <summary>Whether people see past it, so that whoever looks into it isn't stopped by it.</summary>
    public static bool SeenPast(PieceShape shape) => OnFloor(shape) || shape is PieceShape.Engine or PieceShape.Post;

    /// <summary>Whether turning it makes any difference.</summary>
    public static bool Turns(PieceShape shape) => OnEdge(shape) || shape is PieceShape.Stairs or PieceShape.Roof or PieceShape.Chest or PieceShape.Bed or PieceShape.Cannon or PieceShape.Ballista or PieceShape.Figurehead || OnMast(shape) || Prow.Is(shape);

    /// <summary>What part of the grid a piece takes up on the map, from the first line of it to the last.</summary>
    public static (int X0, int X1, int Z0, int Z1) SpanOf(PieceShape shape, in Place p) => OnPoint(shape) ? (p.X, p.X + (p.Spot & 1), p.Z, p.Z + (p.Spot >> 1))
        : Prow.Is(shape) && Prow.CellsOf(shape, p).Last() is var last ? (Math.Min(p.X, last.X), Math.Max(p.X, last.X) + 1, Math.Min(p.Z, last.Z), Math.Max(p.Z, last.Z) + 1)
        : !OnEdge(shape) ? (p.X, p.X + 1, p.Z, p.Z + 1) : (p.Turn & 1) == 0 ? (p.X, p.X + 1, p.Z, p.Z) : (p.X, p.X, p.Z, p.Z + 1);

    public static Slot SlotOf(PieceShape shape, in Place p) => shape switch
    {
        PieceShape.Figurehead => new Slot(SlotKind.Bow, p.X, p.Level, p.Z),
        PieceShape.Foundation or PieceShape.Floor or PieceShape.Keel => new Slot(SlotKind.Cell, p.X, p.Level, p.Z),
        PieceShape.Stairs or PieceShape.Roof or PieceShape.Balloon or PieceShape.Sail or PieceShape.Engine or PieceShape.Post => new Slot(SlotKind.Volume, p.X, p.Level, p.Z),
        _ when Prow.Is(shape) => new Slot(SlotKind.Cell, p.X, p.Level, p.Z),
        _ when OnMast(shape) => new Slot(SlotKind.Mast, p.X, p.Level, p.Z, p.Spot),
        PieceShape.Pillar => new Slot(SlotKind.Corner, p.X, p.Level, p.Z, p.Spot),
        PieceShape.Chest or PieceShape.Bed or PieceShape.Helm or PieceShape.Cannon or PieceShape.Ballista => new Slot(SlotKind.Against, p.X, p.Level, p.Z, p.Turn),
        PieceShape.Door => new Slot(SlotKind.Door, p.X, p.Level, p.Z, p.Turn & 1),
        _ => new Slot(SlotKind.Edge, p.X, p.Level, p.Z, p.Turn & 1),
    };

    /// <summary>Where the piece's own middle bottom is within its building, and how it is turned there.</summary>
    public static (Vector3 At, Quaternion Turn) Pose(PieceShape shape, in Place p)
    {
        Vector3 corner = new(p.X * Grid, p.Level * Grid, p.Z * Grid);
        if (OnPoint(shape))
            return (corner + new Vector3(p.Spot & 1, 0f, p.Spot >> 1) * Half, Yaw(p.Facing));
        // At the tip of the bow, which is above the middle of all its cells
        if (shape == PieceShape.Figurehead)
            return (corner + new Vector3(Half * (p.Turn + 1), 0f, 0f), Quaternion.Identity);
        if (OnEdge(shape))
            return (corner + ((p.Turn & 1) == 0 ? new Vector3(Half, 0f, 0f) : new Vector3(0f, 0f, Half)), Yaw((p.Turn & 1) + (p.Turn & 2)));
        // In the middle of all its cells
        var (x, z) = Prow.Is(shape) ? Prow.Along(p.Turn) : default;
        return (corner + new Vector3(Half, 0f, Half) + new Vector3(x, 0f, z) * (Half * Math.Max(0, Prow.Wide(shape) - 1)), Yaw(p.Turn));
    }

    private static Quaternion Yaw(int quarters) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, quarters * MathF.PI / 2f);

    /// <summary>The point that is closest to where someone looks when they mean this piece.</summary>
    public static Vector3 Middle(PieceShape shape) => shape switch
    {
        PieceShape.Foundation or PieceShape.Floor or PieceShape.Keel => Vector3.Zero,
        _ when Prow.Is(shape) => Vector3.Zero,
        PieceShape.HalfWall or PieceShape.QuarterWall => new Vector3(0f, WallHeight(shape) / 2f, 0f),
        PieceShape.Figurehead => new Vector3(0f, FigureHeight, -FigureSize.Z / 2f),
        PieceShape.Helm => new Vector3(0f, HelmSize.Y / 2f, -Half + HelmSize.Z / 2f + 0.3f),
        PieceShape.Cannon => new Vector3(0f, CannonSize.Y / 2f, -Half + CannonSize.Z / 2f + 0.15f),
        PieceShape.Ballista => new Vector3(0f, BallistaSize.Y / 2f, -Half + BallistaSize.Z / 2f + 0.15f),
        PieceShape.Engine => new Vector3(0f, EngineSize.Y / 2f, 0f),
        PieceShape.Post => new Vector3(0f, PostSize.Y / 2f, 0f),
        PieceShape.Chest => new Vector3(0f, ChestSize.Y / 2f, -Half + ChestSize.Z / 2f + 0.15f),
        PieceShape.Bed => new Vector3(0f, BedSize.Y / 2f, -Half + BedSize.Z / 2f + 0.15f),
        PieceShape.Door => new Vector3(0f, DoorHeight / 2f, 0f),
        _ => new Vector3(0f, Half, 0f),
    };

    /// <summary>Both ends of the pole that a sail hangs from which stands along the ship, the lower one first.</summary>
    public static (Vector3 From, Vector3 To) YardOf(PieceShape shape) => shape switch
    {
        PieceShape.LateenSail => (new(-0.28f, 1f, -2.8f), new(-0.28f, 3.9f, 1.9f)),
        PieceShape.GaffSail => (new(0f, 2.35f, 0.2f), new(0f, 3.5f, 2.5f)),
        _ => (new(-0.28f, 2.3f, -0.9f), new(-0.28f, 3.4f, 2.1f)),
    };

    /// <summary>The solid parts, measured from the piece's own middle bottom.</summary>
    /// <param name="open">For doors.</param>
    /// <param name="shallow">For foundations over a cellar, and the lowest ends of ships.</param>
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
            case PieceShape.Keel:
                return [Box(-Half, Half, -KeelThick, 0f, 0f, Grid), Box(-0.3f, 0.3f, -KeelDepth, -KeelThick, 0f, Grid)];
            case PieceShape.Balloon:
                // Above where its rope is tied
                const float wide = BalloonWidth / 2f, slim = wide * 0.7f, middle = Balloons.Reach;
                return [Box(-wide, wide, middle - 0.8f, middle + 0.8f, 0f, BalloonWidth), Box(-slim, slim, middle - Balloons.Below, middle + Balloons.Below, 0f, 2f * slim)];
            case PieceShape.Sail:
                // Nobody is stopped by the cloth.
                return [Box(-0.12f, 0.12f, 0f, Grid, 0f, 0.24f)];
            case PieceShape.Engine:
                return [new SolidBox(Middle(shape), EngineSize, Quaternion.Identity), Box(-0.2f, 0.2f, EngineSize.Y, 2.4f, -0.4f, 0.4f)];
            case PieceShape.Figurehead:
                return [new SolidBox(Middle(shape), FigureSize, Quaternion.Identity)];
            case PieceShape.Helm:
                return [new SolidBox(Middle(shape), HelmSize, Quaternion.Identity)];
            case PieceShape.Cannon:
                return [new SolidBox(Middle(shape), CannonSize, Quaternion.Identity)];
            case PieceShape.Ballista:
                // Only what it stands on, so that its bolts don't begin in there
                return [new SolidBox(Middle(shape), BallistaSize, Quaternion.Identity)];
            case PieceShape.Post:
                return [new SolidBox(Middle(shape), PostSize, Quaternion.Identity)];
            case PieceShape.Chest:
            case PieceShape.Bed:
                return [new SolidBox(Middle(shape), shape == PieceShape.Bed ? BedSize : ChestSize, Quaternion.Identity)];
            case PieceShape.HalfWall:
            case PieceShape.QuarterWall:
                return [Box(-Half, Half, 0f, WallHeight(shape))];
            // Of sails only the pole that they hang from, high above everyone. None may reach further than a cell from its mast.
            case PieceShape.MastSail:
            case PieceShape.GreatSail:
                return [Box(-SailWidth / 2f, SailWidth / 2f, 2.72f, 2.88f, -0.3f, 0.16f)];
            case PieceShape.TopSail:
                return [Box(-1.2f, 1.2f, 2.72f, 2.88f, -0.3f, 0.16f)];
            case PieceShape.LateenSail:
            case PieceShape.GaffSail:
            case PieceShape.BattenSail:
                var (from, to) = YardOf(shape);
                from = Vector3.Lerp(from, to, Math.Clamp((2.2f - from.Y) / (to.Y - from.Y), 0f, 1f));
                return [new SolidBox((from + to) / 2f, new Vector3(0.16f, 0.16f, Vector3.Distance(from, to)), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Atan2(from.Y - to.Y, to.Z - from.Z)))];
            case PieceShape.TallSail:
                return [Box(-0.08f, 0.08f, 2.72f, 2.88f, 0.4f, 0.4f)];
            case PieceShape.JibSail:
                return [Box(-0.08f, 0.08f, 2.72f, 2.88f, -0.45f, 0.6f)];
            default:
                return Prow.Is(shape) ? Prow.Boxes(shape, shallow) : [];
        }
    }
}
