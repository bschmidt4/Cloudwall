using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.People;
using Cloudwall.Shared.Items;
using Godot;
using static Cloudwall.Game.Client.Art.Handmade;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Hats and helmets that are only found, built from what makes each one different. All are built around the same band, which lies at a height of 0 around the
/// origin and looks along -Z, and all leave room for the same skull above it. So <see cref="Hats"/> can fit any of them to any head.
/// </summary>
public static class Headgear
{
    private const float Wide = 0.1f, Deep = 0.122f;
    /// <summary>How high the top of the skull is above the band.</summary>
    private const float Skull = 0.1f;

    public static Hats.Kind Fits(in Shared.Items.Find f) => new(0f, Wide, Deep, 0f, Skull, f.Form switch { BladeForm.Crown => 0.25f, BladeForm.Hood => 0.23f, _ when f.ShowsHair => 0.225f, _ => 0.205f }, f.ShowsHair, f.ShowsBeard);

    private static float Share(byte v) => v / 255f;

    private static readonly Dictionary<Stuff, Texture2D> Cloths = [];

    internal static Material Sewn(Stuff cloth, Color color, float glow) => Cloudwall.Game.Client.Scenery.Look.Material("stuff", ("picture", Cloth(cloth)), ("color", color), ("often", cloth == Stuff.Straw ? 11f : 8f), ("glow", glow));

    /// <summary>Nearly white, so that a cloth shows by its color, with what tells it apart: threads, plaits, grain or hair.</summary>
    internal static Texture2D Cloth(Stuff cloth)
    {
        if (Cloths.TryGetValue(cloth, out var known))
            return known;
        const int side = 64;
        var dice = new Shared.World.Dice((uint)cloth * 77 + 5);
        var rough = new float[side, side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                rough[x, y] = dice.Between(0f, 1f);
        // Smeared out along each side by so many points
        float Smooth(int x, int y, int wide, int high)
        {
            float sum = 0f;
            for (int v = 0; v < high; v++)
                for (int u = 0; u < wide; u++)
                    sum += rough[(x + u) % side, (y + v) % side];
            return (sum / (wide * high) - 0.5f) * Mathf.Sqrt(wide * high);
        }
        var image = Image.CreateEmpty(side, side, false, Image.Format.Rgb8);
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float shade;
                switch (cloth)
                {
                    case Stuff.Straw:
                        // Plaited: every other square runs the other way.
                        bool across = (x / 8 + y / 8) % 2 == 0;
                        int within = (across ? y : x) % 8;
                        shade = 0.74f + 0.24f * Mathf.Sin((within + 0.5f) / 8f * Mathf.Pi) + 0.05f * (across ? Smooth(x, y, 6, 1) : Smooth(x, y, 1, 6));
                        break;
                    case Stuff.Linen or Stuff.CloudSilk:
                        shade = 0.9f + 0.05f * Smooth(x, y, 12, 1) + 0.05f * Smooth(x, y, 1, 12);
                        break;
                    case Stuff.Leather or Stuff.StormHide:
                        shade = 0.87f + 0.09f * Smooth(x, y, 9, 9) + 0.06f * Smooth(x, y, 2, 2);
                        break;
                    case Stuff.Fur or Stuff.MoonWool:
                        shade = 0.8f + 0.17f * Smooth(x, y, 2, 14) + 0.04f * Smooth(x, y, 1, 3);
                        break;
                    default:
                        shade = 0.89f + 0.06f * Smooth(x, y, 3, 3) + 0.04f * Smooth(x, y, 8, 8);
                        break;
                }
                shade = Mathf.Clamp(shade, 0.45f, 1f);
                image.SetPixel(x, y, new Color(shade, shade, shade));
            }
        image.GenerateMipmaps();
        return Cloths[cloth] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>A place at this angle from the front, this many bands from the middle, and this many meters further out.</summary>
    private static Vector3 At(float angle, float bands, float y, float further = 0f)
    {
        var way = new Vector3(Mathf.Sin(angle) * Wide * bands, 0f, -Mathf.Cos(angle) * Deep * bands);
        return way + (further != 0f ? Out(angle) * further : default) + new Vector3(0f, y, 0f);
    }

    private static Vector3 Out(float angle) => new Vector3(Mathf.Sin(angle) * Wide, 0f, -Mathf.Cos(angle) * Deep).Normalized();

    /// <summary>How many bands wide the skull is at a height, with a little room around it. Nothing may be narrower.</summary>
    private static float Room(float y) => y <= 0f ? 1f : y >= Skull ? 0f : 1.03f * Mathf.Pow(1f - Mathf.Pow(y / Skull, 2.5f), 0.4f);

    /// <summary>A sheet with two sides and a rim, through rows of points.</summary>
    /// <param name="rows">How many, and how many points are in each.</param>
    /// <param name="around">Whether the last point of a row meets the first.</param>
    /// <param name="outward">Roughly which way its outside faces at a point.</param>
    internal static ArrayMesh Sheet(int rows, int count, bool around, float thick, Func<int, int, Vector3> at, Func<Vector3, Vector3> outward)
    {
        var points = new Vector3[rows, count];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < count; c++)
                points[r, c] = at(r, c);
        var normals = new Vector3[rows, count];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < count; c++)
            {
                Vector3 before = around ? points[r, (c + count - 1) % count] : points[r, Math.Max(0, c - 1)], after = around ? points[r, (c + 1) % count] : points[r, Math.Min(count - 1, c + 1)];
                var normal = (after - before).Cross(points[Math.Min(rows - 1, r + 1), c] - points[Math.Max(0, r - 1), c]);
                var way = outward(points[r, c]);
                // Where all points of a row meet, at the very top
                if (normal.LengthSquared() < 1e-13f)
                    normal = way;
                normals[r, c] = (normal.Dot(way) < 0f ? -normal : normal).Normalized();
            }
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
        {
            var flat = (c - a).Cross(b - a);
            if (flat.LengthSquared() < 1e-14f)
                return;
            if (flat.Dot(na + nb + nc) < 0f)
                (b, c, nb, nc) = (c, b, nc, nb);
            foreach (var (p, n) in new[] { (a, na), (b, nb), (c, nc) })
            {
                tool.SetNormal(n);
                tool.SetUV(Vector2.Zero);
                tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
                tool.AddVertex(p);
            }
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
        {
            Face(a, b, c, na, nb, nc);
            Face(a, c, d, na, nc, nd);
        }
        Vector3 Inner(int r, int c) => points[r, c] - normals[r, c] * thick;
        void Rim(int r, int c, int r2, int c2, Vector3 way) => Quad(points[r, c], points[r2, c2], Inner(r2, c2), Inner(r, c), way, way, way, way);
        for (int c = 0; c < (around ? count : count - 1); c++)
        {
            int n = (c + 1) % count;
            for (int r = 0; r + 1 < rows; r++)
            {
                Quad(points[r, c], points[r, n], points[r + 1, n], points[r + 1, c], normals[r, c], normals[r, n], normals[r + 1, n], normals[r + 1, c]);
                Quad(Inner(r, c), Inner(r, n), Inner(r + 1, n), Inner(r + 1, c), -normals[r, c], -normals[r, n], -normals[r + 1, n], -normals[r + 1, c]);
            }
            Rim(0, c, 0, n, (points[0, c] - points[1, c]).Normalized());
            Rim(rows - 1, c, rows - 1, n, (points[rows - 1, c] - points[rows - 2, c]).Normalized());
        }
        if (!around)
            for (int r = 0; r + 1 < rows; r++)
            {
                Rim(r, 0, r + 1, 0, (points[r, 0] - points[r, 1]).Normalized());
                Rim(r, count - 1, r + 1, count - 1, (points[r, count - 1] - points[r, count - 2]).Normalized());
            }
        tool.Index();
        return tool.Commit();
    }

