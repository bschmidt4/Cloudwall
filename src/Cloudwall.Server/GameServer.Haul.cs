using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Large things on shoulders and in carts. While something is on a shoulder it isn't in the world, but every save still
/// puts it down beside whoever carries it, so that a crash can't lose or copy it.
/// </summary>
public sealed partial class GameServer
{
    private const float ShoulderHeight = 1.35f;

    /// <summary>Whether someone stands on their own feet and has both hands free.</summary>
    private static bool CanLift(ServerPlayer p) => p.State is { Burden: Burden.None, Swimming: false, Climbing: false };

    /// <summary>Allows one of these requests every few ticks, because each is news for everyone nearby.</summary>
    private bool MayHaul(ServerPlayer p)
    {
        if (CurrentTick < p.NextHaulTick)
            return false;
        p.NextHaulTick = CurrentTick + 3;
        return true;
    }

    /// <summary>What a loose object is when someone lifts it, or empty if nobody can.</summary>
    private ItemStack Liftable(uint id)
    {
        if (Objects?.FormOf(id) is not { } form || Objects.IsMoving(id))
            return default;
        // An empty boat can be carried past a fall.
        if (form.Kind == ObjectKind.Boat)
            return Objects.CargoOf(id) is { Count: 0 } && _options.Data.Items.FirstOrDefault(i => i.Form == form) is { } boat ? new ItemStack(boat.Index, 1) : default;
        if (form.Kind == ObjectKind.Log)
            return _options.Data.Gathering is { } rules ? new ItemStack(rules.Log.Index, 1) : default;
        return Objects.ContentsOf(id) is [var only] && _options.Data.Items[only.Item].Large && only.Count == 1 ? only : default;
    }

    /// <summary>Whether no built wall hides all of a loose object.</summary>
    private bool SeesPart(ServerPlayer p, uint id)
    {
        var pose = Objects!.PoseOf(id)!.Value;
        // Slightly above, because whatever it lies on is built too.
        var up = new Vector3(0f, Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache ? IslandShape.ChestSize.Y + 0.15f : 0.3f, 0f);
        if (Sees(p, pose.Position + up))
            return true;
        var form = Objects.FormOf(id)!.Value;
        if (!form.IsWood)
            return false;
        // A log can stick out of a doorway.
        Vector3 along = Vector3.Transform(Vector3.UnitY, pose.Rotation) * (form.HalfAxis * 0.9f);
        return Sees(p, pose.Position + along + up) || Sees(p, pose.Position - along + up);
    }

    private bool OnLift(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Someone else may have been quicker, or it rolled away.
        if (!CanLift(p) || Liftable(id) is not { Empty: false } item
            || Objects!.FormOf(id)!.Value is var form && (form.Stands ? form.DistanceOutside(Objects.PoseOf(id)!.Value, p.World + new Vector3(0f, 0.9f, 0f)) : form.DistanceTo(Objects.PoseOf(id)!.Value, p.World + new Vector3(0f, 0.9f, 0f))) > PickUpReach
            || !SeesPart(p, id) || !MayHaul(p))
            return true;
        Objects.Remove(id);
        TakeAlong(p, item, id);
        return true;
    }

    /// <summary>What can be packed goes into the pack if there is room, and everything else onto the shoulder.</summary>
    private void TakeAlong(ServerPlayer p, in ItemStack item, uint id)
    {
        if (_options.Data.Items[item.Item].Large || p.Pack.RoomFor(item) < item.Count)
        {
            Shoulder(p, item, id);
            return;
        }
        p.Pack.Add(item);
        Learn(p, item.Item);
        p.LeftAMark = true;
        PackChanged(p);
    }

    private void Shoulder(ServerPlayer p, in ItemStack item, uint id)
    {
        (p.Shoulder, p.ShoulderId) = (item, id);
        p.ShoulderCuts = TakeCuts(id);
        p.State.Burden = Burden.Shoulder;
        p.LeftAMark = true;
        Learn(p, item.Item);
    }

    /// <summary>What something large is while it lies in the world.</summary>
    private (ObjectForm Form, ItemStack[] Contents) Lying(in ItemStack item) =>
        item.Item == _options.Data.Gathering?.Log.Index ? (ObjectForm.Log, []) : (ObjectForm.Drop, [item]);

    /// <summary>Beside the carrier's head, along the way they face. Never inside something solid if there is room.</summary>
    private ObjectPose OnShoulder(ServerPlayer p, float aside)
    {
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        Vector3 forward = new(-sin, 0f, -cos), right = new(cos, 0f, -sin), at = p.World;
        if (aside > 0f)
        {
            at += _collision.Sweep(at, right * aside, out var wall) ? wall.Travel : right * aside;
            const float half = LogShape.Length / 2f - Locomotion.CapsuleRadius;
            float ahead = _collision.Sweep(at, forward * half, out var front) ? front.Travel.Length() : half;
            float behind = _collision.Sweep(at, -forward * half, out var back) ? back.Travel.Length() : half;
            at += forward * ((ahead - behind) / 2f);
        }
        return new ObjectPose(at + new Vector3(0f, ShoulderHeight, 0f), Quaternion.CreateFromYawPitchRoll(FacingOf(p), MathF.PI / 2f, 0f));
    }

