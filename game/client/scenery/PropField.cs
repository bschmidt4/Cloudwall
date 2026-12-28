using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws trees and boulders around the viewer: detailed ones nearby, simple ones further off. Finds and plants only show nearby.</summary>
public partial class PropField : Node3D
{
    private const float DetailRange = 110f, Range = 750f;
    private const double BudgetMs = 3;

    private readonly TerrainMap _map = null!;
    /// <summary>Tiles in which something was taken away, or dug under what lies around.</summary>
    private readonly HashSet<(int X, int Z)> _stale = [];
    private readonly Dictionary<(int X, int Z), (Node3D Node, bool Detailed)> _tiles = [];

    private readonly Cuts? _cuts;
    /// <summary>Trees and boulders with cuts in them. No two are alike, so each is drawn by itself.</summary>
    private readonly Dictionary<PropId, MeshInstance3D> _carved = [];

    public PropField() { }

    public PropField(TerrainMap map, Cuts? cuts = null)
    {
        _map = map;
        _cuts = cuts;
        map.Flora.Changed += OnTaken;
        map.Changed += OnDug;
    }

    public override void _ExitTree()
    {
        _map.Flora.Changed -= OnTaken;
        _map.Changed -= OnDug;
    }

    /// <summary>Shows new cuts in a tree or boulder, or that it is whole again.</summary>
    public void Cut(PropId id)
    {
        if (!_tiles.TryGetValue(id.Tile, out var tile) || !tile.Detailed)
            return;
        if (_carved.TryGetValue(id, out var old) && _map.Flora.Find(id) is { } prop && Carve(id, prop, WholeOf(_map.Land, prop)) is { } now)
        {
            old.QueueFree();
            tile.Node.AddChild(now);
        }
        else
            _stale.Add(id.Tile);
    }

    /// <summary>What a tree or boulder looks like up close as long as nobody touched it.</summary>
    public static Mesh WholeOf(LandMap land, in Prop p) => Props.Detailed(p.Kind, p.Variant, p.IsTree ? land.BiomeAt((int)p.Position.X, (int)p.Position.Z) : Biome.Meadow);
    private Biome RegionOf(in Prop p) => p.IsTree ? _map.Land.BiomeAt((int)p.Position.X, (int)p.Position.Z) : Biome.Meadow;
    public static Transform3D PlaceOf(in Prop p) => new(new Basis(Vector3.Up, p.Yaw).Scaled(Vector3.One * p.Scale), p.Position.ToGodot());

    /// <summary>A tree or boulder that something was cut out of, or null.</summary>
    private MeshInstance3D? Carve(PropId id, in Prop prop, Mesh whole) =>
        _cuts?.Of(id, prop, whole) is { } mesh ? _carved[id] = new MeshInstance3D { Mesh = mesh, Transform = PlaceOf(prop) } : null;

    private void OnTaken((int X, int Z) tile) => _stale.Add(tile);

    private void OnDug(GroundRect r)
    {
        var (x0, z0) = TerrainMap.TileOf(r.MinX - 1, r.MinZ - 1);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (_map.Flora.FindsIn((x, z)).Count > 0 || _map.Flora.NewIn((x, z)).Count > 0 || _map.Flora.PlantsIn((x, z)).Count > 0)
                    _stale.Add((x, z));
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        const int size = TerrainMap.TileSize;
        Vector3 eye = camera.GlobalPosition;
        // Once all is there it only has to look again after a few steps.
        if (_settled && _stale.Count == _beyond && eye.DistanceSquaredTo(_settledAt) < 9f)
            return;
        float Distance((int X, int Z) t) => new Vector2((t.X + 0.5f) * size - eye.X, (t.Z + 0.5f) * size - eye.Z).Length();
        foreach (var key in _tiles.Keys.Where(t => Distance(t) > Range + size).ToList())
        {
            _tiles.Remove(key, out var old);
            Forget(key);
            old.Node.QueueFree();
        }
        const int reach = (int)(Range / size) + 1;
        var (cx, cz) = TerrainMap.TileOf((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Z));
        var due = (from x in Enumerable.Range(cx - reach, reach * 2 + 1)
                   from z in Enumerable.Range(cz - reach, reach * 2 + 1)
                   let distance = Distance((x, z))
                   where distance < Range
                   let known = _tiles.TryGetValue((x, z), out var tile) ? tile.Detailed : (bool?)null
                   let detailed = distance < DetailRange || (known == true && distance < DetailRange + 20f)
                   where known != detailed || _stale.Contains((x, z))
                   orderby distance
                   select (Key: (x, z), detailed)).ToList();
        (_settled, _settledAt) = (due.Count == 0, eye);
        // What is left of these is out of reach.
        _beyond = _stale.Count;
        if (_settled)
            return;
        using var turn = Pace.Take("trees", BudgetMs);
        foreach (var (key, detailed) in due)
        {
            if (turn.Over)
                break;
            if (_tiles.Remove(key, out var old))
                old.Node.QueueFree();
            Forget(key);
            var node = Build(key, detailed);
            AddChild(node);
            _tiles[key] = (node, detailed);
            _stale.Remove(key);
        }
    }

    private bool _settled;
    private int _beyond;
    private Vector3 _settledAt;

    private void Forget((int X, int Z) tile)
    {
        foreach (var id in _carved.Keys)
            if (id.Tile == tile)
                _carved.Remove(id);
    }

    private Node3D Build((int X, int Z) key, bool detailed)
    {
        var node = new Node3D();
        var here = _map.Flora.InTile(key).Where(p => _map.Flora.Stands(key, p));
        if (detailed)
            here = here.Concat(_map.Flora.FindsIn(key).Concat(_map.Flora.PlantsIn(key)).Where(p => _map.Flora.Stands(key, p)).Concat(_map.Flora.SeedlingsIn(key)).Select(p => p with { Position = p.Position with { Y = _map.StandingHeightAt(p.Position.X, p.Position.Z) } }));
        foreach (var group in here.GroupBy(p => (p.Kind, p.Variant, Region: RegionOf(p))))
        {
            var props = group.ToList();
            if (detailed && _cuts != null && (group.First().IsTree || group.Key.Kind == PropKind.Rock))
            {
                props.RemoveAll(p =>
                {
                    if (Carve(new PropId((short)key.X, (short)key.Z, p.Index), p, WholeOf(_map.Land, p)) is not { } own)
                        return false;
                    node.AddChild(own);
                    return true;
                });
                if (props.Count == 0)
                    continue;
            }
            var many = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = detailed ? Props.Detailed(group.Key.Kind, group.Key.Variant, group.Key.Region) : Props.Simple(group.Key.Kind, group.Key.Variant, group.Key.Region),
                InstanceCount = props.Count,
            };
            for (int i = 0; i < props.Count; i++)
                many.SetInstanceTransform(i, PlaceOf(props[i]));
            var drawn = new MultiMeshInstance3D
            {
                Multimesh = many,
                CastShadow = detailed ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            if (!detailed)
                drawn.AddToGroup(RayScene.Distant);
            node.AddChild(drawn);
            if (group.Key.Kind != PropKind.Lotus)
                continue;
            drawn.SetInstanceShaderParameter("glow", 0.45f);
            foreach (var flower in props)
            {
                var light = Glows.Light(Glows.LotusLight, 3.5f, 0.8f, 30f);
                light.Position = flower.Position.ToGodot() + new Vector3(0, 0.6f, 0);
                node.AddChild(light);
            }
        }
        return node;
    }
}
