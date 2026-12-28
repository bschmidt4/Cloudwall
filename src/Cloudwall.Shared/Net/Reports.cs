using System.Numerics;

namespace Cloudwall.Shared.Net;

/// <summary>What people send that is not part of playing.</summary>
/// <remarks>God, CallShip and CallPirates only on a server for testing. A picture comes in parts, after the problem it belongs to.</remarks>
public enum TellKind : byte { Report, God, CallShip, CallPirates, Problem, Picture, CallBird }

/// <summary>Who a report is about. Players often don't know the name.</summary>
public enum ReportOn : byte { Someone, WhoeverHurtMe, Name }

/// <summary>Players choose one of the first four. The last comes from the server itself.</summary>
public enum ReportKind : byte { Cheating, Insults, Bug, Other, Suspicion }

/// <summary>A report that no admin has settled yet.</summary>
/// <param name="Ago">In seconds.</param>
/// <param name="By">Who sent it, or "" for the server.</param>
/// <param name="At">Where the one it is about was.</param>
/// <param name="Happened">What the two did to each other and to others shortly before, a line each.</param>
public sealed record SeenReport(uint Id, uint Ago, string By, string About, ReportKind Kind, string Note, Vector3 At, string Happened)
{
    /// <summary>How long a note may be, in letters.</summary>
    public const int MaxNote = 200;
    internal const int MaxHappened = 4000;
}

/// <summary>What someone lost when they died or were robbed.</summary>
/// <param name="How">Such as "killed by Ann".</param>
/// <param name="Items">In words.</param>
/// <param name="Given">Whether an admin gave it back already.</param>
public sealed record SeenLoss(uint Id, uint Ago, string Name, string How, Vector3 At, string Items, bool Given)
{
    internal const int MaxItems = 4000;
}
