using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>The head that every other is made from, with neither hair nor anything else of its own. See <see cref="HeadShape"/> for its space.</summary>
public sealed class PlainHead
{
    public readonly Vector3[] Points, Normals;
    public readonly Vector2[] Uv;
    public readonly int[] Corners;
    /// <summary>For each point, the first one at the same place. Points are split where the picture on them is.</summary>
    public readonly int[] Same;

    private const int Turns = 48, Rises = 25;
    /// <summary>How far it is from the middle of the skull to the skin in each direction, without the ears</summary>
    private readonly float[] _far = new float[Turns * Rises];

    public PlainHead(Mesh mesh)
    {
        var arrays = mesh.SurfaceGetArrays(0);
        Points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        Uv = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        Corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        Same = Weld(Points);
        Normals = NormalsOf(Points, Corners, Same);
        for (int r = 0; r < Rises; r++)
            for (int t = 0; t < Turns; t++)
                _far[r * Turns + t] = Cast(Way(t, r));
    }

    public static int[] Weld(Vector3[] points)
    {
        var first = new Dictionary<Vector3I, int>();
        var same = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var key = (Vector3I)(points[i] * 5000f).Round();
            same[i] = first.TryGetValue(key, out int there) ? there : first[key] = i;
        }
        return same;
    }

    /// <summary>Which way each point faces, smooth also where the picture is split.</summary>
    public static Vector3[] NormalsOf(IReadOnlyList<Vector3> points, IReadOnlyList<int> corners, IReadOnlyList<int>? same)
    {
        var sum = new Vector3[points.Count];
        for (int i = 0; i < corners.Count; i += 3)
        {
            var (a, b, c) = (corners[i], corners[i + 1], corners[i + 2]);
            // Godot winds what is seen from the front clockwise.
            var n = (points[c] - points[a]).Cross(points[b] - points[a]);
            foreach (int p in (ReadOnlySpan<int>)[a, b, c])
                sum[same?[p] ?? p] += n;
        }
        var normals = new Vector3[points.Count];
        for (int i = 0; i < normals.Length; i++)
            normals[i] = sum[same?[i] ?? i] is var n && n.LengthSquared() > 1e-16f ? n.Normalized() : Vector3.Up;
        return normals;
    }

    private static Vector3 Way(int turn, int rise)
    {
        float up = MathF.PI * rise / (Rises - 1), around = MathF.Tau * turn / Turns;
        return new Vector3(MathF.Sin(up) * MathF.Sin(around), MathF.Cos(up), MathF.Sin(up) * MathF.Cos(around));
    }

    private float Cast(Vector3 way)
    {
        float best = 0f;
        for (int i = 0; i < Corners.Length; i += 3)
        {
            var (a, b, c) = (Points[Corners[i]], Points[Corners[i + 1]], Points[Corners[i + 2]]);
            if (HeadShape.IsEar(a) || HeadShape.IsEar(b) || HeadShape.IsEar(c))
                continue;
            if (Hit(HeadShape.Skull, way, a, b, c) is { } far)
                best = MathF.Max(best, far);
        }
        return best > 0f ? best : 0.25f;
    }

    /// <summary>How far along a line it meets a triangle, or null.</summary>
    public static float? Hit(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a, e2 = c - a, h = way.Cross(e2);
        float det = e1.Dot(h);
        if (MathF.Abs(det) < 1e-12f)
            return null;
        var s = from - a;
        float u = s.Dot(h) / det;
        if (u is < -1e-4f or > 1.0001f)
            return null;
        var q = s.Cross(e1);
        float v = way.Dot(q) / det, t = e2.Dot(q) / det;
        return v < -1e-4f || u + v > 1.0001f || t < 0f ? null : t;
    }

    private float Far(Vector3 way)
    {
        float r = MathF.Acos(Math.Clamp(way.Y, -1f, 1f)) / MathF.PI * (Rises - 1), t = Mathf.PosMod(MathF.Atan2(way.X, way.Z) / MathF.Tau, 1f) * Turns;
        int r0 = Math.Min((int)r, Rises - 2), t0 = (int)t % Turns, t1 = (t0 + 1) % Turns;
        float v = r - r0, u = t - MathF.Floor(t);
        return Mathf.Lerp(Mathf.Lerp(_far[r0 * Turns + t0], _far[r0 * Turns + t1], u), Mathf.Lerp(_far[(r0 + 1) * Turns + t0], _far[(r0 + 1) * Turns + t1], u), v);
    }

    /// <summary>The point of the skin in some direction from the middle of the skull.</summary>
    public Vector3 Surface(Vector3 way) => HeadShape.Skull + way.Normalized() * Far(way.Normalized());

    /// <summary>How high above the skin something is.</summary>
    public float Height(Vector3 p) => (p - HeadShape.Skull) is var way ? way.Length() - Far(way.Normalized()) : 0f;

    /// <summary>Moves something out of the head, the neck and the back, and further by a gap.</summary>
    public Vector3 Outside(Vector3 p, float gap)
    {
        if (p.Y > -0.10f)
        {
            var way = p - HeadShape.Skull;
            float far = Far(way.Normalized()) + gap;
            // Over the ears
            if (MathF.Abs(p.X) > 0.15f && p.Y is > -0.10f and < 0.17f && p.Z is > -0.2f and < 0.02f)
                far = MathF.Max(far, 0.285f / MathF.Max(0.5f, MathF.Abs(way.Normalized().X)) * HeadShape.Step(0.2f, 0.11f, p.Y));
            if (way.LengthSquared() < far * far)
                p = HeadShape.Skull + way.Normalized() * far;
        }
        else
        {
            var way = new Vector3(p.X, 0f, p.Z + 0.08f);
            float far = 0.215f + gap;
            if (way.LengthSquared() < far * far && way.LengthSquared() > 1e-6f)
                p += way.Normalized() * (far - way.Length());
        }
        if (p.Y < -0.28f)
        {
            // Behind the shoulders, and then down along the back
            float back = -(0.27f + gap + 0.60f * Math.Clamp(-0.34f - p.Y, 0f, 0.46f));
            float must = HeadShape.Step(-0.28f, -0.46f, p.Y);
            p.Z = MathF.Min(p.Z, Mathf.Lerp(p.Z, back, must));
        }
        return p;
    }

    /// <summary>Places on part of the skin, the more the larger its triangles are.</summary>
    /// <param name="count">How many there would be on the whole head.</param>
    public IEnumerable<(Vector3 At, Vector3 Normal)> Skin(int count, Random random, Func<Vector3, float> inside, float least)
    {
        // About as large as the whole surface
        const float all = 1.35f;
        for (int i = 0; i < Corners.Length; i += 3)
        {
            var (a, b, c) = (Points[Corners[i]], Points[Corners[i + 1]], Points[Corners[i + 2]]);
            var middle = (a + b + c) / 3f;
            float share = (b - a).Cross(c - a).Length() / 2f / all * count * 2.2f;
            if (random.NextSingle() < share && inside(middle) > least)
                yield return (middle, Normals[Corners[i]]);
        }
    }
}
