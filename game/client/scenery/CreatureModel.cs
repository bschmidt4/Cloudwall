using Cloudwall.Shared.Sim;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Animals made of simple shapes, standing in until there are real models. They look along -Z.</summary>
public static class CreatureModel
{
    private static readonly System.Collections.Generic.Dictionary<CreatureKind, Model> Known = [];

    private static readonly Material Fur = Look.Material("cloth", ("color", new Color(0.62f, 0.48f, 0.34f)));
    private static readonly Material Belly = Look.Material("cloth", ("color", new Color(0.93f, 0.89f, 0.82f)));
    private static readonly Material Feather = Look.Material("cloth", ("color", new Color(0.72f, 0.33f, 0.2f)));
    private static readonly Material Wing = Look.Material("cloth", ("color", new Color(0.42f, 0.24f, 0.2f)));
    private static readonly Material Beak = Look.Material("cloth", ("color", new Color(0.95f, 0.72f, 0.25f)));
    private static readonly Material Comb = Look.Material("cloth", ("color", new Color(0.85f, 0.15f, 0.15f)));
    private static readonly Material Eye = Look.Material("cloth", ("color", new Color(0.08f, 0.07f, 0.07f)));

    private static readonly Material Bristle = Look.Material("cloth", ("color", new Color(0.33f, 0.23f, 0.17f)));
    private static readonly Material Tusk = Look.Material("cloth", ("color", new Color(0.94f, 0.9f, 0.78f)));
    private static readonly Material Gray = Look.Material("cloth", ("color", new Color(0.44f, 0.47f, 0.52f)));
    private static readonly Material Pale = Look.Material("cloth", ("color", new Color(0.78f, 0.78f, 0.78f)));
    private static readonly Material Brown = Look.Material("cloth", ("color", new Color(0.29f, 0.19f, 0.13f)));
    private static readonly Material Shell = Look.Material("cloth", ("color", new Color(0.64f, 0.28f, 0.18f)));
    private static readonly Material Sting = Look.Material("cloth", ("color", new Color(0.56f, 0.82f, 0.31f)));
    private static readonly Material Stone = Look.Material("cloth", ("color", new Color(0.4f, 0.45f, 0.5f)));
    private static readonly Material Glow = Look.Material("cloth", ("color", new Color(0.55f, 0.95f, 0.9f)));

    private static readonly Material Gold = Look.Material("cloth", ("color", new Color(0.76f, 0.5f, 0.2f)));
    private static readonly Material Spots = Look.Material("cloth", ("color", new Color(0.2f, 0.13f, 0.09f)));
    private static readonly Material Slime = Look.Material("cloth", ("color", new Color(0.42f, 0.49f, 0.2f)));
    private static readonly Material Wart = Look.Material("cloth", ("color", new Color(0.66f, 0.62f, 0.25f)));
    private static readonly Material Char = Look.Material("cloth", ("color", new Color(0.17f, 0.13f, 0.13f)));
    private static readonly Material Ember = Look.Material("cloth", ("color", new Color(1f, 0.38f, 0.1f)));

    /// <param name="Front">The head, or whatever else shows what it is about to do, and where that turns. Null for harmless ones.</param>
    private readonly record struct Model(Mesh Body, Mesh? Front, Vector3 Neck);

    /// <returns>The body, and the part in front that can turn, if it has one.</returns>
    public static (Node3D Body, Node3D? Front) Create(CreatureKind kind)
    {
        if (!Known.TryGetValue(kind, out var model))
            Known[kind] = model = kind switch
            {
                CreatureKind.Rabbit => new(Rabbit(), null, default),
                CreatureKind.Fowl => new(Fowl(), null, default),
                CreatureKind.Boar => Boar(),
                CreatureKind.Wolf => Wolf(),
                CreatureKind.Bear => Bear(),
                CreatureKind.Scorpion => Scorpion(),
                CreatureKind.Cat => Cat(),
                CreatureKind.Toad => Toad(),
                CreatureKind.Lizard => Lizard(),
                _ => Crawler(),
            };
        var node = new Node3D();
        node.AddChild(new MeshInstance3D { Mesh = model.Body });
        if (model.Front == null)
            return (node, null);
        var front = new Node3D { Position = model.Neck };
        front.AddChild(new MeshInstance3D { Mesh = model.Front });
        node.AddChild(front);
        return (node, front);
    }

