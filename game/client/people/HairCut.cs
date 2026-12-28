using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// Grows hair and beards out of a plain head, in its space: a layer over the skin, and chunky locks on top of that. <see cref="HeadShape.Move"/> then takes them
/// along to whatever shape the head has, so every style fits everyone.
/// </summary>
public sealed class HairCut
{
    /// <summary>Points in the space of the plain head.</summary>
    public readonly List<Vector3> Points = [];
    /// <summary>X across a lock, and Y along it from its root.</summary>
    public readonly List<Vector2> At = [];
    /// <summary>Red: how light it is. Green: a number of its own for each lock. Blue: how far from the edge of the layer, from 0 to 1, where 1 is solid. Alpha: how far along the hair, from 0 at the root to 1 at the tip.</summary>
    public readonly List<Color> Shades = [];
    public readonly List<int> Corners = [];

    private readonly PlainHead _head;
    private readonly Random _random;
    private readonly float _long, _full, _waves;
    /// <summary>How far the hairline draws back, and where the parting is.</summary>
    private float _back, _part;

    private HairCut(PlainHead head, int seed, float length, float volume, float waves)
    {
        (_head, _random) = (head, new Random(seed));
        (_long, _full, _waves) = (MathF.Pow(2f, length * 0.95f), 1f + volume * (volume > 0f ? 0.9f : 0.55f), waves);
    }

    private float Any(float most) => (_random.NextSingle() * 2f - 1f) * most;

    // --- Pieces --------------------------------------------------------------------------------

    /// <summary>A layer over part of the head.</summary>
    /// <param name="inside">How far inside of that part a point is, or less than 0.</param>
    /// <param name="to">Where its strands run to, or null if they hang down.</param>
    private void Layer(Func<Vector3, float> inside, Func<Vector3, float> thick, float shade = 0.8f, Vector3? to = null)
    {
        var known = new Dictionary<int, int>();
        int Of(int i)
        {
            if (known.TryGetValue(i, out int there))
                return there;
            var p = _head.Points[i];
            float within = inside(p);
            Points.Add(p + _head.Normals[i] * (0.004f + thick(p) * HeadShape.Step(-0.01f, 0.09f, within)));
            At.Add(to is { } end ? Drawn(p, end) : new Vector2(MathF.Atan2(p.X, p.Z - HeadShape.Skull.Z) * 3f, (0.5f - p.Y) * 2.4f));
            Shades.Add(new Color(shade, 0.5f, Math.Clamp(0.5f + within * 14f, 0f, 1f), 0f));
            return known[i] = Points.Count - 1;
        }
        // Around that end, the same on both sides so that there is no seam
        static Vector2 Drawn(Vector3 p, Vector3 end)
        {
            var ahead = (end - HeadShape.Skull).Normalized();
            var up = (Vector3.Up - ahead * ahead.Y).Normalized();
            var way = p - end;
            way -= ahead * way.Dot(ahead);
            return new Vector2(way.LengthSquared() < 1e-8f ? 0f : way.AngleTo(up) * 5f, p.DistanceTo(end) * 2.4f);
        }
        for (int t = 0; t < _head.Corners.Length; t += 3)
        {
            var (a, b, c) = (_head.Corners[t], _head.Corners[t + 1], _head.Corners[t + 2]);
            if (inside(_head.Points[a]) < -0.03f && inside(_head.Points[b]) < -0.03f && inside(_head.Points[c]) < -0.03f)
                continue;
            if (HeadShape.IsEar(_head.Points[a]) || HeadShape.IsEar(_head.Points[b]) || HeadShape.IsEar(_head.Points[c]))
                continue;
            Corners.AddRange([Of(a), Of(b), Of(c)]);
        }
    }

    /// <summary>One lock, thin at its end.</summary>
    /// <param name="flow">Where it wants to go next, from where it is and how far along that is, from 0 to 1.</param>
    /// <param name="gap">How far it stays away from the head.</param>
    /// <param name="narrow">How much thinner a round one is at its end.</param>
    /// <param name="knots">How much thinner a round one is at every other step, as if it were braided.</param>
    private void Lock(Vector3 root, Vector3 way, float length, float width, Func<Vector3, float, Vector3> flow, float gap, int parts = 4, bool round = false, float stiff = 0.45f, float blunt = 0f, float wave = 0f, bool free = false, float narrow = 0.45f, float knots = 0f)
    {
        float number = _random.NextSingle(), phase = _random.NextSingle() * 6.28f;
        var at = root;
        way = way.Normalized();
        float step = length / parts;
        int first = Points.Count, across = round ? 5 : 3;
        for (int k = 0; k <= parts; k++)
        {
            float t = k / (float)parts;
            var outward = (at - HeadShape.Skull) is var o && at.Y < -0.1f ? new Vector3(o.X, 0f, o.Z).Normalized() : o.Normalized();
            var side = way.Cross(outward);
            // What stands straight up is as wide from front to back.
            side = side.LengthSquared() < 0.05f ? way.Cross(Vector3.Right) : side;
            side = side.Normalized();
            var face = side.Cross(way).Normalized();
            float half = width * 0.5f * (round ? (1f - narrow * t * t) * (k % 2 == 1 ? 1f - knots : 1f) : (0.72f + 1.1f * t * (1f - t)) * (1f - (1f - blunt) * MathF.Pow(t, 2.2f)));
            var center = at + side * MathF.Sin(phase + t * 9f * length / 0.35f) * wave * t;
            for (int s = 0; s < across; s++)
            {
                float u = s / (float)(across - 1);
                if (round)
                {
                    float turn = u * MathF.Tau;
                    Points.Add(center + (side * MathF.Cos(turn) + face * MathF.Sin(turn)) * half);
                }
                else
                    Points.Add(center + side * (u * 2f - 1f) * half + face * (s == 1 ? half * 0.55f : -half * 0.12f));
                At.Add(new Vector2(u + number * 7f, t * length * 3f));
                Shades.Add(new Color(Mathf.Lerp(0.66f, 1.08f, HeadShape.Step(0f, 0.7f, t)) + (number - 0.5f) * 0.16f - (k % 2 == 1 ? knots * 0.8f : 0f), number, 1f, t));
            }
            var next = flow(at, t).Normalized();
            if (!free && at.Y > -0.10f)
            {
                // Along the head, and back to it from further out
                var off = (at - HeadShape.Skull).Normalized();
                next = (next - off * MathF.Max(0f, next.Dot(off)) * 0.9f - off * Math.Clamp((_head.Height(at) - gap) * 9f, 0f, 0.9f)).Normalized();
            }
            way = (way * stiff + next * (1f - stiff)).Normalized();
            var to = at + way * step;
            to = free ? to : _head.Outside(to, gap * (0.6f + 0.4f * t));
            way = (to - at).LengthSquared() > 1e-8f ? (to - at).Normalized() : way;
            at = to;
        }
        for (int k = 0; k < parts; k++)
            for (int s = 0; s < across - 1; s++)
            {
                int a = first + k * across + s;
                // Seen from outside
                Corners.AddRange(round ? [a, a + 1, a + across, a + 1, a + across + 1, a + across] : [a, a + across, a + 1, a + 1, a + across, a + across + 1]);
            }
    }

