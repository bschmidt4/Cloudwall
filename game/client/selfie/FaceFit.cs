using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Cloudwall.Game.Client.People;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>
/// Finds the shapes with which a head of the game looks like someone in photos. It knows where each of the 478 places that <see cref="Eyes"/> finds is on the
/// plain head, moves them like <see cref="HeadShape"/> does, looks at them from where each photo was taken, and changes everything bit by bit until they lie
/// where they are in the photos. What photos leave open stays as usual.
/// </summary>
public static class FaceFit
{
    /// <summary>What can be told from a face, how much of it is likely, and what the average person has: the plain head has larger eyes and higher brows than people do.</summary>
    private static readonly (Shape Shape, float Likely, float Average)[] Shapes =
    [
        (Shape.HeadWidth, 0.6f, -0.3f), (Shape.HeadHeight, 0.4f, -0.2f), (Shape.Forehead, 0.4f, 0f),
        (Shape.BrowHeight, 0.6f, -0.55f), (Shape.BrowRidge, 0.5f, 0f), (Shape.BrowSpacing, 0.5f, -0.2f), (Shape.BrowTilt, 0.5f, -0.45f),
        (Shape.EyeSize, 0.5f, -0.55f), (Shape.EyeOpen, 0.5f, -0.2f), (Shape.EyeSpacing, 0.6f, -0.3f), (Shape.EyeHeight, 0.6f, -0.45f), (Shape.EyeTilt, 0.5f, -0.1f), (Shape.EyeDepth, 0.5f, 0f),
        (Shape.NoseWidth, 0.6f, -0.2f), (Shape.NoseLength, 0.6f, 0f), (Shape.NoseOut, 0.6f, 0f), (Shape.NoseBridge, 0.6f, 0.25f), (Shape.NoseTip, 0.6f, 0.2f), (Shape.Nostrils, 0.5f, 0f), (Shape.BridgeWidth, 0.4f, 0f), (Shape.BridgeHump, 0.5f, 0f), (Shape.TipSize, 0.4f, 0f),
        (Shape.MouthWidth, 0.6f, -0.1f), (Shape.MouthHeight, 0.6f, 0.4f), (Shape.UpperLip, 0.6f, 0f), (Shape.LowerLip, 0.6f, 0.15f), (Shape.MouthOut, 0.5f, -0.3f), (Shape.MouthCorners, 0.5f, 0f),
        (Shape.CheekBones, 0.5f, 0f), (Shape.CheekFullness, 0.6f, 0f), (Shape.JawWidth, 0.6f, 0f), (Shape.JawHeight, 0.5f, 0f), (Shape.ChinLength, 0.6f, 0f), (Shape.ChinWidth, 0.5f, 0f), (Shape.ChinOut, 0.5f, 0f),
        // How deep the nose begins between the eyes would be mistaken for a hump.
        // Others such as the temples, the arch of the brows or hollow cheeks can't be told from a photo: made-up people came out no nearer with them.
        (Shape.FaceLength, 0.4f, 0f), (Shape.ForeheadSlope, 0.4f, 0f), (Shape.EyeWidth, 0.4f, 0f),
    ];

    public static IEnumerable<Shape> All => Shapes.Select(s => s.Shape);

    /// <summary>Where each place seems to be on the plain head, and how it seems to move with each shape. Measured by looking at
    /// it with the same net, see <see cref="SelfieShow"/>.</summary>
    private static Lazy<(Vector3[] Middle, Vector3[][] Moved)> _places = new(Read);

    private static (Vector3[], Vector3[][]) Read()
    {
        // In whole thousandths of a hundredth
        int[] all = JsonSerializer.Deserialize<int[]>(Godot.FileAccess.GetFileAsString("res://data/face-points.json"))!;
        Vector3[] Part(int which) => [.. Enumerable.Range(which * 478, 478).Select(i => new Vector3(all[i * 3], all[i * 3 + 1], all[i * 3 + 2]) / Fine)];
        return (Part(0), [.. Enumerable.Range(1, Shapes.Length).Select(Part)]);
    }

    private const float Fine = 10000f;

    public static void Save(string file, Vector3[] middle, IEnumerable<Vector3[]> moved)
    {
        System.IO.File.WriteAllText(file, "[" + string.Join(",", moved.Prepend(middle).SelectMany(m => m).SelectMany(p => new[] { p.X, p.Y, p.Z }).Select(v => (int)MathF.Round(v * Fine))) + "]\n");
        _places = new(Read);
    }

