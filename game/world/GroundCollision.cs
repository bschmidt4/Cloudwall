using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.World;

/// <summary>Solid ground and cellars, built one tile at a time around whoever is moving.</summary>
public sealed class GroundCollision
{
    private const int Points = TerrainMap.TileSize + 1;

    private readonly TerrainMap _map;
    private readonly Rid _space;
    private readonly Dictionary<(int X, int Z), (Rid Body, HeightMapShape3D Shape)> _tiles = [];
    private readonly Dictionary<uint, (Rid Body, List<BoxShape3D> Shapes)> _cellars = [];
    private readonly HashSet<(int X, int Z)> _stale = [];

    public GroundCollision(TerrainMap map, Rid space)
    {
        _map = map;
        _space = space;
        map.Changed += OnChanged;
    }

    private void OnChanged(GroundRect r)
    {
        // Tiles share their border points, so a change on a border affects the tile before it too.
        var (x0, z0) = TerrainMap.TileOf(r.MinX - 1, r.MinZ - 1);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                _stale.Add((x, z));
    }

    public float HeightAt(NVector3 at) => _map.DiggableHeightAt(at.X, at.Z);

    /// <summary>Makes sure there is ground to stand on around a point.</summary>
    public void Prepare(NVector3 at)
    {
        const float reach = 3f;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(at.X - reach), (int)MathF.Floor(at.Z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(at.X + reach), (int)MathF.Floor(at.Z + reach));
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (!_tiles.ContainsKey((x, z)) || _stale.Contains((x, z)))
                    Build((x, z));
        if (_cellars.Count == _map.Cellars.Count)
            return;
        foreach (var cellar in _map.Cellars)
            if (!_cellars.ContainsKey(cellar.Id))
                Build(cellar);
    }

    private void Build((int X, int Z) key)
    {
        _stale.Remove(key);
        if (!_tiles.TryGetValue(key, out var tile))
        {
            var shape = new HeightMapShape3D { MapWidth = Points, MapDepth = Points };
            const float half = TerrainMap.TileSize / 2f;
            Rid body = NewBody(new Vector3(key.X * TerrainMap.TileSize + half, 0, key.Z * TerrainMap.TileSize + half));
            PhysicsServer3D.BodyAddShape(body, shape.GetRid());
            _tiles[key] = tile = (body, shape);
        }
        var heights = new float[Points * Points];
        for (int z = 0; z < Points; z++)
            for (int x = 0; x < Points; x++)
                heights[z * Points + x] = _map.HeightAt(key.X * TerrainMap.TileSize + x, key.Z * TerrainMap.TileSize + z);
        tile.Shape.MapData = heights;
    }

    private void Build(in Cellar cellar)
    {
        Rid body = NewBody(Vector3.Zero);
        var shapes = new List<BoxShape3D>();
        foreach (var (center, size) in cellar.Boxes())
        {
            var shape = new BoxShape3D { Size = size.ToGodot() };
            shapes.Add(shape);
            PhysicsServer3D.BodyAddShape(body, shape.GetRid(), new Transform3D(Basis.Identity, center.ToGodot()));
        }
        _cellars[cellar.Id] = (body, shapes);
    }

    private Rid NewBody(Vector3 at)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
        PhysicsServer3D.BodySetCollisionLayer(body, GodotCollision.WorldLayer);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, new Transform3D(Basis.Identity, at));
        PhysicsServer3D.BodySetSpace(body, _space);
        return body;
    }

    public void Free()
    {
        _map.Changed -= OnChanged;
        foreach (var (body, _) in _tiles.Values)
            PhysicsServer3D.FreeRid(body);
        foreach (var (body, _) in _cellars.Values)
            PhysicsServer3D.FreeRid(body);
    }
}
