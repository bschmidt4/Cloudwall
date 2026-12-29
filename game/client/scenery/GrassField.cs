using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Flowers, ferns and other small growth around the camera: many tufts up close, few large ones further out. Grass is among it only
/// where the graphics card can't draw blades of it. See <see cref="Sward"/>.
/// </summary>
public partial class GrassField : Node3D
{
    private sealed class Ring(int patch, float range, float perSquareMeter, float size, Material material)
    {
        public readonly int Patch = patch;
        public readonly float Range = range;
        public readonly int Count = (int)(patch * patch * perSquareMeter);
        public readonly Mesh Mesh = Tuft(size);
        public readonly Material Material = material;
        public readonly Dictionary<(int X, int Z), MultiMeshInstance3D> Patches = [];
    }

    private const double BudgetMs = 2;
    private bool _blades = Sward.On;

    private readonly TerrainMap _map = null!;
    private readonly Ring[] _rings = [];
    private readonly List<GroundRect> _changes = [];
    private static readonly FastNoiseLite Patches = new() { Seed = 12, Frequency = 0.045f, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, FractalOctaves = 2 };

    public GrassField() { }

    public GrassField(TerrainMap map)
    {
        _map = map;
        map.Changed += _changes.Add;
        _rings =
        [
            new Ring(12, 50, 2.4f, 1f, Look.Material("grass", ("pictures", Arts.Stack("tufts")), ("far_fade", 50f))),
            new Ring(24, 150, 0.55f, 1.45f, Look.Material("grass", ("pictures", Arts.Stack("tufts")), ("near_fade", 40f), ("far_fade", 150f))),
        ];
    }

    /// <summary>The pictures in the stack, in order. See art/bake.json.</summary>
    internal enum Growth { Grass, Flowers, Fern, Heather, Dry, Sedge, Jungle }

    /// <summary>What grows in a region: how much there is altogether, and what it is, how large, how bright and how much of it.</summary>
    internal static (float Grows, (Growth What, float Size, float Bright, float Share)[] Kinds) GrowthOf(Biome region) => region switch
    {
        Biome.Meadow => (1f, [(Growth.Grass, 0.85f, 1.05f, 0.72f), (Growth.Flowers, 1.05f, 1.05f, 0.24f), (Growth.Fern, 0.8f, 1f, 0.04f)]),
        Biome.Highlands => (0.75f, [(Growth.Heather, 0.8f, 0.85f, 0.5f), (Growth.Grass, 0.7f, 1.4f, 0.3f), (Growth.Dry, 0.8f, 0.9f, 0.2f)]),
        Biome.Forest => (0.5f, [(Growth.Fern, 1f, 0.95f, 0.55f), (Growth.Grass, 0.75f, 1f, 0.45f)]),
        Biome.Jungle => (0.75f, [(Growth.Jungle, 1.25f, 0.95f, 0.4f), (Growth.Fern, 1.25f, 1.1f, 0.35f), (Growth.Grass, 0.9f, 1.2f, 0.25f)]),
        Biome.Swamp => (0.5f, [(Growth.Sedge, 1.2f, 1.7f, 0.8f), (Growth.Fern, 0.9f, 0.7f, 0.2f)]),
        Biome.Mountains => (0.25f, [(Growth.Grass, 0.6f, 1.2f, 0.6f), (Growth.Dry, 0.6f, 0.8f, 0.4f)]),
        Biome.Canyon => (0.07f, [(Growth.Dry, 0.85f, 1f, 1f)]),
        Biome.Volcanic => (0.02f, [(Growth.Dry, 0.6f, 0.5f, 1f)]),
        _ => (0f, []),
    };

    /// <summary>Two cards that cross each other.</summary>
    internal static ArrayMesh Tuft(float size)
    {
        float w = size / 2f;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[]
            { new(-w, 0, 0), new(w, 0, 0), new(w, size, 0.12f), new(-w, size, 0.12f), new(0, 0, -w), new(0, 0, w), new(0.12f, size, w), new(0.12f, size, -w) };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(0, 1), new(1, 1), new(1, 0), new(0, 0), new(0, 1), new(1, 1), new(1, 0), new(0, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, 8).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        Vector3 eye = camera.GlobalPosition;
        if (_blades != Sward.On)
        {
            // Among blades there are fewer of them.
            _blades = Sward.On;
            foreach (var ring in _rings)
            {
                foreach (var patch in ring.Patches.Values)
                    patch.QueueFree();
                ring.Patches.Clear();
            }
            _settled = false;
        }
        // Once all is there it only has to look again after a few steps.
        if (_settled && _changes.Count == 0 && eye.DistanceSquaredTo(_settledAt) < 4f)
            return;
        (_settled, _settledAt) = (true, eye);
        foreach (var ring in _rings)
            Update(ring, eye);
        _changes.Clear();
    }

