using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>
/// Branch and Stone are small things lying around that can be picked up. Those after them are plants that can be picked too,
/// but grow back. The rest is rooted and solid.
/// </summary>
public enum PropKind : byte { Broadleaf, Pine, DeadTree, Rock, Branch, Stone, Berries, Mushroom, Root, Herb, Grain, Reed, Lotus, Fruit }

/// <summary>Names one tree, boulder or find for ever. Each has a spot of its own in its tile.</summary>
public readonly record struct PropId(short TileX, short TileZ, byte Index)
{
    public (int X, int Z) Tile => (TileX, TileZ);

    /// <summary>Something on a cloud island. No tile is that far away.</summary>
    public static PropId OnIsland(ushort island, byte index) => new(short.MinValue, (short)island, index);
    /// <summary>The island it is on, or 0.</summary>
    public ushort Island => TileX == short.MinValue ? (ushort)TileZ : (ushort)0;

    public void Write(PacketWriter w)
    {
        w.Int16(TileX);
        w.Int16(TileZ);
        w.Byte(Index);
    }

    public static PropId Read(ref PacketReader r) => new(r.Int16(), r.Int16(), r.Byte());
}

/// <summary>A tree, boulder or find. Trees are solid up to their crown, boulders are round, finds aren't solid.</summary>
/// <param name="Index">Its spot in the tile: 0-63 for rooted things, 64-127 for finds, 128-191 for plants.</param>
public readonly record struct Prop(PropKind Kind, Vector3 Position, float Scale, float Yaw, byte Index)
{
    public const float TrunkRadius = 0.32f, TrunkHeight = 4.2f;
    /// <summary>Where the spots of finds and plants begin, and where they end.</summary>
    public const int FirstFind = 64, FirstPlant = 128, Spots = 192;
    public const float SmallestTree = 0.85f, LargestTree = 1.45f, SmallestRock = 0.5f, LargestRock = 2.9f;

    public bool IsPlant => Kind >= PropKind.Berries;
    public bool IsTree => Kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree;
    public float Radius => Kind == PropKind.Rock ? Scale : TrunkRadius * Scale;
    /// <summary>How far from its center the ground can't be dug.</summary>
    public float Footprint => Radius + 0.6f;
    /// <summary>0 for the smallest of its kind, 1 for the largest.</summary>
    public float Size => Math.Clamp(Kind == PropKind.Rock
        ? (Scale - SmallestRock) / (LargestRock - SmallestRock) : (Scale - SmallestTree) / (LargestTree - SmallestTree), 0f, 1f);
    /// <summary>Which of a few looks it has.</summary>
    public byte Variant => (byte)((int)(Yaw * 100f) % 3);

    /// <summary>Where a large bird would sit on top of it, given the region that decides what broadleaf trees look like. A little into the leaves, as they give way.</summary>
    public Vector3 Perch(Biome region)
    {
        (float ahead, float height, float side) = Kind switch
        {
            PropKind.Rock => (0f, 1f, 0f),
            PropKind.Pine => (0f, 8f + Variant * 0.5f, 0f),
            PropKind.DeadTree => (0f, TrunkHeight, 0f),
            _ => region switch
            {
                Biome.Jungle => Variant == 2 ? (0f, 7f, 0f) : (0.25f + Variant * 0.15f, TrunkHeight + 1.5f + Variant * 0.5f, 0.1f),
                Biome.Swamp => (0f, TrunkHeight + 2.1f, 0f),
                _ => (0f, 6.5f, 0f),
            },
        };
        return Position + Vector3.Transform(new Vector3(ahead, height, side) * Scale, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw));
    }
}

/// <summary>What is gone from a tile: one bit for each spot.</summary>
public readonly record struct GoneProps(ulong Rooted, ulong Finds, ulong Plants = 0)
{
    public bool Has(int index) => ((index < Prop.FirstFind ? Rooted : index < Prop.FirstPlant ? Finds : Plants) >> (index & 63) & 1) != 0;

    public GoneProps With(int index)
    {
        ulong bit = 1ul << (index & 63);
        return index < Prop.FirstFind ? this with { Rooted = Rooted | bit } : index < Prop.FirstPlant ? this with { Finds = Finds | bit } : this with { Plants = Plants | bit };
    }

    /// <summary>With a find or plant that has come back. New trees are kept apart from this, see <see cref="NewTree"/>.</summary>
    public GoneProps Without(int index)
    {
        ulong bit = 1ul << (index & 63);
        return index < Prop.FirstPlant ? this with { Finds = Finds & ~bit } : this with { Plants = Plants & ~bit };
    }
}

