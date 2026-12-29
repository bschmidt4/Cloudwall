using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Building;

/// <summary>Where a piece would go: in a building that exists, or as the first piece of a new one.</summary>
/// <param name="Building">0 for a new one.</param>
/// <param name="Origin">Where the grid of a new one starts, and its direction.</param>
/// <param name="AtCellar">Whether a new one is lined up with a cellar, so that it can't be turned.</param>
public readonly record struct Site(uint Building, Place At, Vector3 Origin = default, float Yaw = 0f, bool AtCellar = false);

/// <summary>Every building someone knows about. The server has them all, and clients the ones nearby.</summary>
public sealed class BuildingMap(BuildRules rules)
{
    /// <summary>How far away someone can build, measured to the middle of the piece.</summary>
    public const float Reach = 7f;
    /// <summary>The same for ships, whose masts are high.</summary>
    public const float ShipReach = 20f;
    /// <summary>Foundations stick out of the ground at least this much, and at most as deep as they go.</summary>
    private const float LeastAbove = 0.02f;
    private const float FirstAbove = 0.15f;

    private readonly Dictionary<uint, Building> _buildings = [];
    private readonly Dictionary<uint, (Building Building, Piece Piece)> _pieces = [];

    public IReadOnlyDictionary<uint, Building> Buildings => _buildings;
    public int Count => _pieces.Count;
    public BuildRules Rules => rules;

    /// <summary>Raised after a piece appears, changes or disappears.</summary>
    public event Action<Building, Piece>? Added, Changed, Removed;

    public (Building Building, Piece Piece)? Find(uint piece) => _pieces.TryGetValue(piece, out var it) ? it : null;

    /// <summary>Raised after the ground lifted a whole building.</summary>
    public event Action<Building>? Lifted;

    /// <summary>Moves a building up with the ground below it.</summary>
    public void Lift(uint id, float up)
    {
        if (up == 0f || !_buildings.TryGetValue(id, out var building))
            return;
        building.Lift(up);
        Lifted?.Invoke(building);
    }

    public Building Open(uint id, Vector3 origin, float yaw)
    {
        if (!_buildings.TryGetValue(id, out var building))
            _buildings[id] = building = new Building(id, origin, yaw, rules);
        else
            Lift(id, origin.Y - building.Origin.Y);
        return building;
    }

    public bool Add(Building building, Piece piece)
    {
        if (_pieces.ContainsKey(piece.Id) || !building.Add(piece))
            return false;
        _pieces[piece.Id] = (building, piece);
        Added?.Invoke(building, piece);
        return true;
    }

    /// <summary>Takes a piece away. Returns what fell because of it, which is gone too.</summary>
    public List<Piece> Remove(uint id)
    {
        if (!_pieces.TryGetValue(id, out var it))
            return [];
        var fallen = it.Building.Remove(it.Piece);
        foreach (var piece in fallen.Prepend(it.Piece))
        {
            _pieces.Remove(piece.Id);
            Removed?.Invoke(it.Building, piece);
        }
        if (it.Building.Pieces.Count == 0)
            _buildings.Remove(it.Building.Id);
        return fallen;
    }

    /// <summary>Drops a whole building, such as one that is now too far away to matter.</summary>
    public void Forget(uint id)
    {
        if (!_buildings.Remove(id, out var building))
            return;
        foreach (var piece in building.Pieces)
        {
            _pieces.Remove(piece.Id);
            Removed?.Invoke(building, piece);
        }
    }

    public void SetOpen(uint id, bool open)
    {
        if (!_pieces.TryGetValue(id, out var it) || it.Piece.Open == open)
            return;
        it.Piece.Open = open;
        Changed?.Invoke(it.Building, it.Piece);
    }

    // --- Looking around -------------------------------------------------------------------------

    public IEnumerable<Building> Near(Vector3 at, float radius)
    {
        foreach (var b in _buildings.Values)
        {
            float reach = b.Reach + radius, x = b.Middle.X - at.X, z = b.Middle.Z - at.Z;
            if (x * x + z * z < reach * reach)
                yield return b;
        }
    }