    /// <summary>A round knot of hair.</summary>
    private void Ball(Vector3 middle, Vector3 half, float shade = 0.95f, int around = 9, int rows = 6, float along = 0.5f)
    {
        int first = Points.Count;
        float number = _random.NextSingle();
        for (int r = 0; r <= rows; r++)
            for (int a = 0; a <= around; a++)
            {
                float up = MathF.PI * r / rows, turn = MathF.Tau * a / around;
                var n = new Vector3(MathF.Sin(up) * MathF.Cos(turn), MathF.Cos(up), MathF.Sin(up) * MathF.Sin(turn));
                Points.Add(middle + n * half);
                At.Add(new Vector2(a / (float)around * 5f + r * 0.35f, r * 0.12f));
                Shades.Add(new Color(shade * (0.82f + 0.2f * n.Y), number, 1f, along));
            }
        for (int r = 0; r < rows; r++)
            for (int a = 0; a < around; a++)
            {
                int i = first + r * (around + 1) + a;
                Corners.AddRange([i, i + around + 1, i + 1, i + 1, i + around + 1, i + around + 2]);
            }
    }

    /// <summary>Places all over the head, evenly.</summary>
    private IEnumerable<(Vector3 Root, Vector3 Out)> Roots(int count, Func<Vector3, float> inside, float least = 0.012f)
    {
        for (int i = 0; i < count; i++)
        {
            float y = 1f - (i + 0.5f) / count * 1.5f, r = MathF.Sqrt(MathF.Max(0f, 1f - y * y)), turn = i * 2.39996f + Any(0.12f);
            var way = new Vector3(MathF.Cos(turn) * r, y, MathF.Sin(turn) * r);
            var p = _head.Surface(way);
            if (inside(p) > least)
                yield return (p, way);
        }
    }

    // --- Styles --------------------------------------------------------------------------------

    private static readonly Vector3 Crown = new(0f, 0.46f, -0.12f);

    /// <summary>Down over the head, away from the crown.</summary>
    private static Vector3 FromCrown(Vector3 p) => p.Y > 0.12f ? (p - Crown) with { Y = MathF.Min(0f, p.Y - Crown.Y) - 0.05f } : Vector3.Down;

    public static HairCut? Hair(Guise g, PlainHead head)
    {
        // So short that it is only painted on
        bool none = g.Hair is HairStyle.Bald or HairStyle.Shaved or HairStyle.Buzz;
        if (none && g.Fringe == FringeStyle.None)
            return null;
        var cut = new HairCut(head, 7 + (int)g.Hair * 31, g[Shape.HairLength], g[Shape.HairVolume], g[Shape.HairWaves]) { _back = g[Shape.HairLine], _part = 0.02f + 0.115f * g[Shape.HairPart], _fringe = g.Fringe };
        if (!none)
            cut.Grow(g.Hair);
        cut.Hang(g.Fringe);
        return cut;
    }

    private FringeStyle _fringe;

    /// <summary>With the sides shaved off, so that they can only be seen as a shade on the skin.</summary>
    public static bool Shaves(HairStyle style) => style is HairStyle.Mohawk or HairStyle.Undercut or HairStyle.TopKnot or HairStyle.Fade or HairStyle.FlatTop or HairStyle.SlickUndercut or HairStyle.WarriorBraid or HairStyle.LibertySpikes;

    /// <summary>Whether a hat sits on it as if there were none.</summary>
    public static bool IsFlat(HairStyle style) => Shaves(style) || style is HairStyle.Bald or HairStyle.Shaved or HairStyle.Buzz or HairStyle.Balding or HairStyle.Tonsure or HairStyle.CombOver or HairStyle.Cornrows;

    /// <summary>How far inside of where someone's hair grows a point of the plain head is, whatever is cut off of it.</summary>
    public static float Grows(Vector3 p, HairStyle style, float back) => style switch
    {
        // Only around the sides and the back
        HairStyle.Balding or HairStyle.CombOver => MathF.Min(HeadShape.Scalp(p, back), 0.235f - p.Y - 0.10f * HeadShape.Step(-0.05f, 0.10f, p.Z)),
        // All but a round place on top
        HairStyle.Tonsure => MathF.Min(HeadShape.Scalp(p, back), MathF.Max(0.36f - p.Y, MathF.Sqrt(p.X * p.X + (p.Z + 0.06f) * (p.Z + 0.06f)) - 0.195f)),
        _ => HeadShape.Scalp(p, back),
    };

