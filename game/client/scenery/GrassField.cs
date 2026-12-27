using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Grass around the camera: dense thin blades up close, sparse wide ones further out.</summary>
public partial class GrassField : Node3D
{
    private sealed class Ring(int patch, float range, float perSquareMeter, Vector2 blade, Material material)
    {
        public readonly int Patch = patch;
        public readonly float Range = range;
        public readonly int Count = (int)(patch * patch * perSquareMeter);
        public readonly Mesh Mesh = Blade(blade);
        public readonly Material Material = material;
        public readonly Dictionary<(int X, int Z), MultiMeshInstance3D> Patches = [];
    }

    private const int BuildsPerFrame = 3;

    private readonly TerrainMap _map = null!;
    private readonly Ring[] _rings = [];
    private readonly List<GroundRect> _changes = [];

    public GrassField() { }

    public GrassField(TerrainMap map)
    {
        _map = map;
        map.Changed += _changes.Add;
        _rings =
        [
            new Ring(12, 52, 30f, new Vector2(0.055f, 0.55f), Look.Material("grass", ("far_fade", 52f))),
            new Ring(24, 170, 4.5f, new Vector2(0.17f, 0.62f), Look.Material("grass", ("near_fade", 38f), ("far_fade", 170f))),
        ];
    }

    /// <summary>A tapered blade of five triangles.</summary>
    private static ArrayMesh Blade(Vector2 size)
    {
        float w = size.X / 2f, h = size.Y;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[]
            { new(-w, 0, 0), new(w, 0, 0), new(-w * 0.9f, h * 0.35f, 0), new(w * 0.9f, h * 0.35f, 0), new(-w * 0.6f, h * 0.7f, 0), new(w * 0.6f, h * 0.7f, 0), new(0, h, 0) };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[]
            { new(0, 0), new(1, 0), new(0, 0.35f), new(1, 0.35f), new(0, 0.7f), new(1, 0.7f), new(0.5f, 1) };
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, 7).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5, 4, 6, 5 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        Vector3 eye = camera.GlobalPosition;
        foreach (var ring in _rings)
            Update(ring, eye);
        _changes.Clear();
    }

    private void Update(Ring ring, Vector3 eye)
    {
        int size = ring.Patch;
        foreach (var r in _changes)
            foreach (var key in ring.Patches.Keys
                         .Where(k => r.Touches(new GroundRect(k.X * size - 1, k.Z * size - 1, (k.X + 1) * size + 1, (k.Z + 1) * size + 1))).ToList())
                Fill(ring, key, ring.Patches[key]);

        float Distance((int X, int Z) k) =>
            new Vector2((k.X + 0.5f) * size - eye.X, (k.Z + 0.5f) * size - eye.Z).Length() - size * 0.71f;
        foreach (var key in ring.Patches.Keys.Where(k => Distance(k) > ring.Range + size).ToList())
        {
            ring.Patches.Remove(key, out var old);
            old!.QueueFree();
        }
        int reach = (int)(ring.Range / size) + 1;
        int cx = (int)MathF.Floor(eye.X / size), cz = (int)MathF.Floor(eye.Z / size);
        var missing = (from x in Enumerable.Range(cx - reach, reach * 2 + 1)
                       from z in Enumerable.Range(cz - reach, reach * 2 + 1)
                       where !ring.Patches.ContainsKey((x, z)) && Distance((x, z)) < ring.Range
                       orderby Distance((x, z))
                       select (x, z)).Take(BuildsPerFrame);
        foreach (var key in missing.ToList())
        {
            var patch = new MultiMeshInstance3D
            {
                MaterialOverride = ring.Material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(patch);
            ring.Patches[key] = patch;
            Fill(ring, key, patch);
        }
    }

    private void Fill(Ring ring, (int X, int Z) key, MultiMeshInstance3D patch)
    {
        int size = ring.Patch, ox = key.X * size, oz = key.Z * size;
        var h = new float[size + 1, size + 1];
        for (int z = 0; z <= size; z++)
            for (int x = 0; x <= size; x++)
                h[x, z] = _map.HeightAt(ox + x, oz + z);

        var hatches = _map.Cellars.Where(c => c.X - 1 < ox + size && c.X + c.Width + 1 > ox && c.Z - 1 < oz + size && c.Z + 6 > oz).ToArray();
        var random = new Random(HashCode.Combine(key.X, key.Z, size));
        var buffer = new List<float>(ring.Count * 16);
        for (int i = 0; i < ring.Count; i++)
        {
            float fx = random.NextSingle() * size, fz = random.NextSingle() * size;
            float turn = random.NextSingle() * MathF.Tau, vary = random.NextSingle();
            int ix = Math.Min((int)fx, size - 1), iz = Math.Min((int)fz, size - 1);
            float u = fx - ix, v = fz - iz;
            float a = h[ix, iz], b = h[ix + 1, iz], c = h[ix, iz + 1], d = h[ix + 1, iz + 1];
            float y = (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
            if (float.IsNaN(y))
                continue;
            var normal = new Vector3(a - b + c - d, 2f, a - c + b - d).Normalized();
            float wx = ox + fx, wz = oz + fz;
            // Thin out on slopes and over the stones of a cellar entrance.
            if (normal.Y < 0.86f + vary * 0.05f || hatches.Any(cellar => cellar.Covers((int)wx, (int)wz) && wx > cellar.X - 1 && wx < cellar.X + cellar.Width + 1 && wz < cellar.Z + 6))
                continue;
            var (grows, high) = _map.Land.BiomeAt((int)wx, (int)wz) switch
            {
                Biome.Meadow => (1f, 1f), Biome.Highlands => (0.7f, 0.75f), Biome.Forest => (0.45f, 0.85f), Biome.Jungle => (0.8f, 1.35f), Biome.Swamp => (0.5f, 1.3f),
                // None where snow lies
                Biome.Mountains => (0.22f * Mathf.Clamp((64f - y) / 14f, 0f, 1f), 0.65f), Biome.Canyon => (0.03f, 0.8f), _ => (0f, 0f),
            };
            if (random.NextSingle() >= grows || _map.Land.IsRoad(Mathf.RoundToInt(wx), Mathf.RoundToInt(wz)) || _map.Land.WaterAt((int)wx, (int)wz) > y)
                continue;
            float tall = (0.55f + vary * 0.65f) * high;
            (float sin, float cos) = MathF.SinCos(turn);
            buffer.AddRange([cos, 0, sin, wx, 0, tall, 0, y - 0.03f, -sin, 0, cos, wz, normal.X, normal.Y, normal.Z, vary]);
        }
        int count = buffer.Count / 16;
        if (count == 0)
        {
            patch.Multimesh = null;
            return;
        }
        patch.Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = ring.Mesh,
            InstanceCount = count,
            Buffer = buffer.ToArray(),
        };
    }
}
