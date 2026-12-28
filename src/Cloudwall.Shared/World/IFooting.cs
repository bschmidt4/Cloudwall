using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>Something with an edge that creatures walk about on: a cloud island, or the decks of a ship. All places are measured from it.</summary>
public interface IFooting
{
    /// <summary>How high someone stands there, or NaN past its edge. If there are several decks, on the highest.</summary>
    float GroundAt(float x, float z);

    /// <summary>Whether something solid is this close to a place.</summary>
    bool Covers(Vector2 at, float reach);

    /// <summary>The same as <see cref="GroundAt"/>, on the deck closest to a height.</summary>
    float GroundNear(float x, float z, float near) => GroundAt(x, z);

    /// <summary>How high someone stands there on one level, or NaN if it doesn't carry them.</summary>
    float GroundOn(float x, float z, int level) => level == 0 ? GroundAt(x, z) : float.NaN;

    /// <summary>How high someone is on their way.</summary>
    float Follow(in Leg leg, double tick) => leg.At(tick) is var at ? GroundAt(at.X, at.Y) : float.NaN;

    /// <summary>The same as <see cref="Covers"/>, for someone who stands this high.</summary>
    bool CoversAt(Vector2 at, float height, float reach) => Covers(at, reach);
}
