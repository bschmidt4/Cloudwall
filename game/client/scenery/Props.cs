using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;
using Noise = Cloudwall.Shared.World.Noise;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Trees, boulders and cloud banks made in code, standing in until there are real models.</summary>
public static class Props
{
    private static readonly Material Rock = Look.Material("rock", ("moss", 0.8f));
    private static readonly Material Bark = Look.Material("cloth", ("color", new Color(0.36f, 0.26f, 0.19f)));
    private static readonly Material[] Leaves =
    [
        Look.Material("leaves"),
        Look.Material("leaves", ("dark", new Color(0.24f, 0.40f, 0.13f)), ("bright", new Color(0.66f, 0.70f, 0.22f))),
        Look.Material("leaves", ("dark", new Color(0.12f, 0.33f, 0.20f)), ("bright", new Color(0.38f, 0.60f, 0.28f))),
    ];
    private static readonly Material Puff = Look.Material("cloud_puff");
    private static readonly Mesh PuffMesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 40, Rings = 20 };

    public static Node3D Tree(Random random)
    {
        var tree = new Node3D { RotationDegrees = new Vector3(0, random.Next(360), 0), Scale = Vector3.One * (0.85f + random.NextSingle() * 0.6f) };
        float height = 3.6f + random.NextSingle() * 1.6f;
        tree.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.34f, Height = height, RadialSegments = 9 },
            Position = new Vector3(0, height / 2f - 0.2f, 0), MaterialOverride = Bark,
        });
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
        tree.AddChild(new MeshInstance3D { Mesh = tool.Commit(), MaterialOverride = Leaves[random.Next(Leaves.Length)] });
        return tree;
    }

    public static Node3D Boulder(Random random, float size)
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
            tool.AddVertex(v * (0.85f + 0.4f * noise.At(v.X * 1.5f + v.Y, v.Z * 1.5f - v.Y)));
        }
        tool.GenerateNormals();
        return new MeshInstance3D
        {
            Mesh = tool.Commit(), MaterialOverride = Rock,
            Scale = new Vector3(size * (0.8f + random.NextSingle() * 0.5f), size * (0.6f + random.NextSingle() * 0.4f), size),
            RotationDegrees = new Vector3(random.Next(-12, 12), random.Next(360), random.Next(-12, 12)),
        };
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