    private static Mesh Leg(float radius, float height) => new CylinderMesh { TopRadius = radius * 1.25f, BottomRadius = radius, Height = height, RadialSegments = 8, Rings = 1 };
    private static Mesh Spike(float radius, float height) => new CylinderMesh { TopRadius = 0f, BottomRadius = radius, Height = height, RadialSegments = 6, Rings = 1 };

    private static (Mesh, Vector3, Basis)[] Legs(float radius, float height, float side, float front, float back) =>
    [
        (Leg(radius, height), new Vector3(-side, height / 2f, -front), Basis.Identity), (Leg(radius, height), new Vector3(side, height / 2f, -front), Basis.Identity),
        (Leg(radius, height), new Vector3(-side, height / 2f, back), Basis.Identity), (Leg(radius, height), new Vector3(side, height / 2f, back), Basis.Identity),
    ];

    private static (Mesh, Vector3, Basis)[] Eyes(float radius, float side, float up, float ahead) =>
        [(Ball(radius, radius * 2f), new Vector3(-side, up, -ahead), Basis.Identity), (Ball(radius, radius * 2f), new Vector3(side, up, -ahead), Basis.Identity)];

    private static Model Boar()
    {
        var body = new ArrayMesh();
        Props.Add(body, Bristle, [(Ball(0.36f, 1.3f), new Vector3(0, 0.58f, 0.05f), Tilt(1.5f)), (Ball(0.12f, 0.95f), new Vector3(0, 0.9f, -0.05f), Tilt(1.45f)), .. Legs(0.07f, 0.4f, 0.2f, 0.32f, 0.42f)]);
        var head = new ArrayMesh();
        Props.Add(head, Bristle, (Ball(0.24f, 0.65f), new Vector3(0, 0, -0.2f), Tilt(1.35f)), (Spike(0.08f, 0.18f), new Vector3(-0.15f, 0.23f, -0.05f), Tilt(0f, 0.4f)), (Spike(0.08f, 0.18f), new Vector3(0.15f, 0.23f, -0.05f), Tilt(0f, -0.4f)));
        Props.Add(head, Fur, (Leg(0.1f, 0.14f), new Vector3(0, -0.07f, -0.52f), Tilt(1.57f)));
        Props.Add(head, Tusk, (Spike(0.035f, 0.22f), new Vector3(-0.14f, 0f, -0.48f), Tilt(-0.4f, 0.4f)), (Spike(0.035f, 0.22f), new Vector3(0.14f, 0f, -0.48f), Tilt(-0.4f, -0.4f)));
        Props.Add(head, Eye, Eyes(0.03f, 0.18f, 0.08f, 0.33f));
        return new(body, head, new Vector3(0, 0.6f, -0.5f));
    }

