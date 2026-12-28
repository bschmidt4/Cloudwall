using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Net;

/// <summary>An arrow in the air, as a client knows it.</summary>
public sealed class RemoteArrow(uint owner, uint sequence, ArrowFlight flight, ShotLook look = ShotLook.Arrow)
{
    /// <summary>Its end is sent in parts of a tick after it was let go.</summary>
    public const float EndSteps = 16f;

    /// <summary>0 for one of the player's own that the server has not confirmed yet.</summary>
    public uint Id { get; internal set; }
    public uint Owner { get; } = owner;
    public ShotLook Look { get; internal set; } = look;
    /// <summary>Which ball it is, if it is one.</summary>
    public Items.Find Find { get; init; }
    internal uint Sequence { get; } = sequence;
    public ArrowFlight Flight { get; internal set; } = flight;
    /// <summary>How much later it is for the islands it passes than for the people. See the server.</summary>
    public double Lead { get; internal set; }

    /// <summary>Where to draw it. Someone who sees islands at another moment than whoever shot it sees it beside the same things all the same.</summary>
    /// <param name="tick">The moment that people are shown at.</param>
    /// <param name="placed">The moment that islands are shown at.</param>
    public Vector3 Shown(double tick, double placed, FrameTable frames)
    {
        Vector3 at = Flight.At(tick);
        return frames.Carry(frames.FrameFor(at, 0, tick + Lead), at, tick + Lead, placed);
    }

    /// <summary>When it ends, once that is known.</summary>
    public double? EndsAt { get; internal set; }
    public ArrowEnd End { get; internal set; }
    /// <summary>When it seems to touch something. Only for the player's own, because the server's answer takes a moment.</summary>
    internal double? Touches;
    internal double Checked = flight.Birth;

    public bool FliesAt(double tick) => tick >= Flight.Birth && !(tick >= (EndsAt ?? Touches));
}
