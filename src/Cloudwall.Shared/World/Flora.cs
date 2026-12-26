using System.Numerics;

namespace Cloudwall.Shared.World;

public enum PropKind : byte { Broadleaf, Pine, DeadTree, Rock }

/// <summary>A tree or boulder. Trees are solid up to their crown, boulders are round.</summary>
public readonly record struct Prop(PropKind Kind, Vector3 Position, float Scale, float Yaw)
{
    public const float TrunkRadius = 0.32f, TrunkHeight = 4.2f;
    /// <summary>How far from its center the ground can't be dug.</summary>
    public float Footprint => (Kind == PropKind.Rock ? Scale : TrunkRadius * Scale) + 0.6f;
}

/// <summary>Works out where trees and boulders stand, the same way on every computer, without storing them.</summary>
public sealed class Flora(LandMap land)
{
    private const int Cell = 8;
    /// <summary>Kept clear around each start point.</summary>
    private const float Clearing = 30f;

    private readonly Noise _groves = new(9001u);
    private readonly Dictionary<(int, int), Prop[]> _tiles = [];

    /// <summary>Everything rooted in one 64 m tile.</summary>
    public IReadOnlyList<Prop> InTile((int X, int Z) tile)
    {
        if (_tiles.TryGetValue(tile, out var props))
            return props;
        var list = new List<Prop>();
        for (int cz = 0; cz < TerrainMap.TileSize; cz += Cell)
            for (int cx = 0; cx < TerrainMap.TileSize; cx += Cell)
                if (InCell(tile.X * TerrainMap.TileSize + cx, tile.Z * TerrainMap.TileSize + cz) is { } prop)
                    list.Add(prop);
        return _tiles[tile] = [.. list];
    }

    /// <summary>True if this ground belongs to a tree or boulder.</summary>
    public bool Covers(int x, int z)
    {
        // Nothing reaches further than one cell past its own.
        for (int dz = -Cell; dz <= Cell; dz += Cell)
            for (int dx = -Cell; dx <= Cell; dx += Cell)
                foreach (var p in InTile(TerrainMap.TileOf(x + dx, z + dz)))
                {
                    float ox = p.Position.X - x, oz = p.Position.Z - z;
                    if (ox * ox + oz * oz < p.Footprint * p.Footprint)
                        return true;
                }
        return false;
    }

    private Prop? InCell(int x0, int z0)
    {
        uint h = Hash(x0, z0, 1u);
        int x = x0 + 1 + (int)(h % 6), z = z0 + 1 + (int)(h / 6 % 6);
        float roll = (Hash(x0, z0, 2u) & 0xFFFF) / 65536f, size = (Hash(x0, z0, 3u) & 0xFFFF) / 65536f;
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
        float y = land.HeightAt(x, z);
        const int near = 3;
        for (int dz = -near; dz <= near; dz += near)
            for (int dx = -near; dx <= near; dx += near)
                if (land.IsBedrock(x + dx, z + dz) || land.HasWater(x + dx, z + dz) || !(MathF.Abs(land.HeightAt(x + dx, z + dz) - y) < 2.2f))
                    return null;
        foreach (var start in land.Starts)
            if ((start.X - x) * (start.X - x) + (start.Z - z) * (start.Z - z) < Clearing * Clearing)
                return null;
        float scale = kind == PropKind.Rock ? 0.5f + size * size * 2.4f : 0.85f + size * 0.6f;
        return new Prop(kind, new Vector3(x, y, z), scale, (h >> 8 & 0xFF) / 256f * MathF.Tau);
    }

    private static uint Hash(int x, int z, uint salt)
    {
        uint h = salt * 0x9E3779B9u ^ (uint)x * 0x85EBCA77u ^ (uint)z * 0xC2B2AE3Du;
        h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
        h = (h ^ (h >> 12)) * 0x297A2D39u;
        return h ^ (h >> 15);
    }
}
