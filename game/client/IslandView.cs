using System.Linq;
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
        AddChild(Surface(shape, shape.Indices[..shape.TopIndexCount], new Color(0.45f, 0.68f, 0.3f)));
        AddChild(Surface(shape, shape.Indices[shape.TopIndexCount..], new Color(0.52f, 0.46f, 0.42f)));
    }

    private static MeshInstance3D Surface(IslandShape shape, int[] indices, Color color)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var v in indices.Select(i => shape.Vertices[i].ToGodot()))
            tool.AddVertex(v);
        tool.GenerateNormals();
        return new MeshInstance3D
        {
            Mesh = tool.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 1f },
        };
    }
}
