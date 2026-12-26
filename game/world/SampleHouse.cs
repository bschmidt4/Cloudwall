using System.Collections.Generic;
using Cloudwall.Shared.Building;

namespace Cloudwall.Game.World;

/// <summary>A two-story wooden house for automated checks and load tests, in an order in which it can be built.</summary>
public static class SampleHouse
{
    public const int MinX = -1, MaxX = 1, MinZ = -1, MaxZ = 2;

    /// <summary>The cells (0, 0) and (0, 1) have no floor, because the way down into a cellar fits there.</summary>
    public static IEnumerable<(string Item, Place At)> Pieces()
    {
        for (int z = MaxZ; z >= MinZ; z--)
            for (int x = MinX; x <= MaxX; x++)
                if (x != 0 || z is not (0 or 1))
                    yield return ("wood_foundation", new Place(x, 0, z));
        for (int level = 0; level < 2; level++)
        {
            for (int x = MinX; x <= MaxX; x++)
            {
                yield return (level == 0 && x == 0 ? "wood_doorway" : "wood_window", new Place(x, level, MinZ));
                yield return ("wood_wall", new Place(x, level, MaxZ + 1));
            }
            for (int z = MinZ; z <= MaxZ; z++)
            {
                yield return (z == 0 ? "wood_window" : "wood_wall", new Place(MinX, level, z, 1));
                yield return ("wood_wall", new Place(MaxX + 1, level, z, 1));
            }
            if (level == 0)
            {
                yield return ("wood_door", new Place(0, 0, MinZ));
                yield return ("wood_stairs", new Place(1, 0, 1, 2));
                yield return ("wood_stairs", new Place(0, -1, MinZ - 1, 2));
            }
            // From the outside in, or nothing would hold up the middle.
            foreach (int z in new[] { MinZ, MaxZ, 0, 1 })
                foreach (int x in new[] { MinX, MaxX, 0 })
                    if (level == 1 || (x, z) != (1, 1))
                        yield return ("wood_floor", new Place(x, level + 1, z));
        }
        yield return ("chest", new Place(-1, 1, 2, 2));
        foreach (int z in new[] { MinZ, MaxZ + 1 })
        {
            yield return ("wood_gable", new Place(MinX, 2, z));
            yield return ("wood_gable", new Place(MaxX, 2, z, 2));
            yield return ("wood_wall", new Place(0, 2, z));
        }
        for (int z = MinZ; z <= MaxZ; z++)
        {
            yield return ("wood_roof", new Place(MinX, 2, z, 3));
            yield return ("wood_roof", new Place(MaxX, 2, z, 1));
        }
        foreach (int z in new[] { MinZ, MaxZ, 0, 1 })
            yield return ("wood_floor", new Place(0, 3, z));
    }
}
