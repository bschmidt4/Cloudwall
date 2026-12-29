using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Blades that are only found, built from what makes each one different. Like all tools they lie along -Z, with the hand at the origin and
/// the edge down. The longer one reaches, the longer it looks.
/// </summary>
public static class Blades
{
    private static readonly Dictionary<Find, Mesh> Known = [];
    /// <summary>There is no end to them, so not all can be remembered.</summary>
    private const int Most = 256;
    private static readonly Dictionary<(uint, float, Finish, float), Material> Metals = [];

    public static Mesh Of(in Find find)
    {
        if (Known.TryGetValue(find, out var known))
            return known;
        if (Known.Count >= Most)
            Known.Clear();
        return Known[find] = find.ShipPart ? Fittings.Of(find, Pose.Loose) : find.Family switch { FindSort.Fruit => Fruits.Build(find), FindSort.Blade => Painted.On ? Painted.Sword(find) : Build(find), FindSort.Luck => Trinkets.Build(find), FindSort.Hat => Headgear.Build(find), _ when find.Clothes => People.Cloth.Loose(find), _ => Gear.Build(find) };
    }

    public static Color ColorOf(uint rgb) => new(rgb << 8 | 0xFF);

    private static Texture2D? _brushed;

    /// <summary>Nearly white and brushed along the blade, so that what it is made of shows by its color.</summary>
    private static Texture2D Brushed()
    {
        if (_brushed != null)
            return _brushed;
        const int side = 32;
        var image = Image.CreateEmpty(side, side, false, Image.Format.Rgb8);
        var dice = new Cloudwall.Shared.World.Dice(5);
        for (int y = 0; y < side; y++)
        {
            float line = dice.Between(0.8f, 0.98f);
            for (int x = 0; x < side; x++)
            {
                float v = line + dice.Between(-0.03f, 0.03f);
                image.SetPixel(x, y, new Color(v, v, v));
            }
        }
        image.GenerateMipmaps();
        return _brushed = ImageTexture.CreateFromImage(image);
    }

    /// <summary>Something smooth of a color: metal if the color is that of one, and else painted.</summary>
    /// <param name="large">How many times as large its marks are as on something that one holds.</param>
    internal static Material Metal(uint rgb, float glow, Finish? finish = null, float large = 1f)
    {
        var like = finish ?? ColorOf(rgb) switch
        {
            { S: < 0.22f, V: > 0.5f } => Finish.Steel,
            { S: < 0.35f, V: <= 0.5f } => Finish.Cast,
            { H: > 0.08f and < 0.15f, S: > 0.45f, V: > 0.6f } => Finish.Polished,
            _ => Finish.Enamel,
        };
        return Metals.TryGetValue((rgb, glow, like, large), out var known) ? known
            : Metals[(rgb, glow, like, large)] = Look.Material("stuff", ("large", large), ("finish", (int)like), ("picture", Brushed()), ("color", ColorOf(rgb)), ("often", 5f / large), ("glow", glow));
    }

    /// <summary>What a find is made of. Those that glow do so in their own way.</summary>
    internal static Material Body(in Find f, float large = 1f) => Metal(f.Of.Color, f.Of.Glow * 0.16f, FinishOf(f.Stuff), large);

    internal static Finish FinishOf(Stuff stuff) => stuff switch
    {
        Stuff.Iron => Finish.Steel, Stuff.Bronze => Finish.Hammered, Stuff.BlackIron => Finish.Cast, Stuff.PaleSteel => Finish.Folded, Stuff.Bone => Finish.Bone, Stuff.SkyIron => Finish.Folded,
        Stuff.StarGlass or Stuff.KingGlass => Finish.Glass, Stuff.Ember => Finish.Ember, Stuff.Moonstone => Finish.Pearl, Stuff.StormCopper => Finish.Copper, Stuff.SunGold => Finish.Polished,
        Stuff.HeartIron => Finish.Hammered, Stuff.VoidSteel => Finish.Void, Stuff.DeepAmber => Finish.Amber, _ when Find.IsCloth(stuff) => Finish.Cloth, _ => Finish.Steel,
    };

