using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Puts something together out of shapes with cut edges, turned and bent parts. All that is of one material becomes one surface. Edges stay sharp where
/// two sides meet at more than <see cref="Crease"/>, and everything else is smooth.
/// </summary>
public sealed class Joiner
{
    private const float Crease = 0.72f;
    private readonly Dictionary<Material, List<Vector3>> _sides = [];

    /// <summary>Moves every corner that is added from now on.</summary>
    public Func<Vector3, Vector3>? Bend;
    /// <summary>Where everything that is added from now on is put.</summary>
    public Transform3D At = Transform3D.Identity;

    public bool Empty => _sides.Count == 0;

    private void Corner(List<Vector3> to, Vector3 at)
    {
        at = At * at;
        to.Add(Bend?.Invoke(at) ?? at);
    }

    /// <summary>One triangle, whose corners go around counterclockwise as seen from outside.</summary>
    public void Three(Material of, Vector3 a, Vector3 b, Vector3 c)
    {
        if (!_sides.TryGetValue(of, out var to))
            _sides[of] = to = [];
        Corner(to, a);
        Corner(to, c);
        Corner(to, b);
    }

    public void Four(Material of, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Three(of, a, b, c);
        Three(of, a, c, d);
    }

    /// <summary>Skin over rings of corners from bottom to top. Each ring goes around counterclockwise as seen from above.</summary>
    /// <param name="round">Whether the last corner is joined to the first.</param>
    public void Loft(Material of, IReadOnlyList<Vector3[]> rings, bool low = true, bool high = true, bool round = true)
    {
        int n = rings[0].Length;
        for (int r = 0; r + 1 < rings.Count; r++)
            for (int i = 0; i < (round ? n : n - 1); i++)
                Four(of, rings[r][i], rings[r][(i + 1) % n], rings[r + 1][(i + 1) % n], rings[r + 1][i]);
        if (high)
            Lid(of, rings[^1], false);
        if (low)
            Lid(of, rings[0], true);
    }

    /// <summary>Closes a ring.</summary>
    public void Lid(Material of, Vector3[] ring, bool under)
    {
        var middle = Vector3.Zero;
        foreach (var at in ring)
            middle += at / ring.Length;
        for (int i = 0; i < ring.Length; i++)
            if (under)
                Three(of, middle, ring[(i + 1) % ring.Length], ring[i]);
            else
                Three(of, middle, ring[i], ring[(i + 1) % ring.Length]);
    }

    /// <summary>A block with cut edges around its middle.</summary>
    public void Block(Material of, Vector3 at, Vector3 size, float cut = 0.008f, Basis? turn = null)
    {
        var (x, y, z) = (size.X / 2f, size.Y / 2f, size.Z / 2f);
        cut = Mathf.Min(cut, Mathf.Min(x, Mathf.Min(y, z)) * 0.6f);
        var before = At;
        At = before * new Transform3D(turn ?? Basis.Identity, at);
        Vector3[] Ring(float high, float less)
        {
            float a = x - less, b = z - less, c = Mathf.Max(0.0005f, cut);
            return [new(-a + c, high, b), new(a - c, high, b), new(a, high, b - c), new(a, high, -b + c), new(a - c, high, -b), new(-a + c, high, -b), new(-a, high, -b + c), new(-a, high, b - c)];
        }
        Loft(of, [Ring(-y, cut), Ring(-y + cut, 0f), Ring(y - cut, 0f), Ring(y, cut)]);
        At = before;
    }

    /// <summary>Something turned around the axis Y: how far from it, at which height, from bottom to top.</summary>
    /// <param name="from">Which part of a full turn, in radians. 0 is +X, and a quarter turn from there is -Z.</param>
    /// <param name="shape">Changes the distance at an angle and a part of the height.</param>
    public void Turned(Material of, (float Far, float High)[] line, int sides = 12, bool low = false, bool high = false, float from = 0f, float to = Mathf.Tau, Func<float, float, float>? shape = null)
    {
        bool round = to - from > Mathf.Tau - 0.01f;
        int corners = round ? sides : sides + 1;
        var rings = new List<Vector3[]>();
        for (int r = 0; r < line.Length; r++)
        {
            var ring = new Vector3[corners];
            for (int i = 0; i < corners; i++)
            {
                float angle = from + (to - from) * i / sides, far = line[r].Far * (shape?.Invoke(angle, r / (line.Length - 1f)) ?? 1f);
                ring[i] = new Vector3(Mathf.Cos(angle) * far, line[r].High, -Mathf.Sin(angle) * far);
            }
            rings.Add(ring);
        }
        Loft(of, rings, low, high, round);
    }

