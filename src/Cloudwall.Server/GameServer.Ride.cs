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
    /// <summary>From how far away they can get on. Closer than most things can be picked up, because it moves them there.</summary>
    private const float GetOnReach = 2.5f;

    /// <summary>Whether someone fits through all the way to a place close by. Looking through a window is not enough.</summary>
    private bool CanGetTo(ServerPlayer p, Vector3 to)
    {
        foreach (float lift in (ReadOnlySpan<float>)[0.5f, 1.1f])
        {
            Vector3 up = new(0f, lift, 0f);
            if (!_collision.Sweep(p.World, up, out _) && !_collision.Sweep(p.World + up, to - p.World, out _))
                return true;
        }
        return false;
    }

    /// <summary>Where a seat in someone's boat is: a little closer to them if something solid is in the way, or whoever has it would end up on its other side.</summary>
    private Vector3 SeatIn(ServerPlayer driver, byte number)
    {
        Vector3 up = new(0f, 0.4f, 0f), seat = Hull.Of(driver.State.Boat).SeatAt(number, driver.State.Facing);
        if (_collision.Sweep(driver.World, up, out _))
            return driver.World;
        return driver.World + (_collision.Sweep(driver.World + up, seat, out var hit) ? hit.Travel : seat);
    }

    /// <summary>What everyone can see someone ride.</summary>
    private Ridden? RiddenBy(ServerPlayer p) =>
        p.Driver != 0 ? new Ridden(ObjectForm.BoatOf(_players.TryGetValue(p.Driver, out var rower) ? rower.State.Boat : default), p.Driver, Seat: p.Seat) : p.Steed is { } steed ? new Ridden(steed.Kind.Form) : p.Mount is { } mount ? new Ridden(mount.Form, Cargo: (byte)Math.Min(255, mount.Contents.Sum(c => c.Count))) : null;

    /// <summary>How many large things fit.</summary>
    private int HoldsOf(uint id) => _options.Data.Hauling.HoldsOf(Objects?.FormOf(id) ?? ObjectForm.Cart);

    private bool OnMount(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        if (Objects?.FormOf(id) is { Kind: ObjectKind.Flyer } flyer)
        {
            Mount(p, id, flyer);
            return true;
        }
        // Someone else may have been quicker. Anyone can take one that they can get to.
        if (p.State is not { Frame: 0, Burden: Burden.None, Climbing: false } || Objects?.FormOf(id) is not { Rideable: true } form || Objects.IsMoving(id)
            || Objects.PoseOf(id) is not { } pose || form.DistanceOutside(pose, p.World + new Vector3(0f, 0.9f, 0f)) > GetOnReach || !SeesPart(p, id) || !StandsFirm(p) || !MayHaul(p) || !CanGetTo(p, pose.Position))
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
        if (p.State is not { Frame: 0, Burden: Burden.None, Climbing: false } || !_players.TryGetValue(id, out var driver) || driver.State.Burden != Burden.Boat || FreeSeat(driver) is not { } seat
            || ObjectForm.BoatOf(driver.State.Boat).DistanceOutside(MountShape.Pose(driver.World, driver.State.Facing), p.World + new Vector3(0f, 0.9f, 0f)) > GetOnReach
            || !Sees(p, driver.World + new Vector3(0f, 1f, 0f)) || !StandsFirm(p) || !MayHaul(p) || !CanGetTo(p, driver.World))
            return true;
        StopMaking(p);
        EndLine(p);
        (p.Driver, p.Seat) = (id, seat);
        SitDown(p, Burden.Seat, SeatIn(driver, seat), driver.State.Facing);
        return true;
    }

    /// <summary>Nobody can save themselves from a fall by getting onto something on the way down, nor from what holds their feet or made them stumble.</summary>
    private static bool StandsFirm(ServerPlayer p) => (p.State.Grounded || p.State.Swimming) && p.State.Stagger == 0 && !p.State.Under(Hex.Frozen) && !p.State.Under(Hex.Rooted);

    private void SitDown(ServerPlayer p, Burden on, Vector3 at, float facing)
    {
        p.State.LetGo();
        // What slows, silences or blinds them comes along.
        var (hex, hexFor) = (p.State.Hex, p.State.HexFor);
        p.State.Calm();
        (p.State.Hex, p.State.HexFor) = (hex, hexFor);
        p.State.Burden = on;
        p.State.Boat = on == Burden.Boat && p.Mount is { } mount ? mount.Form.Boat : default;
        (p.State.Position, p.State.Velocity, p.State.Facing, p.State.AirTicks) = (at, Vector3.Zero, facing, 0);
        p.State.Set(MoveFlags.Swimming, false);
        p.State.Set(MoveFlags.Grounded, true);
        p.World = at;
        p.Stood = (at, facing);
        if (p.Chest != 0)
        {
            p.Chest = 0;
            _writer.Begin(MessageType.Chest).VarUInt(0);
            Send(p.Peer, Delivery.Reliable);
        }
        _grid.Set(p.Id, at);
        ShowHeld(p);
    }

    /// <summary>Those who sit in the boat that someone rows, from the first seat to the last.</summary>
    private List<ServerPlayer> PassengersOf(ServerPlayer driver)
    {
        var all = new List<ServerPlayer>();
        foreach (var p in _players.Values)
            if (p.Driver == driver.Id)
                all.Add(p);
        all.Sort((a, b) => a.Seat.CompareTo(b.Seat));
        return all;
    }

    /// <summary>Whoever leaves a boat in the middle of a fall goes on falling as fast as it did.</summary>
    private static void FallsOn(ServerPlayer p, in MoveState boat)
    {
        if (boat.Grounded || boat.Swimming)
            return;
        p.State.Velocity = boat.Velocity;
        p.State.AirTicks = byte.MaxValue;
        p.State.Set(MoveFlags.Grounded, false);
    }

    private byte? FreeSeat(ServerPlayer driver)
    {
        var taken = PassengersOf(driver);
        for (byte seat = 0; seat < Hull.Of(driver.State.Boat).Seats.Length; seat++)
            if (!taken.Exists(p => p.Seat == seat))
                return seat;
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
            (p.State.Position, p.State.Facing) = (SeatIn(driver, p.Seat), driver.State.Facing);
            p.World = p.State.Position;
            _grid.Set(p.Id, p.World);
        }
    }

    /// <summary>Where what someone rides would be left: where they are, or where it last stood if there is a ship below, which would fly off without it.</summary>
    private (Vector3 At, float Facing) LeavesAt(ServerPlayer p) =>
        FrameTable.IsShip(p.State.Frame) || _ships.Count > 0 && _collision.Ray(p.World + new Vector3(0f, 0.5f, 0f), p.World - new Vector3(0f, LongestDrop, 0f), out _, out ushort ship) && ship != 0
            ? p.Stood : (p.World, p.State.Facing);

    /// <summary>Leaves what someone rode where they are, or to whoever sits there with them.</summary>
    private void LeaveMount(ServerPlayer p)
    {
        if (p.Mount is not { } mount)
            return;
        p.Mount = null;
        var (at, facing) = LeavesAt(p);
        if (mount.Form.Kind == ObjectKind.Boat && PassengersOf(p) is [var next, .. var others] && !FrameTable.IsShip(p.State.Frame))
        {
            next.Driver = 0;
            next.Mount = mount;
            SitDown(next, Burden.Boat, p.World, p.State.Facing);
            FallsOn(next, p.State);
            foreach (var other in others)
            {
                other.Driver = next.Id;
                ShowHeld(other);
            }
            return;
        }
        Objects!.Forget(mount.Id);
        // It didn't come along onto an island, and there is nothing below it there.
        if (p.State.Frame == 0 || FrameTable.IsShip(p.State.Frame))
            Objects.Add(MountShape.Pose(at, facing), resting: false, mount.Form, mount.Contents);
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
        // Out of anything wider than a horse they have further to go.
        float step = RiddenBy(p) is { Form: { Kind: ObjectKind.Boat } boat } ? MathF.Max(StepOff, boat.Radius + 0.5f) : StepOff;
        var rower = p.Driver != 0 ? _players.GetValueOrDefault(p.Driver) : null;
        LetGo(p);
        if (rower != null)
            FallsOn(p, rower.State);
        (float sin, float cos) = MathF.SinCos(facing);
        Vector3 left = new(-cos, 0f, sin), behind = new(sin, 0f, cos), up = new(0f, 0.3f, 0f);
        // In the middle of a fall they go on falling.
        if (p.State.Grounded)
            p.State.Velocity = Vector3.Zero;
        foreach (var way in (ReadOnlySpan<Vector3>)[left, -left, behind, -behind])
        {
            Vector3 aside = p.World + up + way * step;
            if (_collision.Sweep(p.World, up, out _) || _collision.Sweep(p.World + up, way * step, out _))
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

    /// <summary>Where a boat or a horse can be set down: on level ground or on water, preferably in front of someone.</summary>
    private ObjectPose? SpotForMount(ServerPlayer p, ObjectForm form)
    {
        const float lift = 0.6f;
        float draft = form.Kind == ObjectKind.Boat ? form.Hull.Draft : 0.3f, ahead = MathF.Max(2.6f, form.Reach + 0.8f);
        for (int i = 0; i < 4; i++)
        {
            float yaw = p.State.Facing + i * MathF.PI / 2f;
            (float sin, float cos) = MathF.SinCos(yaw);
            Vector3 forward = new(-sin, 0f, -cos), start = p.World + new Vector3(0f, lift, 0f);
            if (_collision.Sweep(p.World, new Vector3(0f, lift, 0f), out _) || _collision.Sweep(start, forward * (ahead + 1f), out _))
                continue;
            Vector3 at = start + forward * ahead;
            float? floor = _collision.Sweep(at, new Vector3(0f, -2.5f, 0f), out var hit) && hit.Normal.Y > 0.7f ? at.Y + hit.Travel.Y : null;
            float water = _collision.WaterAt(at, out _) - draft;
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
        // Once it is tame it counts among the things of the world, and there is a limit to those.
        if (c.Meals + 1 >= tame.Meals && !RoomFor(1))
            return true;
        Vector3 at = Creatures.PositionOf(c, CurrentTick);
        if (Vector3.Distance(at, p.World) > TameRules.Reach || !Sees(p, at + new Vector3(0f, 1f, 0f)) || !Creatures.Feed(c, CurrentTick))
            return true;
        p.Pack.UseUp(p.Hand);
        PackChanged(p);
        p.LeftAMark = true;
        bool tamed = c.Meals >= tame.Meals;
        _writer.Begin(MessageType.Fed).VarUInt(id);
        _writer.Byte((byte)c.Meals);
        _writer.Byte((byte)tame.Meals);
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
            if (p.Mount is { } mount && LeavesAt(p) is var (at, facing))
                changes.Objects.Add(new SavedObject(mount.Id, mount.Form, MountShape.Pose(at, facing), false, SavedStack.From(mount.Contents, _options.Data)));
    }
}
