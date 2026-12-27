using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;
using Noise = Cloudwall.Shared.World.Noise;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Trees, boulders and cloud banks made in code, standing in until there are real models.</summary>
public static class Props
{
    private static readonly Material Rock = Look.Material("rock", ("moss", 0.8f));
    private static readonly Material Bark = Look.Material("cloth", ("color", new Color(0.36f, 0.26f, 0.19f)));
    private static readonly (Color Dark, Color Bright)[] LeafColors =
        [(new(0.16f, 0.36f, 0.14f), new(0.50f, 0.66f, 0.22f)), (new(0.20f, 0.38f, 0.13f), new(0.58f, 0.67f, 0.22f)), (new(0.12f, 0.33f, 0.20f), new(0.38f, 0.60f, 0.28f))];
    private static readonly Material[] Leaves = [.. LeafColors.Select(c => Look.Material("leaves", ("dark", c.Dark), ("bright", c.Bright)))];
    /// <summary>Which of these each look of a tree has.</summary>
    private static readonly int[] LeavesOf = [0, 1, 2];

    /// <summary>The color of the leaves of a tree as seen from far away, without the encoding of colors on screens.</summary>
    public static Color CrownOf(int variant) => LeafColors[LeavesOf[variant % LeavesOf.Length]] is var (dark, bright) ? dark.SrgbToLinear().Lerp(bright.SrgbToLinear(), 0.55f) : default;
    private static readonly Material Pebble = Look.Material("cloth", ("color", new Color(0.55f, 0.57f, 0.6f)));
    private static readonly Material Puff = Look.Material("cloud_puff");
    private static readonly Mesh PuffMesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 40, Rings = 20 };

    private static readonly Material Needles = Look.Material("crown", ("color", new Color(0.13f, 0.30f, 0.17f)));
    private static readonly Material FarCrown = Look.Material("crown", ("varied", true));
    private static readonly Material Crown = Look.Material("cloth", ("color", new Color(0.30f, 0.50f, 0.17f)));

    private static readonly Material Berry = Look.Material("cloth", ("color", new Color(0.75f, 0.12f, 0.28f)));
    private static readonly Material Pale = Look.Material("cloth", ("color", new Color(0.88f, 0.83f, 0.72f)));
    private static readonly Material Cap = Look.Material("cloth", ("color", new Color(0.72f, 0.36f, 0.2f)));
    private static readonly Material Carrot = Look.Material("cloth", ("color", new Color(0.88f, 0.5f, 0.2f)));
    private static readonly Material Leaf = Look.Material("cloth", ("color", new Color(0.36f, 0.6f, 0.4f)));
    private static readonly Material Petal = Look.Material("cloth", ("color", new Color(0.93f, 0.62f, 0.85f)));
    private static readonly Material Straw = Look.Material("cloth", ("color", new Color(0.72f, 0.68f, 0.34f)));
    private static readonly Material Ear = Look.Material("cloth", ("color", new Color(0.9f, 0.74f, 0.32f)));
    private static readonly Material Blossom = Look.Material("cloth", ("color", new Color(0.62f, 0.45f, 0.82f)));

    private static readonly System.Collections.Generic.Dictionary<PropKind, Mesh[]> Looks = [];

    /// <summary>One of a few looks of a kind, for up close.</summary>
    public static Mesh Detailed(PropKind kind, int variant)
    {
        if (!Looks.TryGetValue(kind, out var looks))
        {
            var random = new Random(4 + (int)kind);
            Looks[kind] = looks = kind switch
            {
                PropKind.Broadleaf => [.. LeavesOf.Select(leaves => Broadleaf(random, leaves))],
                PropKind.Rock => [Boulder(random), Boulder(random), Boulder(random)],
                _ => [Simple(kind)],
            };
        }
        return looks[variant % looks.Length];
    }

    /// <summary>A tree as a node of its own, at a random size.</summary>
    public static Node3D Tree(Random random) => new MeshInstance3D
    {
        Mesh = Broadleaf(random, random.Next(Leaves.Length)), RotationDegrees = new Vector3(0, random.Next(360), 0), Scale = Vector3.One * (0.85f + random.NextSingle() * 0.6f),
    };

    internal static void Add(ArrayMesh mesh, Material material, params (Mesh Part, Vector3 At, Basis Turn)[] parts)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (part, at, turn) in parts)
            tool.AppendFrom(part, 0, new Transform3D(turn, at));
        tool.Commit(mesh);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
    }

    private static CylinderMesh Trunk(float height, float top = 0.13f) =>
        new() { TopRadius = top, BottomRadius = Prop.TrunkRadius, Height = height, RadialSegments = 8, Rings = 1 };

    /// <summary>A cheap version for the distance, or for kinds that are simple anyway.</summary>
    public static ArrayMesh Simple(PropKind kind)
    {
        var mesh = new ArrayMesh();
        float h = Prop.TrunkHeight;
        if (kind == PropKind.Branch)
        {
            var lying = new Basis(Vector3.Back, 1.5f);
            Add(mesh, Bark,
                (new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.045f, Height = 1.1f, RadialSegments = 6, Rings = 1 }, new Vector3(0, 0.05f, 0), lying),
                (new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.03f, Height = 0.5f, RadialSegments = 6, Rings = 1 }, new Vector3(-0.2f, 0.07f, 0.17f), new Basis(Vector3.Up, 0.8f) * lying));
            return mesh;
        }
        if (kind == PropKind.Stone)
        {
            Add(mesh, Pebble, (new SphereMesh { Radius = 0.16f, Height = 0.22f, RadialSegments = 7, Rings = 4 }, new Vector3(0, 0.07f, 0), Basis.Identity));
            return mesh;
        }
        if (kind == PropKind.Berries)
        {
            Add(mesh, Crown, [.. Enumerable.Range(0, 4).Select(i => ((Mesh)new SphereMesh { Radius = 0.36f, Height = 0.6f, RadialSegments = 8, Rings = 5 },
                new Vector3(Mathf.Cos(i * 1.6f) * 0.24f, 0.3f + i % 2 * 0.14f, Mathf.Sin(i * 1.6f) * 0.24f), Basis.Identity))]);
            Add(mesh, Berry, [.. Enumerable.Range(0, 18).Select(i => ((Mesh)new SphereMesh { Radius = 0.055f, Height = 0.11f, RadialSegments = 6, Rings = 3 },
                new Vector3(Mathf.Cos(i * 2.4f) * (0.56f - i * 0.018f), 0.2f + i * 0.03f, Mathf.Sin(i * 2.4f) * (0.56f - i * 0.018f)), Basis.Identity))]);
            return mesh;
        }
        if (kind == PropKind.Mushroom)
        {
            var spots = new[] { (new Vector3(0, 0, 0), 1.7f), (new Vector3(0.32f, 0, 0.14f), 1.2f), (new Vector3(-0.16f, 0, 0.3f), 0.9f) };
            Add(mesh, Pale, [.. spots.Select(s => ((Mesh)new CylinderMesh { TopRadius = 0.05f * s.Item2, BottomRadius = 0.07f * s.Item2, Height = 0.3f * s.Item2, RadialSegments = 7, Rings = 1 },
                s.Item1 + new Vector3(0, 0.15f * s.Item2, 0), Basis.Identity))]);
            Add(mesh, Cap, [.. spots.Select(s => ((Mesh)new SphereMesh { Radius = 0.18f * s.Item2, Height = 0.18f * s.Item2, IsHemisphere = true, RadialSegments = 10, Rings = 4 },
                s.Item1 + new Vector3(0, 0.27f * s.Item2, 0), Basis.Identity))]);
            return mesh;
        }
        if (kind == PropKind.Grain)
        {
            var stalks = Enumerable.Range(0, 14).Select(i => new Transform3D(new Basis(Vector3.Up, i * 2.4f) * new Basis(Vector3.Right, 0.1f + i % 4 * 0.06f), new Vector3(Mathf.Cos(i * 2.4f), 0, Mathf.Sin(i * 2.4f)) * (0.03f + i * 0.017f))).ToList();
            Add(mesh, Straw, [.. stalks.Select(s => ((Mesh)new CylinderMesh { TopRadius = 0.008f, BottomRadius = 0.014f, Height = 0.9f, RadialSegments = 4, Rings = 1 }, s * new Vector3(0, 0.45f, 0), s.Basis))]);
            Add(mesh, Ear, [.. stalks.Select(s => ((Mesh)new SphereMesh { Radius = 0.032f, Height = 0.24f, RadialSegments = 6, Rings = 4 }, s * new Vector3(0, 0.95f, 0), s.Basis))]);
            return mesh;
        }
        if (kind == PropKind.Reed)
        {
            var stalks = Enumerable.Range(0, 12).Select(i => new Transform3D(new Basis(Vector3.Up, i * 2.4f) * new Basis(Vector3.Right, 0.04f + i % 3 * 0.05f), new Vector3(Mathf.Cos(i * 2.4f), 0, Mathf.Sin(i * 2.4f)) * (0.04f + i * 0.03f))).ToList();
            Add(mesh, Straw, [.. stalks.Select((s, i) => ((Mesh)new CylinderMesh { TopRadius = 0.006f, BottomRadius = 0.02f, Height = 1.7f + i % 4 * 0.15f, RadialSegments = 4, Rings = 1 }, s * new Vector3(0, 0.85f, 0), s.Basis))]);
            Add(mesh, Bark, [.. stalks.Where((_, i) => i % 2 == 0).Select(s => ((Mesh)new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.035f, Height = 0.28f, RadialSegments = 6, Rings = 1 }, s * new Vector3(0, 1.6f, 0), s.Basis))]);
            return mesh;
        }
        if (kind == PropKind.Lotus)
        {
            Add(mesh, Leaf, [.. Enumerable.Range(0, 5).Select(i => ((Mesh)new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.17f, Height = 0.03f, RadialSegments = 10, Rings = 1 },
                new Vector3(Mathf.Cos(i * 1.26f) * 0.3f, 0.06f + i % 2 * 0.03f, Mathf.Sin(i * 1.26f) * 0.3f), Basis.Identity))]);
            Add(mesh, Petal, [.. Enumerable.Range(0, 11).Select(i =>
            {
                var turn = new Basis(Vector3.Up, i * 2.4f) * new Basis(Vector3.Right, i < 6 ? 0.95f : 0.45f);
                return ((Mesh)new SphereMesh { Radius = 0.06f, Height = 0.34f, RadialSegments = 6, Rings = 4 }, new Vector3(0, 0.2f, 0) + turn * new Vector3(0, 0.15f, 0), turn);
            })]);
            Add(mesh, Ear, (new SphereMesh { Radius = 0.06f, Height = 0.12f, RadialSegments = 8, Rings = 4 }, new Vector3(0, 0.27f, 0), Basis.Identity));
            return mesh;
        }
        if (kind == PropKind.Fruit)
        {
            // Wide leaves around a stem, with the fruit hanging where a hand can reach it
            Add(mesh, Bark, (new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.08f, Height = 1.2f, RadialSegments = 6, Rings = 1 }, new Vector3(0, 0.6f, 0), Basis.Identity));
            Add(mesh, Crown, [.. Enumerable.Range(0, 8).Select(i =>
            {
                var turn = new Basis(Vector3.Up, i * 0.785f) * new Basis(Vector3.Right, 1.1f + i % 2 * 0.35f);
                return ((Mesh)new SphereMesh { Radius = 0.13f, Height = 1f, RadialSegments = 6, Rings = 4 }, new Vector3(0, 1.2f, 0) + turn * new Vector3(0, 0.45f, 0), turn.Scaled(new Vector3(1f, 0.6f, 1f)));
            })]);
            Add(mesh, Carrot, [.. Enumerable.Range(0, 4).Select(i => ((Mesh)new SphereMesh { Radius = 0.1f, Height = 0.23f, RadialSegments = 8, Rings = 5 },
                new Vector3(Mathf.Cos(i * 1.57f + 0.4f) * 0.17f, 0.95f - i % 2 * 0.1f, Mathf.Sin(i * 1.57f + 0.4f) * 0.17f), Basis.Identity))]);
            return mesh;
        }
        if (kind is PropKind.Root or PropKind.Herb)
        {
            bool root = kind == PropKind.Root;
            Add(mesh, root ? Crown : Leaf, [.. Enumerable.Range(0, root ? 7 : 9).Select(i =>
            {
                var turn = new Basis(Vector3.Up, i * 2.4f) * new Basis(Vector3.Right, root ? 0.5f : 0.2f + i % 3 * 0.1f);
                float tall = root ? 0.75f : 0.6f;
                return ((Mesh)new CylinderMesh { TopRadius = 0f, BottomRadius = root ? 0.07f : 0.025f, Height = tall, RadialSegments = 4, Rings = 1 }, turn * new Vector3(0, tall / 2f, 0), turn);
            })]);
            if (root)
                Add(mesh, Carrot, (new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.1f, Height = 0.24f, RadialSegments = 8, Rings = 1 }, new Vector3(0, 0.08f, 0), Basis.Identity));
            else
                Add(mesh, Blossom, [.. Enumerable.Range(0, 9).Select(i => ((Mesh)new SphereMesh { Radius = 0.05f, Height = 0.14f, RadialSegments = 6, Rings = 3 },
                    new Basis(Vector3.Up, i * 2.4f) * new Basis(Vector3.Right, 0.2f + i % 3 * 0.1f) * new Vector3(0, 0.6f, 0), Basis.Identity))]);
            return mesh;
        }
        Add(mesh, kind == PropKind.Rock ? Rock : Bark, kind == PropKind.Rock
            ? (new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 9, Rings = 5 }, Vector3.Zero, Basis.Identity)
            : (Trunk(h), new Vector3(0, h / 2f - 0.3f, 0), Basis.Identity));
        if (kind == PropKind.Pine)
            Add(mesh, Needles, [.. new[] { 0, 1, 2, 3 }.Select(i =>
                ((Mesh)new CylinderMesh { TopRadius = 0.05f, BottomRadius = 2.0f - i * 0.42f, Height = 2.6f, RadialSegments = 9, Rings = 1, CapBottom = true },
                    new Vector3(0, 2.6f + i * 1.35f, 0), Basis.Identity))]);
        else if (kind == PropKind.Broadleaf)
            Add(mesh, FarCrown, [.. new[] { (new Vector3(0, 1.45f, 0), 1.6f), (new Vector3(1f, 0.55f, 0.35f), 1.45f), (new Vector3(-0.75f, 0.5f, 0.8f), 1.4f), (new Vector3(-0.2f, 0.6f, -1f), 1.45f) }.Select(b =>
                ((Mesh)new SphereMesh { Radius = b.Item2, Height = b.Item2 * 1.8f, RadialSegments = 8, Rings = 4 }, b.Item1 + new Vector3(0, h, 0), Basis.Identity))]);
        else if (kind == PropKind.DeadTree)
            Add(mesh, Bark, [.. new[] { 0, 1, 2 }.Select(i => ((Mesh)new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.1f, Height = 1.7f, RadialSegments = 6, Rings = 1 },
                new Vector3(Mathf.Cos(i * 2.1f) * 0.55f, 2.3f + i * 0.55f, -Mathf.Sin(i * 2.1f) * 0.55f),
                new Basis(Vector3.Up, i * 2.1f) * new Basis(Vector3.Back, -0.85f)))]);
        return mesh;
    }

    private static ArrayMesh Broadleaf(Random random, int leaves)
    {
        const float height = Prop.TrunkHeight;
        var mesh = new ArrayMesh();
        Add(mesh, Bark, (Trunk(height), new Vector3(0, height / 2f - 0.3f, 0), Basis.Identity));
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        int lobes = 5 + random.Next(3);
        float crown = height + 0.6f;
        for (int l = 0; l < lobes; l++)
        {
            float a = MathF.Tau * l / lobes + random.NextSingle(), away = l == 0 ? 0f : 1.0f + random.NextSingle() * 0.6f;
            var center = new Vector3(MathF.Cos(a) * away, crown + (l == 0 ? 0.9f : random.NextSingle() * 0.7f - 0.3f), MathF.Sin(a) * away);
            float radius = 1.15f + random.NextSingle() * 0.45f;
            for (int i = 0; i < 95; i++)
            {
                // Even spread of cards over a ball, each roughly facing outward
                float t = (i + 0.5f) / 95f, yaw = i * 2.39996f, y = 1f - 2f * t, ring = MathF.Sqrt(1f - y * y);
                var dir = new Vector3(MathF.Cos(yaw) * ring, y, MathF.Sin(yaw) * ring);
                var at = center + dir * radius * (0.72f + random.NextSingle() * 0.3f);
                var facing = (dir + new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 1.3f).Normalized();
                var side = facing.Cross(MathF.Abs(facing.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
                var up = side.Cross(facing);
                float size = 0.42f + random.NextSingle() * 0.22f;
                tool.SetColor(new Color(Math.Clamp((at.Y - crown + 1.2f) / 3.4f, 0f, 1f), 0, 0));
                var normal = (dir * 0.6f + (at - new Vector3(0, crown, 0)).Normalized() * 0.7f).Normalized();
                foreach (var (x, v) in new[] { (-1, -1), (1, -1), (1, 1), (-1, -1), (1, 1), (-1, 1) })
                {
                    tool.SetNormal(normal);
                    tool.SetUV(new Vector2(x * 0.5f + 0.5f, v * 0.5f + 0.5f));
                    tool.AddVertex(at + (side * x + up * v) * size);
                }
            }
        }
        tool.Commit(mesh);
        mesh.SurfaceSetMaterial(1, Leaves[leaves]);
        return mesh;
    }

    /// <summary>A boulder one meter in radius.</summary>
    public static ArrayMesh Boulder(Random random)
    {
        var noise = new Noise((uint)random.Next());
        var sphere = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 26, Rings = 14 };
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var arrays = sphere.GetMeshArrays();
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        foreach (int i in arrays[(int)Mesh.ArrayType.Index].AsInt32Array())
        {
            var v = vertices[i];
            tool.AddVertex(v * (0.98f + 0.05f * noise.At(v.X * 1.5f + v.Y, v.Z * 1.5f - v.Y)));
        }
        tool.GenerateNormals();
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, Rock);
        return mesh;
    }

    /// <summary>Puffs of cloud around the waist of an island, so it looks like it rests on them.</summary>
    public static Node3D CloudBank(Random random, float radius)
    {
        var bank = new Node3D();
        int count = 16;
        for (int i = 0; i < count; i++)
        {
            float a = MathF.Tau * i / count + random.NextSingle() * 0.4f, r = radius * (0.55f + random.NextSingle() * 0.45f);
            float size = radius * (0.24f + random.NextSingle() * 0.2f);
            bank.AddChild(new MeshInstance3D
            {
                Mesh = PuffMesh, MaterialOverride = Puff,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(MathF.Cos(a) * r, -radius * (0.38f + random.NextSingle() * 0.3f), MathF.Sin(a) * r),
                Scale = new Vector3(size * 1.35f, size * 0.75f, size * 1.1f),
            });
        }
        return bank;
    }
}
