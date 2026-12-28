using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Loading and firing guns and cannons. What flies out of them is an arrow like any other. See GameServer.Arrows.cs.</summary>
public sealed partial class GameServer
{
    /// <summary>How far away a shot is heard.</summary>
    private const float GunHeard = 200f, CannonHeard = 400f;

    /// <summary>Loading takes as long as the rules say, and only what is in the pack at the end is used up. So it works like making something.</summary>
    private bool OnLoadGun(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (p.Making == null && slot == p.Hand && Holds(p, slot, item) && _options.Data.Items[item].Loads is { } load && MayCraft(p))
            Begin(p, new Making { Slot = slot, Tool = p.Pack.All[slot], Gun = load, Left = 1, Ticks = load.Ticks, Since = CurrentTick });
        return true;
    }

    /// <summary>Loads a cannon, or fires it to where they look.</summary>
    private bool OnUseCannon(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        bool fires = r.Bool();
        float yaw = r.Single(), pitch = r.Single();
        if (!r.Complete || !float.IsFinite(yaw) || !(MathF.Abs(pitch) < 2f) || !(MathF.Abs(yaw) < 100f))
            return false;
        if (_options.Data.Cannon is not { } rules || !CanLift(p) || !MayHaul(p) || !NearCannon(p, id) || Objects!.IsMoving(id))
            return true;
        bool loaded = Objects.CannonLoad(id) is { Count: > 0 };
        if (!fires && !loaded && p.Making == null && MayCraft(p))
            Begin(p, new Making { Cannon = id, Left = 1, Ticks = rules.LoadTicks, Since = CurrentTick });
        else if (fires && loaded && _options.Data.Combat is { } combat
            // Nobody can be hurt there, so nobody could stop them either.
            && (InPeace(p, combat) || Objects.PoseOf(id) is { } pose && _terrain?.Map.Land.Starts.Any(s => new Vector2(s.X - pose.Position.X, s.Z - pose.Position.Z).Length() < combat.Peace) == true))
            RefuseNowAndThen(p, BuildProblem.NearArrivals);
        else if (fires && loaded)
            FireCannon(p, id, rules, yaw, pitch);
        return true;
    }

    private bool NearCannon(ServerPlayer p, uint id) => p.State.Frame == 0 && Objects?.CannonLoad(id) != null && Objects.PoseOf(id) is { } pose
        && (CartShape.AtShafts(pose, p.World, 0.4f) || CartShape.DistanceTo(pose, p.World + new Vector3(0f, 0.9f, 0f)) <= PickUpReach / 2f) && SeesPart(p, id);

    private void FireCannon(ServerPlayer p, uint id, CannonRules rules, float yaw, float pitch)
    {
        var pose = Objects!.PoseOf(id)!.Value;
        Objects.SetCargo(id, []);
        (yaw, pitch) = rules.Aim(pose, yaw, pitch);
        Vector3 middle = CannonRules.Middle(pose), way = CannonRules.Way(yaw, pitch), from = middle + way * CannonRules.Muzzle;
        // With a wall right in front of it, the ball starts on this side of that.
        if (_collision.Ray(middle, from, out var wall))
            from = wall - way * 0.1f;
        Launch(p, 0, ArrowFlight.Launch(CurrentTick, from, way * rules.Speed), new Shot(rules.Ball, rules.Damage, ShotLook.Cannonball, Breaks: rules.Damage));
        TellShot(from, CannonHeard, cannon: true, except: null);
        p.LeftAMark = true;
        // Aimed at by whoever stands there, it is no use as a hiding place.
        StopMaking(p);
        foreach (var other in _players.Values)
            if (other.Making?.Cannon == id)
                StopMaking(other);
    }

    private void TellShot(Vector3 at, float range, bool cannon, ServerPlayer? except)
    {
        _writer.Begin(MessageType.Shot).Vector3(at);
        _writer.Bool(cannon);
        foreach (var p in _byPeer.Values)
            if (p != except && Vector3.DistanceSquared(p.World, at) < range * range)
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>A cannonball breaks whatever is built where it hits, and a bolt of fire burns wood.</summary>
    /// <param name="ship">The ship that it hit, or 0.</param>
    /// <param name="when">The moment at which it did.</param>
    /// <param name="ball">A cannonball does more to a ship that is not moored, and lets splinters fly.</param>
    private void Smash(Vector3 at, float damage, bool onlyWood, ushort ship, double when, bool onlyShips, bool ball, bool pirates)
    {
        if (_options.Data.Raiding is not { } rules || Builds == null)
            return;
        (Building Building, Piece Piece, float Distance)? hit = null;
        var its = _ships.GetValueOrDefault(ship);
        if (its == null && onlyShips)
            return;
        foreach (var near in its != null ? its.Hull.PiecesNear(Frames.At(ship, when).ToLocal(at), 0.4f) : Builds.PiecesNear(at, 0.4f))
            if (hit == null || near.Distance < hit.Value.Distance)
                hit = near;
        if (hit is not var (building, piece, _) || onlyWood && piece.Kind.Material != PieceMaterial.Wood)
            return;
        List<Piece> around = [];
        float splinters = 0f;
        if (ball && its is { Moored: false })
        {
            float much = damage * (pirates ? rules.PiratesOnShips : rules.CannonsOnShips);
            splinters = much * rules.Splinters;
            around.AddRange(its.Hull.PiecesNear(Frames.At(ship, when).ToLocal(at), rules.SplinterReach).Select(p => p.Piece).Where(p => p != piece && p.Shape != PieceShape.Balloon));
            // Two shots of pirates for each balloon, or a ship would fall before anyone could mend one.
            if (!(pirates && piece.Shape == PieceShape.Balloon))
                damage = much;
        }
        Damage(building, piece, damage, rules);
        foreach (var other in around)
            // Some may have come down with the one that was hit.
            if (its!.Hull.Find(other.Id) is { } still)
                Damage(still.Building, other, splinters, rules);
    }
}
