using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>The plain and painterly look of clothes, weapons and tools: few colors that go together, simple shapes, and broad strokes. See painted.gdshaderinc.</summary>
public static class Painted
{
    private enum Part { Cloth, Metal, Blade, Wrapped, Mail, Wood, Stone, Sail }

    private static readonly Dictionary<(Part, Color, float, bool), Material> Known = [];

    private static Material Of(Part part, Color color, float glow = 0f, bool groove = false) => Known.TryGetValue((part, color, glow, groove), out var known) ? known
        : Known[(part, color, glow, groove)] = Scenery.Look.Material("painted", ("part", (int)part), ("color", color), ("glow", glow), ("groove", groove));

    private static readonly Dictionary<ShaderMaterial, ShaderMaterial> Studio = [];

    /// <summary>The same for a picture of something by itself, where nothing of the world is around it.</summary>
    public static ShaderMaterial Alone(ShaderMaterial of)
    {
        if (Studio.TryGetValue(of, out var known))
            return known;
        var alone = (ShaderMaterial)of.Duplicate();
        alone.SetShaderParameter("studio", true);
        return Studio[of] = alone;
    }

    private static readonly Color Leather = new("6b4a35");

    /// <summary>The same color as a pigment would have it: never glaring, never black, and a little warm. As on a screen.</summary>
    public static Color Pigment(Color c)
    {
        c.ToHsv(out float h, out float s, out float v);
        return Color.FromHsv(h, MathF.Min(0.56f, s * 0.75f), Mathf.Lerp(0.2f, 0.76f, v)).Lerp(new Color(0.80f, 0.70f, 0.56f) * v, 0.1f) with { A = 1f };
    }

    /// <summary>A second color that goes with the first: its own hue only tints it.</summary>
    public static Color Beside(Color main, Color own) => main.Lerp(Pigment(own), 0.42f).Darkened(0.2f);

    /// <summary>What straps and belts are made of, next to this color.</summary>
    public static Color Strap(Color main) => Leather.Lerp(main, 0.2f);

    public static Material Cloth(Color color, float glow = 0f) => Of(Part.Cloth, color, glow * 0.4f);
    /// <summary>The same for a large piece of it, with strokes as much broader.</summary>
    public static Material Sail(Color color) => Of(Part.Sail, color);
    public static Material Metal(Color color, float glow = 0f) => Of(Part.Metal, color, glow * 0.4f);
    /// <param name="upright">Whether its boards stand rather than lie.</param>
    public static Material Wood(Color color, bool upright = false) => Of(Part.Wood, color, groove: upright);
    public static Material Stone(Color color) => Of(Part.Stone, color);
    public static Material Mail(Color color) => Of(Part.Mail, color);
    /// <summary>Leather or cord around a grip that lies along Z.</summary>
    public static Material Wound(Color color) => Of(Part.Wrapped, color);

    /// <summary>The finished models of what can be made, whose pictures are gone over with the same brush.</summary>
    public static readonly string[] Models = ["axe-iron", "axe-stone", "bow", "cap-hide", "cap-iron", "cap-scale", "cap-sky", "club", "hammer", "hat-straw", "matchlock", "pick-iron", "shield-iron", "shield-shell", "shield-wood", "shovel", "spear-iron", "spear-stone"];

    // --- Swords ----------------------------------------------------------------------------------

    /// <summary>What a sword looks like. Measures are in meters.</summary>
    private readonly record struct Shape(BladeForm Form, float Length, float Half, float Bend, float Thick, bool Both, int Guard, int Pommel, Color Blade, Color Fittings, Color Grip, float Glow = 0f);

    /// <summary>Those that can be made, or null if it is something else.</summary>
    public static Mesh? Find(string id) => id switch
    {
        "sword-iron" => Build(new(BladeForm.Straight, 0.66f, 0.034f, 0f, 0.008f, false, 0, 0, new("a9b2ba"), new("6d6a66"), Leather)),
        "sword-sky" => Build(new(BladeForm.Curved, 0.72f, 0.034f, 0.08f, 0.007f, false, 1, 4, new("8fb4cc"), new("c9b27c"), new("3f5068"))),
        "sword-stone" => Build(new(BladeForm.Leaf, 0.5f, 0.048f, 0f, 0.013f, false, 4, 1, new("8d8b84"), new("80654a"), new("a58a62"))),
        _ => null,
    };

    public static Mesh Sword(in Find f)
    {
        var blade = Pigment(Blades.ColorOf(f.Of.Color));
        bool both = f.Reach >= 2.85f;
        float half = (0.032f + 0.022f * f.Width / 255f) * (f.Form is BladeForm.Broad ? 1.4f : f.Form is BladeForm.Cleaver ? 1.3f : 1f);
        return Build(new(f.Form, 0.38f + (f.Reach - 1.95f) * 0.78f, half, f.Bend / 255f * (f.Form is BladeForm.Curved ? 0.2f : f.Form is BladeForm.Straight or BladeForm.Leaf ? 0f : 0.05f) + (f.Form is BladeForm.Curved ? 0.08f : 0f),
            0.006f + 0.003f * f.Shape.Heft, both, f.Guard, f.Pommel, blade, Beside(new Color("8a8378"), Blades.ColorOf(f.TrimColor)).Lightened(0.12f), Strap(Pigment(Blades.ColorOf(f.WrapColor))), f.Of.Glow * 0.3f));
    }

