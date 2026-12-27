using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Works out what the E and X keys would do with a campfire and what cooks on it, and does it.</summary>
public sealed class FireView(ClientSession session, ICollisionWorld collision)
{
    private Action? _act, _other;
    /// <summary>Until when a pot that just became empty stays where it is.</summary>
    private double _emptied;

    /// <summary>What E and X would do right now, and how the fire and the food on it are doing, or nothing.</summary>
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

    /// <summary>The same for taking something off.</summary>
    public bool ActOther()
    {
        _other?.Invoke();
        return _other != null;
    }

    /// <summary>Whether a burning fire is within reach, wherever they look. Some things are made at one.</summary>
    public bool Burns(double tick) => session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire && o.Resting && o.SecondsLeft(tick) > 0f && FireShape.InReach(o.Latest, session.Here)
        && !collision.WallBetween(session.Here + new NVector3(0, Drinking.EyeHeight, 0), o.Latest.Position + FireShape.Seen));

    /// <param name="tick">The current tick of the server.</param>
    public void Aim(in MoveState me, float yaw, double tick)
    {
        (Prompt, _act, _other, Fire) = ("", null, null, null);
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
        float left = fire.SecondsLeft(tick);
        string burns = left <= 0f ? "The fire is out" : left < 90f ? $"The fire burns for {left:0} more seconds" : $"The fire burns for {left / 60f:0} more minutes";
        bool cooks = session.Data.Cooking != null && session.Vitals != null && !fire.Belongs;
        if (cooks && fire.Pot is { } pot && session.Data.Items[pot.Vessel] is { Vessel: { } vessel } what)
        {
            Cook(fire, pot, what, vessel, tick);
            // What is in hand decides, so nobody burns their planks by mistake while they cook.
            if (_act == null && session.InHand is { BurnSeconds: > 0 } fuel && rules.Takes((int)left, fuel.BurnSeconds) && session.Hand is var hand)
                Say($"E: add a {fuel.Name.ToLowerInvariant()}", () => session.AddFuel(fire.Id, hand));
            Prompt = (left < 90f ? burns + "\n" : "") + Prompt;
            return;
        }
        if (cooks && session.InHand is { Vessel: not null } brought && session.Hand is var held)
        {
            Prompt = burns + "\n";
            Say($"E: put the {brought.Name.ToLowerInvariant()} on the fire", () => session.PutOn(fire.Id, held));
            return;
        }
        if (FuelSlot() is not (>= 0 and var slot) || session.Pack.KindIn(slot) is not { } wood)
            Prompt = burns + ". Branches and planks keep it going";
        else if (!rules.Takes((int)left, wood.BurnSeconds))
            Prompt = burns + ". It can't hold more wood";
        else
            (Prompt, _act) = ($"{burns}. E: add a {wood.Name.ToLowerInvariant()}", () => session.AddFuel(fire.Id, slot));
        if (cooks && left > 0f && (FoodInHand || session.Pack.Slots.Any(s => !s.Empty && session.Data.Items[s.Item].Vessel != null)))
            Prompt += "\nTake a pot or pan in hand to put it on";
    }

    private bool FoodInHand => session.InHand?.Cook != null;

    private void Say(string what, Action act)
    {
        Prompt += (Prompt == "" || Prompt.EndsWith('\n') ? "" : "\n") + what;
        _act = act;
    }

    private void Cook(RemoteObject fire, PotView pot, ItemKind what, VesselKind vessel, double tick)
    {
        string name = what.Name.ToLowerInvariant();
        int slot = session.Hand;
        if (!pot.Ready.Empty)
            Prompt = $"{session.Data.NameOf(pot.Ready)}, enough for {pot.Ready.Count} more";
        else if (pot.In.Count == 0)
            Prompt = $"{what.Name}{(pot.Sips > 0 ? " with water" : ", empty")}";
        else
        {
            var foods = pot.In.GroupBy(i => i.Item).Select(g => $"{(g.Count() > 1 ? g.Count() + " " : "")}{session.Data.Items[g.Key].Cook?.As}");
            Prompt = $"In the {name}: {string.Join(", ", foods)}{(vessel.Sips > 0 && pot.Sips == 0 ? ". There is no water in it" : "")}\n{string.Join(" ", new[] { Looks(pot.In), Smells(pot.Smell) }.Where(s => s != ""))}".TrimEnd('\n');
        }
        if (pot.Ready.Empty && session.InHand is { } hand)
        {
            if (hand.Cook != null)
            {
                if (pot.In.Count < vessel.Most)
                    Say($"E: throw in {hand.Name.ToLowerInvariant()}", () => session.PutOn(fire.Id, slot));
                else
                    Prompt += "\nNothing more fits in";
            }
            else if (hand.Holds > 0 && pot.Sips < vessel.Sips && session.Pack.Slots[slot].Wear < hand.Holds)
                Say("E: pour in some water", () => session.PutOn(fire.Id, slot));
        }
        // With a hammer, X is for taking the fire apart.
        if (session.InHand?.Tool == ToolKind.Hammer)
            return;
        Prompt += !pot.Ready.Empty ? "\nX: take a portion" : pot.In.Count > 0 ? "\nX: serve it as it is now" : $"\nX: take the {name}";
        _other = () => session.TakeOff(fire.Id);
        // Two quick presses must not serve the last portion and then take the pot as well.
        if (pot.In.Count > 0 || !pot.Ready.Empty)
            _emptied = tick + 20.0;
        else if (tick < _emptied)
            _other = () => { };
    }

    private static string Looks(IReadOnlyList<(ushort Item, Stage Stage)> foods) =>
        foods.Any(f => f.Stage == Stage.Burnt) ? "Something in it is burnt." : foods.Any(f => f.Stage == Stage.Dark) ? "Something in it is getting too dark."
        : foods.All(f => f.Stage == Stage.Done) ? "It all looks done." : foods.Any(f => f.Stage == Stage.Done) ? "Some of it looks done." : "";

    private static string Smells(Smell smell) => smell switch
    {
        Smell.Foul => "It smells foul.", Smell.Plain => "It smells of nothing much.", Smell.Good => "It smells good.", Smell.Wonderful => "It smells wonderful!", Smell.Burnt => "It smells burnt.", _ => "",
    };

    /// <summary>Such as "filling, and a bit to drink. Makes you strong for a while". Exact numbers are only for raw food, which is always the same.</summary>
    public static string Describe(in Meal meal)
    {
        var parts = new List<string>();
        if (meal.Main == 0 && meal.Effect == Effect.None)
        {
            if (meal.Food > 0)
                parts.Add($"{meal.Food} food");
            if (meal.Water > 0)
                parts.Add($"{meal.Water} water");
            return string.Join(", ", parts);
        }
        parts.Add(meal.Food switch { < 6 => "hardly a bite", < 15 => "a snack", < 30 => "a small meal", < 50 => "a good meal", _ => "a feast" });
        if (meal.Water >= 8)
            parts.Add(meal.Water < 25 ? "a bit to drink" : "a lot to drink");
        string how = meal.Strength switch { 1 => "slightly ", 3 => "very ", _ => "" };
        return string.Join(", ", parts) + (meal.Effect == Effect.None ? "" : $", {how}{Word(meal.Effect)} for {(meal.Minutes < 5 ? "a few minutes" : meal.Minutes < 12 ? "a while" : "a long while")}");
    }

    public static string Word(Effect effect) => effect switch { Effect.Queasy => "sickening", Effect.Strong => "strengthening", Effect.Sturdy => "toughening", Effect.Breathing => "good against poison air", _ => effect.ToString().ToLowerInvariant() };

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