    private void Grow(HairStyle style)
    {
        float All(Vector3 p) => Grows(p, style, _back);
        // Only what is high up, with the sides cut close
        float Top(Vector3 p) => MathF.Min(HeadShape.Scalp(p, _back), p.Y - 0.27f - 0.10f * MathF.Max(0f, -p.Z - 0.05f));
        float wave = 0.022f * MathF.Max(0f, _waves);

        // Hair all over the head that falls in some way
        void Fall(int count, float length, float width, float lift, Func<Vector3, Vector3, Vector3> flow, Func<Vector3, float> inside, float thick, float rough = 0.25f, float stiff = 0.45f, float blunt = 0f, int parts = 4, float curl = 0f, bool round = false, Func<Vector3, float>? each = null, float narrow = 0.45f, float knots = 0f)
        {
            Layer(inside, _ => thick * _full);
            foreach (var (root, way) in Roots(count, inside))
            {
                var turn = new Vector3(Any(rough), Any(rough), Any(rough));
                float much = length * _long * (each?.Invoke(root) ?? 1f) * (0.82f + 0.36f * _random.NextSingle());
                Lock(root + way * thick * 0.35f * _full, flow(root, root).Normalized() + way * lift + turn, much, width * (0.8f + 0.4f * _random.NextSingle()) * MathF.Sqrt(_full), (at, t) => flow(root, at).Normalized() + turn * (1f - t) * 0.6f,
                    (thick + 0.018f + 0.02f * _random.NextSingle()) * _full, parts, round, stiff, blunt, wave + curl, narrow: narrow, knots: knots);
            }
        }
        // Drawn tightly to one place
        void Tie(Vector3 to, float thick = 0.016f, Func<Vector3, float>? inside = null, bool whole = false)
        {
            Layer(inside ?? All, p => (thick + 0.02f * HeadShape.Step(0.35f, 0.0f, p.DistanceTo(to))) * _full, 0.86f, to);
            foreach (var (root, way) in Roots(130, inside ?? All))
                // Not over the ears
                if (HeadShape.Scalp(root, _back) > 0.02f && !(root.Y < 0.2f && root.Z > -0.03f && to.Z < -0.1f) && (whole || MathF.Sign(root.X) == MathF.Sign(to.X) || MathF.Abs(to.X) < 0.01f || MathF.Abs(root.X) < 0.01f))
                    Lock(root, (to - root).Normalized() + way * 0.06f, MathF.Min(root.DistanceTo(to) * 0.8f, 0.34f), 0.075f, (at, _) => to - at, (thick + 0.012f) * _full, 3, blunt: 0.35f);
        }
        void Tail(Vector3 from, Vector3 way, float length, int count, float width)
        {
            Ball(from, new Vector3(0.042f, 0.042f, 0.042f) * MathF.Sqrt(_full), 0.55f, 7, 4);
            for (int i = 0; i < count; i++)
            {
                float turn = i * 2.4f;
                var off = new Vector3(MathF.Cos(turn), MathF.Sin(turn) * 0.6f, 0f) * 0.03f * MathF.Sqrt(i / (float)count) * _full;
                Lock(from + off * 0.5f, way + off * 9f, length * _long * (0.8f + 0.3f * _random.NextSingle()), width * _full, (at, t) => Vector3.Down + off * 3f * (0.4f - t), 0.06f, 6, stiff: 0.55f, blunt: 0.1f, wave: wave * 1.5f + 0.006f);
            }
        }

        switch (style)
        {
            case HairStyle.Messy:
                Fall(200, 0.21f, 0.085f, 0.42f, (root, at) => FromCrown(at) + (root.Z > 0.08f ? new Vector3(root.X * 0.8f - 0.05f, 0f, 0.15f) : default), All, 0.045f, 0.42f, each: p => p.Z < -0.05f ? 1.15f : p.Z > 0.12f ? 0.82f : 0.95f);
                break;
            case HairStyle.Crop:
                Fall(190, 0.085f, 0.055f, 0.35f, (_, at) => FromCrown(at) + new Vector3(0f, 0f, 0.12f), All, 0.024f, 0.25f, parts: 2);
                break;
            case HairStyle.SidePart:
                Fall(180, 0.20f, 0.085f, 0.18f, (root, at) => root.Y > 0.24f ? new Vector3(root.X > _part + 0.065f ? 1f : -1f, -MathF.Abs(at.X) * 3.2f, root.Z > 0f ? 0.18f : -0.25f) : new Vector3(0f, -1f, -0.45f), All, 0.034f, 0.10f, each: p => p.Y > 0.24f ? 1.15f : 0.5f);
                break;
            case HairStyle.SweptBack:
                Fall(180, 0.26f, 0.085f, 0.16f, (_, at) => new Vector3(at.X * 0.6f, -0.25f - MathF.Max(0f, 0.1f - at.Z) * 2.2f, -1f), All, 0.034f, 0.08f, stiff: 0.3f);
                break;
            case HairStyle.Quiff:
                Layer(All, p => 0.014f * _full);
                Fall(120, 0.19f, 0.085f, 0.75f, (_, at) => new Vector3(at.X * 0.5f, 0.35f, -0.8f), Top, 0.05f, 0.16f, each: p => 0.7f + 1.2f * HeadShape.Step(0.0f, 0.2f, p.Z));
                break;
            case HairStyle.Bowl:
                Fall(210, 0.50f, 0.10f, 0.10f, (_, at) => FromCrown(at), p => MathF.Min(All(p), p.Y - 0.10f), 0.042f, 0.04f, blunt: 0.75f, parts: 5, each: p => Math.Clamp((p.Y - 0.13f) / 0.34f, 0.1f, 1f) * (0.9f + 0.15f * MathF.Abs(p.X)));
                break;
            case HairStyle.Curls:
                Fall(210, 0.22f, 0.075f, 0.65f, (_, at) => FromCrown(at), All, 0.055f, 0.55f, curl: 0.045f, parts: 6);
                break;
            case HairStyle.Afro:
                float big = 0.15f * _full * MathF.Sqrt(_long);
                Layer(All, p => big * (0.92f + 0.08f * MathF.Sin(p.X * 61f) * MathF.Sin(p.Y * 57f) * MathF.Sin(p.Z * 53f)), 0.85f);
                foreach (var (root, way) in Roots(230, All))
                    Ball(root + way * (big * 0.86f * HeadShape.Step(0f, 0.09f, All(root))), Vector3.One * (0.045f + 0.02f * _random.NextSingle()) * MathF.Sqrt(_full), 0.86f + Any(0.1f), 5, 3);
                break;
            case HairStyle.Mohawk or HairStyle.LibertySpikes:
                float Strip(Vector3 p) => MathF.Min(HeadShape.Scalp(p, _back), 0.045f - MathF.Abs(p.X));
                Layer(Strip, _ => 0.03f);
                if (style == HairStyle.LibertySpikes)
                {
                    for (int i = 0; i < 9; i++)
                    {
                        float turn = Mathf.Lerp(0.72f, 3.3f, i / 8f);
                        var way = new Vector3(Any(0.02f), MathF.Sin(turn), MathF.Cos(turn));
                        Lock(_head.Surface(way) - way * 0.03f, way, 0.40f * _long * (0.8f + 0.25f * MathF.Sin(Math.Clamp((turn - 0.4f) / 2.6f, 0f, 1f) * MathF.PI)), 0.115f * _full, (_, _) => way, 0.03f, 4, round: true, stiff: 0.8f, wave: wave * 0.5f, free: true, narrow: 0.97f);
                    }
                    break;
                }
                for (int i = 0; i < 34; i++)
                {
                    float turn = Mathf.Lerp(0.62f, 3.5f, i / 33f);
                    var way = new Vector3(Any(0.09f), MathF.Sin(turn), MathF.Cos(turn));
                    Lock(_head.Surface(way), way, 0.24f * _long * (0.72f + 0.4f * MathF.Sin(Math.Clamp((turn - 0.4f) / 2.6f, 0f, 1f) * MathF.PI)), 0.10f * _full, (_, _) => way + new Vector3(0f, 0.1f, -0.35f), 0.03f, 3, stiff: 0.7f, wave: wave, free: true);
                }
                break;
            case HairStyle.Undercut:
                Fall(140, 0.27f, 0.09f, 0.35f, (_, at) => new Vector3(-1f, -MathF.Max(0f, -at.X) * 4f, -0.35f), Top, 0.045f, 0.12f);
                break;
            case HairStyle.Spikes:
                Layer(All, _ => 0.03f * _full);
                foreach (var (root, way) in Roots(150, All))
                    Lock(root, way, 0.17f * _long * (0.55f + 0.6f * HeadShape.Step(0.05f, 0.35f, root.Y)), 0.10f * _full, (_, _) => way + new Vector3(0f, 0.25f, 0.1f), 0.03f, 3, stiff: 0.7f, wave: wave, free: true);
                break;
            case HairStyle.Bob:
                Fall(230, 0.56f, 0.10f, 0.12f, (root, at) => Parted(root, at), All, 0.045f, 0.05f, stiff: 0.2f, blunt: 0.6f, parts: 9, each: p => Math.Clamp((p.Y + 0.17f) / 0.52f, 0.08f, 1.05f));
                break;
            case HairStyle.Shoulder:
                Fall(230, 0.80f, 0.10f, 0.12f, (root, at) => Parted(root, at), All, 0.042f, 0.07f, stiff: 0.2f, blunt: 0.25f, parts: 11, each: p => Math.Clamp((p.Y + 0.42f) / 0.78f, 0.1f, 1.05f));
                break;
            case HairStyle.Long:
                Fall(230, 1.30f, 0.11f, 0.12f, (root, at) => Parted(root, at), All, 0.042f, 0.06f, stiff: 0.2f, blunt: 0.2f, parts: 14, each: p => Math.Clamp((p.Y + 0.95f) / 1.30f, 0.1f, 1.05f));
                break;
            case HairStyle.Ponytail:
                Tie(new Vector3(0f, 0.13f, -0.37f));
                Tail(new Vector3(0f, 0.12f, -0.40f), new Vector3(0f, 0.1f, -1f), 0.55f, 16, 0.10f);
                Bangs(0.14f);
                break;
            case HairStyle.HighTail:
                Tie(new Vector3(0f, 0.42f, -0.25f));
                Tail(new Vector3(0f, 0.45f, -0.28f), new Vector3(0f, 0.7f, -1f), 0.75f, 18, 0.11f);
                break;
            case HairStyle.Bun:
                Tie(new Vector3(0f, 0.20f, -0.37f));
                Ball(new Vector3(0f, 0.21f, -0.42f), new Vector3(0.12f, 0.11f, 0.095f) * MathF.Sqrt(_full * _long));
                Bangs(0.12f);
                break;
            case HairStyle.TopKnot:
                Tie(new Vector3(0f, 0.49f, -0.10f), 0.014f, Top);
                Ball(new Vector3(0f, 0.53f, -0.11f), new Vector3(0.085f, 0.075f, 0.085f) * MathF.Sqrt(_full * _long));
                break;
            case HairStyle.Pigtails:
                foreach (int side in new[] { -1, 1 })
                {
                    Tie(new Vector3(0.25f * side, 0.17f, -0.17f), inside: p => MathF.Min(All(p), p.X * side + 0.004f));
                    Tail(new Vector3(0.285f * side, 0.17f, -0.18f), new Vector3(side, 0.1f, -0.3f), 0.48f, 12, 0.09f);
                }
                break;
            case HairStyle.Braid:
                Tie(new Vector3(0f, 0.12f, -0.365f));
                Plait(new Vector3(0f, 0.10f, -0.39f), new Vector3(0f, -1f, -0.35f), 0.9f * _long, 0.062f * _full);
                Bangs(0.13f);
                break;
            case HairStyle.Dreads:
                Fall(120, 0.62f, 0.062f, 0.35f, (root, at) => Parted(root, at), All, 0.03f, 0.16f, stiff: 0.2f, parts: 10, round: true, each: p => Math.Clamp((p.Y + 0.42f) / 0.78f, 0.2f, 1f));
                break;
            // --- Short
            case HairStyle.Fade:
                Fall(190, 0.085f, 0.055f, 0.6f, (_, at) => FromCrown(at) + new Vector3(0f, 0f, 0.25f), Top, 0.036f, 0.35f, parts: 2);
                break;
            case HairStyle.FlatTop:
                float flat = 0.49f + 0.05f * (_long - 1f) + 0.03f * _full;
                Layer(p => MathF.Min(Top(p), p.Y - 0.29f), p => MathF.Max(0.02f, MathF.Min(0.10f, (flat - p.Y) * 0.55f)), 0.72f);
                foreach (var (root, _) in Roots(420, p => MathF.Min(Top(p), p.Y - 0.29f)))
                    Lock(root, Vector3.Up, flat + 0.03f - root.Y + Any(0.006f), 0.07f, (_, _) => Vector3.Up + new Vector3(root.X * 0.35f, 0f, root.Z * 0.2f), 0f, 3, round: true, stiff: 0.6f, free: true, narrow: 0.05f);
                break;
            case HairStyle.FauxHawk:
                Layer(All, _ => 0.016f * _full);
                foreach (var (root, way) in Roots(230, Top))
                {
                    float middle = HeadShape.Step(0.17f, 0.02f, MathF.Abs(root.X));
                    var to = new Vector3(-root.X * 2.2f, 1f, root.Z * 0.6f - 0.15f);
                    Lock(root, way + to * 0.6f, (0.07f + 0.11f * middle) * _long * (0.85f + Any(0.2f)), 0.075f * _full, (_, _) => to, 0.02f, 3, stiff: 0.55f, wave: wave, free: true);
                }
                break;
            case HairStyle.Pompadour:
                Layer(All, p => (0.014f + 0.05f * HeadShape.Step(0.26f, 0.40f, p.Y)) * _full);
                foreach (var (root, way) in Roots(230, Top))
                {
                    float ahead = HeadShape.Step(-0.12f, 0.20f, root.Z);
                    // Up over the forehead, and rolling back from there
                    Lock(root, new Vector3(root.X * 0.8f, 0.7f, 0.9f * ahead - 0.4f * (1f - ahead)), (0.20f + 0.19f * ahead) * _long, 0.095f * _full, (at, t) => t < 0.35f ? new Vector3(root.X, 1f, 0.35f * ahead) : new Vector3(-root.X * 0.3f, 0.25f - t * 0.9f, -1f), 0.05f, 5, stiff: 0.42f, blunt: 0.2f, wave: wave, free: ahead > 0.25f);
                }
                foreach (var (root, way) in Roots(120, p => MathF.Min(All(p), 0.29f - p.Y)))
                    Lock(root + way * 0.008f, new Vector3(0f, -0.3f, -1f), 0.13f, 0.07f, (_, _) => new Vector3(0f, -0.45f, -1f), 0.02f * _full, 3);
                break;
            case HairStyle.SlickUndercut:
                Fall(170, 0.33f, 0.085f, 0.24f, (_, at) => new Vector3(at.X * 0.5f, -0.25f - MathF.Max(0f, 0.1f - at.Z) * 2.2f, -1f), Top, 0.042f, 0.06f, stiff: 0.3f, parts: 5);
                break;
            case HairStyle.Curtains:
                Fall(230, 0.34f, 0.09f, 0.42f, (root, at) => at.Y > 0.24f ? new Vector3(root.X < _part ? -1f : 1f, -MathF.Abs(at.X - _part) * 2.6f, root.Z > 0f ? 0.30f : -0.35f) : new Vector3(0f, -1f, root.Z > 0f ? -0.05f : -0.3f), All, 0.044f, 0.10f, stiff: 0.4f, blunt: 0.3f, parts: 5, each: p => p.Y > 0.24f ? 1.05f : 0.42f);
                break;
            case HairStyle.Sweep:
                Fall(230, 0.33f, 0.095f, 0.14f, (root, at) => root is { Y: > 0.2f, Z: > -0.05f } ? new Vector3(1f, -0.5f - MathF.Max(0f, at.X) * 3f, 0.35f) : FromCrown(at), All, 0.038f, 0.10f, stiff: 0.35f, parts: 6, each: p => p is { Y: > 0.2f, Z: > -0.05f } ? 1.35f - p.X : 0.75f);
                break;
            case HairStyle.Pixie:
                Fall(230, 0.17f, 0.075f, 0.20f, (root, at) => root is { Y: > 0.28f, Z: > 0f } ? new Vector3(0.8f, -0.45f, 0.45f) : FromCrown(at) + new Vector3(0f, 0f, 0.10f), All, 0.032f, 0.14f, parts: 4, each: p => p.Z < -0.05f ? 0.75f : 1.15f);
                break;
            case HairStyle.CombOver:
                Fall(170, 0.07f, 0.05f, 0.12f, (_, _) => new Vector3(0f, -1f, -0.7f), All, 0.018f, 0.12f, parts: 2);
                // What is left goes all the way over to the other side.
                for (int i = 0; i < 19; i++)
                {
                    var root = _head.Surface(new Vector3(0.95f, 0.30f + Any(0.05f), 0.55f - i * 0.075f));
                    Lock(root, new Vector3(-0.3f, 1f, 0f), 0.62f * (0.9f + Any(0.1f)), 0.045f * _full, (at, _) => new Vector3(-1f, at.X * 3.2f, 0.05f), 0.012f, 9, stiff: 0.2f, wave: wave * 0.5f);
                }
                break;
            case HairStyle.Balding:
                Fall(190, 0.065f, 0.05f, 0.2f, (_, _) => new Vector3(0f, -1f, -0.6f), All, 0.020f, 0.2f, parts: 2);
                break;
            case HairStyle.Tonsure:
                Fall(220, 0.12f, 0.08f, 0.10f, (_, at) => FromCrown(at), All, 0.036f, 0.06f, blunt: 0.7f, parts: 3, each: p => p.Z > 0.1f ? 0.7f : 1f);
                break;
            case HairStyle.ShortDreads:
                Fall(130, 0.20f, 0.062f, 0.9f, (_, at) => FromCrown(at) * 1.2f + new Vector3(0f, 0.15f, 0f), All, 0.026f, 0.35f, parts: 4, round: true, stiff: 0.6f);
                break;

            // --- Longer
            case HairStyle.Mullet:
                Fall(240, 0.20f, 0.09f, 0.34f, (root, at) => FromCrown(at) + (root.Z > 0.08f ? new Vector3(root.X * 1.5f, 0f, 0f) : default), All, 0.044f, 0.28f, parts: 7, blunt: 0.15f, each: p => 0.75f + 2.6f * HeadShape.Step(0.02f, -0.14f, p.Z) * Math.Clamp((p.Y + 0.42f) / 0.7f, 0.3f, 1f));
                break;
            case HairStyle.Shag:
                Fall(250, 0.46f, 0.085f, 0.40f, (root, at) => Parted(root, at), All, 0.050f, 0.38f, stiff: 0.3f, parts: 7, curl: 0.012f, each: p => Math.Clamp((p.Y + 0.25f) / 0.55f, 0.15f, 1f) * (0.5f + 0.55f * _random.NextSingle()));
                break;
            case HairStyle.Mane:
                Fall(240, 0.46f, 0.12f, 1.0f, (root, at) => FromCrown(at) + new Vector3(root.X * 1.6f, 0f, MathF.Min(0f, root.Z)), All, 0.085f, 0.55f, stiff: 0.6f, parts: 6, curl: 0.02f, each: p => p.Z > 0.12f ? 0.55f : 1.05f);
                break;
            case HairStyle.Waves:
                Fall(240, 0.74f, 0.10f, 0.20f, (root, at) => Parted(root, at), All, 0.050f, 0.10f, stiff: 0.25f, blunt: 0.3f, parts: 14, curl: 0.030f, each: p => Math.Clamp((p.Y + 0.36f) / 0.72f, 0.1f, 1.05f));
                break;
            case HairStyle.Ringlets:
                Fall(120, 0.62f, 0.062f, 0.40f, (root, at) => Parted(root, at), All, 0.045f, 0.16f, stiff: 0.25f, parts: 14, curl: 0.050f, round: true, each: p => Math.Clamp((p.Y + 0.30f) / 0.70f, 0.2f, 1f));
                break;
            case HairStyle.LongCurls:
                Fall(240, 1.20f, 0.10f, 0.35f, (root, at) => Parted(root, at), All, 0.058f, 0.20f, stiff: 0.25f, blunt: 0.2f, parts: 19, curl: 0.085f, each: p => Math.Clamp((p.Y + 0.85f) / 1.25f, 0.1f, 1.05f));
                break;
            case HairStyle.LongBack:
                Fall(240, 0.92f, 0.10f, 0.20f, (_, at) => at.Z > -0.20f && at.Y > 0.0f ? new Vector3(at.X * 0.7f, -0.2f - MathF.Max(0f, 0.12f - at.Z) * 1.8f, -1f) : new Vector3(0f, -1f, -0.12f), All, 0.038f, 0.07f, stiff: 0.25f, blunt: 0.2f, parts: 13, each: p => Math.Clamp((p.Y + 0.55f) / 0.85f, 0.15f, 1f) * (1f + MathF.Max(0f, p.Z)));
                break;
            case HairStyle.Hime:
                Fall(240, 1.22f, 0.115f, 0.08f, (root, at) => Parted(root, at), All, 0.040f, 0.02f, stiff: 0.2f, blunt: 0.85f, parts: 14, each: p => Math.Clamp((p.Y + 0.90f) / 1.27f, 0.1f, 1.03f));
                // Cut off beside the cheeks
                foreach (int side in new[] { -1, 1 })
                    for (int i = 0; i < 4; i++)
                        Lock(_head.Surface(new Vector3(side * (0.62f + 0.07f * i), 0.62f, 0.58f - 0.10f * i)), new Vector3(side * 0.5f, -1f, 0.1f), 0.47f * _long, 0.085f * _full, (_, _) => new Vector3(side * 0.05f, -1f, 0.05f), 0.045f * _full, 6, stiff: 0.25f, blunt: 0.95f);
                break;
            case HairStyle.BoxBraids:
                Fall(150, 0.98f, 0.040f, 0.30f, (root, at) => Parted(root, at), All, 0.016f, 0.10f, stiff: 0.2f, parts: 15, round: true, narrow: 0.25f, knots: 0.28f, each: p => Math.Clamp((p.Y + 0.70f) / 1.10f, 0.25f, 1f));
                break;
            case HairStyle.Cornrows:
                Layer(All, _ => 0.003f, 0.55f);
                for (int row = -5; row <= 5; row++)
                {
                    // Side by side from the forehead to the neck
                    float aside = row * 0.050f * (1f + 0.07f * MathF.Abs(row));
                    Vector3 last = default;
                    for (int i = 0; i <= 30; i++)
                    {
                        float turn = Mathf.Lerp(0.50f, 3.55f, i / 30f), lean = aside * (1.05f + 2.6f * MathF.Sin(Math.Clamp(turn / 3.6f, 0f, 1f) * MathF.PI));
                        var p = _head.Surface(new Vector3(lean * 1.25f, MathF.Sin(turn), MathF.Cos(turn)));
                        if (All(p) < 0.005f)
                            continue;
                        var up = (p - HeadShape.Skull).Normalized();
                        Ball(p + up * 0.010f + new Vector3((i % 2 - 0.5f) * 0.008f, 0f, 0f), new Vector3(0.019f, 0.021f, 0.021f) * MathF.Sqrt(_full), 0.88f + 0.10f * (i % 2), 5, 3, 0.2f);
                        last = p;
                    }
                    Lock(last, new Vector3(0f, -1f, -0.4f), 0.30f * _long, 0.040f * MathF.Sqrt(_full), (_, _) => Vector3.Down, 0.02f, 7, round: true, narrow: 0.3f, knots: 0.28f);
                }
                break;
            case HairStyle.TiedDreads:
                Tie(new Vector3(0f, 0.22f, -0.37f), 0.024f);
                Ball(new Vector3(0f, 0.21f, -0.39f), new Vector3(0.062f, 0.062f, 0.05f) * MathF.Sqrt(_full), 0.55f, 7, 4);
                for (int i = 0; i < 24; i++)
                {
                    float turn = i * 2.4f;
                    var off = new Vector3(MathF.Cos(turn), MathF.Sin(turn) * 0.7f, 0f) * 0.05f * MathF.Sqrt(i / 24f);
                    Lock(new Vector3(0f, 0.21f, -0.40f) + off * 0.6f, new Vector3(0f, 0.25f, -1f) + off * 10f, 0.62f * _long * (0.75f + 0.35f * _random.NextSingle()), 0.050f * _full, (_, t) => Vector3.Down + off * 4f * (0.5f - t), 0.04f, 8, round: true, stiff: 0.55f, wave: wave);
                }
                break;

            // --- Put up
            case HairStyle.HalfUp:
                Fall(210, 1.0f, 0.11f, 0.12f, (root, at) => Parted(root, at), p => MathF.Min(All(p), 0.30f - p.Y), 0.034f, 0.06f, stiff: 0.2f, blunt: 0.2f, parts: 12, each: p => Math.Clamp((p.Y + 0.70f) / 1.0f, 0.1f, 1.05f));
                Tie(new Vector3(0f, 0.30f, -0.345f), 0.036f, p => MathF.Min(All(p), p.Y - 0.20f));
                Tail(new Vector3(0f, 0.30f, -0.385f), new Vector3(0f, 0.1f, -1f), 0.50f, 10, 0.09f);
                break;
            case HairStyle.LowTail:
                Tie(new Vector3(0f, -0.06f, -0.31f));
                Tail(new Vector3(0f, -0.075f, -0.33f), new Vector3(0f, -0.7f, -0.5f), 0.62f, 14, 0.095f);
                break;
            case HairStyle.SideTail:
                Tie(new Vector3(0.235f, 0.02f, -0.17f), whole: true);
                Tail(new Vector3(0.265f, 0.0f, -0.17f), new Vector3(0.8f, -0.5f, 0.1f), 0.60f, 14, 0.095f);
                break;
            case HairStyle.BubbleTail:
                Tie(new Vector3(0f, 0.36f, -0.31f));
                var bubble = new Vector3(0f, 0.37f, -0.37f);
                for (int i = 0; i < 6; i++)
                {
                    float half = (0.078f - 0.006f * i) * MathF.Sqrt(_full), tall = 0.082f * _long;
                    var next = _head.Outside(bubble + (i == 0 ? new Vector3(0f, -0.3f, -0.9f) : new Vector3(0f, -1f, -0.12f)) * tall * 1.35f, half);
                    Ball(bubble, new Vector3(0.030f, 0.030f, 0.030f), 0.45f, 6, 4, i / 6f);
                    Ball((bubble + next) / 2f, new Vector3(half, tall * 0.72f, half * 0.95f), 0.95f, 9, 6, i / 6f);
                    bubble = next;
                }
                for (int i = 0; i < 6; i++)
                    Lock(bubble, Vector3.Down + new Vector3(Any(0.4f), 0f, Any(0.3f)), 0.13f * _long, 0.06f, (_, _) => Vector3.Down, 0.02f, 2, free: true);
                break;
            case HairStyle.LowBun:
                Tie(new Vector3(0f, -0.01f, -0.335f));
                Ball(new Vector3(0f, -0.01f, -0.375f), new Vector3(0.115f, 0.095f, 0.08f) * MathF.Sqrt(_full * _long));
                break;
            case HairStyle.SpaceBuns or HairStyle.Puffs:
                foreach (int side in new[] { -1, 1 })
                {
                    var to = new Vector3(0.20f * side, 0.42f, -0.10f);
                    Tie(to, inside: p => MathF.Min(All(p), p.X * side + 0.004f));
                    var at = to + new Vector3(0.05f * side, 0.065f, -0.01f);
                    float large = 0.098f * MathF.Sqrt(_full * _long);
                    if (style == HairStyle.SpaceBuns)
                    {
                        Ball(at, new Vector3(large, large * 0.92f, large));
                        // Wound around itself
                        for (int i = 0; i < 12; i++)
                        {
                            float turn = i * MathF.Tau / 12f;
                            Ball(at + new Vector3(MathF.Cos(turn) * large * 0.80f, -large * 0.42f, MathF.Sin(turn) * large * 0.80f), Vector3.One * large * 0.34f, 0.84f, 6, 4);
                        }
                        continue;
                    }
                    large *= 1.35f;
                    at += new Vector3(0.03f * side, 0.03f, 0f);
                    Ball(at, Vector3.One * large, 0.85f, 12, 8);
                    for (int i = 0; i < 46; i++)
                    {
                        float y = 1f - (i + 0.5f) / 23f, r = MathF.Sqrt(1f - y * y);
                        Ball(at + new Vector3(MathF.Cos(i * 2.4f) * r, y, MathF.Sin(i * 2.4f) * r) * large * 0.90f, Vector3.One * large * (0.24f + 0.10f * _random.NextSingle()), 0.86f + Any(0.1f), 5, 3, 0.8f);
                    }
                }
                break;
            case HairStyle.TwinBraids:
                foreach (int side in new[] { -1, 1 })
                {
                    Tie(new Vector3(0.205f * side, -0.03f, -0.20f), inside: p => MathF.Min(All(p), p.X * side + 0.004f));
                    Plait(new Vector3(0.225f * side, -0.05f, -0.205f), new Vector3(0.12f * side, -1f, -0.05f), 0.72f * _long, 0.054f * _full);
                }
                break;
            case HairStyle.CrownBraid:
                Tie(new Vector3(0f, -0.02f, -0.33f), 0.020f);
                for (int i = 0; i < 34; i++)
                    foreach (int side in new[] { -1, 1 })
                    {
                        float turn = i * MathF.Tau / 34f;
                        // Higher over the forehead than behind
                        var way = new Vector3(MathF.Sin(turn), 0.78f + 0.10f * MathF.Cos(turn) + 0.075f * side, MathF.Cos(turn));
                        Ball(_head.Surface(way) + way.Normalized() * 0.030f, new Vector3(0.040f, 0.036f, 0.040f) * MathF.Sqrt(_full), 0.92f + 0.09f * side * (i % 2 == 0 ? 1f : -1f), 6, 4, i / 34f);
                    }
                break;
            case HairStyle.WarriorBraid:
                Tie(new Vector3(0f, 0.33f, -0.33f), 0.034f, Top);
                Plait(new Vector3(0f, 0.33f, -0.37f), new Vector3(0f, -0.5f, -0.9f), 0.95f * _long, 0.066f * _full);
                break;
        }

        // Down on both sides of a line over the head, and off the face
        Vector3 Parted(Vector3 root, Vector3 at)
        {
            float side = root.X < _part ? -1f : 1f;
            return at.Y > 0.22f && MathF.Abs(at.X) < 0.24f ? new Vector3(side, -MathF.Abs(at.X) * 3.5f, at.Z > 0f ? -0.10f : MathF.Min(-0.05f, at.Z) * 4f) : new Vector3(0f, -1f, root.Z > -0.05f ? at.Y > -0.1f ? -0.35f : -0.1f : 0f);
        }
    }