/// <summary>One kind of plant to pick.</summary>
/// <param name="Grows">The chance of one in each 8 m square of a region.</param>
public sealed record WildPlant(PropKind Kind, ItemKind Item, int Count, IReadOnlyDictionary<Biome, float> Grows);

/// <param name="RegrowMinutes">How long after picking a plant is back.</param>
public sealed record WildRules(float RegrowMinutes, IReadOnlyList<WildPlant> Plants)
{
    public int RegrowSeconds => Math.Max(1, (int)MathF.Round(RegrowMinutes * 60f));
}

/// <summary>
/// Works out where trees, boulders, finds and plants are, the same way on every computer, without storing them. Only what
/// has been taken away is remembered.
/// </summary>
public sealed class Flora(LandMap land)
{
    private const int Cell = 8, CellsPerTile = TerrainMap.TileSize / Cell;
    /// <summary>Kept clear of trees and boulders around each start point.</summary>
    private const float Clearing = 30f;
    /// <summary>More lies around here, so that a new player finds enough for a first tool.</summary>
    private const float Beginnings = 60f;

    /// <summary>Where the air is poison. Some plants only grow there.</summary>
    public BadAir Air { get; } = new(land);
    private readonly Noise _groves = new(9001u);
    private readonly Dictionary<(int, int), Prop[]> _tiles = [], _finds = [], _plants = [];
    private WildRules? _wild;
    private readonly Dictionary<(int X, int Z), GoneProps> _gone = [];
    /// <summary>Trees that grew since the world was made, and what is rooted in those tiles in all.</summary>
    private readonly Dictionary<(int X, int Z), NewTree[]> _new = [];
    private readonly Dictionary<(int X, int Z), Prop[]> _rooted = [];

    /// <summary>How high the ground is now, or NaN. Whatever is rooted goes up with it. Without this it stands on the ground as it was when the world was made.</summary>
    public Func<int, int, float>? Ground { get; init; }

    /// <summary>Raised after something in a tile was taken away, came back or was lifted.</summary>
    public event Action<(int X, int Z)>? Changed;

    /// <summary>What plants there are, or null for none. The same on the server and every client.</summary>
    public WildRules? Wild
    {
        get => _wild;
        set
        {
            _wild = value;
            _plants.Clear();
        }
    }

    /// <summary>
    /// Every tree and boulder in one 64 m tile, gone or not. A new tree replaces what was in its spot before. The same list until that changes.
    /// </summary>
    public IReadOnlyList<Prop> InTile((int X, int Z) tile) => _rooted.TryGetValue(tile, out var all) ? all : Natural(tile);

    private Prop[] Natural((int X, int Z) tile) => List(_tiles, tile, 0);

    /// <summary>The tree or boulder that this spot had when the world was made.</summary>
    public Prop? NaturalAt(PropId id)
    {
        foreach (var p in Natural(id.Tile))
            if (p.Index == id.Index)
                return p;
        return null;
    }

    /// <summary>Every branch and stone that ever lay in a tile, gone or not.</summary>
    public IReadOnlyList<Prop> FindsIn((int X, int Z) tile) => List(_finds, tile, Prop.FirstFind);

    /// <summary>Every plant that can grow in a tile, picked or not.</summary>
    public IReadOnlyList<Prop> PlantsIn((int X, int Z) tile) => List(_plants, tile, Prop.FirstPlant);

    private Prop[] List(Dictionary<(int, int), Prop[]> known, (int X, int Z) tile, int first)
    {
        if (known.TryGetValue(tile, out var props))
            return props;
        var list = new List<Prop>();
        for (int i = 0; i < CellsPerTile * CellsPerTile; i++)
        {
            int x = tile.X * TerrainMap.TileSize + i % CellsPerTile * Cell, z = tile.Z * TerrainMap.TileSize + i / CellsPerTile * Cell;
            if ((first == 0 ? InCell(x, z) : first == Prop.FirstFind ? FindInCell(x, z) : PlantInCell(x, z)) is { } prop)
                list.Add(prop with { Index = (byte)(first + i) });
        }
        return known[tile] = [.. list];
    }

