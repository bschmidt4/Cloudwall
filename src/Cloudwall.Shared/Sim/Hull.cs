using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>Append only: saves and messages hold the number.</summary>
public enum BoatKind : byte
{
    /// <summary>Slow to turn, with room for a crew and a lot of cargo.</summary>
    Longboat,
    /// <summary>Quick and light, for two.</summary>
    Canoe,
    /// <summary>Slow, but easily made from what lies in a forest. Everyone stands on it.</summary>
    Raft,
}

/// <summary>What sets one kind of boat apart from the others.</summary>
/// <param name="Size">How wide, tall and long it is.</param>
/// <param name="Draft">How deep it lies in the water.</param>
/// <param name="Speed">How fast someone rows it in still water.</param>
/// <param name="Turn">How fast it turns, in radians each second.</param>
/// <param name="Seats">Where those sit who don't row, to the right of and behind the one who does. That one is in the middle.</param>
public sealed record Hull(Vector3 Size, float Draft, float Speed, float Acceleration, float Turn, Vector2[] Seats)
{
    private static readonly Hull[] All =
    [
        new(new(2f, 0.9f, 6.2f), 0.4f, 4f, 4f, 1.3f, [new(0f, 0.93f), new(0f, 1.86f), new(0f, -0.93f)]),
        new(new(1f, 0.5f, 4.6f), 0.18f, 5f, 6f, 2.2f, [new(0f, 1.3f)]),
        new(new(2.5f, 0.4f, 3.3f), 0.22f, 2.6f, 4f, 1.4f, [new(-0.7f, 0.9f), new(0.7f, 0.9f)]),
    ];

    public const int Kinds = 3;

    public static Hull Of(BoatKind kind) => All[Math.Min((int)kind, Kinds - 1)];

    /// <summary>Where a seat is, seen from the middle of the boat.</summary>
    public Vector3 SeatAt(int seat, float facing)
    {
        var at = Seats[Math.Min(seat, Seats.Length - 1)];
        (float sin, float cos) = MathF.SinCos(facing);
        return new Vector3(sin * at.Y + cos * at.X, 0f, cos * at.Y - sin * at.X);
    }
}
