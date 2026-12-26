using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Animals made of simple shapes, standing in until there are real models. They look along -Z.</summary>
public static class CreatureModel
{
    private static readonly System.Collections.Generic.Dictionary<CreatureKind, Mesh> Known = [];

    private static readonly Material Fur = Look.Material("cloth", ("color", new Color(0.62f, 0.48f, 0.34f)));
    private static readonly Material Belly = Look.Material("cloth", ("color", new Color(0.93f, 0.89f, 0.82f)));
    private static readonly Material Feather = Look.Material("cloth", ("color", new Color(0.72f, 0.33f, 0.2f)));
    private static readonly Material Wing = Look.Material("cloth", ("color", new Color(0.42f, 0.24f, 0.2f)));
    private static readonly Material Beak = Look.Material("cloth", ("color", new Color(0.95f, 0.72f, 0.25f)));
    private static readonly Material Comb = Look.Material("cloth", ("color", new Color(0.85f, 0.15f, 0.15f)));
    private static readonly Material Eye = Look.Material("cloth", ("color", new Color(0.08f, 0.07f, 0.07f)));

    public static Node3D Create(CreatureKind kind)
    {
        if (!Known.TryGetValue(kind, out var mesh))
            Known[kind] = mesh = kind == CreatureKind.Rabbit ? Rabbit() : Fowl();
        var node = new Node3D();
        node.AddChild(new MeshInstance3D { Mesh = mesh });
        return node;
    }

    private static Mesh Ball(float radius, float height) => new SphereMesh { Radius = radius, Height = height, RadialSegments = 12, Rings = 7 };
    private static Basis Tilt(float x, float z = 0f) => new Basis(Vector3.Back, z) * new Basis(Vector3.Right, x);

    private static ArrayMesh Rabbit()
    {
        var mesh = new ArrayMesh();
        Props.Add(mesh, Fur,
            (Ball(0.17f, 0.46f), new Vector3(0, 0.2f, 0.05f), Tilt(1.35f)),
            (Ball(0.115f, 0.24f), new Vector3(0, 0.36f, -0.2f), Basis.Identity),
            (Ball(0.035f, 0.26f), new Vector3(-0.05f, 0.55f, -0.16f), Tilt(0.25f, 0.18f)),
            (Ball(0.035f, 0.26f), new Vector3(0.05f, 0.55f, -0.16f), Tilt(0.25f, -0.18f)),
            (Ball(0.075f, 0.2f), new Vector3(-0.13f, 0.12f, 0.12f), Tilt(1.2f)),
            (Ball(0.075f, 0.2f), new Vector3(0.13f, 0.12f, 0.12f), Tilt(1.2f)),
            (Ball(0.045f, 0.16f), new Vector3(-0.08f, 0.07f, -0.14f), Basis.Identity),
            (Ball(0.045f, 0.16f), new Vector3(0.08f, 0.07f, -0.14f), Basis.Identity));
        Props.Add(mesh, Belly, (Ball(0.075f, 0.15f), new Vector3(0, 0.26f, 0.28f), Basis.Identity), (Ball(0.06f, 0.1f), new Vector3(0, 0.33f, -0.29f), Basis.Identity));
        Props.Add(mesh, Eye, (Ball(0.02f, 0.04f), new Vector3(-0.095f, 0.39f, -0.25f), Basis.Identity), (Ball(0.02f, 0.04f), new Vector3(0.095f, 0.39f, -0.25f), Basis.Identity));
        return mesh;
    }

    private static ArrayMesh Fowl()
    {
        var mesh = new ArrayMesh();
        Props.Add(mesh, Feather,
            (Ball(0.17f, 0.42f), new Vector3(0, 0.32f, 0.02f), Tilt(1.1f)),
            (Ball(0.07f, 0.3f), new Vector3(0, 0.5f, -0.17f), Tilt(-0.35f)),
            (Ball(0.075f, 0.15f), new Vector3(0, 0.63f, -0.21f), Basis.Identity));
        Props.Add(mesh, Wing,
            (Ball(0.06f, 0.3f), new Vector3(-0.155f, 0.35f, 0.04f), Tilt(1.25f)),
            (Ball(0.06f, 0.3f), new Vector3(0.155f, 0.35f, 0.04f), Tilt(1.25f)),
            (Ball(0.05f, 0.34f), new Vector3(0, 0.48f, 0.24f), Tilt(0.7f)));
        Props.Add(mesh, Beak,
            (new CylinderMesh { TopRadius = 0f, BottomRadius = 0.03f, Height = 0.09f, RadialSegments = 6, Rings = 1 }, new Vector3(0, 0.62f, -0.31f), Tilt(-1.57f)),
            (new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.02f, Height = 0.2f, RadialSegments = 5, Rings = 1 }, new Vector3(-0.06f, 0.1f, 0f), Basis.Identity),
            (new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.02f, Height = 0.2f, RadialSegments = 5, Rings = 1 }, new Vector3(0.06f, 0.1f, 0f), Basis.Identity));
        Props.Add(mesh, Comb, (Ball(0.022f, 0.1f), new Vector3(0, 0.71f, -0.21f), Tilt(1.57f)));
        Props.Add(mesh, Eye, (Ball(0.015f, 0.03f), new Vector3(-0.066f, 0.65f, -0.25f), Basis.Identity), (Ball(0.015f, 0.03f), new Vector3(0.066f, 0.65f, -0.25f), Basis.Identity));
        return mesh;
    }
}
