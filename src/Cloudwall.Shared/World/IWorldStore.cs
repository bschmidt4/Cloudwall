namespace Cloudwall.Shared.World;

/// <summary>Everything that changed since the last save. Written all together or not at all.</summary>
public sealed class WorldChanges
{
    public List<(int X, int Z, byte[] Data)> Tiles { get; } = [];
    public List<Cellar> Cellars { get; } = [];
    public bool Empty => Tiles.Count == 0 && Cellars.Count == 0;
}

public interface IWorldStore : IDisposable
{
    WorldChanges Load();

    /// <summary>Queues a save and returns at once. Saves are applied in the order they were queued.</summary>
    void Save(WorldChanges changes);

    /// <summary>Waits until everything queued so far is on disk.</summary>
    void Flush();
}
