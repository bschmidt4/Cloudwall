using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>What an island where nobody ever built is known for, apart from what lies on it.</summary>
public enum Landform : byte
{
    None,
    /// <summary>A bridge of rock that one can walk under.</summary>
    Arch,
    /// <summary>A mound that is hollow, with a chest at its end.</summary>
    Cave,
    /// <summary>Thin rocks with wide tops, close together.</summary>
    Pillars,
    /// <summary>Small islands all around, with bridges to most of them.</summary>
    Islets,
    /// <summary>A mountain in the middle that lava runs out of. The ground itself has that shape.</summary>
    Volcano,
    /// <summary>Tall rocks that float at all heights around and above it, with vines that hang from them, water that falls from some, and a way up from one to the next.</summary>
    Hanging,
    /// <summary>A hole that a way winds down into. The ground itself has that shape.</summary>
    Shaft,
    /// <summary>Mushrooms as high as houses, with poison air between them and a cave where it is clean.</summary>
    Spores,
}

/// <summary>What the surface of a <see cref="Crag"/> is: the ground of the island, or something alive.</summary>
public enum CragSkin : byte { Ground, Mushroom }

/// <summary>A vine or a thin fall of water that hangs from a rock.</summary>
/// <param name="Way">Away from the rock, as a unit vector.</param>
public readonly record struct Hang(Vector3 At, Vector2 Way, float Length, float Wide, bool Water);

/// <summary>Rock that the ground of an island can't be, as that has only one height at each place: a surface that is drawn just like the ground.</summary>
/// <param name="Corners">Triangles, clockwise from outside.</param>
/// <param name="Light">How much light reaches each point, from 0 to 1. It is dark inside. On a mushroom: 0 on its stem, 0.5 below its cap, and 1 on top.</param>
public sealed record Crag(Vector3[] Points, int[] Corners, float[] Light, CragSkin Skin = CragSkin.Ground);

/// <summary>Shapes the rocks of one island, and lists what of them is solid.</summary>
internal sealed partial class Carver(uint seed, Biome biome, float radius, Func<float, float, float> ground)
{
    private const float Tau = MathF.Tau, Pi = MathF.PI;
    private readonly List<Crag> _crags = [];
    private readonly List<Plot> _plots = [];
    private readonly List<Hang> _hangs = [];
    private readonly List<ChestSpot> _chests = [];
    private readonly Yard _yard = new();
    private readonly List<SolidBox> _cores = [];
    private readonly Noise _noise = new(seed ^ 0xC4A6u);
    private Dice _dice = new(seed ^ 0xC4A61Eu);

    /// <summary>All of it, or null if there was no room for anything.</summary>
    public Town? Done() => _crags.Count + _chests.Count == 0 ? null : new Town
    {
        Ground = ground, Theme = IslandTheme.Wild, Look = default, Folk = IslandFolk.Nobody, Event = IslandEvent.None, Landmark = IslandLandmark.None, Fires = [], Pens = [], Works = [],
        Parts = _yard.Parts, Solids = _yard.Solids, Chests = _chests, Sails = [], Levels = [], Stands = [], Squares = [], Trees = [], Plots = _plots, Houses = 0, Crags = _crags, Cores = _cores, Hangs = _hangs, Airs = _airs,
    };

    private static Vector3 Up(Vector2 at, float y) => new(at.X, y, at.Y);
    private static Vector3 Snap(Vector3 v) => new(MathF.Round(v.X * 64f) / 64f, MathF.Round(v.Y * 64f) / 64f, MathF.Round(v.Z * 64f) / 64f);

    /// <summary>From about -1 to 1, and never the same twice along a rock.</summary>
    private float Rough(Vector3 p, float each) => _noise.Fractal((p.X + p.Y * 0.6f) / each, (p.Z - p.Y * 0.8f) / each, 3);