    /// <summary>Pieces that may come this close to a point, with how close the nearest solid part comes.</summary>
    /// <param name="flat">Goes by the map, whatever the heights.</param>
    public IEnumerable<(Building Building, Piece Piece, float Distance)> PiecesNear(Vector3 at, float radius, bool flat = false)
    {
        foreach (var building in Near(at, radius))
            foreach (var piece in building.Around(at, radius))
            {
                float nearest = float.MaxValue;
                foreach (var box in building.BoxesOf(piece))
                    nearest = MathF.Min(nearest, box.DistanceTo(flat ? at with { Y = box.Center.Y } : at));
                if (nearest <= radius)
                    yield return (building, piece, nearest);
            }
    }

    /// <summary>How far someone reaches with a tool to break what is built, from their eyes.</summary>
    public const float BreakReach = 2.6f;

    /// <summary>The piece that someone means who swings at it: where they look, or else straight ahead.</summary>
    public (Building Building, Piece Piece, float Distance)? InFront(Vector3 eyes, float yaw, float pitch)
    {
        (float sin, float cos) = MathF.SinCos(yaw);
        (float up, float level) = MathF.SinCos(pitch);
        var forward = new Vector3(-sin, 0f, -cos);
        return First(eyes, forward * level + new Vector3(0f, up, 0f)) ?? First(eyes - new Vector3(0f, 0.5f, 0f), forward);
    }

    private (Building, Piece, float)? First(Vector3 from, Vector3 way)
    {
        (Building, Piece, float)? first = null;
        float nearest = 1f;
        foreach (var (building, piece, _) in PiecesNear(from, BreakReach))
            foreach (var box in building.BoxesOf(piece))
                if (box.Meets(from, from + way * BreakReach) is { } at && at < nearest)
                    (first, nearest) = ((building, piece, at * BreakReach), at);
        return first;
    }

    /// <summary>Makes sure that nobody digs away, buries or tunnels into what is built.</summary>
    public void Protect(TerrainMap ground)
    {
        ground.BuiltOver = (x, z) => AnyCell(x, z, 1.1f, static (b, cx, cz) => b.At(new Slot(SlotKind.Cell, cx, 0, cz))?.Shape == PieceShape.Foundation);
        ground.BuiltAbove = (x, z) => AnyCell(x, z, 1f, static (b, cx, cz) => b.At(new Slot(SlotKind.Cell, cx, 0, cz)) != null || b.At(new Slot(SlotKind.Volume, cx, Place.Below, cz)) != null);
        ground.BuiltInto = StairsIn;
        ground.BuiltAround = ReachesInto;
    }

    /// <summary>Whether anything built comes into a space below the ground.</summary>
    private bool ReachesInto(Vector3 middle, Vector3 size)
    {
        var space = new SolidBox(middle, size, Quaternion.Identity);
        float reach = size.Length() / 2f + PieceForm.Grid;
        foreach (var building in Near(middle, reach))
            foreach (var piece in building.Around(middle, reach))
                foreach (var box in building.BoxesOf(piece))
                    if (box.Overlaps(space, 0.02f))
                        return true;
        return false;
    }

    /// <summary>Whether a column of cells at or near a ground point is wanted.</summary>
    private bool AnyCell(float x, float z, float margin, Func<Building, int, int, bool> wanted)
    {
        foreach (var building in Near(new Vector3(x, 0f, z), margin))
        {
            Vector3 local = building.ToLocal(new Vector3(x, building.Origin.Y, z));
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (wanted(building, Building.CellOf(local.X + dx * margin), Building.CellOf(local.Z + dz * margin)))
                        return true;
        }
        return false;
    }

    /// <summary>Whether stairs that lead up from the ground reach into a cellar.</summary>
    private bool StairsIn(Cellar cellar)
    {
        var space = cellar.Space().Select(s => new SolidBox(s.Center, s.Size, Quaternion.Identity)).ToList();
        var middle = new Vector3((cellar.MinX + cellar.MaxX) / 2f, cellar.Height, (cellar.MinZ + cellar.MaxZ) / 2f);
        foreach (var building in Near(middle, 10f))
            foreach (var piece in building.Around(middle, 10f))
                if (piece is { Shape: PieceShape.Stairs, At.Level: < 0 } && building.BoxesOf(piece).Any(b => space.Exists(s => b.Overlaps(s, 0f))))
                    return true;
        return false;
    }

