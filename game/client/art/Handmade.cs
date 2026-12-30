using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Things too simple, or too exact, to be generated: built from a few shapes and covered with the painted pictures.</summary>
public static class Handmade
{
    /// <summary>One of these, or null if it isn't made here.</summary>
    public static Mesh? Find(string id) => id switch
    {
        "pick-stone" => Pick(), "staff" => Staff(), "grapple" => Grapple(), "wheel" => Wheel(), "log" => Log(), "stone" => Stone(), "branch" => Branch(), "arrow" => Arrow(), "keg" => Keg(), "rocket_red" => Rocket(1f, 0.26f, 0.2f), "rocket_gold" => Rocket(1f, 0.74f, 0.2f), "rocket_green" => Rocket(0.32f, 0.85f, 0.35f), "rocket_blue" => Rocket(0.28f, 0.55f, 1f), "sack" => Sack(), "mask-reed" => Mask(), "flute" => Flute(), "snowball" => Snowball(),
        _ => null,
    };

    /// <summary>Puts shapes together. Those of one material become one surface.</summary>
    public sealed class Kit
    {
        private readonly Dictionary<Material, SurfaceTool> _tools = [];

        public Kit Add(Mesh part, Material material, Vector3 at = default, Vector3 degrees = default, Vector3? scale = null) =>
            Add(part, material, new Transform3D(Basis.FromEuler(degrees * Mathf.Pi / 180f) * Basis.FromScale(scale ?? Vector3.One), at));

        public Kit Add(Mesh part, Material material, Transform3D where)
        {
            if (!_tools.TryGetValue(material, out var tool))
            {
                _tools[material] = tool = new SurfaceTool();
                tool.Begin(Mesh.PrimitiveType.Triangles);
            }
            for (int s = 0; s < part.GetSurfaceCount(); s++)
                tool.AppendFrom(part, s, where);
            return this;
        }

        /// <param name="mesh">Where to put it, if that is there already.</param>
        public ArrayMesh Done(ArrayMesh? mesh = null)
        {
            mesh ??= new ArrayMesh();
            foreach (var (material, tool) in _tools)
            {
                tool.Commit(mesh);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            }
            return mesh;
        }
    }

