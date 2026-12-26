using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Remembers every player who has ever joined, and who has met whom.</summary>
internal sealed class PlayerBook
{
    private readonly Dictionary<string, PlayerRecord> _records = [];
    private readonly HashSet<(string, string)> _meetings = [];
    private readonly HashSet<string> _dirty = [];
    private readonly List<(string, string)> _newMeetings = [];

    public PlayerBook(WorldChanges? saved)
    {
        if (saved == null)
            return;
        foreach (var p in saved.Players)
            _records[PlayerRecord.KeyOf(p.Name)] = p;
        foreach (var pair in saved.Meetings)
            _meetings.Add(pair);
    }

    public PlayerRecord? Find(string key) => _records.GetValueOrDefault(key);

    public void Update(string key, PlayerRecord record)
    {
        if (_records.TryGetValue(key, out var old) && old == record)
            return;
        _records[key] = record;
        _dirty.Add(key);
    }

    private static (string, string) Pair(string a, string b) => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);

    public bool HaveMet(string a, string b) => _meetings.Contains(Pair(a, b));

    public void Meet(string a, string b)
    {
        if (_meetings.Add(Pair(a, b)))
            _newMeetings.Add(Pair(a, b));
    }

    /// <summary>Adds everything unsaved to the next save.</summary>
    public void Collect(WorldChanges changes)
    {
        foreach (string key in _dirty)
            changes.Players.Add(_records[key]);
        changes.Meetings.AddRange(_newMeetings);
        _dirty.Clear();
        _newMeetings.Clear();
    }
}