    /// <summary>What hangs over the forehead.</summary>
    private void Hang(FringeStyle style)
    {
        float reach = MathF.Sqrt(_long), wave = 0.018f * MathF.Max(0f, _waves);
        // Side by side from a bit behind the hairline, in rows one behind the other
        void Row(int count, int rows, float length, float width, Func<Vector3, float, float, Vector3> flow, float wide = 0.56f, float blunt = 0.85f, float rough = 0.02f, float gap = 0.030f)
        {
            for (int r = 0; r < rows; r++)
                for (int i = 0; i < count; i++)
                {
                    float u = count == 1 ? 0f : (i + 0.5f * (r % 2)) / (count - 1f) * 2f - 1f;
                    float turn = Math.Clamp(u, -1f, 1f) * wide;
                    var root = _head.Surface(new Vector3(MathF.Sin(turn), 0.86f - 0.12f * _back + 0.16f * r, MathF.Cos(turn)));
                    var loose = new Vector3(Any(rough), Any(rough), 0f) * 6f;
                    Lock(root + (root - HeadShape.Skull).Normalized() * 0.012f, flow(root, u, 0f) + new Vector3(0f, 0.25f, 0.25f), (length + 0.045f * r) * reach * (1f + Any(rough * 3f)), width * MathF.Sqrt(_full), (at, t) => flow(at, u, t) + loose, (gap + 0.010f * r) * MathF.Sqrt(_full), 6, stiff: 0.3f, blunt: blunt, wave: wave);
                }
        }
        switch (style)
        {
            case FringeStyle.Straight: Row(13, 3, 0.25f, 0.085f, (at, _, _) => new Vector3(at.X * 0.5f, -1f, 0f)); break;
            case FringeStyle.Short: Row(13, 3, 0.155f, 0.080f, (at, _, _) => new Vector3(at.X * 0.5f, -1f, 0f), rough: 0.05f); break;
            case FringeStyle.Wispy: Row(11, 2, 0.27f, 0.034f, (at, _, _) => new Vector3(at.X * 0.6f, -1f, 0f), blunt: 0.1f, rough: 0.09f); break;
            case FringeStyle.Side: Row(12, 3, 0.36f, 0.080f, (at, _, t) => new Vector3(1f, -0.55f - t * 0.6f, 0f), blunt: 0.25f, rough: 0.03f); break;
            case FringeStyle.Curtain: Row(12, 3, 0.36f, 0.075f, (at, u, t) => new Vector3((u < _part * 4f ? -1f : 1f) * (0.55f + 0.5f * t), -1f + 0.35f * t, 0f), blunt: 0.2f, rough: 0.03f); break;
            case FringeStyle.Long: Row(12, 3, 0.37f, 0.075f, (at, _, _) => new Vector3(at.X * 0.7f + 0.12f, -1f, 0f), blunt: 0.2f, rough: 0.06f, gap: 0.036f); break;
            case FringeStyle.Strands: Bangs(0.20f, true); break;
        }
    }