    private static Model Wolf()
    {
        var body = new ArrayMesh();
        Props.Add(body, Gray, [(Ball(0.23f, 1.15f), new Vector3(0, 0.65f, 0.05f), Tilt(1.57f)), (Ball(0.09f, 0.6f), new Vector3(0, 0.62f, 0.8f), Tilt(1.1f)), .. Legs(0.05f, 0.55f, 0.14f, 0.35f, 0.42f)]);
        Props.Add(body, Pale, (Ball(0.18f, 0.7f), new Vector3(0, 0.58f, -0.18f), Tilt(1.5f)));
        var head = new ArrayMesh();
        Props.Add(head, Gray, (Ball(0.16f, 0.36f), new Vector3(0, 0.06f, -0.12f), Tilt(1.2f)), (Spike(0.06f, 0.18f), new Vector3(-0.09f, 0.26f, -0.06f), Basis.Identity), (Spike(0.06f, 0.18f), new Vector3(0.09f, 0.26f, -0.06f), Basis.Identity));
        Props.Add(head, Pale, (Ball(0.08f, 0.3f), new Vector3(0, 0f, -0.34f), Tilt(1.57f)));
        Props.Add(head, Eye, [.. Eyes(0.025f, 0.1f, 0.11f, 0.25f), (Ball(0.03f, 0.06f), new Vector3(0, 0.02f, -0.49f), Basis.Identity)]);
        return new(body, head, new Vector3(0, 0.82f, -0.5f));
    }

    private static Model Bear()
    {
        var body = new ArrayMesh();
        Props.Add(body, Brown, [(Ball(0.58f, 1.9f), new Vector3(0, 0.95f, 0.05f), Tilt(1.57f)), (Ball(0.4f, 0.8f), new Vector3(0, 1.2f, -0.45f), Basis.Identity), .. Legs(0.15f, 0.65f, 0.33f, 0.55f, 0.6f)]);
        var head = new ArrayMesh();
        Props.Add(head, Brown, (Ball(0.32f, 0.62f), new Vector3(0, 0, -0.15f), Basis.Identity), (Ball(0.1f, 0.2f), new Vector3(-0.23f, 0.27f, -0.08f), Basis.Identity), (Ball(0.1f, 0.2f), new Vector3(0.23f, 0.27f, -0.08f), Basis.Identity));
        Props.Add(head, Fur, (Ball(0.15f, 0.36f), new Vector3(0, -0.08f, -0.45f), Tilt(1.57f)));
        Props.Add(head, Eye, [.. Eyes(0.035f, 0.14f, 0.09f, 0.42f), (Ball(0.05f, 0.09f), new Vector3(0, -0.03f, -0.62f), Basis.Identity)]);
        return new(body, head, new Vector3(0, 1.25f, -0.85f));
    }

    private static Model Scorpion()
    {
        var body = new ArrayMesh();
        var parts = new System.Collections.Generic.List<(Mesh, Vector3, Basis)> { (Ball(0.42f, 1.3f), new Vector3(0, 0.35f, 0.05f), new Basis(Vector3.Right, 1.57f).Scaled(new Vector3(1f, 0.6f, 1f))) };
        // The tail bends over its back.
        foreach (var (y, z, size) in new[] { (0.42f, 0.75f, 0.17f), (0.62f, 0.98f, 0.15f), (0.88f, 1.05f, 0.14f), (1.12f, 0.95f, 0.13f), (1.28f, 0.74f, 0.12f) })
            parts.Add((Ball(size, size * 2f), new Vector3(0, y, z), Basis.Identity));
        for (int i = 0; i < 4; i++)
            foreach (int side in new[] { -1, 1 })
                parts.Add((Leg(0.035f, 0.65f), new Vector3(side * 0.55f, 0.22f, -0.35f + i * 0.25f), Tilt(0f, side)));
        Props.Add(body, Shell, [.. parts]);
        Props.Add(body, Sting, (Spike(0.09f, 0.34f), new Vector3(0, 1.26f, 0.52f), Tilt(-1.9f)));
        Props.Add(body, Eye, Eyes(0.04f, 0.12f, 0.45f, 0.55f));
        var claws = new ArrayMesh();
        foreach (int side in new[] { -1, 1 })
        {
            Props.Add(claws, Shell, (Leg(0.06f, 0.5f), new Vector3(side * 0.38f, 0.02f, -0.18f), new Basis(Vector3.Up, side * -0.5f) * Tilt(1.57f)), (Ball(0.17f, 0.44f), new Vector3(side * 0.4f, 0.06f, -0.55f), Tilt(1.57f)),
                (Spike(0.07f, 0.36f), new Vector3(side * 0.48f, 0.06f, -0.85f), Tilt(-1.57f)), (Spike(0.05f, 0.3f), new Vector3(side * 0.31f, 0.06f, -0.82f), Tilt(-1.57f)));
        }
        return new(body, claws, new Vector3(0, 0.35f, -0.4f));
    }