    private bool OnPutDown(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        // A workbench is set up, not dropped.
        if (!p.Shoulder.Empty && p.State.Frame == 0 && _options.Data.Items[p.Shoulder.Item].Form is { } stands)
        {
            if (SpotFor(p, stands) is { } spot)
            {
                Objects!.Add(spot, resting: false, stands);
                UseUpShoulder(p);
            }
            else if (MayHaul(p))
            {
                Refuse(p, BuildProblem.Blocked);
            }
            return true;
        }
        if (p.State is { Burden: Burden.Flyer, Buck: 0 })
            GetOffFlyer(p);
        else if (p.State.Burden.Rides())
            GetOff(p);
        else
            LetGo(p);
        return true;
    }

    /// <summary>Puts down whatever a player has hold of, where they are now.</summary>
    private void LetGo(ServerPlayer p)
    {
        p.State.LetGo();
        EndBurden(p);
    }

    private Placed Under(ushort frame) => Frames.At(frame, CurrentTick);

    /// <returns>Its number, or 0 if it fell or joined something.</returns>
    private uint SetDown(ServerPlayer p, in ItemStack large)
    {
        var (form, contents) = Lying(large);
        // It stays on the ship that they just stepped off.
        var ship = _ships.GetValueOrDefault(p.State.Frame) ?? (p.State.Frame == 0 ? null : _ships.Values.FirstOrDefault(s => s.Frame.Contains(Under(s).ToLocal(p.World), alreadyAboard: true)));
        if (ship != null)
            return SetDownAboard(p, ship, form, contents);
        if (ShapeOf(p.State.Frame) != null && form.Kind == ObjectKind.Drop)
        {
            Objects!.Cast(p.State.Frame, OnShoulder(p, 0.8f).Position, contents, Under(p.State.Frame).VelocityAt(p.World), Quaternion.CreateFromAxisAngle(Vector3.UnitY, FacingOf(p)), default);
            return 0;
        }
        if (ShapeOf(p.State.Frame) != null)
            // A log just lies there.
            return Objects!.AddAboard(p.State.Frame, Under(p.State.Frame).ToLocal(OnShoulder(p, 0f) with { Position = p.World + new Vector3(0f, form.Radius, 0f) }), form, contents);
        return Objects!.Add(OnShoulder(p, 0.8f), resting: false, form, contents);
    }

    /// <summary>Follows up on what a player's own movement did to their burden. Call after every step.</summary>
    private void EndBurden(ServerPlayer p)
    {
        if (!p.Shoulder.Empty && p.State.Burden != Burden.Shoulder)
        {
            // Below this it is lost to the void in any case. What was thrown off must never be lost to a full world.
            Objects!.Forget(p.ShoulderId);
            GiveCuts(SetDown(p, p.Shoulder), p.ShoulderCuts);
            (p.Shoulder, p.ShoulderCuts) = (default, default);
            // Beside a wall it slides down along them, which is nothing to be knocked over by.
            p.NextCrushTick = Math.Max(p.NextCrushTick, CurrentTick + CrushEveryTicks);
        }
        if (p.Mount != null)
        {
            if (p.State.Burden is not (Burden.Horse or Burden.Team or Burden.Boat))
                LeaveMount(p);
            // Nobody on one ever stands on a ship. See Locomotion.
            else if (p.State.Grounded)
                p.Stood = (p.World, p.State.Facing);
        }
        UpdateSteed(p);
        if (p.State.Burden != Burden.Seat)
            p.Driver = 0;
        if (p.Cart != 0)
        {
            if (p.State.Burden.Pulls())
            {
                Objects!.MovePulled(p.Cart, CartShape.Pose(p.State.Axle, p.World));
                return;
            }
            Objects!.StopPull(p.Cart);
            p.Cart = 0;
        }
    }

    /// <summary>How much slower the load of a cart or boat makes whoever pulls or rows it.</summary>
    private int LoadOf(ServerPlayer p) => p.Cart == 0 ? (p.Mount?.Contents.Sum(c => c.Count) ?? 0) * _options.Data.Hauling.SlowPercentEach : (Objects!.CargoOf(p.Cart)?.Sum(c => c.Count) ?? CannonWeighs) * _options.Data.Hauling.SlowPercentEach;
    /// <summary>A cannon is as heavy as this many large things in a cart.</summary>
    private const int CannonWeighs = 8;

