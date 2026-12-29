using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// Sews what someone wears below the head, all of it at once, over their own body. Everything lies on the same points of that body, only further out the later
/// it is put on. So it fits everyone, bends along, and nothing can poke through what is worn over it. What can't be seen any more is left out.
/// Nothing in here needs the main thread. What each piece looks like is in <see cref="Wardrobe"/>.
/// </summary>
public static class Tailor
{
    /// <summary>What a piece is made of. Colors are as light, not as on a screen.</summary>
    /// <param name="Cloth">Which picture it has, see <see cref="Wardrobe.Pictures"/>.</param>
    /// <param name="Pattern">See outfit.gdshader.</param>
    public readonly record struct Paint(Color Color, Color Other, int Cloth, int Pattern = 0, float Shine = 0f, float Glow = 0f);

    /// <summary>Something that goes on beyond an edge without a body under it, such as a skirt or a collar.</summary>
    /// <param name="Goes">Where it goes from a place of the plain body, and which way is out there.</param>
    /// <param name="Long">In meters. Can be different all around, by the angle around the body.</param>
    /// <param name="Flares">How much further out it ends.</param>
    /// <param name="Folds">How deep its folds are at the end.</param>
    /// <param name="Legs">Whether it moves with the legs.</param>
    public sealed record Flap(Func<Vector3, (Vector3 Way, Vector3 Out)> Goes, Func<float, float> Long, float Flares, float Folds, Paint Paint, bool Legs = false, float Hem = 0f, Paint HemPaint = default, int Rows = 5);

    /// <summary>A sheet that hangs down the back and is blown about, such as a cape. It starts on what is worn there.</summary>
    /// <param name="From">Where it starts and <paramref name="To"/> where it ends across the shoulders, in meters from the middle.</param>
    /// <param name="Long">In meters, by how far across it a place is, from 0 to 1.</param>
    /// <param name="Low">How far below the shoulders it starts, and <paramref name="Lift"/> how far it is above whatever lies under it.</param>
    /// <param name="Spreads">How much wider it is on each side at the end, and <paramref name="Back"/> how much further back.</param>
    /// <param name="Hem">How broad its edge in another color is.</param>
    /// <param name="Sign">What is painted on it, or nothing at 0.</param>
    public sealed record Sheet(float From, float To, Func<float, float> Long, float Spreads, float Back, float Folds, Paint Paint, float Hem, Paint HemPaint, float Low = 0f, float Lift = 0f, int Columns = 12, int Sign = 0);

    /// <summary>Where a garment ends.</summary>
    /// <param name="In">How far inside of it a place of the plain body is, in meters.</param>
    /// <param name="Shows">How far one can look in under it.</param>
    public sealed record Edge(Func<Vector3, float> In, float Shows = 0.025f, float Band = 0f, Paint BandPaint = default, float BandThick = 0.0025f, Flap? Flap = null);

    /// <summary>A part laid onto a garment, or a plate of it.</summary>
    public sealed record Patch(Func<Vector3, float>[] In, Func<Vector3, float> Thick, Paint Paint);

    /// <summary>Something small and stiff that is fixed where a line from <paramref name="From"/> meets the plain body.</summary>
    /// <param name="Shape">Triangles, with X to the side, Y up and Z away from the body.</param>
    public sealed record Pin(Vector3 From, Vector3 Way, Vector3[] Shape, Paint Paint);

    public sealed class Garment
    {
        public required Paint Main;
        public readonly List<Edge> Edges = [];
        public readonly List<Patch> Patches = [];
        public readonly List<Pin> Pins = [];
        public readonly List<Sheet> Sheets = [];
        /// <summary>How thick it is, and how loosely it hangs.</summary>
        public float Thick = 0.006f;
        public Func<Vector3, float> Loose = _ => 0f;
    }

    /// <summary>The body of someone in particular, in the space of the skeleton.</summary>
    public sealed record Body(BaseBody Base, Vector3[] Points);

    /// <summary>What was sewn, and what is still seen of the body.</summary>
    public sealed class Outfit
    {
        internal readonly List<Vector3> Points = [], Normals = [];
        internal readonly List<Vector2> Uv = [];
        internal readonly List<Paint> Paints = [];
        internal readonly List<int> Bones = [], Corners = [];
        internal readonly List<float> Weights = [];
        /// <summary>How far each point can be blown about, from 0 to 1.</summary>
        internal readonly List<float> Sways = [];
        internal int[] Bare = [];

        /// <summary>Whether any of it can be blown about.</summary>
        public bool Blows { get; internal set; }
        /// <summary>Whether something goes around the legs so far down that they can not swing freely.</summary>
        public bool Binds { get; internal set; }
        public int Triangles => Corners.Count / 3;
        public int BareTriangles => Bare.Length / 3;
    }

    /// <summary>Up to four bones that move a point, and how much each does.</summary>
    private struct Grip
    {
        public Vector4I Bones;
        public Vector4 Weights;

