using System;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws an island. It has no collision of its own; prediction handles that.</summary>
public partial class IslandView : Node3D
{
    public IslandView() { }

    public IslandView(uint seed, float radius)
    {
        var shape = new IslandShape(seed, radius);
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var v in shape.Indices.Select(i => shape.Vertices[i].ToGodot()))
            tool.AddVertex(v);
        tool.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = tool.Commit(), MaterialOverride = Look.Material("rock") });

        var random = new Random((int)seed);
        AddChild(Props.CloudBank(random, radius));
        for (int i = 0; i < 12; i++)
        {
            float a = random.NextSingle() * MathF.Tau, r = radius * (0.2f + random.NextSingle() * 0.5f);
            float x = MathF.Cos(a) * r, z = MathF.Sin(a) * r;
            var tree = Props.Tree(random);
            tree.Position = new Vector3(x, shape.TopAt(x, z), z);
            AddChild(tree);
        }
    }
}
