using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>A block of ground points, both ends included.</summary>
public readonly record struct GroundRect(int MinX, int MinZ, int MaxX, int MaxZ)
{
    public bool Empty => MaxX < MinX || MaxZ < MinZ;
    public bool Touches(in GroundRect o) => MinX <= o.MaxX && MaxX >= o.MinX && MinZ <= o.MaxZ && MaxZ >= o.MinZ;
}

/// <summary>
/// The land plus every change made to it. Each 64 m tile keeps one grid of changes, so digging the
/// same spot a thousand times takes no more space than digging it once.
/// </summary>
public sealed partial class TerrainMap
{
    public const int TileSize = 64;
    /// <summary>Heights change in steps of 1/64 m.</summary>
    private const float Step = 1f / 64f;
    private const short MaxChange = 8 * 64;
    public const float BrushRadius = 2.2f;
    /// <summary>How far away someone can dig.</summary>
    public const float DigReach = 6f;
    private const float BrushDepth = 0.5f;

    private sealed class Tile
    {
        public readonly short[] Change = new short[TileSize * TileSize];
        public readonly bool[] Hole = new bool[TileSize * TileSize];
    }

    private readonly Dictionary<(int X, int Z), Tile> _tiles = [];
    private readonly List<Cellar> _cellars = [];
    private readonly Dictionary<(int X, int Z), List<Cellar>> _cellarsByTile = [];

    /// <summary>Tiles with a hill or wall on them that can be seen from far away.</summary>
    private readonly HashSet<(int X, int Z)> _raised = [];
    private const int Tall = 3 * 64;
    /// <summary>How far below the surface someone still counts as standing on it.</summary>
    public const float StandingSlack = 0.25f;

    public TerrainMap(LandMap land)
    {
        Land = land;
        Flora = new Flora(land) { Ground = HeightAt };
    }

    public LandMap Land { get; }
    public Flora Flora { get; }
    public IReadOnlyCollection<(int X, int Z)> RaisedTiles => _raised;
    public IReadOnlyList<Cellar> Cellars => _cellars;
    public IEnumerable<(int X, int Z)> ChangedTiles => _tiles.Keys;

    /// <summary>Raised after ground points change, so collision and visuals can catch up.</summary>
    public event Action<GroundRect>? Changed;

    public static (int X, int Z) TileOf(int x, int z) => (x >> 6, z >> 6);
    public static GroundRect RectOf((int X, int Z) t) =>
        new(t.X * TileSize, t.Z * TileSize, t.X * TileSize + TileSize - 1, t.Z * TileSize + TileSize - 1);
    private static int IndexOf(int x, int z) => (z & 63) * TileSize + (x & 63);

    public bool HasChanges((int X, int Z) tile) => _tiles.ContainsKey(tile);

    /// <summary>Height at a ground point, or NaN if there is a hole or no land.</summary>
    public float HeightAt(int x, int z)
    {
        float h = Land.HeightAt(x, z);
        if (_tiles.TryGetValue(TileOf(x, z), out var tile))
        {
            int i = IndexOf(x, z);
            h = tile.Hole[i] ? float.NaN : h + tile.Change[i] * Step;
        }
        return h;
    }

    /// <summary>Height anywhere, blended between ground points.</summary>
    public float HeightAt(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float u = x - ix, v = z - iz;
        float near = HeightAt(ix, iz) * (1 - u) + HeightAt(ix + 1, iz) * u;
        float far = HeightAt(ix, iz + 1) * (1 - u) + HeightAt(ix + 1, iz + 1) * u;
        return near * (1 - v) + far * v;
    }

    /// <summary>How much higher a point is than when the world was made, in steps of 1/64 m.</summary>
    internal int ChangeAt(int x, int z) => _tiles.TryGetValue(TileOf(x, z), out var tile) ? tile.Change[IndexOf(x, z)] : 0;

    /// <summary>How much higher some ground is than when the world was made, in meters.</summary>
    public float RiseAt(int x, int z) => ChangeAt(x, z) * Step;

    /// <summary>Changes one point. Call <see cref="Lifted"/> once all are done.</summary>
    internal void SetChange(int x, int z, short change)
    {
        Edit(x, z).Change[IndexOf(x, z)] = change;
        if (change > Tall)
            _raised.Add(TileOf(x, z));
    }