    private bool OnPull(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // A horse can be put before a cart too.
        bool rides = p.State.Burden == Burden.Horse;
        if (!rides && !CanLift(p) || p.State.Frame != 0 || !p.State.Grounded || Objects?.FormOf(id) is not { Wheeled: true } || Objects.IsMoving(id))
            return true;
        var pose = Objects.PoseOf(id)!.Value;
        // A little more than the client allows, because the player may have moved since.
        if (!CartShape.AtShafts(pose, p.World, rides ? CartShape.HitchSlack + 0.4f : 0.4f) || !SeesPart(p, id))
            return true;
        if (!MayHaul(p))
            return true;
        p.Cart = p.State.Cart = id;
        (p.State.Burden, p.State.Axle) = (rides ? Burden.Team : Burden.Cart, pose.Position);
        p.LeftAMark = true;
        Objects.StartPull(id);
        return true;
    }

    private bool NearCart(ServerPlayer p, uint id) => p.State.Frame == 0 && Objects?.CargoOf(id) != null
        && Objects.FormOf(id)!.Value.DistanceOutside(Objects.PoseOf(id)!.Value, p.World + new Vector3(0f, 0.9f, 0f)) <= PickUpReach && SeesPart(p, id);

    private bool OnLoadCart(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        if (p.Shoulder.Empty || !NearCart(p, id))
            return true;
        if (Objects!.CargoOf(id)!.Sum(c => c.Count) >= HoldsOf(id) || !MayHaul(p))
            return true;
        PutInCart(id, p.Shoulder);
        Objects.Forget(p.ShoulderId);
        p.Shoulder = default;
        p.State.LetGo();
        return true;
    }

    private void PutInCart(uint id, in ItemStack one)
    {
        var item = one;
        var cargo = Objects!.CargoOf(id)!.ToList();
        int same = cargo.FindIndex(c => c.Same(item));
        if (same < 0)
            cargo.Add(item);
        else
            cargo[same] = item with { Count = (ushort)(cargo[same].Count + item.Count) };
        Objects.SetCargo(id, [.. cargo]);
    }

    private bool OnUnloadCart(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (!CanLift(p) || !NearCart(p, id))
            return true;
        var cargo = Objects!.CargoOf(id)!.ToList();
        int i = cargo.FindIndex(c => c.Item == item);
        if (i < 0 || !MayHaul(p))
            return true;
        var one = cargo[i] with { Count = 1 };
        if (cargo[i].Count > 1)
            cargo[i] = one with { Count = (ushort)(cargo[i].Count - 1) };
        else
            cargo.RemoveAt(i);
        Objects.SetCargo(id, [.. cargo]);
        TakeAlong(p, one, Objects.NewId());
        return true;
    }

    /// <summary>For testing.</summary>
    private bool OnMakeCart(ServerPlayer p, ref PacketReader r)
    {
        var kind = (ObjectKind)r.Byte();
        byte boat = r.Byte();
        if (!r.Complete || boat >= Hull.Kinds || !(new ObjectForm(kind) is { Wheeled: true } or { Rideable: true }))
            return false;
        if (Objects == null || p.State.Frame != 0 || Objects.Count >= MaxLooseObjects || kind == ObjectKind.Cannon && _options.Data.Cannon == null)
            return true;
        if (kind == ObjectKind.Flyer)
        {
            var one = new FlyerKind((uint)Random.Shared.Next((int)FlyerKind.Seeds));
            Objects.AddFlyer(0, MountShape.Pose(p.World, p.State.Facing), one, p.Key, one.Health);
            return true;
        }
        if (new ObjectForm(kind).Rideable)
        {
            var form = kind == ObjectKind.Horse ? ObjectForm.HorseOf(Objects.NewId()) : ObjectForm.BoatOf((BoatKind)boat);
            if (SpotForMount(p, form) is { } spot)
                Objects.Add(spot, resting: false, form);
            return true;
        }
        (float sin, float cos) = MathF.SinCos(p.State.Facing);
        Objects.Add(CartShape.Pose(p.World + new Vector3(-sin, 0f, -cos) * CartShape.Longest, p.World), resting: false, new ObjectForm(kind));
        return true;
    }

    /// <summary>Adds what is on shoulders to a save, lying where its carrier stands.</summary>
    private void SaveShoulders(WorldChanges changes)
    {
        foreach (var p in _players.Values)
        {
            if (p.Shoulder.Empty)
                continue;
            var (form, contents) = Lying(p.Shoulder);
            var pose = OnShoulder(p, 0f);
            // Nothing falls on a ship.
            if (p.State.Frame != 0)
                pose = Frames.At(p.State.Frame, CurrentTick).ToLocal(pose with { Position = p.World + new Vector3(0f, form.Kind == ObjectKind.Log ? LogShape.Radius : Shared.Items.Lying.Of(contents, _options.Data).Size.Y / 2f, 0f) });
            changes.Objects.Add(new SavedObject(p.ShoulderId, form, pose, p.State.Frame != 0, SavedStack.From(contents, _options.Data), Island: p.State.Frame));
        }
    }
}
