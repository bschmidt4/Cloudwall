using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.World;

/// <summary>Solid ground, trees, boulders, cellars and cliffs. Ground is built one tile at a time around whoever is moving.</summary>
public sealed class GroundCollision
{
    private const int Points = TerrainMap.TileSize + 1;

    private readonly TerrainMap _map;
    private readonly Rid _space;
    private sealed class Tile
    {
        public required Rid Body;
        public required HeightMapShape3D Shape;
        /// <summary>When someone last moved there, in milliseconds.</summary>
        public long Used;
    }

    /// <summary>With more tiles than this, those are let go again where nobody was for a while. Whoever comes back has them made again.</summary>
    private const int Plenty = 600;
    private const long Unused = 120_000;

    private readonly Dictionary<(int X, int Z), Tile> _tiles = [];
    private readonly Dictionary<uint, (Rid Body, List<Shape3D> Shapes, int Dug, float Height)> _cellars = [];
    private readonly HashSet<(int X, int Z)> _stale = [];
    private readonly HashSet<uint> _staleCellars = [];
    private int _moved;
    /// <summary>Trees and boulders, one body for each tile. Its shapes are in the same order as the list they were made from.</summary>
    private readonly Dictionary<(int X, int Z), (Rid Body, Shape3D[] Shapes, IReadOnlyList<Prop> From)> _props = [];
    /// <summary>Bodies that never change. The shapes are kept so the engine doesn't free them.</summary>
    private readonly List<(Rid Body, Shape3D[] Shapes)> _fixed = [];

    /// <summary>What makes a tree or boulder solid, and where that is.</summary>
    internal static (Shape3D, Transform3D) Solid(Prop p)
    {
        bool rock = p.Kind == PropKind.Rock;
        float tall = Prop.TrunkHeight * p.Scale;
        return (rock ? new SphereShape3D { Radius = p.Scale } : new CylinderShape3D { Radius = Prop.TrunkRadius * p.Scale, Height = tall },
            new Transform3D(Basis.Identity, p.Position.ToGodot() + new Vector3(0, rock ? 0 : tall / 2f - 0.3f, 0)));
    }