    /// <summary>Tells everyone that ground rose, and takes the trees on it along.</summary>
    /// <param name="slack">How far off the trees may be.</param>
    internal void Lifted(in GroundRect rect, float slack)
    {
        Flora.Follow(rect, slack);
        Changed?.Invoke(rect);
    }

    private Tile Edit(int x, int z)
    {
        var key = TileOf(x, z);
        if (!_tiles.TryGetValue(key, out var tile))
            _tiles[key] = tile = new Tile();
        return tile;
    }

    /// <summary>Lowers or raises a soft-edged patch. Returns the points that may have changed.</summary>
    public GroundRect Dig(Vector3 center, bool raise)
    {
        const int reach = (int)BrushRadius + 1;
        int cx = (int)MathF.Round(center.X), cz = (int)MathF.Round(center.Z);
        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        for (int z = cz - reach; z <= cz + reach; z++)
            for (int x = cx - reach; x <= cx + reach; x++)
            {
                float dx = x - center.X, dz = z - center.Z;
                float falloff = 1f - (dx * dx + dz * dz) / (BrushRadius * BrushRadius);
                if (falloff <= 0f || IsProtected(x, z) || (raise && BuiltAbove?.Invoke(x, z) == true))
                    continue;
                int amount = (int)MathF.Round(BrushDepth * falloff / Step) * (raise ? 1 : -1);
                ref short change = ref Edit(x, z).Change[IndexOf(x, z)];
                short next = (short)Math.Clamp(change + amount, Math.Min((int)change, -MaxChange), Math.Max((int)change, MaxChange));
                // A tunnel below keeps its ceiling.
                if (next == change || (!raise && Land.HeightAt(x, z) + next * Step < LeastHeightAt(x, z)))
                    continue;
                change = next;
                if (next > Tall)
                    _raised.Add(TileOf(x, z));
                (minX, minZ) = (Math.Min(minX, x), Math.Min(minZ, z));
                (maxX, maxZ) = (Math.Max(maxX, x), Math.Max(maxZ, z));
            }
        var rect = new GroundRect(minX, minZ, maxX, maxZ);
        if (!rect.Empty)
            Changed?.Invoke(rect);
        return rect;
    }

    /// <summary>Ground height for keeping characters above it. NaN over cellars, where being below is normal.</summary>
    public float DiggableHeightAt(float x, float z) =>
        InCellar((int)MathF.Round(x), (int)MathF.Round(z)) ? float.NaN : HeightAt(x, z);

    /// <summary>The same for someone or something at a certain height, who may be in a tunnel.</summary>
    public float DiggableHeightAt(Vector3 at) => Inside(at) != null ? float.NaN : DiggableHeightAt(at.X, at.Z);

    /// <summary>Ground nobody may change: cellars, the cliff edge, and around trees and boulders.</summary>
    private bool IsProtected(int x, int z) => Land.IsBedrock(x, z) || !Land.IsLand(x, z) || InCellar(x, z) || Flora.Covers(x, z) || BuiltOver?.Invoke(x, z) == true;

    /// <summary>Says which ground nobody may change because something is built on it.</summary>
    public Func<int, int, bool>? BuiltOver { get; set; }
    /// <summary>Says which ground nobody may raise, because it would come up through something built.</summary>
    public Func<int, int, bool>? BuiltAbove { get; set; }
    /// <summary>Says whether something built reaches into where a cellar would be.</summary>
    public Func<Cellar, bool>? BuiltInto { get; set; }

    private bool InCellar(int x, int z) => CellarAt(x, z) != null;

    private Cellar? CellarAt(int x, int z)
    {
        foreach (var c in CellarsIn(TileOf(x, z)))
            if (c.Covers(x, z))
                return c;
        return null;
    }

    /// <summary>Whether a spot, inside or above, is this close to the stairs of a cellar or the way from them into its room.</summary>
    public bool NearCellarEntrance(Vector3 at, float distance)
    {
        foreach (var c in _cellars)
        {
            float x = MathF.Max(MathF.Max(c.X - at.X, at.X - c.X - c.Width), 0f);
            float z = MathF.Max(MathF.Max(c.Z - at.Z, at.Z - c.Z - Cellar.OpeningLength), 0f);
            if (x * x + z * z < distance * distance)
                return true;
        }
        return false;
    }

    /// <summary>Cellars that reach into a tile.</summary>
    public IReadOnlyList<Cellar> CellarsIn((int X, int Z) tile) => _cellarsByTile.TryGetValue(tile, out var list) ? list : [];

