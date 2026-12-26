using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Draws the ground as one mesh per tile: every meter up close, coarser with distance. A tile is
/// rebuilt when someone digs in it or the viewer moves nearer or further.
/// </summary>
public partial class GroundView : Node3D
{
    private const double BudgetMs = 3;

    private sealed class Tile
    {
        public required (int X, int Z) Key;
        public required bool AtEdge;
        public required MeshInstance3D View;
        /// <summary>Meters between points, or 0 if never built.</summary>
        public int Step;
    }

    private readonly TerrainMap _map = null!;
    private readonly List<Tile> _tiles = [];
    private readonly Dictionary<(int X, int Z), Tile> _byKey = [];
    private readonly HashSet<(int X, int Z)> _urgent = [];
    private readonly HashSet<uint> _cellars = [];
    private readonly List<(float Order, Tile Tile, int Step)> _due = [];
    private readonly Material _ground = Look.Material("ground");
    private readonly Material _stone = Look.Material("rock", ("moss", 0f));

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
        const int size = TerrainMap.TileSize;
        int range = (int)(map.Land.Radius / size) + 1;
        for (int z = -range; z < range; z++)
            for (int x = -range; x < range; x++)
            {
                int land = 0, points = 0;
                for (int dz = 0; dz <= size; dz += 4)
                    for (int dx = 0; dx <= size; dx += 4, points++)
                        land += map.Land.IsLand(x * size + dx, z * size + dz) ? 1 : 0;
                if (land == 0)
                    continue;
                var view = new MeshInstance3D { MaterialOverride = _ground };
                AddChild(view);
                var tile = new Tile { Key = (x, z), AtEdge = land < points, View = view };
                _tiles.Add(tile);
                _byKey[(x, z)] = tile;
            }
    }

    private static int StepAt(Tile tile, float distance)
    {
        static int Ideal(float d) => d < 150f ? 1 : d < 340f ? 2 : d < 700f ? 4 : 8;
        int step = Ideal(distance);
        // A little slack, so standing on a boundary doesn't rebuild the same tile over and over.
        if (tile.Step != 0 && step > tile.Step)
            step = Math.Max(tile.Step, Ideal(distance - 24f));
        return tile.AtEdge ? Math.Min(step, 2) : step;
    }

    public override void _Process(double delta)
    {
        foreach (var key in _urgent)
            if (_byKey.TryGetValue(key, out var tile) && tile.Step > 0)
                Build(tile, tile.Step);
        _urgent.Clear();

        Vector3 eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        const float half = TerrainMap.TileSize / 2f;
        _due.Clear();
        foreach (var tile in _tiles)
        {
            float distance = new Vector2(tile.Key.X * 2 * half + half - eye.X, tile.Key.Z * 2 * half + half - eye.Z).Length();
            int step = StepAt(tile, distance);
            if (step != tile.Step)
                _due.Add((distance + (tile.Step == 0 ? 0f : 200f), tile, step));
        }
        if (_due.Count > 0)
        {
            _due.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            long start = Stopwatch.GetTimestamp();
            foreach (var (_, tile, step) in _due)
            {
                Build(tile, step);
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > BudgetMs)
                    break;
            }
        }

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

    /// <summary>Placeholder ground colors. Alpha is how much of the meadow's painted green to use.</summary>
    private Color ColorAt(int x, int z, float height)
    {
        Color At(int px, int pz) => _map.Land.BiomeAt(px, pz) switch
        {
            Biome.Forest => new Color(0.045f, 0.075f, 0.022f, 0.35f),
            Biome.Highlands => new Color(0.17f, 0.15f, 0.06f, 0.5f),
            Biome.Mountains => new Color(0.16f, 0.17f, 0.16f, 0.15f).Lerp(new Color(0.72f, 0.77f, 0.84f, 0f), Mathf.SmoothStep(70f, 90f, height)),
            Biome.Canyon => new Color(0.38f, 0.18f, 0.085f, 0f),
            _ => new Color(0.1f, 0.16f, 0.03f, 1f),
        };
        const int blur = 5;
        return (At(x - blur, z) + At(x + blur, z) + At(x, z - blur) + At(x, z + blur)) * 0.25f;
    }

    private void Build(Tile tile, int step)
    {
        tile.Step = step;
        const int size = TerrainMap.TileSize;
        int count = size / step, row = count + 1;
        int ox = tile.Key.X * size, oz = tile.Key.Z * size;
        // One extra point all around, so shading matches across tile borders.
        var h = new float[count + 3, count + 3];
        for (int z = 0; z < count + 3; z++)
            for (int x = 0; x < count + 3; x++)
                h[x, z] = _map.HeightAt(ox + (x - 1) * step, oz + (z - 1) * step);

        var vertices = new List<Vector3>(row * row + row * 4);
        var normals = new List<Vector3>(vertices.Capacity);
        var colors = new List<Color>(vertices.Capacity);
        for (int z = 0; z <= count; z++)
            for (int x = 0; x <= count; x++)
            {
                float here = h[x + 1, z + 1];
                float Near(int dx, int dz) => float.IsNaN(h[x + 1 + dx, z + 1 + dz]) ? here : h[x + 1 + dx, z + 1 + dz];
                bool gap = float.IsNaN(here);
                vertices.Add(new Vector3(ox + x * step, gap ? 0 : here, oz + z * step));
                normals.Add(gap ? Vector3.Up : new Vector3(Near(-1, 0) - Near(1, 0), 2f * step, Near(0, -1) - Near(0, 1)).Normalized());
                colors.Add(gap ? Colors.White : ColorAt(ox + x * step, oz + z * step, here));
            }
        var indices = new List<int>(count * count * 6);
        for (int z = 0; z < count; z++)
            for (int x = 0; x < count; x++)
            {
                if (float.IsNaN(h[x + 1, z + 1] + h[x + 2, z + 1] + h[x + 1, z + 2] + h[x + 2, z + 2]))
                    continue;
                int a = z * row + x, b = a + 1, c = a + row, d = c + 1;
                indices.AddRange([a, b, c, b, d, c]);
            }
        // A hanging skirt hides the cracks where a neighbor is drawn at a different detail.
        // It must reach the lowest ground the coarsest neighbor could skip over.
        const int coarsest = 8;
        void Skirt(Func<int, int> at)
        {
            var (from, to) = (vertices[at(0)], vertices[at(count)]);
            var lowest = new float[size / coarsest];
            for (int i = 0; i < lowest.Length; i++)
            {
                lowest[i] = float.MaxValue;
                for (int m = 0; m <= coarsest; m++)
                {
                    var p = from.Lerp(to, (i * coarsest + m) / (float)size);
                    float y = _map.HeightAt(Mathf.RoundToInt(p.X), Mathf.RoundToInt(p.Z));
                    if (y < lowest[i])
                        lowest[i] = y;
                }
            }
            for (int k = 0; k < count; k++)
            {
                int a = at(k), b = at(k + 1);
                if (float.IsNaN(h[a % row + 1, a / row + 1]) || float.IsNaN(h[b % row + 1, b / row + 1]))
                    continue;
                int first = vertices.Count;
                foreach (int i in new[] { a, b })
                {
                    vertices.Add(vertices[i] with { Y = MathF.Min(vertices[i].Y, lowest[k * step / coarsest]) - 0.4f });
                    normals.Add(normals[i]);
                    colors.Add(colors[i]);
                }
                // Both sides, since either may face the viewer
                indices.AddRange([a, first, b, b, first, first + 1, a, b, first, b, first + 1, first]);
            }
        }
        Skirt(k => k);
        Skirt(k => count * row + k);
        Skirt(k => k * row);
        Skirt(k => k * row + count);

        tile.View.Mesh = indices.Count == 0 ? null : Look.Mesh(vertices, normals, indices, colors);
    }
}