        public static Grip Of(BaseBody b, int i) => new() { Bones = new(b.Bones[i * 4], b.Bones[i * 4 + 1], b.Bones[i * 4 + 2], b.Bones[i * 4 + 3]), Weights = new(b.Weights[i * 4], b.Weights[i * 4 + 1], b.Weights[i * 4 + 2], b.Weights[i * 4 + 3]) };

        /// <summary>Between two, the four that count most of both.</summary>
        public readonly Grip To(in Grip other, float k)
        {
            Span<int> bones = stackalloc int[8];
            Span<float> weights = stackalloc float[8];
            int many = 0;
            for (int i = 0; i < 8; i++)
            {
                int bone = i < 4 ? Bones[i] : other.Bones[i - 4];
                float weight = i < 4 ? Weights[i] * (1f - k) : other.Weights[i - 4] * k;
                if (weight <= 0f)
                    continue;
                int there = bones[..many].IndexOf(bone);
                if (there < 0)
                    (bones[there = many++], weights[there]) = (bone, 0f);
                weights[there] += weight;
            }
            var made = new Grip();
            float sum = 0f;
            for (int slot = 0; slot < Math.Min(4, many); slot++)
            {
                int most = 0;
                for (int i = 1; i < many; i++)
                    if (weights[i] > weights[most])
                        most = i;
                (made.Bones[slot], made.Weights[slot]) = (bones[most], weights[most]);
                sum += weights[most];
                weights[most] = 0f;
            }
            made.Weights /= MathF.Max(sum, 1e-6f);
            return made;
        }
    }

    private struct Corner
    {
        /// <summary>Where it is on the plain body, on the padded one, and which way is out there.</summary>
        public Vector3 Plain, At, Out;
        /// <summary>How far out the garment is.</summary>
        public float Off;
        /// <summary>What it moves with.</summary>
        public Grip Of;
        /// <summary>One bit for each cut that it lies on.</summary>
        public int Cuts;

        public readonly Vector3 Place => At + Out * Off;

        public readonly Corner To(in Corner b, float k, int cut) => new()
        {
            Plain = Plain.Lerp(b.Plain, k), At = At.Lerp(b.At, k), Out = Out.Lerp(b.Out, k).Normalized(), Off = Mathf.Lerp(Off, b.Off, k), Of = Of.To(b.Of, k), Cuts = Cuts & b.Cuts | cut,
        };
    }