    private void Register(in Cellar cellar)
    {
        _cellars.Add(cellar);
        var (x0, z0) = TileOf(cellar.MinX, cellar.MinZ);
        var (x1, z1) = TileOf(cellar.MaxX, cellar.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                if (!_cellarsByTile.TryGetValue((x, z), out var list))
                    _cellarsByTile[(x, z)] = list = [];
                list.Add(cellar);
            }
    }

    /// <summary>How often a cellar was moved, so that whoever keeps track of them knows when to look.</summary>
    public int CellarsMoved { get; private set; }

    private void Replace(uint id, Func<Cellar, Cellar> change)
    {
        CellarsMoved++;
        void In(List<Cellar> list)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id)
                    list[i] = change(list[i]);
        }
        In(_cellars);
        foreach (var list in _cellarsByTile.Values)
            In(list);
        if (_rock.TryGetValue(id, out var rock))
            rock.Cellar = change(rock.Cellar);
    }

    /// <summary>Lifts a cellar or cave and its tunnels. The ground above has to rise just as much.</summary>
    internal void LiftCellar(uint id, float up) => Replace(id, c => c with { Height = c.Height + up });

    /// <summary>The cellar or cave with this number, if it is known.</summary>
    public Cellar? CellarOf(uint id) => _cellars.Find(c => c.Id == id) is { Id: not 0 } found ? found : null;

    /// <summary>All the ground above a cellar and what is dug around it.</summary>
    public GroundRect[] GroundOver(in Cellar cellar)
    {
        var rects = new List<GroundRect> { new(cellar.MinX - 1, cellar.MinZ - 1, cellar.MaxX + 1, cellar.MaxZ + 1) };
        foreach (var cell in DugFrom(cellar.Id))
        {
            var corner = Tunnels.CornerOf(cellar, cell);
            const int around = 1;
            rects.Add(new GroundRect((int)corner.X - around, (int)corner.Y - around, (int)(corner.X + Tunnels.Size) + around, (int)(corner.Y + Tunnels.Size) + around));
        }
        return [.. rects];
    }

    /// <summary>Where someone above ground stands. Over a cellar that is its leveled ground, even above the open hatch.</summary>
    public float StandingHeightAt(float x, float z) =>
        CellarAt((int)MathF.Round(x), (int)MathF.Round(z)) is { } c ? c.Height : HeightAt(x, z);

    /// <summary>Levels the ground and opens a hatch, if the spot allows it.</summary>
    /// <param name="cave">For a natural cave, the number of its shape.</param>
    public bool TryPlaceCellar(uint id, Vector3 at, out Cellar cellar, out GroundRect rect, uint cave = 0)
    {
        if (!Fits(id, at, cave, out cellar, out rect))
            return false;
        for (int z = rect.MinZ; z <= rect.MaxZ; z++)
            for (int x = rect.MinX; x <= rect.MaxX; x++)
                Edit(x, z).Change[IndexOf(x, z)] = (short)MathF.Round((cellar.Height - Land.HeightAt(x, z)) / Step);
        foreach (var (x, z) in cellar.Holes())
            Edit(x, z).Hole[IndexOf(x, z)] = true;
        Register(cellar);
        Changed?.Invoke(rect);
        return true;
    }

    /// <summary>Whether a cellar could go here, as far as the ground is concerned.</summary>
    public bool CanPlaceCellar(Vector3 at) => Fits(0, at, 0, out _, out _);

    /// <summary>What a natural cave would be like here, if the ground allows one.</summary>
    public Cellar? SketchCave(uint id, Vector3 at, uint cave) => Fits(id, at, cave, out var cellar, out _) ? cellar : null;

    private bool Fits(uint id, Vector3 at, uint cave, out Cellar cellar, out GroundRect rect)
    {
        int x0 = (int)MathF.Round(at.X), z0 = (int)MathF.Round(at.Z);
        cellar = new Cellar(id, x0, z0, 0f, Cave: cave);
        rect = new GroundRect(cellar.MinX, cellar.MinZ, cellar.MaxX, cellar.MaxZ);
        float level = HeightAt(x0, z0);
        if (!float.IsFinite(level))
            return false;
        level = MathF.Round(level / Step) * Step;
        const float maxSlope = 2.5f;
        for (int z = rect.MinZ; z <= rect.MaxZ; z++)
            for (int x = rect.MinX; x <= rect.MaxX; x++)
                // Written this way round so that NaN (no ground) also counts as too steep.
                if (!(MathF.Abs(HeightAt(x, z) - level) <= maxSlope) || MathF.Abs(level - Land.HeightAt(x, z)) > MaxChange * Step
                    || IsProtected(x, z) || Land.HasWater(x, z) || (HeightAt(x, z) < level && BuiltAbove?.Invoke(x, z) == true))
                    return false;

        cellar = cellar with { Height = level };
        return BuiltInto?.Invoke(cellar) != true && !MeetsTunnels(cellar, rect);
    }

    /// <summary>Records a cellar decided elsewhere (by the server or a save). Its ground arrives separately.</summary>
    public bool AddCellar(in Cellar cellar)
    {
        uint id = cellar.Id;
        float height = cellar.Height;
        if (_cellars.Exists(c => c.Id == id))
        {
            // It may have been lifted.
            Replace(id, c => c with { Height = height });
            return false;
        }
        Register(cellar);
        return true;
    }

    /// <summary>Writes the final state of every point in the block, squeezing runs of equal values.</summary>
    public void WritePatch(PacketWriter w, in GroundRect rect)
    {
        w.UInt32((uint)rect.MinX);
        w.UInt32((uint)rect.MinZ);
        w.VarUInt((uint)(rect.MaxX - rect.MinX));
        w.VarUInt((uint)(rect.MaxZ - rect.MinZ));
        uint run = 0, current = 0;
        for (int z = rect.MinZ; z <= rect.MaxZ; z++)
            for (int x = rect.MinX; x <= rect.MaxX; x++)
            {
                uint value = Packed(x, z);
                if (run > 0 && value != current)
                {
                    w.VarUInt(run);
                    w.VarUInt(current);
                    run = 0;
                }
                current = value;
                run++;
            }
        w.VarUInt(run);
        w.VarUInt(current);
    }

    private uint Packed(int x, int z)
    {
        if (!_tiles.TryGetValue(TileOf(x, z), out var tile))
            return 0;
        int i = IndexOf(x, z), change = tile.Change[i];
        return (uint)((change << 1) ^ (change >> 31)) << 1 | (tile.Hole[i] ? 1u : 0u);
    }

    /// <summary>Applies a patch. Returns false, changing nothing more, if the data is damaged.</summary>
    public bool ReadPatch(ref PacketReader r)
    {
        int minX = (int)r.UInt32(), minZ = (int)r.UInt32();
        uint width = r.VarUInt(), depth = r.VarUInt();
        if (r.Failed || width > 255 || depth > 255)
            return false;
        uint run = 0, value = 0;
        for (int z = minZ; z <= minZ + (int)depth; z++)
            for (int x = minX; x <= minX + (int)width; x++)
            {
                if (run == 0)
                {
                    run = r.VarUInt();
                    value = r.VarUInt();
                    if (r.Failed || run == 0)
                        return false;
                }
                run--;
                uint zigzag = value >> 1;
                var tile = Edit(x, z);
                int i = IndexOf(x, z);
                tile.Change[i] = (short)((int)(zigzag >> 1) ^ -(int)(zigzag & 1));
                if (tile.Change[i] > Tall)
                    _raised.Add(TileOf(x, z));
                tile.Hole[i] = (value & 1) != 0;
            }
        Lifted(new GroundRect(minX, minZ, minX + (int)width, minZ + (int)depth), 0f);
        return true;
    }

    /// <summary>A fingerprint of all changes, for checking that two copies of the world match.</summary>
    public ulong Fingerprint()
    {
        ulong hash = 14695981039346656037ul;
        void Mix(long v) => hash = (hash ^ (ulong)v) * 1099511628211ul;
        foreach (var key in _tiles.Keys.Order())
            for (int i = 0; i < TileSize * TileSize; i++)
            {
                uint value = Packed(key.X * TileSize + (i & 63), key.Z * TileSize + (i >> 6));
                if (value == 0)
                    continue;
                Mix(key.X);
                Mix(key.Z);
                Mix(i);
                Mix(value);
            }
        foreach (var c in _cellars.OrderBy(c => c.Id))
        {
            Mix(((long)c.Id << 40) ^ ((long)c.X << 20) ^ c.Z);
            foreach (var (cell, state) in RockOf(c.Id).OrderBy(k => k.Key.X * 256 + k.Key.Z))
                Mix(((long)cell.X << 20) ^ ((long)cell.Z << 8) ^ (state.Left ?? 255));
        }
        return hash;
    }
}