    /// <summary>A few strands that came loose at the temples.</summary>
    /// <param name="wanted">Whether someone chose them. Otherwise they only belong to the hair, unless there is something else over the forehead.</param>
    private void Bangs(float length, bool wanted = false)
    {
        if (!wanted && _fringe != FringeStyle.None)
            return;
        foreach (int side in new[] { -1, 1 })
            for (int i = 0; i < 3; i++)
            {
                var root = _head.Surface(new Vector3(side * (0.45f + 0.16f * i), 0.62f - 0.08f * i, 0.72f));
                Lock(root, new Vector3(side, -0.2f, 0.4f), length * _long * (1.3f + 0.3f * i), 0.035f, (_, _) => new Vector3(side * 0.25f, -1f, 0.02f), 0.02f, 4, wave: 0.02f * MathF.Max(0f, _waves));
            }
    }

    /// <summary>Knots that get smaller towards the end, turned to one side and to the other.</summary>
    private void Plait(Vector3 from, Vector3 way, float length, float thick, bool free = false)
    {
        var at = from;
        for (float gone = 0f; gone < length; gone += thick * 0.95f)
        {
            float t = gone / length, half = thick * (1f - 0.45f * t);
            foreach (int side in new[] { -1, 1 })
                Ball(at + new Vector3(side * half * 0.42f, side * half * 0.22f, 0f), new Vector3(half * 0.72f, half * 0.82f, half * 0.66f), 0.9f + 0.08f * side, 6, 4, t);
            // Off the back a little, as a strong one is further out
            way = (way + new Vector3(0f, -0.5f, free ? 0f : -0.08f)).Normalized();
            at += way * thick * 0.95f;
            at = free ? at : _head.Outside(at, half);
        }
        Ball(at, Vector3.One * thick * 0.42f, 0.5f, 6, 4, 1f);
        for (int i = 0; i < 4; i++)
            Lock(at, Vector3.Down + new Vector3(Any(0.3f), 0f, Any(0.3f)), thick * 1.6f, thick * 0.8f, (_, _) => Vector3.Down, 0.02f, 2, free: true);
    }

