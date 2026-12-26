using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Remembers every player who has ever joined, and who has met whom.</summary>
internal sealed class PlayerBook
{
    private readonly Dictionary<string, PlayerRecord> _records = [];
    private readonly HashSet<(string, string)> _meetings = [];
    private readonly HashSet<string> _dirty = [];
    private readonly List<(string, string)> _newMeetings = [];
    /// <summary>The owner, and who may build at their place.</summary>
    private readonly HashSet<(string Owner, string Friend)> _allowed = [];
    private readonly HashSet<(string Owner, string Friend)> _changedAllowances = [];

    public PlayerBook(WorldChanges? saved)
    {
        if (saved == null)
            return;
        foreach (var p in saved.Players)
            _records[PlayerRecord.KeyOf(p.Name)] = p;
        foreach (var pair in saved.Meetings)
            _meetings.Add(pair);
        foreach (var (owner, friend, allowed) in saved.Allowances)
            if (allowed)
                _allowed.Add((owner, friend));
    }

    public IEnumerable<KeyValuePair<string, PlayerRecord>> All => _records;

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

    /// <summary>The keys of everyone a player has met, in order.</summary>
    public List<string> MetBy(string key) =>
        [.. _meetings.Where(m => m.Item1 == key || m.Item2 == key).Select(m => m.Item1 == key ? m.Item2 : m.Item1).Order(StringComparer.Ordinal)];

    /// <summary>Whether an owner lets someone build at their place, and open doors and chests there.</summary>
    public bool Allows(string owner, string friend) => _allowed.Contains((owner, friend));

    public void Allow(string owner, string friend, bool allowed)
    {
        if (allowed ? _allowed.Add((owner, friend)) : _allowed.Remove((owner, friend)))
            _changedAllowances.Add((owner, friend));
    }

    /// <summary>Adds everything unsaved to the next save.</summary>
    public void Collect(WorldChanges changes)
    {
        foreach (string key in _dirty)
            changes.Players.Add(_records[key]);
        changes.Meetings.AddRange(_newMeetings);
        foreach (var (owner, friend) in _changedAllowances)
            changes.Allowances.Add((owner, friend, Allows(owner, friend)));
        _changedAllowances.Clear();
        _dirty.Clear();
        _newMeetings.Clear();
    }
}