    private static Model Cat()
    {
        var body = new ArrayMesh();
        Props.Add(body, Gold, [(Ball(0.25f, 1.25f), new Vector3(0, 0.66f, 0.05f), Tilt(1.57f)), (Ball(0.045f, 0.75f), new Vector3(0, 0.6f, 0.85f), Tilt(1.25f)), (Ball(0.045f, 0.45f), new Vector3(0, 0.55f, 1.25f), Tilt(2f)), .. Legs(0.06f, 0.55f, 0.15f, 0.38f, 0.42f)]);
        Props.Add(body, Spots, [.. System.Linq.Enumerable.Range(0, 22).Select(i =>
        {
            float around = i * 2.4f, along = -0.45f + i * 0.043f, wide = 0.245f * Mathf.Sqrt(Mathf.Max(0.1f, 1f - along * along / 0.39f));
            return (Ball(0.05f, 0.1f), new Vector3(Mathf.Sin(around) * wide, 0.66f + Mathf.Abs(Mathf.Cos(around)) * wide, 0.05f + along), Basis.Identity);
        })]);
        var head = new ArrayMesh();
        Props.Add(head, Gold, (Ball(0.18f, 0.36f), new Vector3(0, 0.05f, -0.12f), Basis.Identity), (Ball(0.055f, 0.13f), new Vector3(-0.12f, 0.21f, -0.06f), Basis.Identity), (Ball(0.055f, 0.13f), new Vector3(0.12f, 0.21f, -0.06f), Basis.Identity));
        Props.Add(head, Belly, (Ball(0.085f, 0.18f), new Vector3(0, -0.01f, -0.27f), Tilt(1.57f)));
        Props.Add(head, Sting, Eyes(0.028f, 0.075f, 0.1f, 0.27f));
        Props.Add(head, Eye, (Ball(0.028f, 0.05f), new Vector3(0, 0.03f, -0.35f), Basis.Identity));
        return new(body, head, new Vector3(0, 0.78f, -0.55f));
    }

    private static Model Toad()
    {
        var body = new ArrayMesh();
        Props.Add(body, Slime, [(Ball(0.6f, 0.95f), new Vector3(0, 0.45f, 0.1f), Basis.Identity), (Ball(0.26f, 0.7f), new Vector3(-0.55f, 0.27f, 0.35f), Tilt(1.1f)), (Ball(0.26f, 0.7f), new Vector3(0.55f, 0.27f, 0.35f), Tilt(1.1f)),
            (Leg(0.09f, 0.4f), new Vector3(-0.42f, 0.2f, -0.35f), Tilt(0.2f, -0.3f)), (Leg(0.09f, 0.4f), new Vector3(0.42f, 0.2f, -0.35f), Tilt(0.2f, 0.3f))]);
        Props.Add(body, Wart, [.. System.Linq.Enumerable.Range(0, 14).Select(i => (Ball(0.07f, 0.12f),
            new Vector3(Mathf.Cos(i * 2.4f) * (0.1f + i * 0.03f), 0.45f + 0.46f * Mathf.Sqrt(1f - (0.1f + i * 0.03f) * (0.1f + i * 0.03f) / 0.36f), 0.1f + Mathf.Sin(i * 2.4f) * (0.1f + i * 0.03f)), Basis.Identity))]);
        var head = new ArrayMesh();
        Props.Add(head, Slime, (Ball(0.42f, 0.5f), new Vector3(0, 0, -0.12f), Basis.Identity), (Ball(0.13f, 0.26f), new Vector3(-0.23f, 0.23f, -0.15f), Basis.Identity), (Ball(0.13f, 0.26f), new Vector3(0.23f, 0.23f, -0.15f), Basis.Identity));
        Props.Add(head, Comb, (Ball(0.3f, 0.07f), new Vector3(0, -0.06f, -0.27f), Basis.Identity));
        Props.Add(head, Beak, Eyes(0.07f, 0.24f, 0.26f, 0.25f));
        return new(body, head, new Vector3(0, 0.55f, -0.4f));
    }

