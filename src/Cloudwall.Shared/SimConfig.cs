namespace Cloudwall.Shared;

/// <summary>Numbers the client and server must agree on.</summary>
public static class SimConfig
{
    /// <summary>Bump whenever a message layout or movement rule changes. Mismatched clients are refused.</summary>
    public const ushort ProtocolVersion = 59;

    public const int DefaultPort = 7777;
    public const int TickRate = 30;
    public const float TickDelta = 1f / TickRate;

    /// <summary>Snapshots go out every other tick: 15 per second.</summary>
    public const int SnapshotEveryTicks = 2;

    /// <summary>Largest unreliable packet we send. Kept under the smallest common internet packet size.</summary>
    public const int MaxDatagram = 1000;

    public const float InterestCell = 64f;
    public const float InterestEnter = 160f;
    /// <summary>Larger than the enter distance so things on the boundary don't flicker in and out.</summary>
    public const float InterestLeave = 192f;

    /// <summary>How far in the past other players are drawn, so there is always a next position to move toward.</summary>
    public const double InterpolationTicks = 4;

    /// <summary>The furthest back a hit may be checked (about 200 ms on top of the interpolation delay).</summary>
    public const int MaxRewindTicks = 10;

    public const int MaxNameLength = 24;
}
