using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the surface of lakes, pools and rivers near the viewer. Further away the ground is only painted blue.</summary>
public partial class Water : Node3D
{
    private const int Size = TerrainMap.TileSize;
    private const float Range = 1500f;
    private const double BudgetMs = 1.5;
    /// <summary>How near a tile gets a finer mesh, so that waves can lift it, and how many squares it then has to a meter.</summary>
    private const float Near = Ripples.Reach + 4f;
    private const int Fine = 2;

    private readonly LandMap _land = null!;
    private readonly Material _material = Look.Material("water", ("picture", Art.Arts.Picture("water")));
    /// <summary>Tiles with water, and what is drawn there.</summary>
    private readonly Dictionary<(int X, int Z), MeshInstance3D?> _tiles = [];
    private readonly HashSet<(int X, int Z)> _fine = [];

    public Water() { }

    public Water(LandMap land)
    {
        _land = land;
        int range = (int)(land.Radius / Size) + 1;
        for (int z = -range; z < range; z++)
            for (int x = -range; x < range; x++)
                if (MightHaveWater(x, z))
                    _tiles[(x, z)] = null;
    }

    /// <summary>Goes by the rough picture, a little beyond the tile, so that no narrow river is missed.</summary>
    private bool MightHaveWater(int tx, int tz)
    {
        const int step = LandMap.OverviewStep;
        for (int z = -step; z <= Size + step; z += step)
            for (int x = -step; x <= Size + step; x += step)
                if (_land.RoughlyAt(tx * Size + x, tz * Size + z).Wet)
                    return true;
        return false;
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        Vector3 eye = camera.GlobalPosition;
        // Once all is there it only has to look again after a few steps.
        if (_settled && eye.DistanceSquaredTo(_settledAt) < 4f)
            return;
        (_settled, _settledAt) = (!Refine(eye), eye);
        List<(float Away, (int X, int Z) Key)>? due = null;
        foreach (var (key, view) in _tiles)
        {
            float away = new Vector2((key.X + 0.5f) * Size - eye.X, (key.Z + 0.5f) * Size - eye.Z).Length();
            if (view == null && away < Range)
                (due ??= []).Add((away, key));
            else if (view != null)
                view.Visible = away < Range + Size;
        }
        if (due == null)
            return;
        _settled = false;
        due.Sort(static (a, b) => a.Away.CompareTo(b.Away));
        using var turn = Pace.Take("water", BudgetMs);
        foreach (var (_, key) in due)
        {
            if (turn.Over)
                break;
            AddChild(_tiles[key] = new MeshInstance3D
            {
                Mesh = Build(key), MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    private bool _settled;
    private Vector3 _settledAt;

    /// <summary>Gives one tile at a time as fine a mesh as it needs from here. Returns whether one did.</summary>
    private bool Refine(Vector3 eye)
    {
        if (!Ripples.Can)
            return false;
        float Away((int X, int Z) k) => MathF.Max(MathF.Abs((k.X + 0.5f) * Size - eye.X), MathF.Abs((k.Z + 0.5f) * Size - eye.Z)) - Size / 2f;
        foreach (var key in _fine)
            if (Away(key) > Near + 24f)
            {
                _fine.Remove(key);
                _tiles[key]!.Mesh = Build(key);
                return true;
            }
        int range = (int)(Near / Size) + 1, cx = Mathf.FloorToInt(eye.X / Size), cz = Mathf.FloorToInt(eye.Z / Size);
        for (int z = cz - range; z <= cz + range; z++)
            for (int x = cx - range; x <= cx + range; x++)
                if (!_fine.Contains((x, z)) && Away((x, z)) < Near && _tiles.TryGetValue((x, z), out var view) && view?.Mesh != null)
                {
                    _fine.Add((x, z));
                    view.Mesh = Build((x, z), Fine);
                    return true;
                }
        return false;
    }

    /// <param name="fine">Squares to a meter each way.</param>
    private ArrayMesh? Build((int X, int Z) tile, int fine = 1)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        var seen = new Dictionary<(int, int), int>();
        int Point(int x, int z)
        {
            if (seen.TryGetValue((x, z), out int i))
                return i;
            float y = _land.WaterAt(x, z);
            _land.WaterAt(x, (float)z, out var flow);
            vertices.Add(new Vector3(x, y, z));
            normals.Add(Vector3.Up);
            // Current in red and green, depth in blue
            colors.Add(new Color(flow.X / 8f + 0.5f, flow.Z / 8f + 0.5f, Mathf.Clamp((y - _land.SurfaceAt(x, z)) / 4f, 0f, 1f)));
            return seen[(x, z)] = vertices.Count - 1;
        }
        for (int z = tile.Z * Size; z < (tile.Z + 1) * Size; z++)
            for (int x = tile.X * Size; x < (tile.X + 1) * Size; x++)
                if (_land.HasWater(x, z) && _land.HasWater(x + 1, z) && _land.HasWater(x, z + 1) && _land.HasWater(x + 1, z + 1))
                    indices.AddRange([Point(x, z), Point(x + 1, z), Point(x, z + 1), Point(x + 1, z), Point(x + 1, z + 1), Point(x, z + 1)]);
        if (fine > 1 && indices.Count > 0)
            (vertices, normals, colors, indices) = Split(vertices, colors, indices, fine);
        return indices.Count == 0 ? null : Look.Mesh(vertices, normals, indices, colors);
    }

    /// <summary>Divides every square into smaller ones.</summary>
    /// <param name="indices">Six for each square, as made above.</param>
    private static (List<Vector3>, List<Vector3>, List<Color>, List<int>) Split(List<Vector3> points, List<Color> colors, List<int> indices, int fine)
    {
        var (vertices, tints, corners) = (new List<Vector3>(points.Count * fine * fine), new List<Color>(points.Count * fine * fine), new List<int>(indices.Count * fine * fine));
        var seen = new Dictionary<(int, int), int>(points.Count * fine * fine);
        for (int i = 0; i < indices.Count; i += 6)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2], d = indices[i + 4];
            int Point(int x, int z)
            {
                var key = (Mathf.RoundToInt(points[a].X) * fine + x, Mathf.RoundToInt(points[a].Z) * fine + z);
                if (seen.TryGetValue(key, out int known))
                    return known;
                float u = x / (float)fine, v = z / (float)fine;
                vertices.Add(points[a].Lerp(points[b], u).Lerp(points[c].Lerp(points[d], u), v));
                tints.Add(colors[a].Lerp(colors[b], u).Lerp(colors[c].Lerp(colors[d], u), v));
                return seen[key] = vertices.Count - 1;
            }
            for (int z = 0; z < fine; z++)
                for (int x = 0; x < fine; x++)
                    corners.AddRange([Point(x, z), Point(x + 1, z), Point(x, z + 1), Point(x + 1, z), Point(x + 1, z + 1), Point(x, z + 1)]);
        }
        return (vertices, [.. System.Linq.Enumerable.Repeat(Vector3.Up, vertices.Count)], tints, corners);
    }
}