    private static Model Lizard()
    {
        var body = new ArrayMesh();
        Props.Add(body, Char, [(Ball(0.36f, 1.5f), new Vector3(0, 0.42f, 0.05f), Tilt(1.57f)), (Ball(0.2f, 1.1f), new Vector3(0, 0.36f, 1f), Tilt(1.5f)), (Ball(0.11f, 0.9f), new Vector3(0, 0.28f, 1.65f), Tilt(1.45f)),
            .. new[] { (-1, -0.4f), (1, -0.4f), (-1, 0.45f), (1, 0.45f) }.Select(l => (Leg(0.09f, 0.55f), new Vector3(l.Item1 * 0.42f, 0.24f, l.Item2), Tilt(0f, l.Item1 * 0.7f)))]);
        // Glowing cracks along its back
        Props.Add(body, Ember, [.. System.Linq.Enumerable.Range(0, 8).Select(i => (Spike(0.07f, 0.26f), new Vector3(0, i < 5 ? 0.82f - Mathf.Abs(i - 2) * 0.04f : 0.62f - (i - 5) * 0.09f, -0.45f + i * 0.24f), Tilt(0.4f)))]);
        var head = new ArrayMesh();
        Props.Add(head, Char, (Ball(0.24f, 0.62f), new Vector3(0, 0, -0.22f), Tilt(1.5f)), (Spike(0.05f, 0.22f), new Vector3(-0.13f, 0.2f, -0.02f), Tilt(0.7f, 0.3f)), (Spike(0.05f, 0.22f), new Vector3(0.13f, 0.2f, -0.02f), Tilt(0.7f, -0.3f)));
        Props.Add(head, Ember, Eyes(0.045f, 0.15f, 0.12f, 0.33f));
        return new(body, head, new Vector3(0, 0.52f, -0.46f));
    }

    private static Model Crawler()
    {
        var body = new ArrayMesh();
        var parts = new System.Collections.Generic.List<(Mesh, Vector3, Basis)>();
        for (int i = 0; i < 4; i++)
            parts.Add((Ball(0.34f - i * 0.05f, 0.5f - i * 0.06f), new Vector3(0, 0.28f, -0.2f + i * 0.3f), Basis.Identity));
        for (int i = 0; i < 3; i++)
            foreach (int side in new[] { -1, 1 })
                parts.Add((Leg(0.05f, 0.6f), new Vector3(side * 0.45f, 0.2f, -0.3f + i * 0.35f), Tilt(0f, side * 0.9f)));
        Props.Add(body, Stone, [.. parts]);
        var head = new ArrayMesh();
        Props.Add(head, Stone, (Ball(0.25f, 0.42f), new Vector3(0, 0, -0.12f), Basis.Identity));
        Props.Add(head, Tusk, (Spike(0.05f, 0.3f), new Vector3(-0.12f, -0.05f, -0.42f), new Basis(Vector3.Up, -0.3f) * Tilt(-1.57f)), (Spike(0.05f, 0.3f), new Vector3(0.12f, -0.05f, -0.42f), new Basis(Vector3.Up, 0.3f) * Tilt(-1.57f)));
        // Its eyes can be seen in the dark, up on the ceiling.
        Props.Add(head, Glow, Eyes(0.05f, 0.1f, 0.08f, 0.31f));
        return new(body, head, new Vector3(0, 0.3f, -0.4f));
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
