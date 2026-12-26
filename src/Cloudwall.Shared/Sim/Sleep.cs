using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>What can happen to people while they are away. Their body stays asleep in the world.</summary>
/// <param name="SleepDays">After this many days a body is no longer in the world, and safe. Otherwise more and more would lie around for good.</param>
/// <param name="SleeperLoses">How much of what they carry someone loses who is robbed or killed asleep: 1 is all of it. That happens once until they are back.</param>
/// <param name="BedMinutes">After waking up in their bed, for how long it can't be used again.</param>
public sealed record SleepRules(float SleepDays, float SleeperLoses, float BedMinutes)
{
    /// <summary>From how far someone can go through the pockets of a sleeping body.</summary>
    public const float RobReach = 2.5f;
}

public enum SleepFate : byte
{
    Safe,
    /// <summary>Someone took what there was to take, but let them live.</summary>
    Robbed,
    /// <summary>They wake up in their bed or where they started, and until then nothing of them is in the world.</summary>
    Killed,
}

/// <summary>How someone who is away is doing.</summary>
/// <param name="Since">In seconds since 1970, or 0 while they are playing.</param>
/// <param name="Cause">What killed them, if anything did.</param>
/// <param name="By">The key of whoever robbed or killed them, or nothing.</param>
public readonly record struct Sleep(long Since, SleepFate Fate = SleepFate.Safe, DeathCause Cause = DeathCause.Void, string? By = null);

/// <summary>Whether someone nearby is asleep, and whether they still have something that can be taken.</summary>
public enum Slumber : byte { Awake, Asleep, Robbed }

/// <summary>Where someone woke up after dying.</summary>
public enum Waking : byte { Start, Bed, BedNotReady, NoRoom }