    /// <summary>Puts one hat together.</summary>
    private sealed class Hatter
    {
        private const int Sides = 28;
        private readonly Shared.Items.Find _f;
        public readonly Kit Kit = new();
        public readonly Material Body, Trim, Lining, Fur;

        public Hatter(in Shared.Items.Find find)
        {
            var f = _f = find;
            // A ribbon can't be seen on a hat of its own color.
            var trim = Blades.ColorOf(f.Trim == f.Wrap ? (f with { Trim = (byte)(f.Trim + 5) }).TrimColor : f.TrimColor);
            Color plain = Blades.ColorOf(f.Of.Color), own = Painted.Pigment(f.Hard ? plain : plain.Lerp(Blades.ColorOf(f.WrapColor), f.Dyed ? 0.85f : 0.35f)), second = Painted.Beside(own, trim);
            Body = f.Form == BladeForm.Coif ? Painted.Mail(own) : f.Hard ? Painted.Metal(own, f.Of.Glow) : Painted.Cloth(own, f.Of.Glow);
            Trim = f.Hard ? Painted.Metal(second) : Painted.Cloth(second);
            Lining = f.Hard ? Painted.Cloth(f.Form == BladeForm.Plumed ? Painted.Pigment(Blades.ColorOf(f.WrapColor)) : Painted.Strap(own)) : Trim;
            Fur = Painted.Cloth(own.Lerp(new Color("b09a78"), 0.45f));
        }

        private float Angle(int side) => side * Mathf.Tau / Sides;

        /// <summary>The part above the band: from there up along a line, closed at the top.</summary>
        /// <param name="line">For 0 to 1 how many bands wide it is, and how high.</param>
        /// <param name="change">Moves a point of it: the angle, how far up the line it is, and where it is.</param>
        public void Crown(Func<float, (float Bands, float Y)> line, Func<float, float, Vector3, Vector3>? change = null, int rows = 13, float thick = 0.004f, Material? of = null) =>
            Kit.Add(Sheet(rows, Sides, true, thick, (r, c) =>
            {
                float t = r / (rows - 1f), a = Angle(c);
                var (bands, y) = line(t);
                var plain = At(a, r == rows - 1 ? 0f : Mathf.Max(bands, Room(y)), y);
                return change?.Invoke(a, t, plain) ?? plain;
            }, p => p - new Vector3(0f, -0.02f, 0f)), of ?? Body);

