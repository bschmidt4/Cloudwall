using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Game.Client;

/// <summary>Tells a new player what to do next, up to the first piece of their house.</summary>
public static class FirstSteps
{
    /// <summary>What someone needs before anything else.</summary>
    private static string Urgent(ClientSession session)
    {
        if (session.Vitals is not { } me)
            return "";
        float feels = session.Weather.Feels;
        // Something that helps may already be in the pack.
        string Unworn(System.Func<ItemKind, bool> helps) => session.Pack.Slots.Where(s => !s.Empty).Select(s => session.Data.Items[s.Item])
            .FirstOrDefault(k => helps(k) && session.Pack.Worn[(int)k.Worn - 1].Empty) is { } clothes ? $"Press Tab and right-click your {clothes.Name.ToLowerInvariant()} to put it on" : "";
        if (feels < -Vitals.Pleasant && Unworn(k => k.Warmth > 0f) is { Length: > 0 } cloak)
            return cloak;
        if (feels > Vitals.Pleasant && Unworn(k => k.Shade > 0f) is { Length: > 0 } hat)
            return hat;
        if (me.Exposure < -35f && feels < -Vitals.Pleasant)
            return session.Data.Items.FirstOrDefault(i => i.Stands == ObjectKind.Campfire) is { } fire && session.Data.RecipeFor(fire) is { } recipe
                ? $"You are freezing. Go somewhere warmer, or make a campfire from {string.Join(" and ", recipe.Needs.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}{(n.Kind.Name.EndsWith("ch") ? "es" : "s")}"))}"
                : "You are freezing. Go somewhere warmer";
        if (me.Exposure > 35f && feels > Vitals.Pleasant)
            return "It is too hot here. Look for shade or water, or go somewhere cooler";
        if (me.Water < 25f)
            return session.Pack.Slots.Any(s => !s.Empty && session.Data.Items[s.Item].Holds > s.Wear) ? "You are thirsty. Take your flask in hand and click, or right-click it in your pack"
                : "You are thirsty. Press E beside a river or lake to drink";
        if (me.Food < 25f)
            return session.Pack.Slots.Any(s => !s.Empty && session.Data.FoodOf(s).Food > 0) ? "You are hungry. Take food in hand and click, or right-click it in your pack"
                : "You are hungry. Look for berries, mushrooms and roots, hunt, or fish";
        return "";
    }

    public static string Next(ClientSession session)
    {
        var data = session.Data;
        if (Urgent(session) is { Length: > 0 } urgent)
            return urgent;
        if (data.Gathering is not { } rules || data.Items.FirstOrDefault(i => i.Stands == ObjectKind.Bench) is not { } bench
            || data.RecipeFor(bench) is not { } recipe)
            return "";
        bool Knows(ItemKind kind) => session.Known.Contains(kind.Index);
        if (Knows(bench))
        {
            var foundations = data.Pieces.Where(p => p.Shape == PieceShape.Foundation).Select(p => p.Item).ToList();
            // Whoever has held a wall has come this far, also when helping with a friend's house.
            if (foundations.Count == 0 || data.Pieces.Any(p => p.Shape is not (PieceShape.Foundation or PieceShape.Chest or PieceShape.Hatch) && Knows(p.Item)))
                return "";
            if (!foundations.Any(Knows))
                return $"Stand at a workbench and press E. A {foundations[0].Name.ToLowerInvariant()} is the first piece of a house";
            return session.Builds?.Count > 0 || foundations.Find(f => f.Index == session.Shoulder) is not { } carried ? ""
                : $"Carry the {carried.Name.ToLowerInvariant()} to where you want to live, away from where new players arrive, and click to build it";
        }
        string Missing(Recipe r) => string.Join(" and ", r.Needs.Select(n => (n.Kind, Left: n.Count - session.Pack.CountOf(n.Kind.Index))).Where(n => n.Left > 0)
            .Select(n => $"{n.Left} more {n.Kind.Name.ToLowerInvariant()}{(n.Left > 1 ? n.Kind.Name.EndsWith("ch") ? "es" : "s" : "")}"));
        bool hasAxe = session.Pack.Slots.Any(s => !s.Empty && data.Items[s.Item].Tool == ToolKind.Axe);
        if (!hasAxe && data.Recipes.FirstOrDefault(r => r.Makes.Tool == ToolKind.Axe) is { } axe)
            return Missing(axe) is { Length: > 0 } wanted ? $"Look for branches and stones on the ground, and press E to pick them up. For an axe you need {wanted}"
                : "Press Tab and make a stone axe";
        if (Knows(rules.Plank))
        {
            if (Missing(recipe) is not { Length: > 0 } left)
                return "Press Tab and make a workbench";
            bool planks = recipe.Needs.Any(n => n.Kind == rules.Plank && session.Pack.CountOf(n.Kind.Index) < n.Count);
            return $"For a workbench you need {left}. " + (planks ? "Cut logs into planks with your axe" : "Felled trees leave branches, and more lie on the ground");
        }
        return session.InHand?.Tool != ToolKind.Axe ? "Take the axe in hand with the keys 1 to 8"
            : "Hold the left button to chop down a tree. Cut the trunk into logs, then keep chopping a log to get planks";
    }
}
