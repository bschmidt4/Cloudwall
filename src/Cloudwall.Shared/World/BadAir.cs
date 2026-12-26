using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>
/// Hollows in the swamp where poison air gathers. They are worked out from the land alone, the same way on every computer, like trees.
/// </summary>
public sealed class BadAir(LandMap land)
{
    /// <summary>One low place in the swamp. The air is bad up to some way above its ground.</summary>
    public readonly record struct Hollow(Vector3 At, float Radius)
    {
        /// <summary>Whether someone standing there breathes it.</summary>
        /// <param name="swell">How many times as wide it is as usual.</param>
        public bool Holds(Vector3 feet, float swell = 1f) => feet.Y < At.Y + Depth && feet.Y > At.Y - 6f
            && Vector2.DistanceSquared(new(feet.X, feet.Z), new(At.X, At.Z)) < Radius * Radius * swell * swell;
    }

    /// <summary>How high above its ground the air is bad.</summary>
    public const float Depth = 2.6f;
    /// <summary>There is at most one in each square of this size. No hollow reaches further than half of that from its middle, even swollen.</summary>
    public const int Cell = 96;
    private const float Smallest = 12f, Largest = 20f, FromRoad = 8f, FromStart = 250f, Chance = 0.6f;
    private const int Tries = 8;

    private readonly Dictionary<(int, int), Hollow?> _known = [];

    /// <summary>The hollow in one square, or null.</summary>
    public Hollow? InCell((int X, int Z) cell)
    {
        if (!_known.TryGetValue(cell, out var hollow))
            _known[cell] = hollow = Find(cell);
        return hollow;
    }

    public static (int X, int Z) CellOf(float x, float z) => ((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell));

    /// <summary>Whether someone standing there breathes poison.</summary>
    public bool Holds(Vector3 feet, float swell = 1f)
    {
        var (cx, cz) = CellOf(feet.X, feet.Z);
        for (int z = cz - 1; z <= cz + 1; z++)
            for (int x = cx - 1; x <= cx + 1; x++)
                if (InCell((x, z))?.Holds(feet, swell) == true)
                    return true;
        return false;
    }

    /// <summary>All hollows whose middle is this close to a place.</summary>
    public IEnumerable<((int X, int Z) Cell, Hollow Hollow)> Near(float x, float z, float reach)
    {
        var (x0, z0) = CellOf(x - reach, z - reach);
        var (x1, z1) = CellOf(x + reach, z + reach);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                if (InCell((cx, cz)) is { } hollow && Vector2.Distance(new(hollow.At.X, hollow.At.Z), new(x, z)) < reach)
                    yield return ((cx, cz), hollow);
    }

    private Hollow? Find((int X, int Z) cell)
    {
        // Most of the land is no swamp, and need not be unpacked to know that.
        if (land.RoughlyAt((cell.X + 0.5f) * Cell, (cell.Z + 0.5f) * Cell).Biome != Biome.Swamp)
            return null;
        uint h = Hash(cell.X, cell.Z, 1u);
        if ((h & 0xFFFF) / 65536f >= Chance)
            return null;
        float radius = Smallest + (h >> 16) / 65536f * (Largest - Smallest);
        Hollow? lowest = null;
        for (uint i = 0; i < Tries; i++)
        {
            uint at = Hash(cell.X, cell.Z, 2u + i);
            int x = cell.X * Cell + (int)(at % Cell), z = cell.Z * Cell + (int)(at / Cell % Cell);
            float y = land.HeightAt(x, z);
            if (land.BiomeAt(x, z) == Biome.Swamp && !land.HasWater(x, z) && !(y >= lowest?.At.Y) && IsClear(x, z, radius))
                lowest = new Hollow(new Vector3(x, y, z), radius);
        }
        return lowest;
    }

    /// <summary>Whoever stays on a road, or has only just arrived, never breathes it.</summary>
    private bool IsClear(int x, int z, float radius)
    {
        foreach (var start in land.Starts)
            if (Vector2.Distance(new(start.X, start.Z), new(x, z)) < FromStart)
                return false;
        int reach = (int)(radius + FromRoad);
        for (int dz = -reach; dz <= reach; dz += 3)
            for (int dx = -reach; dx <= reach; dx += 3)
                if (land.IsRoad(x + dx, z + dz))
                    return false;
        return true;
    }

    private static uint Hash(int x, int z, uint salt)
    {
        uint h = salt * 0x9E3779B9u ^ (uint)x * 0x85EBCA77u ^ (uint)z * 0xC2B2AE3Du;
        h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
        h = (h ^ (h >> 12)) * 0x297A2D39u;
        return h ^ (h >> 15);
    }
}