    public GoneProps GoneIn((int X, int Z) tile) => _gone.GetValueOrDefault(tile);
    public IEnumerable<KeyValuePair<(int X, int Z), GoneProps>> Gone => _gone;
    /// <summary>Every tile that is no longer as it was when the world was made.</summary>
    public IEnumerable<(int X, int Z)> ChangedTiles => _gone.Keys.Concat(_new.Keys.Where(t => !_gone.ContainsKey(t)));
    public IReadOnlyList<NewTree> NewIn((int X, int Z) tile) => _new.GetValueOrDefault(tile) ?? [];

    public bool Stands((int X, int Z) tile, in Prop prop)
    {
        if (!GoneIn(tile).Has(prop.Index))
            return true;
        if (prop.Index < Prop.FirstFind && _new.TryGetValue(tile, out var trees))
            foreach (var t in trees)
                if (t.Index == prop.Index && t.Grown)
                    return true;
        return false;
    }

    /// <summary>Whatever is growing in a spot, or null.</summary>
    public NewTree? NewAt(PropId id)
    {
        foreach (var t in NewIn(id.Tile))
            if (t.Index == id.Index)
                return t;
        return null;
    }

    /// <summary>Seedlings in a tile, as small as they look. Their height is that of the untouched ground.</summary>
    public IEnumerable<Prop> SeedlingsIn((int X, int Z) tile)
    {
        foreach (var t in NewIn(tile))
            if (!t.Grown)
                yield return PropOf(tile, t) with { Scale = SeedlingScale };
    }

    public const float SeedlingScale = 0.16f;

    public bool SeedlingNear(float x, float z, float reach)
    {
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(x - reach), (int)MathF.Floor(z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(x + reach), (int)MathF.Floor(z + reach));
        for (int tx = x0; tx <= x1; tx++)
            for (int tz = z0; tz <= z1; tz++)
                foreach (var t in NewIn((tx, tz)))
                    if (!t.Grown && t.At((tx, tz)) is var at && Vector2.Distance(new(at.X, at.Z), new(x, z)) < reach)
                        return true;
        return false;
    }

    private Prop PropOf((int X, int Z) tile, in NewTree t)
    {
        var (x, z) = t.At(tile);
        uint h = Hash(x, z, 10u);
        return new Prop(t.Kind, new Vector3(x, t.Grown ? t.Y : land.HeightAt(x, z), z), Prop.SmallestTree + (h & 0xFF) / 255f * 0.6f, (h >> 8 & 0xFF) / 256f * MathF.Tau, t.Index);
    }

    /// <summary>Changes everything about a tile at once.</summary>
    public void Set((int X, int Z) tile, GoneProps gone, NewTree[] trees)
    {
        bool same = NewIn(tile).SequenceEqual(trees);
        if (same && GoneIn(tile) == gone)
            return;
        if (gone != GoneIn(tile))
            _gone[tile] = gone;
        if (!same)
        {
            if (trees.Length > 0)
                _new[tile] = trees;
            else
            {
                _new.Remove(tile);
                // Still a changed tile, or someone who was away would go on seeing the tree.
                _gone.TryAdd(tile, gone);
            }
            Root(tile);
        }
        Changed?.Invoke(tile);
    }

    /// <summary>Works out what is rooted in a tile. The list is only replaced if what stands is different, because collision is built from it.</summary>
    private bool Root((int X, int Z) tile)
    {
        var grown = NewIn(tile).Where(t => t.Grown).ToList();
        var natural = Natural(tile);
        Prop[] all = [.. natural.Where(p => grown.TrueForAll(t => t.Index != p.Index)).Concat(grown.Select(t => PropOf(tile, t))).OrderBy(p => p.Index).Select(Lifted)];
        if (all.SequenceEqual(InTile(tile)))
            return false;
        if (all.SequenceEqual(natural))
            _rooted.Remove(tile);
        else
            _rooted[tile] = all;
        return true;
    }

    private float GroundUnder(in Prop p) => Ground?.Invoke((int)p.Position.X, (int)p.Position.Z) is { } y && float.IsFinite(y) ? y : p.Position.Y;
    private Prop Lifted(Prop p) => GroundUnder(p) is var y && MathF.Abs(y - p.Position.Y) > 0.02f ? p with { Position = p.Position with { Y = y } } : p;