    /// <summary>The same around another axis upright.</summary>
    public void TurnedAt(Material of, Vector3 at, (float Far, float High)[] line, int sides = 12)
    {
        var before = At;
        At = before * new Transform3D(Basis.Identity, at);
        Turned(of, line, sides, true, true);
        At = before;
    }

    /// <summary>A rod between two points.</summary>
    public void Rod(Material of, Vector3 a, Vector3 b, float thick, float end = -1f, int sides = 6)
    {
        var way = (b - a).Normalized();
        var side = Mathf.Abs(way.Y) > 0.95f ? Vector3.Right : way.Cross(Vector3.Up).Normalized();
        var before = At;
        At = before * new Transform3D(new Basis(side, way, side.Cross(way)), a);
        Turned(of, [(thick, 0f), (end < 0f ? thick : end, a.DistanceTo(b))], sides, true, true);
        At = before;
    }

    /// <summary>A rod along several points.</summary>
    public void Cord(Material of, float thick, params Vector3[] along)
    {
        const int parts = 3;
        var before = along[0];
        for (int i = 0; i + 1 < along.Length; i++)
            for (int k = 1; k <= parts; k++)
            {
                var next = along[i].CubicInterpolate(along[i + 1], along[Math.Max(0, i - 1)], along[Math.Min(along.Length - 1, i + 2)], k / (float)parts);
                Rod(of, before, next, thick, sides: 5);
                before = next;
            }
    }

    public void Ball(Material of, Vector3 at, Vector3 radius, int sides = 8, Func<float, float, float>? shape = null)
    {
        int rings = Math.Max(3, sides / 2);
        var line = new (float, float)[rings + 1];
        for (int i = 0; i <= rings; i++)
            line[i] = (Mathf.Max(0.001f, Mathf.Sin(Mathf.Pi * i / rings)), -Mathf.Cos(Mathf.Pi * i / rings));
        var before = At;
        At = before * new Transform3D(Basis.FromScale(radius), at);
        Turned(of, line, sides, shape: shape);
        At = before;
    }

    /// <summary>A profile in the plane of Z and Y, drawn out along X. Its corners go around clockwise as seen from +X, which is from the back over the top to the front.</summary>
    public void Drawn(Material of, IReadOnlyList<Vector2> profile, float from, float to)
    {
        var (a, b) = (new Vector3[profile.Count], new Vector3[profile.Count]);
        for (int i = 0; i < profile.Count; i++)
            (a[i], b[i]) = (new Vector3(from, profile[i].Y, profile[i].X), new Vector3(to, profile[i].Y, profile[i].X));
        for (int i = 0; i < profile.Count; i++)
            Four(of, a[i], a[(i + 1) % profile.Count], b[(i + 1) % profile.Count], b[i]);
        Lid(of, b, true);
        Lid(of, a, false);
    }

    public ArrayMesh Done()
    {
        var mesh = new ArrayMesh();
        foreach (var (material, corners) in _sides)
        {
            var flat = new Vector3[corners.Count];
            var near = new Dictionary<Vector3I, List<int>>();
            for (int i = 0; i < corners.Count; i += 3)
            {
                var normal = (corners[i + 2] - corners[i]).Cross(corners[i + 1] - corners[i]);
                for (int k = i; k < i + 3; k++)
                {
                    flat[k] = normal;
                    var key = (Vector3I)(corners[k] * 2000f).Round();
                    if (!near.TryGetValue(key, out var list))
                        near[key] = list = [];
                    list.Add(k);
                }
            }
            var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            for (int i = 0; i < corners.Count; i += 3)
            {
                if (flat[i].LengthSquared() < 1e-14f)
                    continue;
                var own = flat[i].Normalized();
                for (int k = i; k < i + 3; k++)
                {
                    var sum = Vector3.Zero;
                    foreach (int other in near[(Vector3I)(corners[k] * 2000f).Round()])
                        if (flat[other].LengthSquared() > 1e-14f && flat[other].Normalized().Dot(own) > Crease)
                            sum += flat[other];
                    tool.SetNormal(sum.LengthSquared() > 1e-14f ? sum.Normalized() : own);
                    tool.SetUV(new Vector2(corners[k].X + corners[k].Z, -corners[k].Y));
                    tool.AddVertex(corners[k]);
                }
            }
            tool.Commit(mesh);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return mesh;
    }
}
