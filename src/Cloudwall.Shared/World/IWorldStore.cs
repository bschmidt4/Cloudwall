using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>What is remembered about a player while they are away.</summary>
/// <param name="Start">Which start point they were given.</param>
/// <param name="Ground">Height of the ground where they stood, or NaN if they were not above any.</param>
/// <param name="Pack">Everything they carry. Counts as unchanged only while it is the same array.</param>
/// <param name="Known">Every kind of item they have ever held. Counts as unchanged only while it is the same array.</param>
/// <param name="Vitals">Their health and needs, or null if they are as good as new.</param>
/// <param name="Sleep">Since when they have been away, and what became of them.</param>
/// <param name="BedReady">From when on they can wake up in their bed again, in seconds since 1970.</param>
/// <param name="Powers">The essences they took in. Here together with the pack, so that none is ever both in there and used.</param>
/// <param name="Jobs">What traders promised them coins for.</param>
/// <param name="ClanReady">From when on they can be in a clan again after they left one, in seconds since 1970.</param>
/// <param name="Figure">Which body they have, for worlds from before there was more to choose.</param>
/// <param name="Guise">What they look like for good, or null if they never chose more than a figure.</param>
public sealed record PlayerRecord(string Name, int Start, MoveState State, float Ground, SavedStack[] Pack, string[]? Known = null, Vitals? Vitals = null,
    Sleep Sleep = default, long BedReady = 0, Powers Powers = default, long ClanReady = 0, Job[]? Jobs = null, Figure Figure = Figure.Man, string Identity = "", Guise? Guise = null)
{
    /// <summary>Names that differ only in capital letters are the same player.</summary>
    public static string KeyOf(string name) => name.ToLowerInvariant();
}

/// <summary>The bodies that players choose from. Only looks differ.</summary>
public enum Figure : byte { Man, Woman }

/// <param name="Members">Their keys, in the order in which they joined. Without any, the clan is gone.</param>
public sealed record SavedClan(uint Id, string Name, string[] Members);

/// <param name="Planted">When, in seconds since 1970.</param>
/// <param name="Owner">The key of whoever planted it.</param>
public sealed record SavedCrop(int X, int Z, string Item, long Planted, string Owner);

/// <param name="Tree">Null if nothing new grows there any more.</param>
/// <param name="Planted">When, in seconds since 1970.</param>
public sealed record SavedTree(PropId Id, NewTree? Tree, long Planted);

/// <param name="Stones">How many are left in a vein, or null if this was dug out.</param>
/// <param name="At">When that was, in seconds since 1970.</param>
public sealed record SavedRock(uint Cellar, RockCell Cell, double? Stones, long At);

/// <summary>Someone who may not join.</summary>
/// <param name="Identity">The key of their computer, or "".</param>
/// <param name="Address">Where they came from, or "".</param>
/// <param name="At">When it began, in seconds since 1970.</param>
/// <param name="Until">When it ends, or 0 for never.</param>
public sealed record SavedBan(string Name, string Identity, string Address, string Reason, string By, long At, long Until);

/// <summary>Something that an admin did.</summary>
public sealed record SavedDeed(long At, string By, string What);

/// <summary>A report that no admin has settled yet.</summary>
/// <param name="By">Who sent it, or "" for the server itself.</param>
/// <param name="Happened">What went on around then, a line each.</param>
public sealed record SavedReport(uint Id, long At, string By, string About, ReportKind Kind, string Note, Vector3 Place, string Happened);

/// <summary>What someone lost when they died or were robbed.</summary>
/// <param name="Bag">The object in which it lies, as long as it does, or 0.</param>
/// <param name="Given">Whether an admin gave it back.</param>
public sealed record SavedLoss(uint Id, long At, string Name, string How, Vector3 Place, SavedStack[] Items, uint[] Bags, bool Given);

