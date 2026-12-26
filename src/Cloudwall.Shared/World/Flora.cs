using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>Branch and Stone are small things lying around that can be picked up. The rest is rooted and solid.</summary>
public enum PropKind : byte { Broadleaf, Pine, DeadTree, Rock, Branch, Stone }

/// <summary>Names one tree, boulder or find for ever. Each has a spot of its own in its tile.</summary>
public readonly record struct PropId(short TileX, short TileZ, byte Index)
{
    public (int X, int Z) Tile => (TileX, TileZ);

    public void Write(PacketWriter w)
    {
        w.Int16(TileX);
        w.Int16(TileZ);
        w.Byte(Index);
    }

    public static PropId Read(ref PacketReader r) => new(r.Int16(), r.Int16(), r.Byte());
}

/// <summary>A tree, boulder or find. Trees are solid up to their crown, boulders are round, finds aren't solid.</summary>
/// <param name="Index">Its spot in the tile: 0-63 for rooted things, 64-127 for finds.</param>
public readonly record struct Prop(PropKind Kind, Vector3 Position, float Scale, float Yaw, byte Index)
{
    public const float TrunkRadius = 0.32f, TrunkHeight = 4.2f;
    public const float SmallestTree = 0.85f, LargestTree = 1.45f, SmallestRock = 0.5f, LargestRock = 2.9f;

    public bool IsTree => Kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree;
    public float Radius => Kind == PropKind.Rock ? Scale : TrunkRadius * Scale;
    /// <summary>How far from its center the ground can't be dug.</summary>
    public float Footprint => Radius + 0.6f;
    /// <summary>0 for the smallest of its kind, 1 for the largest.</summary>
    public float Size => Math.Clamp(Kind == PropKind.Rock
        ? (Scale - SmallestRock) / (LargestRock - SmallestRock) : (Scale - SmallestTree) / (LargestTree - SmallestTree), 0f, 1f);
    /// <summary>Which of a few looks it has.</summary>
    public byte Variant => (byte)((int)(Yaw * 100f) % 3);
}

/// <summary>What is gone from a tile: one bit for each spot.</summary>
public readonly record struct GoneProps(ulong Rooted, ulong Finds)
{
    public bool Has(int index) => ((index < 64 ? Rooted : Finds) >> (index & 63) & 1) != 0;
    public GoneProps With(int index) => index < 64 ? this with { Rooted = Rooted | 1ul << index } : this with { Finds = Finds | 1ul << (index & 63) };
}

/// <summary>
/// Works out where trees, boulders and finds are, the same way on every computer, without storing them. Only what
/// has been taken away is remembered.
/// </summary>
public sealed class Flora(LandMap land)
{
    private const int Cell = 8, CellsPerTile = TerrainMap.TileSize / Cell;
    /// <summary>Kept clear of trees and boulders around each start point.</summary>
    private const float Clearing = 30f;
    /// <summary>More lies around here, so that a new player finds enough for a first tool.</summary>
    private const float Beginnings = 60f;

    private readonly Noise _groves = new(9001u);
    private readonly Dictionary<(int, int), Prop[]> _tiles = [], _finds = [];
    private readonly Dictionary<(int X, int Z), GoneProps> _gone = [];

    /// <summary>Raised after something in a tile was taken away or came back.</summary>
    public event Action<(int X, int Z)>? Changed;

    /// <summary>Every tree and boulder that was ever rooted in one 64 m tile, gone or not.</summary>
    public IReadOnlyList<Prop> InTile((int X, int Z) tile) => List(_tiles, tile, finds: false);

    /// <summary>Every branch and stone that ever lay in a tile, gone or not.</summary>
    public IReadOnlyList<Prop> FindsIn((int X, int Z) tile) => List(_finds, tile, finds: true);

    private Prop[] List(Dictionary<(int, int), Prop[]> known, (int X, int Z) tile, bool finds)
    {
        if (known.TryGetValue(tile, out var props))
            return props;
        var list = new List<Prop>();
        for (int i = 0; i < CellsPerTile * CellsPerTile; i++)
        {
            int x = tile.X * TerrainMap.TileSize + i % CellsPerTile * Cell, z = tile.Z * TerrainMap.TileSize + i / CellsPerTile * Cell;
            if ((finds ? FindInCell(x, z) : InCell(x, z)) is { } prop)
                list.Add(prop with { Index = (byte)(finds ? i + 64 : i) });
        }
        return known[tile] = [.. list];
    }

    public GoneProps GoneIn((int X, int Z) tile) => _gone.GetValueOrDefault(tile);
    public IEnumerable<KeyValuePair<(int X, int Z), GoneProps>> Gone => _gone;
    public bool Stands((int X, int Z) tile, in Prop prop) => !GoneIn(tile).Has(prop.Index);

    public void SetGone((int X, int Z) tile, GoneProps gone)
    {
        if (GoneIn(tile) == gone)
            return;
        _gone[tile] = gone;
        Changed?.Invoke(tile);
    }

    public void Remove(PropId id) => SetGone(id.Tile, GoneIn(id.Tile).With(id.Index));

    /// <summary>The tree, boulder or find with this name, unless it is gone or never was.</summary>
    public Prop? Find(PropId id)
    {
        foreach (var p in id.Index < 64 ? InTile(id.Tile) : FindsIn(id.Tile))
            if (p.Index == id.Index)
                return Stands(id.Tile, p) ? p : null;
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
            _ => default,
        };
        if (roll >= branches + stones || !Fits(ix, iz, 1, 1f))
            return null;
        // Not inside a tree or boulder. Their chance of being there is low, so this is rarely worked out.
        for (int dz = -Cell; dz <= Cell; dz += Cell)
            for (int dx = -Cell; dx <= Cell; dx += Cell)
                if (InCell(x0 + dx, z0 + dz) is { } p && Vector2.Distance(new(p.Position.X, p.Position.Z), new(x, z)) < p.Radius + 0.4f)
                    return null;
        return new Prop(roll < branches ? PropKind.Branch : PropKind.Stone, new Vector3(x, land.SurfaceAt(x, z), z),
            0.8f + Roll(x0, z0, 6u) * 0.4f, (h >> 8 & 0xFF) / 256f * MathF.Tau, 0);
    }

    /// <summary>Dry, fairly level ground away from the cliff edge.</summary>
    private bool Fits(int x, int z, int near, float slope)
    {
        float y = land.HeightAt(x, z);
        for (int dz = -near; dz <= near; dz += near)
            for (int dx = -near; dx <= near; dx += near)
                if (land.IsBedrock(x + dx, z + dz) || land.HasWater(x + dx, z + dz) || !(MathF.Abs(land.HeightAt(x + dx, z + dz) - y) < slope))
                    return false;
        return true;
    }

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
