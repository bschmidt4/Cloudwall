namespace Cloudwall.Shared.World;

/// <summary>The untouched mainland: heights before anyone digs. There is no ground beyond the cliff edge.</summary>
public sealed class LandShape(uint seed, float radius)
{
    private readonly Noise _hills = new(seed), _edge = new(seed ^ 0x5bd1e995u);

    public uint Seed { get; } = seed;
    public float Radius { get; } = radius;

    /// <summary>Height at a whole-meter point, or NaN where there is no land.</summary>
    public float HeightAt(int x, int z) => IsLand(x, z) ? SurfaceAt(x, z) : float.NaN;

    public bool IsLand(float x, float z)
    {
        float r = MathF.Sqrt(x * x + z * z);
        return r < 1f || r < EdgeRadius(x / r, z / r);
    }

    /// <summary>Distance from the center to the cliff edge in a direction (a unit vector).</summary>
    public float EdgeRadius(float dirX, float dirZ) =>
        Radius * (0.88f + 0.12f * _edge.Fractal(dirX * 2.2f + 11f, dirZ * 2.2f + 5f, 4));

    public float SurfaceAt(float x, float z) =>
        _hills.Fractal(x * 0.008f, z * 0.008f, 4) * 14f + _hills.Fractal(x * 0.05f + 90f, z * 0.05f, 2) * 0.8f;
}