    /// <summary>Takes trees and boulders along that stand on ground which rose or sank.</summary>
    /// <param name="slack">What is no further off than this can wait.</param>
    public void Follow(in GroundRect rect, float slack)
    {
        var (x0, z0) = TerrainMap.TileOf(rect.MinX, rect.MinZ);
        var (x1, z1) = TerrainMap.TileOf(rect.MaxX, rect.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                bool off = false;
                foreach (var p in InTile((x, z)))
                    off |= MathF.Abs(GroundUnder(p) - p.Position.Y) > MathF.Max(slack, 0.02f);
                if (off && Root((x, z)))
                    Changed?.Invoke((x, z));
            }
    }

    /// <summary>Puts a new tree or seedling in its spot, or takes away the one that is there.</summary>
    public void SetNew((int X, int Z) tile, byte index, NewTree? tree) =>
        Set(tile, GoneIn(tile), [.. NewIn(tile).Where(t => t.Index != index), .. tree is { } t ? new[] { t } : []]);

    public void SetGone((int X, int Z) tile, GoneProps gone)
    {
        if (GoneIn(tile) == gone)
            return;
        _gone[tile] = gone;
        Changed?.Invoke(tile);
    }

    /// <summary>Takes away what stands, lies or grows in a spot. A seedling goes too.</summary>
    public void Remove(PropId id) => Set(id.Tile, id.Index >= Prop.FirstFind || NaturalAt(id) != null ? GoneIn(id.Tile).With(id.Index) : GoneIn(id.Tile),
        [.. NewIn(id.Tile).Where(t => t.Index != id.Index)]);

    /// <summary>The tree, boulder, find or plant with this name, unless it is gone or never was.</summary>
    public Prop? Find(PropId id) => At(id) is { } p && Stands(id.Tile, p) ? p : null;

    /// <summary>The same, but whether it is gone or not.</summary>
    public Prop? At(PropId id)
    {
        foreach (var p in id.Index < Prop.FirstFind ? InTile(id.Tile) : id.Index < Prop.FirstPlant ? FindsIn(id.Tile) : PlantsIn(id.Tile))
            if (p.Index == id.Index)
                return p;
        return null;
    }

    /// <summary>True if this ground belongs to a tree or boulder.</summary>
    public bool Covers(int x, int z)
    {
        // Nothing reaches further than one cell past its own.
        for (int dz = -Cell; dz <= Cell; dz += Cell)
            for (int dx = -Cell; dx <= Cell; dx += Cell)
            {
                var tile = TerrainMap.TileOf(x + dx, z + dz);
                foreach (var p in InTile(tile))
                {
                    float ox = p.Position.X - x, oz = p.Position.Z - z;
                    if (ox * ox + oz * oz < p.Footprint * p.Footprint && Stands(tile, p))
                        return true;
                }
            }
        return false;
    }

