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
/// rebuilt when someone digs in it or the viewer moves nearer or further. Far away, whole blocks of tiles are drawn as
/// one rough mesh, so that a large land takes neither long to draw nor much memory.
/// </summary>
public partial class GroundView : Node3D
{
    private const double BudgetMs = 3, HurryMs = 10;

    private sealed class Tile
    {
        public required (int X, int Z) Key;
        public required bool AtEdge;
        public required MeshInstance3D View;
        /// <summary>Meters between points, or 0 if never built.</summary>
        public int Step;
    }

    /// <summary>Some tiles, drawn together while they are far away.</summary>
    private sealed class Block
    {
        public required (int X, int Z) Key;
        public MeshInstance3D? Far;
        /// <summary>Its tiles while it is near, or null.</summary>
        public List<Tile>? Tiles;
        /// <summary>Whether all of those are drawn, and shown instead.</summary>
        public bool Ready;
        /// <summary>Whether each tile shows as soon as it is drawn, because there is no rough mesh that it would lie in.</summary>
        public bool OneByOne;
    }

    private const int BlockTiles = 8, BlockSize = BlockTiles * TerrainMap.TileSize, FarStep = 16;
    /// <summary>How close a block is before its tiles are drawn one by one, and how much further away it must be again.</summary>
    private const float SplitAt = 640f, Slack = 90f;

    private readonly TerrainMap _map = null!;
    private readonly List<Block> _blocks = [];
    private readonly List<Tile> _tiles = [];
    private readonly Dictionary<(int X, int Z), Tile> _byKey = [];
    private readonly HashSet<(int X, int Z)> _urgent = [];
    /// <summary>Blocks in which someone raised the land, and when. Once that is over, they look different from afar.</summary>
    private readonly Dictionary<(int X, int Z), ulong> _risen = [];