    /// <summary>A surface of rows with as many points each.</summary>
    /// <param name="outward">Which way it looks from there.</param>
    private void Surface(int rows, int columns, bool closed, Func<int, int, Vector3> at, Func<Vector3, Vector3> outward, Func<int, float>? light = null, CragSkin skin = CragSkin.Ground)
    {
        var points = new Vector3[rows * columns];
        var lights = new float[points.Length];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
                (points[r * columns + c], lights[r * columns + c]) = (at(r, c), light?.Invoke(r) ?? 1f);
        // All of them go the same way around, so most of them tell which way is right, even where it folds over a little.
        var corners = new List<int>();
        float right = 0f;
        void Triangle(int a, int b, int c)
        {
            Vector3 p = points[a], q = points[b], s = points[c], facing = Vector3.Cross(p - s, p - q);
            if (facing.LengthSquared() < 1e-8f)
                return;
            right += facing.Length() * MathF.Sign(Vector3.Dot(facing, outward((p + q + s) / 3f)));
            corners.AddRange([a, b, c]);
        }
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c < (closed ? columns : columns - 1); c++)
            {
                int n = (c + 1) % columns, a = r * columns, b = a + columns;
                Triangle(a + c, b + c, b + n);
                Triangle(a + c, b + n, a + n);
            }
        for (int i = 0; right < 0f && i < corners.Count; i += 3)
            (corners[i + 1], corners[i + 2]) = (corners[i + 2], corners[i + 1]);
        _crags.Add(new Crag(points, [.. corners], lights, skin));
    }

    private void Core(SolidBox box)
    {
        _yard.Solids.Add(box);
        _cores.Add(box);
    }

    /// <param name="x">Which way its width goes, and <paramref name="z"/> its depth.</param>
    private void Solid(Vector3 center, Vector3 size, Vector3 x, Vector3 y, Vector3 z) =>
        Core(new SolidBox(Snap(center), Snap(size), Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f)))));

    private void Upright(Vector2 at, float low, float high, float wide, float yaw) =>
        Core(new SolidBox(Snap(Up(at, (low + high) / 2f)), Snap(new Vector3(wide, high - low, wide)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));

    private Mason At(Vector3 place, float yaw) => new(_yard, new Mason.Job(new Dice(seed + (uint)_yard.Parts.Count), _noise) { Rich = true, Middle = place }, place, yaw);

    private static Vector2 Toward(float angle) => new(MathF.Sin(angle), MathF.Cos(angle));

    /// <summary>Whether there is land all around, and none of it much higher than the rest.</summary>
    public bool Even(Vector2 at, float reach, float most)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i <= 16; i++)
        {
            var p = i == 0 ? at : at + Toward(i * Tau / 8f) * reach * (i <= 8 ? 0.5f : 1f);
            float y = ground(p.X, p.Y);
            if (!float.IsFinite(y))
                return false;
            (low, high) = (MathF.Min(low, y), MathF.Max(high, y));
        }
        return high - low <= most;
    }

    /// <summary>A bridge of rock over whoever walks below it.</summary>
    /// <returns>Whether there was land below both of its feet.</returns>
    public bool Arch(Vector2 middle, float yaw)
    {
        float larger = MathF.Min(1.5f, MathF.Max(1f, radius / 85f)), half = _dice.Between(7.5f, 11f) * larger, high = half * _dice.Between(0.85f, 1.2f), thick = _dice.Between(1.7f, 2.3f) * larger;
        Vector2 aside = Toward(yaw), ahead = new(aside.Y, -aside.X);
        float left = ground(middle.X - aside.X * half, middle.Y - aside.Y * half), right = ground(middle.X + aside.X * half, middle.Y + aside.Y * half);
        foreach (int s in (ReadOnlySpan<int>)[-1, 1])
            if (!Even(middle + aside * s * half, thick * 1.8f, 7f))
                return false;
        const float past = 0.28f;
        Vector3 Path(float t) => Up(middle + aside * MathF.Cos(t) * half, float.Lerp(left, right, (1f + MathF.Cos(t)) / 2f) + MathF.Sin(t) * high) + Up(ahead * MathF.Sin(t * 2f + seed % 7) * 0.9f, 0f);
        float Thick(float t) => thick * (0.72f + 0.75f * MathF.Pow(MathF.Abs(MathF.Cos(t)), 3f));
        Vector3 across = Up(ahead, 0f);
        (Vector3 N, Vector3 U, Vector3 T) Frame(float t)
        {
            var way = Vector3.Normalize(Path(t + 0.02f) - Path(t - 0.02f));
            var n = Vector3.Normalize(across - way * Vector3.Dot(across, way));
            return (n, Vector3.Cross(way, n), way);
        }
        const int rows = 40, columns = 18;
        float Along(int r) => float.Lerp(-past, Pi + past, r / (rows - 1f));
        Surface(rows, columns, true, (r, c) =>
        {
            float t = Along(r), q = c * Tau / columns;
            var (n, u, _) = Frame(t);
            var off = (n * MathF.Cos(q) * 1.25f + u * MathF.Sin(q)) * Thick(t);
            var p = Path(t) + off;
            return p + Vector3.Normalize(off) * Rough(p, 3.4f) * 0.55f * thick * 0.6f;
        }, mid =>
        {
            // Away from the closest place of its middle line
            Vector3 best = default;
            float least = float.MaxValue;
            for (int r = 0; r < rows; r++)
                if (Path(Along(r)) is var p && Vector3.DistanceSquared(p, mid) < least)
                    (best, least) = (p, Vector3.DistanceSquared(p, mid));
            return mid - best;
        });
        const int parts = 12;
        for (int i = 0; i < parts; i++)
        {
            float t = float.Lerp(-past, Pi + past, (i + 0.5f) / parts), each = (Pi + 2f * past) / parts;
            var (n, u, way) = Frame(t);
            float length = Vector3.Distance(Path(t - each / 2f), Path(t + each / 2f));
            Solid(Path(t), new Vector3(Thick(t) * 2.15f, Thick(t) * 1.75f, length * 1.18f), n, u, way);
        }
        foreach (int s in (ReadOnlySpan<int>)[-1, 1])
            _plots.Add(new Plot(middle + aside * s * half, new Vector2(thick * 1.7f), yaw));
        return true;
    }

    /// <summary>A mound of rock that is hollow. Its way in looks along its yaw, and whatever it hides is a little before its end.</summary>
    /// <returns>Whether there was room for it.</returns>
    public bool Cave(Vector3 hides, float yaw)
    {
        const float half = 7.5f, wide = 6.4f, high = 6f, within = 2.9f, tall = 3.7f, end = -4.6f;
        Vector2 way = Toward(yaw), side = new(way.Y, -way.X), middle = new Vector2(hides.X, hides.Z) + way * 1.9f;
        float floor = hides.Y;
        for (float z = end; z <= half + 3f; z += 1.5f)
            for (int s = -1; s <= 1; s++)
                if (middle + way * z + side * s * within is var p && !(ground(p.X, p.Y) - floor is > -1.1f and < 0.75f))
                    return false;
        for (int i = 0; i < 12; i++)
            if (middle + Toward(i * Tau / 12f) * 9f is var p && !(ground(p.X, p.Y) - floor is > -3f and < 3f))
                return false;
        Vector3 forward = Up(way, 0f), right = Up(side, 0f);
        // Once around over the top, from below the ground on one side to below it on the other
        const int columns = 21, rows = 16;
        (float Cos, float Sin, float Down) Around(int c)
        {
            float t = Math.Clamp((c - 2) / (columns - 5f), 0f, 1f) * Pi;
            return (MathF.Cos(t), MathF.Pow(MathF.Max(0f, MathF.Sin(t)), 0.8f), c is 0 or columns - 1 ? 3.5f : c is 1 or columns - 2 ? 1.4f : 0f);
        }
        // Its front leans back, and is broken off unevenly.
        float Front(int c) => Around(c) is var (cos, sin, _) ? half - 2.2f * sin + 1.1f * _noise.Fractal(cos * 2.6f + seed % 97, sin * 2.6f, 3) : half;
        Vector3 Outer(float z, float cos, float sin, float down)
        {
            float back = MathF.Max(0f, -z / half), size = z > 0f ? 1f - 0.1f * z / half : MathF.Sqrt(MathF.Max(0f, 1f - back * back));
            var p = Up(middle, floor) + forward * z + right * cos * wide * size * (1f + 0.13f * (1f - sin)) + Vector3.UnitY * (sin * high * size - down);
            var off = right * cos + Vector3.UnitY * sin;
            return p + off * (Rough(p, 4f) * 1.1f + 0.3f);
        }
        Vector3 Inner(float z, float cos, float sin, float down)
        {
            float back = Math.Clamp((z - end) / 3f, 0f, 1f), size = MathF.Sqrt(1f - (1f - back) * (1f - back));
            var p = Up(middle, floor) + forward * z + right * cos * within * size + Vector3.UnitY * (sin * tall * (0.35f + 0.65f * size) * (back > 0f ? 1f : 0f) - down);
            return p + (right * cos + Vector3.UnitY * sin) * (Rough(p, 2.4f) * 0.4f + 0.12f) * back;
        }
        Vector3 Of(Func<float, float, float, float, Vector3> which, float z, int c) => Around(c) is var (cos, sin, down) ? which(z, cos, sin, down) : default;
        var axis = Up(middle, floor + 1.4f);
        Vector3 Away(Vector3 p) => p - axis - forward * MathF.Max(0f, Vector3.Dot(p - axis, forward));
        Surface(rows, columns, false, (r, c) => Of(Outer, float.Lerp(Front(c), -half, r / (rows - 1f)), c), Away);
        Surface(rows, columns, false, (r, c) => Of(Inner, float.Lerp(Front(c), end, r / (rows - 1f)), c),
            p => axis + forward * Math.Clamp(Vector3.Dot(p - axis, forward), end + 2.5f, half) - p, r => float.Lerp(0.8f, 0.3f, MathF.Min(1f, r / 7f)));
        Surface(5, columns, false, (r, c) =>
        {
            Vector3 a = Of(Outer, Front(c), c), b = Of(Inner, Front(c), c), p = Vector3.Lerp(a, b, r / 4f);
            return r is 0 or 4 ? p : p + forward * (0.5f + 0.7f * Rough(p, 1.8f));
        }, _ => forward);

        const int parts = 7, long1 = 4;
        float each = (half - end) / long1;
        for (int k = 0; k < long1; k++)
            for (int i = 0; i < parts; i++)
            {
                float z = half - (k + 0.5f) * each;
                Vector3 On(Func<float, float, float, float, Vector3> which, float t) => which(z, MathF.Cos(t), MathF.Pow(MathF.Max(0f, MathF.Sin(t)), 0.8f), 0f);
                float t0 = i * Pi / parts, t1 = (i + 1) * Pi / parts, t = (t0 + t1) / 2f;
                // The end of it is narrower, and there the rock is only thicker.
                Vector3 a = On(Inner, t), b = On(Outer, t), out1 = Vector3.Normalize(b - a), along = Vector3.Normalize(Vector3.Cross(out1, forward));
                float thick = MathF.Max(0.8f, Vector3.Distance(a, b) * 0.88f), length = (Vector3.Distance(On(Inner, t0), On(Inner, t1)) + Vector3.Distance(On(Outer, t0), On(Outer, t1))) * 0.55f;
                Solid(a + out1 * (thick / 2f + 0.05f), new Vector3(length, thick, each * 1.03f), along, out1, Vector3.Cross(along, out1));
            }
        Solid(Up(middle, floor + 1.2f) + forward * (end - 0.8f), new Vector3(wide * 1.15f, 5.4f, 1.8f), right, Vector3.UnitY, Vector3.Cross(right, Vector3.UnitY));

        var its = Colors(Style.Hue(_dice.Between(0f, 1f), 0.75f, 1.5f));
        foreach (var (x, z, size) in (ReadOnlySpan<(float, float, float)>)[(-2.3f, -2.6f, 0.8f), (2.35f, -1.2f, 0.95f), (-2.5f, 1.6f, 0.6f), (2.5f, 3.8f, 0.55f), (-3.9f, 8.3f, 0.9f)])
            if (middle + side * x + way * z is var p)
                TownPlan.Set(At(Snap(Up(p, ground(p.X, p.Y) - 0.1f)), yaw + x), Kit.Crystal, its, size);
        _plots.Add(new Plot(middle + way * 0.8f, new Vector2(wide + 0.6f, half + 1.4f), yaw));
        return true;
    }

    private Style Colors(Vector3 accent) => Style.Of((IslandLook)_dice.Next(Enum.GetValues<IslandLook>().Length), biome, ref _dice) with { Accent = accent };

    /// <summary>Thin rocks with wide tops that stand close together.</summary>
    public void Pillars(Vector2 middle)
    {
        float larger = MathF.Min(1.6f, MathF.Max(1f, radius / 85f));
        int many = 6 + _dice.Next(5);
        var all = new List<(Vector2 At, float Cap)>();
        for (int i = 0; i < many * 8 && all.Count < many; i++)
        {
            var at = middle + _dice.InDisc(15f * larger);
            // One or two are much larger than the others.
            float size = (all.Count < 2 ? _dice.Between(1.2f, 1.6f) : _dice.Between(0.6f, 1.05f)) * larger, high = 9.5f * size * _dice.Between(0.85f, 1.2f), neck = 1.15f * size, cap = neck * _dice.Between(1.9f, 2.5f), turn = _dice.Between(0f, Tau);
            if (!Even(at, neck * 2f, 3.5f) || all.Exists(o => Vector2.Distance(o.At, at) < o.Cap + cap + 0.6f))
                continue;
            all.Add((at, cap));
            float foot = ground(at.X, at.Y);
            var lean = Toward(turn) * _dice.Between(0f, 0.09f) * high;
            (float Out, float Up)[] line = [(neck * 2.3f, -2.5f), (neck * 1.7f, 0.1f), (neck * 1.15f, high * 0.2f), (neck, high * 0.42f), (neck * 0.85f, high * 0.62f), (neck * 1.05f, high * 0.72f), (cap * 0.82f, high * 0.78f), (cap, high * 0.86f), (cap * 0.93f, high * 0.95f), (cap * 0.6f, high), (cap * 0.02f, high * 1.02f)];
            const int columns = 16;
            Vector3 Mid(float up) => Up(at + lean * MathF.Max(0f, up / high), foot + up);
            Surface(line.Length, columns, true, (r, c) =>
            {
                var p = Mid(line[r].Up) + Up(Toward(turn + c * Tau / columns) * line[r].Out, 0f);
                return p + Up(Toward(turn + c * Tau / columns), 0f) * Rough(p, 2.2f) * line[r].Out * 0.32f;
            }, p => p.Y > foot + high * 0.93f ? Vector3.UnitY + (p - Mid(high)) * 0.1f : (p - Mid(p.Y - foot)) with { Y = 0f });
            for (int k = 0; k < 3; k++)
                if (Mid(high * (0.13f + 0.25f * k)) is var p)
                    Upright(new Vector2(p.X, p.Z), foot + high * 0.25f * k - (k == 0 ? 2f : 0f), foot + high * 0.25f * (k + 1), neck * (k == 0 ? 2.3f : 1.75f), turn);
            if (Mid(high * 0.88f) is var top)
                for (int k = 0; k < 2; k++)
                    Upright(new Vector2(top.X, top.Z), foot + high * 0.75f, foot + high * 0.99f, cap * 1.5f, turn + k * Pi / 4f);
            _plots.Add(new Plot(at, new Vector2(neck * 1.7f), turn));
        }
    }

    /// <summary>Small islands around a larger one, with bridges to all but one of them.</summary>
    /// <param name="edge">How far the land reaches in a direction, as a unit vector.</param>
    /// <param name="falls">Where a river falls off, if there is one.</param>
    public void Islets(Func<Vector2, float> edge, Vector2? falls)
    {
        float larger = MathF.Max(0.8f, radius / 85f), first = _dice.Between(0f, Tau);
        int many = Math.Clamp((int)(radius / 14f), 4, 8);
        var all = new List<(Vector3 Top, float Reach)>();
        var stone = Colors(Style.Hue(_dice.Between(0f, 1f), 0.6f, 1.1f));
        int alone = _dice.Next(many);
        for (int i = 0; i < many; i++)
        {
            var way = Toward(first + (i + _dice.Between(-0.22f, 0.22f)) * Tau / many);
            if (falls is { } fall && Vector2.Dot(Vector2.Normalize(fall), way) > 0.93f)
                continue;
            float shore = edge(way), reach = _dice.Between(5f, 9.5f) * larger, far = MathF.Min(radius - reach * 1.05f, shore + reach + _dice.Between(7f, 15f) * larger), gap = far - reach - shore;
            if (gap < 3.5f)
                continue;
            if (Brink(way, shore) is not var (start, high))
                continue;
            float steep = _dice.Between(-0.2f, 0.26f) * gap;
            var top = Snap(Up(way * far, high + steep));
            Islet(top, reach, first + i, reach * _dice.Between(1.1f, 1.9f));
            all.Add((top, reach));
            if (i != alone)
                Bridge(Up(start, high + 0.04f), Up(way * (shore + 0.4f), high + 0.04f), top - Up(way * reach * 0.88f * Rim(top, -way, reach), -0.04f), top - Up(way * reach * 0.66f, -0.04f), stone);
            Kit[] things = [Kit.Crystal, Kit.StoneLamp, Kit.Nest, Kit.Menhir, Kit.Toadstool, Kit.Swords, Kit.Blocks, Kit.Hive, Kit.Torii];
            TownPlan.Set(At(top - new Vector3(0f, 0.03f, 0f), MathF.Atan2(-way.X, -way.Y)), things[(int)((seed + i * 3u) % (uint)things.Length)], stone, i == alone ? 1.5f : 1.15f);
        }
    }

    /// <summary>Where a bridge can start: from there on the land is no longer higher farther out.</summary>
    private (Vector2 Start, float High)? Brink(Vector2 way, float shore)
    {
        float high = float.MinValue;
        for (float back = 0.8f; back < 12f; back += 0.8f)
            if (way * (shore - back) is var p && ground(p.X, p.Y) is var y && float.IsFinite(y))
            {
                if (back > 2.4f && y >= high - 0.05f)
                    return (p, y);
                high = MathF.Max(high, y);
            }
        return null;
    }

    /// <summary>Rocks that float at all heights. One can climb from the land to a chest on the last of some of them. The others are only there to be seen, or for those who fly.</summary>
    public void Hanging(Func<Vector2, float> edge, Vector2? falls)
    {
        float larger = MathF.Min(1.5f, MathF.Max(0.8f, radius / 85f)), turn = falls is { } fall ? MathF.Atan2(fall.X, fall.Y) + 0.8f : _dice.Between(0f, Tau), first = turn;
        var its = Colors(Style.Hue(_dice.Between(0.42f, 0.88f), 0.7f, 1.5f));
        its = its with { Wood = new Vector3(0.62f, 0.55f, 0.42f) };
        var all = new List<(Vector3 Top, float Reach, float Deep)>();
        void Rock(Vector3 top, float reach, float deep, float around)
        {
            Islet(top, reach, around, deep, true);
            all.Add((top, reach, deep));
            for (int i = 0, many = (int)(reach * 6f); i < many; i++)
            {
                var way = Toward(around + (i + _dice.Between(-0.4f, 0.4f)) * Tau / many);
                _hangs.Add(new Hang(top + Up(way * reach * Rim(top, way, reach) * 0.97f, -0.25f), way, deep * _dice.Between(0.15f, 0.4f) * (_dice.Next(4) == 0 ? 2.6f : 1f), _dice.Between(0.3f, 0.6f), false));
            }
        }
        void Cascade(Vector3 top, float reach, Vector2 way, float length) => _hangs.Add(new Hang(top + Up(way * reach * Rim(top, way, reach) * 1.02f, 0.05f), way, length, _dice.Between(1.3f, 2.4f) * larger, true));

        // The way up goes around the land like a stair.
        int steps = Math.Clamp((int)(radius / 11f), 4, 8);
        for (int i = 0; i < steps; i++)
        {
            float reach = _dice.Between(4.2f, 6.2f) * larger, gap = _dice.Between(8f, 12f) * larger;
            if (i == 0)
            {
                var way = Toward(turn);
                float shore = edge(way), far = MathF.Min(radius - reach, shore + reach + gap);
                if (far - reach - shore < 3.5f || Brink(way, shore) is not var (start, high))
                {
                    // A little farther along, as long as there is land left to try
                    if ((turn += 0.35f) < first + 4f)
                        i--;
                    else
                        return;
                    continue;
                }
                var top = Snap(Up(way * far, high + 0.2f * (far - reach - shore)));
                Rock(top, reach, reach * _dice.Between(2.2f, 3f), turn);
                Bridge(Up(start, high + 0.04f), Up(way * (shore + 0.4f), high + 0.04f), top - Up(way * reach * 0.88f * Rim(top, -way, reach), -0.04f), top - Up(way * reach * 0.66f, -0.04f), its, true);
                continue;
            }
            var (last, wide, _) = all[^1];
            float from = new Vector2(last.X, last.Z).Length(), apart = wide + reach + gap;
            turn += 2f * MathF.Asin(MathF.Min(0.9f, apart / 2f / from));
            var on = Toward(turn);
            float out1 = MathF.Min(radius - reach, MathF.Max(edge(on) + reach + 2f, from + _dice.Between(-3f, 3f)));
            var next = Snap(Up(on * out1, last.Y + gap * _dice.Between(0.24f, 0.32f)));
            Rock(next, reach, reach * _dice.Between(2f, 3.6f), turn);
            var along = Vector2.Normalize(new Vector2(next.X - last.X, next.Z - last.Z));
            Bridge(last + Up(along * wide * 0.66f, 0.04f), last + Up(along * wide * 0.88f * Rim(last, along, wide), 0.04f), next - Up(along * reach * 0.88f * Rim(next, -along, reach), -0.04f), next - Up(along * reach * 0.66f, -0.04f), its, true);
            if (i % 3 == 1)
                Cascade(next, reach, on, next.Y + 50f);
            if (i < steps - 1)
            {
                TownPlan.Set(At(next + Up(on * reach * 0.35f, -0.05f), turn), i % 2 == 0 ? Kit.Toadstool : Kit.Crystal, its, 0.9f);
                continue;
            }
            float yaw = MathF.Atan2(-along.X, -along.Y);
            _chests.Add(new ChestSpot(next, yaw));
            _yard.Solids.Add(new SolidBox(next + new Vector3(0f, IslandShape.ChestSize.Y / 2f, 0f), IslandShape.ChestSize, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));
        }

        // The rest float higher, and the largest of them right above the land.
        for (int i = 0, tries = 0; i < steps + 2 && tries < 200; tries++)
        {
            bool above = i < 1 + steps / 3;
            float reach = (above ? _dice.Between(6f, 9f) : _dice.Between(2.4f, 5.5f)) * larger, deep = reach * _dice.Between(1.7f, 3.2f);
            Vector2 at = above ? _dice.InDisc(radius * 0.45f) : Toward(_dice.Between(0f, Tau)) * radius * _dice.Between(0.55f, 0.95f);
            float land = 0f;
            for (int k = 0; k < 9; k++)
                if (at + Toward(k * 0.78f) * (k == 0 ? 0f : reach) is var p && ground(p.X, p.Y) is var y && float.IsFinite(y))
                    land = MathF.Max(land, y);
            var top = Snap(Up(at, land + deep + _dice.Between(13f, 34f) * larger));
            if (all.Exists(o => Vector2.Distance(new(o.Top.X, o.Top.Z), at) < o.Reach + reach + 3f))
                continue;
            var way = Toward(_dice.Between(0f, Tau));
            Rock(top, reach, deep, way.X * 9f);
            if (above || _dice.Next(3) == 0)
                Cascade(top, reach, way, above ? top.Y - land - 1f : top.Y + 50f);
            i++;
        }
    }

    /// <summary>How much farther than usual a small island reaches in a direction.</summary>
    private float Rim(Vector3 top, Vector2 way, float reach) => 1f + 0.2f * Rough(top + Up(way * reach, 0f), 6f);

    private void Islet(Vector3 top, float reach, float turn, float deep, bool stout = false)
    {
        (float Out, float Up)[] line = [(0f, 0f), (0.5f, 0f), (0.86f, 0f), (1f, -0.35f), (1.03f, -1.1f), (0.9f, -0.2f * deep - 0.8f), (0.66f, -0.45f * deep - 0.8f), (0.4f, -0.7f * deep - 0.8f), (0.16f, -0.92f * deep - 0.8f), (0f, -deep - 0.8f)];
        // As wide as a tower for most of its height, with a waist and a belly
        if (stout && _dice.Between(-0.16f, 0.1f) is var waist)
            line = [(0f, 0f), (0.5f, 0f), (0.86f, 0f), (1f, -0.35f), (1.04f, -1.1f), (0.98f + waist * 0.6f, -0.14f * deep - 0.8f), (0.9f + waist, -0.27f * deep - 0.8f), (0.95f - waist * 0.7f, -0.42f * deep - 0.8f), (0.82f - waist * 0.6f, -0.57f * deep - 0.8f), (0.6f, -0.71f * deep - 0.8f), (0.4f, -0.83f * deep - 0.8f), (0.17f, -0.95f * deep - 0.8f), (0f, -deep - 0.8f)];
        const int columns = 24;
        Surface(line.Length, columns, true, (r, c) =>
        {
            var way = Up(Toward(turn + c * Tau / columns), 0f);
            float shape = Rim(top, new Vector2(way.X, way.Z), reach);
            var p = top + way * line[r].Out * reach * shape + Vector3.UnitY * line[r].Up;
            // Its top is level, so that whoever stands there does so on what they see.
            return r < 3 ? p : p + way * Rough(p, stout ? 4.2f : 2.8f) * reach * (stout ? 0.27f * MathF.Min(1f, (r - 2) / 3f) : 0.16f) + Vector3.UnitY * (r > 4 && r < line.Length - 1 ? Rough(p * 1.7f, 3f) * deep * 0.14f : 0f);
        }, p => p.Y > top.Y - 0.18f ? Vector3.UnitY : (p - top) with { Y = -0.25f * reach });
        for (int k = 0; k < 3; k++)
            Core(new SolidBox(Snap(top - new Vector3(0f, 0.9f, 0f)), Snap(new Vector3(reach * 1.62f, 1.8f, reach * 0.95f)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn + k * Pi / 3f)));
        Upright(new Vector2(top.X, top.Z), top.Y - 0.5f * deep, top.Y - 1.7f, reach * (stout ? 1.35f : 1.05f), turn);
        Upright(new Vector2(top.X, top.Z), top.Y - 0.85f * deep, top.Y - 0.5f * deep, reach * (stout ? 0.8f : 0.55f), turn);
    }

    /// <summary>Boards on ropes that hang through a little between two edges, with a few more that lie on the land at either end.</summary>
    private void Bridge(Vector3 first, Vector3 from, Vector3 to, Vector3 last, Style style, bool roots = false)
    {
        const float wide = 1.7f;
        float length = Vector3.Distance(from, to), sag = length * (roots ? 0.03f : 0.055f);
        var rope = roots ? new Vector3(0.42f, 0.36f, 0.22f) : new Vector3(0.95f, 0.8f, 0.55f);
        int many = Math.Max(3, (int)MathF.Round(length / 1.05f));
        Vector3 On(float t) => Vector3.Lerp(from, to, t) - Vector3.UnitY * sag * 4f * t * (1f - t);
        Vector3 flat = Vector3.Normalize((to - from) with { Y = 0f }), aside = new(flat.Z, 0f, -flat.X);
        void Bar(Vector3 a, Vector3 b, float w, float h, float part, Stuff stuff, Vector3 tint)
        {
            var way = Vector3.Normalize(b - a);
            Vector3 up = Vector3.Cross(way, aside);
            var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(aside.X, aside.Y, aside.Z, 0f, up.X, up.Y, up.Z, 0f, way.X, way.Y, way.Z, 0f, 0f, 0f, 0f, 1f)));
            Vector3 center = (a + b) / 2f, size = new(w, h, Vector3.Distance(a, b));
            _yard.Parts.Add(new Part(Form.Box, center - up * h / 2f, size with { Z = size.Z * part }, turn, stuff, tint));
        }
        for (int i = -1; i <= many; i++)
        {
            Vector3 a = i < 0 ? first : On(i / (float)many), b = i == many ? last : On((i + 1f) / many);
            if (Vector3.Distance(a, b) < 0.1f)
                continue;
            for (int k = 0; k < 2; k++)
                Bar(Vector3.Lerp(a, b, k / 2f), Vector3.Lerp(a, b, (k + 1f) / 2f), wide + 0.12f * ((i * 2 + k + 2) * 5 % 3 - 1), 0.09f, 0.86f, Stuff.Planks, style.Wood * (1f - 0.07f * ((i * 2 + k + 2) * 7 % 4)));
            _yard.Solids.Add(Walk(a, b));
            for (int s = -1; s <= 1 && i >= 0 && i < many; s += 2)
            {
                var off = aside * s * (wide / 2f + 0.05f);
                Bar(a + off + Vector3.UnitY * 0.95f, b + off + Vector3.UnitY * 0.95f, roots ? 0.11f : 0.06f, roots ? 0.11f : 0.06f, 1.04f, Stuff.Timber, rope);
                if (roots)
                    _hangs.Add(new Hang(Vector3.Lerp(a, b, 0.5f) + off * 1.04f + Vector3.UnitY * (i % 2 == 0 ? 0.9f : -0.05f), new Vector2(aside.X, aside.Z) * s, i % 2 == 0 ? 0.8f : 1.2f + 1.7f * ((i * 7 + s + 1) % 5) / 4f, 0.45f, false));
                Bar(a + off, b + off, roots ? 0.2f : 0.08f, roots ? 0.2f : 0.08f, 1.04f, Stuff.Timber, rope);
                if (i % 2 == 1)
                    _yard.Parts.Add(new Part(Form.Box, a + off + Vector3.UnitY * 0.47f, new Vector3(0.04f, 0.95f, 0.04f), Quaternion.Identity, Stuff.Timber, rope));
            }
        }
        SolidBox Walk(Vector3 a, Vector3 b)
        {
            var way = Vector3.Normalize(b - a);
            Vector3 up = Vector3.Cross(way, aside);
            return new SolidBox(Snap((a + b) / 2f - up * 0.15f), new Vector3(wide, 0.3f, Vector3.Distance(a, b) * 1.05f),
                Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(aside.X, aside.Y, aside.Z, 0f, up.X, up.Y, up.Z, 0f, way.X, way.Y, way.Z, 0f, 0f, 0f, 0f, 1f))));
        }
        foreach (var end in new[] { from, to })
            for (int s = -1; s <= 1; s += 2)
                if (Snap(end + aside * s * (wide / 2f + 0.12f) + Vector3.UnitY * 0.25f) is var post)
                {
                    _yard.Parts.Add(new Part(Form.Box, post, new Vector3(0.2f, 2.1f, 0.2f), Quaternion.Identity, Stuff.Timber, style.Wood * 0.85f));
                    _yard.Solids.Add(new SolidBox(post, new Vector3(0.2f, 2.1f, 0.2f), Quaternion.Identity));
                }
        _plots.Add(new Plot(new Vector2(first.X, first.Z), new Vector2(1.2f, 1.6f), MathF.Atan2(flat.X, flat.Z)));
    }
}
