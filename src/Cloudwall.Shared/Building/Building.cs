using System.Numerics;
using System.Runtime.InteropServices;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Building;

/// <summary>One built piece.</summary>
public sealed class Piece(uint id, PieceKind kind, Place at)
{
    public uint Id { get; } = id;
    public PieceKind Kind { get; } = kind;
    public PieceShape Shape => Kind.Shape;
    public Place At { get; } = at;
    /// <summary>For doors.</summary>
    public bool Open { get; set; }
    /// <summary>For foundations over a cellar, which mustn't reach into it.</summary>
    public bool Shallow { get => field || Prow.Low(Shape, At); init; }
    /// <summary>How firmly it is held up, from 100 on the ground. Set by its building.</summary>
    public int Strength { get; internal set; }
    /// <summary>What holds it up best, or null if it stands on the ground.</summary>
    internal Piece? Support;

    /// <summary>What it is as an item again.</summary>
    public ItemStack Stack => new(Kind.Item.Index, 1, Find: Kind.Find);

    public void Write(PacketWriter w)
    {
        w.VarUInt(Id);
        w.Byte(Kind.Index);
        w.Byte((byte)(At.Facing | (Open ? 4 : 0) | (Shallow ? 8 : 0) | At.Spot << 4 | (Kind.Find.Made ? 64 : 0)));
        At.Write(w);
        if (Kind.Find.Made)
            Kind.Find.Write(w);
    }

    /// <summary>Returns null if the message is damaged.</summary>
    public static Piece? Read(ref PacketReader r, GameData data)
    {
        uint id = r.VarUInt();
        byte kind = r.Byte(), flags = r.Byte();
        var at = Place.Read(ref r, flags & 3 | (flags >> 4 & 3) << 2);
        var find = (flags & 64) != 0 ? Find.Read(ref r) : default;
        if (r.Failed || kind >= data.Pieces.Count || !at.InRange || find.Made && !find.Fine || !PieceForm.MayTurn(data.Pieces[kind].Shape, at.Turn))
            return null;
        var its = data.Pieces[kind];
        return (find.Made ? data.PieceOf(new ItemStack(its.Item.Index, 1, Find: find)) : its) is not { } what ? null : new Piece(id, what, at) { Open = (flags & 4) != 0, Shallow = (flags & 8) != 0 };
    }
}

/// <summary>
/// Pieces on one grid, which can lie at any angle in the world. Knows what holds what up: strength comes from the ground
/// and gets less with every piece on the way.
/// </summary>
public sealed partial class Building(uint id, Vector3 origin, float yaw, BuildRules rules)
{
    public const int MaxPieces = 4000;
    private const int Ground = 100;

    /// <summary>A line along the edge of a floor, a corner of the grid, or the middle of a cell. Pieces that share one can hold each other.</summary>
    /// <param name="Side">For an edge, 0 along X and 1 along Z. For points, 0 for a corner and <see cref="Middling"/> for the middle.</param>
    private readonly record struct Joint(bool Corner, int X, int Level, int Z, int Side);
    private const int Middling = 3;
    /// <summary>Which part of a piece is at a joint.</summary>
    private enum Part : byte { Bottom, Level, Top }

    private readonly Dictionary<Slot, Piece> _slots = [];
    /// <summary>What fills more than one cell, in all of them but its first.</summary>
    private readonly Dictionary<Slot, Piece> _wide = [];
    private readonly Dictionary<Joint, List<(Piece Piece, Part Part)>> _joints = [];
    private readonly Dictionary<(int X, int Z), List<Piece>> _columns = [];

    public uint Id { get; } = id;
    /// <summary>The corner of cell 0, 0 at level 0.</summary>
    public Vector3 Origin { get; private set; } = origin;
    private int _highest;
    /// <summary>How high its roof can reach at most.</summary>
    public float Top => Origin.Y + (_highest + 1) * PieceForm.Grid;

    /// <summary>Moves all of it up or down.</summary>
    internal void Lift(float up)
    {
        var by = new Vector3(0f, up, 0f);
        (Origin, Middle, _balloons) = (Origin + by, Middle + by, null);
    }
    public float Yaw { get; } = yaw;
    public Quaternion Turn { get; } = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    public IReadOnlyCollection<Piece> Pieces => _slots.Values;
    /// <summary>Everything is within this distance of <see cref="Middle"/>, on the map. Only ever grows.</summary>
    public float Reach { get; private set; }
    public Vector3 Middle { get; private set; } = origin;
    private int _minX = int.MaxValue, _minZ = int.MaxValue, _maxX = int.MinValue, _maxZ = int.MinValue;