    /// <summary>From where a photo was taken: how the head is turned, where the middle of it is, how large it is, and how near the camera was.</summary>
    private const int View = 7;
    /// <summary>One by the distance of the camera in heads, for a selfie at half a meter. How much nearer things look larger depends on it.</summary>
    private const float Near = 0.6f;
    /// <summary>How much what lies in a photo counts against staying as usual: about how far off the places are found, as a share of the face.</summary>
    private const float Rough = 0.011f;
    /// <summary>How much of a pull there is to the usual face.</summary>
    public static float Usual = 0.7f;
    public static float Deep = 0.1f;

    /// <summary>How much of what the average person has is taken away again, so that the average person comes out as the game would draw them.</summary>
    private const float Styled = 0.7f;

    /// <summary>Someone's face, as well as it can be told.</summary>
    /// <param name="start">Whatever a face doesn't tell stays as it is there.</param>
    /// <param name="off">How far the places are off in the end, as a share of the face.</param>
    public static Guise Fit(Guise start, IReadOnlyList<Seen> photos, IReadOnlyList<Side> sides, out float off)
    {
        // What someone pulled by hand belongs to another face.
        start = start.Smooth();
        var found = Fit(start, photos, true, out off, sides);
        // A side that no head fits was not seen properly.
        if (sides.Count > 0 && Missed.Any(m => m > 0.03f))
            found = Fit(start, photos, true, out off, [.. sides.Where((_, i) => Missed[i] <= 0.03f)]);
        // A grin pulls the mouth wide and up and narrows the eyes. Nobody wears it all the time.
        float grin = photos.Average(p => Math.Clamp(((p[14] - p[13]).Length() / p.Large - 0.008f) / 0.05f, 0f, 1f));
        var rest = found;
        foreach (var (shape, _, average) in Shapes)
        {
            float much = found[shape] - average * Styled;
            much -= grin * shape switch { Shape.MouthWidth => 0.75f, Shape.MouthCorners => 0.95f, Shape.MouthHeight => 0.35f, Shape.UpperLip or Shape.LowerLip => 0.3f, Shape.EyeOpen => -0.15f, _ => 0f };
            rest = rest.With(shape, much);
        }
        return rest;
    }

