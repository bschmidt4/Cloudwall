using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>Why a block of rock can't be dug out.</summary>
public enum RockProblem : byte { None, TooThin, Blocked, BuiltAbove }

/// <summary>Tunnels that lead away from cellars, and the stone in their walls.</summary>
public sealed partial class TerrainMap
{
    private sealed class Rock(Cellar cellar)
    {
        public readonly Cellar Cellar = cellar;
        public readonly HashSet<RockCell> Dug = [];
        public readonly Dictionary<RockCell, RockState> Known = [];
    }

    private static readonly HashSet<RockCell> NoneDug = [];
    private readonly Dictionary<uint, Rock> _rock = [];
    /// <summary>Which cellars have something dug at or right beside a tile.</summary>
    private readonly Dictionary<(int X, int Z), List<Rock>> _rockByTile = [];

    /// <summary>Raised with the id of a cellar after something is dug there or its stone changes.</summary>
    public event Action<uint>? RockChanged;
    /// <summary>Says whether something built reaches into a space, given by its middle and size.</summary>
    public Func<Vector3, Vector3, bool>? BuiltAround { get; set; }

    public IReadOnlySet<RockCell> DugFrom(uint cellar) => _rock.TryGetValue(cellar, out var rock) ? rock.Dug : NoneDug;
    public IReadOnlyDictionary<RockCell, RockState> RockOf(uint cellar) => _rock.TryGetValue(cellar, out var rock) ? rock.Known : System.Collections.ObjectModel.ReadOnlyDictionary<RockCell, RockState>.Empty;
    public RockState? RockAt(uint cellar, RockCell cell) => _rock.TryGetValue(cellar, out var rock) && rock.Known.TryGetValue(cell, out var state) ? state : null;

