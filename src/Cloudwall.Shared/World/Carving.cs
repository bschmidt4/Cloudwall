using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>Where a tool went into a tree, trunk, log or boulder, as seen from that thing when it stands upright and unturned.</summary>
/// <param name="Side">Which side, in 256 steps around.</param>
/// <param name="Up">How far up from its foot, or for a boulder and a log from its middle, in steps of 2 cm.</param>
/// <param name="Power">How strong the tool was.</param>
public readonly record struct Scar(byte Side, short Up, byte Power)
{
    /// <summary>More are not kept, and take nothing more away.</summary>
    public const int Most = 24;

    public static Scar At(float side, float up, int power) =>
        new((byte)(int)MathF.Round(side / MathF.Tau * 256f), (short)Math.Clamp(MathF.Round(up * 50f), -1000f, 1000f), (byte)Math.Clamp(power, 1, 8));

    public float Angle => Side * MathF.Tau / 256f;
    public float Height => Up / 50f;
    /// <summary>From its middle outward.</summary>
    public Vector3 Out => new(MathF.Sin(Angle), 0f, MathF.Cos(Angle));

    public void Write(PacketWriter w)
    {
        w.Byte(Side);
        w.Int16(Up);
        w.Byte(Power);
    }

    public static Scar Read(ref PacketReader r) => new(r.Byte(), r.Int16(), r.Byte());
}

/// <summary>One corner of a triangle.</summary>
public readonly record struct Corner(Vector3 At, Vector3 Normal, Vector2 Uv)
{
    public static Corner Between(in Corner a, in Corner b, float k) => new(Vector3.Lerp(a.At, b.At, k), Vector3.Lerp(a.Normal, b.Normal, k), Vector2.Lerp(a.Uv, b.Uv, k));
}

/// <summary>Three corners, clockwise as seen from outside.</summary>
/// <param name="Layer">Which part of a model it belongs to.</param>
public readonly record struct Facet(Corner A, Corner B, Corner C, byte Layer = 0)
{
    /// <summary>What was inside before something was cut away.</summary>
    public const byte Inside = 255;
    public bool Fresh => Layer == Inside;
}

/// <summary>
/// Takes pieces out of a solid made of triangles. A piece is all that lies in front of a few planes at once, so one plane breaks off an end
/// and two cut a notch. What was inside is closed again with fresh surface.
/// </summary>
public static class Carving
{
    private const float Tiny = 1e-5f;

    /// <summary>Cuts a tree, trunk or log that stands along Y.</summary>
    /// <param name="before">The cuts that are in it already. Those close by make this one deeper.</param>
    /// <param name="radius">How thick it is about there.</param>
    /// <returns>What is left, and what came off.</returns>
    public static (List<Facet> Left, List<Facet> Chip) Chop(IReadOnlyList<Facet> solid, in Scar scar, IEnumerable<Scar> before, float radius)
    {
        float deep = radius * (0.24f + 0.05f * scar.Power);
        foreach (var other in before)
            if (MathF.Abs(other.Height - scar.Height) < radius * 1.1f && MathF.Abs(MathF.IEEERemainder(other.Angle - scar.Angle, MathF.Tau)) < 0.75f)
                deep += radius * 0.17f;
        // Something has to hold it up.
        deep = MathF.Min(deep, radius * 0.86f);
        Vector3 outward = scar.Out, heart = outward * (radius - deep) + new Vector3(0f, scar.Height, 0f);
        // Steep from above and nearly flat from below, as an axe is used. Each a little different.
        float steep = 0.85f + Some(scar, 1) * 0.3f, flat = 0.22f + Some(scar, 2) * 0.22f, lean = (Some(scar, 3) - 0.5f) * 0.3f;
        var side = new Vector3(outward.Z, 0f, -outward.X);
        return Take(solid, [Facing(-Vector3.UnitY + outward * steep + side * lean, heart), Facing(Vector3.UnitY + outward * flat - side * lean, heart)]);
    }