    /// <param name="shapes">Without it only the view is found, to see how well a face fits a photo.</param>
    public static Guise Fit(Guise start, IReadOnlyList<Seen> photos, bool shapes, out float off, IReadOnlyList<Side>? sides = null)
    {
        sides ??= [];
        int many = shapes ? Shapes.Length : 0, firsts = many + photos.Count * View, all = firsts + sides.Count * Beside;
        var x = new double[all];
        for (int k = 0; k < many; k++)
            x[k] = Shapes[k].Average;
        // The usual face to begin with, or the one that is asked about
        var guise = start;
        if (shapes)
            foreach (var (shape, _, _) in Shapes)
                guise = guise.With(shape, 0f);
        var looks = photos.Select(p => new Look(p)).ToArray();
        for (int p = 0; p < photos.Count; p++)
            looks[p].Begin(x.AsSpan(many + p * View, View));
        for (int p = 0; p < sides.Count; p++)
            Lay(p, double.MaxValue);
        double damp = 1e-2, best = double.MaxValue;
        double[] left = Off(x);
        best = left.Sum(v => v * v);
        bool again = true;
        for (int round = 0; round < 60; round++)
        {
            // How everything moves when each number changes a little
            var slopes = new double[all][];
            for (int k = 0; k < all; k++)
            {
                double step = k < many ? 0.05 : 1e-3;
                var near = (double[])x.Clone();
                // Not over the end
                if (k < many && near[k] + step > 1.0)
                    step = -step;
                near[k] += step;
                slopes[k] = Off(near, k < many ? -1 : k < firsts ? (k - many) / View : photos.Count + (k - firsts) / Beside, left);
                for (int i = 0; i < left.Length; i++)
                    slopes[k][i] = (slopes[k][i] - left[i]) / step;
            }
            var square = new double[all, all];
            var pull = new double[all];
            for (int a = 0; a < all; a++)
            {
                for (int b = a; b < all; b++)
                {
                    double sum = 0;
                    var (sa, sb) = (slopes[a], slopes[b]);
                    for (int i = 0; i < left.Length; i++)
                        sum += sa[i] * sb[i];
                    square[a, b] = square[b, a] = sum;
                }
                double to = 0;
                for (int i = 0; i < left.Length; i++)
                    to -= slopes[a][i] * left[i];
                pull[a] = to;
            }
            bool better = false;
            double was = best;
            for (int attempt = 0; attempt < 6 && !better; attempt++)
            {
                var next = Solve(square, pull, damp);
                for (int k = 0; k < all; k++)
                    next[k] = k < many ? Math.Clamp(x[k] + next[k], -1.0, 1.0) : x[k] + next[k];
                double[] then = Off(next);
                double sum = then.Sum(v => v * v);
                better = sum < best;
                if (better)
                    (x, left, best, damp) = (next, then, sum, Math.Max(1e-6, damp * 0.3));
                else
                    damp *= 6;
            }
            if (better && was - best >= was * 1e-5)
                continue;
            // With the shapes that were found, a side may lie better elsewhere.
            if (!again || sides.Count == 0)
                break;
            again = false;
            bool moved = false;
            var room = new double[Side.Many + 5];
            for (int p = 0; p < sides.Count; p++)
            {
                Edge(sides[p], SharesOf(x), x.AsSpan(firsts + p * Beside, Beside), room);
                moved |= Lay(p, room.Sum(v => v * v) * 0.95);
            }
            if (!moved)
                break;
            left = Off(x);
            (best, damp) = (left.Sum(v => v * v), 1e-2);
        }
        Laid = [.. sides.Select((s, p) => Drawn(s, SharesOf(x), x[(firsts + p * Beside)..(firsts + (p + 1) * Beside)]))];
        Missed = [.. sides.Select((s, p) =>
        {
            var room = new double[Side.Many + 5];
            Edge(s, SharesOf(x), x.AsSpan(firsts + p * Beside, Beside), room);
            float counted = s.Points.Sum(e => e.Sure);
            return counted < 25f ? 1f : (float)Math.Sqrt(room.Take(Side.Many).Sum(v => v * v) / counted) * 0.04f;
        })];
        off = 0f;
        for (int p = 0; p < photos.Count; p++)
            off += looks[p].Miss(Moved(x), x.AsSpan(many + p * View, View)) / photos.Count;
        for (int k = 0; k < many; k++)
            guise = guise.With(Shapes[k].Shape, (float)x[k]);
        return guise;

        Vector3[] Moved(double[] at)
        {
            var (middle, moved) = _places.Value;
            Vector3[] places = [.. middle];
            for (int k = 0; k < many; k++)
            {
                for (int i = 0; i < places.Length; i++)
                    places[i] += moved[k][i] * (float)at[k];
            }
            if (!shapes)
                for (int k = 0; k < Shapes.Length; k++)
                    for (int i = 0; i < places.Length; i++)
                        places[i] += moved[k][i] * guise[Shapes[k].Shape];
            return places;
        }

        // Lays the head on what was seen of a side, if that fits better than so far.
        bool Lay(int p, double least)
        {
            bool better = false;
            // Its nose to the nose, in several sizes and bends, and then the one that fits best
            var tip = sides[p].Points.Select(e => e.At).Where(e => e.Y is < 0f and > -1f).DefaultIfEmpty(new Vector2(0.6f, -0.5f)).MaxBy(e => e.X);
            float usual = sides[p].Mouth.Length() / 0.224f;
            var room = new double[Side.Many + 5];
            foreach (float size in new[] { 0.8f, 0.88f, 0.95f, 1.03f, 1.12f, 1.22f })
                foreach (float bend in new[] { -0.25f, -0.12f, 0f, 0.12f, 0.25f })
                {
                    var nose = new Vector2(0.345f, -0.035f).Rotated(bend) * usual * size;
                    double[] view = [bend, tip.X - nose.X, tip.Y - nose.Y, usual * size];
                    Edge(sides[p], SharesOf(x), view, room);
                    double sum = room.Sum(v => v * v);
                    if (sum < least)
                    {
                        least = sum;
                        better = true;
                        view.CopyTo(x, firsts + p * Beside);
                    }
                }
            return better;
        }

        Shares SharesOf(double[] at)
        {
            float[] much = [.. Enum.GetValues<Shape>().Select(s => guise[s])];
            for (int k = 0; k < many; k++)
                much[(int)Shapes[k].Shape] = (float)at[k];
            return new Shares(much);
        }

        // How far off everything is: each place in each photo, and each shape from what is usual
        double[] Off(double[] at, int only = -1, double[]? before = null)
        {
            const int each = 478 * 3;
            int rest = photos.Count * each + many + photos.Count, line = Side.Many + 5;
            var made = new double[rest + sides.Count * line];
            if (only >= 0)
                before!.CopyTo(made, 0);
            var places = Moved(at);
            for (int p = 0; p < photos.Count; p++)
                if (only < 0 || only == p)
                {
                    looks[p].Off(places, at.AsSpan(many + p * View, View), made.AsSpan(p * each, each));
                    made[photos.Count * each + many + p] = (at[many + p * View + 6] - Near) / 0.2 * 3.0;
                }
            Shares? shares = null;
            for (int p = 0; p < sides.Count; p++)
                if (only < 0 || only == photos.Count + p)
                    Edge(sides[p], shares ??= SharesOf(at), at.AsSpan(firsts + p * Beside, Beside), made.AsSpan(rest + p * line, line));
            for (int k = 0; k < many; k++)
                made[photos.Count * each + k] = (at[k] - Shapes[k].Average) / Shapes[k].Likely * Usual;
            return made;
        }
    }