    /// <param name="garments">From the innermost to the outermost.</param>
    public static Outfit Sew(Body body, IReadOnlyList<Garment> garments)
    {
        var made = new Outfit();
        var (b, corners, same) = (body.Base, body.Base.Corners, body.Base.Same);
        int count = b.Points.Length, many = garments.Count;
        var (pad, ways) = Padded(body);

        // How far inside of each garment every point is, and whether what lies under it is hidden there
        var inside = new float[many][];
        var hides = new bool[many][];
        for (int g = 0; g < many; g++)
        {
            (inside[g], hides[g]) = (new float[count], new bool[count]);
            for (int i = 0; i < count; i++)
            {
                float least = 1f;
                bool hidden = true;
                foreach (var edge in garments[g].Edges)
                {
                    float d = edge.In(b.Points[i]);
                    least = MathF.Min(least, d);
                    hidden &= d > edge.Shows;
                }
                (inside[g][i], hides[g][i]) = (least, hidden);
            }
        }
        // Each lies further out than all before it.
        var off = new float[many][];
        var before = new float[count];
        for (int g = 0; g < many; g++)
        {
            off[g] = new float[count];
            for (int i = 0; i < count; i++)
            {
                float loose = garments[g].Loose(b.Points[i]);
                // Pulled tight where it goes in under something else
                for (int h = g + 1; h < many; h++)
                    loose *= HeadShape.Step(0f, -0.07f, inside[h][i]);
                off[g][i] = MathF.Max(garments[g].Thick + loose, before[i] > 0f ? before[i] + garments[g].Thick : 0f);
            }
            for (int i = 0; i < count; i++)
                if (inside[g][i] > -0.03f)
                {
                    // Plates and all else that was laid onto it are in the way as well.
                    float laid = 0f;
                    foreach (var patch in garments[g].Patches)
                        if (Array.TrueForAll(patch.In, cut => cut(b.Points[i]) > -0.012f))
                            laid = MathF.Max(laid, patch.Thick(b.Points[i]));
                    before[i] = MathF.Max(before[i], off[g][i] + laid + 0.003f);
                }
        }

        // Between which heights a long robe that is closed all around hides the legs. Left out, they can not come through it with any step.
        var veils = new (float Top, float Hem)[many];
        for (int g = 0; g < many; g++)
            foreach (var edge in garments[g].Edges)
            {
                if (edge.Flap is not { Legs: true } flap)
                    continue;
                float top = 0f, tall = float.MaxValue;
                int found = 0;
                for (int i = 0; i < count; i++)
                    if (MathF.Abs(edge.In(b.Points[i])) < 0.03f && !b.Measures.OnArm(b.Points[i]))
                        (top, found) = (top + b.Points[i].Y, found + 1);
                for (int i = 0; i < 48; i++)
                    tall = MathF.Min(tall, flap.Long(i * MathF.Tau / 48f - MathF.PI));
                if (found > 0 && top / found - tall < b.Measures.Knee - 0.08f)
                    veils[g] = (top / found, top / found - tall + 0.07f);
            }
        bool Hidden(int t, int from)
        {
            bool Veiled(int h, int i) => b.Points[i].Y < veils[h].Top && b.Points[i].Y > veils[h].Hem && !b.Measures.OnArm(b.Points[i]);
            for (int h = from; h < many; h++)
                if (Veiled(h, corners[t]) && Veiled(h, corners[t + 1]) && Veiled(h, corners[t + 2]))
                    return true;
            for (int h = from; h < many; h++)
                if (hides[h][corners[t]] && hides[h][corners[t + 1]] && hides[h][corners[t + 2]])
                    return true;
            return false;
        }
        var bare = new List<int>();
        for (int t = 0; t < corners.Length; t += 3)
            if (!Hidden(t, 0))
                bare.AddRange([corners[t], corners[t + 1], corners[t + 2]]);
        made.Bare = [.. bare];

        var out_ = new Threads(made, b);
        // How far whatever is worn so far reaches out from the middle, all around and down to the feet. Skirts have to go around that.
        float[,] Reaches(int g)
        {
            var far = (float[,])out_.Hung.Clone();
            for (int i = 0; i < count; i++)
            {
                if (b.Measures.OnArm(b.Points[i]))
                    continue;
                float deep = 0f;
                for (int h = 0; h < g; h++)
                    if (inside[h][i] > 0f)
                        deep = MathF.Max(deep, off[h][i]);
                var p = pad[i] + ways[i] * deep;
                int row = (int)((b.Measures.Arm + 0.1f - p.Y) / HeightStep);
                if (p.Y > b.Measures.Arm + 0.1f || row >= Heights)
                    continue;
                float radius = new Vector2(p.X, p.Z - b.Measures.Front).Length();
                int turn = TurnOf(p, b);
                // A little to all sides, as there are more places than points
                for (int t = -1; t <= 1; t++)
                    for (int r = Math.Max(0, row - 1); r <= Math.Min(Heights - 1, row + 1); r++)
                        far[(turn + t + Turns) % Turns, r] = MathF.Max(far[(turn + t + Turns) % Turns, r], radius);
            }
            return far;
        }
        var shape = new List<Corner>(8);
        var next = new List<Corner>(8);
        for (int g = 0; g < many; g++)
        {
            var garment = garments[g];
            bool long_ = garment.Edges.Exists(e => e.Flap is { Legs: true });
            out_.Reaches = long_ || garment.Sheets.Count > 0 ? Reaches(g) : null;
            var seen = new List<int>();
            for (int t = 0; t < corners.Length; t += 3)
                if ((inside[g][corners[t]] > 0f || inside[g][corners[t + 1]] > 0f || inside[g][corners[t + 2]] > 0f || Near(t)) && (!Hidden(t, g + 1) || long_ && Hangs(t)))
                    seen.Add(t);
            // What hangs below something shorter is still seen, even where it begins under that.
            bool Hangs(int t) => garment.Edges.Exists(e => e.Flap is { Legs: true } && MathF.Abs(e.In(b.Points[corners[t]])) < 0.05f);
            // One that lies across a corner of the outline may have no point inside.
            bool Near(int t) => MathF.Max(inside[g][corners[t]], MathF.Max(inside[g][corners[t + 1]], inside[g][corners[t + 2]])) > -0.02f;

            Func<Vector3, float>[] outline = [.. garment.Edges.Select(e => e.In)];
            Lay(outline, null, garment.Main, garment.Edges);
            foreach (var edge in garment.Edges)
                if (edge.Band > 0f)
                    Lay([.. outline, p => edge.Band - edge.In(p)], _ => edge.BandThick, edge.BandPaint, null);
            foreach (var patch in garment.Patches)
                Lay([.. outline, .. patch.In], patch.Thick, patch.Paint, null);

            // Everything of this garment that lies within all these cuts
            void Lay(Func<Vector3, float>[] cuts, Func<Vector3, float>? thick, Paint paint, List<Edge>? edges)
            {
                int group = out_.Group();
                foreach (int t in seen)
                {
                    // What is measured from the middle to both sides has a fold there, so nothing may lie across it.
                    float least = MathF.Min(b.Points[corners[t]].X, MathF.Min(b.Points[corners[t + 1]].X, b.Points[corners[t + 2]].X)), most = MathF.Max(b.Points[corners[t]].X, MathF.Max(b.Points[corners[t + 1]].X, b.Points[corners[t + 2]].X));
                    bool across = least < -0.0005f && most > 0.0005f;
                    One(t, across ? p => p.X : null);
                    if (across)
                        One(t, p => -p.X);
                }

                void One(int t, Func<Vector3, float>? half)
                {
                    shape.Clear();
                    for (int k = 0; k < 3; k++)
                    {
                        int i = corners[t + k];
                        shape.Add(new Corner { Plain = b.Points[i], At = pad[i], Out = ways[i], Off = off[g][i] + (thick?.Invoke(b.Points[i]) ?? 0f), Of = Grip.Of(b, i) });
                    }
                    if (half != null)
                        Clip(half, 0);
                    for (int c = 0; c < cuts.Length && shape.Count > 0; c++)
                        Clip(cuts[c], 1 << c);
                    if (shape.Count < 3)
                        return;
                    var side = Side(shape, b);
                    for (int k = 2; k < shape.Count; k++)
                        out_.Face(group, paint, side, shape[0], shape[k - 1], shape[k]);
                    var middle = Vector3.Zero;
                    foreach (var c in shape)
                        middle += c.Place / shape.Count;
                    for (int k = 0; k < shape.Count; k++)
                    {
                        Corner p = shape[k], q = shape[(k + 1) % shape.Count];
                        int shared = p.Cuts & q.Cuts;
                        if (shared == 0 || p.Place.DistanceSquaredTo(q.Place) < 1e-10f)
                            continue;
                        var edge = edges != null && System.Numerics.BitOperations.TrailingZeroCount(shared) is var which && which < edges.Count ? edges[which] : null;
                        if (edge?.Flap is { } flap)
                            out_.Hang(group, flap, p, q);
                        else
                            out_.Lip(group + 1, paint, side, p, q, edges == null ? 0.006f : 0.012f, middle);
                    }
                }
            }

            foreach (var pin in garment.Pins)
                if (Find(pin.From, pin.Way, off[g]) is { } there)
                    out_.Fix(pin, there);
            foreach (var sheet in garment.Sheets)
                out_.Drape(sheet, x =>
                {
                    // From behind. Where nobody has shoulders that broad, a little further in.
                    for (float k = 1f; k > 0.3f; k -= 0.1f)
                        if (Find(new Vector3(x * k, b.Measures.Arm + 0.03f - sheet.Low, -2f), Vector3.Back, off[g]) is { } there)
                            return there.Place;
                    return new Vector3(x, b.Measures.Arm + 0.03f, b.Measures.Front - 0.12f);
                });
        }
        out_.Finish();
        return made;

        void Clip(Func<Vector3, float> cut, int bit)
        {
            next.Clear();
            for (int i = 0; i < shape.Count; i++)
            {
                Corner p = shape[i], q = shape[(i + 1) % shape.Count];
                float dp = cut(p.Plain), dq = cut(q.Plain);
                if (dp >= 0f)
                    next.Add(p);
                if (dp >= 0f != dq >= 0f)
                    next.Add(p.To(q, dp / (dp - dq), bit));
            }
            (shape, next) = (next, shape);
        }

        Corner? Find(Vector3 from, Vector3 way, float[] far)
        {
            float nearest = float.MaxValue;
            Corner? found = null;
            for (int t = 0; t < corners.Length; t += 3)
            {
                var (i, j, k) = (corners[t], corners[t + 1], corners[t + 2]);
                if (PlainHead.Hit(from, way, b.Points[i], b.Points[j], b.Points[k]) is not { } d || d < 0f || d >= nearest)
                    continue;
                nearest = d;
                var p = from + way * d;
                float area = (b.Points[j] - b.Points[i]).Cross(b.Points[k] - b.Points[i]).Length();
                float wi = (b.Points[j] - p).Cross(b.Points[k] - p).Length() / area, wj = (b.Points[k] - p).Cross(b.Points[i] - p).Length() / area, wk = MathF.Max(0f, 1f - wi - wj);
                found = new Corner
                {
                    Plain = p, At = pad[i] * wi + pad[j] * wj + pad[k] * wk, Out = (ways[i] * wi + ways[j] * wj + ways[k] * wk).Normalized(), Off = far[i] * wi + far[j] * wj + far[k] * wk,
                    Of = Grip.Of(b, wi > wj && wi > wk ? i : wj > wk ? j : k),
                };
            }
            return found;
        }
    }