        /// <summary>A line that goes up like a dome.</summary>
        /// <param name="full">2 is round, and more is boxier.</param>
        public static Func<float, (float, float)> Dome(float high, float full = 2.4f, float wide = 1f) => t =>
        {
            float up = Mathf.Sin(t * Mathf.Pi / 2f);
            return (wide * Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(up, full)), 1f / full), high * up);
        };

        /// <summary>A strip around the outside, such as a ribbon or a band of metal.</summary>
        public void Band(float low, float high, float bands, Material of, float thick = 0.004f, float further = 0.003f) =>
            Kit.Add(Sheet(2, Sides, true, thick, (r, c) => At(Angle(c), bands, r == 0 ? low : high, further), p => new Vector3(p.X, 0f, p.Z)), of);

        /// <summary>What holds the plates of a helmet together.</summary>
        public void Rivets(float bands, float y)
        {
            for (int i = 0; i < 14; i++)
                Kit.Add(Handmade.Ball(0.0048f, sides: 6), Body, At((i + 0.5f) * Mathf.Tau / 14f, bands, y, 0.0025f));
        }

        /// <summary>A brim, bent in one of six ways.</summary>
        public void Brim(float wide, int way, Material of, float bend, Func<float, float>? wider = null, float low = 0f, float thick = 0.004f, float steeper = 0f)
        {
            const int rows = 6;
            Kit.Add(Sheet(rows, Sides * 2, true, thick, (r, c) =>
            {
                float t = r / (rows - 1f), a = Angle(c) / 2f, front = Mathf.Cos(a), aside = Mathf.Sin(a) * Mathf.Sin(a), w = wide * (wider?.Invoke(a) ?? 1f);
                (float up, float out_) = way switch
                {
                    // Turned up at the sides
                    1 => (aside * aside * (0.6f + 0.5f * bend) * t * t - 0.12f * (1f - aside) * t, 1f - 0.35f * aside * aside * t),
                    // Hanging
                    2 => (-(0.25f + 0.3f * bend) * Mathf.Pow(t, 1.6f), 1f),
                    // Three corners
                    3 => ((0.5f - 0.5f * Mathf.Cos(3f * a)) * (0.75f + 0.25f * bend) * t, 1f - 0.5f * (0.5f - 0.5f * Mathf.Cos(3f * a)) * t),
                    // Turned up in front
                    4 => (front > 0f ? front * front * (0.7f + 0.3f * bend) * t : 0.14f * -front * -t, front > 0f ? 1f - 0.45f * front * front * t : 1f),
                    // In waves
                    5 => (Mathf.Sin(6f * a) * (0.1f + 0.12f * bend) * t * t - 0.08f * t, 1f),
                    _ => (-(0.06f + 0.1f * bend) * t * t, 1f),
                };
                return At(a, 1f, low + w * (up - steeper * t), w * out_ * t);
            }, _ => Vector3.Up), of);
        }

        public void Ball(Vector3 at, float radius, Material of, float flat = 1f) => Kit.Add(Handmade.Ball(radius), of, at, scale: new Vector3(1f, flat, 1f));

        /// <summary>Something thin and tapered from one point to another.</summary>
        public void Between(Vector3 a, Vector3 b, float radius, float top, Material of, int sides = 7)
        {
            Vector3 way = b - a, up = way.Normalized(), aside = up.Cross(Mathf.Abs(up.X) > 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            Kit.Add(Rod(radius, way.Length() * 1.06f, top, sides), of, new Transform3D(new Basis(aside, up, aside.Cross(up)), (a + b) / 2f));
        }

        /// <summary>A line of thinning pieces, such as a horn.</summary>
        public void Horn(Func<float, Vector3> at, float thick, int steps, Material of, Material? tip = null, float end = 0.002f)
        {
            for (int i = 0; i < steps; i++)
            {
                float t = i / (float)steps, next = (i + 1f) / steps;
                Between(at(t), at(next), Mathf.Lerp(thick, end, t), Mathf.Lerp(thick, end, next), tip != null && i >= steps - 2 ? tip : of);
            }
        }

        /// <summary>A feather, or anything else that is long and thin, from a point along a way.</summary>
        public void Feather(Vector3 from, Vector3 way, float length, float half, Material of, float bow = 0.25f)
        {
            Vector3 ahead = -way.Normalized(), aside = Vector3.Up.Cross(ahead).LengthSquared() < 0.01f ? Vector3.Right : Vector3.Up.Cross(ahead).Normalized();
            Kit.Add(Blades.Strip(7, t => (t, 0.25f + 0.75f * Mathf.Sin(Mathf.Pow(t, 0.7f) * Mathf.Pi), 0.25f + 0.75f * Mathf.Sin(Mathf.Pow(t, 0.7f) * Mathf.Pi), bow * length * t * t), length, half, 0.0035f), of,
                new Transform3D(new Basis(aside, ahead.Cross(aside), ahead), from));
        }

        /// <summary>What is fixed to the outside, a little above the band.</summary>
        /// <param name="bands">How many bands from the middle that is.</param>
        public void Ornaments(float bands, float y)
        {
            float side = _f.Second % 2 == 0 ? 1.9f : -1.9f;
            var on = At(side, bands, y, 0.004f);
            // Most have nothing.
            if (_f.Ornament != 1)
                return;
            for (int i = 0; i <= _f.First % 2; i++)
                Feather(on, new Vector3(Mathf.Sign(side) * (0.25f + 0.25f * i), 1f - 0.25f * i, 0.75f), 0.15f - 0.02f * i, 0.013f, i == 0 ? Fur : Trim);
            Ball(on, 0.009f, Trim);
        }

        /// <summary>What sits on the very top.</summary>
        public void Top(Vector3 at)
        {
            switch (_f.Pommel)
            {
                case 1:
                    Ball(at, 0.013f, Trim);
                    break;
                case 2 when _f.Hard:
                    Ball(at + Vector3.Up * 0.012f, 0.02f, Trim);
                    break;
                case 2:
                    Ball(at + Vector3.Up * 0.018f, 0.03f, Trim);
                    break;
                case 3:
                    if (_f.Hard)
                        Between(at - Vector3.Up * 0.01f, at + Vector3.Up * 0.075f, 0.016f, 0.002f, Trim);
                    else
                        // A little stalk
                        Horn(t => at + new Vector3(0.012f * t * t, 0.034f * t - 0.006f, 0.008f * t), 0.007f, 3, Trim, end: 0.005f);
                    break;
                case 4 when _f.Hard:
                    // A plume that falls to the back
                    Between(at - Vector3.Up * 0.01f, at + Vector3.Up * 0.035f, 0.01f, 0.008f, Trim);
                    for (int i = 0; i < 5; i++)
                        Feather(at + Vector3.Up * 0.03f, new Vector3((i - 2) * 0.22f, 1f - 0.12f * Math.Abs(i - 2), 0.8f), 0.17f, 0.02f, Lining, -0.45f);
                    break;
                case 4:
                    // A tassel on a cord
                    var hangs = at + (_f.Form == BladeForm.PointedHat ? new Vector3(0.022f, -0.03f, 0.014f) : new Vector3(0.045f, 0.004f, 0.03f));
                    Between(at, hangs, 0.004f, 0.004f, Trim, 5);
                    Between(hangs, hangs + new Vector3(0.012f, -0.02f, 0.008f), 0.006f, 0.013f, Trim, 6);
                    break;
            }
        }

        /// <summary>A helmet below its band, open in front.</summary>
        /// <param name="open">Half of the opening, in radians, for 0 at the band to 1 at the bottom.</param>
        public void Below(float from, float to, Func<float, float> open, Func<float, float> bands, float thick = 0.005f, Material? of = null, Func<float, float, float>? bulge = null)
        {
            const int rows = 6;
            Kit.Add(Sheet(rows, Sides, false, thick, (r, c) =>
            {
                float t = r / (rows - 1f), edge = open(t), a = Mathf.Lerp(edge, Mathf.Tau - edge, c / (Sides - 1f));
                return At(a, bands(t) * (1f + (bulge?.Invoke(a, t) ?? 0f)), Mathf.Lerp(from, to, t));
            }, p => new Vector3(p.X, 0f, p.Z)), of ?? Body);
        }
    }

    public static ArrayMesh Build(in Shared.Items.Find find)
    {
        var f = find;
        var m = new Hatter(f);
        float tall = f.Tall, bend = Share(f.Bend), wide = Share(f.Width);
        // How far aside something leans, once it is above the skull
        float Leans(float y, float high) => high <= Skull + 0.01f || y <= Skull ? 0f : Mathf.Pow((y - Skull) / (high - Skull), 1.6f);
        float turn = Share(f.First) * 25f - 1.5f;
        switch (f.Form)
        {
            case BladeForm.SoftCap:
                m.Crown(Hatter.Dome(tall), (a, t, p) => p with { X = p.X * (1f + 0.02f * Mathf.Abs(Mathf.Cos(3f * a)) * Mathf.Sin(t * Mathf.Pi)), Z = p.Z * (1f + 0.02f * Mathf.Abs(Mathf.Cos(3f * a)) * Mathf.Sin(t * Mathf.Pi)) });
                if (f.Grip == 1 || f.Stuff == Stuff.Fur)
                    // Rolled up
                    for (int i = 0; i < 28; i++)
                        m.Between(At(i * Mathf.Tau / 28f, 1f, 0.012f, 0.008f), At((i + 1) * Mathf.Tau / 28f, 1f, 0.012f, 0.008f), 0.019f, 0.019f, m.Body, 6);
                else
                    m.Band(0f, 0.022f, 1.01f, m.Trim);
                if (f.Grip == 2)
                    // Flaps over the ears
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                        m.Kit.Add(Sheet(6, 7, false, 0.005f, (r, c) => At(side * (1.75f + (c / 3f - 1f) * 0.42f * Mathf.Sqrt(1f - 0.8f * r * r / 25f)), 1.06f + 0.05f * r / 5f, 0.012f - 0.018f * r), p => new Vector3(p.X, 0f, p.Z)), m.Body);
                if (f.Grip == 3)
                    // A visor
                    m.Kit.Add(Sheet(4, 13, false, 0.005f, (r, c) =>
                    {
                        float a = (c / 6f - 1f) * 1.05f, t = r / 3f;
                        return At(a, 1f, 0.004f - 0.018f * t * t, (0.045f + 0.025f * wide) * t * Mathf.Sqrt(Mathf.Max(0.02f, 1f - a * a / 1.12f)));
                    }, _ => Vector3.Up), m.Trim);
                m.Ornaments(1.04f, 0.034f);
                m.Top(new Vector3(0f, tall, 0f));
                break;
            case BladeForm.WideHat:
                // The top is dented, flat or round.
                m.Crown(Hatter.Dome(tall, f.Grip == 2 ? 7f : f.Grip == 3 ? 2.2f : 3.4f), (a, t, p) => f.Grip is 0 or 1 && p.Y > Skull * 0.8f ? p with { Y = Mathf.Max(Skull * 0.8f, p.Y - 0.026f * Mathf.Exp(-p.X * p.X / 0.0007f) * (f.Grip == 0 ? 1f : Mathf.Clamp(0.5f - p.Z * 8f, 0f, 1f))) } : p);
                m.Brim(f.Brim, f.Guard, m.Body, bend);
                m.Band(0.002f, 0.026f, 1.01f, m.Trim);
                m.Ornaments(1.05f, 0.016f);
                break;
            case BladeForm.PointedHat:
                var tip = new Vector3(Mathf.Sin(turn), 0f, Mathf.Abs(Mathf.Cos(turn))) * 0.13f * bend;
                Vector3 Tipped(float y) => tip * Leans(y, tall) - Vector3.Up * 0.05f * bend * Leans(y, tall) * Leans(y, tall);
                m.Crown(t => (Mathf.Pow(1f - t, 0.9f), tall * t), (a, t, p) => p + Tipped(p.Y) + (f.Grip > 1 ? Out(a) * 0.005f * Mathf.Sin(t * 22f) * (1f - t) : default), 17);
                m.Brim(f.Brim, f.Guard is 3 or 4 ? 0 : f.Guard, m.Body, bend);
                m.Band(0.002f, 0.024f, 1.01f, m.Trim);
                m.Ornaments(1.05f, 0.015f);
                m.Top(new Vector3(0f, tall, 0f) + Tipped(tall));
                break;
            case BladeForm.TallHat:
                float flare = -0.28f + 0.42f * bend;
                m.Crown(t => t < 0.7f ? (1f + flare * t / 0.7f, tall * t / 0.7f) : ((1f + flare) * (1f - (t - 0.7f) / 0.3f), tall + 0.002f), (_, _, p) => p with { X = p.X + 0.03f * Leans(p.Y, tall) * Mathf.Sin(turn) }, 15);
                m.Brim(f.Brim, f.Guard is 3 or 4 ? 1 : f.Guard, m.Body, bend);
                m.Band(0.002f, 0.024f + 0.02f * wide, 1.01f, m.Trim);
                m.Ornaments(1.05f, 0.02f);
                if (f.Pommel is 1 or 4)
                    m.Top(new Vector3(0.03f * Mathf.Sin(turn), tall + 0.002f, 0f));
                break;
            case BladeForm.HeadWrap:
                float coils = 3f + f.Grip;
                m.Crown(t =>
                {
                    var (bands, y) = Hatter.Dome(tall, 2.6f)(t);
                    return (bands * (1.04f + (0.16f + 0.16f * wide) * Mathf.Sin(Mathf.Min(1f, t * 1.4f) * Mathf.Pi)), y);
                }, (a, t, p) => p + Out(a) * 0.011f * Mathf.Abs(Mathf.Sin(t * coils * Mathf.Pi + a)) * (1f - t * t * t), 25);
                // Its end hangs down at the back.
                if (f.Guard % 2 == 0)
                    m.Kit.Add(Sheet(6, 4, false, 0.004f, (r, c) => At(Mathf.Pi + (c / 1.5f - 1f) * (0.16f + 0.03f * r), 1.14f + 0.03f * r, 0.035f - 0.032f * r), p => new Vector3(p.X, 0f, p.Z)), m.Body);
                m.Band(0f, 0.012f, 1.02f, m.Trim);
                m.Ornaments(1.17f, 0.04f);
                if (f.Pommel == 1)
                    m.Top(new Vector3(0f, tall, 0f));
                break;
            case BladeForm.Hood:
                float peak = 0.015f + 0.05f * bend;
                // Close around the neck, and wider again on the shoulders
                static float Falls(float t) => 1.1f + 0.1f * Mathf.Sin(Mathf.Min(1f, t * 1.2f) * Mathf.Pi) - 0.08f * t + 0.22f * Mathf.Pow(t, 6f);
                m.Crown(Hatter.Dome(tall, 2.1f, 1.1f), (_, _, p) => p + new Vector3(0f, 0f, peak * Mathf.Pow(p.Y / tall, 4f)), 17);
                m.Below(0f, -f.Drop, t => 0.95f - 0.25f * t, Falls, 0.006f);
                // Its seam is folded over.
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    for (int i = 0; i < 5; i++)
                    {
                        Vector3 Seam(float t) => At(side * (0.95f - 0.25f * t), Falls(t), -f.Drop * t);
                        m.Between(Seam(i / 5f), Seam((i + 1) / 5f), 0.0075f, 0.0075f, m.Trim, 6);
                    }
                for (int i = -4; i < 4; i++)
                    m.Between(At(i * 0.95f / 4f, 1.1f, 0f), At((i + 1) * 0.95f / 4f, 1.1f, 0f), 0.0075f, 0.0075f, m.Trim, 6);
                m.Ornaments(1.12f, 0.02f);
                break;
            case BladeForm.FurHat:
                // A soft crown out of a thick roll of fur, with flaps for the ears
                m.Crown(Hatter.Dome(tall, 2.8f, 1.02f));
                m.Kit.Add(Sheet(9, 40, true, 0.004f, (r, c) => At(c * Mathf.Tau / 40f, 1f, 0.058f - 0.076f * r / 8f, 0.003f + (0.022f + 0.008f * wide) * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(r / 8f * Mathf.Pi)), 0.6f)), p => new Vector3(p.X, 0f, p.Z)), m.Fur);
                if (f.Grip % 2 == 0)
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                        m.Kit.Add(Sheet(7, 9, false, 0.012f, (r, c) => At(side * (1.75f + (c / 4f - 1f) * 0.5f * Mathf.Sqrt(1f - 0.8f * r * r / 36f)), 1.1f + 0.06f * r / 6f, 0.012f - 0.02f * r), p => new Vector3(p.X, 0f, p.Z)), m.Fur);
                m.Top(new Vector3(0f, tall, 0f));
                break;
            case BladeForm.ConeHat:
                // One slope from its tip to its rim, held by a band around the head
                float rim = 1f + f.Brim / Wide;
                m.Crown(t => (rim * Mathf.Pow(1f - t, 1f - 0.18f * bend), -0.03f + (tall + 0.03f) * t), rows: 17, thick: 0.005f);
                m.Band(-0.002f, 0.016f, 1f, m.Trim, 0.003f, 0.001f);
                m.Kit.Add(new TorusMesh { InnerRadius = 0.985f, OuterRadius = 1.015f, Rings = 40, RingSegments = 6 }, m.Trim, new Vector3(0f, -0.031f, 0f), scale: new Vector3(Wide * rim, 0.2f, Deep * rim));
                if (f.Pommel == 1)
                    m.Ball(new Vector3(0f, tall, 0f), 0.011f, m.Trim);
                break;
            case BladeForm.PetalHat:
                int petals = 5 + f.Guard;
                float Petal(float a, float shift) => 0.45f + 0.55f * Mathf.Sqrt(Mathf.Abs(Mathf.Sin((a + shift) * petals / 2f)));
                m.Brim(f.Brim, bend > 0.5f ? 2 : 0, m.Body, bend, a => Petal(a, 0f));
                m.Brim(f.Brim * 0.72f, 0, m.Trim, 0f, a => Petal(a, Mathf.Pi / petals), 0.006f, steeper: -0.35f);
                m.Crown(Hatter.Dome(tall, 2.6f), (a, t, p) => p + Out(a) * 0.006f * Mathf.Abs(Mathf.Cos(petals * a / 2f)) * Mathf.Sin(t * Mathf.Pi));
                m.Ornaments(1.05f, 0.03f);
                // Its stem
                var stalk = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn)) * 0.05f;
                m.Horn(t => new Vector3(0f, tall - 0.006f + 0.06f * t, 0f) + stalk * t * t, 0.012f, 5, m.Trim, end: 0.005f);
                break;
            case BladeForm.Crown:
                int points = 5 + f.Guard;
                int sides = points * 12;
                m.Kit.Add(Sheet(4, sides, true, 0.005f, (r, c) =>
                {
                    float a = c * Mathf.Tau / sides, saw = 1f - Mathf.Abs(Mathf.PosMod(a * points / Mathf.Tau + 0.5f, 1f) * 2f - 1f), top = 0.026f + (f.Tall - 0.026f) * (f.Grip % 2 == 0 ? saw : Mathf.Pow(saw, 2.2f));
                    float y = r / 3f * top;
                    return At(a, 1.04f, y, y * (0.1f + 0.35f * bend));
                }, p => new Vector3(p.X, 0f, p.Z)), m.Body);
                m.Band(-0.002f, 0.009f, 1.04f, m.Trim, 0.006f);
                if (f.Pommel > 1)
                    for (int i = 0; i < points; i++)
                        m.Ball(At(i * Mathf.Tau / points, 1.04f, f.Tall, f.Tall * (0.1f + 0.35f * bend) - 0.002f), 0.008f, m.Trim);
                m.Ornaments(1.06f, 0.019f);
                break;
            case BladeForm.KettleHelm:
                m.Crown(Hatter.Dome(tall, 2.2f + 1.2f * wide), Ridge(0.007f), of: m.Body, thick: 0.005f);
                m.Brim(f.Brim, f.Guard is 1 or 5 ? 1 : 2, m.Body, bend * 0.6f, thick: 0.005f);
                m.Band(0f, 0.014f, 1.01f, m.Trim);
                m.Rivets(1.03f, 0.007f);
                m.Ornaments(1.05f, 0.026f);
                m.Top(new Vector3(0f, tall, 0f));
                break;
            case BladeForm.GreatHelm:
                // A bucket: flat above, narrower below, with a cross of thicker metal in front
                float Bucket(float t) => 1.1f + 0.02f * Mathf.Sin(t * Mathf.Pi) - (0.03f + 0.06f * bend) * t;
                m.Crown(Hatter.Dome(tall, f.Guard % 2 == 0 ? 7f : 3.2f, 1.1f), of: m.Body, thick: 0.005f);
                m.Below(0.001f, -0.027f, _ => 0f, _ => 1.1f);
                m.Below(-0.026f, -0.045f, _ => 0.85f, _ => 1.1f);
                m.Below(-0.044f, -f.Drop, _ => 0f, Bucket, bulge: (a, t) => 0.09f * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(a)), 8f) * t);
                m.Band(-0.027f, -0.018f, 1.105f, m.Trim);
                m.Band(-0.054f, -0.045f, 1.105f, m.Trim);
                Vector3 Nose(float y) => (y + 0.044f) / (0.044f - f.Drop) is var t && t > 0f ? At(0f, Bucket(t) * (1f + 0.09f * t), y) : At(0f, 1.1f, y);
                for (int i = 0; i < 6; i++)
                    m.Between(Nose(Mathf.Lerp(0.03f, -f.Drop * 0.88f, i / 6f)), Nose(Mathf.Lerp(0.03f, -f.Drop * 0.88f, (i + 1) / 6f)), 0.0075f, 0.0075f, m.Trim, 5);
                for (int i = 0; i < 4; i++)
                    foreach (float side in f.Grip % 2 == 0 ? (ReadOnlySpan<float>)[-1f, 1f] : [1f])
                        for (int k = 0; k < 2; k++)
                            m.Ball(At(side * (0.36f + 0.16f * i), Bucket(0.4f) + 0.012f, -0.082f - 0.022f * k), 0.0048f, m.Lining);
                break;
            case BladeForm.Sallet:
                // Smooth, and drawn out over the neck
                m.Crown(Hatter.Dome(tall, 2.3f, 1.05f), Ridge(0.006f), of: m.Body, thick: 0.005f);
                m.Below(0.001f, -f.Drop, t => 0.75f + 0.95f * t, t => 1.05f + 0.06f * t, bulge: (a, t) => (0.3f + 0.35f * bend) * t * t * Mathf.Pow(Mathf.Max(0f, -Mathf.Cos(a)), 2f));
                // A short peak over the eyes
                m.Kit.Add(Sheet(4, 13, false, 0.005f, (r, c) =>
                {
                    float a = (c / 6f - 1f) * 0.95f, t = r / 3f;
                    return At(a, 1.05f, 0.006f - 0.012f * t, f.Brim * t * Mathf.Sqrt(Mathf.Max(0.02f, 1f - a * a / 0.92f)));
                }, _ => Vector3.Up), m.Trim);
                m.Band(0.001f, 0.012f, 1.06f, m.Trim);
                m.Ornaments(1.08f, 0.026f);
                break;
            case BladeForm.Coif:
                // Mail around head and neck that lies on the shoulders
                static float Lies(float t) => 1.07f + 0.05f * Mathf.Sin(t * Mathf.Pi) - 0.06f * t + 0.3f * Mathf.Pow(t, 5f);
                m.Crown(Hatter.Dome(tall, 2.2f, 1.07f), rows: 15);
                m.Below(0f, -f.Drop, t => 0.82f * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(t / 0.74f, 3f))), Lies, 0.006f);
                if (f.Guard % 2 == 0)
                    m.Band(0.004f, 0.022f, 1.08f, m.Lining, 0.005f);
                break;
            case BladeForm.Mask:
                // A face with holes to look through, held by a ribbon
                float Face(float a, float y) => 1.1f + 0.16f * Mathf.Exp(-a * a / 0.018f) * Mathf.Clamp((0.01f - y) / 0.075f, 0f, 1f) * (y < -0.09f ? Mathf.Max(0f, 1f + (y + 0.09f) / 0.02f) : 1f);
                void Piece(float left, float right, float high, float low, int across) => m.Kit.Add(Sheet(6, across, false, 0.005f, (r, c) =>
                {
                    float a = Mathf.Lerp(left, right, c / (across - 1f)), end = Mathf.Lerp(high, low, r / 5f);
                    // Round below and above
                    float y = end < -0.05f ? end * (1f - 0.42f * a * a / 1.2f) : end > 0.02f ? end * (1f + (0.3f + 0.5f * bend) * a * a) : end;
                    return At(a, Face(a, y), y);
                }, p => new Vector3(p.X, 0f, p.Z)), m.Body);
                Piece(-1.05f, 1.05f, 0.04f, -0.021f, 25);
                Piece(-0.17f, 0.17f, -0.02f, -0.046f, 9);
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    Piece(side * 0.62f, side * 1.05f, -0.02f, -0.046f, 7);
                Piece(-1.05f, 1.05f, -0.045f, -f.Drop, 25);
                // Brows, and a mouth that says little
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                {
                    m.Between(At(side * 0.18f, 1.13f, -0.012f), At(side * 0.66f, 1.12f, -0.012f + 0.016f * (bend * 2f - 1f)), 0.0055f, 0.003f, m.Trim, 6);
                    m.Between(At(0f, 1.12f, -0.105f), At(side * 0.26f, 1.115f, -0.105f + 0.012f * (wide * 2f - 1f)), 0.004f, 0.002f, m.Trim, 6);
                    if (f.Guard >= 3)
                        m.Horn(t => At(side * 0.62f, 1.1f, 0.05f) + new Vector3(side * 0.03f * Mathf.Sin(t * 2f), 0.09f * t, -0.03f * Mathf.Sin(t * 3f)), 0.012f, 6, m.Trim);
                }
                m.Band(0.002f, 0.012f, 1.05f, m.Lining, 0.003f);
                break;
            case BladeForm.ClosedHelm:
                float Jaw(float t) => 1.06f + 0.06f * Mathf.Sin(t * Mathf.Pi) - 0.06f * t;
                // Some have a beak in front.
                float Beak(float a, float t) => (f.Guard % 3) * 0.13f * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(a)), 6f) * Mathf.Sin(Mathf.Min(1f, t * 1.3f) * Mathf.Pi * 0.8f);
                m.Crown(Hatter.Dome(tall, 2.2f + 1.6f * wide, 1.06f), Ridge(0.01f), of: m.Body, thick: 0.005f);
                m.Below(0.001f, -0.027f, _ => 0f, _ => 1.06f);
                // What they see through
                m.Below(-0.026f, -0.047f, _ => 0.95f, _ => 1.06f);
                m.Below(-0.046f, -f.Drop, _ => 0f, Jaw, bulge: Beak);
                m.Band(-0.027f, -0.02f, 1.065f, m.Trim);
                m.Band(-0.053f, -0.046f, 1.065f, m.Trim);
                m.Rivets(1.06f, -0.012f);
                // And breathe through
                for (int i = 0; i < 3 + f.Grip; i++)
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    {
                        float a = side * (0.42f + 0.17f * i);
                        float Far(float y) => Jaw((y - 0.046f) / (f.Drop - 0.046f)) * (1f + Beak(a, (y - 0.046f) / (f.Drop - 0.046f)));
                        m.Between(At(a, Far(0.075f), -0.075f, 0.001f), At(a, Far(0.115f), -0.115f, 0.001f), 0.0042f, 0.0042f, m.Lining, 5);
                    }
                m.Ornaments(1.09f, 0.022f);
                m.Top(new Vector3(0f, tall, 0f));
                break;
            default:
                m.Crown(Hatter.Dome(tall, 2.2f + 1.2f * wide, 1.04f), Ridge(0.009f), of: m.Body, thick: 0.005f);
                // Over the ears and the neck
                m.Below(0.001f, -f.Drop, t => 1.0f - 0.25f * Mathf.Sin(t * Mathf.Pi * 0.75f) + (f.Grip == 2 ? 0.5f * t : 0f), t => 1.04f + 0.07f * Mathf.Sin(t * Mathf.Pi) - 0.03f * t);
                m.Band(0f, 0.015f, 1.05f, m.Trim);
                m.Rivets(1.07f, 0.0075f);
                if (f.Guard % 2 == 1)
                    // In front of the nose
                    m.Between(At(0f, 1.06f, 0.012f), At(0f, 1.16f, -0.058f), 0.008f, 0.0105f, m.Trim, 5);
                m.Ornaments(1.08f, 0.03f);
                if (f.Form == BladeForm.Plumed)
                {
                    // A crest of feathers from front to back, on a low comb
                    const int many = 17;
                    for (int i = 0; i < many; i++)
                    {
                        float t = i / (many - 1f), a = Mathf.Lerp(0.75f, 2.75f, t);
                        var way = new Vector3(0f, Mathf.Sin(a), -Mathf.Cos(a));
                        var foot = new Vector3(0f, Mathf.Sin(a) * (tall + 0.004f), -Mathf.Cos(a) * (Deep * 1.04f + 0.004f));
                        m.Ball(foot, 0.011f, m.Trim);
                        m.Feather(foot, way + new Vector3(0f, 0f, 0.55f), (0.1f + 0.08f * wide) * (0.75f + 0.5f * Mathf.Sin(t * Mathf.Pi)), 0.032f, m.Lining, -0.3f);
                    }
                }
                else if (f.Form == BladeForm.OpenHelm)
                {
                    if (f.Grip == 1)
                        // A comb from front to back
                        m.Kit.Add(Sheet(2, 15, false, 0.012f, (r, c) =>
                        {
                            float a = Mathf.Lerp(0.5f, 2.9f, c / 14f), high = r * (0.02f + 0.04f * bend) * Mathf.Sin(c / 14f * Mathf.Pi);
                            return new Vector3(0.006f, Mathf.Sin(a) * (tall + high), -Mathf.Cos(a) * (Deep * 1.03f + high));
                        }, _ => Vector3.Right), m.Lining);
                    else
                        m.Top(new Vector3(0f, tall, 0f));
                }
                else if (f.Form == BladeForm.HornedHelm)
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    {
                        float length = 0.12f + 0.1f * wide;
                        var from = At(side * 1.5f, 0.98f, 0.045f);
                        m.Between(from, from + new Vector3(side * 0.02f, 0.004f, 0f), 0.028f, 0.026f, m.Trim, 9);
                        // Up, ahead, or curled like those of a ram
                        m.Horn(t => (f.Guard % 3) switch
                        {
                            0 => from + new Vector3(side * length * (0.75f * Mathf.Sin(t * 1.9f)), length * 1.1f * t * t, 0.02f * t),
                            1 => from + new Vector3(side * length * 0.6f * Mathf.Sin(t * 2.2f), length * 0.45f * t, -length * 0.9f * t * t),
                            _ => from + new Vector3(side * (0.02f + 0.05f * t), 0.05f * (1f - 0.5f * t) * Mathf.Sin(t * 5.4f + 0.6f) - 0.028f, 0.05f - 0.055f * (1f - 0.5f * t) * Mathf.Cos(t * 5.4f + 0.6f)),
                        }, 0.024f, 9, m.Body, m.Trim);
                    }
                else
                {
                    // The spiral of a shell that grows out of its back
                    float size = 0.06f + 0.03f * wide;
                    Vector3 Coil(float t) => new Vector3(0f, 0.075f + 0.3f * size, 0.085f + 0.55f * size) + new Vector3(0f, Mathf.Cos(t * 10f - 1.1f), Mathf.Sin(t * 10f - 1.1f)) * size * (1f - 0.8f * t);
                    for (int i = 0; i < 20; i++)
                        m.Between(Coil(i / 20f), Coil((i + 1) / 20f), Mathf.Lerp(size * 0.8f, 0.009f, i / 20f), Mathf.Lerp(size * 0.8f, 0.009f, (i + 1) / 20f), i % 3 == 2 ? m.Trim : m.Body, 9);
                }
                break;
        }
        return m.Kit.Done();

        // Helmets are drawn up to a line in the middle.
        static Func<float, float, Vector3, Vector3> Ridge(float high) => (a, t, p) => p + p.Normalized() * high * Mathf.Exp(-p.X * p.X / 0.00025f) * Mathf.Min(1f, t * 3f);
    }
}