    public Vector3 ToWorld(Vector3 local) => Origin + Vector3.Transform(local, Turn);
    public Vector3 ToLocal(Vector3 world) => Vector3.Transform(world - Origin, Quaternion.Conjugate(Turn));
    public static int CellOf(float local) => (int)MathF.Floor(local / PieceForm.Grid);

    public Piece? At(in Slot slot) => _slots.GetValueOrDefault(slot) ?? _wide.GetValueOrDefault(slot);
    /// <summary>What someone can stand on there and build on.</summary>
    private Piece? FloorAt(int x, int level, int z) => At(new Slot(SlotKind.Cell, x, level, z)) is { } floor && !Prow.Is(floor.Shape) ? floor : null;

    public (Vector3 At, Quaternion Turn) PoseOf(PieceShape shape, in Place place)
    {
        var (at, turn) = PieceForm.Pose(shape, place);
        return (ToWorld(at), Quaternion.Normalize(Turn * turn));
    }

    /// <summary>Where someone looks when they mean this piece.</summary>
    public Vector3 MiddleOf(PieceShape shape, in Place place)
    {
        var (at, turn) = PoseOf(shape, place);
        return at + Vector3.Transform(PieceForm.Middle(shape), turn);
    }

    /// <summary>The solid parts of a piece in the world.</summary>
    public SolidBox[] BoxesOf(PieceShape shape, Place place, bool open = false, bool shallow = false)
    {
        var (at, turn) = PoseOf(shape, place);
        return [.. PieceForm.Boxes(shape, open, shallow || Prow.Low(shape, place)).Select(b => b.Within(at, turn))];
    }

    public SolidBox[] BoxesOf(Piece p)
    {
        var (at, turn) = PoseOf(p);
        return [.. PieceForm.Boxes(p.Shape, p.Open, p.Shallow).Select(b => b.Within(at, turn))];
    }

    /// <summary>Pieces in the columns of cells around a point, somewhat more than asked for.</summary>
    public IEnumerable<Piece> Around(Vector3 world, float radius)
    {
        foreach (var piece in Standing(world, radius))
            if (piece.Shape != PieceShape.Balloon)
                yield return piece;
        // They may float over other cells than their own.
        if (_balloonsHere > 0)
            foreach (var (id, (_, middle)) in Floating)
                if (Vector3.Distance(middle, world) < radius + PieceForm.Grid)
                    yield return _afloat[id];
    }

    /// <summary>The same by the cells that pieces were built in.</summary>
    private IEnumerable<Piece> Standing(Vector3 world, float radius)
    {
        Vector3 local = ToLocal(world);
        int x0 = Math.Max(_minX, CellOf(local.X - radius) - 1), x1 = Math.Min(_maxX, CellOf(local.X + radius) + 1);
        int z0 = Math.Max(_minZ, CellOf(local.Z - radius) - 1), z1 = Math.Min(_maxZ, CellOf(local.Z + radius) + 1);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (_columns.TryGetValue((x, z), out var column))
                    foreach (var piece in column)
                        // What fills several cells is in the columns of all of them.
                        if (!Prow.Is(piece.Shape) || Prow.CellsOf(piece.Shape, piece.At).First(c => c.X >= x0 && c.X <= x1 && c.Z >= z0 && c.Z <= z1) is var first && first.X == x && first.Z == z)
                            yield return piece;
    }

    /// <summary>Whether there is a floor or roof somewhere above a piece. For one between cells, over any of them is enough.</summary>
    public bool Roofed(Piece piece)
    {
        var p = piece.At;
        bool edge = PieceForm.OnEdge(piece.Shape), point = PieceForm.OnPoint(piece.Shape);
        // Whether it is on the line between this cell and the one at -X, and the one at -Z
        bool x = point ? (p.Spot & 1) == 0 : edge && (p.Turn & 1) == 1, z = point ? p.Spot >> 1 == 0 : edge && (p.Turn & 1) == 0;
        return Over(p.X, p.Z) || x && Over(p.X - 1, p.Z) || z && Over(p.X, p.Z - 1) || x && z && Over(p.X - 1, p.Z - 1);

        bool Over(int x, int z)
        {
            foreach (var other in _columns.GetValueOrDefault((x, z)) ?? [])
                if (other != piece && (other.Shape == PieceShape.Floor && other.At.Level > p.Level || other.Shape == PieceShape.Roof && other.At.Level >= p.Level))
                    return true;
            return false;
        }
    }