    public static CylinderMesh Rod(float radius, float length, float top = -1f, int sides = 6) => new() { TopRadius = top < 0f ? radius : top, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 };
    public static BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(x, y, z) };
    public static SphereMesh Ball(float radius, float height = -1f, int sides = 8) => new() { Radius = radius, Height = height < 0f ? radius * 2f : height, RadialSegments = sides, Rings = Math.Max(2, sides / 2 - 1) };

    private static Material Wood => Arts.Stuff("bark-palm", new Color(0.95f, 0.8f, 0.66f), 0.5f);
    private static Material Flint => Arts.Stuff("rock-grey", new Color(1.25f, 1.25f, 1.35f), 0.5f);
    private static Material Cord => Arts.Stuff("canvas", new Color(0.8f, 0.62f, 0.4f), 0.4f);
    private static Material Iron => Arts.Stuff("iron", new Color(1.3f, 1.3f, 1.4f), 0.6f);

    /// <summary>As it lies around, made for a plain face and standing on its origin.</summary>
    private static ArrayMesh Mask()
    {
        var worn = People.Hats.MaskFor(People.Likeness.Of(Shared.World.Guise.Plain(Shared.World.Figure.Man)));
        var box = worn.GetAabb();
        var away = new Vector3(box.GetCenter().X, box.Position.Y, box.GetCenter().Z);
        var mesh = new ArrayMesh();
        for (int s = 0; s < worn.GetSurfaceCount(); s++)
        {
            var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            tool.AppendFrom(worn, s, new Transform3D(Basis.Identity, -away));
            tool.Commit(mesh);
            mesh.SurfaceSetMaterial(s, worn.SurfaceGetMaterial(s));
        }
        return mesh;
    }

    // Tools lie along -Z, with the hand at the origin and the blade down.

    private static Mesh Pick() => new Kit()
        .Add(Rod(0.024f, 0.86f, 0.02f), Painted.Cloth(new Color("7a5d42")), new Vector3(0, 0, -0.31f), new Vector3(-90, 0, 0))
        // Two spikes that bend a little back towards the hand
        .Add(Rod(0.045f, 0.3f, 0.004f, 4), Painted.Metal(new Color("7d7f82")), new Vector3(0, -0.15f, -0.655f), new Vector3(186, 0, 0))
        .Add(Rod(0.045f, 0.24f, 0.004f, 4), Painted.Metal(new Color("7d7f82")), new Vector3(0, 0.12f, -0.66f), new Vector3(6, 0, 0))
        .Add(Box(0.075f, 0.09f, 0.1f), Painted.Cloth(new Color("b59a6c")), new Vector3(0, 0, -0.67f))
        .Done();

    private static Mesh Staff()
    {
        var chrome = Painted.Metal(new Color("b9c4cc"));
        var kit = new Kit()
            .Add(Rod(0.026f, 1.6f, 0.032f), Painted.Cloth(new Color("7a5d42")), new Vector3(0, 0, -0.1f), new Vector3(-90, 0, 0))
            .Add(Rod(0.045f, 0.12f, 0.06f, 8), chrome, new Vector3(0, 0, -0.9f), new Vector3(-90, 0, 0))
            .Add(Ball(0.095f, sides: 10), Painted.Cloth(new Color("e8e4da"), 1.2f), new Vector3(0, 0, -1.06f));
        for (int i = 0; i < 4; i++)
        {
            var around = new Basis(Vector3.Back, i * Mathf.Pi / 2f);
            kit.Add(Rod(0.02f, 0.24f, 0.004f, 4), chrome, new Transform3D(around * Basis.FromEuler(new Vector3(-Mathf.Pi / 2f + 0.16f, 0, 0)), around * new Vector3(0, 0.1f, -1.04f)));
        }
        return kit.Done();
    }

    private static Material Look(string picture, Color tint) => Arts.Stuff(picture, tint, 1f);

    private static Mesh Grapple()
    {
        var kit = new Kit()
            .Add(Rod(0.024f, 0.36f), Iron, new Vector3(0, 0, -0.12f), new Vector3(-90, 0, 0))
            .Add(new TorusMesh { InnerRadius = 0.025f, OuterRadius = 0.045f, Rings = 8, RingSegments = 4 }, Iron, new Vector3(0, 0, 0.09f), new Vector3(0, 0, 90));
        for (int i = 0; i < 3; i++)
        {
            var around = new Basis(Vector3.Back, i * Mathf.Tau / 3f);
            // Out from the end, then back, then to a point
            kit.Add(Rod(0.022f, 0.13f, sides: 5), Iron, new Transform3D(around * Basis.FromEuler(new Vector3(-0.35f, 0, 0)), around * new Vector3(0, 0.06f, -0.315f)))
                .Add(Rod(0.022f, 0.14f, 0.017f, 5), Iron, new Transform3D(around * Basis.FromEuler(new Vector3(1.05f, 0, 0)), around * new Vector3(0, 0.148f, -0.28f)))
                .Add(Rod(0.017f, 0.12f, 0.002f, 5), Iron, new Transform3D(around * Basis.FromEuler(new Vector3(0.45f, 0, 0)), around * new Vector3(0, 0.23f, -0.19f)));
        }
        return kit.Done();
    }

    /// <summary>A wheel with spokes one meter across, that turns around X.</summary>
    private static Mesh Wheel()
    {
        var wood = Arts.Stuff("beam", new Color(1.5f, 1.3f, 1.1f), 0.8f);
        var kit = new Kit().Add(Rod(0.09f, 0.2f, sides: 8), wood, degrees: new Vector3(0, 0, 90));
        const int parts = 12;
        for (int i = 0; i < parts; i++)
        {
            var turn = new Basis(Vector3.Right, i * Mathf.Tau / parts);
            kit.Add(Box(0.09f, 0.07f, 0.25f), wood, new Transform3D(turn, turn * new Vector3(0, 0.445f, 0)))
                .Add(Box(0.1f, 0.02f, 0.265f), Iron, new Transform3D(turn, turn * new Vector3(0, 0.49f, 0)));
            if (i % 2 == 0)
                kit.Add(Box(0.045f, 0.4f, 0.05f), wood, new Transform3D(turn, turn * new Vector3(0, 0.23f, 0)));
        }
        return kit.Done();
    }

    /// <summary>A trunk without branches one meter long and one across, that stands upright, with rings at its ends.</summary>
    private static Mesh Log()
    {
        const int sides = 10;
        var bark = new SurfaceTool();
        var ends = new SurfaceTool();
        bark.Begin(Mesh.PrimitiveType.Triangles);
        ends.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < sides; i++)
        {
            Vector3 On(int k, float y) => new(Mathf.Cos(k * Mathf.Tau / sides) * 0.5f, y, Mathf.Sin(k * Mathf.Tau / sides) * 0.5f);
            foreach (var (k, y) in new[] { (i, -0.5f), (i + 1, -0.5f), (i + 1, 0.5f), (i, -0.5f), (i + 1, 0.5f), (i, 0.5f) })
            {
                bark.SetNormal(On(k, 0) * 2f);
                bark.SetUV(new Vector2(k * 2f / sides, 0.5f - y));
                bark.AddVertex(On(k, y));
            }
            foreach (float y in new[] { -0.5f, 0.5f })
                foreach (var at in y > 0f ? new[] { new Vector3(0, y, 0), On(i, y), On(i + 1, y) } : [new Vector3(0, y, 0), On(i + 1, y), On(i, y)])
                {
                    ends.SetNormal(new Vector3(0, y * 2f, 0));
                    ends.SetUV(new Vector2(at.X * 0.94f + 0.5f, at.Z * 0.94f + 0.5f));
                    ends.AddVertex(at);
                }
        }
        var mesh = new ArrayMesh();
        bark.Commit(mesh);
        mesh.SurfaceSetMaterial(0, Arts.Painted("bark-oak"));
        ends.Commit(mesh);
        mesh.SurfaceSetMaterial(1, Arts.Painted("log-end"));
        return mesh;
    }

    private static Mesh Stone() => new Kit().Add(Ball(0.16f, 0.22f, 7), Arts.Stuff("rock-grey", new Color(1.2f, 1.2f, 1.25f), 1f), new Vector3(0, 0.07f, 0)).Done();

    private static Mesh Branch()
    {
        var lying = Basis.FromEuler(new Vector3(0, 0, 1.5f));
        var bark = Arts.Stuff("bark-oak", new Color(1.6f, 1.35f, 1.1f), 0.6f);
        return new Kit().Add(Rod(0.045f, 1.1f, 0.025f), bark, new Transform3D(lying, new Vector3(0, 0.05f, 0)))
            .Add(Rod(0.03f, 0.5f, 0.012f), bark, new Transform3D(new Basis(Vector3.Up, 0.8f) * lying, new Vector3(-0.2f, 0.07f, 0.17f)))
            .Add(Rod(0.025f, 0.35f, 0.01f), bark, new Transform3D(new Basis(Vector3.Up, -0.7f) * lying, new Vector3(-0.32f, 0.08f, -0.1f))).Done();
    }

    /// <summary>An arrow that flies along -Z, with its middle at the origin.</summary>
    private static Mesh Arrow() => new Kit()
        .Add(Rod(0.012f, 0.76f, sides: 4), Wood, degrees: new Vector3(-90, 0, 0))
        .Add(Rod(0.03f, 0.1f, 0f, 4), Flint, new Vector3(0, 0, -0.42f), new Vector3(-90, 0, 0))
        .Add(Box(0.004f, 0.09f, 0.16f), Arts.Stuff("canvas", new Color(0.9f, 0.3f, 0.22f)), new Vector3(0, 0, 0.29f))
        .Add(Box(0.09f, 0.004f, 0.16f), Arts.Stuff("canvas", new Color(0.9f, 0.3f, 0.22f)), new Vector3(0, 0, 0.29f))
        .Done();

    /// <summary>From art/props/flute.py.</summary>
    private static Mesh Flute()
    {
        var mesh = (ArrayMesh)GD.Load<ArrayMesh>("res://assets/models/flute.res").Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            mesh.SurfaceSetMaterial(s, mesh.SurfaceGetName(s) switch
            {
                "Reed" => Arts.Stuff("canvas", new Color(1.12f, 0.88f, 0.42f), 0.3f), "Cord" => Arts.Stuff("canvas", new Color(0.72f, 0.2f, 0.14f), 0.2f), _ => Arts.Stuff("canvas", new Color(0.1f, 0.07f, 0.05f), 0.2f),
            });
        return mesh;
    }

    /// <summary>A paper tube with a pointed cap on a long stick. Its tip is at -Z, and the hand holds it further down the stick.</summary>
    private static Mesh Rocket(float r, float g, float b)
    {
        var paper = Arts.Stuff("canvas", new Color(r, g, b), 0.5f);
        var light = Arts.Stuff("canvas", new Color(1.15f, 1.08f, 0.92f), 0.5f);
        var up = new Vector3(-90, 0, 0);
        return new Kit().Add(Rod(0.007f, 0.78f, sides: 5), Wood, new Vector3(0, -0.032f, -0.02f), up).Add(Rod(0.035f, 0.22f, sides: 10), paper, new Vector3(0, 0, -0.3f), up)
            .Add(Rod(0.0365f, 0.025f, sides: 10), light, new Vector3(0, 0, -0.25f), up).Add(Rod(0.0365f, 0.025f, sides: 10), light, new Vector3(0, 0, -0.35f), up)
            .Add(Rod(0.046f, 0.1f, 0f, 10), light, new Vector3(0, 0, -0.46f), up).Add(Rod(0.004f, 0.06f, sides: 4), Cord, new Vector3(0.012f, 0, -0.17f), up).Done();
    }

    /// <summary>Pressed together by hand, so not quite round.</summary>
    private static Mesh Snowball()
    {
        var snow = Arts.Stuff("ground-snow", new Color(1.12f, 1.15f, 1.22f), 0.35f);
        return new Kit().Add(Ball(0.078f, 0.15f, 14), snow).Add(Ball(0.06f, 0.1f, 9), snow, new Vector3(0.024f, 0.012f, 0.012f), new Vector3(20, 40, 10)).Add(Ball(0.058f, 0.1f, 9), snow, new Vector3(-0.02f, -0.014f, 0.02f), new Vector3(70, 10, 35))
            .Add(Ball(0.057f, 0.105f, 9), snow, new Vector3(-0.004f, 0.016f, -0.026f), new Vector3(110, 60, 0)).Done();
    }

    /// <summary>A bag of several things, tied at the top.</summary>
    private static Mesh Sack()
    {
        var linen = Arts.Stuff("canvas", new Color(0.78f, 0.62f, 0.44f), 0.6f);
        return new Kit().Add(Ball(0.24f, 0.4f, 9), linen, new Vector3(0, 0.18f, 0)).Add(Rod(0.12f, 0.12f, 0.05f, 8), linen, new Vector3(0, 0.39f, 0)).Add(Rod(0.06f, 0.09f, 0.11f, 8), linen, new Vector3(0, 0.48f, 0))
            .Add(Rod(0.062f, 0.03f, sides: 8), Cord, new Vector3(0, 0.44f, 0)).Done();
    }

    /// <summary>A keg of powder that stands on the ground.</summary>
    private static Mesh Keg()
    {
        var kit = new Kit().Add(Rod(0.17f, 0.24f, 0.2f, 10), Arts.Stuff("planks", new Color(0.8f, 0.45f, 0.35f), 0.7f), new Vector3(0, 0.12f, 0)).Add(Rod(0.2f, 0.24f, 0.17f, 10), Arts.Stuff("planks", new Color(0.8f, 0.45f, 0.35f), 0.7f), new Vector3(0, 0.36f, 0));
        foreach (float y in new[] { 0.07f, 0.24f, 0.41f })
            kit.Add(Rod(y == 0.24f ? 0.208f : 0.188f, 0.04f, sides: 10), Iron, new Vector3(0, y, 0));
        return kit.Done();
    }
}
