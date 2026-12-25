using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws the ground as one mesh per tile, rebuilding a tile when someone digs in it.</summary>
public partial class GroundView : Node3D
{
    private const int TilesPerFrame = 4;

    private readonly TerrainMap _map = null!;
    private readonly Dictionary<(int, int), MeshInstance3D> _tiles = [];
    private readonly Queue<(int X, int Z)> _waiting = new();
    private readonly HashSet<(int X, int Z)> _urgent = [];
    private readonly HashSet<uint> _cellars = [];
    private readonly StandardMaterial3D _grass = new() { AlbedoColor = new Color(0.42f, 0.65f, 0.28f), Roughness = 1f };
    private readonly StandardMaterial3D _stone = new() { AlbedoColor = new Color(0.55f, 0.52f, 0.5f), Roughness = 1f };

    public GroundView() { }

    public GroundView(TerrainMap map)
    {
        _map = map;
        map.Changed += r =>
        {
            var (x0, z0) = TerrainMap.TileOf(r.MinX - 1, r.MinZ - 1);
            var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    _urgent.Add((x, z));
        };
        int range = (int)(map.Land.Radius / TerrainMap.TileSize) + 1;
        foreach (var t in from x in Enumerable.Range(-range, range * 2) from z in Enumerable.Range(-range, range * 2)
                          orderby x * x + z * z select (x, z))
            _waiting.Enqueue(t);
    }

    public override void _Process(double delta)
    {
        foreach (var t in _urgent)
            Build(t);
        _urgent.Clear();
        for (int i = 0; i < TilesPerFrame && _waiting.TryDequeue(out var t); i++)
            Build(t);
        if (_cellars.Count == _map.Cellars.Count)
            return;
        foreach (var cellar in _map.Cellars)
            if (_cellars.Add(cellar.Id))
                foreach (var (center, size) in cellar.Boxes())
                    AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = size.ToGodot() }, Position = center.ToGodot(), MaterialOverride = _stone,
                    });
    }

    private void Build((int X, int Z) tile)
    {
        const int size = TerrainMap.TileSize;
        int ox = tile.X * size, oz = tile.Z * size;
        // One extra point all around, so shading matches across tile borders.
        var h = new float[size + 3, size + 3];
        for (int z = 0; z < size + 3; z++)
            for (int x = 0; x < size + 3; x++)
                h[x, z] = _map.HeightAt(ox + x - 1, oz + z - 1);

        var vertices = new Vector3[(size + 1) * (size + 1)];
        var normals = new Vector3[vertices.Length];
        for (int z = 0; z <= size; z++)
            for (int x = 0; x <= size; x++)
            {
                float here = h[x + 1, z + 1];
                float Near(int dx, int dz) => float.IsNaN(h[x + 1 + dx, z + 1 + dz]) ? here : h[x + 1 + dx, z + 1 + dz];
                int i = z * (size + 1) + x;
                vertices[i] = new Vector3(ox + x, float.IsNaN(here) ? 0 : here, oz + z);
                normals[i] = float.IsNaN(here) ? Vector3.Up
                    : new Vector3(Near(-1, 0) - Near(1, 0), 2f, Near(0, -1) - Near(0, 1)).Normalized();
            }
        var indices = new List<int>(size * size * 6);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                if (float.IsNaN(h[x + 1, z + 1] + h[x + 2, z + 1] + h[x + 1, z + 2] + h[x + 2, z + 2]))
                    continue;
                int a = z * (size + 1) + x, b = a + 1, c = a + size + 1, d = c + 1;
                indices.AddRange([a, b, c, b, d, c]);
            }
        if (!_tiles.TryGetValue(tile, out var view))
            AddChild(_tiles[tile] = view = new MeshInstance3D { MaterialOverride = _grass });
        view.Mesh = null;
        if (indices.Count == 0)
            return;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        view.Mesh = mesh;
    }
}
