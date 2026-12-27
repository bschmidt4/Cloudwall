using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Clans, whose members share everything they build. They can still hurt each other.</summary>
public sealed partial class GameServer
{
    /// <summary>How close someone must be to be invited. From afar that would tell whether they are playing.</summary>
    private const float InviteReach = 10f;
    private const uint InviteTicks = 60 * SimConfig.TickRate;

    /// <summary>Whether someone may use, change and mend what somebody owns, and sleep there.</summary>
    private bool Allowed(string key, string owner) => owner == key || _book.Allows(owner, key) || _book.SameClan(owner, key);

    private bool OnClan(ServerPlayer p, ref PacketReader r)
    {
        var wish = (ClanWish)r.Byte();
        string name = wish is ClanWish.Found or ClanWish.Invite or ClanWish.Accept or ClanWish.Expel ? r.String(SimConfig.MaxNameLength * 4).Trim() : "";
        if (!r.Complete || wish > ClanWish.Expel)
            return false;
        if (_options.Data.Clans is not { } rules)
            return true;
        // These are answered every time, so nobody may ask without end.
        if (wish is ClanWish.Found or ClanWish.Accept)
        {
            if (CurrentTick < p.NextClanTick)
                return true;
            p.NextClanTick = CurrentTick + SimConfig.TickRate / 4;
        }
        var clan = _book.ClanOf(p.Key);
        switch (wish)
        {
            case ClanWish.Found when clan == null:
                if (!PlayerName.IsValid(name))
                    Refuse(p, ClanProblem.BadName);
                else if (Clock() < p.ClanReady)
                    RefuseTooSoon(p);
                else if (_book.Found(name, p.Key) is not { } made)
                    Refuse(p, ClanProblem.NameTaken);
                else
                {
                    p.LeftAMark = true;
                    TellClan(made);
                }
                break;
            case ClanWish.Invite when clan != null && clan.Leader == p.Key:
                Invite(p, clan, PlayerRecord.KeyOf(name), rules);
                break;
            case ClanWish.Accept when clan == null:
                Join(p, name, rules);
                break;
            case ClanWish.Decline:
                p.InvitedTo = 0;
                break;
            case ClanWish.Leave when clan != null:
                p.ClanReady = Clock() + (long)(rules.RejoinMinutes * 60f);
                p.LeftAMark = true;
                PutOut(clan, p.Key);
                break;
            case ClanWish.Expel when clan != null && clan.Leader == p.Key && PlayerRecord.KeyOf(name) is var key && key != p.Key && clan.Members.Contains(key):
                PutOut(clan, key);
                break;
        }
        return true;
    }

    private void Invite(ServerPlayer p, PlayerBook.Clan clan, string key, ClanRules rules)
    {
        if (CurrentTick < p.NextGreetTick)
            return;
        p.NextGreetTick = CurrentTick + SimConfig.TickRate / 2;
        if (clan.Members.Count >= rules.Most)
            Refuse(p, ClanProblem.Full);
        else if (!_book.HaveMet(p.Key, key) || _players.Values.FirstOrDefault(o => o.Key == key) is not { } other || Vector3.Distance(p.World, other.World) > InviteReach)
            Refuse(p, ClanProblem.TooFar);
        else if (_book.ClanOf(key) != null)
            Refuse(p, ClanProblem.HasClan);
        else
        {
            (other.InvitedTo, other.InvitedTick) = (clan.Id, CurrentTick);
            _writer.Begin(MessageType.Invited).String(clan.Name);
            _writer.String(p.Name);
            Send(other.Peer, Delivery.Reliable);
            Refuse(p, ClanProblem.None);
        }
    }

    /// <param name="name">The clan they mean. Another may have asked them just now.</param>
    private void Join(ServerPlayer p, string name, ClanRules rules)
    {
        if (p.InvitedTo == 0 || CurrentTick - p.InvitedTick > InviteTicks || _book.FindClan(p.InvitedTo) is not { } clan || clan.Name != name)
        {
            Refuse(p, ClanProblem.TooLate);
            return;
        }
        // In both cases the invitation still holds, in case someone leaves or the time is over soon.
        if (clan.Members.Count >= rules.Most)
        {
            Refuse(p, ClanProblem.Full);
            return;
        }
        if (Clock() < p.ClanReady)
        {
            RefuseTooSoon(p);
            return;
        }
        p.InvitedTo = 0;
        // Members know each other from now on.
        foreach (string key in clan.Members)
        {
            bool met = _book.HaveMet(key, p.Key);
            _book.Meet(key, p.Key);
            if (!met && SleeperOf(key) is { } body && p.Visible.ContainsKey(body.Id))
                SendName(p, body);
            if (_players.Values.FirstOrDefault(o => o.Key == key) is not { } other)
                continue;
            other.PeopleToSend = true;
            if (met)
                continue;
            SendName(p, other);
            SendName(other, p);
        }
        _book.Join(clan, p.Key);
        p.LeftAMark = p.PeopleToSend = true;
        TellClan(clan);
    }

    /// <summary>Someone is no longer in a clan. What they built stays theirs, and what the others built stays with them.</summary>
    private void PutOut(PlayerBook.Clan clan, string key)
    {
        PartFrom([.. clan.Members]);
        _book.Leave(clan, key);
        foreach (string other in clan.Members)
        {
            if (!Allowed(key, other))
                TakeBedFrom(key, other);
            if (!Allowed(other, key))
                TakeBedFrom(other, key);
        }
        if (_players.Values.FirstOrDefault(o => o.Key == key) is { } gone)
            gone.ClanToSend = true;
        TellClan(clan);
    }

    /// <summary>Something about a clan changed, or one of them came or went.</summary>
    private void TellClan(PlayerBook.Clan? clan)
    {
        if (clan != null)
            foreach (var p in _players.Values)
                p.ClanToSend |= clan.Members.Contains(p.Key);
    }

    private void SendClan(ServerPlayer p)
    {
        p.ClanToSend = false;
        var clan = _book.ClanOf(p.Key);
        _writer.Begin(MessageType.ClanIs).String(clan?.Name ?? "");
        _writer.VarUInt((uint)Math.Clamp(p.ClanReady - Clock(), 0, int.MaxValue));
        _writer.VarUInt((uint)Math.Max(0, clan?.Members.IndexOf(p.Key) ?? 0));
        _writer.VarUInt((uint)(clan?.Members.Count ?? 0));
        foreach (string key in clan?.Members ?? [])
        {
            var here = _players.Values.FirstOrDefault(o => o.Key == key);
            _writer.String(here?.Name ?? _book.Find(key)?.Name ?? key);
            _writer.Bool(here != null);
        }
        Send(p.Peer, Delivery.Reliable);
        foreach (ushort id in p.Ships)
            if (_ships.TryGetValue(id, out var ship))
            {
                _writer.Begin(MessageType.ShipIsMine).UInt16(id);
                _writer.Bool(Allowed(p, ship.Owner));
                Send(p.Peer, Delivery.Reliable);
            }
    }

    /// <summary>Also tells them how long they still have to wait.</summary>
    private void RefuseTooSoon(ServerPlayer p)
    {
        SendClan(p);
        Refuse(p, ClanProblem.TooSoon);
    }

    private void Refuse(ServerPlayer p, ClanProblem problem)
    {
        _writer.Begin(MessageType.ClanRefused).Byte((byte)problem);
        Send(p.Peer, Delivery.Reliable);
    }
}
