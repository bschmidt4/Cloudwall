using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Horses and boats. While someone is on one it isn't in the world, just like what they carry on their shoulder, but every save
/// puts it where they are. So it can neither be lost nor be there twice.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How far they get off to the side.</summary>
    private const float StepOff = 1.2f;

    /// <summary>What everyone can see someone ride.</summary>
    private static Ridden? RiddenBy(ServerPlayer p) =>
        p.Driver != 0 ? new Ridden(ObjectForm.Boat, p.Driver) : p.Mount is { } mount ? new Ridden(mount.Form, Cargo: (byte)Math.Min(255, mount.Contents.Sum(c => c.Count))) : null;

    /// <summary>How many large things fit.</summary>
    private int HoldsOf(uint id) => Objects?.FormOf(id)?.Kind == ObjectKind.Boat ? _options.Data.Hauling.BoatHolds : _options.Data.Hauling.CartHolds;

    private bool OnMount(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Someone else may have been quicker. Anyone can take one that they can get to.
        if (p.State is not { Frame: 0, Burden: Burden.None, Climbing: false } || Objects?.FormOf(id) is not { Rideable: true } form || Objects.IsMoving(id)
            || Objects.PoseOf(id) is not { } pose || form.DistanceOutside(pose, p.World + new Vector3(0f, 0.9f, 0f)) > PickUpReach || !SeesPart(p, id) || !MayHaul(p))
            return true;
        StopMaking(p);
        EndLine(p);
        p.Mount = (form, Objects.ContentsOf(id) as ItemStack[] ?? Objects.CargoOf(id)?.ToArray() ?? [], id);
        Objects.Remove(id);
        p.LeftAMark = true;
        SitDown(p, form.Kind == ObjectKind.Horse ? Burden.Horse : Burden.Boat, pose.Position, MountShape.FacingOf(pose));
        return true;
    }

    /// <summary>Gets into a boat that someone rows.</summary>
    private bool OnBoard(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        if (p.State is not { Frame: 0, Burden: Burden.None, Climbing: false } || !_players.TryGetValue(id, out var driver) || driver.State.Burden != Burden.Boat || PassengerOf(driver) != null
            || ObjectForm.Boat.DistanceOutside(MountShape.Pose(driver.World, driver.State.Facing), p.World + new Vector3(0f, 0.9f, 0f)) > PickUpReach
            || !Sees(p, driver.World + new Vector3(0f, 1f, 0f)) || !MayHaul(p))
            return true;
        StopMaking(p);
        EndLine(p);
        p.Driver = id;
        SitDown(p, Burden.Seat, driver.World + MountShape.SeatOf(driver.State.Facing), driver.State.Facing);
        return true;
    }

    private void SitDown(ServerPlayer p, Burden on, Vector3 at, float facing)
    {
        p.State.LetGo();
        p.State.Calm();
        p.State.Burden = on;
        (p.State.Position, p.State.Velocity, p.State.Facing, p.State.AirTicks) = (at, Vector3.Zero, facing, 0);
        p.State.Set(MoveFlags.Swimming, false);
        p.State.Set(MoveFlags.Grounded, true);
        p.World = at;
        _grid.Set(p.Id, at);
        ShowHeld(p);
    }

    private ServerPlayer? PassengerOf(ServerPlayer driver)
    {
        foreach (var p in _players.Values)
            if (p.Driver == driver.Id)
                return p;
        return null;
    }

    /// <summary>Whoever only sits in a boat goes where it goes. Call once a tick, after everyone moved.</summary>
    private void SeatPassengers()
    {
        foreach (var p in _players.Values)
        {
            if (p.Driver == 0)
                continue;
            if (!_players.TryGetValue(p.Driver, out var driver) || driver.State.Burden != Burden.Boat)
            {
                LetGo(p);
                continue;
            }
            (p.State.Position, p.State.Facing) = (driver.State.Position + MountShape.SeatOf(driver.State.Facing), driver.State.Facing);
            p.World = p.State.Position;
            _grid.Set(p.Id, p.World);
        }
    }

    /// <summary>Leaves what someone rode where they are, or to whoever sits behind them.</summary>
    private void LeaveMount(ServerPlayer p)
    {
        if (p.Mount is not { } mount)
            return;
        p.Mount = null;
        if (mount.Form.Kind == ObjectKind.Boat && PassengerOf(p) is { } next)
        {
            next.Driver = 0;
            next.Mount = mount;
            SitDown(next, Burden.Boat, p.World, p.State.Facing);
            return;
        }
        Objects!.Forget(mount.Id);
        // It didn't come along onto an island, and there is nothing below it there.
        if (p.State.Frame == 0)
            Objects.Add(MountShape.Pose(p.World, p.State.Facing), resting: false, mount.Form, mount.Contents);
    }

    /// <summary>Someone gets off, or lets go of the cart behind their horse.</summary>
    private void GetOff(ServerPlayer p)
    {
        if (!MayHaul(p))
            return;
        if (p.State.Burden == Burden.Team)
        {
            p.State.Unhitch();
            EndBurden(p);
            return;
        }
        float facing = p.State.Facing;
        LetGo(p);
        (float sin, float cos) = MathF.SinCos(facing);
        Vector3 left = new(-cos, 0f, sin), behind = new(sin, 0f, cos), up = new(0f, 0.3f, 0f);
        p.State.Velocity = Vector3.Zero;
        foreach (var way in (ReadOnlySpan<Vector3>)[left, -left, behind, -behind])
        {
            Vector3 aside = p.World + up + way * StepOff;
            if (_collision.Sweep(p.World, up, out _) || _collision.Sweep(p.World + up, way * StepOff, out _))
                continue;
            // Not off a cliff, but into the water if there is nothing else.
            if (_collision.Sweep(aside, new Vector3(0f, -1.5f, 0f), out var floor))
                aside += floor.Travel;
            else if (float.IsNaN(_collision.WaterAt(aside, out _)))
                continue;
            p.State.Position = p.World = aside;
            break;
        }
        _grid.Set(p.Id, p.World);
        ShowHeld(p);
    }

    /// <summary>Where a boat can be set down: on level ground or on water, preferably in front of someone.</summary>
    private ObjectPose? SpotForBoat(ServerPlayer p)
    {
        const float ahead = 2.6f, lift = 0.6f;
        for (int i = 0; i < 4; i++)
        {
            float yaw = p.State.Facing + i * MathF.PI / 2f;
            (float sin, float cos) = MathF.SinCos(yaw);
            Vector3 forward = new(-sin, 0f, -cos), start = p.World + new Vector3(0f, lift, 0f);
            if (_collision.Sweep(p.World, new Vector3(0f, lift, 0f), out _) || _collision.Sweep(start, forward * (ahead + 1f), out _))
                continue;
            Vector3 at = start + forward * ahead;
            float? floor = _collision.Sweep(at, new Vector3(0f, -2.5f, 0f), out var hit) && hit.Normal.Y > 0.7f ? at.Y + hit.Travel.Y : null;
            float water = _collision.WaterAt(at, out _) - Locomotion.BoatDraft;
            if (floor == null && float.IsNaN(water))
                continue;
            at.Y = floor is { } ground && !(water > ground) ? ground : water;
            if (MathF.Abs(at.Y - p.World.Y) > 1.8f || !Objects!.IsClear(at, 1.2f, at.Y - 1f))
                continue;
            return MountShape.Pose(at, yaw);
        }
        return null;
    }

    // --- Taming ----------------------------------------------------------------------------------

    /// <summary>What someone holds out to animals, or null for whoever moves too quickly to be trusted.</summary>
    private ItemKind? OfferedBy(ServerPlayer p) => p.State.Has(MoveFlags.Sprinting) || p.State.Burden != Burden.None || p.State.Windup > 0 ? null : p.Pack.KindIn(p.Hand);

    private bool OnFeed(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        if (p.State is not { Frame: 0, Burden: Burden.None, Swimming: false, Climbing: false } || !p.Creatures.Contains(id) || Creatures?.All.GetValueOrDefault(id) is not { Rules.Tame: { } tame } c
            || OfferedBy(p) is not { } food || !tame.Eats.Contains(food) || !MayHaul(p))
            return true;
        Vector3 at = Creatures.PositionOf(c, CurrentTick);
        if (Vector3.Distance(at, p.World) > TameRules.Reach || !Sees(p, at + new Vector3(0f, 1f, 0f)) || !Creatures.Feed(c, CurrentTick))
            return true;
        p.Pack.Take(p.Hand, 1);
        PackChanged(p);
        p.LeftAMark = true;
        bool tamed = c.Meals >= tame.Meals;
        if (tamed && !RoomFor(1))
            tamed = false;
        _writer.Begin(MessageType.Fed).VarUInt(id);
        _writer.Byte((byte)c.Meals);
        _writer.Byte((byte)(tamed ? c.Meals : tame.Meals));
        Send(p.Peer, Delivery.Reliable);
        if (!tamed)
            return true;
        float facing = c.Trail.LegAt(CurrentTick).Facing;
        Creatures.TakeAway(c, CurrentTick);
        Objects!.Add(MountShape.Pose(at, facing), resting: false, ObjectForm.HorseOf(id));
        return true;
    }

    /// <summary>Adds what people ride to a save, standing where they are.</summary>
    private void SaveMounts(WorldChanges changes)
    {
        foreach (var p in _players.Values)
            if (p.Mount is { } mount)
                changes.Objects.Add(new SavedObject(mount.Id, mount.Form, MountShape.Pose(p.World, p.State.Facing), false, SavedStack.From(mount.Contents, _options.Data)));
    }
}