    /// <summary>From where a side was seen: how far they nod, where the head is, and how large.</summary>
    private const int Beside = 4;

    /// <summary>For looking at how well it went: the middle line of the head as it was laid over each side the last time.</summary>
    /// <summary>How far off the edge of each side was in the end, as a share of the way from the eye to the mouth.</summary>
    public static float[] Missed = [];
    public static Vector2[][] Laid = [];

    private static Vector2[] Drawn(Side side, Shares g, double[] v)
    {
        var (sin, cos) = ((float)Math.Sin(v[0]), (float)Math.Cos(v[0]));
        return [.. Side.Line.Select(l => HeadShape.Move(l, g)).Select(p => new Vector2(p.Z * cos - p.Y * sin, p.Z * sin + p.Y * cos) * (float)v[3] + new Vector2((float)v[1], (float)v[2]))];
    }

    /// <summary>How far the middle of the face is from the edge that was seen. This is measured on the head itself, as no net is needed for it.</summary>
    private static void Edge(Side side, Shares g, ReadOnlySpan<double> v, Span<double> made)
    {
        made.Clear();
        var line = Side.Line;
        var (sin, cos, right, up, large) = ((float)Math.Sin(v[0]), (float)Math.Cos(v[0]), (float)v[1], (float)v[2], (float)v[3]);
        Vector2 See(Vector3 p)
        {
            var q = new Vector2(p.Z * cos - p.Y * sin, p.Z * sin + p.Y * cos);
            return new Vector2(q.X * large + right, q.Y * large + up);
        }
        const float rough = 0.04f, cap = 0.12f;
        var there = new Vector2[line.Length];
        for (int i = 0; i < line.Length; i++)
            there[i] = See(HeadShape.Move(line[i], g));
        for (int i = 0; i < side.Points.Length; i++)
        {
            var (p, slope, sure) = side.Points[i];
            // Where the head is at the same height. It goes from above to below. Whatever lies past its ends counts as far off, or it would slide away.
            float off = cap;
            for (int k = 1; k < there.Length; k++)
                if (there[k - 1].Y >= p.Y && there[k].Y < p.Y)
                {
                    float x = Mathf.Lerp(there[k].X, there[k - 1].X, (p.Y - there[k].Y) / MathF.Max(1e-5f, there[k - 1].Y - there[k].Y));
                    // Straight to the edge, and not along it
                    off = (x - p.X) / MathF.Sqrt(1f + slope * slope);
                    break;
                }
            made[i] = sure * off / Math.Sqrt(1.0 + off * off / (cap * cap)) / rough;
        }
        int at = Side.Many;
        var eye = See(HeadShape.Move(HeadShape.Eye with { X = 0.12f }, g)) - side.Eye;
        var mouth = See(HeadShape.Move(new Vector3(0.08f, -0.139f, 0.26f), g)) - side.Mouth;
        // These are only found roughly.
        (made[at], made[at + 1], made[at + 2], made[at + 3]) = (eye.X / 0.25, eye.Y / 0.12, mouth.X / 0.25, mouth.Y / 0.12);
        made[at + 4] = v[0] / 0.3;
    }

