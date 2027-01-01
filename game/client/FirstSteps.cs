using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Game.Client;

/// <summary>Tells a new player what to do next, up to the first piece of their house.</summary>
public static class FirstSteps
{
    /// <summary>What someone needs before anything else.</summary>
    private static string Urgent(ClientSession session, double tick, ICollisionWorld? walls)
    {
        if (session.Vitals is not { } me)
            return "";
        float feels = session.Weather.Feels;
        // Something that helps may already be in the pack.
        // The best of them, if it is better than what is worn there already.
        string Unworn(System.Func<ItemKind, float> helps) => session.Pack.Slots.Where(s => !s.Empty).Select(s => session.Data.KindOf(s))
            .Where(k => k.Worn != WornOn.None && helps(k) > (session.Pack.Worn[(int)k.Worn - 1] is { Empty: false } worn ? helps(session.Data.KindOf(worn)) : 0f))
            .MaxBy(helps) is { } clothes ? $"Press Tab and right-click your {clothes.Name.ToLowerInvariant()} to put it on" : "";
        if (feels < -Vitals.Pleasant && Unworn(k => k.Warmth) is { Length: > 0 } cloak)
            return cloak;
        if (feels > Vitals.Pleasant && Unworn(k => k.Shade) is { Length: > 0 } hat)
            return hat;
        if (me.Exposure is < -20f and > -50f && feels < -Vitals.Pleasant && Rained(session, tick, walls) is { Length: > 0 } cover)
            return cover;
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

    /// <summary>What to do about the rain, for someone it falls on.</summary>
    private static string Rained(ClientSession session, double tick, ICollisionWorld? walls)
    {
        var at = session.Here;
        if (!session.Weather.Wet || session.Terrain is not { } map)
            return "";
        // They stay wet for a while after finding shelter.
        var eyes = at + new System.Numerics.Vector3(0f, Drinking.EyeHeight, 0f);
        var island = session.Island;
        if (island == null && at.Y < map.StandingHeightAt(at.X, at.Z) - 1f || walls?.WallBetween(eyes, eyes + new System.Numerics.Vector3(0f, SkyState.RoofReach, 0f)) == true)
            return "";
        var region = island?.Biome ?? map.Land.BiomeAt((int)System.MathF.Floor(at.X), (int)System.MathF.Floor(at.Z));
        var sky = session.SkyOver(region, tick);
        if (sky.Falling < SkyState.Wets || session.Data.Weather?.Regions[region].Snow == true)
            return "";
        return sky.Falling > SkyState.Heavy ? "The storm makes you wet and cold. Find a roof or a cave, away from trees, which draw lightning"
            : (island != null ? island.CrownOver(session.Predicted.Position) : map.Flora.CrownOver(at)) == null ? "The rain makes you wet and cold. Stand under a tree with leaves, or a roof" : "";
    }

    /// <param name="tick">Now. See <see cref="ClientSession.ServerTick"/>.</param>
    public static string Next(ClientSession session, double tick = 0, ICollisionWorld? walls = null)
    {
        var data = session.Data;
        if (Urgent(session, tick, walls) is { Length: > 0 } urgent)
            return urgent;
        if (data.Gathering is not { } rules || data.Items.FirstOrDefault(i => i.Stands == ObjectKind.Bench) is not { } bench
            || data.RecipeFor(bench) is not { } recipe)
            return "";
        bool Knows(ItemKind kind) => session.Known.Contains(kind.Index);
        if (Knows(bench))
        {
            var foundations = data.Pieces.Where(p => p.Shape == PieceShape.Foundation).Select(p => p.Item).ToList();
            // Whoever has held a wall has come this far, also when helping with a friend's house.
            if (foundations.Count == 0 || data.Pieces.Any(p => p.OnLand && p.Shape is not (PieceShape.Foundation or PieceShape.Chest or PieceShape.Hatch or PieceShape.Bed) && Knows(p.Item)))
                return "";
            if (!foundations.Any(Knows))
                return session.Pack.CountOf(bench.Index) > 0 && !session.Objects.Values.Any(o => o.Kind == ObjectKind.Bench) && !session.God ? "Take the workbench in hand with the keys 1 to 8, and click to set it up"
                    : $"Press B to choose what to build, or make it at a workbench. A {foundations[0].Name.ToLowerInvariant()} is the first piece of a house";
            return session.Builds?.Count > 0 || session.God || foundations.Find(f => session.Pack.CountOf(f.Index) > 0) is not { } carried ? ""
                : $"Go to where you want to live, away from where new players arrive, take the {carried.Name.ToLowerInvariant()} in hand, and click to build it";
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
