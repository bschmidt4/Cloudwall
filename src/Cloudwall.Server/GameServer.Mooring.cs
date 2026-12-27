using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Mooring posts, which make a ship a part of the base that they stand in.</summary>
public sealed partial class GameServer
{
    /// <summary>How far from a post the hull of a ship can be.</summary>
    private const float MoorReach = 8f;
    /// <summary>A ship that is tied up without a post comes loose after nobody was aboard for this many seconds, or they would fill the world.</summary>
    private const double ForsakenTied = 24 * 3600;
    private const uint LooksForPostEvery = 30;

    /// <summary>Whether a ship is tied up at a post that belongs to its owner or their clan.</summary>
    private bool AtPost(Ship ship)
    {
        if (ship.Tied != 0 || Builds == null)
            return false;
        var on = Under(ship);
        var (least, most) = ship.Frame.Box;
        var hull = new SolidBox((least + most) / 2f, most - least, Quaternion.Identity);
        foreach (var (building, piece, _) in Builds.PiecesNear(on.ToWorld(hull.Center), hull.Size.Length() / 2f + MoorReach))
            if (piece.Shape == PieceShape.Post && Allowed(ship.Owner, _pieceInfo[piece.Id].Owner) && hull.DistanceTo(on.ToLocal(building.MiddleOf(piece.Shape, piece.At))) <= MoorReach)
                return true;
        return false;
    }

    /// <summary>Tells someone where all ships of theirs and their clan are, so that a stolen one can be taken back.</summary>
    private void TellSpots(ServerPlayer p)
    {
        _writer.Begin(MessageType.ShipSpots);
        foreach (var ship in _ships.Values.OrderBy(s => s.Id))
            if (Allowed(p, ship.Owner))
                new ShipSpot(ship.Id, Under(ship).Middle, ship.Moored, ship.Tied >= 0, ship.Tied < 0 && Under(ship).Speed.Y < -0.02f, ship.Empty == 0).Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    private void UpdateMooring(Ship ship)
    {
        if (ship.Tied < 0)
            ship.Moored = false;
        // Not saved, so it is found out at once after a restart.
        else if (!ship.LookedForPost || (CurrentTick + ship.Id) % LooksForPostEvery == 0)
            (ship.Moored, ship.LookedForPost) = (AtPost(ship), true);
        if (ship is { Tied: >= 0, Moored: false, Empty: > ForsakenTied })
            Untie(ship, CurrentTick + ShipHelm.Lead);
    }
}