    /// <summary>One photo, and what it takes to see a head like it does.</summary>
    private sealed class Look
    {
        private readonly Vector3[] _seen = new Vector3[478];
        private readonly float[] _sure = new float[478];

        public Look(Seen photo)
        {
            // The middle of the face is 0 and its size is about 1, with up above 0.
            var middle = (photo[10] + photo[152]) / 2f;
            float size = photo.Large, deep = photo.Points.Take(468).Average(p => p.Z);
            float aside = photo.Aside;
            for (int i = 0; i < _seen.Length; i++)
            {
                var at = (photo[i] - middle) / size;
                _seen[i] = new Vector3(at.X, -at.Y, (photo.Points[i].Z - deep) / size);
                // Someone who looks aside hides one side of their face, and what is said about it is guessed.
                float hidden = _places.Value.Middle[i].X * aside;
                _sure[i] = i >= 468 ? 0f : MathF.Abs(aside) > 0.25f && hidden < 0f ? Math.Clamp(1f + hidden * 18f, 0.05f, 1f) : 1f;
            }
        }

        public void Begin(Span<double> view)
        {
            // Turned to the side of the photo to which the nose lies aside
            view.Clear();
            var across = _seen[454] - _seen[234];
            float aside = ((_seen[1] - _seen[234]).Dot(across) / across.LengthSquared() - 0.5f) * 2f;
            view[1] = Math.Clamp(aside, -0.9f, 0.9f);
            (view[5], view[6]) = (1.3, Near);
        }

        private static Vector3 See(Vector3 p, Basis turn, ReadOnlySpan<double> v)
        {
            var q = turn * p;
            // What is nearer is larger.
            float large = (float)v[5] / MathF.Max(0.2f, 1f - (float)v[6] * q.Z);
            return new Vector3(q.X * large + (float)v[3], q.Y * large + (float)v[4], -q.Z * (float)v[5]);
        }

        private static Basis Turn(ReadOnlySpan<double> v)
        {
            var axis = new Vector3((float)v[0], (float)v[1], (float)v[2]);
            float angle = axis.Length();
            return angle < 1e-7f ? Basis.Identity : new Basis(axis / angle, angle);
        }

        public void Off(Vector3[] places, ReadOnlySpan<double> v, Span<double> made)
        {
            var turn = Turn(v);
            var there = new Vector3[places.Length];
            float deep = 0f;
            for (int i = 0; i < places.Length; i++)
            {
                there[i] = See(places[i], turn, v);
                deep += i < 468 ? there[i].Z / 468f : 0f;
            }
            // Many places that are close together don't know more than a few would.
            const float rough = Rough * 4.5f;
            for (int i = 0; i < places.Length; i++)
            {
                (made[i * 3], made[i * 3 + 1]) = ((there[i].X - _seen[i].X) * _sure[i] / rough, (there[i].Y - _seen[i].Y) * _sure[i] / rough);
                made[i * 3 + 2] = (there[i].Z - deep - _seen[i].Z) * _sure[i] * Deep / rough;
            }
        }

        public float Miss(Vector3[] places, ReadOnlySpan<double> v)
        {
            var turn = Turn(v);
            float sum = 0f, all = 0f;
            for (int i = 0; i < 468; i++)
            {
                var there = See(places[i], turn, v);
                sum += _sure[i] * new Vector2(there.X - _seen[i].X, there.Y - _seen[i].Y).LengthSquared();
                all += _sure[i];
            }
            return MathF.Sqrt(sum / all);
        }
    }

    /// <summary>Solves the equations of one step, held back a little so that it doesn't go too far.</summary>
    private static double[] Solve(double[,] square, double[] pull, double damp)
    {
        int n = pull.Length;
        var low = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double sum = square[i, j] + (i == j ? square[i, i] * damp + 1e-9 : 0);
                for (int k = 0; k < j; k++)
                    sum -= low[i, k] * low[j, k];
                low[i, j] = i == j ? Math.Sqrt(Math.Max(sum, 1e-12)) : sum / low[j, j];
            }
        var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = pull[i];
            for (int k = 0; k < i; k++)
                sum -= low[i, k] * x[k];
            x[i] = sum / low[i, i];
        }
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = x[i];
            for (int k = i + 1; k < n; k++)
                sum -= low[k, i] * x[k];
            x[i] = sum / low[i, i];
        }
        return x;
    }
}
