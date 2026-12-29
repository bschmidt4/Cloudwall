using System.Net;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// What admins can do. Whoever watches someone is taken out of the world meanwhile, as if they had left, so that nothing in it
/// can notice them. They are still in <see cref="_byPeer"/>, which is why news of the world goes to everyone in there.
/// </summary>
public sealed partial class GameServer
{
    private const int MostAway = 500, MostDeeds = 100, MostSaid = 400;

    /// <summary>The key of each admin, by their name.</summary>
    private readonly Dictionary<string, string> _admins = [];
    /// <summary>Those who watch someone unseen.</summary>
    private readonly List<ServerPlayer> _watchers = [];
    private readonly List<SavedBan> _bans = [];
    private readonly List<SavedDeed> _deeds = [], _newDeeds = [];
    private bool _bansChanged, _everyoneIsAdmin;

    /// <summary>Raised with whatever an admin did.</summary>
    public event Action<string, string>? AdminDid;

    /// <summary>Those listed as admins who can't be yet, because their name belongs to nobody so far.</summary>
    public IReadOnlyList<string> UnknownAdmins { get; private set; } = [];

    /// <summary>
    /// Only names that belonged to someone when the server started. Otherwise whoever took the name of an admin first would become one.
    /// </summary>
    private void LoadAdmins(WorldChanges? saved)
    {
        _bans.AddRange(saved?.Bans ?? []);
        _deeds.AddRange(saved?.Deeds ?? []);
        // For someone who tries things out alone
        _everyoneIsAdmin = _options.Admins.Contains("everyone");
        var unknown = new List<string>();
        foreach (string name in _options.Admins.Select(a => a.Trim()).Where(a => a is not ("" or "everyone")))
            if (_book.Find(PlayerRecord.KeyOf(name)) is { Identity.Length: > 0 } record)
                _admins[PlayerRecord.KeyOf(name)] = record.Identity;
            else
                unknown.Add(name);
        UnknownAdmins = unknown;
    }

    private bool IsAdmin(ServerPlayer p) => p.Identity != "" && (_everyoneIsAdmin || _admins.GetValueOrDefault(p.Key) == p.Identity);

    /// <summary>Someone who plays or watches.</summary>
    private bool TryViewer(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ServerPlayer? viewer) =>
        _players.TryGetValue(id, out viewer) || (viewer = _watchers.Find(w => w.Id == id)) != null;

    private bool OnAdmin(ServerPlayer p, ref PacketReader r)
    {
        var wish = (AdminWish)r.Byte();
        string name = r.String(SimConfig.MaxNameLength * 4), text = r.String(AdminSight.MaxNews * 4);
        // Or which report or loss it is about
        uint hours = r.VarUInt();
        if (!r.Complete || !Enum.IsDefined(wish))
            return false;
        // Not even that there is such a thing. Whoever sends this without being one has changed their game.
        if (!IsAdmin(p))
            return false;
        text = Clean(text, wish == AdminWish.Announce ? AdminSight.MaxNews : AdminSight.MaxReason);
        string key = PlayerRecord.KeyOf(name.Trim());
        var them = _byPeer.Values.FirstOrDefault(o => o.Key == key);
        if (wish == AdminWish.Look)
            p.AdminPage = text;
        string? problem = wish switch
        {
            AdminWish.Look => null,
            AdminWish.GoTo => GoTo(p, them),
            AdminWish.GoBack => GoBack(p),
            AdminWish.Watch => Watch(p, them),
            AdminWish.StopWatching => StopWatching(p),
            AdminWish.Kick => Kick(p, them, text),
            AdminWish.Ban => Ban(p, key, them, text, hours),
            AdminWish.Unban => Unban(p, key),
            AdminWish.FreeName => FreeName(p, key, them),
            AdminWish.Settle => Settle(p, hours),
            AdminWish.GiveBack => GiveBack(p, hours),
            _ => Announce(p, text),
        };
        if (problem != null)
        {
            Tell(p, problem);
        }
        SendSight(p);
        return true;
    }

    /// <summary>One line without anything that could disturb a log or a window.</summary>
    private static string Clean(string text, int most)
    {
        text = string.Concat(text.Where(c => !char.IsControl(c) && !char.IsSurrogate(c))).Trim();
        return text.Length > most ? text[..most] : text;
    }

