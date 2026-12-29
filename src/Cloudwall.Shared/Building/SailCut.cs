using System.Numerics;

namespace Cloudwall.Shared.Building;

/// <summary>How the cloth of a sail is cut, and where it is tied. All places are measured like the solid parts of its piece: the mast is at 0, 0, and ahead is -Z.</summary>
/// <param name="At">Where each point is while a steady wind fills it. Both numbers go from 0 to 1, up to all that is sewn together.</param>
/// <param name="Held">Whether a point is tied to a pole or rope.</param>
/// <param name="From">One end of what it is rolled up on.</param>
/// <param name="Square">Whether it stands across the ship, and is filled from behind. Others stand along it, and are filled from either side.</param>
/// <param name="Beside">Whether it hangs beside the mast instead of ahead or behind it.</param>
public sealed record SailCut(Func<float, float, Vector3> At, Func<float, float, bool> Held, Vector3 From, Vector3 To, bool Square, bool Beside = false)
{
    /// <summary>How many ribs the ribbed sail has, not counting the pole at its foot.</summary>
    public const int Ribs = 5;
    /// <summary>The lower corners of a great sail are this far apart, and the upper ones this far.</summary>
    public const float GreatFoot = 6.5f, GreatTop = 5.6f;
    public static readonly Vector3 LateenClew = new(-0.28f, 0.5f, 2.5f), GaffTack = new(0f, 0.5f, 0.2f), GaffClew = new(0f, 0.5f, 2.85f), RibTack = new(-0.28f, 0.45f, -0.9f), RibClew = new(-0.28f, 0.45f, 2.6f),
        JibHead = new(0f, 2.8f, -0.45f), JibTack = new(0f, 0.2f, -2.95f), JibClew = new(0f, 0.55f, -0.35f), TallHead = new(0f, 2.85f, 0.24f), TallTack = new(0f, -2.45f, 0.24f), TallClew = new(0f, -2.35f, 3.9f);

    private static readonly Dictionary<PieceShape, SailCut> All = new[] { PieceShape.Sail, PieceShape.MastSail, PieceShape.TopSail, PieceShape.GreatSail, PieceShape.LateenSail, PieceShape.GaffSail, PieceShape.BattenSail, PieceShape.JibSail, PieceShape.TallSail }
        .ToDictionary(s => s, Cut);
    public static SailCut Of(PieceShape shape) => All[shape];

    /// <summary>One of the ribs, from the lowest at 0 to the highest at 1.</summary>
    public static (Vector3 From, Vector3 To) Rib(float v)
    {
        var (from, to) = PieceForm.YardOf(PieceShape.BattenSail);
        return (Vector3.Lerp(RibTack, from, v), Vector3.Lerp(RibClew, to, v) + new Vector3(0f, 0f, 0.35f * Wave(v)));
    }

    /// <summary>0 at both ends, and 1 in the middle.</summary>
    private static float Wave(float t) => MathF.Sin(t * MathF.PI);

    private static SailCut Cut(PieceShape shape)
    {
        const float end = 0.999f, start = 0.001f;
        var (from, to) = PieceForm.YardOf(shape);
        // Between two poles, held at the upper one and by its lower corners
        static SailCut Square(float foot, float top, float low, float high, float ahead, float deep) => new(
            (u, v) => new Vector3((u - 0.5f) * (foot + (top - foot) * v), low + v * (high - low), -ahead - deep * Wave(v) * (0.7f + 0.3f * Wave(u))),
            (u, v) => v > end || v < start && u is < start or > end, new(-top / 2f, high - 0.16f, -ahead), new(top / 2f, high - 0.16f, -ahead), Square: true);
        switch (shape)
        {
            case PieceShape.Sail:
                return Square(2.6f, 2.6f, 0.78f, 2.78f, 0.2f, 0.45f);
            case PieceShape.MastSail:
                return Square(PieceForm.SailWidth - 0.3f, PieceForm.SailWidth - 0.3f, 0.34f, 2.76f, 0.38f, 0.65f);
            case PieceShape.TopSail:
                return Square(3.8f, 2.3f, 0.34f, 2.76f, 0.38f, 0.55f);
            case PieceShape.GreatSail:
                // Its foot is cut in an arch, and only ropes hold it.
                return Square(GreatFoot, GreatTop, -2.75f, 2.7f, 0.4f, 1.5f) with
                {
                    At = (u, v) => new Vector3((u - 0.5f) * (GreatFoot + (GreatTop - GreatFoot) * v), -2.75f + v * 5.45f + (1f - v) * (1f - v) * 0.8f * Wave(u),
                        -0.4f - 1.5f * Wave(MathF.Pow(0.1f + v * 0.9f, 0.85f)) * (0.45f + 0.55f * Wave(u))),
                };
            case PieceShape.LateenSail:
                return new(
                    (u, v) => Vector3.Lerp(Vector3.Lerp(from, to, 0.02f + u * 0.96f), LateenClew, v) - Vector3.UnitX * (0.08f + (0.55f * Wave(v) + 0.1f * v) * Wave(u)),
                    (u, v) => v < start || v > end, Vector3.Lerp(from, to, 0.06f), Vector3.Lerp(from, to, 0.94f), Square: false, Beside: true);
            case PieceShape.GaffSail:
                return new(
                    (u, v) => Vector3.Lerp(Vector3.Lerp(GaffTack, GaffClew, u), Vector3.Lerp(from, to, u), v) - Vector3.UnitX * (0.5f * Wave(u) * Wave(0.1f + v * 0.9f)),
                    (u, v) => u < start || v > end || u > end && v < start, GaffTack + new Vector3(0f, 0.14f, 0.15f), GaffClew + new Vector3(0f, 0.14f, -0.15f), Square: false);
            case PieceShape.BattenSail:
                return new(
                    (u, v) => Rib(v) is var (a, b) ? Vector3.Lerp(a, b, u) - Vector3.UnitX * (0.16f * MathF.Abs(MathF.Sin(v * Ribs * MathF.PI)) * Wave(u)) : default,
                    // Every third row of points lies on a rib.
                    (_, v) => MathF.Abs(v * Ribs - MathF.Round(v * Ribs)) < 0.01f, RibTack + new Vector3(0f, 0.25f, 0.1f), RibClew + new Vector3(0f, 0.25f, -0.1f), Square: false, Beside: true);
            case PieceShape.JibSail:
                return new(
                    (u, v) => Vector3.Lerp(Vector3.Lerp(JibTack, JibHead, 0.04f + u * 0.93f), JibClew, v) - Vector3.UnitX * (0.42f * Wave(v) * Wave(u)),
                    (u, v) => v < start || v > end, Vector3.Lerp(JibTack, JibHead, 0.08f), Vector3.Lerp(JibTack, JibHead, 0.94f), Square: false);
            default:
                // Its edge behind is curved a little.
                return new(
                    (u, v) => Vector3.Lerp(Vector3.Lerp(TallTack, TallClew, u), TallHead, v * 0.97f) + new Vector3(-0.75f * Wave(u) * Wave(0.12f + v * 0.88f), 0f, u * 0.35f * Wave(v)),
                    (u, v) => u < start || v > end || u > end && v < start, TallTack + new Vector3(0f, 0.16f, 0.15f), TallClew + new Vector3(0f, 0.16f, -0.15f), Square: false);
        }
    }

    /// <summary>Where a point goes when the sail is rolled up.</summary>
    public Vector3 Rolled(Vector3 at)
    {
        Vector3 way = To - From;
        return From + way * Math.Clamp(Vector3.Dot(at - From, way) / way.LengthSquared(), 0f, 1f);
    }
}