    /// <summary>The top of the leafy tree above someone, or null. Dead trees keep nothing off.</summary>
    public float? CrownOver(Vector3 feet)
    {
        const float around = CrownRadius * Prop.LargestTree;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(feet.X - around), (int)MathF.Floor(feet.Z - around));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(feet.X + around), (int)MathF.Floor(feet.Z + around));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                foreach (var p in InTile((x, z)))
                {
                    float ox = p.Position.X - feet.X, oz = p.Position.Z - feet.Z, reach = CrownRadius * p.Scale, top = p.Position.Y + Prop.TrunkHeight * p.Scale;
                    if (p.Kind is PropKind.Broadleaf or PropKind.Pine && ox * ox + oz * oz < reach * reach && feet.Y < top && Stands((x, z), p))
                        return top;
                }
        return null;
    }

    /// <summary>The foot of the nearest standing tree, or null.</summary>
    public Vector3? TreeNear(float x, float z, float reach)
    {
        Vector3? best = null;
        float nearest = reach * reach;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(x - reach), (int)MathF.Floor(z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(x + reach), (int)MathF.Floor(z + reach));
        for (int tz = z0; tz <= z1; tz++)
            for (int tx = x0; tx <= x1; tx++)
                foreach (var p in InTile((tx, tz)))
                    if (p.Kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree && Vector2.DistanceSquared(new(p.Position.X, p.Position.Z), new(x, z)) is var d && d < nearest && Stands((tx, tz), p))
                        (best, nearest) = (p.Position, d);
        return best;
    }

    /// <summary>Every tree and boulder that stands this close to a place, on the map.</summary>
    public IEnumerable<(PropId Id, Prop Prop)> StandingNear(float x, float z, float reach)
    {
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(x - reach), (int)MathF.Floor(z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(x + reach), (int)MathF.Floor(z + reach));
        for (int tz = z0; tz <= z1; tz++)
            for (int tx = x0; tx <= x1; tx++)
                foreach (var p in InTile((tx, tz)))
                    if (Vector2.DistanceSquared(new(p.Position.X, p.Position.Z), new(x, z)) < reach * reach && Stands((tx, tz), p))
                        yield return (new PropId((short)tx, (short)tz, p.Index), p);
    }

    /// <summary>How far the leaves of a tree of ordinary size reach.</summary>
    public const float CrownRadius = 2.2f;

    /// <summary>The nearest tree or boulder in front of someone, with how far it is. Client and server use the same answer.</summary>
    public (PropId Id, Prop Prop, float Distance)? InFront(Vector3 feet, Vector3 forward, float reach)
    {
        (PropId, Prop, float)? best = null;
        float nearest = reach, around = reach + Prop.LargestRock;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(feet.X - around), (int)MathF.Floor(feet.Z - around));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(feet.X + around), (int)MathF.Floor(feet.Z + around));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                foreach (var p in InTile((x, z)))
                {
                    var to = new Vector3(p.Position.X - feet.X, 0f, p.Position.Z - feet.Z);
                    float middle = to.Length(), chest = feet.Y + 0.9f - p.Position.Y;
                    // Measured to its surface, but as if it were as thin as a trunk.
                    float distance = MathF.Max(0f, middle - p.Radius) + Prop.TrunkRadius;
                    if (distance >= nearest || (p.Kind == PropKind.Rock ? MathF.Abs(chest) > p.Scale + 1.2f : chest < -1f || chest > Prop.TrunkHeight * p.Scale + 0.5f))
                        continue;
                    // Someone standing on a boulder hits it whichever way they look.
                    if (middle > p.Radius && Vector3.Dot(to, forward) < 0.5f * middle || !Stands((x, z), p))
                        continue;
                    (best, nearest) = ((new PropId((short)x, (short)z, p.Index), p, distance), distance);
                }
        return best;
    }

    private Prop? InCell(int x0, int z0)
    {
        uint h = Hash(x0, z0, 1u);
        int x = x0 + 1 + (int)(h % 6), z = z0 + 1 + (int)(h / 6 % 6);
        float roll = Roll(x0, z0, 2u), size = Roll(x0, z0, 3u);
        float grove = _groves.Fractal(x * 0.014f, z * 0.014f, 2);
        // Chance of a tree, then of a boulder
        var (kind, trees, rocks) = land.BiomeAt(x, z) switch
        {
            Biome.Meadow => (PropKind.Broadleaf, grove > 0.2f ? 0.3f : 0.006f, 0.012f),
            Biome.Forest => (grove > 0.25f ? PropKind.Pine : PropKind.Broadleaf, grove < -0.4f ? 0.12f : 0.62f, 0.02f),
            Biome.Highlands => (PropKind.Pine, grove > 0.2f ? 0.16f : 0.02f, 0.06f),
            Biome.Mountains => (PropKind.Pine, land.HeightAt(x, z) < 90f && grove > -0.1f ? 0.25f : 0f, 0.05f),
            Biome.Canyon => (PropKind.DeadTree, 0.02f, 0.06f),
            Biome.Swamp => (grove > 0.1f ? PropKind.Broadleaf : PropKind.DeadTree, grove > 0.1f ? 0.3f : 0.13f, 0.008f),
            Biome.Jungle => (PropKind.Broadleaf, grove < -0.5f ? 0.2f : 0.72f, 0.03f),
            Biome.Volcanic => (PropKind.DeadTree, 0.012f, 0.09f),
            _ => default,
        };
        if (roll >= trees + rocks)
            return null;
        if (roll >= trees)
            kind = PropKind.Rock;
        if (!Fits(x, z, 3, 2.2f) || NearStart(x, z, Clearing))
            return null;
        float scale = kind == PropKind.Rock ? Prop.SmallestRock + size * size * 2.4f : Prop.SmallestTree + size * 0.6f;
        return new Prop(kind, new Vector3(x, land.HeightAt(x, z), z), scale, (h >> 8 & 0xFF) / 256f * MathF.Tau, 0);
    }

    private Prop? FindInCell(int x0, int z0)
    {
        uint h = Hash(x0, z0, 4u);
        float x = x0 + 0.5f + h % 8, z = z0 + 0.5f + h / 8 % 8, roll = Roll(x0, z0, 5u);
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        var (branches, stones) = NearStart(x, z, Beginnings) ? (0.22f, 0.22f) : land.BiomeAt(ix, iz) switch
        {
            Biome.Meadow => (0.05f, 0.05f),
            Biome.Forest => (0.2f, 0.04f),
            Biome.Highlands => (0.05f, 0.1f),
            Biome.Mountains => (0.04f, 0.1f),
            Biome.Canyon => (0.07f, 0.1f),
            Biome.Swamp => (0.16f, 0.02f),
            Biome.Jungle => (0.2f, 0.03f),
            Biome.Volcanic => (0.02f, 0.14f),
            _ => default,
        };
        if (roll >= branches + stones || !Fits(ix, iz, 1, 1f) || InsideRooted(x0, z0, x, z))
            return null;
        return new Prop(roll < branches ? PropKind.Branch : PropKind.Stone, new Vector3(x, land.SurfaceAt(x, z), z),
            0.8f + Roll(x0, z0, 6u) * 0.4f, (h >> 8 & 0xFF) / 256f * MathF.Tau, 0);
    }

    private Prop? PlantInCell(int x0, int z0)
    {
        if (_wild == null)
            return null;
        uint h = Hash(x0, z0, 7u);
        float x = x0 + 0.5f + h % 8, z = z0 + 0.5f + h / 8 % 8, roll = Roll(x0, z0, 8u);
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        var biome = land.BiomeAt(ix, iz);
        foreach (var plant in _wild.Plants)
        {
            if (plant.Kind == PropKind.Lotus && !Air.Holds(new Vector3(x, land.SurfaceAt(x, z), z)))
                continue;
            roll -= plant.Grows.GetValueOrDefault(biome);
            if (roll >= 0f)
                continue;
            // Nor on top of a branch or stone, or only one of them could be aimed at.
            if (!Fits(ix, iz, 1, 1f) || InsideRooted(x0, z0, x, z)
                || (FindInCell(x0, z0) is { } find && Vector2.Distance(new(find.Position.X, find.Position.Z), new(x, z)) < 0.9f))
                return null;
            return new Prop(plant.Kind, new Vector3(x, land.SurfaceAt(x, z), z), 0.85f + Roll(x0, z0, 9u) * 0.35f, (h >> 8 & 0xFF) / 256f * MathF.Tau, 0);
        }
        return null;
    }

    /// <summary>Whether a spot is inside a tree or boulder of its own cell or one beside it.</summary>
    private bool InsideRooted(int x0, int z0, float x, float z)
    {
        for (int dz = -Cell; dz <= Cell; dz += Cell)
            for (int dx = -Cell; dx <= Cell; dx += Cell)
                if (InCell(x0 + dx, z0 + dz) is { } p && Vector2.Distance(new(p.Position.X, p.Position.Z), new(x, z)) < p.Radius + 0.4f)
                    return true;
        return false;
    }

    /// <summary>Dry, fairly level ground away from the cliff edge.</summary>
    private bool Fits(int x, int z, int near, float slope)
    {
        float y = land.HeightAt(x, z);
        for (int dz = -near; dz <= near; dz += near)
            for (int dx = -near; dx <= near; dx += near)
                if (land.IsBedrock(x + dx, z + dz) || land.IsRoad(x + dx, z + dz) || land.HasWater(x + dx, z + dz) || !(MathF.Abs(land.HeightAt(x + dx, z + dz) - y) < slope))
                    return false;
        return true;
    }

    /// <summary>Whether more branches and stones lie here, for new players.</summary>
    public bool IsBeginning(float x, float z) => NearStart(x, z, Beginnings);

    private bool NearStart(float x, float z, float distance)
    {
        foreach (var start in land.Starts)
            if ((start.X - x) * (start.X - x) + (start.Z - z) * (start.Z - z) < distance * distance)
                return true;
        return false;
    }

    private static float Roll(int x, int z, uint salt) => (Hash(x, z, salt) & 0xFFFF) / 65536f;

    private static uint Hash(int x, int z, uint salt)
    {
        uint h = salt * 0x9E3779B9u ^ (uint)x * 0x85EBCA77u ^ (uint)z * 0xC2B2AE3Du;
        h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
        h = (h ^ (h >> 12)) * 0x297A2D39u;
        return h ^ (h >> 15);
    }
}
