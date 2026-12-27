using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the surface of lakes, pools and rivers near the viewer. Further away the ground is only painted blue.</summary>
public partial class Water : Node3D
{
    private const int Size = TerrainMap.TileSize;
    private const float Range = 1500f;
    private const double BudgetMs = 1.5;

    private readonly LandMap _land = null!;
    private readonly Material _material = Look.Material("water", ("picture", Art.Arts.Picture("water")));
    /// <summary>Tiles with water, and what is drawn there.</summary>
    private readonly Dictionary<(int X, int Z), MeshInstance3D?> _tiles = [];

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
        long start = Stopwatch.GetTimestamp();
        List<(float Away, (int X, int Z) Key)>? due = null;
        foreach (var (key, view) in _tiles)
        {
            float away = new Vector2((key.X + 0.5f) * Size - eye.X, (key.Z + 0.5f) * Size - eye.Z).Length();
            if (view == null && away < Range)
                (due ??= []).Add((away, key));
            else if (view != null)
                view.Visible = away < Range + Size;
        }
        due?.Sort(static (a, b) => a.Away.CompareTo(b.Away));
        foreach (var (_, key) in due ?? [])
        {
            AddChild(_tiles[key] = new MeshInstance3D
            {
                Mesh = Build(key), MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > BudgetMs)
                break;
        }
    }

    private ArrayMesh? Build((int X, int Z) tile)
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
        return indices.Count == 0 ? null : Look.Mesh(vertices, normals, indices, colors);
    }
}