    /// <summary>Breaks a piece off a boulder around the origin.</summary>
    /// <param name="radius">How large the boulder was in the beginning.</param>
    public static (List<Facet> Left, List<Facet> Chip) Break(IReadOnlyList<Facet> solid, in Scar scar, float radius)
    {
        Vector3 outward = Vector3.Normalize(scar.Out * MathF.Sqrt(MathF.Max(0.05f, 1f - MathF.Pow(Math.Clamp(scar.Height / radius, -0.95f, 0.95f), 2f))) + new Vector3(0f, scar.Height / radius, 0f));
        var side = Vector3.Normalize(Vector3.Cross(outward, MathF.Abs(outward.Y) > 0.8f ? Vector3.UnitX : Vector3.UnitY));
        var over = Vector3.Cross(side, outward);
        // Where the pick meets what is left of it
        float far = Reach(solid, outward) ?? radius * 0.5f;
        float deep = radius * (0.12f + 0.035f * scar.Power + 0.06f * Some(scar, 1));
        var heart = outward * MathF.Max(far - deep, radius * 0.12f);
        // Three breaks that meet in a hollow, none as steep as the next
        var planes = new Plane[3];
        for (int i = 0; i < 3; i++)
        {
            float turn = (Some(scar, 3) + i / 3f + (Some(scar, 4 + i) - 0.5f) * 0.12f) * MathF.Tau, steep = 0.45f + Some(scar, 7 + i) * 0.6f;
            planes[i] = Facing(outward + (side * MathF.Cos(turn) + over * MathF.Sin(turn)) * steep, heart);
        }
        return Take(solid, planes);
    }

    /// <summary>Breaks what is left of a boulder apart.</summary>
    public static List<List<Facet>> Burst(IReadOnlyList<Facet> solid, Vector3 middle, Random random)
    {
        List<List<Facet>> pieces = [[.. solid]];
        for (int cut = 0; cut < 3; cut++)
        {
            var way = cut switch { 0 => Vector3.UnitX, 1 => Vector3.UnitZ, _ => Vector3.UnitY };
            way += new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 0.9f;
            var plane = Facing(way, middle);
            pieces = [.. pieces.SelectMany(p => Take(p, [plane]) is var (left, piece) ? new[] { left, piece } : []).Where(p => p.Count > 3)];
        }
        return pieces;
    }