    private bool _settled;
    private Vector3 _settledAt;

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
                       select (x, z)).ToList();
        if (missing.Count == 0)
            return;
        _settled = false;
        using var turn = Pace.Take("flowers", BudgetMs, ring);
        foreach (var key in missing)
        {
            if (turn.Over)
                break;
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
        var random = new Random(key.X * 73856093 ^ key.Z * 19349663 ^ size);
        var buffer = new List<float>(ring.Count * 16);
        for (int i = 0; i < ring.Count; i++)
        {
            float fx = random.NextSingle() * size, fz = random.NextSingle() * size;
            float vary = random.NextSingle();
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
            var region = _map.Land.BiomeAt((int)wx, (int)wz);
            if (_map.Land.IsRoad(Mathf.RoundToInt(wx), Mathf.RoundToInt(wz)) || _map.Land.WaterAt((int)wx, (int)wz) > y)
                continue;
            // None where snow lies
            Grow(buffer, region, random, new Vector3(wx, y, wz), normal, region == Biome.Mountains ? Mathf.Clamp((64f - y) / 14f, 0f, 1f) : 1f);
        }
        patch.Multimesh = Many(ring.Mesh, buffer);
    }

    /// <summary>Adds what grows at a place in a region, if anything.</summary>
    internal static void Grow(List<float> buffer, Biome region, Random random, Vector3 at, Vector3 normal, float share)
        => Grow(buffer, GrowthOf(region), random, at, normal, share, 1f);

    /// <param name="thick">How many times as much of it there is among blades of grass.</param>
    internal static void Grow(List<float> buffer, (float Grows, (Growth What, float Size, float Bright, float Share)[] Kinds) growth, Random random, Vector3 at, Vector3 normal, float share, float thick)
    {
            var (grows, kinds) = growth;
            if (kinds.Length == 0)
                return;
            float turn = random.NextSingle() * MathF.Tau, vary = random.NextSingle();
            bool some = random.NextSingle() < grows * share;
            // The same kinds stand together.
            float pick = Mathf.Clamp((random.NextSingle() - 0.5f) * (Sward.On ? 0.9f : 0.5f) + Patches.GetNoise2D(at.X, at.Z) * 1.1f + 0.5f, 0f, 0.999f);
            int kind = 0;
            for (; kind < kinds.Length - 1 && pick >= kinds[kind].Share; kind++)
                pick -= kinds[kind].Share;
            float bright = kinds[kind].Bright;
            if (Sward.On)
            {
                // Among blades these are only here and there, and in the same light as those.
                var (part, dim) = kinds[kind].What switch
                {
                    Growth.Grass => (0f, 1f),
                    Growth.Flowers => (0.30f, 1f),
                    Growth.Fern => (0.35f, 0.62f),
                    Growth.Dry => (0.16f, 0.62f),
                    Growth.Heather => (0.30f, 0.80f),
                    Growth.Sedge => (0.22f, 1.25f),
                    _ => (0.40f, 0.80f),
                };
                some &= random.NextSingle() < part * thick;
                bright *= dim;
            }
            if (!some)
                return;
            float s = (0.75f + vary * 0.5f) * kinds[kind].Size;
            (float sin, float cos) = MathF.SinCos(turn);
            buffer.AddRange([cos * s, 0, sin * s, at.X, 0, s, 0, at.Y - 0.04f, -sin * s, 0, cos * s, at.Z, normal.X, normal.Z, (float)kinds[kind].What, bright * (0.88f + vary * 0.24f)]);
    }

    internal static MultiMesh? Many(Mesh mesh, List<float> buffer) => buffer.Count == 0 ? null : new MultiMesh
    {
        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        UseCustomData = true,
        Mesh = mesh,
        InstanceCount = buffer.Count / 16,
        Buffer = buffer.ToArray(),
    };
}
