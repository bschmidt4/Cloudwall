using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>A ship that people built, or that a check needs.</summary>
public sealed class Ship(ShipFrame frame, Building home, string owner)
{
    public ShipFrame Frame { get; } = frame;
    public ushort Id => Frame.Id;
    public Building Home { get; } = home;
    public string Owner { get; } = owner;
    public ShipLimits Limits { get; set; } = new();
    /// <summary>What it is meant to do from a tick on. Without this it goes on as it is.</summary>
    public Func<uint, ShipWish>? Steered { get; set; }

    internal ShipWish Wish;
    /// <summary>What it decided lately, and when.</summary>
    internal readonly List<(ShipLeg Leg, uint At)> Told = [];
}

/// <summary>Ships: where they go, and who hears of it.</summary>
public sealed partial class GameServer
{
    /// <summary>Someone hears of ships this near, and no longer of those further away than the other. Not of all, or that would give away where people are.</summary>
    private const float ShipSeen = 800f, ShipLost = 900f;
    /// <summary>Each stretch is sent this many ticks after it was decided, as any packet may get lost, and the last one for sure after a second.</summary>
    private static readonly uint[] TellAgain = [0, 2, 4];
    private const uint TellSurely = SimConfig.TickRate;
    /// <summary>Whoever just hears of a ship also learns what it did in this time, because other people are shown a little in the past.</summary>
    private const uint ShipPast = 2 * SimConfig.TickRate;

    private readonly SortedDictionary<ushort, Ship> _ships = [];
    private ushort _nextShip = ShipFrame.FirstId;
    public IReadOnlyDictionary<ushort, Ship> Ships => _ships;

    /// <summary>Puts a ship into the world, whatever anyone could build.</summary>
    public Ship Launch(IEnumerable<(PieceKind Kind, Place At)> pieces, Vector3 at, float yaw, string owner)
    {
        while (_ships.ContainsKey(_nextShip) || _nextShip < ShipFrame.FirstId)
            _nextShip++;
        var hull = new BuildingMap(_options.Data.Building);
        var home = hull.Open(_nextBuilding++, ShipFrame.Corner, 0f);
        foreach (var (kind, place) in pieces)
            hull.Add(home, new Piece(_nextPiece++, kind, place));
        var ship = new Ship(new ShipFrame(_nextShip++) { Hull = hull }, home, owner);
        ship.Frame.Add(new ShipLeg(CurrentTick, 0, at, yaw, default, 0f, default, 0f, 0));
        _ships[ship.Id] = ship;
        Frames.SetShip(ship.Frame);
        return ship;
    }

    private void UpdateShips()
    {
        if (_ships.Count == 0)
            return;
        uint head = CurrentTick + ShipHelm.Lead;
        foreach (var ship in _ships.Values)
        {
            ship.Told.RemoveAll(t => CurrentTick - t.At > TellSurely);
            var wish = ship.Steered?.Invoke(head) ?? ship.Wish;
            bool changed = wish != ship.Wish;
            ship.Wish = wish;
            if (ship.Steered == null || ShipHelm.Next(ship.Frame.Last, head, wish, changed, ship.Limits, Frames) is not { } leg)
                continue;
            ship.Frame.Add(leg);
            ship.Told.Add((leg, CurrentTick));
        }
        foreach (var p in _players.Values)
            TellShips(p);
    }

    private void TellShips(ServerPlayer p)
    {
        Tell(Delivery.Unreliable, static (ship, told, now) => Array.IndexOf(TellAgain, now - told.At) >= 0);
        Tell(Delivery.Reliable, static (ship, told, now) => now - told.At == TellSurely && told.Leg == ship.Frame.Last);

        void Tell(Delivery how, Func<Ship, (ShipLeg Leg, uint At), uint, bool> due)
        {
            const int each = sizeof(ushort) + ShipLeg.Bytes;
            bool any = false;
            foreach (ushort id in p.Ships)
                foreach (var told in _ships.TryGetValue(id, out var ship) ? ship.Told : [])
                {
                    if (!due(ship!, told, CurrentTick))
                        continue;
                    if (any && _writer.Length + each > SimConfig.MaxDatagram)
                    {
                        Send(p.Peer, how);
                        any = false;
                    }
                    if (!any)
                        _writer.Begin(MessageType.ShipLegs);
                    any = true;
                    _writer.UInt16(id);
                    told.Leg.Write(_writer);
                }
            if (any)
                Send(p.Peer, how);
        }
    }

    /// <summary>Tells someone of ships that came near, and that others are far away. Always before they could step on one.</summary>
    private void ShowShips(ServerPlayer p)
    {
        foreach (ushort id in p.Ships.Where(id => !_ships.ContainsKey(id)).ToList())
            Forget(id);
        foreach (var ship in _ships.Values)
        {
            float far = Vector3.Distance(p.World, ship.Frame.PlacedAt(CurrentTick, Frames).Middle);
            if (far > ShipLost && p.Ships.Contains(ship.Id))
                Forget(ship.Id);
            else if (far <= ShipSeen && p.Ships.Add(ship.Id))
            {
                WriteShip(ship, p);
                Send(p.Peer, Delivery.Reliable);
            }
        }

        void Forget(ushort id)
        {
            p.Ships.Remove(id);
            _writer.Begin(MessageType.ShipLeave).UInt16(id);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    private void WriteShip(Ship ship, ServerPlayer p)
    {
        _writer.Begin(MessageType.ShipEnter).UInt16(ship.Id);
        _writer.VarUInt(ship.Home.Id);
        _writer.Bool(ship.Owner == p.Key);
        uint since = CurrentTick > ShipPast ? CurrentTick - ShipPast : 0;
        var legs = ship.Frame.Legs;
        int first = legs.Count - 1;
        while (first > 0 && legs[first].Start > since)
            first--;
        _writer.Byte((byte)(legs.Count - first));
        for (int i = first; i < legs.Count; i++)
            legs[i].Write(_writer);
        _writer.VarUInt((uint)ship.Home.Pieces.Count);
        foreach (var piece in ship.Home.Pieces)
            piece.Write(_writer);
    }

    /// <summary>The highest deck of a ship over or under this spot of the map, if there is one.</summary>
    private (ushort Ship, Vector3 At)? DeckAt(float x, float z)
    {
        foreach (var ship in _ships.Values)
        {
            var at = ship.Frame.PlacedAt(CurrentTick, Frames);
            var (least, most) = ship.Frame.Box;
            Vector3 top = new(x, at.Middle.Y + most.Y + 0.5f, z), local = at.ToLocal(top);
            if (local.X > least.X && local.X < most.X && local.Z > least.Z && local.Z < most.Z
                && _collision.Reaches(ship.Id, top, new Vector3(0f, least.Y - most.Y - 1f, 0f)) is { } down)
                return (ship.Id, top - new Vector3(0f, down, 0f));
        }
        return null;
    }
}