    private void Note(ServerPlayer by, string what)
    {
        if (what.Length > MostSaid)
            what = what[..MostSaid] + "...";
        var deed = new SavedDeed(Clock(), by.Name, what);
        _deeds.Add(deed);
        if (_deeds.Count > MostDeeds)
            _deeds.RemoveAt(0);
        _newDeeds.Add(deed);
        AdminDid?.Invoke(by.Name, what);
    }

    private void SaveAdmins(WorldChanges changes)
    {
        if (_bansChanged)
            changes.Bans = [.. _bans];
        changes.Deeds.AddRange(_newDeeds);
        _bansChanged = false;
        _newDeeds.Clear();
    }

    private void SendSight(ServerPlayer p)
    {
        ForgetOldBans();
        long now = Clock();
        var here = _byPeer.Values.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => new SeenPlayer(o.Name, o.World, (ushort)Math.Clamp(_net.RoundTripMs(o.Peer), 0, ushort.MaxValue),
            (ushort)Math.Min((CurrentTick - o.JoinedTick) / (60 * SimConfig.TickRate), ushort.MaxValue), IsAdmin(o), o.Watches != null)).ToList();
        var playing = _byPeer.Values.Select(o => o.Key).ToHashSet();
        // Those who were here last come first, in case there are too many.
        var away = _book.All.Where(b => !playing.Contains(b.Key)).OrderByDescending(b => b.Value.Sleep.Since).Take(MostAway).Select(b => b.Value.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        _writer.Begin(MessageType.AdminSight);
        new AdminSight(here, away, [.. _bans.Select(b => new SeenBan(b.Name, b.By, b.Reason, HoursLeft(b)))],
            [.. Enumerable.Reverse(_deeds).Select(d => new SeenDeed((uint)Math.Clamp(now - d.At, 0, uint.MaxValue), d.By, d.What))],
            (uint)_queue.Count, (uint)_reports.Count, p.AdminPage == AdminSight.ReportsPage ? SeenReports(now) : [], p.AdminPage == AdminSight.LossesPage ? SeenLosses(now) : []).Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Going to people and watching them ------------------------------------------------------

    private string? GoTo(ServerPlayer p, ServerPlayer? them)
    {
        if (them == null || them == p)
            return "They are not here.";
        if (them.Watches != null)
            return $"{them.Name} watches someone, and is nowhere now.";
        if (p.State.Down > 0)
            return "You can't while you lie on the ground.";
        // Or the admin would only fall.
        if (them.State is { Grounded: false, Swimming: false } || them.Steed != null)
            return $"{them.Name} is in the air. Watch them instead.";
        if (p.Watches != null)
            StopWatching(p);
        p.CameFrom ??= Leaves(p);
        TakeOut(p);
        PutIn(p);
        p.State = new MoveState { Frame = them.State.Frame, Position = them.State.Position, Facing = them.State.Facing };
        p.World = PlaceOf(p);
        Rest(p);
        Arrive(p);
        Note(p, $"went to {them.Name}");
        return null;
    }

    private string? GoBack(ServerPlayer p)
    {
        if (p.Watches != null)
            return StopWatching(p);
        if (p.CameFrom is not var (state, ground))
            return "You didn't go to anyone.";
        if (p.State.Down > 0)
            return "You can't while you lie on the ground.";
        p.CameFrom = null;
        TakeOut(p);
        PutIn(p);
        if (!TryReturn(p, state, ground))
            Spawn(p);
        Arrive(p);
        return null;
    }

    private string? Watch(ServerPlayer p, ServerPlayer? them)
    {
        if (them == null || them == p)
            return "They are not here.";
        if (them.Watches != null)
            return $"{them.Name} watches someone, and is nowhere now.";
        if (p.Watches == null)
        {
            if (p.State.Down > 0)
                return "You can't while you lie on the ground.";
            StopMaking(p);
            EndLine(p);
            p.WatchesFrom = Leaves(p);
            TakeOut(p);
            _watchers.Add(p);
        }
        p.Watches = them;
        Follow(p);
        ForgetPeople(p);
        SendWatching(p);
        Arrive(p);
        Note(p, $"watched {them.Name}");
        return null;
    }

    private string? StopWatching(ServerPlayer p)
    {
        if (p.Watches == null)
            return null;
        _watchers.Remove(p);
        p.Watches = null;
        PutIn(p);
        var (state, ground) = p.WatchesFrom;
        if (!TryReturn(p, state, ground))
            Spawn(p);
        ForgetPeople(p);
        SendWatching(p);
        Arrive(p);
        return null;
    }

    private void SendWatching(ServerPlayer p)
    {
        _writer.Begin(MessageType.Watching).VarUInt(p.Watches?.Id ?? 0);
        _writer.String(p.Watches?.Name ?? "");
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Where someone is, to put them back there. Their horse, cart or ship may be gone by then.</summary>
    private (MoveState, float) Leaves(ServerPlayer p)
    {
        var state = Landing(p);
        return (state, state.Frame == 0 && _terrain != null ? _terrain.Map.StandingHeightAt(state.Position.X, state.Position.Z) : float.NaN);
    }

    /// <summary>Takes someone out of the world with all they carry. Whatever they held on to stays there.</summary>
    private void TakeOut(ServerPlayer p)
    {
        FallSilent(p);
        BringDown(p);
        LetGo(p);
        LetGoOfRope(p, p.Roped, p.Roped);
        // Leaving in the air is a flight like any other.
        if (p.Flew && p.BestGlider >= 0)
        {
            p.Pack.Use(p.BestGlider);
            PackChanged(p);
        }
        p.Flew = false;
        Remember(p);
        _players.Remove(p.Id);
        _grid.Remove(p.Id);
    }

    /// <summary>The opposite. Where they are then is set afterwards.</summary>
    private void PutIn(ServerPlayer p)
    {
        _players[p.Id] = p;
        p.Inputs.Clear();
        (p.Debt, p.TicksWithoutInput, p.SteppedAt) = (0f, 0, 0);
    }

    /// <summary>Tells someone about the place where they are now, before they could fall through a floor that they don't know of.</summary>
    private void Arrive(ServerPlayer p)
    {
        if (p.Watches == null)
            _grid.Set(p.Id, p.World);
        ShowIslands(p);
        ShowShips(p);
        if (_terrain == null)
            return;
        UpdateGround(p);
        UpdateProps(p);
        UpdateBuildings(p);
    }

    /// <summary>Whoever watches learns every name, but only until they stop.</summary>
    private void ForgetPeople(ServerPlayer p)
    {
        if (p.Visible.Count > 0)
        {
            _writer.Begin(MessageType.EntitiesLeave).VarUInt((uint)p.Visible.Count);
            foreach (uint id in p.Visible.Keys)
                _writer.VarUInt(id);
            Send(p.Peer, Delivery.Reliable);
        }
        p.Visible.Clear();
        UpdateInterest(p);
    }

    private static void Follow(ServerPlayer p)
    {
        var them = p.Watches!;
        p.World = them.World;
        p.State = new MoveState { Frame = them.State.Frame, Position = them.State.Position, Facing = them.State.Facing, Stamina = them.State.Stamina };
    }

    /// <summary>Shows those who watch what goes on around whom they watch. Call once per tick, after everyone moved.</summary>
    private void UpdateWatchers()
    {
        for (int i = _watchers.Count - 1; i >= 0; i--)
        {
            var p = _watchers[i];
            if (!_players.ContainsKey(p.Watches!.Id))
            {
                // Someone else may have joined as them, from a new connection.
                string name = p.Watches.Name;
                // What was taken away in this very moment they would never hear of again.
                _viewerPeer = p.Peer;
                Objects?.SendChanges(p.Objects, p.World, _writer, _sendToViewer);
                StopWatching(p);
                _writer.Begin(MessageType.Notice).String($"{name} is not here any more.");
                Send(p.Peer, Delivery.Reliable);
                continue;
            }
            Follow(p);
            uint at = CurrentTick + p.Id;
            if (at % ShowIslandsEvery == 0)
            {
                ShowIslands(p);
                ShowShips(p);
            }
            _viewerPeer = p.Peer;
            Objects?.SendChanges(p.Objects, p.World, _writer, _sendToViewer);
            if (at % InterestEveryTicks == 0)
            {
                UpdateInterest(p);
                if (_terrain != null)
                {
                    UpdateGround(p);
                    UpdateProps(p);
                }
            }
            if (at % ObjectInterestEveryTicks == 0)
            {
                Objects?.UpdateInterest(p.Objects, p.World, _writer, _sendToViewer);
                UpdateBuildings(p);
                ShowFires(p);
            }
            if (at % SimConfig.SnapshotEveryTicks == 0)
            {
                SendSnapshot(p);
                Objects?.SendMovers(p.Objects, p.World, _writer, _sendToViewer);
            }
        }
    }

    // --- Keeping order --------------------------------------------------------------------------

    private string? Kick(ServerPlayer p, ServerPlayer? them, string reason)
    {
        if (them == null)
            return "They are not here.";
        if (IsAdmin(them))
            return $"{them.Name} is an admin.";
        them.SentAway = true;
        _net.Disconnect(them.Peer, "An admin sent you away" + (reason == "" ? "." : $": {reason}"));
        Note(p, $"kicked {them.Name}" + (reason == "" ? "" : $": {reason}"));
        return null;
    }

    private string? Ban(ServerPlayer p, string key, ServerPlayer? them, string reason, uint hours)
    {
        var record = _book.Find(key);
        if (them == null && record == null)
            return "Nobody has played with that name.";
        string name = them?.Name ?? record!.Name, identity = them?.Identity ?? record!.Identity;
        if (_admins.ContainsKey(key) || identity != "" && _admins.ContainsValue(identity))
            return $"{name} is an admin.";
        hours = Math.Min(hours, AdminSight.MaxHours);
        string address = them == null ? "" : _net.AddressOf(them.Peer);
        // Friends in one house share an address, and nobody may lock out an admin or the computer that the server runs on.
        if (IPAddress.TryParse(address, out var from) && IPAddress.IsLoopback(from) || _byPeer.Values.Any(o => IsAdmin(o) && _net.AddressOf(o.Peer) == address))
            address = "";
        _bans.RemoveAll(b => PlayerRecord.KeyOf(b.Name) == key);
        var ban = new SavedBan(name, identity, address, reason, p.Name, Clock(), hours == 0 ? 0 : Clock() + hours * 3600L);
        _bans.Add(ban);
        _bansChanged = true;
        if (them != null)
        {
            them.SentAway = true;
            _net.Disconnect(them.Peer, Tell(ban));
        }
        Note(p, $"banned {name} {(hours == 0 ? "for good" : $"for {Lasts(hours)}")}" + (reason == "" ? "" : $": {reason}"));
        return null;
    }

    private string? Unban(ServerPlayer p, string key)
    {
        if (_bans.Find(b => PlayerRecord.KeyOf(b.Name) == key) is not { } ban)
            return "They are not banned.";
        _bans.Remove(ban);
        _bansChanged = true;
        Note(p, $"lifted the ban on {ban.Name}");
        return null;
    }

    private void ForgetOldBans() => _bansChanged |= _bans.RemoveAll(b => b.Until != 0 && b.Until <= Clock()) > 0;

    private uint HoursLeft(SavedBan ban) => ban.Until == 0 ? 0 : (uint)Math.Max(1, (ban.Until - Clock() + 3599) / 3600);

    private static string Lasts(uint hours) => hours == 1 ? "an hour" : hours < 48 ? $"{hours} hours" : $"{(hours + 23) / 24} days";

    private string Tell(SavedBan ban) => (ban.Until == 0 ? "You are banned from this server" : $"You are banned from this server for another {Lasts(HoursLeft(ban))}") + (ban.Reason == "" ? "." : $": {ban.Reason}");

    /// <summary>What someone who wants to come in hears if they may not, or null.</summary>
    private string? BanOn(int peer, string name, string identity)
    {
        ForgetOldBans();
        string key = PlayerRecord.KeyOf(name), address = _net.AddressOf(peer);
        if (identity != "" && _admins.GetValueOrDefault(key) == identity)
            return null;
        return _bans.Find(b => PlayerRecord.KeyOf(b.Name) == key || b.Identity != "" && b.Identity == identity || b.Address != "" && b.Address == address) is { } ban ? Tell(ban) : null;
    }

    /// <summary>Lets another computer have a name, along with all that belongs to it, such as when a friend has a new one.</summary>
    private string? FreeName(ServerPlayer p, string key, ServerPlayer? them)
    {
        if (_admins.ContainsKey(key))
            return "The name of an admin can't be freed.";
        if (them != null)
            return $"{them.Name} plays right now.";
        if (_book.Find(key) is not { } record)
            return "Nobody has played with that name.";
        if (record.Identity == "")
            return $"The name {record.Name} is free already.";
        if (SleeperOf(key) is { } body)
            body.Identity = "";
        _book.Update(key, record with { Identity = "" });
        Note(p, $"freed the name {record.Name}");
        return null;
    }

    private string? Announce(ServerPlayer p, string text)
    {
        if (text == "")
            return "There is nothing to announce.";
        _writer.Begin(MessageType.Announcement).String(text);
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
        Note(p, $"announced: {text}");
        return null;
    }
}