    private void RenewFar()
    {
        const ulong after = 1000;
        foreach (var (key, when) in _risen)
        {
            if (Time.GetTicksMsec() - when < after)
                continue;
            _risen.Remove(key);
            if (_blocks.Find(b => b.Key == key) is { Far: { } far })
            {
                far.Mesh = BuildFar(key);
                RayScene.Renew(far);
            }
            return;
        }
    }
    private readonly Dictionary<uint, CellarView> _cellars = [];
    /// <summary>One that was drawn already.</summary>
    public CellarView? CellarOf(uint id) => _cellars.GetValueOrDefault(id);
    private readonly List<(float Order, Tile Tile, int Step)> _due = [];
    private readonly Material _ground = Look.Material("ground");
    private readonly Material _stone = Look.Material("rock", ("moss", 0f), ("open", 0f));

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
                {
                    _urgent.Add((x, z));
                    if (map.RaisedTiles.Contains((x, z)))
                        _risen[(Mathf.FloorToInt((float)x / BlockTiles), Mathf.FloorToInt((float)z / BlockTiles))] = Time.GetTicksMsec();
                }
        };
        int range = (int)(map.Land.Radius / BlockSize) + 1;
        for (int z = -range; z < range; z++)
            for (int x = -range; x < range; x++)
                if (LandIn(x * BlockSize, z * BlockSize, BlockSize).Any)
                    _blocks.Add(new Block { Key = (x, z) });
    }

    /// <summary>Whether there is any land in a square, and any void. Goes by the rough picture, a little beyond the square, so that no sliver is missed.</summary>
    private (bool Any, bool Edge) LandIn(int x0, int z0, int size)
    {
        const int step = LandMap.OverviewStep;
        bool any = false, edge = false;
        for (int z = -step; z <= size + step; z += step)
            for (int x = -step; x <= size + step; x += step)
                if (_map.Land.RoughlyAt(x0 + x, z0 + z).Biome == Biome.Void)
                    edge = true;
                else
                    any = true;
        return (any, edge);
    }

    /// <summary>How far a point is from a block, on the ground.</summary>
    private static float DistanceTo(Block b, Vector3 eye)
    {
        float x = MathF.Max(MathF.Max(b.Key.X * BlockSize - eye.X, eye.X - (b.Key.X + 1) * BlockSize), 0f);
        float z = MathF.Max(MathF.Max(b.Key.Z * BlockSize - eye.Z, eye.Z - (b.Key.Z + 1) * BlockSize), 0f);
        return MathF.Sqrt(x * x + z * z);
    }

    private void Split(Block block)
    {
        const int size = TerrainMap.TileSize;
        block.Tiles = [];
        block.OneByOne = block.Far == null;
        for (int z = block.Key.Z * BlockTiles; z < (block.Key.Z + 1) * BlockTiles; z++)
            for (int x = block.Key.X * BlockTiles; x < (block.Key.X + 1) * BlockTiles; x++)
            {
                var (any, edge) = LandIn(x * size, z * size, size);
                if (!any)
                    continue;
                // Otherwise nothing shows until all of the block is ready.
                var view = new MeshInstance3D { MaterialOverride = _ground, Visible = block.OneByOne };
                AddChild(view);
                var tile = new Tile { Key = (x, z), AtEdge = edge, View = view };
                block.Tiles.Add(tile);
                _tiles.Add(tile);
                _byKey[(x, z)] = tile;
            }
    }

    private void Join(Block block)
    {
        foreach (var tile in block.Tiles!)
        {
            tile.View.QueueFree();
            _byKey.Remove(tile.Key);
        }
        _tiles.RemoveAll(t => !_byKey.ContainsKey(t.Key));
        block.Tiles = null;
        block.Ready = block.OneByOne = false;
        block.Far!.Visible = true;
        RayScene.Renew(block.Far);
    }

    /// <summary>Decides which blocks are drawn as one. Returns whether this frame has done enough.</summary>
    private bool ChooseBlocks(Vector3 eye)
    {
        Block? wanted = null;
        float nearest = float.MaxValue;
        foreach (var block in _blocks)
        {
            float away = DistanceTo(block, eye);
            if (block.Tiles == null && away < SplitAt)
                Split(block);
            else if (block.Tiles != null && away > SplitAt + Slack && block.Far != null)
                Join(block);
            if (block is { Tiles: { } tiles, Ready: false } && tiles.TrueForAll(t => t.Step > 0))
            {
                block.Ready = true;
                if (block.Far != null)
                {
                    block.Far.Visible = false;
                    RayScene.Renew(block.Far);
                }
                foreach (var tile in tiles)
                {
                    tile.View.Visible = true;
                    RayScene.Renew(tile.View);
                }
            }
            // The rough ones are needed for what is far first, and later for when the viewer goes away.
            float order = block.Tiles == null ? away : away + 1e5f;
            if (block.Far == null && order < nearest)
                (wanted, nearest) = (block, order);
        }
        _complete = wanted == null;
        if (wanted == null)
            return false;
        using var turn = Pace.Take("ground far away", BudgetMs);
        if (!turn.Granted)
            return true;
        AddChild(wanted.Far = new MeshInstance3D
        {
            MaterialOverride = _ground, Mesh = BuildFar(wanted.Key), Visible = !wanted.Ready && !wanted.OneByOne,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        wanted.Far.AddToGroup(RayScene.Distant);
        return nearest < 1e5f;
    }

    private ArrayMesh? BuildFar((int X, int Z) key)
    {
        const int count = BlockSize / FarStep, row = count + 1;
        int ox = key.X * BlockSize, oz = key.Z * BlockSize;
        var land = _map.Land;
        bool raised = false;
        for (int i = 0; i < BlockTiles * BlockTiles; i++)
            raised |= _map.RaisedTiles.Contains((key.X * BlockTiles + i % BlockTiles, key.Z * BlockTiles + i / BlockTiles));
        // Walls are narrower than the points are apart, so the highest around each one counts.
        float Risen(float x, float z)
        {
            float most = 0f;
            for (int i = 0; raised && i < 25; i++)
                most = MathF.Max(most, _map.RiseAt((int)x + (i % 5 - 2) * 4, (int)z + (i / 5 - 2) * 4));
            return most;
        }
        var (vertices, normals, colors, solid) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new bool[row * row]);
        for (int z = 0; z <= count; z++)
            for (int x = 0; x <= count; x++)
            {
                float px = ox + x * FarStep, pz = oz + z * FarStep;
                var (h, biome, wet) = land.RoughlyAt(px, pz);
                solid[z * row + x] = biome != Biome.Void;
                if (biome == Biome.Void && MathF.Sqrt(px * px + pz * pz) is > 1f and var r)
                {
                    // Move points beyond the cliffs back onto them, so that the ground ends where the rock begins.
                    float outX = px / r, outZ = pz / r, edge = land.EdgeRadius(outX, outZ);
                    if (r - edge < FarStep * 1.5f)
                        (px, pz) = (outX * edge, outZ * edge);
                    (h, biome, wet) = land.RoughlyAt(outX * (edge - 8f), outZ * (edge - 8f));
                }
                float Near(int dx, int dz) => land.RoughlyAt(ox + x * FarStep + dx, oz + z * FarStep + dz) is { Biome: not Biome.Void } n ? n.Height + Risen(ox + x * FarStep + dx, oz + z * FarStep + dz) : h;
                h += Risen(px, pz);
                vertices.Add(new Vector3(px, h, pz));
                normals.Add(new Vector3(Near(-FarStep, 0) - Near(FarStep, 0), 2f * FarStep, Near(0, -FarStep) - Near(0, FarStep)).Normalized());
                colors.Add(new Color(0f, wet ? 1f : 0f, 0f));
            }
        var indices = new List<int>();
        for (int z = 0; z < count; z++)
            for (int x = 0; x < count; x++)
            {
                int a = z * row + x, b = a + 1, c = a + row, d = c + 1;
                if (solid[a] && solid[b] && solid[c] && solid[d])
                {
                    Square(indices, vertices[a].Y, vertices[b].Y, vertices[c].Y, vertices[d].Y, a, b, c, d);
                    continue;
                }
                if (solid[a] || solid[b] || solid[c])
                    indices.AddRange([a, b, c]);
                if (solid[b] || solid[d] || solid[c])
                    indices.AddRange([b, d, c]);
            }
        // Skirts, as between tiles, deep enough for the steepest walls
        void Skirt(int from, int by)
        {
            for (int k = 0; k < count; k++)
            {
                int a = from + k * by, b = a + by, first = vertices.Count;
                if (!solid[a] || !solid[b])
                    continue;
                foreach (int i in new[] { a, b })
                {
                    vertices.Add(vertices[i] - new Vector3(0, 14f, 0));
                    normals.Add(normals[i]);
                    colors.Add(colors[i]);
                }
                indices.AddRange([a, first, b, b, first, first + 1, a, b, first, b, first + 1, first]);
            }
        }
        Skirt(0, 1);
        Skirt(count * row, 1);
        Skirt(0, row);
        Skirt(count, row);
        return indices.Count == 0 ? null : Look.Mesh(vertices, normals, indices, colors);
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
        if (_risen.Count > 0)
            RenewFar();

        Vector3 eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        // Once all is there it only has to look again after a few steps.
        if (!_settled || eye.DistanceSquaredTo(_settledAt) > 4f)
            Bring(eye);

        if (_cellars.Count == _map.Cellars.Count)
            return;
        foreach (var cellar in _map.Cellars)
            if (!_cellars.ContainsKey(cellar.Id))
                AddChild(_cellars[cellar.Id] = new CellarView(_map, cellar, _stone));
    }

    private bool _settled;
    private Vector3 _settledAt;

    /// <summary>Makes the ground around the viewer as fine as it should be, a little at a time.</summary>
    private void Bring(Vector3 eye)
    {
        bool busy = ChooseBlocks(eye);
        const float half = TerrainMap.TileSize / 2f;
        _due.Clear();
        // Whoever has just come from far away stands on rough ground, or on none, until this block is done.
        var here = _blocks.Find(b => b.Tiles != null && !b.Ready && DistanceTo(b, eye) == 0f);
        foreach (var tile in _tiles)
        {
            float distance = new Vector2(tile.Key.X * 2 * half + half - eye.X, tile.Key.Z * 2 * half + half - eye.Z).Length();
            int step = StepAt(tile, distance);
            if (step != tile.Step)
                _due.Add((distance + (tile.Step == 0 ? 0f : 200f) - (here?.Tiles!.Contains(tile) == true ? 2000f : 0f), tile, step));
        }
        if (_due.Count > 0)
        {
            _due.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            if (here != null)
                Pace.Rush(0.1);
            using var turn = Pace.Take("ground", here != null ? HurryMs : busy ? BudgetMs / 2 : BudgetMs);
            if (turn.Granted)
                foreach (var (_, tile, step) in _due)
                {
                    Build(tile, step);
                    if (turn.Over)
                        break;
                }
        }
        // One more look after the last one was made, since only then its block can be shown.
        (_settled, _settledAt) = (_due.Count == 0 && _complete, eye);
    }

    /// <summary>Whether every block has its rough picture as well.</summary>
    private bool _complete;

    /// <summary>How much of the ground around each point is road, from 0 to 1, or null if there is none. Softer than whole meters would be.</summary>
    private float[]? RoadsIn(int ox, int oz, int step, int row)
    {
        int reach = Math.Max(2, step / 2 + 1), wide = TerrainMap.TileSize + 2 * reach + 1;
        // Each says how many there are to the left of it and above.
        var sums = new int[(wide + 1) * (wide + 1)];
        for (int z = 0; z < wide; z++)
            for (int x = 0, along = 0; x < wide; x++)
            {
                along += _map.Land.IsRoad(ox + x - reach, oz + z - reach) ? 1 : 0;
                sums[(z + 1) * (wide + 1) + x + 1] = sums[z * (wide + 1) + x + 1] + along;
            }
        if (sums[^1] == 0)
            return null;
        var part = new float[row * row];
        int size = 2 * reach + 1;
        for (int z = 0; z < row; z++)
            for (int x = 0; x < row; x++)
            {
                int left = x * step, top = z * step, right = left + size, bottom = top + size;
                part[z * row + x] = (sums[bottom * (wide + 1) + right] - sums[top * (wide + 1) + right] - sums[bottom * (wide + 1) + left] + sums[top * (wide + 1) + left]) / (float)(size * size);
            }
        return part;
    }

    /// <summary>Which way a square is cut into two triangles: along whichever diagonal is more level, so that ridges and the edges of gorges don't look like saws.</summary>
    private static void Square(List<int> indices, float ha, float hb, float hc, float hd, int a, int b, int c, int d)
    {
        if (MathF.Abs(ha - hd) < MathF.Abs(hb - hc) - 0.05f)
            indices.AddRange([a, b, d, a, d, c]);
        else
            indices.AddRange([a, b, c, b, d, c]);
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
        var roads = RoadsIn(ox, oz, step, row);
        for (int z = 0; z <= count; z++)
            for (int x = 0; x <= count; x++)
            {
                float here = h[x + 1, z + 1];
                float Near(int dx, int dz) => float.IsNaN(h[x + 1 + dx, z + 1 + dz]) ? here : h[x + 1 + dx, z + 1 + dz];
                bool gap = float.IsNaN(here);
                vertices.Add(new Vector3(ox + x * step, gap ? 0 : here, oz + z * step));
                normals.Add(gap ? Vector3.Up : new Vector3(Near(-1, 0) - Near(1, 0), 2f * step, Near(0, -1) - Near(0, 1)).Normalized());
                colors.Add(new Color(roads?[z * row + x] ?? 0f, 0f, 0f));
            }
        var indices = new List<int>(count * count * 6);
        for (int z = 0; z < count; z++)
            for (int x = 0; x < count; x++)
            {
                if (float.IsNaN(h[x + 1, z + 1] + h[x + 2, z + 1] + h[x + 1, z + 2] + h[x + 2, z + 2]))
                    continue;
                int a = z * row + x, b = a + 1, c = a + row, d = c + 1;
                // Where someone may stand it has to look just as it feels, or they would hang in the air beside an edge.
                if (step == 1)
                    indices.AddRange([a, b, c, b, d, c]);
                else
                    Square(indices, h[x + 1, z + 1], h[x + 2, z + 1], h[x + 1, z + 2], h[x + 2, z + 2], a, b, c, d);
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
        RayScene.Renew(tile.View);
    }
}
