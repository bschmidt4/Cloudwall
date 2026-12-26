namespace Cloudwall.Shared.Sim;

/// <param name="Most">How many can be in one clan.</param>
/// <param name="RejoinMinutes">How long someone who left a clan must wait until they can be in another.</param>
public sealed record ClanRules(int Most, float RejoinMinutes)
{
    /// <summary>What is wrong with them, or null.</summary>
    public string? Problem =>
        Most is not (>= 2 and <= 100) ? "most must be 2 to 100"
        : RejoinMinutes is not (>= 0f and <= 100_000f) ? "rejoinMinutes must be 0 to 100000"
        : null;
}

/// <summary>Why something about a clan didn't work, or that it did.</summary>
public enum ClanProblem : byte
{
    BadName, NameTaken,
    /// <summary>They left another clan a short while ago.</summary>
    TooSoon,
    Full,
    /// <summary>The one to invite isn't close by.</summary>
    TooFar,
    /// <summary>The one to invite is in a clan already.</summary>
    HasClan,
    /// <summary>The invitation doesn't hold any more.</summary>
    TooLate,
    /// <summary>Nothing is wrong: the invitation reached them.</summary>
    None,
}

/// <summary>What someone wants with a clan.</summary>
public enum ClanWish : byte { Found, Invite, Accept, Decline, Leave, Expel }

/// <param name="Members">In the order in which they joined. The first one leads.</param>
/// <param name="Me">Which of them the player is.</param>
public sealed record ClanInfo(string Name, IReadOnlyList<(string Name, bool Online)> Members, int Me)
{
    public bool Leads => Me == 0;
}
