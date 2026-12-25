namespace Cloudwall.Shared.World;

/// <summary>
/// Seeded value noise built only from integer hashing and basic arithmetic, so a Windows client and a
/// Linux server get the same numbers.
/// </summary>
public readonly struct Noise(uint seed)
{
    private float Lattice(int x, int z)
    {
        uint h = seed ^ ((uint)x * 0x9E3779B1u) ^ ((uint)z * 0x85EBCA77u);
        h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
        h = (h ^ (h >> 12)) * 0x297A2D39u;
        h ^= h >> 15;
        return (h & 0xFFFFFF) / (float)0xFFFFFF * 2f - 1f;
    }

    /// <summary>Smooth noise from -1 to 1.</summary>
    public float At(float x, float z)
    {
        float fx = MathF.Floor(x), fz = MathF.Floor(z);
        int ix = (int)fx, iz = (int)fz;
        float u = x - fx, v = z - fz;
        u = u * u * u * (u * (u * 6f - 15f) + 10f);
        v = v * v * v * (v * (v * 6f - 15f) + 10f);
        float a = Lattice(ix, iz), b = Lattice(ix + 1, iz), c = Lattice(ix, iz + 1), d = Lattice(ix + 1, iz + 1);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    /// <summary>Several layers of noise, each finer and fainter than the last. Roughly -1 to 1.</summary>
    public float Fractal(float x, float z, int octaves)
    {
        float sum = 0f, amplitude = 0.5f, total = 0f;
        for (int i = 0; i < octaves; i++)
        {
            sum += At(x, z) * amplitude;
            total += amplitude;
            amplitude *= 0.5f;
            x = x * 2.03f + 17.1f;
            z = z * 2.03f - 9.7f;
        }
        return sum / total;
    }
}