    /// <summary>Foundations that hold up nothing, and nor does any that is joined to them edge to edge.</summary>
    public HashSet<Piece> BareFoundations()
    {
        var bare = _slots.Values.Where(p => p.Shape == PieceShape.Foundation).ToHashSet();
        var queue = new Queue<Piece>(bare.Where(f => Beside(f).Any(p => p.Shape != PieceShape.Foundation)));
        foreach (var used in queue)
            bare.Remove(used);
        while (queue.TryDequeue(out var next))
            foreach (var (x, z) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                if (At(new Slot(SlotKind.Cell, next.At.X + x, 0, next.At.Z + z)) is { Shape: PieceShape.Foundation } beside && bare.Remove(beside))
                    queue.Enqueue(beside);
        return bare;
    }

    /// <summary>Which part of the grid is built on, from the first line of it to the last. Worked out anew each time.</summary>
    public (int X0, int X1, int Z0, int Z1) Span()
    {
        if (_slots.Count == 0)
            return default;
        var all = (X0: int.MaxValue, X1: int.MinValue, Z0: int.MaxValue, Z1: int.MinValue);
        foreach (var piece in _slots.Values)
            all = Both(all, PieceForm.SpanOf(piece.Shape, piece.At));
        return all;
    }

    private static (int X0, int X1, int Z0, int Z1) Both((int X0, int X1, int Z0, int Z1) a, (int X0, int X1, int Z0, int Z1) b) =>
        (Math.Min(a.X0, b.X0), Math.Max(a.X1, b.X1), Math.Min(a.Z0, b.Z0), Math.Max(a.Z1, b.Z1));

    // --- What fits ------------------------------------------------------------------------------

    /// <summary>Whether a ship may have this piece there. Everything on one starts from its first keel, in the cell at 0, 0.</summary>
    private BuildProblem FitsShip(ShipRules ship, PieceKind kind, in Place p)
    {
        if (!kind.OnShips)
            return BuildProblem.NotOnShips;
        // The largest ship can still have a figurehead.
        if (_slots.Count >= ship.Pieces && kind.Shape != PieceShape.Figurehead)
            return BuildProblem.Full;
        var span = PieceForm.SpanOf(kind.Shape, p);
        var (x0, x1, z0, z1) = _slots.Count == 0 ? span : Both(Span(), span);
        if (p.Level < 0 || p.Level >= ship.High || x1 - x0 > ship.Wide || z1 - z0 > ship.Long)
            return BuildProblem.ShipTooLarge;
        return kind.Shape == PieceShape.Helm && _slots.Values.Any(o => o.Shape == PieceShape.Helm) ? BuildProblem.OneHelm
            : kind.Shape == PieceShape.Figurehead && _slots.Values.Any(o => o.Shape == PieceShape.Figurehead) ? BuildProblem.OneFigurehead : BuildProblem.None;
    }

    /// <summary>Whether two things in one cell would run into each other.</summary>
    private bool Meets(PieceShape shape, in Place at, Piece other)
    {
        var theirs = BoxesOf(other);
        return Array.Exists(BoxesOf(shape, at), box => Array.Exists(theirs, o => box.Overlaps(o, 0.02f)));
    }

    /// <summary>Large sails also hang beside the pillar below their own, where there must be neither another sail nor a deck between the two.</summary>
    private BuildProblem FitsTall(PieceShape shape, in Place p)
    {
        if (!_slots.ContainsKey(new Slot(SlotKind.Corner, p.X, p.Level - 1, p.Z, p.Spot)))
            return BuildProblem.NeedsTallMast;
        if (_slots.ContainsKey(new Slot(SlotKind.Mast, p.X, p.Level - 1, p.Z, p.Spot)))
            return BuildProblem.Taken;
        var (mast, turn) = PieceForm.Pose(shape, p);
        foreach (var there in shape == PieceShape.GreatSail ? new[] { new Vector3(-1f, 0f, -0.7f), new Vector3(1f, 0f, -0.7f) } : [new(-0.1f, 0f, 0.7f), new(0.1f, 0f, 0.7f)])
            if (mast + Vector3.Transform(there, turn) is var at && FloorAt(CellOf(at.X), p.Level, CellOf(at.Z)) != null)
                return BuildProblem.Taken;
        return BuildProblem.None;
    }

    /// <summary>Whether a pillar that is not on a corner is in the way of something, either in its cell or on its edge.</summary>
    private bool Cramps(in Place pillar, PieceShape shape, in Place at)
    {
        switch (shape)
        {
            case PieceShape.Doorway or PieceShape.Window:
                return true;
            case PieceShape.Balloon:
                // It only keeps out of the way of what its own rope would go through.
                return pillar.Spot == Middling;
            case PieceShape.Cannon or PieceShape.Ballista when pillar.Spot != Middling && PieceForm.SlotOf(PieceShape.Wall, at with { Turn = pillar.Spot - 1 }) is var edge
                && (edge.X, edge.Z) == (pillar.X, pillar.Z) && (at.Turn & 1) == edge.Side && at.Turn < 2:
                return true;
        }
        var post = BoxesOf(PieceShape.Pillar, pillar)[0];
        return pillar.Spot == Middling && !PieceForm.OnFloor(shape) || Array.Exists(BoxesOf(shape, at), box => box.Overlaps(post, 0.06f));
    }

    /// <summary>Whether anything is in the way of a new pillar there.</summary>
    private bool CrampsAny(in Place p)
    {
        if (p.Spot == 0)
            return false;
        if (p.Spot != Middling && At(new Slot(SlotKind.Edge, p.X, p.Level, p.Z, p.Spot - 1)) is { } wall && wall.Shape is PieceShape.Doorway or PieceShape.Window)
            return true;
        for (int i = 0; i < (p.Spot == Middling ? 1 : 2); i++)
        {
            int x = p.X - (p.Spot == 2 ? i : 0), z = p.Z - (p.Spot == 1 ? i : 0);
            if (At(new Slot(SlotKind.Volume, x, p.Level, z)) is { } inside && Cramps(p, inside.Shape, inside.At))
                return true;
            for (int side = 0; side < 4; side++)
                if (At(new Slot(SlotKind.Against, x, p.Level, z, side)) is { } beside && Cramps(p, beside.Shape, beside.At))
                    return true;
        }
        return false;
    }

    /// <summary>Whether a pillar that is not on a corner is in the way of something new.</summary>
    private bool CrampedByAny(PieceShape shape, in Place p)
    {
        if (shape is PieceShape.Doorway or PieceShape.Window)
            return Stands(p.X, p.Z, (p.Turn & 1) + 1, p.Level);
        if (!PieceForm.OnFloor(shape) && !PieceForm.MidFloor(shape) && shape is not (PieceShape.Stairs or PieceShape.Roof or PieceShape.Balloon))
            return false;
        foreach (var (x, z, spot) in ((int, int, int)[])[(p.X, p.Z, Middling), (p.X, p.Z, 1), (p.X, p.Z + 1, 1), (p.X, p.Z, 2), (p.X + 1, p.Z, 2)])
            if (Stands(x, z, spot, p.Level) && Cramps(new Place(x, p.Level, z, spot * 4), shape, p))
                return true;
        return false;

        bool Stands(int x, int z, int spot, int level) => _slots.ContainsKey(new Slot(SlotKind.Corner, x, level, z, spot));
    }

    /// <summary>Whether the grid has room for a piece and something to hold it up. Says nothing about the world around it.</summary>
    public BuildProblem Fits(PieceKind kind, in Place p)
    {
        if (rules.Ship == null && !kind.OnLand)
            return BuildProblem.OnlyOnShips;
        if (rules.Ship is { } ship && FitsShip(ship, kind, p) is not BuildProblem.None and var wrong)
            return wrong;
        if (!Prow.CellsOf(kind.Shape, p).All(c => c.InRange) || (kind.Shape is PieceShape.Foundation or PieceShape.Keel && p.Level != 0) || (p.Level < 0 && kind.Shape != PieceShape.Stairs) || !PieceForm.MayTurn(kind.Shape, p.Turn) || kind.Shape == PieceShape.Hatch)
            return BuildProblem.Uneven;
        if (_slots.Count >= MaxPieces)
            return BuildProblem.Full;
        var slot = PieceForm.SlotOf(kind.Shape, p);
        // Stairs need the way up to stay open.
        bool stairsBelow = slot.Kind == SlotKind.Cell && At(new Slot(SlotKind.Volume, p.X, p.Level - 1, p.Z))?.Shape == PieceShape.Stairs;
        bool floorAbove = kind.Shape == PieceShape.Stairs && At(new Slot(SlotKind.Cell, p.X, p.Level + 1, p.Z)) != null;
        bool balloonInTheWay = kind.Shape == PieceShape.Balloon && At(slot with { Level = p.Level - 1 })?.Shape == PieceShape.Stairs
            || kind.Shape == PieceShape.Stairs && At(slot with { Level = p.Level + 1 })?.Shape == PieceShape.Balloon;
        if (Prow.Is(kind.Shape))
            foreach (var cell in Prow.CellsOf(kind.Shape, p))
                if (At(new Slot(SlotKind.Cell, cell.X, cell.Level, cell.Z)) != null || At(new Slot(SlotKind.Volume, cell.X, cell.Level - 1, cell.Z))?.Shape == PieceShape.Stairs)
                    return BuildProblem.Taken;
        if (At(slot) != null || stairsBelow || floorAbove || balloonInTheWay)
            return BuildProblem.Taken;
        if (kind.Shape == PieceShape.Pillar ? CrampsAny(p) : CrampedByAny(kind.Shape, p))
            return BuildProblem.Taken;
        if (PieceForm.MidFloor(kind.Shape))
            for (int side = 0; side < 4; side++)
                if (At(new Slot(SlotKind.Against, p.X, p.Level, p.Z, side)) is { } beside && Meets(kind.Shape, p, beside))
                    return BuildProblem.Taken;
        if (PieceForm.MidFloor(kind.Shape) && FloorAt(p.X, p.Level, p.Z) == null)
            return BuildProblem.NeedsFloor;
        if (kind.Shape == PieceShape.Stairs)
            for (int side = 0; side < 4; side++)
                if (_slots.ContainsKey(new Slot(SlotKind.Against, p.X, p.Level, p.Z, side)))
                    return BuildProblem.Taken;
        if (PieceForm.OnFloor(kind.Shape))
        {
            if (At(new Slot(SlotKind.Volume, p.X, p.Level, p.Z)) is { } inside && (inside.Shape == PieceShape.Stairs || inside.Shape != PieceShape.Balloon && (!inside.Kind.OnLand || inside.Shape == PieceShape.Post) && Meets(kind.Shape, p, inside)))
                return BuildProblem.Taken;
            // A bed reaches into the corners, where it could meet what stands against the next side.
            var box = BoxesOf(kind.Shape, p, open: false, shallow: false)[0];
            for (int side = 0; side < 4; side++)
                if (At(new Slot(SlotKind.Against, p.X, p.Level, p.Z, side)) is { } beside && box.Overlaps(BoxesOf(beside)[0], 0.02f))
                    return BuildProblem.Taken;
            return FloorAt(p.X, p.Level, p.Z) == null ? BuildProblem.NeedsFloor : BuildProblem.None;
        }
        if (kind.Shape == PieceShape.Figurehead)
            return ProwOf(p) == null ? BuildProblem.NeedsProw : BuildProblem.None;
        if (PieceForm.OnMast(kind.Shape))
            // Those on masts beside each other make one wide sail.
            return At(slot with { Kind = SlotKind.Corner }) == null ? BuildProblem.NeedsMast
                : PieceForm.TwoHigh(kind.Shape) ? FitsTall(kind.Shape, p)
                : At(slot with { Level = p.Level + 1 }) is { } above && PieceForm.TwoHigh(above.Shape) ? BuildProblem.Taken : BuildProblem.None;
        if (kind.Shape == PieceShape.Door)
            return At(slot with { Kind = SlotKind.Edge })?.Shape != PieceShape.Doorway ? BuildProblem.NeedsDoorway : BuildProblem.None;
        return StrengthFor(kind, p).Strength <= 0 ? BuildProblem.Unsupported : BuildProblem.None;
    }

    /// <summary>The bow that a figurehead there would hang on. Only one that points ahead has a place for it.</summary>
    private Piece? ProwOf(in Place p) => _slots.GetValueOrDefault(new Slot(SlotKind.Cell, p.X, p.Level, p.Z)) is { } prow && Prow.Wide(prow.Shape) == p.Turn + 1 && prow.At.Turn == 0 ? prow : null;

    /// <summary>How strong a piece would be, and what would hold it.</summary>
    public (int Strength, Piece? Support) StrengthFor(PieceKind kind, in Place p)
    {
        switch (kind.Shape)
        {
            case PieceShape.Foundation:
                return (Ground, null);
            case PieceShape.Keel:
                // The first one carries the whole ship, and the others are as strong wherever they are joined to it edge to edge.
                if (p is { X: 0, Z: 0 })
                    return (Ground, null);
                foreach (var (x, z) in Sides)
                    if (At(new Slot(SlotKind.Cell, p.X + x, 0, p.Z + z)) is { Shape: PieceShape.Keel, Strength: > 0 } beside)
                        return (beside.Strength, beside);
                return (0, null);
            case PieceShape.Chest:
            case PieceShape.Bed:
            case PieceShape.Cannon:
            case PieceShape.Ballista:
            case PieceShape.Helm:
            case PieceShape.Sail:
            case PieceShape.Engine:
            case PieceShape.Post:
                return FloorAt(p.X, p.Level, p.Z) is { } floor ? (floor.Strength, floor) : (0, null);
            case PieceShape.Figurehead:
                return ProwOf(p) is { } bow ? (bow.Strength, bow) : (0, null);
            case var sail when PieceForm.OnMast(sail):
                return At(new Slot(SlotKind.Corner, p.X, p.Level, p.Z, p.Spot)) is { } mast ? (mast.Strength, mast) : (0, null);
            case PieceShape.Door:
                return At(new Slot(SlotKind.Edge, p.X, p.Level, p.Z, p.Turn & 1)) is { Shape: PieceShape.Doorway } frame ? (frame.Strength, frame) : (0, null);
        }
        int best = 0;
        Piece? by = null;
        foreach (var (joint, part) in JointsOf(kind.Shape, p))
            foreach (var (other, there) in CollectionsMarshal.AsSpan(_joints.GetValueOrDefault(joint)))
                if (Carries(other, kind) && other.Strength - Loss(kind, part, there) is var strength && strength > best)
                    (best, by) = (strength, other);
        return (best, by);
    }

    private static readonly (int X, int Z)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Stone is too heavy for anything but stone to carry, and nothing can be built on a balloon or on the end of a ship.</summary>
    private static bool Carries(Piece holder, PieceKind kind) => holder.Shape != PieceShape.Balloon && !Prow.Is(holder.Shape) && (kind.Material != PieceMaterial.Stone || holder.Kind.Material == PieceMaterial.Stone);

    private int Loss(PieceKind kind, Part mine, Part theirs)
    {
        var material = rules.For(kind.Material);
        return mine switch
        {
            Part.Top => theirs == Part.Top ? material.Side : material.Hang,
            Part.Bottom => theirs == Part.Bottom ? material.Side : material.Up,
            _ => theirs == Part.Top ? material.Up : material.Side,
        };
    }

    private static IEnumerable<(Joint, Part)> JointsOf(PieceShape shape, Place p)
    {
        static Joint Edge(int x, int level, int z, int side) => new(false, x, level, z, side);
        static Joint Corner(int x, int level, int z) => new(true, x, level, z, 0);
        static Joint Center(int x, int level, int z) => new(true, x, level, z, Middling);
        // One of the nine points. Whatever has an edge there also has the middle of it.
        static Joint Point(in Place p, int level) => p.Spot switch { 0 => Corner(p.X, level, p.Z), Middling => Center(p.X, level, p.Z), var spot => Edge(p.X, level, p.Z, spot - 1) };
        // An edge and both of its corners
        static IEnumerable<(Joint, Part)> Line(int x, int level, int z, int side, Part part) =>
            [(Edge(x, level, z, side), part), (Corner(x, level, z), part), (side == 0 ? Corner(x + 1, level, z) : Corner(x, level, z + 1), part)];
        int side = p.Turn & 1;
        if (Prow.Is(shape))
            // Only the edge behind it, and no corners
            return Prow.CellsOf(shape, p).Select(c => (p.Turn switch { 0 => Edge(c.X, c.Level, c.Z + 1, 0), 1 => Edge(c.X + 1, c.Level, c.Z, 1), _ => Edge(c.X, c.Level, c.Z, side) }, Part.Level));
        switch (shape)
        {
            case PieceShape.Balloon:
                return Line(p.X, p.Level, p.Z, 0, Part.Bottom).Concat(Line(p.X, p.Level, p.Z + 1, 0, Part.Bottom))
                    .Append((Edge(p.X, p.Level, p.Z, 1), Part.Bottom)).Append((Edge(p.X + 1, p.Level, p.Z, 1), Part.Bottom))
                    .Append((Center(p.X, p.Level, p.Z), Part.Bottom));
            case PieceShape.Foundation:
            case PieceShape.Floor:
            case PieceShape.Keel:
                return [
                    (Edge(p.X, p.Level, p.Z, 0), Part.Level), (Edge(p.X, p.Level, p.Z, 1), Part.Level),
                    (Edge(p.X, p.Level, p.Z + 1, 0), Part.Level), (Edge(p.X + 1, p.Level, p.Z, 1), Part.Level),
                    (Corner(p.X, p.Level, p.Z), Part.Level), (Corner(p.X + 1, p.Level, p.Z), Part.Level),
                    (Corner(p.X, p.Level, p.Z + 1), Part.Level), (Corner(p.X + 1, p.Level, p.Z + 1), Part.Level),
                    (Center(p.X, p.Level, p.Z), Part.Level),
                ];
            case PieceShape.Wall:
            case PieceShape.Window:
            case PieceShape.Doorway:
                return Line(p.X, p.Level, p.Z, side, Part.Bottom).Concat(Line(p.X, p.Level + 1, p.Z, side, Part.Top));
            case PieceShape.Gable:
                // Only its high end reaches the level above: +X or, on the other edge, -Z, unless it is flipped.
                bool far = (p.Turn & 2) == 0 == (side == 0);
                var high = !far ? Corner(p.X, p.Level + 1, p.Z) : side == 0 ? Corner(p.X + 1, p.Level + 1, p.Z) : Corner(p.X, p.Level + 1, p.Z + 1);
                return Line(p.X, p.Level, p.Z, side, Part.Bottom).Append((high, Part.Top));
            case PieceShape.Stairs:
            case PieceShape.Roof:
                var near = Line(p.X, p.Level + 1, p.Z, side, Part.Top);
                var away = side == 0 ? Line(p.X, p.Level + 1, p.Z + 1, 0, Part.Top) : Line(p.X + 1, p.Level + 1, p.Z, 1, Part.Top);
                return p.Turn < 2
                    ? near.Concat(side == 0 ? Line(p.X, p.Level, p.Z + 1, 0, Part.Bottom) : Line(p.X + 1, p.Level, p.Z, 1, Part.Bottom))
                    : away.Concat(Line(p.X, p.Level, p.Z, side, Part.Bottom));
            case PieceShape.HalfWall:
            case PieceShape.QuarterWall:
                // It is too low to hold up anything.
                return Line(p.X, p.Level, p.Z, side, Part.Bottom);
            case PieceShape.Pillar:
                return [(Point(p, p.Level), Part.Bottom), (Point(p, p.Level + 1), Part.Top)];
            default:
                return [];
        }
    }

    // --- Changing it ----------------------------------------------------------------------------

    /// <summary>Adds a piece, which may make others stronger. Pieces from saves and messages can come in any order.</summary>
    public bool Add(Piece piece)
    {
        if (Prow.CellsOf(piece.Shape, piece.At).Any(c => At(PieceForm.SlotOf(piece.Shape, c)) != null) || !_slots.TryAdd(PieceForm.SlotOf(piece.Shape, piece.At), piece))
            return false;
        _balloons = null;
        foreach (var at in Prow.CellsOf(piece.Shape, piece.At))
        {
            var cell = (at.X, at.Z);
            if (!_columns.TryGetValue(cell, out var column))
                _columns[cell] = column = [];
            column.Add(piece);
            if (at != piece.At)
                _wide[new Slot(SlotKind.Cell, at.X, at.Level, at.Z)] = piece;
            _highest = Math.Max(_highest, at.Level);
            (_minX, _maxX) = (Math.Min(_minX, at.X), Math.Max(_maxX, at.X));
            (_minZ, _maxZ) = (Math.Min(_minZ, at.Z), Math.Max(_maxZ, at.Z));
        }
        foreach (var (joint, part) in JointsOf(piece.Shape, piece.At))
        {
            if (!_joints.TryGetValue(joint, out var there))
                _joints[joint] = there = [];
            there.Add((piece, part));
        }
        Middle = ToWorld(new Vector3((_minX + _maxX + 1) / 2f, 0f, (_minZ + _maxZ + 1) / 2f) * PieceForm.Grid);
        _balloonsHere += piece.Shape == PieceShape.Balloon ? 1 : 0;
        Reach = new Vector2(_maxX - _minX + 1, _maxZ - _minZ + 1).Length() / 2f * PieceForm.Grid + (_balloonsHere > 0 ? PieceForm.Grid : 0f);
        (piece.Strength, piece.Support) = StrengthFor(piece.Kind, piece.At);
        if (piece.Strength > 0)
            Spread([piece]);
        return true;
    }

    /// <summary>Removes a piece, and everything that nothing holds up any more. Returns those others.</summary>
    public List<Piece> Remove(Piece piece)
    {
        // All of that has to look for something else to stand on.
        var loose = HeldUpBy(piece);
        Detach(piece);
        foreach (var other in loose)
            (other.Strength, other.Support) = (0, null);
        var held = new List<Piece>();
        foreach (var other in loose)
        {
            (other.Strength, other.Support) = StrengthFor(other.Kind, other.At);
            if (other.Strength > 0)
                held.Add(other);
        }
        Spread(held);
        var fallen = loose.Where(p => p.Strength <= 0).OrderBy(p => p.Id).ToList();
        foreach (var other in fallen)
            Detach(other);
        return fallen;
    }

    /// <summary>Everything that a piece holds up, directly or not. Some of it may find other support without it.</summary>
    public HashSet<Piece> HeldUpBy(Piece piece)
    {
        var all = new HashSet<Piece>();
        var queue = new Queue<Piece>([piece]);
        while (queue.TryDequeue(out var below))
            foreach (var other in Beside(below))
                if (other.Support == below && all.Add(other))
                    queue.Enqueue(other);
        return all;
    }

    private void Detach(Piece piece)
    {
        _balloons = null;
        _balloonsHere -= piece.Shape == PieceShape.Balloon ? 1 : 0;
        _slots.Remove(PieceForm.SlotOf(piece.Shape, piece.At));
        foreach (var at in Prow.CellsOf(piece.Shape, piece.At))
        {
            _columns[(at.X, at.Z)].Remove(piece);
            if (at != piece.At)
                _wide.Remove(new Slot(SlotKind.Cell, at.X, at.Level, at.Z));
        }
        foreach (var (joint, _) in JointsOf(piece.Shape, piece.At))
            if (_joints.TryGetValue(joint, out var there))
            {
                there.RemoveAll(t => t.Piece == piece);
                if (there.Count == 0)
                    _joints.Remove(joint);
            }
    }

    /// <summary>Everything that this piece could hold up.</summary>
    private IEnumerable<Piece> Beside(Piece piece)
    {
        foreach (var (joint, _) in JointsOf(piece.Shape, piece.At))
            foreach (var (other, _) in _joints.GetValueOrDefault(joint) ?? [])
                if (other != piece)
                    yield return other;
        var p = piece.At;
        if (piece.Shape is PieceShape.Foundation or PieceShape.Floor or PieceShape.Keel)
        {
            for (int side = 0; side < 4; side++)
                if (At(new Slot(SlotKind.Against, p.X, p.Level, p.Z, side)) is { } chest)
                    yield return chest;
            if (At(new Slot(SlotKind.Volume, p.X, p.Level, p.Z)) is { } middle && PieceForm.MidFloor(middle.Shape))
                yield return middle;
        }
        if (piece.Shape == PieceShape.Doorway && At(new Slot(SlotKind.Door, p.X, p.Level, p.Z, p.Turn & 1)) is { } door)
            yield return door;
        if (Prow.Is(piece.Shape) && At(new Slot(SlotKind.Bow, p.X, p.Level, p.Z)) is { } figure)
            yield return figure;
        if (piece.Shape == PieceShape.Pillar && At(new Slot(SlotKind.Mast, p.X, p.Level, p.Z, p.Spot)) is { } sail)
            yield return sail;
    }

    /// <summary>Passes strength on from these pieces, the strongest first, for as long as it helps anyone.</summary>
    private void Spread(List<Piece> from)
    {
        var queue = new PriorityQueue<Piece, int>(from.Select(p => (p, -p.Strength)));
        while (queue.TryDequeue(out var piece, out int strength))
        {
            if (-strength != piece.Strength)
                continue;
            foreach (var other in Beside(piece).ToList())
            {
                if (other.Shape == PieceShape.Foundation || other.Strength >= piece.Strength)
                    continue;
                var (now, by) = StrengthFor(other.Kind, other.At);
                if (now <= other.Strength)
                    continue;
                (other.Strength, other.Support) = (now, by);
                queue.Enqueue(other, -now);
            }
        }
    }
}
