using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws one cellar with its tunnels, and the veins of stone in their walls.</summary>
public partial class CellarView(TerrainMap map, Cellar cellar, Material rock) : Node3D
{
    private static readonly StandardMaterial3D Ore = new() { AlbedoColor = new Color(0.62f, 0.66f, 0.72f), Roughness = 0.6f };
    private static readonly SphereMesh Lump = new() { Radius = 0.5f, Height = 1f, RadialSegments = 7, Rings = 3, Material = Ore };
    private readonly MeshInstance3D _solid = new() { MaterialOverride = rock };
    private readonly MultiMeshInstance3D _veins = new() { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Lump } };
    private CaveShape? _shape;
    private int _dug = -1;

    public CellarView() : this(null!, default, null!) { }

    public override void _Ready()
    {
        AddChild(_solid);
        AddChild(_veins);
        if (cellar.Natural)
        {
            var random = new System.Random((int)cellar.Cave);
            foreach (var (center, radius) in CaveShape.Boulders(cellar))
                AddChild(new MeshInstance3D { Mesh = Props.Boulder(random), Position = center.ToGodot(), Scale = Vector3.One * radius });
        }
        map.RockChanged += OnRockChanged;
        Build();
    }

    public override void _ExitTree() => map.RockChanged -= OnRockChanged;

    private void OnRockChanged(uint id)
    {
        if (id == cellar.Id)
            Build();
    }

    private void Build()
    {
        var dug = map.DugFrom(cellar.Id);
        if (dug.Count != _dug)
        {
            _dug = dug.Count;
            _shape = cellar.Natural ? new CaveShape(cellar, dug) : null;
            _solid.Mesh = _shape != null ? MeshOf(_shape) : MeshOf(cellar.Boxes(dug).Concat(Tunnels.Boxes(cellar, dug)).Select(b => (b.Center.ToGodot(), b.Size.ToGodot())));
        }
        var lumps = new List<Transform3D>();
        foreach (var (cell, state) in map.RockOf(cellar.Id))
            if (state.Left is > 0 and var left)
                for (int side = 0; side < 4; side++)
                    if (dug.Contains(cell.Next(side)) && !cell.Next(side).IsStairs)
                        AddLumps(lumps, cell, side, left);
        _veins.Multimesh.InstanceCount = lumps.Count;
        for (int i = 0; i < lumps.Count; i++)
            _veins.Multimesh.SetInstanceTransform(i, lumps[i]);
    }

    /// <summary>The fuller a vein, the more of it sticks out of the wall. Each lump stays where it is until it is gone.</summary>
    private void AddLumps(List<Transform3D> lumps, RockCell cell, int side, int left)
    {
        var middle = Tunnels.MiddleOf(cellar, cell).ToGodot();
        var random = new RandomNumberGenerator { Seed = (ulong)(cell.X * 73856093 ^ cell.Z * 19349663 ^ side * 83492791 ^ (int)cellar.Id) };
        Vector3 outward = side switch { 0 => Vector3.Left, 1 => Vector3.Right, 2 => Vector3.Forward, _ => Vector3.Back }, along = new(outward.Z, 0, outward.X);
        for (int i = 0; i < RockState.Full * 2; i++)
        {
            var at = middle + outward * (Tunnels.Size / 2f) + along * random.RandfRange(-1.2f, 1.2f) + Vector3.Up * random.RandfRange(-1f, 0.9f);
            var turn = new Basis(new Vector3(random.RandfRange(-1f, 1f), 1f, random.RandfRange(-1f, 1f)).Normalized(), random.RandfRange(0f, Mathf.Tau));
            var size = new Vector3(random.RandfRange(0.2f, 0.45f), random.RandfRange(0.2f, 0.4f), random.RandfRange(0.2f, 0.45f));
            if (_shape != null)
                at = _shape.Shift(at.ToShared(), (at.Y - middle.Y) / (Tunnels.FloorDepth - Tunnels.CeilingDepth) + 0.5f).ToGodot();
            if (i < left * 2)
                lumps.Add(new Transform3D(turn * Basis.FromScale(size), at));
        }
    }

    private static ArrayMesh MeshOf(CaveShape shape)
    {
        var corners = shape.Corners.Select(c => c.ToGodot()).ToArray();
        var normals = new Vector3[corners.Length];
        for (int i = 0; i < corners.Length; i += 3)
            normals[i] = normals[i + 1] = normals[i + 2] = (corners[i + 2] - corners[i]).Cross(corners[i + 1] - corners[i]).Normalized();
        return Look.Mesh(corners, normals, Enumerable.Range(0, corners.Length));
    }

    private static ArrayMesh MeshOf(IEnumerable<(Vector3 Center, Vector3 Size)> boxes)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        foreach (var (center, size) in boxes)
            foreach (var n in new[] { Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down, Vector3.Forward, Vector3.Back })
            {
                int first = vertices.Count;
                // Two directions across the face, so that u x v points the same way as n
                Vector3 u = new(n.Z, n.X, n.Y), v = n.Cross(u);
                foreach (var (a, b) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                {
                    vertices.Add(center + (n + u * a + v * b) * size / 2f);
                    normals.Add(n);
                }
                indices.AddRange([first, first + 2, first + 1, first, first + 3, first + 2]);
            }
        return Look.Mesh(vertices, normals, indices);
    }
}
