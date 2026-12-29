using System;
using Cloudwall.Game.Client.Art;
using Godot;
using Stuff = Cloudwall.Shared.Items.Stuff;

namespace Cloudwall.Game.Client.People;

/// <summary>What clothes are painted with: one material for all of them, with a picture for each cloth.</summary>
public static class Cloth
{
    private static ShaderMaterial? _look, _alone;

    public static ShaderMaterial Look => _look ??= Scenery.Look.Material("outfit", ("cloths", Pictures()), ("painted", Painted.On));

    /// <summary>For a picture of something by itself, where nothing of the world is around it.</summary>
    public static ShaderMaterial Alone => _alone ??= Scenery.Look.Material("outfit", ("cloths", Look.GetShaderParameter("cloths")), ("studio", true), ("painted", Painted.On));

    private static Texture2DArray Pictures()
    {
        var all = new Godot.Collections.Array<Image>();
        for (int i = 0; i < Wardrobe.Cloths; i++)
            all.Add(Headgear.Cloth((Stuff)((int)Stuff.Straw + i)).GetImage());
        var dice = new Shared.World.Dice(11);
        var rough = new float[64];
        for (int i = 0; i < 64; i++)
            rough[i] = dice.Between(0.84f, 0.99f);
        // Brushed metal
        all.Add(Paint((x, y) => rough[y] + 0.02f * MathF.Sin(x * 0.7f + y * 2.1f)));
        // Rings, each row between those of the last
        all.Add(Paint((x, y) =>
        {
            float u = x / 8f + (y / 8 % 2 == 0 ? 0f : 0.5f), v = y / 8f;
            float far = new Vector2(u - MathF.Floor(u) - 0.5f, v - MathF.Floor(v) - 0.5f).Length();
            return 0.42f + 0.56f * MathF.Exp(-MathF.Pow((far - 0.36f) / 0.14f, 2f));
        }));
        // Scales, each lying over two below it
        all.Add(Paint((x, y) =>
        {
            int row = y / 16;
            float u = x / 16f + (row % 2 == 0 ? 0f : 0.5f), v = y / 16f - row;
            float side = MathF.Abs(u - MathF.Floor(u) - 0.5f) * 2f, end = 0.45f + 0.5f * MathF.Sqrt(MathF.Max(0f, 1f - side * side));
            return v < end ? 0.72f + 0.27f * v / end : 0.4f;
        }));
        var stack = new Texture2DArray();
        stack.CreateFromImages(all);
        return stack;
    }

    private static Image Paint(Func<int, int, float> shade)
    {
        var image = Image.CreateEmpty(64, 64, false, Image.Format.Rgb8);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float v = Mathf.Clamp(shade(x, y), 0f, 1f);
                image.SetPixel(x, y, new Color(v, v, v));
            }
        image.GenerateMipmaps();
        return image;
    }

    /// <summary>Something to wear by itself, as it looks in a pack or on the ground: standing around the origin and looking along -Z.</summary>
    public static ArrayMesh Loose(Shared.Items.Find find)
    {
        var body = Likeness.Of(Shared.World.Guise.Plain(Shared.World.Figure.Man)).Frame;
        var none = default(Shared.Items.Find);
        Shared.Items.Find On(Shared.Items.FindSort sort) => find.Family == sort ? find : none;
        var sewn = Tailor.Sew(body, Wardrobe.Of(body.Base, new(On(Shared.Items.FindSort.Top), On(Shared.Items.FindSort.Bottom), On(Shared.Items.FindSort.Boots), On(Shared.Items.FindSort.Gloves), On(Shared.Items.FindSort.Back))));
        var shoulder = body.Base.Left.Shoulder;
        bool gloves = find.Family == Shared.Items.FindSort.Gloves;
        for (int i = 0; i < sewn.Points.Count; i++)
        {
            var (p, n) = (sewn.Points[i], sewn.Normals[i]);
            float side = MathF.Sign(p.X), x = MathF.Abs(shoulder.X);
            // Arms hang straight down.
            var hangs = body.Base.Measures;
            float arm = !gloves && find.Family == Shared.Items.FindSort.Top && hangs.OnArm(p) ? HeadShape.Step(x + 0.02f, x + 0.08f, MathF.Abs(p.X)) : 0f;
            if (arm > 0f)
            {
                var turn = new Basis(Vector3.Back, -side * 0.6f * arm);
                var pivot = new Vector3(side * x, shoulder.Y, shoulder.Z);
                (p, n) = (pivot + turn * (p - pivot), turn * n);
            }
            if (gloves)
            {
                // Hanging straight down, beside each other
                var turn = new Basis(Vector3.Back, -side * 0.78f);
                var pivot = new Vector3(side * x, shoulder.Y, shoulder.Z);
                (p, n) = (pivot + turn * (p - pivot), turn * n);
            }
            (sewn.Points[i], sewn.Normals[i]) = (p, n);
        }
        if (gloves)
        {
            // Beside each other
            float far = 0f;
            foreach (var p in sewn.Points)
                far += MathF.Abs(p.X) / sewn.Points.Count;
            for (int i = 0; i < sewn.Points.Count; i++)
                sewn.Points[i] -= new Vector3(MathF.Sign(sewn.Points[i].X) * (far - 0.1f), 0f, 0f);
        }
        // From looking along +Z to looking along -Z, and to the middle
        var box = new Aabb(sewn.Points[0], Vector3.Zero);
        foreach (var p in sewn.Points)
            box = box.Expand(p);
        var round = new Basis(Vector3.Up, MathF.PI);
        return Likeness.Sewn(sewn, new Transform3D(round, -(round * box.GetCenter())), bones: false);
    }
}
