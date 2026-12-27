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
    private const int BuildsPerFrame = 6;

    private readonly TerrainMap _map = null!;
    private readonly Dictionary<PropKind, Mesh> _simple = [];
    /// <summary>Tiles in which something was taken away, or dug under what lies around.</summary>
    private readonly HashSet<(int X, int Z)> _stale = [];
    private readonly Dictionary<(int X, int Z), (Node3D Node, bool Detailed)> _tiles = [];

    public PropField() { }

    public PropField(TerrainMap map)
    {
        _map = map;
        foreach (var kind in Enum.GetValues<PropKind>())
            _simple[kind] = Props.Simple(kind);
        map.Flora.Changed += OnTaken;
        map.Changed += OnDug;
    }

    public override void _ExitTree()
    {
        _map.Flora.Changed -= OnTaken;
        _map.Changed -= OnDug;
    }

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
        float Distance((int X, int Z) t) => new Vector2((t.X + 0.5f) * size - eye.X, (t.Z + 0.5f) * size - eye.Z).Length();
        foreach (var key in _tiles.Keys.Where(t => Distance(t) > Range + size).ToList())
        {
            _tiles.Remove(key, out var old);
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
                   select (Key: (x, z), detailed)).Take(BuildsPerFrame).ToList();
        foreach (var (key, detailed) in due)
        {
            if (_tiles.Remove(key, out var old))
                old.Node.QueueFree();
            var node = Build(key, detailed);
            AddChild(node);
            _tiles[key] = (node, detailed);
            _stale.Remove(key);
        }
    }

    private Node3D Build((int X, int Z) key, bool detailed)
    {
        var node = new Node3D();
        var here = _map.Flora.InTile(key).Where(p => _map.Flora.Stands(key, p));
        if (detailed)
            here = here.Concat(_map.Flora.FindsIn(key).Concat(_map.Flora.PlantsIn(key)).Where(p => _map.Flora.Stands(key, p)).Concat(_map.Flora.SeedlingsIn(key)).Select(p => p with { Position = p.Position with { Y = _map.StandingHeightAt(p.Position.X, p.Position.Z) } }));
        foreach (var group in here.GroupBy(p => (p.Kind, Variant: detailed ? p.Variant : 0)))
        {
            var props = group.ToList();
            var many = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = detailed ? Props.Detailed(group.Key.Kind, group.Key.Variant) : _simple[group.Key.Kind],
                // From far away each still has the color that it has from close by.
                UseCustomData = !detailed && group.Key.Kind == PropKind.Broadleaf,
                InstanceCount = props.Count,
            };
            for (int i = 0; i < props.Count; i++)
            {
                many.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, props[i].Yaw).Scaled(Vector3.One * props[i].Scale), props[i].Position.ToGodot()));
                if (many.UseCustomData)
                    many.SetInstanceCustomData(i, Props.CrownOf(props[i].Variant));
            }
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = many,
                CastShadow = detailed ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        return node;
    }
}