    private const int Turns = 24, Heights = 40;
    private const float HeightStep = 0.04f;
    private static int TurnOf(Vector3 p, BaseBody b) => (int)(Mathf.PosMod(MathF.Atan2(p.X, p.Z - b.Measures.Front) / MathF.Tau, 1f) * Turns) % Turns;

    /// <summary>The body without its hollows, as cloth would lie over it, and which way is out.</summary>
    private static (Vector3[] Points, Vector3[] Ways) Padded(Body body)
    {
        var (b, same) = (body.Base, body.Base.Same);
        int count = b.Points.Length;
        var own = PlainHead.NormalsOf(body.Points, b.Corners, same);
        var near = new HashSet<int>?[count];
        for (int t = 0; t < b.Corners.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int i = same[b.Corners[t + k]];
                var all = near[i] ??= [];
                all.Add(same[b.Corners[t + (k + 1) % 3]]);
                all.Add(same[b.Corners[t + (k + 2) % 3]]);
            }
        var at = (Vector3[])body.Points.Clone();
        float ankle = b.Left.Ankle.Y;
        for (int round = 0; round < 14; round++)
        {
            var was = (Vector3[])at.Clone();
            for (int i = 0; i < count; i++)
            {
                if (same[i] != i || near[i] is not { Count: > 0 } all)
                    continue;
                bool hand = b.Measures.OnArm(b.Points[i]) && b.Measures.Out(b.Points[i]) > b.Measures.Wrist, foot = b.Points[i].Y < ankle;
                if (hand && round >= 2 || !foot && round >= 8)
                    continue;
                var sum = Vector3.Zero;
                foreach (int j in all)
                    sum += was[j];
                sum = was[i].Lerp(sum / all.Count, 0.6f);
                // Only ever further out, or it would lie inside of the body.
                float further = MathF.Max(0f, (sum - body.Points[i]).Dot(own[i]));
                at[i] = body.Points[i] + own[i] * further + (sum - body.Points[i] - own[i] * (sum - body.Points[i]).Dot(own[i])) * 0.5f;
            }
        }
        for (int i = 0; i < count; i++)
            at[i] = at[same[i]];
        return (at, PlainHead.NormalsOf(at, b.Corners, same));
    }