    // --- Beards --------------------------------------------------------------------------------

    public static HairCut? Beard(Guise g, PlainHead head)
    {
        if (g.Beard == BeardStyle.None)
            return null;
        var cut = new HairCut(head, 901 + (int)g.Beard * 17, g[Shape.BeardLength], 0f, g[Shape.HairWaves] * 0.5f);
        cut.Trim(g.Beard);
        return cut;
    }

    private void Trim(BeardStyle style)
    {
        static float All(Vector3 p) => HeadShape.Beard(p);
        static float Lip(Vector3 p) => MathF.Min(HeadShape.Beard(p), MathF.Min(0.105f - MathF.Abs(p.X), p.Y + 0.112f + 0.35f * MathF.Max(0f, MathF.Abs(p.X) - 0.05f)));
        static float Chin(Vector3 p) => MathF.Min(HeadShape.Beard(p), MathF.Min(MathF.Min(0.066f - MathF.Abs(p.X), p.Z - 0.17f), -0.172f - p.Y));
        static float Edge(Vector3 p) => MathF.Min(MathF.Min(HeadShape.Beard(p), p.Y + 0.295f), MathF.Max(-0.215f - p.Y, MathF.Abs(p.X) - 0.185f + MathF.Max(0f, p.Z - 0.12f) * 0.6f));
        static float Sides(Vector3 p) => MathF.Min(HeadShape.Beard(p), MathF.Min(p.Y + 0.13f, MathF.Abs(p.X) - 0.165f));

        // Hair on part of the face that hangs down, and a little forward
        void Grow(Func<Vector3, float> inside, float thick, float length, int count = 420, float width = 0.05f, float forward = 0.35f, float inward = 0f)
        {
            Layer(inside, _ => thick, 0.78f);
            if (length <= 0f)
                return;
            foreach (var (root, normal) in _head.Skin(count, _random, inside, 0.004f))
            {
                float much = length * _long * (0.7f + 0.5f * _random.NextSingle()) * (0.5f + 0.5f * HeadShape.Step(-0.05f, -0.22f, root.Y));
                Lock(root + normal * thick * 0.3f, normal * 0.7f + Vector3.Down, much, width * (0.8f + 0.4f * _random.NextSingle()), (at, _) => new Vector3(-root.X * inward, -1f, forward * HeadShape.Step(0.05f, 0.2f, root.Z)), 0.01f, 3, wave: 0.01f * MathF.Max(0f, _waves), free: true);
            }
        }
        // To each side from below the nose
        void Moustache(float length, float curl, float width = 0.034f)
        {
            Layer(Lip, _ => 0.012f, 0.8f);
            foreach (int side in new[] { -1, 1 })
                for (int i = 0; i < 6; i++)
                {
                    float x = 0.006f + i * 0.011f;
                    var root = new Vector3(side * x, -0.088f - i * 0.0025f, 0.302f - x * x * 6f);
                    Lock(root, new Vector3(side, -0.35f, 0.25f), (length - i * 0.008f) * _long, width, (at, t) => new Vector3(side, -0.55f + curl * t * 2.4f, -MathF.Abs(at.X) * 5f), 0f, 5, stiff: 0.5f, free: true);
                }
        }

        switch (style)
        {
            case BeardStyle.Moustache: Moustache(0.085f, 0f); break;
            case BeardStyle.Handlebar: Moustache(0.15f, 1f); break;
            case BeardStyle.Goatee: Grow(Chin, 0.012f, 0.07f, 900, 0.036f); break;
            case BeardStyle.VanDyke: Moustache(0.10f, 0.45f, 0.028f); Grow(Chin, 0.012f, 0.10f, 900, 0.036f, inward: 4f); break;
            case BeardStyle.ChinStrap: Grow(Edge, 0.014f, 0.035f, 520, 0.036f); break;
            case BeardStyle.Short: Grow(All, 0.012f, 0.035f, 420, 0.04f); break;
            case BeardStyle.Full: Moustache(0.085f, 0f); Grow(All, 0.026f, 0.095f, 420, 0.055f, inward: 0.8f); break;
            case BeardStyle.Long: Moustache(0.095f, 0f); Grow(All, 0.028f, 0.30f, 420, 0.06f, 0.22f, 1.4f); break;
            case BeardStyle.Braided:
                Moustache(0.12f, 0f);
                Grow(All, 0.026f, 0.07f, 420, 0.05f, inward: 1f);
                Plait(new Vector3(0f, -0.29f, 0.27f), new Vector3(0f, -1f, 0.15f), 0.30f * _long, 0.042f, free: true);
                break;
            case BeardStyle.SideBurns: Grow(Sides, 0.016f, 0.045f, 700, 0.036f); break;
        }
    }
}
