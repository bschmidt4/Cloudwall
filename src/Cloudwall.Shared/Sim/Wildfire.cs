using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>A square of grass that burns or burned.</summary>
/// <param name="From">The tick at which it caught fire, and <paramref name="Until"/> when nothing is left to burn.</param>
/// <param name="Ground">How high the ground is there.</param>
public readonly record struct Blaze(uint From, uint Until, float Ground);

/// <summary>
/// Burning grass on the land, in squares. The server decides what catches fire. The rest follows from the time, so that everyone finds the same:
/// how high the flames are, where hot air rises, and how far the grass has grown back.
/// </summary>
public sealed class Wildfire
{
    /// <summary>How wide a square is, in meters.</summary>
    public const int Size = 2;
    /// <summary>How long it takes until it burns well, and how long a square burns altogether.</summary>
    public const int CatchTicks = SimConfig.TickRate, BurnTicks = 12 * SimConfig.TickRate;
    /// <summary>For how long the ground stays black, and how long the grass takes to grow back after that. Until then nothing burns there.</summary>
    public const int CharTicks = 90 * SimConfig.TickRate, RegrowTicks = 150 * SimConfig.TickRate;
    /// <summary>How high above the ground hot air still carries a glider, and how fast it rises.</summary>
    public const float LiftHeight = 24f, Lift = 7f;
    /// <summary>How far around someone burning grass matters, and how much of it there has to be before the air rises.</summary>
    private const int LiftReach = 2, LeastBurning = 3;
    private const float LiftFade = 7f, CoolSeconds = 3f;

    private readonly Dictionary<(int X, int Z), Blaze> _squares = [];

    public IReadOnlyDictionary<(int X, int Z), Blaze> Squares => _squares;

    public static (int X, int Z) SquareAt(float x, float z) => ((int)MathF.Floor(x / Size), (int)MathF.Floor(z / Size));

    public static Vector2 MiddleOf((int X, int Z) square) => new((square.X + 0.5f) * Size, (square.Z + 0.5f) * Size);

    public void Set((int X, int Z) square, Blaze blaze) => _squares[square] = blaze;

    public bool Remove((int X, int Z) square) => _squares.Remove(square);

    /// <summary>How strongly a square burns: from 0 to 1.</summary>
    public static float Burning(in Blaze blaze, double tick) =>
        tick <= blaze.From || tick >= blaze.Until ? 0f : (float)Math.Min(1.0, Math.Min((tick - blaze.From) / CatchTicks, (blaze.Until - tick) / (2.0 * SimConfig.TickRate)));

    /// <summary>How little grass is left there: 1 for none.</summary>
    public static float Charred(in Blaze blaze, double tick)
    {
        if (tick <= blaze.From)
            return 0f;
        // Rain may have put it out before it was all gone.
        float most = Math.Min(1f, (blaze.Until - blaze.From) / (5f * SimConfig.TickRate));
        return most * (float)Math.Clamp(Math.Min((tick - blaze.From) / (5.0 * SimConfig.TickRate), 1.0 - (tick - blaze.Until - CharTicks) / RegrowTicks), 0.0, 1.0);
    }

    /// <summary>Whether it is as if nothing had ever burned there.</summary>
    public static bool Over(in Blaze blaze, double tick) => tick >= blaze.Until + (double)CharTicks + RegrowTicks;

    public float BurningAt(Vector3 at, double tick) => _squares.TryGetValue(SquareAt(at.X, at.Z), out var blaze) ? Burning(blaze, tick) : 0f;

    /// <summary>How fast hot air lifts a glider at a place, or 0. It still rises for a few seconds after the last flame.</summary>
    public float LiftAt(Vector3 at, double tick)
    {
        if (_squares.Count == 0)
            return 0f;
        var (cx, cz) = SquareAt(at.X, at.Z);
        float hot = 0f, ground = 0f;
        for (int z = cz - LiftReach; z <= cz + LiftReach; z++)
            for (int x = cx - LiftReach; x <= cx + LiftReach; x++)
                if (_squares.TryGetValue((x, z), out var blaze) && tick > blaze.From && tick < blaze.Until + CoolSeconds * SimConfig.TickRate)
                {
                    float some = (float)Math.Min(1.0, (tick - blaze.From) / CatchTicks);
                    (hot, ground) = (hot + some, ground + blaze.Ground * some);
                }
        if (hot < LeastBurning)
            return 0f;
        float high = at.Y - ground / hot;
        return high is < -2f or >= LiftHeight ? 0f : Lift * MathF.Min(1f, (LiftHeight - high) / LiftFade) * MathF.Min(1f, 0.4f + hot / 14f);
    }
}
