using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;
using static Cloudwall.Game.Client.Art.Handmade;

namespace Cloudwall.Game.Client.Art;

/// <summary>Which part of a fitting is wanted, as some of it moves by itself.</summary>
public enum Pose
{
    /// <summary>All of it, as it is put on a ship. Sails are set.</summary>
    Whole,
    /// <summary>Without its wheel or barrel. Sails are rolled up.</summary>
    Still,
    /// <summary>Only the wheel around its own middle, or the barrel around what it turns on.</summary>
    Moving,
    /// <summary>As it lies on the ground or is held.</summary>
    Loose,
}

/// <summary>Figureheads, engines, cannons, wheels and sails that are only found, grown from what makes each one different. They have the same axes as the plain pieces: ahead is -Z.</summary>
public static class Fittings
{
    private static readonly Dictionary<(Find, Pose), Mesh> Known = [];
    private const int Most = 200;
    /// <summary>On a ship it can be seen from afar. It hangs lower for that, so that the head is still below the spar.</summary>
    private const float LargeFigure = 1.35f, FigureHangs = -0.36f;
    /// <summary>What lies there is smaller, or two people could not lift it.</summary>
    private const float LooseFigure = 0.8f / LargeFigure, LooseEngine = 0.5f, LooseCannon = 0.62f;

    public static Mesh Of(in Find find, Pose pose)
    {
        if (Known.TryGetValue((find, pose), out var known))
            return known;
        if (Known.Count >= Most)
            Known.Clear();
        var kit = new Kit();
        if (pose == Pose.Loose)
        {
            float size = find.Family switch { FindSort.Figurehead => LooseFigure, FindSort.ShipEngine => LooseEngine, FindSort.ShipCannon => LooseCannon, _ => 1f };
            if (find.Family == FindSort.Sail)
                Rolled(new Maker(kit, find), 1.3f, 0.12f, Vector3.Zero);
            else
            {
                var whole = Of(find, find.Family == FindSort.Helm ? Pose.Moving : Pose.Whole);
                for (int i = 0; i < whole.GetSurfaceCount(); i++)
                    kit.Add(Only(whole, i), whole.SurfaceGetMaterial(i), new Transform3D(Basis.FromScale(Vector3.One * size), Vector3.Zero));
            }
        }
        else if (find.Family == FindSort.Figurehead)
        {
            var small = new Kit();
            Build(new Maker(small, find), pose);
            var whole = small.Done();
            for (int i = 0; i < whole.GetSurfaceCount(); i++)
                kit.Add(Only(whole, i), whole.SurfaceGetMaterial(i), new Transform3D(Basis.FromScale(Vector3.One * LargeFigure), new Vector3(0f, FigureHangs, 0f)));
        }
        else
            Build(new Maker(kit, find), pose);
        return Known[(find, pose)] = Fine(kit.Done());
    }

    /// <summary>With simpler shapes for when it is seen from further away, as a fleet has many of them.</summary>
    private static ArrayMesh Fine(ArrayMesh mesh)
    {
        var all = new ImporterMesh();
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            all.AddSurface(Mesh.PrimitiveType.Triangles, mesh.SurfaceGetArrays(i), material: mesh.SurfaceGetMaterial(i));
        all.GenerateLods(60f, 25f, []);
        return all.GetMesh();
    }

