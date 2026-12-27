using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Those who wait because the world is full.</summary>
public sealed partial class GameServer
{
    private const uint BackSoonTicks = 5 * 60 * SimConfig.TickRate, KeepPlaceTicks = 2 * 60 * SimConfig.TickRate;

    /// <param name="First">Whether they were only gone for a moment, and come before the others.</param>
    /// <param name="Number">Lower ones came earlier.</param>
    private sealed record Queued(int Peer, string Name, string Key, Figure Figure, string Identity, bool First, ulong Number)
    {
        /// <summary>What they were last told.</summary>
        public (int Place, int Of) Told;

        public bool ComesBefore(Queued other) => First != other.First ? First : Number < other.Number;
    }

    private readonly List<Queued> _queue = [];
    /// <summary>When people left whom nobody sent away, by key.</summary>
    private readonly Dictionary<string, uint> _backSoon = [];
    /// <summary>Those whose connection was lost while they waited, by key. They hold nobody up, but get their place back if they return soon.</summary>
    private readonly Dictionary<string, (Queued Who, uint At)> _lostPlaces = [];
    private ulong _lastNumber;

    /// <summary>How many wait to come in.</summary>
    public int QueueLength => _queue.Count;

    private bool Full => _options.MostPlayers > 0 && _byPeer.Count >= _options.MostPlayers;

    /// <summary>Lets someone in who proved who they are, or has them wait.</summary>
    private void Enter(int peer, string name, Figure figure, string identity)
    {
        string key = PlayerRecord.KeyOf(name);
        _waiting.Remove(peer);
        // Whoever joins again takes their old place, here and in the world.
        int before = _queue.FindIndex(q => q.Key == key);
        bool admin = identity != "" && (_everyoneIsAdmin || _admins.GetValueOrDefault(key) == identity);
        if (admin || _byPeer.Values.Any(p => p.Key == key) || !Full && _queue.Count == 0)
        {
            if (before >= 0)
                SendAway(before);
            _lostPlaces.Remove(key);
            Admit(peer, name, figure, identity);
            return;
        }
        // The book only knows who has played, so a name that waits for the first time is guarded here.
        if (before >= 0 && _queue[before].Identity is { Length: > 0 } theirs && theirs != identity)
        {
            Refuse(peer, "Someone else with that name is waiting already. Choose another one.");
            return;
        }
        var had = before >= 0 ? _queue[before]
            : _lostPlaces.TryGetValue(key, out var lost) && lost.Who.Identity == identity && CurrentTick - lost.At < KeepPlaceTicks ? lost.Who : null;
        bool first = _backSoon.TryGetValue(key, out uint left) && CurrentTick - left < BackSoonTicks;
        if (had == null && !first && _queue.Count >= _options.MostWaiting)
        {
            Refuse(peer, "The world is full, and so is the line for it. Try again later.");
            return;
        }
        if (before >= 0)
            SendAway(before);
        var queued = new Queued(peer, name, key, figure, identity, first || had is { First: true }, had?.Number ?? ++_lastNumber);
        _queue.Insert(_queue.TakeWhile(q => q.ComesBefore(queued)).Count(), queued);
        MoveUp();
    }

    /// <summary>Call when a connection is gone.</summary>
    private void LeaveQueue(int peer)
    {
        int place = _queue.FindIndex(q => q.Peer == peer);
        if (place < 0)
            return;
        _lostPlaces[_queue[place].Key] = (_queue[place], CurrentTick);
        _queue.RemoveAt(place);
    }

    private void SendAway(int place)
    {
        int peer = _queue[place].Peer;
        _queue.RemoveAt(place);
        _net.Disconnect(peer, "You joined from somewhere else.");
    }

    /// <summary>Lets in the next ones as places become free. Call once per tick.</summary>
    private void MoveUp()
    {
        // They may have been banned meanwhile, or someone else took the name.
        while (_queue.Count > 0 && !Full)
        {
            var next = _queue[0];
            _queue.RemoveAt(0);
            if (NameIsFree(next.Peer, next.Name, next.Identity))
                Admit(next.Peer, next.Name, next.Figure, next.Identity);
        }
        for (int i = 0; i < _queue.Count; i++)
        {
            if (_queue[i].Told == (i + 1, _queue.Count))
                continue;
            _queue[i].Told = (i + 1, _queue.Count);
            _writer.Begin(MessageType.InQueue).VarUInt((uint)i + 1);
            _writer.VarUInt((uint)_queue.Count);
            Send(_queue[i].Peer, Delivery.Reliable);
        }
        if (CurrentTick % BackSoonTicks != 0)
            return;
        foreach (string key in _lostPlaces.Where(l => CurrentTick - l.Value.At >= KeepPlaceTicks).Select(l => l.Key).ToList())
            _lostPlaces.Remove(key);
        foreach (string key in _backSoon.Where(b => CurrentTick - b.Value >= BackSoonTicks).Select(b => b.Key).ToList())
            _backSoon.Remove(key);
    }
}