    /// <summary>What a triangle belongs to, which decides how its picture is wound around: an arm, a leg, or the trunk.</summary>
    private enum Limb { Trunk, Arm, Leg }

    private static (Limb Limb, float Sign) Side(List<Corner> shape, BaseBody b)
    {
        var middle = Vector3.Zero;
        foreach (var c in shape)
            middle += c.Plain / shape.Count;
        float sign = middle.X < 0f ? -1f : 1f;
        return (b.Measures.OnArm(middle) ? Limb.Arm : middle.Y < b.Left.Hip.Y - 0.05f ? Limb.Leg : Limb.Trunk, sign);
    }

    /// <summary>Collects corners, so that neighbors share them.</summary>
    private sealed class Threads(Outfit made, BaseBody b)
    {
        private readonly Dictionary<(int Group, Vector3I At, Vector2I Uv), int> _known = [];
        private readonly Dictionary<(int Group, Vector3I At), Vector3> _ways = [];
        private readonly List<(int Group, Vector3I At)> _keys = [];
        private readonly BodyShape.Joints _left = b.Left;
        private int _groups;
        public float[,]? Reaches;
        /// <summary>How far everything reaches out that hangs down already.</summary>
        public readonly float[,] Hung = new float[Turns, Heights];

        private static int RowOf(float y, BaseBody b) => Math.Clamp((int)((b.Measures.Arm + 0.1f - y) / HeightStep), 0, Heights - 1);

        /// <summary>Remembers a line of something that hangs, so that all that comes later goes around it.</summary>
        private void Hangs(Vector3 from, Vector3 to)
        {
            for (int i = 0; i <= 4; i++)
            {
                var p = from.Lerp(to, i / 4f);
                float radius = new Vector2(p.X, p.Z - b.Measures.Front).Length();
                int turn = TurnOf(p, b), row = RowOf(p.Y, b);
                for (int t = -1; t <= 1; t++)
                    Hung[(turn + t + Turns) % Turns, row] = MathF.Max(Hung[(turn + t + Turns) % Turns, row], radius);
            }
        }

        /// <summary>A place moved out of the way of whatever is worn below.</summary>
        private Vector3 Clear(Vector3 at, float room)
        {
            var flat = new Vector2(at.X, at.Z - b.Measures.Front);
            float needs = Reaches![TurnOf(at, b), RowOf(at.Y, b)] + room;
            return flat.Length() < needs ? at + new Vector3(flat.X, 0f, flat.Y).Normalized() * (needs - flat.Length()) : at;
        }


        /// <summary>Light goes smoothly over everything in one group. The next number is for its edges.</summary>
        public int Group() => (_groups += 2) - 2;

        /// <summary>How far around an arm a place is, from the back of the hand on.</summary>
        private float OfArm(Vector3 p) => MathF.Atan2(b.Measures.Around(p).From.Z, b.Measures.Over(p));