    /// <summary>Whether a piece would run into one of another building. Two grids know nothing of each other.</summary>
    public bool OverlapsAnother(Building building, PieceShape shape, in Place place, bool shallow)
    {
        // Doors move, and are thinner than what may overlap.
        return shape != PieceShape.Door && Overlaps(building.BoxesOf(shape, place, open: false, shallow), building.Id);
    }

    /// <summary>Whether boxes run into anything that is built, except for one building.</summary>
    public bool Overlaps(SolidBox[] boxes, uint except)
    {
        // Half as thick as nearly everything, so houses may touch.
        const float slack = 0.15f;
        Vector3 middle = default;
        foreach (var box in boxes)
            middle += box.Center / boxes.Length;
        float reach = PieceForm.Grid + 0.5f;
        foreach (var box in boxes)
            reach = MathF.Max(reach, Vector3.Distance(box.Center, middle) + box.Size.Length() / 2f);
        foreach (var (other, piece, _) in PiecesNear(middle, reach))
            if (other.Id != except && piece.Shape != PieceShape.Door)
                foreach (var theirs in other.BoxesOf(piece))
                    foreach (var box in boxes)
                        if (box.Overlaps(theirs, slack))
                            return true;
        return false;
    }

    // --- Where a piece can go -------------------------------------------------------------------

    /// <summary>Finds the place someone means, going by the spot they look at. Prefers one that fits.</summary>
    /// <param name="turns">How many quarter turns they asked for.</param>
    public Site? Snap(PieceKind kind, Vector3 aim, float lookYaw, int turns, TerrainMap ground) =>
        Nearest(kind, aim, lookYaw, turns, out _)?.Site ?? (kind.Shape == PieceShape.Foundation ? First(aim, lookYaw + turns * (MathF.PI / 12f), ground) : null);

    /// <summary>The place someone means in anything that is built already, and how far it is from where they look.</summary>
    /// <param name="refused">If there is none that fits, one that would if there weren't another reason against it.</param>
    public (Site Site, float Distance)? Nearest(PieceKind kind, Vector3 aim, float lookYaw, int turns, out (Site Site, BuildProblem Problem)? refused)
    {
        (Site, float)? best = null;
        refused = null;
        float nearest = 3f, nearestRefused = 3f;
        foreach (var building in Near(aim, 6f))
        {
            Vector3 local = building.ToLocal(aim);
            int x = Building.CellOf(local.X), level = (int)MathF.Round(local.Y / PieceForm.Grid), z = Building.CellOf(local.Z);
            // Rising away from whoever looks, unless they turned it.
            int ahead = (int)MathF.Round(MathF.IEEERemainder(lookYaw - building.Yaw, MathF.Tau) / (MathF.PI / 2f));
            for (int dx = -1; dx <= 1; dx++)
                for (int dl = -1; dl <= 1; dl++)
                    for (int dz = -1; dz <= 1; dz++)
                        foreach (int turn in TurnsFor(kind.Shape, ahead + turns, turns))
                        {
                            var place = new Place(x + dx, level + dl, z + dz, turn);
                            float distance = Vector3.Distance(building.MiddleOf(kind.Shape, place), aim);
                            if (distance >= MathF.Max(nearest, nearestRefused))
                                continue;
                            var problem = building.Fits(kind, place);
                            if (distance < nearest && problem == BuildProblem.None)
                                (best, nearest) = ((new Site(building.Id, place), distance), distance);
                            else if (distance < nearestRefused && problem is BuildProblem.OnlyOnShips or BuildProblem.NotOnShips or BuildProblem.ShipTooLarge or BuildProblem.OneHelm or BuildProblem.OneFigurehead or BuildProblem.Full)
                                (refused, nearestRefused) = ((new Site(building.Id, place), problem), distance);
                        }
        }
        if (best != null)
            refused = null;
        return best;
    }

