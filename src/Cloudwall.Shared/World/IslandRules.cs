namespace Cloudwall.Shared.World;

/// <summary>How cloud islands come and go. All lengths in meters.</summary>
/// <param name="Count">How many there are at once for each kilometer from the middle of the land to the cliffs, but at least that many.</param>
/// <param name="Speed">In meters per second.</param>
/// <param name="LeastGap">How close to the cliff they come at least, and at most.</param>
/// <param name="Reach">Up to which distance from the cliff someone can glide home.</param>
/// <param name="LostAt">Whoever is still aboard this far away is lost.</param>
/// <param name="GoneAt">From this distance on an island is no longer in the world.</param>
/// <param name="Below">How much lower than the cliffs they pass.</param>
/// <param name="WindAbove">How far above the cliffs their wind carries a glider.</param>
public sealed record IslandRules(int Count, float Speed, float LeastRadius, float MostRadius, float LeastGap, float MostGap, float Reach, float LostAt, float GoneAt, float Below, float WindAbove)
{
    /// <summary>What is wrong with them, or null.</summary>
    public string? Problem =>
        Count is not (>= 0 and <= 12) ? "count must be 0 to 12"
        : Speed is not (>= 0.1f and <= 5f) ? "speed must be 0.1 to 5"
        : !(LeastRadius >= 50f && MostRadius >= LeastRadius && MostRadius <= 120f) ? "leastRadius and mostRadius must be 50 to 120"
        : !(LeastGap >= 25f && MostGap >= LeastGap + 5f) ? "leastGap must be at least 25, and mostGap 5 more than that"
        : !(Reach > MostGap && LostAt > Reach && GoneAt >= LostAt + 20f && GoneAt <= 1000f) ? "reach, lostAt and goneAt must each be more than the one before, and goneAt at most 1000"
        : Below is not (>= 0f and <= 50f) ? "below must be 0 to 50"
        : WindAbove is not (>= 0f and <= 100f) ? "windAbove must be 0 to 100"
        : null;
}

/// <summary>An island as it is saved. It goes on from there, since islands stand still while the server is off.</summary>
/// <param name="Secret">What decides its treasure and the answers to its puzzles. Never sent to anyone.</param>
/// <param name="Gone">What was picked there.</param>
/// <param name="Stocked">Whether its chests have been filled. That happens once.</param>
/// <param name="Puzzle">How the stones of its puzzle stand, or null if nobody has made it up yet.</param>
/// <param name="Open">Whether the puzzle was solved.</param>
public sealed record SavedIsland(ushort Id, uint Seed, ulong Secret, System.Numerics.Vector3 At, System.Numerics.Vector3 Velocity, float Radius, float Wind, GoneProps Gone = default, bool Stocked = false, byte[]? Puzzle = null, bool Open = false);
