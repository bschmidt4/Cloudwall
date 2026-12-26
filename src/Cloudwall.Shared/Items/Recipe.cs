using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>What can be made from what.</summary>
/// <param name="Index">Its place in the list. Used on the network.</param>
/// <param name="AtBench">Only beside a workbench.</param>
/// <param name="AtFire">Only beside a burning fire.</param>
public sealed record Recipe(ushort Index, ItemKind Makes, int Count, IReadOnlyList<(ItemKind Kind, int Count)> Needs, int Ticks, bool AtBench, bool AtFire = false)
{
    /// <summary>Players find out about a recipe once they have held everything it needs.</summary>
    public bool KnownTo(IReadOnlySet<ushort> held) => Needs.All(n => held.Contains(n.Kind.Index));
}

/// <summary>Rules for making and repairing things that the server and clients share.</summary>
public static class Crafting
{
    public const int MostAtOnce = 99;
    public const int RepairTicks = 3 * SimConfig.TickRate;
    /// <summary>How close to a bench logs and carts must be for their wood to be used there.</summary>
    public const float SupplyReach = 5f;

    /// <summary>Half of what making it takes, by how worn it is. Empty if it can't be repaired.</summary>
    public static IReadOnlyList<(ItemKind Kind, int Count)> RepairCost(GameData data, in ItemStack tool)
    {
        if (tool.Empty)
            return [];
        var kind = data.KindOf(tool);
        if (tool.Wear == 0 || kind.Uses == 0 || data.RecipeFor(kind) is not { } recipe)
            return [];
        int wear = tool.Wear, whole = 2 * kind.Uses;
        return [.. recipe.Needs.Where(n => !n.Kind.Large).Select(n => (n.Kind, (n.Count * wear + whole - 1) / whole))];
    }
}

/// <summary>Why making something stopped or could not begin.</summary>
public enum CraftProblem : byte
{
    None, NoBench, HandsFull, Materials, NoRoom, NoFire,
    /// <summary>They put away the gun that they were loading, or left the cannon.</summary>
    Interrupted,
}

/// <summary>What a player is making, cooking or repairing.</summary>
/// <param name="Recipe">Null when cooking or repairing.</param>
/// <param name="Item">What will come of it.</param>
/// <param name="Left">How many times it is still to be made, with the one in progress.</param>
public readonly record struct MakingInfo(Recipe? Recipe, ushort Item, int Left, int Ticks);
