using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>Something with an edge that creatures walk about on: a cloud island, or the deck of a ship. All places are measured from it.</summary>
public interface IFooting
{
    /// <summary>How high someone stands there, or NaN past its edge.</summary>
    float GroundAt(float x, float z);

    /// <summary>Whether something solid is this close to a place.</summary>
    bool Covers(Vector2 at, float reach);
}
