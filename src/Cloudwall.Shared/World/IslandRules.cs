namespace Cloudwall.Shared.World;

/// <summary>How cloud islands come and go. All lengths in meters, and all times in minutes.</summary>
/// <param name="Count">How many there are at once for each kilometer from the middle of the land to the cliffs, but at least that many.</param>
/// <param name="LeastStay">How long the smallest ones are within reach.</param>
/// <param name="MostStay">How long the largest ones are.</param>
/// <param name="Falls">How often one breaks loose and falls at the end, from 0 to 1. The others drift out of sight.</param>
/// <param name="LeastGap">How close to the cliff they come at least, and at most.</param>
/// <param name="Reach">Up to which distance from the cliff someone can glide home.</param>
/// <param name="LostAt">Whoever is still aboard this far away is lost.</param>
/// <param name="GoneAt">From this distance on an island is no longer in the world.</param>
/// <param name="Below">How much lower than the cliffs they pass.</param>
/// <param name="WindAbove">How far above the cliffs their wind carries a glider.</param>
/// <param name="Far">Those that only mounts and ships can reach, or null if there are none.</param>
/// <param name="Wrecks">On how many of them there is a wrecked ship, from 0 to 1, if there is room for it.</param>
public sealed record IslandRules(int Count, float LeastRadius, float MostRadius, float LeastStay, float MostStay, float Falls, float LeastGap, float MostGap, float Reach, float LostAt, float GoneAt, float Below, float WindAbove, FarRules? Far = null, float Wrecks = 0f)
{
    /// <summary>What is wrong with them, or null.</summary>
    public string? Problem =>
        Count is not (>= 0 and <= 12) ? "count must be 0 to 12"
        : !(LeastRadius >= 45f && MostRadius >= LeastRadius && MostRadius < IslandShape.FarFrom) ? $"leastRadius and mostRadius must be 45 to {IslandShape.FarFrom - 1f}"
        : !(LeastStay >= 2f && MostStay >= LeastStay && MostStay <= 120f) ? "leastStay and mostStay must be 2 to 120"
        : Falls is not (>= 0f and <= 1f) ? "falls must be 0 to 1"
        : !(LeastGap >= 25f && MostGap >= LeastGap + 5f) ? "leastGap must be at least 25, and mostGap 5 more than that"
        : !(Reach > MostGap && LostAt > Reach && GoneAt >= LostAt + 20f && GoneAt <= 1000f) ? "reach, lostAt and goneAt must each be more than the one before, and goneAt at most 1000"
        : Below is not (>= 0f and <= 50f) ? "below must be 0 to 50"
        : WindAbove is not (>= 0f and <= 100f) ? "windAbove must be 0 to 100"
        : Wrecks is not (>= 0f and <= 1f) ? "wrecks must be 0 to 1"
        : Far?.Problem is { } problem ? $"far: {problem}"
        : null;
}

/// <summary>The same for the large islands far out.</summary>
/// <param name="Lowest">How far their middle is above the usual cliff at least, and at most.</param>
/// <param name="Reach">The countdown ends when they are this far from the cliffs, or fall.</param>
public sealed record FarRules(int Count, float LeastRadius, float MostRadius, float LeastStay, float MostStay, float Falls, float LeastGap, float MostGap, float Reach, float LostAt, float GoneAt, float Lowest, float Highest)
{
    public string? Problem =>
        Count is not (>= 0 and <= 6) ? "count must be 0 to 6"
        : !(LeastRadius > IslandShape.FarFrom && MostRadius >= LeastRadius && MostRadius <= 250f) ? $"leastRadius and mostRadius must be {IslandShape.FarFrom + 1f} to 250"
        : !(LeastStay >= 5f && MostStay >= LeastStay && MostStay <= 600f) ? "leastStay and mostStay must be 5 to 600"
        : Falls is not (>= 0f and <= 1f) ? "falls must be 0 to 1"
        : !(LeastGap >= 100f && MostGap >= LeastGap + 5f) ? "leastGap must be at least 100, and mostGap 5 more than that"
        : !(Reach > MostGap && LostAt > Reach && GoneAt >= LostAt + 20f && GoneAt <= 5000f) ? "reach, lostAt and goneAt must each be more than the one before, and goneAt at most 5000"
        : !(Lowest >= -60f && Highest >= Lowest && Highest <= 300f) ? "lowest and highest must be -60 to 300"
        : null;
}

/// <summary>An island as it is saved. It goes on from there, since islands stand still while the server is off.</summary>
/// <param name="Secret">What decides its treasure and the answers to its puzzles. Never sent to anyone.</param>
/// <param name="Gone">What was picked there.</param>
/// <param name="Stocked">Whether its chests have been filled. That happens once.</param>
/// <param name="Puzzle">How the stones of its puzzle stand, or null if nobody has made it up yet.</param>
/// <param name="Open">Whether the puzzle was solved.</param>
/// <param name="HeldFor">For how many more ticks someone holds it in its place.</param>
/// <param name="FallsIn">In how many ticks it falls, or null if it never does.</param>
public sealed record SavedIsland(ushort Id, uint Seed, ulong Secret, System.Numerics.Vector3 At, System.Numerics.Vector3 Velocity, float Radius, float Wind, GoneProps Gone = default, bool Stocked = false, byte[]? Puzzle = null, bool Open = false, int? FallsIn = null, int HeldFor = 0);
