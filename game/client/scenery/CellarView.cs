using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws one cellar with its tunnels, and the veins of stone in their walls.</summary>
public partial class CellarView(TerrainMap map, Cellar cellar, Material rock) : Node3D
{
    private static readonly SphereMesh Lump = new() { Radius = 0.5f, Height = 1f, RadialSegments = 7, Rings = 3, Material = Art.Arts.Shining("rock-grey", new Color(1.5f, 1.65f, 1.95f), 0.05f, 0.9f) };
    private readonly MeshInstance3D _solid = new();
    private readonly MultiMeshInstance3D _veins = new() { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Lump } };
    /// <summary>Not as pale as outside, or it would shine in the dark.</summary>
    private static readonly Material Fresh = Look.Material("boulder", ("picture", Art.Arts.Picture("rock-broken")), ("open", 0f), ("pale", 0.2f));
    private CaveShape? _shape;
    private int _dug = -1, _moved;
    /// <summary>The walls as they are now, and as they were before anyone hit them.</summary>
    private List<Facet> _walls = [], _smooth = [];
    /// <summary>Where picks went in since this was first seen.</summary>
    private readonly List<(NVector3 At, NVector3 Outward, float Deep, int Seed)> _pits = [];
    private const int MostPits = 60;
    /// <summary>No hollow goes deeper than this, however long someone works there.</summary>
    private const float Deepest = 0.5f;

    public CellarView() : this(null!, default, null!) { }

    /// <summary>All is measured from where the cellar was when this was first seen. If the ground lifts it, all of it goes along.</summary>
    public override void _Process(double delta)
    {
        if (_moved == map.CellarsMoved)
            return;
        _moved = map.CellarsMoved;
        if (map.CellarOf(cellar.Id) is { } now)
            Position = new Vector3(0f, now.Height - cellar.Height, 0f);
    }

    public override void _Ready()
    {
        AddChild(_solid);
        AddChild(_veins);
        if (cellar.Natural)
        {
            int number = (int)(cellar.Cave % 7);
            foreach (var (center, radius) in CaveShape.Boulders(cellar))
                AddChild(new MeshInstance3D { Mesh = Props.Boulder(number++, open: false), Position = center.ToGodot(), Scale = Vector3.One * radius });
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

    /// <summary>Knocks a piece out of the wall that lies this way.</summary>
    /// <returns>That piece, and where it was, or null if there is no wall close by.</returns>
    public (Chunk Piece, Vector3 At)? Strike(NVector3 from, NVector3 way)
    {
        way = NVector3.Normalize(way);
        from.Y -= Position.Y;
        if (Meets(_walls, from, way) is not { } far || far > 4f)
            return null;
        float before = Meets(_smooth, from, way) ?? far, deep = Mathf.Min(0.16f + GD.Randf() * 0.1f, before + Deepest - far);
        if (deep < 0.03f)
            return null;
        var pit = (At: from + way * far, Outward: -way, Deep: deep, Seed: (int)(GD.Randi() & 0xffffff));
        if (_pits.Count == MostPits)
            _pits.RemoveAt(0);
        _pits.Add(pit);
        (_walls, var piece) = Carving.Pit(_walls, pit.At, pit.Outward, pit.Deep, new System.Random(pit.Seed));
        _solid.Mesh = MeshOf(_walls);
        if (piece.Count == 0)
            return null;
        // Around its middle, as it flies off by itself
        var middle = piece.Aggregate(NVector3.Zero, (sum, f) => sum + f.A.At) / piece.Count;
        var mesh = MeshOf([.. piece.Select(f => new Facet(f.A with { At = f.A.At - middle }, f.B with { At = f.B.At - middle }, f.C with { At = f.C.At - middle }, Facet.Inside))]);
        return (new Chunk(mesh, Vector3.Zero, 0.2f), middle.ToGodot() + Position);
    }

    /// <summary>How far away the first wall is that can be seen from there.</summary>
    private static float? Meets(List<Facet> walls, NVector3 from, NVector3 way)
    {
        float? near = null;
        foreach (var f in walls)
        {
            NVector3 e1 = f.B.At - f.A.At, e2 = f.C.At - f.A.At, p = NVector3.Cross(way, e2), t = from - f.A.At;
            float det = NVector3.Dot(e1, p);
            // Seen from behind it isn't there.
            if (det > -1e-9f && det < 1e-9f || NVector3.Dot(NVector3.Cross(e1, e2), way) < 0f)
                continue;
            var q = NVector3.Cross(t, e1);
            float u = NVector3.Dot(t, p) / det, v = NVector3.Dot(way, q) / det, d = NVector3.Dot(e2, q) / det;
            if (u >= 0f && v >= 0f && u + v <= 1f && d > 0f && !(d > near))
                near = d;
        }
        return near;
    }

    private static List<Facet> WallsOf(Mesh mesh)
    {
        var arrays = mesh.SurfaceGetArrays(0);
        var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var order = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        Shared.World.Corner Of(int i) => new(at[i].ToShared(), normals[i].ToShared(), default);
        var all = new List<Facet>(order.Length / 3);
        for (int i = 0; i + 2 < order.Length; i += 3)
            all.Add(new Facet(Of(order[i]), Of(order[i + 1]), Of(order[i + 2])));
        return all;
    }

    private ArrayMesh MeshOf(List<Facet> facets)
    {
        var mesh = new ArrayMesh();
        foreach (var (inside, material) in new[] { (false, rock), (true, Fresh) })
        {
            var some = facets.Where(f => f.Fresh == inside).SelectMany(f => new[] { f.A, f.B, f.C }).ToList();
            if (some.Count == 0)
                continue;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = some.Select(c => c.At.ToGodot()).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = some.Select(c => c.Normal.ToGodot()).ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = some.Select(c => new Vector2(c.Uv.X, c.Uv.Y)).ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return mesh;
    }

    private void Build()
    {
        var dug = map.DugFrom(cellar.Id);
        if (dug.Count != _dug)
        {
            _dug = dug.Count;
            _shape = cellar.Natural ? new CaveShape(cellar, dug) : null;
            var whole = _shape != null ? MeshOf(_shape) : MeshOf(cellar.Boxes(dug).Concat(Tunnels.Boxes(cellar, dug)).Select(b => (b.Center.ToGodot(), b.Size.ToGodot())));
            whole.SurfaceSetMaterial(0, rock);
            _smooth = _walls = WallsOf(whole);
            // Where the wall was dug away, nothing is left to have a hollow in it.
            _pits.RemoveAll(p => !(Meets(_smooth, p.At + p.Outward, -p.Outward) is > 1f - Deepest - 0.05f and < 1.02f));
            foreach (var pit in _pits)
                _walls = Carving.Pit(_walls, pit.At, pit.Outward, pit.Deep, new System.Random(pit.Seed)).Left;
            _solid.Mesh = _pits.Count == 0 ? whole : MeshOf(_walls);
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
