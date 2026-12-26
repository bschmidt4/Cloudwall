using System;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Draws an island. It has no collision of its own; prediction handles that.</summary>
public partial class IslandView : Node3D
{
    public IslandShape? Shape { get; }

    public IslandView() { }

    /// <summary>Pale streaks that rise in a column, as long as it reaches.</summary>
    private static Node3D Wind(NVector3 from, float height)
    {
        var column = new Node3D { Position = from.ToGodot() };
        if (height <= 0f)
            return column;
        var pale = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.9f, 0.97f, 1f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY, BillboardKeepScale = true,
        };
        float seconds = height / Locomotion.WindLift;
        column.AddChild(new CpuParticles3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.07f, 3f), Material = pale }, Amount = (int)(height * 1.2f), Lifetime = seconds, Preprocess = seconds,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(Locomotion.WindRadius * 0.7f, 0.5f, Locomotion.WindRadius * 0.7f),
            Direction = Vector3.Up, Spread = 0f, Gravity = Vector3.Zero, InitialVelocityMin = Locomotion.WindLift * 0.85f, InitialVelocityMax = Locomotion.WindLift,
            LocalCoords = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        // A ring of stones shows where to stand.
        var stone = Look.Material("rock", ("moss", 0f), ("rides", true));
        for (int i = 0; i < 9; i++)
        {
            float a = MathF.Tau * i / 9f;
            column.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.6f, 0.35f, 0.4f) }, MaterialOverride = stone,
                Position = new Vector3(MathF.Cos(a) * 3.6f, 0.05f, MathF.Sin(a) * 3.6f), Rotation = new Vector3(0, -a, 0),
            });
        }
        return column;
    }

    public IslandView(uint seed, float radius, float wind)
    {
        var shape = Shape = IslandShape.Of(seed, radius);
        AddChild(Side(shape, 0, shape.TopIndexCount, Look.Material("ground", ("rides", true)), GroundView.ColorOf(shape.Biome, 80f)));
        AddChild(Side(shape, shape.TopIndexCount, shape.Indices.Length - shape.TopIndexCount, Look.Material("rock", ("rides", true)), Colors.White));

        var random = new Random((int)seed);
        AddChild(Props.CloudBank(random, radius));
        AddChild(Wind(shape.Site(SiteKind.Wind).At, wind));
        for (int i = 0; i < 12; i++)
        {
            float a = random.NextSingle() * MathF.Tau, r = radius * (0.2f + random.NextSingle() * 0.5f);
            float x = MathF.Cos(a) * r, z = MathF.Sin(a) * r;
            var tree = Props.Tree(random);
            tree.Position = new Vector3(x, shape.GroundAt(x, z), z);
            AddChild(tree);
        }
    }

    private static MeshInstance3D Side(IslandShape shape, int first, int count, Material material, Color color)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (int i in shape.Indices.Skip(first).Take(count))
        {
            tool.SetColor(color);
            tool.AddVertex(shape.Vertices[i].ToGodot());
        }
        tool.GenerateNormals();
        return new MeshInstance3D { Mesh = tool.Commit(), MaterialOverride = material };
    }
}
