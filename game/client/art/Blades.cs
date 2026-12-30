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
        return Known[find] = find.ShipPart ? Fittings.Of(find, Pose.Loose) : find.Family switch { FindSort.Fruit => Fruits.Build(find), FindSort.Blade => Painted.Sword(find), FindSort.Luck => Trinkets.Build(find), FindSort.Hat => Headgear.Build(find), _ when find.Clothes => People.Cloth.Loose(find), _ => Gear.Build(find) };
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