    private static Mesh Build(Shape s)
    {
        var kit = new Handmade.Kit();
        Material steel = Of(Part.Blade, s.Blade, s.Glow, s.Form is BladeForm.Straight or BladeForm.Broad), fittings = Metal(s.Fittings), wrap = Of(Part.Wrapped, s.Grip);
        float grip = s.Both ? 0.3f : 0.17f, front = -0.07f, back = front + grip;
        var along = new Vector3(-90, 0, 0);

        // --- An oval grip, a little thicker in its middle, and a pommel
        foreach (float half in new[] { -1f, 1f })
            kit.Add(Handmade.Rod(half < 0f ? 0.0155f : 0.019f, grip / 2f, half < 0f ? 0.019f : 0.016f, 12), wrap, new Vector3(0, 0, (front + back) / 2f + half * grip / 4f), new Vector3(90, 0, 0), new Vector3(0.8f, 1f, 1.1f));
        kit.Add(Handmade.Rod(0.02f, 0.012f, sides: 12), fittings, new Vector3(0, 0, back), along);
        switch (s.Pommel)
        {
            case 1 or 3: kit.Add(Handmade.Ball(0.03f, sides: 14), fittings, new Vector3(0, 0, back + 0.026f), default, new Vector3(0.5f, 1f, 1f)); break;
            case 2: kit.Add(Handmade.Rod(0.018f, 0.036f, 0.027f, 12), fittings, new Vector3(0, 0, back + 0.022f), new Vector3(90, 0, 0), new Vector3(0.7f, 1f, 1f)); break;
            case 4: kit.Add(Handmade.Ball(0.022f, 0.06f, 12), fittings, new Vector3(0, 0, back + 0.024f), along); break;
            default: kit.Add(Handmade.Ball(0.025f, sides: 14), fittings, new Vector3(0, 0, back + 0.022f), default, new Vector3(0.85f, 1f, 1f)); break;
        }

        // --- A guard: one bar, straight or bent, or a small plate
        float wide = s.Half + 0.05f;
        if (s.Guard == 1)
            kit.Add(Handmade.Rod(wide * 0.72f, 0.012f, sides: 18), fittings, new Vector3(0, 0, front), along, new Vector3(0.62f, 1f, 1f));
        else
            kit.Add(Bar(s.Guard == 4 ? wide * 0.8f : wide, s.Guard switch { 2 => 0.028f, 3 => -0.024f, _ => 0f }), fittings, new Vector3(0, 0, front));

        kit.Add(BladeOf(s), steel, new Vector3(0, 0, front - 0.004f));
        return kit.Done();
    }

    /// <summary>A bar across the grip that gets thinner to its ends, which bend towards the tip.</summary>
    private static ArrayMesh Bar(float half, float bends)
    {
        const int steps = 12, sides = 8;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        (Vector3 At, Vector3 Out) Knot(int i, int k)
        {
            float t = i * 2f / steps - 1f, far = MathF.Abs(t), a = (k + 0.5f) * MathF.Tau / sides, r = far >= 1f ? 0.007f : 0.0135f - 0.0045f * far;
            var way = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
            return (new Vector3(0f, t * half, -bends * t * t) + way * r, way);
        }
        for (int i = 0; i < steps; i++)
            for (int k = 0; k < sides; k++)
                Quad(tool, Knot(i, k), Knot(i, k + 1), Knot(i + 1, k + 1), Knot(i + 1, k), default, default, default, default);
        foreach (int i in new[] { 0, steps })
            for (int k = 1; k + 1 < sides; k++)
            {
                var way = new Vector3(0f, i == 0 ? -1f : 1f, 0f);
                Quad(tool, (Knot(i, 0).At, way), (Knot(i, k).At, way), (Knot(i, k + 1).At, way), (Knot(i, k + 1).At, way), default, default, default, default);
            }
        tool.Index();
        return tool.Commit();
    }

