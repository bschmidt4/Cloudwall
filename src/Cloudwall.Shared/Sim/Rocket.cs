using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>How a burst spreads: evenly to all sides, as a flat ring, as long branches that hang down, as a ball in a ring, or in crackling sparks.</summary>
public enum RocketBurst : byte { Ball, Ring, Willow, Double, Crackle }

/// <summary>How a rocket flies that someone lit. It hurts nobody, so only its start comes from the server, and everything else follows from its seed.</summary>
public readonly record struct Rocket(uint Seed)
{
    /// <summary>How long it hisses before it goes up, and how long it flies.</summary>
    public const int FuseTicks = 2 * SimConfig.TickRate, FlightTicks = 56;
    /// <summary>From how far away everyone is told, how much free sky it needs, and how far in front of someone it stands.</summary>
    public const float Seen = 1800f, Sky = 40f, Ahead = 0.7f;
    /// <summary>How many of one person can burn at once.</summary>
    public const int Most = 6;

    private float Part(int which) => ((Seed * 2654435761u ^ (uint)which * 2246822519u) * 3266489917u >> 12) / (float)(1 << 20);

    public RocketBurst Burst => (RocketBurst)(int)(Part(1) * 5f);

    /// <summary>Where it bursts, seen from where it stood: nearly straight up.</summary>
    public Vector3 Top
    {
        get
        {
            var (sin, cos) = MathF.SinCos(Part(2) * MathF.Tau);
            float aside = 2f + 7f * Part(3);
            return new Vector3(sin * aside, 58f + 24f * Part(4), cos * aside);
        }
    }

    /// <summary>How far up it is after a part of its flight. It is slow at first, and nearly stands still where it bursts.</summary>
    public static float Way(float part) => part * part * (3f - 2f * part) * 0.55f + 0.45f * (1f - (1f - part) * (1f - part));
}