    public GroundCollision(TerrainMap map, Rid space)
    {
        _map = map;
        _space = space;
        map.Changed += OnChanged;
        map.Flora.Changed += OnPropsChanged;
        map.RockChanged += OnRockChanged;
        var cliffs = new CliffShape(map.Land);
        for (int i = 0; i < cliffs.Sectors; i++)
        {
            var (vertices, _, indices) = cliffs.Sector(i);
            var shape = new ConcavePolygonShape3D { Data = [.. indices.Select(k => vertices[k].ToGodot())] };
            Rid body = NewBody(Vector3.Zero);
            PhysicsServer3D.BodyAddShape(body, shape.GetRid());
            _fixed.Add((body, [shape]));
        }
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

    public float HeightAt(NVector3 at) => _map.DiggableHeightAt(at);

    private void OnRockChanged(uint cellar) => _staleCellars.Add(cellar);

    /// <summary>Whether snow lies where someone stands. It begins as high up as the one that is drawn there.</summary>
    public bool OnSnow(NVector3 at) => at.Y > 74f && _map.Land.BiomeAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z)) == Biome.Mountains && MathF.Abs(at.Y - _map.StandingHeightAt(at.X, at.Z)) < 1f;

    /// <summary>Whether someone stands on an old road, and not on a floor above it or in a cave below.</summary>
    public bool OnRoad(NVector3 at) => _map.Land.IsRoad((int)MathF.Round(at.X), (int)MathF.Round(at.Z)) && MathF.Abs(at.Y - _map.StandingHeightAt(at.X, at.Z)) < 0.6f;

    public float WaterAt(NVector3 at, out NVector3 flow)
    {
        float surface = _map.Land.WaterAt(at.X, at.Z, out flow);
        // Someone falling past the cliffs can be under a river without being in it.
        return _map.HeightAt(at.X, at.Z) - at.Y > 1.5f ? float.NaN : surface;
    }

    /// <summary>Makes sure there is ground to stand on around a point.</summary>
    public void Prepare(NVector3 at, float reach = 3f)
    {
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(at.X - reach), (int)MathF.Floor(at.Z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(at.X + reach), (int)MathF.Floor(at.Z + reach));
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (!_tiles.TryGetValue((x, z), out var tile) || _stale.Contains((x, z)))
                    Build((x, z));
                else
                    tile.Used = System.Environment.TickCount64;
        // Those that the ground lifted go along with it.
        if (_moved != _map.CellarsMoved)
        {
            _moved = _map.CellarsMoved;
            foreach (var cellar in _map.Cellars)
                if (_cellars.TryGetValue(cellar.Id, out var built))
                    PhysicsServer3D.BodySetState(built.Body, PhysicsServer3D.BodyState.Transform, new Transform3D(Basis.Identity, new Vector3(0f, cellar.Height - built.Height, 0f)));
        }
        if (_cellars.Count == _map.Cellars.Count && _staleCellars.Count == 0)
            return;
        foreach (var cellar in _map.Cellars)
            if (!_cellars.TryGetValue(cellar.Id, out var old) || (_staleCellars.Contains(cellar.Id) && old.Dug != _map.DugFrom(cellar.Id).Count))
                Build(cellar);
        _staleCellars.Clear();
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
            PhysicsServer3D.BodySetCollisionLayer(body, GodotCollision.WorldLayer);
            _tiles[key] = tile = new Tile { Body = body, Shape = shape };
            AddProps(key);
            LetGo();
        }
        tile.Used = System.Environment.TickCount64;
        var heights = new float[Points * Points];
        for (int z = 0; z < Points; z++)
            for (int x = 0; x < Points; x++)
                heights[z * Points + x] = _map.HeightAt(key.X * TerrainMap.TileSize + x, key.Z * TerrainMap.TileSize + z);
        tile.Shape.MapData = heights;
    }

    /// <summary>Takes away the ground that nobody has used for the longest time, unless there are plenty of recent ones or a log lies on it.</summary>
    private void LetGo()
    {
        if (_tiles.Count <= Plenty)
            return;
        var (key, oldest) = _tiles.Where(t => t.Value.Used != 0).MinBy(t => t.Value.Used);
        if (oldest == null || System.Environment.TickCount64 - oldest.Used < Unused)
            return;
        const float size = TerrainMap.TileSize;
        _above ??= new PhysicsShapeQueryParameters3D { Shape = new BoxShape3D { Size = new Vector3(size + 8f, 2000f, size + 8f) }, CollisionMask = Server.ObjectPhysics.LooseLayer };
        _above.Transform = new Transform3D(Basis.Identity, new Vector3((key.X + 0.5f) * size, 0f, (key.Z + 0.5f) * size));
        if (PhysicsServer3D.SpaceGetDirectState(_space).IntersectShape(_above, 1).Count > 0)
        {
            // Looked at again later.
            oldest.Used = System.Environment.TickCount64;
            return;
        }
        _tiles.Remove(key);
        PhysicsServer3D.FreeRid(oldest.Body);
        if (_props.Remove(key, out var props))
            PhysicsServer3D.FreeRid(props.Body);
        _stale.Remove(key);
    }

    private PhysicsShapeQueryParameters3D? _above;

    private void AddProps((int X, int Z) key)
    {
        var props = _map.Flora.InTile(key);
        if (props.Count == 0)
            return;
        Rid body = NewBody(Vector3.Zero);
        var shapes = new Shape3D[props.Count];
        for (int i = 0; i < shapes.Length; i++)
        {
            (shapes[i], var at) = Solid(props[i]);
            PhysicsServer3D.BodyAddShape(body, shapes[i].GetRid(), at);
        }
        _props[key] = (body, shapes, props);
        OnPropsChanged(key);
    }

    /// <summary>What is gone stops being solid at once, and what grew becomes so.</summary>
    private void OnPropsChanged((int X, int Z) tile)
    {
        var props = _map.Flora.InTile(tile);
        if (!_props.TryGetValue(tile, out var it) || !ReferenceEquals(it.From, props))
        {
            if (!_tiles.ContainsKey(tile))
                return;
            if (_props.Remove(tile))
                PhysicsServer3D.FreeRid(it.Body);
            // Comes back here, unless there is nothing left.
            AddProps(tile);
            return;
        }
        for (int i = 0; i < props.Count; i++)
            PhysicsServer3D.BodySetShapeDisabled(it.Body, i, !_map.Flora.Stands(tile, props[i]));
    }

    private void Build(in Cellar cellar)
    {
        if (_cellars.Remove(cellar.Id, out var old))
            PhysicsServer3D.FreeRid(old.Body);
        Rid body = NewBody(Vector3.Zero);
        // Nobody can reach through rock either.
        PhysicsServer3D.BodySetCollisionLayer(body, GodotCollision.WorldLayer | GodotCollision.WallLayer);
        var shapes = new List<Shape3D>();
        var dug = _map.DugFrom(cellar.Id);
        void Add(Shape3D shape, NVector3 at)
        {
            shapes.Add(shape);
            PhysicsServer3D.BodyAddShape(body, shape.GetRid(), new Transform3D(Basis.Identity, at.ToGodot()));
        }
        if (cellar.Natural)
        {
            Add(new ConcavePolygonShape3D { BackfaceCollision = true, Data = [.. new CaveShape(cellar, dug).Corners.Select(c => c.ToGodot())] }, default);
            foreach (var (center, radius) in CaveShape.Boulders(cellar))
                Add(new SphereShape3D { Radius = radius }, center);
        }
        else
            foreach (var (center, size) in cellar.Boxes(dug).Concat(Tunnels.Boxes(cellar, dug)))
                Add(new BoxShape3D { Size = size.ToGodot() }, center);
        _cellars[cellar.Id] = (body, shapes, dug.Count, cellar.Height);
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
        _map.Flora.Changed -= OnPropsChanged;
        _map.RockChanged -= OnRockChanged;
        foreach (var (body, _, _) in _props.Values)
            PhysicsServer3D.FreeRid(body);
        foreach (var tile in _tiles.Values)
            PhysicsServer3D.FreeRid(tile.Body);
        foreach (var (body, _, _, _) in _cellars.Values)
            PhysicsServer3D.FreeRid(body);
        foreach (var (body, _) in _fixed)
            PhysicsServer3D.FreeRid(body);
    }
}