        private Vector2 Wound(in Corner c, (Limb Limb, float Sign) side, float near)
        {
            var p = c.Plain;
            var core = side.Limb == Limb.Leg ? b.Measures.Bone(p) : default;
            // How far around, how many steps of 10 cm that takes, and how far along
            (float turn, float steps, float along) = side.Limb switch
            {
                Limb.Arm => (OfArm(p), 3f, b.Measures.Out(p)),
                Limb.Leg => (MathF.Atan2(p.X - core.X, p.Z - core.Z), 5f, -p.Y),
                _ => (MathF.Atan2(p.X, p.Z - _left.Hip.Z), 9f, -p.Y),
            };
            // Without tearing where it comes full circle
            if (!float.IsNaN(near))
                turn += turn - near > MathF.PI ? -MathF.Tau : turn - near < -MathF.PI ? MathF.Tau : 0f;
            return new Vector2(turn / MathF.Tau * steps, along * 10f);
        }

        private static float Turn(Vector2 uv, Limb limb) => uv.X * MathF.Tau / (limb switch { Limb.Arm => 3f, Limb.Leg => 5f, _ => 9f });

        private int Put(int group, Vector3 at, Vector2 uv, in Paint paint, in Grip of, float sways = 0f)
        {
            var place = (Vector3I)(at * 8000f).Round();
            var key = (group, place, (Vector2I)(uv * 200f).Round());
            if (_known.TryGetValue(key, out int there))
                return there;
            _known[key] = there = made.Points.Count;
            made.Points.Add(at);
            made.Uv.Add(uv);
            made.Paints.Add(paint);
            made.Sways.Add(sways);
            for (int k = 0; k < 4; k++)
            {
                made.Bones.Add(of.Bones[k]);
                made.Weights.Add(of.Weights[k]);
            }
            _keys.Add((group, place));
            return there;
        }

        /// <param name="outward">Roughly which way its outside faces.</param>
        private void Three(int i, int j, int k, Vector3 outward)
        {
            if (i == j || j == k || i == k)
                return;
            var normal = (made.Points[k] - made.Points[i]).Cross(made.Points[j] - made.Points[i]);
            if (normal.Dot(outward) < 0f)
                (j, k, normal) = (k, j, -normal);
            foreach (int c in (ReadOnlySpan<int>)[i, j, k])
            {
                made.Corners.Add(c);
                _ways[_keys[c]] = _ways.GetValueOrDefault(_keys[c]) + normal;
            }
        }

        public void Face(int group, in Paint paint, (Limb Limb, float) side, in Corner p, in Corner q, in Corner r)
        {
            var up = Wound(p, side, float.NaN);
            float near = Turn(up, side.Limb);
            Three(Put(group, p.Place, up, paint, p.Of), Put(group, q.Place, Wound(q, side, near), paint, q.Of), Put(group, r.Place, Wound(r, side, near), paint, r.Of), p.Out + q.Out + r.Out);
        }

        /// <summary>Closes an edge towards the body, so that cloth looks as thick as it is.</summary>
        public void Lip(int group, in Paint paint, (Limb Limb, float) side, in Corner p, in Corner q, float deep, Vector3 from)
        {
            var up = Wound(p, side, float.NaN);
            var uq = Wound(q, side, Turn(up, side.Limb));
            Vector3 pi = p.Place - p.Out * MathF.Min(deep, p.Off - 0.001f), qi = q.Place - q.Out * MathF.Min(deep, q.Off - 0.001f);
            var way = (q.Place - p.Place).Cross(p.Out);
            way = way.Dot(p.Place - from) < 0f ? -way : way;
            int a = Put(group, p.Place, up, paint, p.Of), c = Put(group, q.Place, uq, paint, q.Of), d = Put(group, qi, uq, paint, q.Of), e = Put(group, pi, up, paint, p.Of);
            Three(a, c, d, way);
            Three(a, d, e, way);
        }

