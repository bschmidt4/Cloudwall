using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>
/// A cloud island's solid shape, built entirely from its seed: rolling ground on top, tapering rock
/// below. Server and client each build it and must get the same result.
/// </summary>
public sealed class IslandShape
{
    private const int Segments = 72;
    private const int Rings = 20;

    public float Radius { get; }
    public float Depth { get; }
    public Vector3[] Vertices { get; }
    /// <summary>Triangles, clockwise from outside. The first <see cref="TopIndexCount"/> indices are the walkable top.</summary>
    public int[] Indices { get; }
    public int TopIndexCount { get; }

    private readonly Noise _noise;

    public IslandShape(uint seed, float radius)
    {
        Radius = radius;
        Depth = radius * 0.7f;
        _noise = new Noise(seed);

        var vertices = new List<Vector3>();
        for (int side = 0; side < 2; side++)
        {
            vertices.Add(Snap(new Vector3(0, side == 0 ? TopAt(0, 0) : -Depth, 0)));
            for (int ring = 1; ring <= Rings; ring++)
                for (int s = 0; s < Segments; s++)
                {
                    float angle = MathF.Tau * s / Segments, t = ring / (float)Rings;
                    float x = MathF.Cos(angle), z = MathF.Sin(angle), r = EdgeAt(x, z) * t;
                    float rim = TopAt(x * EdgeAt(x, z), z * EdgeAt(x, z));
                    float y = side == 0
                        ? TopAt(x * r, z * r)
                        : rim - (Depth + rim) * MathF.Sqrt(1f - t * t) * (1f + 0.25f * _noise.At(x * r * 0.12f + 50f, z * r * 0.12f));
                    vertices.Add(Snap(new Vector3(x * r, y, z * r)));
                }
        }
        Vertices = [.. vertices];

        var indices = new List<int>();
        AddSide(indices, 0, flip: false);
        TopIndexCount = indices.Count;
        AddSide(indices, vertices.Count / 2, flip: true);
        Indices = [.. indices];
    }

    /// <summary>Ground height above the island's origin.</summary>
    public float TopAt(float x, float z) => _noise.Fractal(x * 0.03f, z * 0.03f, 3) * Radius * 0.12f;

    private float EdgeAt(float dirX, float dirZ) => Radius * (0.86f + 0.14f * _noise.Fractal(dirX * 1.7f + 31f, dirZ * 1.7f, 2));

    /// <summary>Rounds to 1/256 m to absorb tiny differences between processors.</summary>
    private static Vector3 Snap(Vector3 v) =>
        new(MathF.Round(v.X * 256f) / 256f, MathF.Round(v.Y * 256f) / 256f, MathF.Round(v.Z * 256f) / 256f);

    private static void AddSide(List<int> indices, int start, bool flip)
    {
        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(flip ? c : b);
            indices.Add(flip ? b : c);
        }
        int At(int ring, int s) => start + 1 + (ring - 1) * Segments + s % Segments;
        for (int s = 0; s < Segments; s++)
        {
            Triangle(start, At(1, s), At(1, s + 1));
            for (int ring = 1; ring < Rings; ring++)
            {
                Triangle(At(ring, s), At(ring + 1, s), At(ring + 1, s + 1));
                Triangle(At(ring, s), At(ring + 1, s + 1), At(ring, s + 1));
            }
        }
    }
}
