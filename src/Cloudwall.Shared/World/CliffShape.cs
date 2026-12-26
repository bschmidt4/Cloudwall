using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>
/// The rock wall under the edge of the land. Server and client build the same one: it is solid, so
/// players can climb back up it.
/// </summary>
public sealed class CliffShape
{
    // How far out from the edge, and how far down, each row of the wall sits.
    private static readonly (float Out, float Down)[] Profile =
        [(-6f, 0.35f), (-2f, 0.04f), (0.3f, 0.06f), (1.2f, 1.2f), (1.0f, 4f), (2.2f, 9f), (0.5f, 16f), (1.5f, 26f), (-2f, 40f), (-1f, 60f), (-8f, 85f), (-14f, 120f), (-30f, 170f), (-55f, 240f)];
    private const int ColumnsPerSector = 40;

    private readonly Vector3[] _points;
    private readonly int _around;

    public int Sectors { get; }

    public CliffShape(LandMap land)
    {
        _around = land.Edge.Count;
        Sectors = (_around + ColumnsPerSector - 1) / ColumnsPerSector;
        _points = new Vector3[_around * Profile.Length];
        var noise = new Noise(77u);
        for (int s = 0; s < _around; s++)
        {
            float angle = MathF.Tau * s / _around;
            (float sin, float cos) = MathF.SinCos(angle);
            float edge = land.Edge[s], top = land.SurfaceAt(cos * edge, sin * edge), arc = angle * land.Radius;
            for (int row = 0; row < Profile.Length; row++)
            {
                var (outward, down) = Profile[row];
                // Smooth near the top, so the wall never cuts back under ground someone can stand on.
                float rough = Math.Clamp((down - 3f) / 8f, 0f, 1f);
                float bulge = (noise.Fractal(cos * 14f, sin * 14f + down * 0.004f, 3) * 14f + noise.Fractal(arc * 0.16f, down * 0.13f, 2) * 5f) * rough;
                float r = edge + outward + MathF.Min(bulge, 3f + down * 0.05f);
                // The rim lies flush with the ground, hiding the squared-off edge of the ground itself.
                float y = row < 3 ? land.SurfaceAt(cos * r, sin * r) - down : top - down;
                // Rounding absorbs tiny differences between processors.
                static float Snap(float v) => MathF.Round(v * 256f) / 256f;
                _points[s * Profile.Length + row] = new Vector3(Snap(cos * r), Snap(y), Snap(sin * r));
            }
        }
    }

    private Vector3 At(int s, int row) => _points[(s + _around) % _around * Profile.Length + Math.Clamp(row, 0, Profile.Length - 1)];

    /// <summary>One slice of the wall, with triangles clockwise from outside.</summary>
    public (Vector3[] Vertices, Vector3[] Normals, int[] Indices) Sector(int sector)
    {
        int first = sector * ColumnsPerSector, last = Math.Min(first + ColumnsPerSector, _around), rows = Profile.Length;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        for (int s = first; s <= last; s++)
            for (int row = 0; row < rows; row++)
            {
                vertices.Add(At(s, row));
                normals.Add(Vector3.Normalize(Vector3.Cross(At(s + 1, row) - At(s - 1, row), At(s, row + 1) - At(s, row - 1))));
            }
        for (int s = 0; s < last - first; s++)
            for (int row = 0; row < rows - 1; row++)
            {
                int a = s * rows + row, b = a + 1, c = a + rows, d = c + 1;
                indices.AddRange([a, b, c, b, d, c]);
            }
        return ([.. vertices], [.. normals], [.. indices]);
    }
}
