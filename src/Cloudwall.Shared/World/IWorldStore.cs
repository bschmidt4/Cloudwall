using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>What is remembered about a player while they are away.</summary>
/// <param name="Start">Which start point they were given.</param>
/// <param name="Ground">Height of the ground where they stood, or NaN if they were not above any.</param>
/// <param name="Pack">Everything they carry. Counts as unchanged only while it is the same array.</param>
/// <param name="Known">Every kind of item they have ever held. Counts as unchanged only while it is the same array.</param>
public sealed record PlayerRecord(string Name, int Start, MoveState State, float Ground, SavedStack[] Pack, string[]? Known = null)
{
    /// <summary>Names that differ only in capital letters are the same player.</summary>
    public static string KeyOf(string name) => name.ToLowerInvariant();
}

/// <summary>Everything that changed since the last save. Written all together or not at all.</summary>
public sealed class WorldChanges
{
    /// <summary>The map this world was built on. Saved ground only makes sense on the same one.</summary>
    public ulong LandId { get; set; }
    public List<(int X, int Z, byte[] Data)> Tiles { get; } = [];
    public List<Cellar> Cellars { get; } = [];
    public List<PlayerRecord> Players { get; } = [];
    /// <summary>Pairs of players, by key, who know each other's names.</summary>
    public List<(string A, string B)> Meetings { get; } = [];
    /// <summary>Loose objects that are new or have changed.</summary>
    public List<SavedObject> Objects { get; } = [];
    /// <summary>Loose objects that no longer exist.</summary>
    public List<uint> GoneObjects { get; } = [];
    /// <summary>What has been taken from each changed tile.</summary>
    public List<(int X, int Z, GoneProps Gone)> GoneProps { get; } = [];
    public bool Empty => Tiles.Count == 0 && Cellars.Count == 0 && Players.Count == 0 && Meetings.Count == 0
        && Objects.Count == 0 && GoneObjects.Count == 0 && GoneProps.Count == 0;
}

public interface IWorldStore : IDisposable
{
    WorldChanges Load();

    /// <summary>Queues a save and returns at once. Saves are applied in the order they were queued.</summary>
    void Save(WorldChanges changes);

    /// <summary>Waits until everything queued so far is on disk.</summary>
    void Flush();
}