    /// <summary>
    /// Knocks a hollow into a wall that has nothing behind it, such as the inside of a cave. All sides of it meet in one point within the rock.
    /// </summary>
    /// <param name="at">Where the wall is hit.</param>
    /// <param name="outward">From the rock toward whoever hits it.</param>
    /// <returns>What is left, and what came off.</returns>
    public static (List<Facet> Left, List<Facet> Piece) Pit(IReadOnlyList<Facet> wall, Vector3 at, Vector3 outward, float deep, Random random)
    {
        const int sides = 5;
        outward = Vector3.Normalize(outward);
        var side = Vector3.Normalize(Vector3.Cross(outward, MathF.Abs(outward.Y) > 0.8f ? Vector3.UnitX : Vector3.UnitY));
        var over = Vector3.Cross(side, outward);
        Vector3 heart = at - outward * deep;
        var planes = new Plane[sides + 1];
        float turn = random.NextSingle() * MathF.Tau;
        for (int i = 0; i < sides; i++)
        {
            float a = turn + (i + (random.NextSingle() - 0.5f) * 0.3f) * MathF.Tau / sides;
            planes[i] = Facing(outward * (0.5f + random.NextSingle() * 0.5f) + side * MathF.Cos(a) + over * MathF.Sin(a), heart);
        }
        // Nothing beyond whoever stands there
        planes[sides] = Facing(-outward, at + outward * 1.2f);
        List<Facet> left = [], piece = [];
        List<Corner> rest = [], front = [], back = [];
        foreach (var f in wall)
        {
            var way = -Vector3.Cross(f.B.At - f.A.At, f.C.At - f.A.At);
            // Floors, and walls that look another way, stay as they are. Older hollows have sides that look anywhere.
            if (!f.Fresh && Vector3.Dot(way, outward) < 0.15f * way.Length() || Array.Exists(planes, p => Plane.DotCoordinate(p, f.A.At) <= Tiny && Plane.DotCoordinate(p, f.B.At) <= Tiny && Plane.DotCoordinate(p, f.C.At) <= Tiny))
            {
                left.Add(f);
                continue;
            }
            rest.Clear();
            rest.AddRange([f.A, f.B, f.C]);
            foreach (var plane in planes)
            {
                Split(rest, plane, front, back);
                Fan(back, f.Layer, left);
                (rest, front) = (front, rest);
                if (rest.Count < 3)
                    break;
            }
            if (rest.Count < 3)
                continue;
            Fan(rest, f.Layer, piece);
            // Each edge that a side of the hollow made is where that side begins.
            for (int k = 0; k < rest.Count; k++)
            {
                Vector3 a = rest[k].At, b = rest[(k + 1) % rest.Count].At;
                for (int i = 0; i < sides; i++)
                    if (MathF.Abs(Plane.DotCoordinate(planes[i], a)) < 1e-4f && MathF.Abs(Plane.DotCoordinate(planes[i], b)) < 1e-4f && Vector3.DistanceSquared(a, b) > 1e-10f)
                    {
                        var (u, v) = Over(planes[i].Normal);
                        Corner Flat(Vector3 p, float way) => new(p, planes[i].Normal * way, new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)));
                        left.Add(new Facet(Flat(a, 1f), Flat(b, 1f), Flat(heart, 1f), Facet.Inside));
                        piece.Add(new Facet(Flat(b, -1f), Flat(a, -1f), Flat(heart, -1f), Facet.Inside));
                        break;
                    }
            }
        }
        return (left, piece);
    }

    /// <summary>The same for everyone, but different for each cut.</summary>
    private static float Some(in Scar scar, int which)
    {
        uint h = (uint)(scar.Side * 73856093 ^ scar.Up * 19349663 ^ which * 83492791);
        h = (h ^ h >> 15) * 2246822519u;
        h = (h ^ h >> 13) * 3266489917u;
        return ((h ^ h >> 16) & 0xffff) / 65535f;
    }

    private static Plane Facing(Vector3 normal, Vector3 through)
    {
        normal = Vector3.Normalize(normal);
        return new Plane(normal, -Vector3.Dot(normal, through));
    }

    /// <summary>How far from the origin a line leaves the solid for the last time.</summary>
    public static float? Reach(IReadOnlyList<Facet> solid, Vector3 way)
    {
        float? far = null;
        foreach (var f in solid)
        {
            Vector3 e1 = f.B.At - f.A.At, e2 = f.C.At - f.A.At, p = Vector3.Cross(way, e2);
            float det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-9f)
                continue;
            Vector3 t = -f.A.At, q = Vector3.Cross(t, e1);
            float u = Vector3.Dot(t, p) / det, v = Vector3.Dot(way, q) / det, d = Vector3.Dot(e2, q) / det;
            if (u >= -1e-4f && v >= -1e-4f && u + v <= 1.0002f && d > 0f && !(d < far))
                far = d;
        }
        return far;
    }

    /// <summary>Takes away what is in front of all these planes.</summary>
    public static (List<Facet> Left, List<Facet> Piece) Take(IReadOnlyList<Facet> solid, Plane[] planes)
    {
        List<Facet> left = [], piece = [];
        List<Corner> rest = [], front = [], back = [];
        foreach (var f in solid)
        {
            rest.Clear();
            rest.AddRange([f.A, f.B, f.C]);
            // Most are nowhere near.
            if (Array.Exists(planes, p => Plane.DotCoordinate(p, f.A.At) <= Tiny && Plane.DotCoordinate(p, f.B.At) <= Tiny && Plane.DotCoordinate(p, f.C.At) <= Tiny))
            {
                left.Add(f);
                continue;
            }
            foreach (var plane in planes)
            {
                Split(rest, plane, front, back);
                Fan(back, f.Layer, left);
                (rest, front) = (front, rest);
                if (rest.Count < 3)
                    break;
            }
            Fan(rest, f.Layer, piece);
        }
        if (piece.Count == 0)
            return ([.. solid], piece);
        for (int i = 0; i < planes.Length; i++)
            foreach (var (a, b, c) in Section(solid, planes[i]))
            {
                rest.Clear();
                rest.AddRange([Flat(a), Flat(b), Flat(c)]);
                for (int k = 0; k < planes.Length && rest.Count >= 3; k++)
                    if (k != i)
                    {
                        Split(rest, planes[k], front, back);
                        (rest, front) = (front, rest);
                    }
                // Seen from where the piece was. The piece itself has the same turned around.
                Fan(rest, Facet.Inside, left);
                rest.Reverse();
                for (int k = 0; k < rest.Count; k++)
                    rest[k] = rest[k] with { Normal = -planes[i].Normal };
                Fan(rest, Facet.Inside, piece);
                Corner Flat(Vector3 at) => new(at, planes[i].Normal, Over(planes[i].Normal) is var (side, up) ? new Vector2(Vector3.Dot(at, side), Vector3.Dot(at, up)) : default);
            }
        return (left, piece);
    }

    private static void Fan(List<Corner> all, byte layer, List<Facet> to)
    {
        for (int i = 2; i < all.Count; i++)
            if (Vector3.Cross(all[i - 1].At - all[0].At, all[i].At - all[0].At).LengthSquared() > 1e-14f)
                to.Add(new Facet(all[0], all[i - 1], all[i], layer));
    }

    private static void Split(List<Corner> all, Plane plane, List<Corner> front, List<Corner> back)
    {
        front.Clear();
        back.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            Corner a = all[i], b = all[(i + 1) % all.Count];
            float da = Plane.DotCoordinate(plane, a.At), db = Plane.DotCoordinate(plane, b.At);
            if (da >= 0f)
                front.Add(a);
            if (da <= 0f)
                back.Add(a);
            if (da > 0f && db < 0f || da < 0f && db > 0f)
            {
                var middle = Corner.Between(a, b, da / (da - db));
                front.Add(middle);
                back.Add(middle);
            }
        }
    }

    // --- What is inside ---------------------------------------------------------------------------

    private static (Vector3 Side, Vector3 Up) Over(Vector3 normal)
    {
        var side = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.Y) > 0.8f ? Vector3.UnitX : Vector3.UnitY));
        return (side, Vector3.Cross(normal, side));
    }

    /// <summary>What a plane shows of the inside of a solid, clockwise as seen from in front of it.</summary>
    private static List<(Vector3 A, Vector3 B, Vector3 C)> Section(IReadOnlyList<Facet> solid, Plane plane)
    {
        // Each triangle gives a line with the inside always on the same side of it.
        var (side, up) = Over(plane.Normal);
        var from = plane.Normal * -plane.D;
        Vector2 Down(Vector3 at) => new(Vector3.Dot(at - from, side), Vector3.Dot(at - from, up));
        var lines = new List<(Vector2 From, Vector2 To)>();
        Span<Vector3> at = stackalloc Vector3[3];
        foreach (var f in solid)
        {
            (at[0], at[1], at[2]) = (f.A.At, f.B.At, f.C.At);
            Vector3? leaves = null, enters = null;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = at[i], b = at[(i + 1) % 3];
                float da = Plane.DotCoordinate(plane, a), db = Plane.DotCoordinate(plane, b);
                // Whatever lies right on it counts as in front, so that neighbors agree.
                if (da >= 0f == db >= 0f)
                    continue;
                // The same point whichever way the edge runs
                var middle = da >= 0f ? Vector3.Lerp(a, b, da / (da - db)) : Vector3.Lerp(b, a, db / (db - da));
                if (da >= 0f)
                    leaves = middle;
                else
                    enters = middle;
            }
            if (leaves is { } l && enters is { } e && Vector3.DistanceSquared(l, e) > 1e-12f)
                lines.Add((Down(l), Down(e)));
        }
        var all = new List<(Vector3, Vector3, Vector3)>();
        foreach (var loop in Loops(lines))
            foreach (var (a, b, c) in Fill(loop))
            {
                Vector3 Up(Vector2 p) => from + side * p.X + up * p.Y;
                Vector3 x = Up(a), y = Up(b), z = Up(c);
                all.Add(Vector3.Dot(Vector3.Cross(y - x, z - x), plane.Normal) < 0f ? (x, y, z) : (x, z, y));
            }
        return all;
    }

    /// <summary>Puts lines together, each to the one that begins closest to where it ends. Painted models have small gaps.</summary>
    private static List<List<Vector2>> Loops(List<(Vector2 From, Vector2 To)> lines)
    {
        var loops = new List<List<Vector2>>();
        while (lines.Count > 0)
        {
            var (first, end) = lines[^1];
            lines.RemoveAt(lines.Count - 1);
            var loop = new List<Vector2> { first, end };
            while (lines.Count > 0)
            {
                int next = 0;
                float least = float.MaxValue;
                for (int i = 0; i < lines.Count; i++)
                    if (Vector2.DistanceSquared(lines[i].From, loop[^1]) is var d && d < least)
                        (next, least) = (i, d);
                float home = Vector2.DistanceSquared(first, loop[^1]);
                if (home <= least || least > 0.0025f)
                    break;
                loop.Add(lines[next].To);
                lines.RemoveAt(next);
            }
            if (Vector2.DistanceSquared(loop[0], loop[^1]) < 1e-8f)
                loop.RemoveAt(loop.Count - 1);
            if (loop.Count >= 3)
                loops.Add(loop);
        }
        return loops;
    }

    private static float Turn(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    /// <summary>Fills an outline with triangles, by cutting off one corner after another.</summary>
    private static List<(Vector2, Vector2, Vector2)> Fill(List<Vector2> loop)
    {
        var all = new List<(Vector2, Vector2, Vector2)>();
        float area = 0f;
        for (int i = 0; i < loop.Count; i++)
            area += loop[i].X * loop[(i + 1) % loop.Count].Y - loop[(i + 1) % loop.Count].X * loop[i].Y;
        var rest = new List<Vector2>(loop);
        if (area < 0f)
            rest.Reverse();
        while (rest.Count > 3)
        {
            int best = -1;
            for (int i = 0; i < rest.Count && best < 0; i++)
            {
                Vector2 a = rest[(i + rest.Count - 1) % rest.Count], b = rest[i], c = rest[(i + 1) % rest.Count];
                float turn = Turn(a, b, c);
                if (turn < -1e-9f)
                    continue;
                bool empty = true;
                if (turn > 1e-9f)
                    foreach (var p in rest)
                        if (p != a && p != b && p != c && Turn(a, b, p) >= 0f && Turn(b, c, p) >= 0f && Turn(c, a, p) >= 0f)
                        {
                            empty = false;
                            break;
                        }
                if (empty)
                    best = i;
            }
            // An outline that crosses itself has no such corner.
            if (best < 0)
                best = 0;
            all.Add((rest[(best + rest.Count - 1) % rest.Count], rest[best], rest[(best + 1) % rest.Count]));
            rest.RemoveAt(best);
        }
        if (rest.Count == 3)
            all.Add((rest[0], rest[1], rest[2]));
        return all;
    }

    /// <summary>How much space a closed solid takes up.</summary>
    public static float Volume(IEnumerable<Facet> solid) => solid.Sum(f => -Vector3.Dot(f.A.At, Vector3.Cross(f.B.At, f.C.At))) / 6f;
}