    private static Material Cloth(uint rgb) => Arts.Stuff("canvas", ColorOf(rgb), 0.3f);

    private static Mesh Build(Find f)
    {
        var kit = new Handmade.Kit();
        var stuff = f.Of;
        // Bright enough to be seen by day, without losing its shape
        Material blade = Body(f), trim = Metal(f.TrimColor, 0f), wrap = Cloth(f.WrapColor);
        float length = 0.38f + (f.Reach - 1.95f) * 0.78f, half = (0.034f + 0.03f * f.Width / 255f) * (f.Form is BladeForm.Broad ? 1.45f : f.Form is BladeForm.Cleaver ? 1.35f : 1f);
        bool both = f.Reach >= 2.85f;
        float grip = both ? 0.3f : 0.17f, front = -0.07f;

        // --- Grip and pommel: the hand is in the middle of the grip, near the guard
        float back = front + grip;
        void Along(Mesh part, Material of, float z, Vector3? scale = null) => kit.Add(part, of, new Vector3(0, 0, z), new Vector3(-90, 0, 0), scale);
        Along(Handmade.Rod(0.017f, grip, f.Grip == 1 ? 0.021f : 0.017f), wrap, (front + back) / 2f);
        for (int i = 0, rings = f.Grip == 0 ? 0 : both ? 5 : 3; i < rings; i++)
            Along(Handmade.Rod(f.Grip == 3 ? 0.024f : 0.0215f, f.Grip == 2 ? 0.02f : 0.01f, sides: f.Grip == 3 ? 4 : 6), f.Grip == 2 ? wrap : trim, front + grip * (i + 0.7f) / (rings + 0.4f));
        switch (f.Pommel)
        {
            case 0: kit.Add(Handmade.Ball(0.028f, sides: 8), trim, new Vector3(0, 0, back + 0.015f)); break;
            case 1: Along(Handmade.Rod(0.036f, 0.02f, sides: 8), trim, back + 0.01f); break;
            case 2: Along(Handmade.Rod(0.03f, 0.075f, 0.004f, 4), trim, back + 0.035f, new Vector3(1f, -1f, 1f)); break;
            case 3: kit.Add(new TorusMesh { InnerRadius = 0.02f, OuterRadius = 0.034f, Rings = 10, RingSegments = 4 }, trim, new Vector3(0, 0, back + 0.03f), new Vector3(0, 0, 90)); break;
            // The same as the blade
            default: kit.Add(Handmade.Ball(0.026f, 0.07f, 4), blade, new Vector3(0, 0, back + 0.02f), new Vector3(-90, 0, 0)); break;
        }

        // --- Guard: upright, as wide as the blade needs
        float wide = half * 2f + 0.09f;
        switch (f.Guard)
        {
            case 0: kit.Add(Handmade.Box(0.03f, wide, 0.026f), trim, new Vector3(0, 0, front)); break;
            case 1: Along(Handmade.Rod(wide * 0.5f, 0.014f, sides: 10), trim, front); break;
            case 2:
                // Two arms that reach towards the tip, or towards the hand
            case 3:
                float lean = f.Guard == 2 ? 28f : -28f;
                foreach (float side in new[] { -1f, 1f })
                    kit.Add(Handmade.Rod(0.015f, wide * 0.62f, 0.006f, 5), trim, new Transform3D(Basis.FromEuler(new Vector3(Mathf.DegToRad(-lean * side + (side < 0f ? 180f : 0f)), 0, 0)), new Vector3(0, side * wide * 0.28f, front - Mathf.Sign(lean) * 0.012f)));
                kit.Add(Handmade.Box(0.034f, 0.05f, 0.036f), trim, new Vector3(0, 0, front));
                break;
            case 4:
                // A bow over the fingers
                kit.Add(Handmade.Box(0.03f, wide * 0.8f, 0.024f), trim, new Vector3(0, -0.01f, front));
                kit.Add(Handmade.Box(0.014f, 0.012f, grip * 0.95f), trim, new Vector3(0, -wide * 0.4f, (front + back) / 2f));
                kit.Add(Handmade.Box(0.014f, wide * 0.4f, 0.014f), trim, new Vector3(0, -wide * 0.2f, back));
                break;
            default:
                foreach (float side in new[] { -1f, 0f, 1f })
                    kit.Add(Handmade.Ball(side == 0f ? 0.03f : 0.022f, sides: 6), trim, new Vector3(0, side * wide * 0.36f, front));
                break;
        }

        // --- Blade
        float root = front - 0.01f, bend = f.Bend / 255f * (f.Form is BladeForm.Curved ? 0.24f : f.Form is BladeForm.Straight or BladeForm.Leaf ? 0.02f : 0.07f) + (f.Form is BladeForm.Curved ? 0.08f : 0f);
        int steps = f.Form switch { BladeForm.Flame or BladeForm.Tooth => 25, BladeForm.Straight => 7, _ => 12 };
        // How far its back and its edge are from its middle at a point from 0 to 1, as parts of half its width, and how far that lies up
        (float Back, float Edge, float Up) At(float t)
        {
            float tip = Mathf.Clamp((1f - t) / 0.16f, 0f, 1f), curve = length * bend * t * t;
            return f.Form switch
            {
                BladeForm.Leaf => (0.62f * tip + 0.55f * Mathf.Sin(Mathf.Pi * Mathf.Pow(t, 1.5f)) * tip, 0.62f * tip + 0.55f * Mathf.Sin(Mathf.Pi * Mathf.Pow(t, 1.5f)) * tip, curve),
                BladeForm.Broad => (Mathf.Min(1f, tip * 1.6f), Mathf.Min(1f, tip * 1.6f), curve),
                BladeForm.Curved => (0.75f * Mathf.Sqrt(tip), Mathf.Lerp(0.75f, 1.05f, t) * tip, curve),
                BladeForm.Cleaver => (0.7f, Mathf.Lerp(0.6f, 1.7f, t) * (t > 0.93f ? 1f - (t - 0.93f) * 7f : 1f), curve),
                BladeForm.Flame => (0.85f * tip, 0.85f * tip, curve + Mathf.Sin(t * 19f) * half * 0.55f * (1f - t * 0.5f)),
                // Bends down again in the end, like a beak
                BladeForm.Hook => (0.8f * tip, 0.8f * tip, curve - length * 0.55f * Mathf.Pow(Mathf.Max(0f, t - 0.62f), 1.6f) * 1.9f),
                BladeForm.Tooth => (0.6f * tip, (0.75f + (t is > 0.12f and < 0.9f ? ((int)Mathf.Round(t * 25f) % 2 == 0 ? 0.6f : -0.1f) : 0f)) * tip, curve),
                _ => (0.9f * tip, 0.9f * tip, curve),
            };
        }
        float thick = 0.009f + 0.004f * f.Shape.Heft;
        if (f.Form == BladeForm.Split)
        {
            const float parts = 0.42f;
            kit.Add(Strip(6, t => (t * parts, 0.95f, 0.95f, 0f), length, half, thick), blade, new Vector3(0, 0, root));
            foreach (float side in new[] { -1f, 1f })
                kit.Add(Strip(8, t => (parts + t * (1f - parts) * (side < 0f ? 1f : 0.82f), 0.46f * Mathf.Clamp((1f - t) / 0.4f, 0f, 1f), 0.46f * Mathf.Clamp((1f - t) / 0.4f, 0f, 1f), side * half * (0.49f + 0.5f * Mathf.Sin(t * 2.4f))), length, half, thick * 0.9f), blade, new Vector3(0, 0, root));
        }
        else
            kit.Add(Strip(steps, t => At(t) is var (b, e, up) ? (t, b, e, up) : default, length, half, thick), blade, new Vector3(0, 0, root));

        // --- Ornament, on both sides
        if (f.Ornament > 0)
        {
            // Strange things shine where they are inlaid.
            var inlay = Metal(f.TrimColor, stuff.Strange ? 0.7f : 0f);
            int many = f.Ornament switch { 1 => 8, 2 => 5, 3 => 3, _ => 7 };
            for (int i = 0; i < many; i++)
            {
                float t = f.Form == BladeForm.Split ? 0.05f + 0.32f * i / many : 0.08f + (f.Ornament == 1 ? 0.36f : 0.6f) * i / many;
                float up = f.Form == BladeForm.Split ? 0f : At(t).Up;
                var at = new Vector3(0, up, root - length * t);
                float across = thick * 2f + 0.003f;
                switch (f.Ornament)
                {
                    // One line, in pieces that follow the bend
                    case 1: kit.Add(Handmade.Box(across, half * 0.24f, length * (f.Form == BladeForm.Split ? 0.32f : 0.36f) / many * 1.15f), inlay, at); break;
                    case 2: kit.Add(Handmade.Box(across, half * 0.5f, 0.007f), inlay, at, new Vector3(i % 2 == 0 ? 35 : -35, 0, 0)); break;
                    case 3: kit.Add(Handmade.Ball(half * 0.34f, sides: 6), inlay, at, scale: new Vector3(across / (half * 0.68f), 1f, 1f)); break;
                    default: kit.Add(Handmade.Box(across, half * 0.26f, half * 0.26f), inlay, at, new Vector3(45, 0, 0)); break;
                }
            }
        }
        // A wonder can be told from far away: a crown of splinters where the blade begins
        if (f.Grade == FindGrade.Wonder)
            foreach (float side in new[] { -1f, 1f })
                for (int i = 0; i < 2; i++)
                    kit.Add(Handmade.Rod(0.012f, 0.1f - 0.03f * i, 0.001f, 4), blade, new Transform3D(Basis.FromEuler(new Vector3(Mathf.DegToRad(side * (-55f - 20f * i) + (side < 0f ? 180f : 0f)), 0, 0)), new Vector3(0, side * (half + 0.018f), root - 0.03f - 0.045f * i)));
        return kit.Done();
    }