    private static ArrayMesh Only(Mesh of, int surface)
    {
        var one = new ArrayMesh();
        one.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, of.SurfaceGetArrays(surface));
        return one;
    }

    private static void Build(Maker m, Pose pose)
    {
        switch (m.F.Family)
        {
            case FindSort.Figurehead: Figure(m); break;
            case FindSort.ShipEngine: Engine(m); break;
            case FindSort.ShipCannon:
                if (pose != Pose.Moving)
                    Carriage(m);
                if (pose != Pose.Still)
                    Barrel(m, pose == Pose.Moving ? Vector3.Zero : ShipCannon.Pivot(PieceShape.Cannon).ToGodot());
                break;
            case FindSort.Helm:
                if (pose != Pose.Moving)
                    Stand(m);
                if (pose != Pose.Still)
                    Wheel(m, pose == Pose.Moving ? Vector3.Zero : BuildingField.Hub);
                break;
            case FindSort.Sail: Sail(m, pose == Pose.Still); break;
        }
    }

    // --- Shapes ---------------------------------------------------------------------------------

    /// <summary>What one find is made of, and the shapes that all of them are put together from.</summary>
    private sealed class Maker(Kit kit, Find find)
    {
        public const float Large = 2.8f;
        public readonly Find F = find;
        public readonly Material Body = Blades.Body(find, Large), Trim = Blades.Metal(find.TrimColor, 0f, large: Large), Cloth = Dyed("canvas", find.WrapColor, 1.1f, 1.2f),
            Wood = Woods(find), Eye = Blades.Metal(Bright(find), 1f);
        /// <summary>What a figure is: cast or cut out of what the rest is made of, carved from wood, or painted.</summary>
        public readonly Material Skin = find.Grip switch
        {
            0 => Blades.Metal(find.Of.Color, 0f, Finish.Enamel, Large), 1 => Woods(find), 2 => Blades.Metal(find.WrapColor, 0f, Finish.Varnish, Large), _ => Blades.Body(find, Large),
        };
        /// <summary>Its horns, antlers or beak: real ones, or of metal.</summary>
        public readonly Material Horns = find.Guard % 2 == 0 ? Blades.Metal(0xCDB48A, 0f, Finish.Bone, Large) : Blades.Metal(find.TrimColor, 0f, large: Large);
        public readonly Material Fins = Blades.Metal(find.WrapColor, 0f, Finish.Leather, Large), Iris = Blades.Metal(Bright(find), 0.3f, Finish.Enamel, Large), Flesh = Blades.Metal(Bright(find), 0.35f, Finish.Leather, Large), Hemp = Blades.Metal(0xB08D5B, 0f, Finish.Cloth, Large), Iron = Blades.Metal(0x3A3C44, 0f, Finish.Cast, Large);
        /// <summary>What holds something up: often wood, and else the same as the rest.</summary>
        public readonly Material Frame = find.Guard % 2 == 0 ? Woods(find) : Blades.Body(find, Large);
        public readonly float Long = find.Length / 255f, Wide = find.Width / 255f, Bend = find.Bend / 255f;
        public bool Wonder => F.Grade == FindGrade.Wonder;

        /// <summary>Raw oak, dark timber, red wood with varnish, pale ash, and ebony.</summary>
        private static Material Woods(in Find f) => ((f.Pommel + f.Wrap) % 5) switch
        {
            0 => Arts.Stuff("beam", new Color(1.35f, 1.15f, 1f), 1f), 1 => Arts.Stuff("planks", new Color(0.62f, 0.5f, 0.42f), 1.2f), 2 => Arts.Stuff("planks", new Color(0.72f, 0.3f, 0.2f), 1.2f, finish: Finish.Varnish),
            3 => Arts.Stuff("planks", new Color(1.2f, 1.12f, 0.98f), 1.2f, finish: Finish.Varnish), _ => Arts.Stuff("beam", new Color(0.5f, 0.42f, 0.42f), 1f, finish: Finish.Varnish),
        };
        private static uint Bright(in Find f) => f.Of.Strange ? f.Of.Color : f.WrapColor is 0x3B3F4C ? 0xFFD060 : f.WrapColor;
        private static Material Dyed(string picture, uint rgb, float bright, float meters) => Blades.ColorOf(rgb) is var c ? Arts.Stuff(picture, new Color(c.R * bright, c.G * bright, c.B * bright), meters) : null!;

        public void Add(Mesh part, Material of, Vector3 at = default, Vector3 degrees = default, Vector3? scale = null) => kit.Add(part, of, at, degrees, scale);
        public void Add(Mesh part, Material of, Transform3D where) => kit.Add(part, of, where);

        public void Tube(Material of, Func<float, float> thick, int sides, params Vector3[] through) => kit.Add(Pipe(Spline(through), thick, sides), of, Transform3D.Identity);
        public void Ring(Material of, float radius, float thick, Vector3 at, Vector3 degrees = default) =>
            kit.Add(new TorusMesh { InnerRadius = radius - thick, OuterRadius = radius + thick, Rings = 18, RingSegments = 5 }, of, at, degrees);
    }

    /// <summary>A line that bends smoothly through some points.</summary>
    private static Vector3[] Spline(Vector3[] keys, int steps = 5)
    {
        if (keys.Length < 3)
            return keys;
        var all = new List<Vector3>();
        for (int i = 0; i < keys.Length - 1; i++)
            for (int s = 0; s < steps; s++)
                all.Add(keys[i].CubicInterpolate(keys[i + 1], keys[Math.Max(i - 1, 0)], keys[Math.Min(i + 2, keys.Length - 1)], (float)s / steps));
        all.Add(keys[^1]);
        return [.. all];
    }

    /// <summary>Something round along a line, as thick as wanted at each part of it.</summary>
    private static ArrayMesh Pipe(Vector3[] line, Func<float, float> thick, int sides)
    {
        var rings = new Vector3[line.Length][];
        var side = Vector3.Zero;
        for (int i = 0; i < line.Length; i++)
        {
            var way = (line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)]).Normalized();
            if (i == 0)
                side = way.Cross(Mathf.Abs(way.X) < 0.9f ? Vector3.Right : Vector3.Up).Normalized();
            side = (side - way * side.Dot(way)).Normalized();
            var up = way.Cross(side);
            float q = Mathf.Max(0.002f, thick(i / (float)(line.Length - 1)));
            rings[i] = [.. Enumerable.Range(0, sides).Select(k => line[i] + (side * Mathf.Cos(k * Mathf.Tau / sides) + up * Mathf.Sin(k * Mathf.Tau / sides)) * q)];
        }
        return Skinned(rings, closed: true);
    }

    /// <summary>Something turned on a lathe, around Y.</summary>
    internal static ArrayMesh Turned(int sides, params (float Radius, float High)[] outline) =>
        Skinned([.. outline.Select(p => Enumerable.Range(0, sides).Select(k => new Vector3(Mathf.Cos(-k * Mathf.Tau / sides) * Mathf.Max(0.002f, p.Radius), p.High, Mathf.Sin(-k * Mathf.Tau / sides) * Mathf.Max(0.002f, p.Radius))).ToArray())], closed: true);

    /// <summary>A skin over rows of points.</summary>
    /// <param name="closed">Whether each row is a ring, which is seen only from outside. Anything else is seen from both sides.</param>
    private static ArrayMesh Skinned(Vector3[][] rows, bool closed)
    {
        int many = rows[0].Length, across = closed ? many : many - 1;
        var normals = rows.Select(r => new Vector3[r.Length]).ToArray();
        for (int i = 0; i < rows.Length - 1; i++)
            for (int k = 0; k < across; k++)
            {
                int n = (k + 1) % many;
                var flat = (rows[i + 1][n] - rows[i][k]).Cross(rows[i + 1][k] - rows[i][n]);
                foreach (var (r, c) in new[] { (i, k), (i, n), (i + 1, k), (i + 1, n) })
                    normals[r][c] += flat;
            }
        // Which way is out
        float outward = 0f;
        if (closed)
            for (int i = 0; i < rows.Length; i++)
            {
                var middle = rows[i].Aggregate(Vector3.Zero, (a, b) => a + b) / many;
                for (int k = 0; k < many; k++)
                    outward += normals[i][k].Dot(rows[i][k] - middle);
            }
        float sign = outward < 0f ? -1f : 1f;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, float side)
        {
            // Godot shows the side from which the corners go around clockwise.
            if ((c - a).Cross(b - a).Dot((na + nb + nc) * side) < 0f)
                (b, c, nb, nc) = (c, b, nc, nb);
            foreach (var (p, n) in new[] { (a, na), (b, nb), (c, nc) })
            {
                tool.SetNormal(n.LengthSquared() > 1e-14f ? n.Normalized() * side : Vector3.Up);
                tool.SetUV(Vector2.Zero);
                tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
                tool.AddVertex(p + (closed ? Vector3.Zero : n.Normalized() * side * 0.004f));
            }
        }
        foreach (float side in closed ? new[] { sign } : [1f, -1f])
            for (int i = 0; i < rows.Length - 1; i++)
                for (int k = 0; k < across; k++)
                {
                    int n = (k + 1) % many;
                    Face(rows[i][k], rows[i + 1][k], rows[i + 1][n], normals[i][k], normals[i + 1][k], normals[i + 1][n], side);
                    Face(rows[i][k], rows[i + 1][n], rows[i][n], normals[i][k], normals[i + 1][n], normals[i][n], side);
                }
        tool.Index();
        return tool.Commit();
    }

    // --- Figureheads ----------------------------------------------------------------------------

    /// <summary>Where the head of each creature is, for what floats around it.</summary>
    private static (string Name, Vector3 Head) Sculpted(BladeForm form) => form switch
    {
        BladeForm.Serpent => ("Serpent", new(0, 1.26f, -0.5f)), BladeForm.Stag => ("Stag", new(0, 1.3f, -0.42f)), BladeForm.Raptor => ("Raptor", new(0, 1.22f, -0.52f)),
        BladeForm.Ram => ("Ram", new(0, 1.12f, -0.42f)), BladeForm.Shark => ("Shark", new(0, 0.85f, -0.3f)), _ => ("Kraken", new(0, 1.3f, -0.22f)),
    };

    private static readonly Lazy<Dictionary<string, Godot.Collections.Array>> Sculptures = new(() =>
    {
        var all = GD.Load<ArrayMesh>("res://assets/models/figures.res");
        return Enumerable.Range(0, all.GetSurfaceCount()).ToDictionary(all.SurfaceGetName, all.SurfaceGetArrays);
    });

    /// <summary>Puts in what was sculpted. See art/figures.</summary>
    /// <param name="made">What a part of it is made of, or null for what such a part usually is.</param>
    /// <param name="grown">Where each point of it goes, as no two are quite the same.</param>
    private static void Sculpture(Maker m, string name, Func<string, Material?> made, Func<Vector3, Vector3> grown)
    {
        foreach (var (part, arrays) in Sculptures.Value)
        {
            if (part.Split('-') is not [var of, var what] || of != name || what.StartsWith("Crest") && what != $"Crest{m.F.Ornament}")
                continue;
            var stuff = made(what) ?? what switch
            {
                "Body" => m.Body, "Frame" => m.Frame, "Base" => m.Wood, "Horn" => m.Horns, "Dark" => m.Iron, "Tooth" => Blades.Metal(0xF1E7CF, 0f, Finish.Bone, Maker.Large), "Tongue" => Blades.Metal(0xB0252C, 0f, Finish.Enamel, Maker.Large),
                "Eye" => m.Wonder ? m.Eye : m.Iris, "Pupil" => Blades.Metal(0x08080A, 0f, Finish.Enamel, Maker.Large), "Crest1" or "Cloth" => m.Fins, "Rope" => m.Hemp, _ => m.Trim,
            };
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            for (int i = 0; i < points.Length; i++)
            {
                var (p, n) = (points[i], normals[i]);
                var a = n.Cross(Mathf.Abs(n.X) < 0.8f ? Vector3.Right : Vector3.Up).Normalized();
                var b = n.Cross(a);
                points[i] = grown(p);
                normals[i] = (grown(p + a * 0.002f) - points[i]).Cross(grown(p + b * 0.002f) - points[i]).Normalized();
            }
            var changed = (Godot.Collections.Array)arrays.Duplicate();
            changed[(int)Mesh.ArrayType.Vertex] = points;
            changed[(int)Mesh.ArrayType.Normal] = normals;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, changed);
            m.Add(mesh, Arts.Carved(stuff, name.ToLowerInvariant()), Transform3D.Identity);
        }
    }

    /// <summary>It grows out of the tip of the bow, at the origin, up to 1.4 m ahead. Every one is stretched and bent a little differently from the sculpture. See art/figures.</summary>
    private static void Figure(Maker m)
    {
        var (name, head) = Sculpted(m.F.Form);
        var foot = new Vector3(0, 0.4f, -0.05f);
        var size = new Vector3(0.9f + 0.24f * m.Wide, 0.93f + 0.17f * m.Long, 0.95f + 0.1f * m.Long);
        float nod = (m.Bend - 0.5f) * 0.34f;
        Vector3 Grown(Vector3 p)
        {
            // The further out, the more it looks up or down.
            float t = Mathf.SmoothStep(0.15f, 1.1f, p.DistanceTo(foot));
            return foot + new Basis(Vector3.Right, nod * t) * (p - foot) * size;
        }
        Sculpture(m, name, what => what switch { "Skin" => m.Skin, "Base" => m.Wood, _ => null }, Grown);
        // Wonders have a halo that nobody can explain.
        if (m.Wonder)
        {
            var at = Grown(head);
            var leans = new Basis(Vector3.Right, -0.2f + nod);
            foreach (var (r, thick) in new[] { (0.5f, 0.018f), (0.45f, 0.008f) })
                m.Add(new TorusMesh { InnerRadius = r - thick, OuterRadius = r + thick, Rings = 40, RingSegments = 6 }, m.Eye, new Transform3D(leans * new Basis(Vector3.Right, Mathf.Pi / 2f), at));
            for (int i = 0; i < 16; i++)
                m.Add(Rod(0.022f, i % 2 == 0 ? 0.24f : 0.12f, 0.001f, 4), m.Body, new Transform3D(leans * new Basis(Vector3.Back, i * Mathf.Tau / 16f), at) * new Transform3D(Basis.Identity, new Vector3(0, i % 2 == 0 ? 0.65f : 0.59f, 0)));
        }
    }

    // --- Engines --------------------------------------------------------------------------------

    /// <summary>The chimney always ends where the smoke begins, 2.4 m up.</summary>
    private static void Engine(Maker m)
    {
        float sway = 0.3f * (m.Bend - 0.5f), wide = 0.94f + 0.12f * m.Wide, tall = 0.95f + 0.1f * m.Long;
        Vector3 Grown(Vector3 p)
        {
            // Its base and the end of its chimney stay where they are.
            float up = Mathf.SmoothStep(0.2f, 0.5f, p.Y), free = Mathf.Clamp((p.Y - 1.3f) / 1.1f, 0f, 1f);
            float y = p.Y < 1.3f ? p.Y * Mathf.Lerp(1f, tall, up) : Mathf.Lerp(1.3f * tall, 2.4f, free) + Mathf.Max(0f, p.Y - 2.4f);
            return new Vector3(p.X * Mathf.Lerp(1f, wide, up * (1f - free)) + sway * Mathf.Sin(free * Mathf.Pi * 2f) * 0.5f, y, p.Z);
        }
        Sculpture(m, m.F.Form switch { BladeForm.Drum => "Drum", BladeForm.Bellows => "Bellows", _ => "Heart" }, what => what switch
        {
            "Eye" => m.Eye, "Heart" => m.Flesh, "Vein" => m.Iris, _ => null,
        }, Grown);
        if (m.Wonder)
            m.Tube(m.Eye, _ => 0.022f, 6, [.. Enumerable.Range(0, 14).Select(i => new Vector3(Mathf.Cos(i * 0.95f) * 0.25f, 1.35f + i * 0.075f, -0.36f + Mathf.Sin(i * 0.95f) * 0.25f))]);
    }

    // --- Cannons --------------------------------------------------------------------------------

    private static void Carriage(Maker m)
    {
        float z = ShipCannon.Pivot(PieceShape.Cannon).Z, bow = 0.05f * (m.Bend - 0.5f);
        Sculpture(m, "Carriage", _ => null, p => new Vector3(p.X + bow * Mathf.Sin(Mathf.Clamp((p.Y - 0.3f) / 1.3f, 0f, 1f) * Mathf.Pi), p.Y, p.Z + z));
    }

    /// <summary>It points to -Z.</summary>
    private static void Barrel(Maker m, Vector3 on)
    {
        float thick = 0.9f + 0.14f * m.Wide;
        Sculpture(m, m.F.Form switch { BladeForm.Stout => "Stout", BladeForm.LongGun => "LongGun", _ => "Dragon" }, what => what is "Crest3" ? m.Eye : null, p =>
        {
            // What it turns on stays as long as the stand is wide.
            float t = Mathf.SmoothStep(0.3f, 0.2f, Mathf.Abs(p.X));
            return on + new Vector3(p.X * Mathf.Lerp(1f, thick, t), p.Y * Mathf.Lerp(1f, thick, t), p.Z);
        });
        float q = m.F.Form == BladeForm.Stout ? 0.29f : 0.2f;
        if (m.Wonder)
            m.Tube(m.Eye, _ => 0.02f, 6, [.. Enumerable.Range(0, 18).Select(i => on + new Vector3(Mathf.Cos(i * 0.9f) * q * 1.12f, Mathf.Sin(i * 0.9f) * q * 1.12f, 0.25f - i * 0.055f))]);
    }

    /// <summary>What anyone can build: the same shapes, of iron, brass and oak.</summary>
    public static Mesh Plain(PieceShape shape, Pose pose)
    {
        if (Plains.TryGetValue((shape, pose), out var known))
            return known;
        var kit = new Kit();
        var m = new Maker(kit, default);
        Material iron = Blades.Metal(0x53565F, 0f, Finish.Cast, Maker.Large), brass = Blades.Metal(0xC79A45, 0f, Finish.Polished, Maker.Large), oak = Arts.Stuff("beam", new Color(1.2f, 1.02f, 0.88f), 1f);
        Material? Made(string what) => what switch
        {
            "Body" => iron, "Trim" => shape == PieceShape.Engine ? brass : iron, "Frame" or "Base" => oak, "Eye" => Blades.Metal(0xFF7A22, 1.2f, Finish.Ember, Maker.Large), "Dark" => m.Iron, _ => null,
        };
        var at = ShipCannon.Pivot(PieceShape.Cannon).ToGodot();
        if (shape == PieceShape.Engine)
            Sculpture(m, "Drum", Made, p => p);
        else
        {
            if (pose != Pose.Moving)
                Sculpture(m, "Carriage", Made, p => p + at with { Y = 0f });
            if (pose != Pose.Still)
                Sculpture(m, "LongGun", Made, p => pose == Pose.Moving ? p : p + at);
        }
        return Plains[(shape, pose)] = Fine(kit.Done());
    }

    private static readonly Dictionary<(PieceShape, Pose), Mesh> Plains = [];

    // --- Wheels ---------------------------------------------------------------------------------

    private static void Stand(Maker m)
    {
        float z = PieceForm.Middle(PieceShape.Helm).Z, wide = 0.9f + 0.25f * m.Wide;
        Sculpture(m, "Stand", _ => null, p => Mathf.Lerp(1f, wide, Mathf.Sin(Mathf.Clamp(p.Y / 0.9f, 0f, 1f) * Mathf.Pi)) is var q ? new Vector3(p.X * q, p.Y, p.Z * q + z) : default);
    }

    /// <summary>What a turner makes of a stick: beads, hollows and a belly in the middle. How far along, and how thick.</summary>
    private static readonly (float Far, float Thick)[] Baluster =
    [
        (0f, 0.017f), (0.12f, 0.017f), (0.14f, 0.025f), (0.17f, 0.028f), (0.2f, 0.025f), (0.215f, 0.018f), (0.24f, 0.018f), (0.26f, 0.023f), (0.34f, 0.031f), (0.45f, 0.033f), (0.58f, 0.027f), (0.68f, 0.018f), (0.7f, 0.018f), (0.715f, 0.026f),
        (0.745f, 0.028f), (0.775f, 0.026f), (0.79f, 0.018f), (0.86f, 0.021f), (1f, 0.022f),
    ];
    /// <summary>What is held.</summary>
    private static readonly (float Far, float Thick)[] Handle =
        [(0f, 0.03f), (0.012f, 0.032f), (0.018f, 0.02f), (0.03f, 0.018f), (0.04f, 0.022f), (0.07f, 0.03f), (0.095f, 0.032f), (0.12f, 0.026f), (0.133f, 0.017f), (0.14f, 0.018f), (0.147f, 0.015f), (0.152f, 0.003f)];

    /// <summary>A meter across, and turns around Z.</summary>
    private static void Wheel(Maker m, Vector3 on)
    {
        bool sun = m.F.Form == BladeForm.SunWheel;
        float rim = 0.37f + 0.05f * m.Wide, thick = 0.026f + 0.014f * m.Long;
        int many = 6 + m.F.Guard;
        Vector3 At(float turn, float far, float z = 0f) => on + new Vector3(Mathf.Cos(turn) * far, Mathf.Sin(turn) * far, z);
        var laid = new Vector3(90, 0, 0);
        // A rim of bent wood with a groove on each side, between plates of metal
        void Hoop(Material of, float inner, float outer, float deep, float round) => m.Add(Turned(56,
            (inner, -deep + round), (inner, deep - round), (inner + round, deep), (outer - round, deep), (outer, deep - round), (outer, -deep + round), (outer - round, -deep), (inner + round, -deep), (inner, -deep + round)), of, on, laid);
        Hoop(sun ? m.Trim : m.Frame, rim - thick, rim + thick, 0.03f, 0.008f);
        Hoop(m.Trim, rim - thick * 0.45f, rim + thick * 0.45f, 0.034f, 0.003f);
        Hoop(m.Body, rim - thick - 0.012f, rim - thick + 0.004f, 0.022f, 0.004f);
        void Turning(Material of, (float Far, float Thick)[] shape, float a, float from, float to) =>
            m.Add(Turned(10, [.. shape.Select(p => (p.Thick, from + (to - from) * p.Far))]), of, new Transform3D(new Basis(Vector3.Back, a - Mathf.Pi / 2f), on));
        for (int i = 0; i < many; i++)
        {
            float a = i * Mathf.Tau / many;
            switch (m.F.Form)
            {
                case BladeForm.Spoked:
                    Turning(m.Wood, Baluster, a, 0.06f, rim - thick * 0.6f);
                    Turning(m.Frame, Handle, a, rim + thick * 0.8f, rim + thick * 0.8f + 1f);
                    break;
                case BladeForm.Horned:
                    m.Tube(m.Horns, t => Mathf.Lerp(0.036f, 0.004f, t) * (1f + 0.09f * Mathf.Sin(t * 75f)), 9, At(a, 0.07f), At(a + 0.16f, rim * 0.4f), At(a + 0.27f, rim * 0.72f), At(a + 0.3f, rim), At(a + 0.22f + 0.1f * m.Bend, rim + 0.1f), At(a + 0.08f + 0.2f * m.Bend, rim + 0.17f));
                    break;
                default:
                    // Rays that bend like flames
                    m.Tube(m.Eye, t => Mathf.Lerp(0.034f, 0.004f, t), 8, At(a, 0.14f), At(a + 0.12f, rim * 0.62f), At(a - 0.06f, rim), At(a + 0.1f, rim + 0.16f));
                    break;
            }
            // Bolts through the plates
            m.Add(Ball(0.012f, sides: 8), m.Body, At(a + Mathf.Pi / many, rim, 0.034f));
            m.Add(Ball(0.012f, sides: 8), m.Body, At(a + Mathf.Pi / many, rim, -0.034f));
        }
        float size = (sun ? 1.05f : 0.95f) + 0.3f * m.Wide;
        Sculpture(m, sun ? "Sunface" : m.F.Form == BladeForm.Horned ? "Skull" : "Rosette", what => m.Wonder && what is "Hub" ? m.Body : null, p => on + p * size);
        if (m.F.Ornament is 1 or 4)
            Hoop(m.Trim, rim * 0.6f - 0.012f, rim * 0.6f + 0.012f, 0.012f, 0.004f);
        if (m.F.Ornament is 2 or 3)
            for (int i = 0; i < many; i++)
                m.Add(Ball(0.03f, sides: 10), m.Eye, At(i * Mathf.Tau / many, rim, 0.034f), default, new Vector3(1f, 1f, 0.6f));
    }

    // --- Sails ----------------------------------------------------------------------------------

    /// <summary>Rolled up around a pole along X, and tied.</summary>
    private static void Rolled(Maker m, float length, float thick, Vector3 at)
    {
        var other = Second(m);
        for (int i = 0; i < 5; i++)
            m.Add(Rod(thick * (i % 2 == 0 ? 1f : 0.94f), length / 5f, sides: 10), i % 2 == 0 ? m.Cloth : other, at + new Vector3((i - 2) * length / 5f, 0, 0), new(0, 0, 90));
        m.Add(Rod(0.045f, length + 0.16f, sides: 7), m.Wood, at, new(0, 0, 90));
        foreach (float s in new[] { -1f, 1f })
        {
            m.Ring(m.Body, thick * 1.06f, 0.02f, at + new Vector3(length * 0.3f * s, 0, 0), new(0, 0, 90));
            m.Add(Ball(0.06f, sides: 7), m.Trim, at + new Vector3((length / 2f + 0.09f) * s, 0, 0));
        }
    }

    private static Material Second(Maker m) => Blades.ColorOf(m.F.TrimColor == m.F.WrapColor ? 0xF2EAD6 : m.F.TrimColor) is var c ? Arts.Stuff("canvas", new Color(c.R * 1.1f, c.G * 1.1f, c.B * 1.1f), 1.2f) : null!;

    /// <summary>It hangs in front of its mast, on two poles that are where the plain one has them.</summary>
    private static void Sail(Maker m, bool furled)
    {
        const float top = 2.8f, wide = PieceForm.SailWidth;
        foreach (float y in new[] { 0.3f, top })
        {
            m.Tube(m.Wood, t => 0.075f - 0.045f * Mathf.Abs(t - 0.5f) * 2f, 7, new(-wide / 2f, y, -0.3f), new(0, y, -0.3f), new(wide / 2f, y, -0.3f));
            m.Add(Box(0.42f, 0.16f, 0.42f), m.Body, new Vector3(0, y, -0.12f));
            foreach (float s in new[] { -1f, 1f })
                m.Add(Ball(0.09f, sides: 8), m.Trim, new Vector3(s * wide / 2f, y, -0.3f));
        }
        if (furled)
        {
            // Its poles are there already.
            var other = Second(m);
            for (int i = 0; i < 9; i++)
                m.Add(Rod(0.15f, (wide - 0.3f) / 9f, 0.15f, 9), i % 2 == 0 ? m.Cloth : other, new Vector3((i - 4) * (wide - 0.3f) / 9f, 2.6f, -0.36f), new(0, 0, 90));
            return;
        }
        const int across = 12, down = 8, fine = 4;
        float full = 0.5f + 0.35f * m.Wide, half = wide / 2f - 0.15f;
        // How far down the cloth goes at each place from side to side
        float Low(float u) => m.F.Form switch
        {
            BladeForm.Swallowtail => 0.34f + (1.0f + 0.4f * m.Bend) * (1f - Mathf.Abs(u)),
            BladeForm.WingSail => 0.4f + 0.75f * Mathf.Abs(u) + 0.42f * Mathf.Abs(Mathf.Sin(u * Mathf.Pi * 2f)),
            _ => 0.34f,
        };
        // It is pulled into folds where it hangs from its rings and where it is tied, and flaps a little at its edge.
        Vector3 At(float u, float v)
        {
            float hangs = Mathf.Cos(u * Mathf.Pi * 6f), low = v * v * v, side = Mathf.Abs(u);
            float folds = 0.035f * hangs * Mathf.Exp(-v * 5f) + 0.05f * low * Mathf.Sin(u * 9f + m.Bend * 6f) * (1f - side) + 0.022f * Mathf.Sin((v * 5f + side * 7f) * 1.7f + u) * side * side;
            return new(u * half, Mathf.Lerp(top - 0.03f - 0.035f * (1f - hangs) * Mathf.Exp(-v * 8f), Low(u), v), -0.36f - Mathf.Sin(v * Mathf.Pi * 0.92f) * full * (1f - 0.45f * u * u) + folds);
        }
        Vector3 On(int x, int y) => At(x / (float)across * 2f - 1f, y / (float)down);
        bool painted = m.F.Grade >= FindGrade.Relic;
        var second = Second(m);
        var tools = new[] { new SurfaceTool(), new SurfaceTool() };
        foreach (var tool in tools)
            tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (float side in new[] { -1f, 1f })
        {
            var corners = new (Vector3 At, Vector3 Way)[across * fine + 1, down * fine + 1];
            for (int x = 0; x <= across * fine; x++)
                for (int y = 0; y <= down * fine; y++)
                {
                    float u = x / (across * (float)fine) * 2f - 1f, v = y / (down * (float)fine);
                    var n = (At(u + 0.01f, v) - At(u - 0.01f, v)).Cross(At(u, v + 0.01f) - At(u, v - 0.01f)).Normalized();
                    n = n.Z * side < 0f ? -n : n;
                    corners[x, y] = (At(u, v) + n * 0.004f, n);
                }
            for (int x = 0; x < across * fine; x++)
                for (int y = 0; y < down * fine; y++)
                {
                    int i = x / fine / 2, k = y / fine / 2;
                    bool one = m.F.Ornament switch { 0 => true, 1 => i % 2 == 0, 2 => k % 2 == 0, 3 => (i + k) % 2 == 0, _ => i is not (2 or 3) && k != 1 };
                    foreach (var (dx, dy) in side < 0f ? new[] { (0, 0), (1, 1), (1, 0), (0, 0), (0, 1), (1, 1) } : [(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)])
                    {
                        var (p, n) = corners[x + dx, y + dy];
                        tools[one ? 0 : 1].SetNormal(n);
                        tools[one ? 0 : 1].SetUV(Vector2.Zero);
                        tools[one ? 0 : 1].SetTangent(new Plane(1f, 0f, 0f, 1f));
                        tools[one ? 0 : 1].AddVertex(p);
                    }
                }
        }
        foreach (var tool in tools)
            tool.Index();
        m.Add(tools[0].Commit(), m.Cloth, Transform3D.Identity);
        if (m.F.Ornament != 0)
            m.Add(tools[1].Commit(), second, Transform3D.Identity);
        // Seams between its strips, a rope sewn into its edge, and short ends to tie it up with
        for (int i = 1; i < 8; i++)
            foreach (float side in new[] { -1f, 1f })
                m.Tube(m.Cloth, _ => 0.009f, 4, [.. Enumerable.Range(0, 13).Select(k => At(i / 4f - 1f, k / 12f) + new Vector3(0, 0, 0.004f * side))]);
        m.Tube(m.Hemp, _ => 0.02f, 6, [.. Enumerable.Range(0, 49).Select(i => At(i / 24f - 1f, 1f))]);
        foreach (float side in new[] { -1f, 1f })
            m.Tube(m.Hemp, _ => 0.02f, 6, [.. Enumerable.Range(0, 17).Select(i => At(side, i / 16f))]);
        for (int i = 0; i < 8; i++)
            foreach (float side in new[] { -1f, 1f })
            {
                var p = At((i + 0.5f) / 4f - 1f, 0.16f) + new Vector3(0, 0, 0.012f * side);
                m.Tube(m.Hemp, t => 0.011f - 0.003f * t, 5, p, p + new Vector3(0.01f, -0.09f, 0.02f * side), p + new Vector3(0.02f * side, -0.19f, 0.012f * side));
            }
        // Bones, or ropes with rings
        for (int x = 0; x <= across; x += m.F.Form == BladeForm.WingSail ? 3 : 6)
        {
            // Nothing goes across what is painted.
            if (painted && x == across / 2)
                continue;
            m.Tube(m.F.Form == BladeForm.WingSail ? m.Body : m.Wood, _ => m.F.Form == BladeForm.WingSail ? 0.045f : 0.022f, 5, [.. Enumerable.Range(0, down + 1).Select(y => On(x, y) + new Vector3(0, 0, -0.02f))]);
        }
        for (int x = 1; x < across; x += 2)
            m.Ring(m.Body, 0.1f, 0.016f, new(On(x, 0).X, top, -0.3f), new(0, 0, 90));
        if (m.F.Form == BladeForm.Swallowtail)
            foreach (float s in new[] { -1f, 1f })
                m.Tube(m.Wood, _ => 0.018f, 4, On(s < 0f ? 0 : across, down), new Vector3(s * wide / 2f, 0.3f, -0.3f));
        if (painted)
            Emblem(m, At, u => top - 0.03f - Low(u), half);
    }

    private static readonly string[] Creatures = ["serpent", "stag", "raptor", "ram", "shark", "kraken"];

    /// <summary>The head of a creature, painted onto a sail so that it can be seen from both sides. On wonders it shines.</summary>
    /// <param name="at">Where the cloth is, from -1 to 1 across and from 0 to 1 down.</param>
    /// <param name="tall">How much cloth hangs down there.</param>
    private static void Emblem(Maker m, Func<float, float, Vector3> at, Func<float, float> tall, float half)
    {
        const int fine = 14;
        float free = Enumerable.Range(-4, 9).Min(i => tall(i / 4f * 0.8f / half)), wide = Mathf.Min(2.1f, free * 0.9f), middle = free / 2f;
        // The creature is the lighter of its two colors, and never gets lost on the cloth.
        var (a, b) = (Blades.ColorOf(m.F.TrimColor), Blades.ColorOf(m.F.WrapColor));
        var creature = m.Wonder ? Blades.ColorOf(m.F.Of.Color).Lerp(Colors.White, 0.25f) : a.Luminance > 0.55f && Mathf.Abs(a.Luminance - b.Luminance) > 0.2f ? a : new Color(0.96f, 0.9f, 0.76f);
        var field = (creature.Luminance > 0.4f ? b.Darkened(0.55f) : b.Lightened(0.6f)) with { A = 1f };
        var paint = Scenery.Look.Material("emblem", ("picture", Arts.Picture("emblem-" + Creatures[(m.F.Guard * 5 + m.F.Pommel) % Creatures.Length])), ("color", creature), ("field", field), ("glow", m.Wonder ? 0.55f : 0f));
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 On(int x, int y)
            {
                float u = (x / (float)fine - 0.5f) * wide / half;
                return at(u, (middle + (y / (float)fine - 0.5f) * wide) / tall(u)) + new Vector3(0, 0, 0.014f * side);
            }
            var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            for (int y = 0; y < fine; y++)
                for (int x = 0; x < fine; x++)
                    foreach (var (dx, dy) in side < 0f ? new[] { (0, 0), (1, 1), (1, 0), (0, 0), (0, 1), (1, 1) } : [(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)])
                    {
                        var (px, py) = (x + dx, y + dy);
                        var n = (On(px + 1, py) - On(px - 1, py)).Cross(On(px, py + 1) - On(px, py - 1)).Normalized();
                        tool.SetNormal(n.Z * side < 0f ? -n : n);
                        tool.SetUV(new Vector2(px / (float)fine, py / (float)fine));
                        tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
                        tool.AddVertex(On(px, py));
                    }
            m.Add(tool.Commit(), paint, Transform3D.Identity);
        }
    }
}
