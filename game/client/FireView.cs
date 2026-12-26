using System;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Works out what the E key would do with a campfire, and does it.</summary>
public sealed class FireView(ClientSession session, ICollisionWorld collision)
{
    private Action? _act;

    /// <summary>What E would do right now, or how the fire is doing, or nothing.</summary>
    public string Prompt { get; private set; } = "";

    public bool CanAct => _act != null;
    /// <summary>The fire in front of the player, or null.</summary>
    public RemoteObject? Fire { get; private set; }

    /// <summary>Returns whether there was anything to do.</summary>
    public bool Act()
    {
        _act?.Invoke();
        return _act != null;
    }

    /// <param name="tick">The current tick of the server.</param>
    public void Aim(in MoveState me, float yaw, double tick)
    {
        (Prompt, _act, Fire) = ("", null, null);
        if (session.Data.Fires is not { } rules || me.Swimming || me.Climbing || me.Burden != Burden.None)
            return;
        NVector3 here = session.Here;
        var forward = new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        RemoteObject? fire = null;
        float nearest = float.MaxValue;
        foreach (var o in session.Objects.Values)
        {
            if (o.Kind != ObjectKind.Campfire || !o.Resting || !FireShape.InReach(o.Latest, here)
                || collision.WallBetween(here + new NVector3(0, Drinking.EyeHeight, 0), o.Latest.Position + FireShape.Seen))
                continue;
            NVector3 to = (o.Latest.Position - here) with { Y = 0 };
            if (to.Length() < nearest && (to.Length() < 0.5f || NVector3.Dot(to, forward) > 0.6f * to.Length()))
                (fire, nearest) = (o, to.Length());
        }
        if (fire == null)
            return;
        Fire = fire;
        bool cooks = session.Data.Cooking != null && session.Vitals != null;
        float left = fire.SecondsLeft(tick);
        string burns = left <= 0f ? "The fire is out" : left < 90f ? $"The fire burns for {left:0} more seconds" : $"The fire burns for {left / 60f:0} more minutes";
        if (FuelSlot() is not (>= 0 and var slot) || session.Pack.KindIn(slot) is not { } wood)
            Prompt = burns + ". Branches and planks keep it going";
        else if (!rules.Takes((int)left, wood.BurnSeconds))
            Prompt = burns + ". It can't hold more wood";
        else
            (Prompt, _act) = ($"{burns}. E: add a {wood.Name.ToLowerInvariant()}", () => session.AddFuel(fire.Id, slot));
        if (cooks && left > 0f)
            Prompt += "\nTab: cook";
    }

    /// <summary>What is in hand if it burns, and otherwise whatever in the pack burns shortest. -1 if there is nothing.</summary>
    private int FuelSlot()
    {
        if (session.InHand is { BurnSeconds: > 0 })
            return session.Hand;
        int best = -1;
        for (int i = 0; i < session.Pack.Slots.Count; i++)
            if (session.Pack.KindIn(i) is { BurnSeconds: > 0 } kind && (best < 0 || kind.BurnSeconds < session.Pack.KindIn(best)!.BurnSeconds))
                best = i;
        return best;
    }
}
