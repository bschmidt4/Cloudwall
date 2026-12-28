using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Cannons on ships. They hurt other ships, people and animals, but nothing that is built on land. Loaded ones are "open".</summary>
public sealed partial class GameServer
{
    /// <summary>How much further away than on the player's own computer someone can be from a cannon.</summary>
    private const float CannonSlack = 0.5f;

    /// <summary>The cannon with this number, if someone stands beside it who may use it.</summary>
    private (Ship Ship, Piece Cannon)? CannonBeside(ServerPlayer p, uint id) => CanLift(p) && p.State.Down == 0
        && FindPiece(id) is var (_, building, piece, ship) && ship != null && _options.Data.GunOf(piece.Shape) != null && p.State.Frame == ship.Id
        && building.BoxesOf(piece).Min(b => b.DistanceTo(p.State.Position + new Vector3(0f, 0.9f, 0f))) <= ShipCannon.Reach + CannonSlack
        && Sees(p, Under(ship).ToWorld(building.MiddleOf(piece))) ? (ship, piece) : null;

    /// <summary>Loads a cannon on a ship, or fires it to where they look, as seen from its deck.</summary>
    private bool OnUseShipCannon(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        bool fires = r.Bool();
        float yaw = r.Single(), pitch = r.Single();
        if (!r.Complete || !float.IsFinite(yaw) || !(MathF.Abs(pitch) < 2f) || !(MathF.Abs(yaw) < 100f))
            return false;
        if (!MayHaul(p))
            return true;
        if (_ropes.TryGetValue(id, out var rope))
        {
            // Whoever is beside a rope can only cut it, on whichever ship.
            if (rope.Arrow == 0 && NearRope(p, rope, CannonSlack) && p.Making == null && MayCraft(p))
                Begin(p, new Making { Cuts = id, Pulls = fires && rope.Who == p, Left = 1, Ticks = _options.Data.Ballista!.CutTicks * (fires && rope.Who == p ? 2 : 1), Since = CurrentTick });
            return true;
        }
        if (CannonBeside(p, id) is not var (ship, cannon))
            return true;
        var rules = _options.Data.GunOf(cannon.Shape)!;
        if (!MayUse(p, id))
            Refuse(p, BuildProblem.Private);
        else if (_pirates.ContainsKey(ship.Id))
            Refuse(p, BuildProblem.Crewed);
        else if (!fires && !cannon.Open && p.Making == null && MayCraft(p))
            Begin(p, new Making { ShipCannon = id, Loads = rules, Left = 1, Ticks = rules.LoadTicks, Since = CurrentTick });
        else if (fires && cannon.Open)
            FireBroadside(p, ship, cannon, rules, yaw, pitch);
        return true;
    }

    private void FireBroadside(ServerPlayer p, Ship ship, Piece cannon, CannonRules rules, float yaw, float pitch)
    {
        (yaw, pitch) = rules.Aim(ShipCannon.Straight(cannon), yaw, pitch);
        Vector3 way = CannonRules.Way(yaw, pitch);
        var on = ship.Frame.PlacedAt(CurrentTick, Frames);
        Vector3 from = on.ToWorld(ShipCannon.Middle(ship.Home, cannon) + way * ShipCannon.Muzzle);
        // Nobody can be hurt there, so nobody could stop them either.
        if (_options.Data.Combat is { } combat && (InPeace(p, combat) || _terrain?.Map.Land.Starts.Any(s => new Vector2(s.X - from.X, s.Z - from.Z).Length() < combat.Peace) == true))
        {
            RefuseNowAndThen(p, BuildProblem.NearArrivals);
            return;
        }
        if (ShipCannon.Blocked(ship.Home, cannon, way))
        {
            RefuseNowAndThen(p, BuildProblem.OwnShip);
            return;
        }
        // With a house or another ship right beside this one, the ball starts on this side of its wall.
        if (_collision.Ray(on.ToWorld(ShipCannon.Middle(ship.Home, cannon)), from, out var wall))
            from = wall - on.Out(way) * 0.1f;
        LoadBroadside(cannon.Id, false);
        LetFly(p, ship, cannon, from, on.Out(way) * rules.Speed + on.VelocityAt(from));
        p.LeftAMark = true;
        StopMaking(p);
    }

    /// <summary>A ball or a bolt leaves a gun on a ship.</summary>
    /// <param name="by">Who fired it, or null for pirates.</param>
    private void LetFly(ServerPlayer? by, Ship ship, Piece gun, Vector3 from, Vector3 speed)
    {
        var rules = _options.Data.GunOf(gun.Shape)!;
        bool bolt = gun.Shape == PieceShape.Ballista;
        Launch(by, 0, ArrowFlight.Launch(CurrentTick, from, speed), new Shot(rules.Ball, bolt ? _options.Data.Ballista!.Stab : rules.Damage, bolt ? ShotLook.Harpoon : ShotLook.Cannonball, Breaks: rules.Damage, OnlyShips: true, Rope: bolt ? gun.Id : 0));
        if (bolt)
            Trail(ship, gun, _arrows[^1].Id);
        else
            TellShot(from, CannonHeard, cannon: true, except: null);
    }

    /// <summary>What was loaded into cannons that are gone.</summary>
    private void Unload(IEnumerable<Piece> gone, Dictionary<ItemKind, int> small)
    {
        foreach (var cannon in gone)
            if (cannon.Open && _options.Data.GunOf(cannon.Shape) is { } rules)
                foreach (var (kind, count) in rules.Needs)
                    small[kind] = small.GetValueOrDefault(kind) + count;
    }

    /// <summary>Puts a ball into a cannon, or says that it is gone.</summary>
    private void LoadBroadside(uint id, bool loaded)
    {
        if (FindPiece(id) is not var (map, building, _, _))
            return;
        map.SetOpen(id, loaded);
        _unsavedPieces.Add(id);
        _writer.Begin(MessageType.PieceOpen).VarUInt(id);
        _writer.Bool(loaded);
        SendToViewers(building);
    }
}