    /// <summary>Records what a block is like. The server decides whether it may be, and what is dug stays so.</summary>
    public bool SetRock(uint cellar, RockCell cell, RockState state)
    {
        if (!_rock.TryGetValue(cellar, out var rock))
        {
            int i = _cellars.FindIndex(c => c.Id == cellar);
            if (i < 0)
                return false;
            _rock[cellar] = rock = new Rock(_cellars[i]);
        }
        if (!cell.InRange || cell.InRoom || cell.Stays || (cell.IsStairs && !state.Open) || rock.Dug.Contains(cell) || (rock.Known.TryGetValue(cell, out var known) && known == state))
            return false;
        rock.Known[cell] = state;
        if (state.Open && rock.Dug.Add(cell))
        {
            var corner = Tunnels.CornerOf(rock.Cellar, cell);
            var (x0, z0) = TileOf((int)corner.X - 1, (int)corner.Y - 1);
            var (x1, z1) = TileOf((int)corner.X + (int)Tunnels.Size + 1, (int)corner.Y + (int)Tunnels.Size + 1);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!_rockByTile.TryGetValue((x, z), out var list))
                        _rockByTile[(x, z)] = list = [];
                    if (!list.Contains(rock))
                        list.Add(rock);
                }
        }
        RockChanged?.Invoke(cellar);
        return true;
    }

    private List<Rock>? RockNear(float x, float z) => _rockByTile.GetValueOrDefault(TileOf((int)MathF.Floor(x), (int)MathF.Floor(z)));

    /// <summary>How much further than its blocks a cellar may reach.</summary>
    private static float Bulge(in Cellar c) => c.Natural ? CaveShape.Sideways : 0f;

    /// <summary>Dug blocks at a point or up to some distance beside it, which must be less than two meters.</summary>
    private IEnumerable<(Cellar Cellar, RockCell Cell)> DugAt(float x, float z, float margin)
    {
        foreach (var rock in RockNear(x, z) ?? [])
        {
            float around = margin + Bulge(rock.Cellar);
            if (Tunnels.CellAt(rock.Cellar, x - around, z - around) is not { } from || Tunnels.CellAt(rock.Cellar, x + around, z + around) is not { } to)
                continue;
            for (int cx = from.X; cx <= to.X; cx++)
                for (int cz = from.Z; cz <= to.Z; cz++)
                    if (new RockCell((sbyte)cx, (sbyte)cz) is var cell && rock.Dug.Contains(cell))
                        yield return (rock.Cellar, cell);
        }
    }

    /// <summary>How low the ground may get at a point because of a tunnel below, or minus infinity.</summary>
    private float LeastHeightAt(int x, int z)
    {
        float least = float.NegativeInfinity;
        // The ground between two points depends on both, and the walls around a tunnel have to stay covered too.
        foreach (var (cellar, cell) in DugAt(x, z, 0.99f + Tunnels.Wall))
            least = MathF.Max(least, Tunnels.LeastGround(cellar, cell));
        return least;
    }

    /// <summary>The top of the ceiling of any room or tunnel below a point, or minus infinity.</summary>
    public float RoofBelow(float x, float z)
    {
        float roof = CellarAt((int)MathF.Round(x), (int)MathF.Round(z)) is { } c && c.RoomBelow(x, z) ? c.Height - Cellar.CeilingDepth + c.Rim : float.NegativeInfinity;
        foreach (var (cellar, cell) in DugAt(x, z, Tunnels.Wall))
            roof = MathF.Max(roof, Tunnels.RoofOf(cellar, cell));
        return roof;
    }

    /// <summary>Whether stairs down from the room of a cellar might be dug below a point one day.</summary>
    public bool StairsMayBeBelow(float x, float z)
    {
        // They reach a little further than the leveled ground, so perhaps into the next tile.
        for (int i = 0; i < 4; i++)
            foreach (var c in CellarsIn(TileOf((int)MathF.Floor(x) + (i % 2 * 8 - 4), (int)MathF.Floor(z) + (i / 2 * 8 - 4))))
                if (Tunnels.CellAt(c, x, z) is { IsStairs: true })
                    return true;
        return false;
    }

    private static RockCell? RoomAt(in Cellar c, Vector3 at)
    {
        float x0 = c.RoomX, z0 = c.Z + Cellar.OpeningLength, slack = Bulge(c), size = Cellar.RoomLength;
        float x = Math.Clamp(at.X, x0, x0 + size - 0.01f), z = Math.Clamp(at.Z, z0, z0 + size - 0.01f);
        return MathF.Abs(at.X - x) <= slack + 0.01f && MathF.Abs(at.Z - z) <= slack + 0.01f ? Tunnels.CellAt(c, x, z) : null;
    }

    /// <summary>The room or tunnel that a point is in, if any.</summary>
    public (Cellar Cellar, RockCell Cell)? Inside(Vector3 at)
    {
        // Some slack, because someone who jumps or stands on something is still in there.
        foreach (var (cellar, cell) in DugAt(at.X, at.Z, 0f))
            if (at.Y < Tunnels.RoofOf(cellar, cell) && at.Y > cellar.Height - Tunnels.FloorDepth - 1f)
                return (cellar, cell);
        foreach (var c in CellarsIn(TileOf((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z))))
            if (RoomAt(c, at) is { } room && at.Y < Tunnels.RoofOf(c, room) && at.Y > c.Height - Cellar.FloorDepth - 1f)
                return (c, room);
        return null;
    }

    /// <summary>The floor of the tunnels that lead away from a cellar or cave, or NaN if there is none of that id.</summary>
    public float FloorOf(uint cellar) => _cellars.Find(c => c.Id == cellar) is { Id: not 0 } found ? found.Height - Tunnels.FloorDepth : float.NaN;

    /// <summary>Whether a place on the map is above one of those tunnels, some way from its walls. The stairs and the room don't count.</summary>
    public bool InTunnel(uint cellar, Vector2 at, float margin)
    {
        if (!_rock.TryGetValue(cellar, out var rock))
            return false;
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(-margin, -margin), (margin, -margin), (-margin, margin), (margin, margin)])
            if (Tunnels.CellAt(rock.Cellar, at.X + x, at.Y + z) is not { IsStairs: false, InRoom: false } cell || !rock.Dug.Contains(cell))
                return false;
        return true;
    }

    /// <summary>The first block of rock in the way of someone underground, if it could be dug out or holds stone.</summary>
    public (Cellar Cellar, RockCell Cell, Vector3 Face, float Distance)? RockInFront(Vector3 feet, Vector3 forward, float reach)
    {
        if (Inside(feet) is not var (cellar, cell))
            return null;
        if (cellar.Natural)
            return VeinInFront(cellar, feet, forward, reach);
        var dug = DugFrom(cellar.Id);
        bool Open(RockCell c) => c.InRoom || dug.Contains(c);
        const float step = 0.05f;
        for (float d = step; d <= reach; d += step)
        {
            Vector3 at = feet + forward * d;
            if (Tunnels.CellAt(cellar, at.X, at.Z) is not { } there)
                return null;
            while (there != cell)
            {
                int side = there.X < cell.X ? 0 : there.X > cell.X ? 1 : there.Z < cell.Z ? 2 : 3;
                var next = cell.Next(side);
                if (Tunnels.Joined(cell, side, Open))
                {
                    cell = next;
                    continue;
                }
                bool could = !Open(next) && !next.Stays && next.InRange && Tunnels.Joined(cell, side, c => c == next || Open(c));
                return could ? (cellar, next, at with { Y = feet.Y + 1.1f }, d) : null;
            }
        }
        return null;
    }

    /// <summary>In a natural cave, only veins can be worked on.</summary>
    private (Cellar Cellar, RockCell Cell, Vector3 Face, float Distance)? VeinInFront(in Cellar cave, Vector3 feet, Vector3 forward, float reach)
    {
        const float step = 0.05f;
        RockCell? open = null;
        for (float d = 0f; d <= reach; d += step)
        {
            Vector3 at = feet + forward * d;
            if (Tunnels.CellAt(cave, at.X, at.Z) is not { } there)
                return null;
            if (there.InRoom || RockAt(cave.Id, there) is { Open: true })
                open = there;
            // Not around a corner, nor from the stairs, where the wall hides it. Someone in a hollow of the wall may already be in its block.
            else if (RockAt(cave.Id, there) != null)
                return open is { IsStairs: true } || (open is { } o && Math.Abs(o.X - there.X) + Math.Abs(o.Z - there.Z) != 1) ? null : (cave, there, at with { Y = feet.Y + 1.1f }, d);
            else if (open != null || d > CaveShape.Sideways + step)
                return null;
        }
        return null;
    }

    /// <summary>Whether this ground belongs to the mouth of a natural cave.</summary>
    public bool AtCave(int x, int z) => CellarAt(x, z) is { Natural: true };

    /// <summary>Whether a spot is this close to the mouth of a natural cave, on the map.</summary>
    public bool NearCave(float x, float z, float distance)
    {
        foreach (var c in _cellars)
            if (c.Natural && c.DistanceTo(x, z) < distance)
                return true;
        return false;
    }

    /// <summary>Whether a block can be dug out, as far as the ground, other cellars and what is built above are concerned.</summary>
    public RockProblem CanDig(in Cellar cellar, RockCell cell)
    {
        var corner = Tunnels.CornerOf(cellar, cell);
        float least = Tunnels.LeastGround(cellar, cell);
        const int size = (int)Tunnels.Size;
        for (int z = (int)corner.Y - 1; z <= (int)corner.Y + size + 1; z++)
            for (int x = (int)corner.X - 1; x <= (int)corner.X + size + 1; x++)
            {
                // Written this way round so that no ground at all also counts as too thin.
                if (Land.IsBedrock(x, z) || !Land.IsLand(x, z) || !(HeightAt(x, z) >= least))
                    return RockProblem.TooThin;
                if (cell.IsStairs && Flora.Covers(x, z))
                    return RockProblem.Blocked;
            }
        var (middle, space) = Tunnels.SpaceOf(cellar, cell);
        if (BoulderIn(middle, space))
            return RockProblem.Blocked;
        foreach (var other in _cellars)
            if (other.Id != cellar.Id && other.DistanceTo(middle.X, middle.Z) < FarthestTunnel
                && (other.Space().Any(s => Overlap(s, (middle, space))) || DugFrom(other.Id).Any(c => Overlap(Tunnels.SpaceOf(other, c), (middle, space)))))
                return RockProblem.Blocked;
        return BuiltAround?.Invoke(middle, space) == true ? RockProblem.BuiltAbove : RockProblem.None;
    }

    /// <summary>How far from its cellar a tunnel could ever get, going both ways at once.</summary>
    private const float FarthestTunnel = (RockCell.Range + 5) * Tunnels.Size * 1.5f;

    /// <summary>Whether a boulder, which lies half in the ground, reaches down into a space.</summary>
    private bool BoulderIn(Vector3 middle, Vector3 size)
    {
        float around = size.X / 2f + Prop.LargestRock;
        var (x0, z0) = TileOf((int)MathF.Floor(middle.X - around), (int)MathF.Floor(middle.Z - around));
        var (x1, z1) = TileOf((int)MathF.Floor(middle.X + around), (int)MathF.Floor(middle.Z + around));
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                foreach (var p in Flora.InTile((x, z)))
                    if (p.Kind == PropKind.Rock && Vector3.Max(Vector3.Abs(p.Position - middle) - size / 2f, Vector3.Zero).Length() < p.Radius && Flora.Stands((x, z), p))
                        return true;
        return false;
    }

    private static bool Overlap((Vector3 Center, Vector3 Size) a, (Vector3 Center, Vector3 Size) b)
    {
        Vector3 apart = Vector3.Abs(a.Center - b.Center) * 2f, both = a.Size + b.Size;
        return apart.X < both.X && apart.Y < both.Y && apart.Z < both.Z;
    }

    /// <summary>Whether a new cellar would run into tunnels, or take away the ground above them.</summary>
    private bool MeetsTunnels(Cellar cellar, in GroundRect leveled)
    {
        for (int z = leveled.MinZ; z <= leveled.MaxZ; z++)
            for (int x = leveled.MinX; x <= leveled.MaxX; x++)
                if (cellar.Height < LeastHeightAt(x, z))
                    return true;
        foreach (var rock in _rock.Values)
            if (rock.Cellar.DistanceTo(cellar.X, cellar.Z) < FarthestTunnel)
                foreach (var cell in rock.Dug)
                    if (cellar.Space().Any(s => Overlap(s, Tunnels.SpaceOf(rock.Cellar, cell))))
                        return true;
        return false;
    }
}
