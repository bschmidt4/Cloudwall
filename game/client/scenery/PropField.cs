using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the trees and boulders around the viewer: detailed ones nearby, simple ones further off.</summary>
public partial class PropField : Node3D
{
    private const float DetailRange = 110f, Range = 750f;
    private const int BuildsPerFrame = 6;

    private readonly TerrainMap _map = null!;
    private readonly Dictionary<PropKind, Mesh[]> _detailed = [];
    private readonly Dictionary<PropKind, Mesh[]> _simple = [];
    private readonly Dictionary<(int X, int Z), (Node3D Node, bool Detailed)> _tiles = [];

    public PropField() { }

    public PropField(TerrainMap map)
    {
        _map = map;
        var random = new Random(4);
        foreach (var kind in Enum.GetValues<PropKind>())
        {
            _simple[kind] = [Props.Simple(kind)];
            _detailed[kind] = kind switch
            {
                PropKind.Broadleaf => [Props.Broadleaf(random), Props.Broadleaf(random), Props.Broadleaf(random)],
                PropKind.Rock => [Props.Boulder(random), Props.Boulder(random), Props.Boulder(random)],
                _ => _simple[kind],
            };
        }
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
                   where known != detailed
                   orderby distance
                   select (Key: (x, z), detailed)).Take(BuildsPerFrame).ToList();
        foreach (var (key, detailed) in due)
        {
            if (_tiles.Remove(key, out var old))
                old.Node.QueueFree();
            var node = Build(key, detailed);
            AddChild(node);
            _tiles[key] = (node, detailed);
        }
    }

    private Node3D Build((int X, int Z) key, bool detailed)
    {
        var node = new Node3D();
        foreach (var group in _map.Flora.InTile(key).GroupBy(p => (p.Kind, Variant: (int)(p.Yaw * 100f) % (detailed ? _detailed : _simple)[p.Kind].Length)))
        {
            var props = group.ToList();
            var many = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = (detailed ? _detailed : _simple)[group.Key.Kind][group.Key.Variant],
                InstanceCount = props.Count,
            };
            for (int i = 0; i < props.Count; i++)
                many.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, props[i].Yaw).Scaled(Vector3.One * props[i].Scale), props[i].Position.ToGodot()));
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = many,
                CastShadow = detailed ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        return node;
    }
}
