using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloudwall.Shared.Net;

/// <summary>Buckets entities into square cells so finding what's near a player never scans the whole world.</summary>
public sealed class InterestGrid(float cellSize = SimConfig.InterestCell)
{
    private readonly Dictionary<long, List<uint>> _cells = [];
    private readonly Dictionary<uint, long> _where = [];

    public int Count => _where.Count;

    private long CellOf(Vector3 p) => Key((int)MathF.Floor(p.X / cellSize), (int)MathF.Floor(p.Z / cellSize));
    private static long Key(int x, int z) => ((long)x << 32) | (uint)z;

    /// <summary>Adds the entity, or moves it if it is already in the grid.</summary>
    public void Set(uint id, Vector3 position)
    {
        long cell = CellOf(position);
        ref long current = ref CollectionsMarshal.GetValueRefOrAddDefault(_where, id, out bool exists);
        if (exists)
        {
            if (current == cell)
                return;
            RemoveFromCell(current, id);
        }
        current = cell;
        if (!_cells.TryGetValue(cell, out var list))
            _cells[cell] = list = [];
        list.Add(id);
    }

    public void Remove(uint id)
    {
        if (_where.Remove(id, out long cell))
            RemoveFromCell(cell, id);
    }

    private void RemoveFromCell(long cell, uint id)
    {
        var list = _cells[cell];
        int i = list.IndexOf(id);
        list[i] = list[^1];
        list.RemoveAt(list.Count - 1);
        if (list.Count == 0)
            _cells.Remove(cell);
    }

    /// <summary>Collects everything in cells touching the radius. Callers do the exact distance check.</summary>
    public void Query(Vector3 center, float radius, List<uint> results)
    {
        int x0 = (int)MathF.Floor((center.X - radius) / cellSize), x1 = (int)MathF.Floor((center.X + radius) / cellSize);
        int z0 = (int)MathF.Floor((center.Z - radius) / cellSize), z1 = (int)MathF.Floor((center.Z + radius) / cellSize);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (_cells.TryGetValue(Key(x, z), out var list))
                    results.AddRange(list);
    }
}
