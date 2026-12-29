using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Works out what the E key would do with logs and carts, and does it.</summary>
public sealed class HaulView(ClientSession session, FlyerField? flyers = null, StallField? stalls = null)
{
    private const float LiftReach = 1.8f, CartReach = 1.4f;

    /// <summary>From a horse or the water, things are a little further away.</summary>
    private const float MountReach = 1.6f;

    private Action? _act, _other;

    /// <summary>What E would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";

    public bool CanAct => _act != null;

    /// <summary>What X would do. Returns whether there was anything to do.</summary>
    public bool ActOther()
    {
        _other?.Invoke();
        return _other != null;
    }

    /// <summary>The log or cart that E would do something with, if there is one.</summary>
    public RemoteObject? Item { get; private set; }

    /// <summary>Returns whether there was anything to do.</summary>
    public bool Act()
    {
        _act?.Invoke();
        return _act != null;
    }

    /// <param name="tick">The moment at which others are shown.</param>
    public void Aim(in MoveState me, float yaw, double tick)
    {
        (Prompt, _act, _other, Item) = ("", null, null, null);
        if (me.Burden == Burden.Helm)
        {
            var ship = session.StateOf(me.Frame);
            // Where there is nothing to tie it to, the server says so.
            (Prompt, _act, _other) = ("E: let go of the helm", session.PutDown, session.TieShip);
            if (ship.Tied || ship.Shore)
                Prompt += ship.Tied ? "\nX: untie the ship" : "\nX: tie up the ship here";
            return;
        }
        if (me.Burden == Burden.Flyer)
        {
            if (me.Buck == 0)
                (Prompt, _act) = (me.Grounded ? "E: get off" : "E: jump off", session.PutDown);
            return;
        }
        if (flyers is { InReach: { } wild })
        {
            (Prompt, _act) = (flyers.Prompt, () => session.Grab(wild));
            return;
        }
        // Traders on islands. On land, others can be nearer.
        if (me.Frame != 0 && stalls is { Prompt: not "" })
        {
            (Prompt, _act, _other) = (stalls.Prompt, stalls.Act, stalls.Other);
            return;
        }
        if (me.Frame != 0 && !me.Climbing)
            Waiting(me, new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw)));
        if (Prompt == "")
            Prompt = flyers?.Prompt ?? "";
        // On islands as well, or whoever steps onto one with something on their shoulder could never put it down.
        if (me.Frame != 0 && _act == null && !me.Climbing)
        {
            string flyer = Prompt;
            Carts(me, session.Here + new NVector3(0, 0.9f, 0), session.Here, new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw)));
            if (Prompt == "")
                Prompt = flyer;
            return;
        }
        if (me.Frame != 0 || me.Climbing)
            return;
        if (me.Burden.Rides())
        {
            Riding(me);
            return;
        }
        var forward = new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        NVector3 feet = me.Position, chest = feet + new NVector3(0, 0.9f, 0);
        if (me.Burden == Burden.Cart)
        {
            (Prompt, _act) = ($"E: let go of the {(session.Objects.GetValueOrDefault(me.Cart)?.Kind == ObjectKind.Cannon ? "cannon" : "cart")}", session.PutDown);
            return;
        }

        if (Traders(me, forward, tick) || Mounts(me, chest, forward, tick) || Animals(me, forward, tick) || me.Swimming)
            return;
        string wildOne = Prompt;
        Prompt = "";
        Carts(me, chest, feet, forward);
        if (Prompt == "")
            Prompt = _hint != "" ? _hint : wildOne;
    }

    /// <summary>Tame flyers on an island, which are the only things there that someone can get on.</summary>
    private void Waiting(in MoveState me, NVector3 forward)
    {
        if (me.Burden != Burden.None || !me.Grounded)
            return;
        float nearest = MountReach;
        NVector3 feet = session.Here;
        foreach (var o in session.Objects.Values)
            if (o.Kind == ObjectKind.Flyer && o.Frame == me.Frame && o.Resting && o.Form.DistanceOutside(o.Latest, feet + new NVector3(0, 0.9f, 0)) is var distance && distance < nearest
                && o.Latest.Position - feet is var to && NVector3.Dot(to, forward) > 0.2f * new NVector3(to.X, 0, to.Z).Length() - 0.3f)
                (nearest, Prompt, _act, Item) = (distance, $"E: get on {o.Form.Flyer.Name}", () => session.Mount(o.Id), o);
    }

    private void Carts(in MoveState me, NVector3 chest, NVector3 feet, NVector3 forward)
    {

        RemoteObject? cart = null;
        float nearest = CartReach;
        foreach (var o in session.Objects.Values)
        {
            if (me.Frame != 0 || !(o.Kind == ObjectKind.Cart || o.Kind == ObjectKind.Cannon && me.Burden != Burden.Shoulder) || NVector3.DistanceSquared(o.Latest.Position, feet) > 40f)
                continue;
            float distance = CartShape.AtShafts(o.Latest, feet, 0f) ? 0.8f : CartShape.DistanceTo(o.Latest, chest);
            NVector3 to = o.Latest.Position - feet;
            to.Y = 0;
            if (distance < nearest && NVector3.Dot(to, forward) > 0.3f * to.Length())
                (cart, nearest) = (o, distance);
        }
        bool cannon = cart?.Kind == ObjectKind.Cannon;
        int inside = 0;
        foreach (var stack in cart?.Cargo ?? [])
            inside += stack.Count;
        int holds = session.Data.Hauling.CartHolds;

        if (me.Burden == Burden.Shoulder)
        {
            string what = session.Shoulder != null ? NameOf(session.OnShoulder) : "it";
            if (cart != null && inside < holds)
                (Prompt, _act) = ($"E: put {what} in the cart ({inside} of {holds})", () => session.LoadCart(cart.Id));
            else
                (Prompt, _act) = (cart != null ? $"The cart is full. E: put {what} down" : $"E: put {what} down", session.PutDown);
            return;
        }
        RemoteObject? item = null;
        float nearestItem = LiftReach;
        foreach (var o in session.Objects.Values)
            if (o.Resting && IsLarge(o) && NVector3.DistanceSquared(o.Latest.Position, feet) < 16f
                && o.Form.InFront(o.Latest, feet, forward) is { } distance && distance < nearestItem)
                (item, nearestItem) = (o, distance);
        // Whichever is nearer, so that logs beside a cart can still be reached.
        if (item != null && (cart == null || nearestItem < nearest || ((cannon || inside == 0) && !CartShape.AtShafts(cart.Latest, feet, 0f))))
        {
            (Prompt, _act) = (item.Kind == ObjectKind.Log ? "E: lift the log onto your shoulder" : $"E: lift {NameOf(item.Items)}", () => session.Lift(item.Id));
            Item = item;
            return;
        }
        if (cart != null)
        {
            bool atShafts = cart.Resting && CartShape.AtShafts(cart.Latest, feet, 0f);
            if (atShafts)
                (Prompt, _act) = ($"E: pull the {(cannon ? "cannon" : "cart")}", () => session.Pull(cart.Id));
            else if (cannon)
                Prompt = "Stand at the end of its shafts to pull the cannon";
            else if (inside > 0 && cart.Cargo[^1].Item is var last)
                (Prompt, _act) = ($"E: take {NameOf(last)} out of the cart ({inside} of {holds})", () => session.UnloadCart(cart.Id, last));
            else
                Prompt = "An empty cart. Stand at the end of its shafts to pull it";
            Item = _act != null ? cart : null;
        }
    }

    private void Riding(in MoveState me)
    {
        if (me.Burden == Burden.Team)
        {
            (Prompt, _act) = ($"E: unhitch the {(session.Objects.GetValueOrDefault(me.Cart)?.Kind == ObjectKind.Cannon ? "cannon" : "cart")}", session.PutDown);
            return;
        }
        if (me.Burden == Burden.Horse && me.Grounded)
            foreach (var o in session.Objects.Values)
                if (o.Form.Wheeled && o.Resting && NVector3.DistanceSquared(o.Latest.Position, me.Position) < 40f && CartShape.AtShafts(o.Latest, me.Position, CartShape.HitchSlack))
                {
                    (Prompt, _act, _other, Item) = ($"E: hitch your horse to the {(o.Kind == ObjectKind.Cannon ? "cannon" : "cart")}\nX: get off the horse", () => session.Pull(o.Id), session.PutDown, o);
                    return;
                }
        (Prompt, _act) = (me.Burden == Burden.Horse ? "E: get off the horse" : me.Burden == Burden.Boat && me.Boat == BoatKind.Raft ? "E: get off the raft" : "E: get out of the boat", session.PutDown);
    }

    /// <summary>Horses that trust people, and boats, with or without someone in them.</summary>
    private bool Mounts(in MoveState me, NVector3 chest, NVector3 forward, double tick)
    {
        NVector3 feet = me.Position;
        bool Before(NVector3 at) => at - feet is var to && NVector3.Dot(to, forward) > 0.2f * new NVector3(to.X, 0, to.Z).Length() - 0.3f;
        RemoteObject? best = null;
        float nearest = MountReach;
        foreach (var o in session.Objects.Values)
            if (o.Form.Rideable && o.Frame == 0 && o.Resting && (o.Kind == ObjectKind.Boat || me.Burden == Burden.None) && NVector3.DistanceSquared(o.Latest.Position, feet) < 25f
                && o.Form.DistanceOutside(o.Latest, chest) is var distance && distance < nearest && Before(o.Latest.Position))
                (best, nearest) = (o, distance);
        if (me.Burden == Burden.Shoulder)
        {
            int full = best?.Cargo.Sum(c => c.Count) ?? 0, room = best == null ? 0 : session.Data.Hauling.HoldsOf(best.Form);
            if (best == null || full >= room)
                return false;
            (Prompt, _act, Item) = ($"E: put {(session.Shoulder != null ? NameOf(session.OnShoulder) : "it")} {(best.Form.Boat == BoatKind.Raft ? "on" : "in")} the {Called(best.Form)} ({full} of {room})", () => session.LoadCart(best.Id), best);
            return true;
        }
        // The server lets nobody on who is in the air.
        if (me.Burden != Burden.None || !(me.Grounded || me.Swimming))
            return false;
        foreach (var (id, them) in session.Entities)
        {
            if (them.Rides is not { Form.Kind: ObjectKind.Boat, Driver: 0 } || them.Sample(tick) is not { Frame: 0 } at || session.Entities.Values.Count(e => e.Rides?.Driver == id) >= them.Rides.Value.Form.Hull.Seats.Length
                || them.Rides.Value.Form.DistanceOutside(MountShape.Pose(at.Position, at.Facing), chest) is var distance && distance >= nearest || !Before(at.Position))
                continue;
            (Prompt, _act) = ($"E: get {(them.Rides.Value.Form.Boat == BoatKind.Raft ? "onto" : "into")} {(them.Name == "" ? "their" : them.Name + "'s")} {Called(them.Rides.Value.Form)}", () => session.Board(id));
            return true;
        }
        if (best == null)
            return false;
        Item = best;
        _act = () => session.Mount(best.Id);
        if (best.Kind != ObjectKind.Boat)
        {
            Prompt = best.Kind == ObjectKind.Flyer ? $"E: get on {best.Form.Flyer.Name}" : "E: get on the horse";
            return true;
        }
        Prompt = $"E: get {(best.Form.Boat == BoatKind.Raft ? "onto" : "into")} the {Called(best.Form)}";
        if (me.Swimming)
            return true;
        if (best.Cargo.Length == 0)
            (Prompt, _other) = (Prompt + "\nX: lift it onto your shoulder", () => session.Lift(best.Id));
        else if (best.Cargo[^1].Item is var last)
            (Prompt, _other) = (Prompt + $"\nX: take {NameOf(last)} out ({best.Cargo.Sum(c => c.Count)} of {session.Data.Hauling.HoldsOf(best.Form)})", () => session.UnloadCart(best.Id, last));
        return true;
    }

    private static string Called(in ObjectForm boat) => boat.Boat.ToString().ToLowerInvariant();

    /// <summary>Whether there is a trader to talk to.</summary>
    private bool Traders(in MoveState me, NVector3 forward, double tick)
    {
        if (session.Terrain is not { } ground)
            return false;
        if (stalls is { Prompt: not "" })
        {
            (Prompt, _act, _other) = (stalls.Prompt, stalls.Act, stalls.Other);
            return true;
        }
        float nearest = TradeRules.Reach - 0.3f;
        foreach (var c in session.Creatures.Values)
            if (c is { Kind: CreatureKind.Trader, Looks: Caravan } && !session.Shops.ContainsKey(c.Id) && c.Frame == me.Frame && c.PositionAt(tick, ground) - me.Position is var to && to.Length() < nearest && NVector3.Dot(to, forward) > 0.4f * to.Length())
                (nearest, Prompt, _act) = (to.Length(), "E: trade", () => session.Talk(c.Id));
        return _act != null;
    }

    /// <summary>What to say about a wild horse further away, if there is nothing else to do here.</summary>
    private string _hint = "";

    /// <summary>Wild animals that can get used to people. Returns whether one can be fed right now.</summary>
    private bool Animals(in MoveState me, NVector3 forward, double tick)
    {
        _hint = "";
        if (me.Burden != Burden.None || me.Swimming || session.Terrain is not { } ground || session.Data.Animals is not { } animals)
            return false;
        float nearest = TameRules.Sees;
        foreach (var c in session.Creatures.Values)
        {
            if (c.Frame != 0 || animals.Kinds.FirstOrDefault(k => k.Kind == c.Kind)?.Tame is not { } tame)
                continue;
            NVector3 to = c.PositionAt(tick, ground) - me.Position;
            float distance = to.Length();
            if (distance > nearest || NVector3.Dot(to, forward) < 0.7f * distance)
                continue;
            nearest = distance;
            bool offers = session.InHand is { } food && tame.Eats.Contains(food);
            if (offers && distance < TameRules.Reach - 0.3f)
                (_hint, _act) = ($"E: feed {NameOf(session.InHand!.Index)} to the horse", () => session.Feed(c.Id));
            else
                (_act, _hint) = (null, offers ? "Walk up to the horse, but don't run" : $"A wild horse. It would eat {string.Join(" or ", tame.Eats.Select(i => i.Name.ToLowerInvariant()))} out of your hand");
        }
        if (_act != null)
            Prompt = _hint;
        return _act != null;
    }

    private bool IsLarge(RemoteObject o) => o.Kind == ObjectKind.Log ? session.Data.Gathering != null
        : o.Kind == ObjectKind.Drop && !o.Items.Empty && session.Data.Items[o.Items.Item].Large;

    /// <summary>Whatever has a name of its own is called by it.</summary>
    private string NameOf(in ItemStack stack) => stack.Find.Rare ? session.Data.NameOf(stack) : "the " + session.Data.KindOf(stack).Name.ToLowerInvariant();
    private string NameOf(ushort item) => "the " + session.Data.Items[item].Name.ToLowerInvariant();
}