        public void Hang(int group, Flap flap, in Corner p, in Corner q)
        {
            int rows = flap.Rows;
            Span<int> last = stackalloc int[2], now = stackalloc int[2];
            Span<Vector3> before = stackalloc Vector3[2];
            bool arm = b.Measures.OnArm(p.Plain);
            float Around(Vector3 at) => arm ? OfArm(at) : MathF.Atan2(at.X, at.Z - _left.Hip.Z);
            float turnP = Around(p.Plain), turnQ = Around(q.Plain);
            turnQ += turnQ - turnP > MathF.PI ? -MathF.Tau : turnQ - turnP < -MathF.PI ? MathF.Tau : 0f;
            var outward = p.Out + q.Out;
            for (int row = 0; row <= rows; row++)
            {
                float share = row / (float)rows;
                bool hem = flap.Hem > 0f && row == rows;
                for (int side = 0; side < 2; side++)
                {
                    var c = side == 0 ? p : q;
                    float turn = side == 0 ? turnP : turnQ, tall = flap.Long(turn);
                    var (way, far) = flap.Goes(c.Plain);
                    var at = c.Place + way * (tall * share) + far * (flap.Flares * share + flap.Folds * share * MathF.Sin(turn * 11f));
                    if (Reaches != null && flap.Legs && row > 0)
                        at = Clear(at, 0.012f + 0.012f * share);
                    made.Binds |= flap.Legs && at.Y < b.Measures.Knee - 0.08f;
                    if (!arm && row > 0)
                        Hangs(before[side], at);
                    before[side] = at;
                    var uv = new Vector2(turn / MathF.Tau * 9f, -c.Plain.Y * 10f + tall * share * 10f);
                    if (!flap.Legs || row == 0)
                    {
                        now[side] = Put(group, at, uv, flap.Paint, c.Of);
                        continue;
                    }
                    // The lower it hangs, the more the legs move it.
                    float legs = MathF.Min(0.93f, 0.3f + 0.7f * MathF.Min(1f, tall * share / 0.12f)), left = HeadShape.Step(-0.045f, 0.045f, c.Plain.X * MathF.Sign(_left.Hip.X));
                    var grip = new Grip { Bones = new(b.HipBind, b.LeftLegBind, b.RightLegBind, 0), Weights = new(1f - legs, legs * left, legs * (1f - left), 0f) };
                    // Below the knees it goes with the shins, or they would show behind it with every step.
                    float shins = 0.85f * HeadShape.Step(b.Measures.Knee + 0.06f, b.Measures.Knee - 0.12f, at.Y);
                    if (shins > 0f)
                        grip = grip.To(new Grip { Bones = new(b.LeftShinBind, b.RightShinBind, 0, 0), Weights = new(left, 1f - left, 0f, 0f) }, shins);
                    now[side] = Put(group, at, uv, flap.Paint, c.Of.To(grip, MathF.Min(1f, share * 3f)));
                }
                if (row > 0)
                {
                    Three(last[0], last[1], now[1], outward);
                    Three(last[0], now[1], now[0], outward);
                }
                (last[0], last[1]) = (now[0], now[1]);
            }
        }