    private static IEnumerable<int> TurnsFor(PieceShape shape, int ahead, int turns)
    {
        int away = ((ahead % 4) + 4) % 4;
        if (PieceForm.OnPoint(shape))
            return Enumerable.Range(0, Place.Spots).Select(spot => spot * 4 + (PieceForm.OnMast(shape) ? away : 0));
        if (shape is PieceShape.Stairs or PieceShape.Roof || Prow.Is(shape))
            return [away];
        if (PieceForm.OnFloor(shape))
            return [0, 1, 2, 3];
        // How wide the bow is, of which only one fits
        if (shape == PieceShape.Figurehead)
            return [0, 1, 2];
        int flip = (turns & 1) * 2;
        return PieceForm.OnEdge(shape) ? [flip, flip + 1] : [0];
    }

    /// <summary>The first foundation of a new building. Beside a cellar it lines up with the way down.</summary>
    private static Site? First(Vector3 aim, float yaw, TerrainMap ground)
    {
        const float half = PieceForm.Grid / 2f;
        foreach (var c in ground.Cellars)
            if (!c.Natural && MathF.Abs(c.X + 1f - aim.X) < 12f && MathF.Abs(c.Z + 6f - aim.Z) < 12f)
            {
                // The stairs are 2 m by 5 m, so they take up the middle of two cells.
                var corner = new Vector3(c.X - 0.5f, c.Height + FirstAbove, c.Z - 0.5f);
                int x = Building.CellOf(aim.X - corner.X), z = Building.CellOf(aim.Z - corner.Z);
                // Further away than the cell beside its leveled ground, it is just another house.
                float x0 = corner.X + x * PieceForm.Grid, z0 = corner.Z + z * PieceForm.Grid;
                if (x0 <= c.MaxX + 0.6f && x0 + PieceForm.Grid >= c.MinX - 0.6f && z0 <= c.MaxZ + 0.6f && z0 + PieceForm.Grid >= c.MinZ - 0.6f)
                    return new Site(0, new Place(x, 0, z), corner, 0f, AtCellar: true);
            }
        yaw = MathF.IEEERemainder(yaw, MathF.Tau);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Vector3 origin = aim - Vector3.Transform(new Vector3(half, 0f, half), turn);
        float highest = float.NegativeInfinity;
        foreach (var point in Samples)
            highest = MathF.Max(highest, ground.HeightAt(origin.X + Vector3.Transform(point, turn).X, origin.Z + Vector3.Transform(point, turn).Z));
        return float.IsFinite(highest) ? new Site(0, default, origin with { Y = highest + FirstAbove }, yaw) : null;
    }

    private static readonly Vector3[] Samples =
        [.. from x in Enumerable.Range(0, 4) from z in Enumerable.Range(0, 4) select new Vector3(x * PieceForm.Grid / 3f, 0f, z * PieceForm.Grid / 3f)];

    /// <summary>The building a site is in, or what a new one would be like.</summary>
    public bool TryOpen(in Site site, [NotNullWhen(true)] out Building? building)
    {
        building = site.Building == 0 ? new Building(0, site.Origin, site.Yaw, rules) : _buildings.GetValueOrDefault(site.Building);
        return building != null;
    }

