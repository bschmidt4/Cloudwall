using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Water in a hollow of the land: straight where a quay stands, and with a winding shore everywhere else.</summary>
/// <param name="At">Its middle, from the middle of the town.</param>
/// <param name="Half">How far it reaches to both sides, and toward the quay and away from it.</param>
/// <param name="Yaw">Toward the quay.</param>
/// <param name="Level">How high the water is, from where the ground of the town began.</param>
public sealed record Cove(Vector2 At, Vector2 Half, float Yaw, float Level, Noise Rough)
{
    /// <summary>How far below the shore its floor and its surface are, and over how many meters the shore goes down.</summary>
    public const float Deep = 2.7f, Under = 0.5f;
    private const float Bank = 5.5f;

    /// <summary>About how far a place is outside of it, in meters, or below 0 inside.</summary>
    public float Outside(Vector2 at)
    {
        var (sin, cos) = MathF.SinCos(Yaw);
        Vector2 to = at - At;
        float aside = to.X * cos - to.Y * sin, ahead = to.X * sin + to.Y * cos;
        float x = MathF.Abs(aside) / Half.X, z = MathF.Abs(ahead) / Half.Y, round = MathF.Cbrt(x * x * x + z * z * z);
        // No bays where the quay is
        float wild = Math.Clamp(1f - ahead / Half.Y * 1.6f, 0f, 1f);
        return (round - 1f) * MathF.Min(Half.X, Half.Y) + wild * 2.2f * Rough.Fractal(at.X * 0.11f, at.Y * 0.11f, 2);
    }

    /// <summary>How much lower the ground is there because of it.</summary>
    public float Dug(Vector2 at)
    {
        float t = Math.Clamp((Outside(at) + Bank - 1f) / Bank, 0f, 1f);
        return Deep * (1f - t * t * (3f - 2f * t));
    }
}
