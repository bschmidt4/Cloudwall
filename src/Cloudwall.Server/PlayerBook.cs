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

    /// <summary>People who share what they build.</summary>
    public sealed class Clan(uint id, string name, IEnumerable<string> members)
    {
        public readonly uint Id = id;
        public readonly string Name = name;
        /// <summary>Their keys, in the order in which they joined. The first one leads.</summary>
        public readonly List<string> Members = [.. members];
        public string Leader => Members[0];
    }

    private readonly Dictionary<uint, Clan> _clans = [];
    private readonly Dictionary<string, Clan> _clanOf = [];
    /// <summary>As keys, so that names which only differ in capital letters count as the same.</summary>
    private readonly HashSet<string> _clanNames = [];
    private readonly HashSet<uint> _changedClans = [];
    private uint _nextClan = 1;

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
        foreach (var c in saved.Clans)
        {
            var clan = _clans[c.Id] = new Clan(c.Id, c.Name, c.Members);
            _clanNames.Add(PlayerRecord.KeyOf(c.Name));
            _nextClan = Math.Max(_nextClan, c.Id + 1);
            foreach (string key in c.Members)
                _clanOf[key] = clan;
        }
    }

    // --- Clans ----------------------------------------------------------------------------------

    public Clan? ClanOf(string key) => _clanOf.GetValueOrDefault(key);
    public Clan? FindClan(uint id) => _clans.GetValueOrDefault(id);
    public bool SameClan(string a, string b) => _clanOf.TryGetValue(a, out var clan) && _clanOf.GetValueOrDefault(b) == clan;

    /// <summary>Makes a new clan, or returns null if another one has that name.</summary>
    public Clan? Found(string name, string leader)
    {
        if (!_clanNames.Add(PlayerRecord.KeyOf(name)))
            return null;
        var clan = _clans[_nextClan] = new Clan(_nextClan, name, []);
        _nextClan++;
        Join(clan, leader);
        return clan;
    }

    public void Join(Clan clan, string key)
    {
        clan.Members.Add(key);
        _clanOf[key] = clan;
        _changedClans.Add(clan.Id);
    }

    /// <summary>A clan that nobody is in any more is gone.</summary>
    public void Leave(Clan clan, string key)
    {
        clan.Members.Remove(key);
        _clanOf.Remove(key);
        _changedClans.Add(clan.Id);
        if (clan.Members.Count > 0)
            return;
        _clans.Remove(clan.Id);
        _clanNames.Remove(PlayerRecord.KeyOf(clan.Name));
    }

    // --- Meeting --------------------------------------------------------------------------------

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
        foreach (uint id in _changedClans)
            changes.Clans.Add(_clans.TryGetValue(id, out var clan) ? new SavedClan(id, clan.Name, [.. clan.Members]) : new SavedClan(id, "", []));
        _changedClans.Clear();
        _changedAllowances.Clear();
        _dirty.Clear();
        _newMeetings.Clear();
    }
}
