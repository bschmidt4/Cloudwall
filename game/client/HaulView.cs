using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Works out what the E key would do with logs and carts, and does it.</summary>
public sealed class HaulView(ClientSession session)
{
    private const float LiftReach = 1.8f, CartReach = 1.4f;

    private Action? _act;

    /// <summary>What E would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";

    public bool CanAct => _act != null;

    /// <summary>The log or cart that E would do something with, if there is one.</summary>
    public RemoteObject? Item { get; private set; }

    /// <summary>Returns whether there was anything to do.</summary>
    public bool Act()
    {
        _act?.Invoke();
        return _act != null;
    }

    public void Aim(in MoveState me, float yaw)
    {
        (Prompt, _act, Item) = ("", null, null);
        if (me.Frame != 0 || me.Swimming || me.Climbing)
            return;
        var forward = new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        NVector3 feet = me.Position, chest = feet + new NVector3(0, 0.9f, 0);
        if (me.Burden == Burden.Cart)
        {
            (Prompt, _act) = ($"E: let go of the {(session.Objects.GetValueOrDefault(me.Cart)?.Kind == ObjectKind.Cannon ? "cannon" : "cart")}", session.PutDown);
            return;
        }

        RemoteObject? cart = null;
        float nearest = CartReach;
        foreach (var o in session.Objects.Values)
        {
            if (!(o.Kind == ObjectKind.Cart || o.Kind == ObjectKind.Cannon && me.Burden != Burden.Shoulder) || NVector3.DistanceSquared(o.Latest.Position, feet) > 40f)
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
            string what = session.Shoulder is { } carried ? NameOf(carried) : "it";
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
            (Prompt, _act) = (item.Kind == ObjectKind.Log ? "E: lift the log onto your shoulder" : $"E: lift {NameOf(item.Items.Item)}", () => session.Lift(item.Id));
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

    private bool IsLarge(RemoteObject o) => o.Kind == ObjectKind.Log ? session.Data.Gathering != null
        : o.Kind == ObjectKind.Drop && !o.Items.Empty && session.Data.Items[o.Items.Item].Large;

    private string NameOf(ushort item) => "the " + session.Data.Items[item].Name.ToLowerInvariant();
}