        /// <param name="start">Where it lies on the shoulders, by how far from the middle.</param>
        public void Drape(Sheet sheet, Func<float, Vector3> start)
        {
            const int rows = 10;
            made.Blows = true;
            float middle = (sheet.From + sheet.To) / 2f, half = (sheet.To - sheet.From) / 2f, longest = 0f;
            // Its edge has columns and a row of its own, so that it is as broad everywhere.
            var across = new List<float> { 0f };
            float edge = sheet.Hem / (2f * (half + sheet.Spreads));
            if (sheet.Hem > 0f)
                across.Add(edge);
            for (int i = 1; i < sheet.Columns; i++)
                across.Add(Mathf.Lerp(edge, 1f - edge, i / (float)sheet.Columns));
            if (sheet.Hem > 0f)
                across.Add(1f - edge);
            across.Add(1f);
            foreach (float s in across)
                longest = MathF.Max(longest, sheet.Long(s));
            var at = new Vector3[across.Count, rows + 1];
            for (int c = 0; c < across.Count; c++)
            {
                float s = across[c], side = s * 2f - 1f, tall = sheet.Long(s);
                var from = start(middle + half * side) + new Vector3(0f, 0f, -0.004f - sheet.Lift);
                for (int row = 0; row <= rows; row++)
                {
                    float share = Down(row, tall), far = tall * share / 0.9f;
                    var p = from + new Vector3(side * sheet.Spreads * far, -tall * share, -sheet.Back * far - sheet.Folds * MathF.Min(1f, far * 1.6f) * (0.5f + 0.5f * MathF.Cos(side * half * 52f)));
                    if (row > 0)
                    {
                        p = Clear(p, 0.016f + sheet.Lift);
                        // Cloth hangs straight down from what stands out most, instead of going in again below.
                        p.Z = MathF.Min(p.Z, at[c, row - 1].Z);
                    }
                    at[c, row] = p;
                }
            }
            float Down(int row, float tall) => sheet.Hem <= 0f ? row / (float)rows : row == rows ? 1f : row / (float)(rows - 1) * (1f - sheet.Hem / MathF.Max(tall, sheet.Hem * 2f));

            Grip Holds(Vector3 p)
            {
                // The shoulders carry it, then the hips, and far down the legs push it a little.
                float hips = HeadShape.Step(b.Measures.Arm - 0.1f, b.Measures.Hip, p.Y), legs = 0.42f * HeadShape.Step(b.Measures.Hip, b.Measures.Knee, p.Y), left = HeadShape.Step(-0.2f, 0.2f, p.X * MathF.Sign(_left.Hip.X));
                return new Grip { Bones = new(b.BackBind, b.HipBind, b.LeftLegBind, b.RightLegBind), Weights = new(1f - hips, hips * (1f - legs), hips * legs * left, hips * legs * (1f - left)) };
            }
            float Sways(float below) => MathF.Pow(Math.Clamp(below / 0.9f, 0f, 1f), 1.4f);
            int plain = Group(), hem = Group();
            for (int c = 0; c + 1 < across.Count; c++)
                for (int row = 0; row < rows; row++)
                {
                    bool border = sheet.Hem > 0f && (c == 0 || c == across.Count - 2 || row == rows - 1);
                    int Knot(int x, int y) => Put(border ? hem : plain, at[x, y], new Vector2(at[x, 0].X * 10f, (at[x, 0].Y - at[x, y].Y) * 10f), border ? sheet.HemPaint : sheet.Paint, Holds(at[x, y]), Sways(at[x, 0].Y - at[x, y].Y));
                    int i = Knot(c, row), j = Knot(c + 1, row), k = Knot(c + 1, row + 1), l = Knot(c, row + 1);
                    Three(i, j, k, Vector3.Forward);
                    Three(i, k, l, Vector3.Forward);
                }
            for (int c = 0; c < across.Count; c++)
                for (int row = 1; row <= rows; row++)
                    Hangs(at[c, row - 1], at[c, row]);
            if (sheet.Sign > 0)
                Mark();

            // A sign, laid onto it
            void Mark()
            {
                int group = Group();
                float size = MathF.Min(0.12f, half * 0.55f), high = MathF.Min(0.3f, longest * 0.42f);
                float Edge(float turn) => size * sheet.Sign switch
                {
                    1 => 1f, 2 => 0.75f / (MathF.Abs(MathF.Cos(turn)) + MathF.Abs(MathF.Sin(turn))) * 1.33f, 3 => 0.68f + 0.42f * MathF.Pow(MathF.Abs(MathF.Cos(turn * 2.5f)), 3f), _ => 0.72f + 0.25f * MathF.Cos(turn * 4f),
                };
                const int turns = 30, rings = 5;
                int Dot(int turn, int ring)
                {
                    float a = turn * MathF.Tau / turns, r = Edge(a) * (sheet.Sign == 1 ? 0.62f + 0.38f * ring / rings : ring / (float)rings);
                    float x = MathF.Sin(a) * r, y = high - MathF.Cos(a) * r;
                    var p = Spot(x, y) + new Vector3(0f, 0f, -0.004f);
                    return Put(group, p, new Vector2(x, y) * 10f, sheet.HemPaint, Holds(p), Sways(y));
                }
                for (int t = 0; t < turns; t++)
                    for (int ring = 0; ring < rings; ring++)
                    {
                        int i = Dot(t, ring), j = Dot((t + 1) % turns, ring), k = Dot((t + 1) % turns, ring + 1), l = Dot(t, ring + 1);
                        Three(i, j, k, Vector3.Forward);
                        Three(i, k, l, Vector3.Forward);
                    }
            }
            // The place that far from its middle and below its start
            Vector3 Spot(float x, float y)
            {
                var found = Vector3.Zero;
                for (int c = 0; c + 1 < across.Count; c++)
                {
                    Vector3 p = Along(c, y), q = Along(c + 1, y);
                    if (c == 0 || x + middle >= p.X)
                        found = p.Lerp(q, Math.Clamp((x + middle - p.X) / MathF.Max(1e-4f, q.X - p.X), 0f, 1f));
                }
                return found;
            }
            Vector3 Along(int c, float y)
            {
                for (int row = 0; row < rows; row++)
                    if (at[c, 0].Y - at[c, row + 1].Y >= y || row == rows - 1)
                        return at[c, row].Lerp(at[c, row + 1], Math.Clamp((at[c, 0].Y - y - at[c, row].Y) / MathF.Min(-1e-4f, at[c, row + 1].Y - at[c, row].Y), 0f, 1f));
                return at[c, 0];
            }
        }

        public void Fix(Pin pin, in Corner there)
        {
            var out_ = there.Out;
            var up = (Vector3.Up - out_ * out_.Y) is var u && u.LengthSquared() > 0.02f ? u.Normalized() : (Vector3.Back - out_ * out_.Z).Normalized();
            var turn = new Basis(up.Cross(out_), up, out_);
            Span<int> three = stackalloc int[3];
            for (int i = 0; i < pin.Shape.Length; i += 3)
            {
                int group = Group();
                var middle = turn * ((pin.Shape[i] + pin.Shape[i + 1] + pin.Shape[i + 2]) / 3f);
                for (int k = 0; k < 3; k++)
                    three[k] = Put(group, there.Place + turn * pin.Shape[i + k], new Vector2(pin.Shape[i + k].X, pin.Shape[i + k].Y) * 10f, pin.Paint, there.Of);
                Three(three[0], three[1], three[2], middle - turn * new Vector3(0f, 0f, -0.002f));
            }
        }

        public void Finish()
        {
            foreach (var key in _keys)
                made.Normals.Add(_ways.GetValueOrDefault(key, Vector3.Up).Normalized());
        }
    }
}