    private static ArrayMesh BladeOf(Shape s)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        float h = s.Half;
        // How far the back and the edge are from the middle at a point from 0 to 1, and how far up that is
        (float Back, float Edge, float Up) At(float t)
        {
            float left = 1f - t, tip = MathF.Min(1f, MathF.Pow(left / 0.17f, 0.75f)), up = s.Length * s.Bend * t * t, taper = 1f - 0.22f * t;
            float leaf = 0.68f + 0.4f * MathF.Sin(MathF.PI * MathF.Pow(t, 1.5f));
            return s.Form switch
            {
                BladeForm.Leaf => (h * leaf * tip, h * leaf * tip, up),
                BladeForm.Curved => (h * 0.72f * MathF.Min(1f, MathF.Sqrt(left / 0.2f)), h * Mathf.Lerp(0.8f, 1f, t) * MathF.Min(1f, left / 0.2f), up),
                BladeForm.Cleaver => (h * 0.7f * MathF.Min(1f, left / 0.03f + 0.75f), h * Mathf.Lerp(0.65f, 1.45f, t) * MathF.Min(1f, 0.35f + left / 0.1f), up),
                BladeForm.Flame => (h * 0.85f * tip, h * 0.85f * tip, up + MathF.Sin(t * 14f) * h * 0.4f * (1f - t * 0.5f)),
                BladeForm.Hook => (h * 0.82f * tip, h * 0.82f * tip, up - s.Length * 0.8f * MathF.Pow(MathF.Max(0f, t - 0.62f), 1.7f)),
                // Three shallow bays instead of teeth
                BladeForm.Tooth => (h * 0.7f * tip, h * (0.72f + 0.34f * MathF.Abs(MathF.Sin(t * MathF.PI * 4f))) * tip, up),
                BladeForm.Broad => (h * MathF.Min(1f, tip * 1.15f), h * MathF.Min(1f, tip * 1.15f), up),
                _ => (h * 0.92f * taper * tip, h * 0.92f * taper * tip, up),
            };
        }
        const float bevel = 0.62f;
        // From 'from' to 'to' along the blade, whose sides are given by 'of'
        void Run(int steps, float from, float to, Func<float, (float Back, float Edge, float Up)> of, float narrow)
        {
            (Vector3, Vector2)[] Ring(int i)
            {
                float t = Mathf.Lerp(from, to, i / (float)steps);
                var (back, edge, up) = of(t);
                float flat = s.Thick * MathF.Min(1f, (back + edge) / (h * 0.9f)) * narrow, z = -t * s.Length;
                return [(new(0, up + back, z), new(1, t)), (new(flat, up + back * bevel, z), new(bevel, t)), (new(flat, up - edge * bevel, z), new(-bevel, t)), (new(0, up - edge, z), new(-1, t)), (new(-flat, up - edge * bevel, z), new(-bevel, t)), (new(-flat, up + back * bevel, z), new(bevel, t))];
            }
            var last = Ring(0);
            for (int i = 1; i <= steps; i++)
            {
                var next = Ring(i);
                for (int k = 0; k < 6; k++)
                {
                    var (a, b, c, d) = (last[k], last[(k + 1) % 6], next[(k + 1) % 6], next[k]);
                    var out_ = (c.Item1 - a.Item1).Cross(d.Item1 - b.Item1);
                    var rough = new Vector3(k < 3 ? 1f : -1f, 0f, 0f);
                    out_ = (out_.Dot(rough) < 0f ? -out_ : out_).Normalized();
                    if (out_ == Vector3.Zero)
                        out_ = rough;
                    Quad(tool, (a.Item1, out_), (b.Item1, out_), (c.Item1, out_), (d.Item1, out_), a.Item2, b.Item2, c.Item2, d.Item2);
                }
                last = next;
            }
        }
        if (s.Form == BladeForm.Split)
        {
            Run(8, 0f, 0.42f, _ => (h * 0.95f, h * 0.95f, 0f), 1f);
            foreach (float side in new[] { -1f, 1f })
                Run(14, 0.42f, side < 0f ? 1f : 0.9f, t =>
                {
                    float k = (t - 0.42f) / ((side < 0f ? 1f : 0.9f) - 0.42f), w = h * 0.47f * MathF.Min(1f, (1f - k) / 0.4f);
                    return (w, w, side * h * (0.48f + 0.3f * MathF.Sin(k * 2.4f)));
                }, 0.9f);
        }
        else
            Run(s.Form is BladeForm.Straight ? 14 : 28, 0f, 1f, At, 1f);
        tool.Index();
        return tool.Commit();
    }

    /// <summary>Four corners in a row, turned so that they are seen from where they point.</summary>
    private static void Quad(SurfaceTool tool, (Vector3 At, Vector3 Out) a, (Vector3 At, Vector3 Out) b, (Vector3 At, Vector3 Out) c, (Vector3 At, Vector3 Out) d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
    {
        void Three((Vector3 At, Vector3 Out) p, (Vector3 At, Vector3 Out) q, (Vector3 At, Vector3 Out) r, Vector2 up, Vector2 uq, Vector2 ur)
        {
            var normal = (r.At - p.At).Cross(q.At - p.At);
            if (normal.LengthSquared() < 1e-14f)
                return;
            if (normal.Dot(p.Out + q.Out + r.Out) < 0f)
                (q, r, uq, ur) = (r, q, ur, uq);
            foreach (var (corner, uv) in new[] { (p, up), (q, uq), (r, ur) })
            {
                tool.SetNormal(corner.Out);
                tool.SetUV(uv);
                tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
                tool.AddVertex(corner.At);
            }
        }
        Three(a, b, c, ua, ub, uc);
        Three(a, c, d, ua, uc, ud);
    }
}