/// <summary>Everything that changed since the last save. Written all together or not at all.</summary>
public sealed class WorldChanges
{
    /// <summary>The map this world was built on. Saved ground only makes sense on the same one.</summary>
    public ulong LandId { get; set; }
    /// <summary>Whether natural caves were given their places. That happens once in each world.</summary>
    public bool CavesPlaced { get; set; }
    /// <summary>What decides which foods go well together in this world, or 0 if that was not saved this time. Never tell any player.</summary>
    public ulong Kitchen { get; set; }
    public List<(int X, int Z, byte[] Data)> Tiles { get; } = [];
    public List<Cellar> Cellars { get; } = [];
    /// <summary>The key of whoever dug a cellar. Empty if it is nobody's any more.</summary>
    public List<(uint Cellar, string Owner)> CellarOwners { get; } = [];
    /// <summary>Those that the ground lifted, and how high it is around them now.</summary>
    public List<(uint Cellar, float Height)> LiftedCellars { get; } = [];
    /// <summary>For how many seconds none of the people of a cellar have been near it. Only while the server runs.</summary>
    public List<(uint Cellar, long Seconds)> IdleCellars { get; } = [];
    /// <summary>Blocks of rock that were dug out, and veins from which something was taken.</summary>
    public List<SavedRock> Rock { get; } = [];
    public List<PlayerRecord> Players { get; } = [];
    /// <summary>Pairs of players, by key, who know each other's names.</summary>
    public List<(string A, string B)> Meetings { get; } = [];
    /// <summary>Loose objects that are new or have changed.</summary>
    public List<SavedObject> Objects { get; } = [];
    /// <summary>Loose objects that no longer exist.</summary>
    public List<uint> GoneObjects { get; } = [];
    /// <summary>What has been taken from each changed tile.</summary>
    public List<(int X, int Z, GoneProps Gone)> GoneProps { get; } = [];
    /// <summary>Plants and finds that were picked and when each is back, in seconds since 1970, or 0 for ones that are back.</summary>
    public List<(PropId Id, long Ready)> Plants { get; } = [];
    /// <summary>Trees and seedlings that grew since the world was made, where that changed.</summary>
    public List<SavedTree> Trees { get; } = [];
    /// <summary>Crops that are new, and places where nothing is planted any more.</summary>
    public List<SavedCrop> Crops { get; } = [];
    public List<(int X, int Z)> GoneCrops { get; } = [];
    /// <summary>Buildings and pieces that are new or have changed, and ones that no longer exist.</summary>
    public List<SavedBuilding> Buildings { get; } = [];
    public List<SavedPiece> Pieces { get; } = [];
    public List<uint> GoneBuildings { get; } = [];
    public List<uint> GonePieces { get; } = [];
    /// <summary>Who may build at whose place, by key, or no longer may.</summary>
    public List<(string Owner, string Friend, bool Allowed)> Allowances { get; } = [];
    /// <summary>Clans that are new, have changed or are gone.</summary>
    public List<SavedClan> Clans { get; } = [];
    /// <summary>All bans there are, or null if they did not change.</summary>
    public List<SavedBan>? Bans { get; set; }
    /// <summary>What admins did since the last save. When loaded, the last hundred, oldest first.</summary>
    public List<SavedDeed> Deeds { get; } = [];
    /// <summary>All reports there are, oldest first, or null if they did not change.</summary>
    public List<SavedReport>? Reports { get; set; }
    /// <summary>What people lost that is new or has changed. When loaded, all of it, oldest first.</summary>
    public List<SavedLoss> Losses { get; } = [];
    /// <summary>Losses before this one are forgotten.</summary>
    public uint LossesFrom { get; set; }
    /// <summary>When players, by key, were last there or raided, in seconds since 1970, if that was recent. Null if it was not saved this time.</summary>
    public Dictionary<string, long>? Watched { get; set; }
    /// <summary>All islands there are, or null if that was not saved this time.</summary>
    public List<SavedIsland>? Islands { get; set; }
    public ushort NextIsland { get; set; } = 1;
    /// <summary>All ships there are, or null if that was not saved this time. Always saved together with their pieces, and with the islands they may be tied to.</summary>
    public List<SavedShip>? Ships { get; set; }
    /// <summary>Whether nothing but the way of the islands and the time players were last there changed.</summary>
    public bool Empty => Tiles.Count == 0 && Cellars.Count == 0 && Players.Count == 0 && Meetings.Count == 0
        && Objects.Count == 0 && GoneObjects.Count == 0 && GoneProps.Count == 0 && Plants.Count == 0
        && Buildings.Count == 0 && Pieces.Count == 0 && GoneBuildings.Count == 0 && GonePieces.Count == 0 && Allowances.Count == 0 && Clans.Count == 0
        && Crops.Count == 0 && GoneCrops.Count == 0 && Trees.Count == 0
        && CellarOwners.Count == 0 && LiftedCellars.Count == 0 && IdleCellars.Count == 0 && Rock.Count == 0 && !CavesPlaced && Kitchen == 0 && Bans == null && Deeds.Count == 0 && Reports == null && Losses.Count == 0 && Islands == null && Ships == null;
}

public interface IWorldStore : IDisposable
{
    WorldChanges Load();

    /// <summary>Queues a save and returns at once. Saves are applied in the order they were queued.</summary>
    void Save(WorldChanges changes);

    /// <summary>Waits until everything queued so far is on disk.</summary>
    void Flush();
}
