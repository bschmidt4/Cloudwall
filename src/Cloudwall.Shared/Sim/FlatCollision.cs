using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>An endless flat floor. Lets tests and engine-free servers run without real geometry.</summary>
public sealed class FlatCollision(float height = 0f) : ICollisionWorld
{
    public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        hit = default;
        float gap = feet.Y - height;
        if (motion.Y >= 0f || gap + motion.Y > 0f)
            return false;
        hit = new SweepHit { Travel = motion * Math.Clamp(gap / -motion.Y, 0f, 1f), Normal = Vector3.UnitY };
        return true;
    }
}