    /// <summary>Whether a piece can stand there, going by the grid, the ground, water, trees and boulders.</summary>
    /// <param name="shallow">Whether it is over a cellar.</param>
    public static BuildProblem Check(Building building, PieceKind kind, in Place place, TerrainMap ground, out bool shallow)
    {
        shallow = false;
        if (building.Fits(kind, place) is not BuildProblem.None and var problem)
            return problem;
        Vector3 corner = new Vector3(place.X, place.Level, place.Z) * PieceForm.Grid;
        if (kind.Shape is PieceShape.Foundation or PieceShape.Floor)
        {
            bool leavesRoom = false;
            for (int i = 0; i < 49 && kind.Shape == PieceShape.Foundation; i++)
                if (building.ToWorld(corner + new Vector3(i % 7, 0f, i / 7) * (PieceForm.Grid / 6f)) is var at)
                {
                    shallow |= ground.RoofBelow(at.X, at.Z) > at.Y - PieceForm.FoundationDepth - 0.05f;
                    leavesRoom |= ground.StairsMayBeBelow(at.X, at.Z);
                }
            // Where stairs down to tunnels may be dug one day it stays out of their way, if the ground is even enough for that.
            shallow |= leavesRoom && Array.TrueForAll(Samples, point => building.ToWorld(corner + point) is var at && ground.HeightAt(at.X, at.Z) >= at.Y - PieceForm.ShallowDepth + 0.05f);
            float depth = shallow ? PieceForm.ShallowDepth : PieceForm.FoundationDepth;
            foreach (var point in Samples)
            {
                var at = building.ToWorld(corner + point);
                float height = ground.HeightAt(at.X, at.Z);
                if (kind.Shape == PieceShape.Floor)
                {
                    if (height > at.Y - LeastAbove)
                        return BuildProblem.Uneven;
                    continue;
                }
                // Written this way round so that no ground at all, such as over a stairwell, also counts as uneven.
                if (!(height <= at.Y - LeastAbove && height >= at.Y - depth + 0.05f) || ground.Land.WaterAt(at.X, at.Z, out _) > at.Y - 0.1f)
                    return BuildProblem.Uneven;
            }
        }
        else if (place.Level < 0)
        {
            // Most of these stairs are in the ground, but they must not come out in someone's cellar.
            for (int i = 0; i < 49; i++)
                if (building.ToWorld(corner + new Vector3(i % 7, 0f, i / 7) * (PieceForm.Grid / 6f)) is var at && (!float.IsFinite(ground.HeightAt(at.X, at.Z)) || ground.RoofBelow(at.X, at.Z) > at.Y - 0.1f))
                    return BuildProblem.Uneven;
        }
        else if (building.MiddleOf(kind.Shape, place) is var middle && ground.HeightAt(middle.X, middle.Z) > middle.Y)
        {
            return BuildProblem.Uneven;
        }
        return InTheWay(building.BoxesOf(kind.Shape, place, open: false, shallow).ToList(), ground) ? BuildProblem.Blocked : BuildProblem.None;
    }

    /// <summary>Whether a tree or boulder is where these boxes would be.</summary>
    internal static bool InTheWay(List<SolidBox> boxes, TerrainMap ground)
    {
        Vector3 at = boxes[0].Center;
        var (tx, tz) = TerrainMap.TileOf((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z));
        for (int x = tx - 1; x <= tx + 1; x++)
            for (int z = tz - 1; z <= tz + 1; z++)
                foreach (var prop in ground.Flora.InTile((x, z)))
                {
                    if (MathF.Abs(prop.Position.X - at.X) > 6f || MathF.Abs(prop.Position.Z - at.Z) > 6f || !ground.Flora.Stands((x, z), prop))
                        continue;
                    int steps = prop.IsTree ? 8 : 0;
                    float tall = prop.IsTree ? Prop.TrunkHeight * prop.Scale : 0f, radius = prop.IsTree ? Prop.TrunkRadius * prop.Scale : prop.Radius;
                    for (int i = 0; i <= steps; i++)
                        foreach (var box in boxes)
                            if (box.DistanceTo(prop.Position + new Vector3(0f, steps == 0 ? 0f : tall * i / steps, 0f)) < radius)
                                return true;
                }
        return false;
    }

    /// <summary>Whether a person standing somewhere is in the way of a piece. A little overlap doesn't count.</summary>
    public static bool Touches(IEnumerable<SolidBox> boxes, Vector3 feet)
    {
        const float radius = Locomotion.CapsuleRadius;
        foreach (var box in boxes)
            for (float up = radius; up < Locomotion.CapsuleHeight; up += (Locomotion.CapsuleHeight - 2f * radius) / 3f)
                if (box.DistanceTo(feet + new Vector3(0f, up, 0f)) < radius - 0.05f)
                    return true;
        return false;
    }
}