    /// <summary>A blade that is thickest in the middle, out of flat pieces between points along it.</summary>
    /// <param name="at">For 0 to 1: how far along it is, how far its back and its edge are from its middle in half widths, and how far up that lies.</param>
    internal static ArrayMesh Strip(int steps, Func<float, (float Far, float Back, float Edge, float Up)> at, float length, float half, float thick)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Side(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            var normal = (c - a).Cross(b - a);
            if (normal.LengthSquared() < 1e-12f)
                return;
            if (normal.Dot(outward) < 0f)
                (b, c, normal) = (c, b, -normal);
            foreach (var p in new[] { a, b, c })
            {
                tool.SetNormal(normal.Normalized());
                // Unused, but shapes can only be put together if all of them have the same.
                tool.SetUV(Vector2.Zero);
                tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
                tool.AddVertex(p);
            }
        }
        // Back, right, edge, left
        Vector3[] Ring(float t)
        {
            var (far, back, edge, up) = at(t);
            float z = -far * length, flat = thick * Mathf.Min(1f, (back + edge) * 0.9f);
            return [new(0, up + back * half, z), new(flat, up + (back - edge) * half * 0.3f, z), new(0, up - edge * half, z), new(-flat, up + (back - edge) * half * 0.3f, z)];
        }
        var last = Ring(0f);
        for (int i = 1; i <= steps; i++)
        {
            var next = Ring(i / (float)steps);
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) % 4;
                var outward = new Vector3(k is 0 or 1 ? 1f : -1f, k is 0 or 3 ? 0.2f : -0.2f, 0f);
                Side(last[k], last[n], next[n], outward);
                Side(last[k], next[n], next[k], outward);
            }
            last = next;
        }
        Side(last[0], last[1], last[2], Vector3.Forward);
        Side(last[0], last[2], last[3], Vector3.Forward);
        // The simple shapes count their corners, and nothing without that can be put together with them.
        tool.Index();
        return tool.Commit();
    }
}
