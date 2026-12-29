using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Trees that grow on one island only, built from the few numbers in their <see cref="TreeSort"/>.</summary>
public static partial class Props
{
    private static readonly Dictionary<(TreeSort, int), Mesh> Sorts = [];

    /// <summary>One of three looks of a kind of tree.</summary>
    public static Mesh Grown(TreeSort sort, int variant)
    {
        // Whoever visits a hundred islands doesn't need the trees of the first any more.
        if (Sorts.Count > 60)
        {
            foreach (var old in Sorts.Values)
                Look.Forget(old);
            Sorts.Clear();
        }
        return Sorts.TryGetValue((sort, variant), out var known) ? known : Sorts[(sort, variant)] = Make(sort, variant);
    }

    private static Color Of(System.Numerics.Vector3 light) => new Color(MathF.Min(light.X, 1f), MathF.Min(light.Y, 1f), MathF.Min(light.Z, 1f)).LinearToSrgb();

    private static ArrayMesh Make(TreeSort its, int variant)
    {
        var random = new Random((int)(its.Seed >> 2) + variant * 977);
        float Some(float from, float to) => from + random.NextSingle() * (to - from);
        const float foot = Prop.TrunkRadius;
        var (wide, high) = (its.Wide * Some(0.92f, 1.08f), its.High * Some(0.94f, 1.06f));
        var top = new Vector3(0, Trunk + its.Rise * Some(0.9f, 1.15f), 0);
        var mesh = new ArrayMesh();
        var bark = new SurfaceTool();
        bark.Begin(Mesh.PrimitiveType.Triangles);
        if (its.Form == TreeForm.Crystal)
            return Crystals(mesh, its, random);
        void Stand(float thin, Vector3 end) => Stem(bark, 7, 2f, 1.6f, (new Vector3(0, -0.6f, 0), foot * 1.5f), (new Vector3(0, 0.35f, 0), foot * 1.03f), (new Vector3(0, Trunk, 0), foot * thin), (end, foot * thin * 0.45f));
        void Limb(Vector3 from, Vector3 to) => Stem(bark, 5, 1f, 1.6f, (from, foot * 0.5f), (to, 0.05f));
        void Finish(string picture)
        {
            Look.Commit(bark, mesh);
            var tint = its.Bark.ToGodot();
            mesh.SurfaceSetMaterial(0, Look.Material("trunk", ("picture", Arts.Picture(picture)), ("color", new Color(tint.X, tint.Y, tint.Z)), ("deep", 0.045f)));
        }
        Material Dressed(string card) => Look.Material("leaves", ("picture", Arts.Picture("card-" + card)), ("region", 0f), ("dye", its.Leaf.ToGodot()), ("dyed", its.Dyed), ("glow", its.Glow ? 0.35f : 0f),
            ("color", its.Dyed > 0.5f ? Colors.White : new Color(its.Leaf.X, its.Leaf.Y, its.Leaf.Z)));
        Color ShadeOf(Vector3 at, float low, float up, float inner) => new(
            Mathf.Lerp(0.5f, 1.12f, Mathf.Clamp((at.Y - low) / (up - low), 0f, 1f)) * Mathf.Lerp(0.75f, 1f, Mathf.Clamp(new Vector2(at.X, at.Z).Length() / inner, 0f, 1f)), Mathf.Clamp((at.Y - 2f) / 4f, 0f, 1f), 0f);

        // Cards all around a ball, each about facing outward
        void Ball(Cards cards, Vector3 middle, Vector3 radii, float half)
        {
            float skin = (radii.X * radii.Z * 0.5f + radii.X * radii.Y) * 2f * MathF.PI;
            int count = Math.Clamp((int)(skin / (half * half) * 1.25f * its.Full), 7, 46);
            float start = Some(0f, MathF.Tau);
            for (int i = 0; i < count; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / count, ring = MathF.Sqrt(1f - y * y);
                var way = Around(i * 2.39996f + start, ring, y);
                var facing = (way + new Vector3(Some(-1, 1), Some(-0.5f, 1), Some(-1, 1)) * 0.45f).Normalized();
                var side = facing.Cross(MathF.Abs(facing.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized().Rotated(facing, Some(0f, MathF.Tau));
                float size = half * Some(0.85f, 1.15f);
                var up = side.Cross(facing) * size;
                cards.Add(middle + way * radii - up, side * size, up * 2f);
            }
        }
        Cards Leafy(Vector3 middle, Vector3 radii) => new() { Facing = at => ((at - middle) / radii + new Vector3(0, 0.25f, 0)).Normalized(), Shade = at => ShadeOf(at, middle.Y - radii.Y - 0.4f, middle.Y + radii.Y + 0.5f, wide * 0.9f) };

        switch (its.Form)
        {
            case TreeForm.Round or TreeForm.Umbrella or TreeForm.Column:
            {
                var middle = its.Form == TreeForm.Column ? new Vector3(0, Trunk + high * 0.45f, 0) : top + new Vector3(0, high * 0.3f, 0);
                var radii = new Vector3(wide, high, wide);
                Stand(0.72f, middle);
                if (its.Form != TreeForm.Column)
                    for (int i = 0; i < 6; i++)
                        Limb(new Vector3(0, Trunk - 0.35f, 0), middle + Around(i * 1.047f + variant, wide * 0.75f, -high * 0.35f));
                Finish("bark-oak");
                var cards = Leafy(middle, radii);
                Ball(cards, middle, radii * 0.9f, its.Form == TreeForm.Column ? 0.75f : its.Form == TreeForm.Umbrella ? 1.15f : 1.2f);
                cards.AddTo(mesh, Dressed("oak-leaves"));
                break;
            }
            case TreeForm.Clouds:
            {
                // Each limb carries a cloud of its own.
                int count = 3 + random.Next(4);
                Stand(0.8f, top);
                var all = Leafy(top, new Vector3(wide * 1.5f, high * 3f, wide * 1.5f));
                for (int i = 0; i < count; i++)
                {
                    float size = wide * Some(0.4f, 0.75f);
                    var at = i == 0 ? top + new Vector3(0, high * 0.6f, 0) : new Vector3(0, Trunk - 0.6f, 0) + Around(MathF.Tau * i / (count - 1f) + variant, wide * Some(0.7f, 1.1f), Some(0f, its.Rise + 0.4f));
                    if (i > 0)
                        Limb(new Vector3(0, MathF.Min(Trunk - 0.4f, at.Y - 0.5f), 0), at);
                    Ball(all, at, new Vector3(size, high * Some(0.7f, 1f), size), 0.85f);
                }
                Finish("bark-oak");
                all.AddTo(mesh, Dressed("oak-leaves"));
                break;
            }
            case TreeForm.Tiers:
            {
                int count = 3 + (int)(its.Seed % 3);
                Stand(0.8f, new Vector3(0, Trunk + high, 0));
                Finish("bark-oak");
                var cards = Leafy(new Vector3(0, Trunk + high * 0.4f, 0), new Vector3(wide, high * 0.7f, wide));
                for (int i = 0; i < count; i++)
                {
                    float up = i / (count - 1f), size = wide * Mathf.Lerp(1f, 0.4f, up);
                    Ball(cards, new Vector3(Some(-0.2f, 0.2f), Trunk - 0.2f + high * up, Some(-0.2f, 0.2f)), new Vector3(size, 0.28f, size), Mathf.Lerp(0.95f, 0.7f, up));
                }
                cards.AddTo(mesh, Dressed("oak-leaves"));
                break;
            }
            case TreeForm.Cone:
            {
                float height = Trunk + high * 0.75f;
                Stand(0.7f, new Vector3(0, height, 0));
                Finish("bark-oak");
                var cards = new Cards { Facing = at => new Vector3(at.X, 0.9f, at.Z).Normalized(), Shade = at => ShadeOf(at, 1.5f, height, wide * 0.6f) };
                int tiers = 6 + (int)(its.High * 0.4f);
                float drop = 0.2f + its.Seed % 7 * 0.1f;
                for (int i = 0; i < tiers; i++)
                {
                    float up = i / (tiers - 1f), length = Mathf.Lerp(wide, wide * 0.35f, up), lean = drop + up * 0.55f;
                    int count = up > 0.8f ? 4 : 6;
                    for (int k = 0; k < count; k++)
                    {
                        var way = Around(i * 0.7f + variant + MathF.Tau * k / count);
                        var down = (way * MathF.Cos(lean) + Vector3.Down * MathF.Sin(lean)) * length * Some(0.9f, 1.1f);
                        cards.Add(new Vector3(0, Mathf.Lerp(2.6f, height + 0.25f, up), 0) + down, new Vector3(-way.Z, 0, way.X) * length * Wide("pine") * 0.45f, -down);
                    }
                }
                cards.AddTo(mesh, Dressed("pine"));
                break;
            }
            case TreeForm.Palm:
            {
                // They lean, but only above where people can reach them.
                top += Around(variant * 2.1f + its.Seed % 6, 0.25f + its.Rise * 0.18f);
                Stem(bark, 7, 1f, 1.1f, (new Vector3(0, -0.6f, 0), foot * 1.35f), (new Vector3(0, 0.5f, 0), foot * 0.95f), (new Vector3(0, Trunk, 0), foot * 0.68f), (top, foot * 0.5f));
                Finish("bark-palm");
                var cards = new Cards { Facing = at => (at - top + new Vector3(0, 1.6f, 0)).Normalized(), Shade = at => new Color(Mathf.Clamp(1.15f + (at.Y - top.Y) * 0.22f, 0.6f, 1.15f), new Vector2(at.X - top.X, at.Z - top.Z).Length() * 0.4f, 0f) };
                int count = (int)(12f * its.Full);
                for (int i = 0; i < count; i++)
                {
                    float length = wide * Some(0.9f, 1.1f), lift = (i % 2 == 0 ? 0.8f : 0.3f) * its.High * 1.3f, half = length / Wide("palm") * 0.5f;
                    var way = Around(MathF.Tau * i / count + variant);
                    var from = top;
                    for (int b = 0; b < 4; b++)
                    {
                        float slope = lift - (b + 0.5f) / 4f * 1.8f;
                        var part = (way * MathF.Cos(slope) + Vector3.Up * MathF.Sin(slope)) * length / 4f;
                        cards.AddLeaf(from, part, new Vector3(-way.Z, 0, way.X) * half, b / 4f, (b + 1f) / 4f);
                        from += part;
                    }
                }
                cards.AddTo(mesh, Dressed("palm"));
                break;
            }
            case TreeForm.Weeping:
            {
                Stand(0.8f, top);
                for (int i = 0; i < 5; i++)
                    Limb(new Vector3(0, Trunk - 0.4f, 0), Around(i * 1.257f + variant * 0.5f, wide * 0.65f, Trunk + its.Rise * 0.6f));
                Finish("bark-oak");
                var cards = new Cards { Facing = at => new Vector3(at.X, MathF.Max(0.3f, at.Y - Trunk), at.Z).Normalized(), Shade = at => ShadeOf(at, top.Y - high - 0.5f, top.Y, wide * 0.9f) with { G = Mathf.Clamp((top.Y - at.Y) / 3f, 0f, 1.2f) } };
                for (int i = 0; i < 7; i++)
                {
                    var way = Around(variant + MathF.Tau * i / 7f);
                    var down = (way * 0.88f + Vector3.Down * 0.4f) * wide * 1.05f;
                    cards.Add(top + down, new Vector3(-way.Z, 0, way.X) * wide * 0.58f, -down);
                }
                foreach (var (count, away, low) in new[] { (6, wide * 0.55f, 0.35f), (9, wide * 0.95f, 0.8f) })
                    for (int i = 0; i < count; i++)
                    {
                        float turn = MathF.Tau * i / count + away, length = high * Some(0.8f, 1.05f);
                        cards.Add(Around(turn, away + 0.25f, top.Y - low - length), Around(turn + MathF.PI / 2f, wide * 0.42f), Around(turn, -0.25f, length));
                    }
                cards.AddTo(mesh, Dressed("willow"));
                break;
            }
            case TreeForm.Mushroom:
            {
                Stem(bark, 9, 2f, 1.6f, (new Vector3(0, -0.6f, 0), foot * 1.5f), (new Vector3(0, 0.4f, 0), foot * 1.05f), (new Vector3(0, Trunk * 0.7f, 0), foot * 0.8f), (top, foot * 0.95f));
                Look.Commit(bark, mesh);
                mesh.SurfaceSetMaterial(0, Arts.Stuff("plaster", new Color(0.93f, 0.88f, 0.78f)));
                Cap(mesh, its, top, wide, high, random);
                break;
            }
            default:
            {
                Stand(0.55f, new Vector3(0, Trunk + 0.6f, 0));
                var ends = Enumerable.Range(0, 5).Select(i => Around(i * 1.4f + variant, wide * 0.42f, Trunk + (i % 2 == 0 ? 0.35f : -0.7f))).ToArray();
                foreach (var end in ends)
                    Limb(new Vector3(0, end.Y - 1.1f, 0), end);
                Finish("bark-oak");
                var cards = new Cards { Facing = at => new Vector3(at.X, 1f, at.Z).Normalized(), Shade = _ => new Color(1f, 0.15f, 0f) };
                float half = high * Wide("twigs") / 2f;
                for (int i = 0; i < 3; i++)
                    cards.Add(new Vector3(0, Trunk - 0.5f, 0), Around(i * 1.05f + variant, half), new Vector3(0, high, 0));
                foreach (var end in ends)
                {
                    var way = new Vector3(end.X, 0.9f, end.Z).Normalized();
                    cards.Add(end - way * 0.5f, new Vector3(-end.Z, 0, end.X).Normalized() * half * 0.6f, way * high * 0.65f);
                }
                cards.AddTo(mesh, Dressed("twigs"));
                break;
            }
        }
        return mesh;
    }

    private static Material Skin(TreeSort its, float glow) => glow > 0f ? Arts.Shining("canvas", Of(its.Leaf), glow, 3f) : Arts.Stuff("canvas", Of(its.Leaf), 3f);

    /// <summary>The cap of a mushroom, round or almost flat, with spots on it and a pale underside.</summary>
    private static void Cap(ArrayMesh mesh, TreeSort its, Vector3 top, float wide, float high, Random random)
    {
        const int sides = 16, rings = 6;
        var (over, under, spots) = (new SurfaceTool(), new SurfaceTool(), new SurfaceTool());
        foreach (var tool in new[] { over, under, spots })
            tool.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 On(float turn, float out1) => top + Around(turn, wide * MathF.Sin(out1 * MathF.PI / 2f), high * MathF.Cos(out1 * MathF.PI / 2f) - (out1 > 0.95f ? 0.12f * wide : 0f));
        Vector3 Out(Vector3 at) => ((at - top) / new Vector3(wide * wide, high * high, wide * wide)).Normalized();
        void Face(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Func<Vector3, Vector3> normal)
        {
            foreach (var at in new[] { a, b, c })
            {
                tool.SetNormal(normal(at));
                tool.AddVertex(at);
            }
        }
        for (int s = 0; s < sides; s++)
        {
            float from = MathF.Tau * s / sides, to = MathF.Tau * (s + 1) / sides;
            for (int r = 0; r < rings; r++)
            {
                Vector3 a = On(from, r / (float)rings), b = On(to, r / (float)rings), c = On(to, (r + 1f) / rings), d = On(from, (r + 1f) / rings);
                Face(over, a, c, b, Out);
                Face(over, a, d, c, Out);
            }
            var hub = top + new Vector3(0, high * 0.25f, 0);
            Face(under, hub, On(to, 1f), On(from, 1f), at => new Vector3((at.X - top.X) * 0.2f, -1f, (at.Z - top.Z) * 0.2f).Normalized());
        }
        for (int i = (int)(its.Seed % 4) * 4; i > 0; i--)
        {
            float turn = random.NextSingle() * MathF.Tau, out1 = 0.15f + random.NextSingle() * 0.7f, size = wide * (0.06f + random.NextSingle() * 0.08f);
            Vector3 at = On(turn, out1), up = Out(at), side = up.Cross(Vector3.Right).Normalized() * size, other = side.Cross(up);
            for (int s = 0; s < 8; s++)
            {
                float a = MathF.Tau * s / 8f, b = MathF.Tau * (s + 1) / 8f;
                Face(spots, at + up * size * 0.4f, at + side * MathF.Cos(b) + other * MathF.Sin(b), at + side * MathF.Cos(a) + other * MathF.Sin(a), _ => up);
                Face(spots, at + up * size * 0.4f, at + side * MathF.Cos(a) + other * MathF.Sin(a), at + side * MathF.Cos(b) + other * MathF.Sin(b), _ => up);
            }
        }
        Look.Commit(over, mesh);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Skin(its, its.Glow ? 0.3f : 0f));
        Look.Commit(under, mesh);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, its.Glow ? Arts.Shining("canvas", Of(its.Leaf).Lerp(Colors.White, 0.5f), 0.9f) : Arts.Stuff("canvas", new Color(0.95f, 0.88f, 0.75f)));
        if (its.Seed % 4 == 0)
            return;
        Look.Commit(spots, mesh);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Arts.Stuff("canvas", new Color(1f, 0.97f, 0.9f)));
    }

    /// <summary>Six-sided crystals that grow out of one root.</summary>
    private static ArrayMesh Crystals(ArrayMesh mesh, TreeSort its, Random random)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        int count = 4 + random.Next(4);
        for (int i = 0; i < count; i++)
        {
            float turn = i * 2.4f, tall = i == 0 ? MathF.Max(Trunk + 0.4f, its.High + 1f) : its.High * (0.35f + random.NextSingle() * 0.5f), thick = i == 0 ? Prop.TrunkRadius * 1.25f : 0.2f + random.NextSingle() * 0.2f;
            // The smaller ones only lean out above where people walk past.
            var foot = i == 0 ? new Vector3(0, -0.5f, 0) : Around(turn, 0.1f, 0.8f + i * 0.45f);
            var up = i == 0 ? Vector3.Up : new Vector3(MathF.Cos(turn) * 0.8f, 1f, MathF.Sin(turn) * 0.8f).Normalized();
            var side = up.Cross(MathF.Abs(up.X) > 0.9f ? Vector3.Forward : Vector3.Right).Normalized();
            var other = side.Cross(up);
            Vector3 Corner(int k, float along, float wide) => foot + up * along + (side * MathF.Cos(k * MathF.Tau / 6f) + other * MathF.Sin(k * MathF.Tau / 6f)) * wide;
            for (int k = 0; k < 6; k++)
            {
                void Face(Vector3 a, Vector3 b, Vector3 c)
                {
                    var normal = (c - a).Cross(b - a).Normalized();
                    if (normal.Dot((a + b + c) / 3f - foot - up * ((a + b + c) / 3f - foot).Dot(up)) < 0f)
                        (b, c, normal) = (c, b, -normal);
                    foreach (var at in new[] { a, b, c })
                    {
                        tool.SetNormal(normal);
                        tool.AddVertex(at);
                    }
                }
                Vector3 a = Corner(k, 0f, thick * 0.8f), b = Corner(k + 1, 0f, thick * 0.8f), c = Corner(k, tall * 0.8f, thick), d = Corner(k + 1, tall * 0.8f, thick);
                Face(a, b, c);
                Face(b, d, c);
                Face(c, d, foot + up * tall);
            }
        }
        Look.Commit(tool, mesh);
        mesh.SurfaceSetMaterial(0, Skin(its, 0.45f));
        return mesh;
    }
}
