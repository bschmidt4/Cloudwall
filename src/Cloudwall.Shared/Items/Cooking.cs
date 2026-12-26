using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>What a cooked meal does to whoever eats it, for some minutes.</summary>
public enum Effect : byte
{
    None,
    /// <summary>The cold is easier to bear.</summary>
    Warming,
    /// <summary>The heat is easier to bear.</summary>
    Cooling,
    /// <summary>Stamina comes back faster.</summary>
    Tireless,
    /// <summary>Health comes back faster.</summary>
    Healing,
    /// <summary>Poison air does nothing.</summary>
    Breathing,
}

/// <summary>What eating something gives. Every cooked meal is different, so each carries its own.</summary>
/// <param name="Dish">One more than the place of the dish in the list, or 0 if this mix has no name.</param>
public readonly record struct Meal(byte Dish, byte Food, byte Water, Effect Effect = Effect.None, byte Minutes = 0)
{
    public bool Edible => Food > 0 || Water > 0;
}

/// <summary>A mix that has a name.</summary>
/// <param name="Index">Its place in the list. Used on the network, but never in saves.</param>
/// <param name="Id">Never changes. Used in saves.</param>
/// <param name="Of">What goes in. How much of each doesn't matter.</param>
/// <param name="Effect">What it does even if its ingredients would not.</param>
public sealed record Dish(byte Index, string Id, string Name, IReadOnlyList<ItemKind> Of, Effect Effect, uint Color);

/// <summary>How cooking works.</summary>
/// <param name="Makes">The item that every meal is.</param>
/// <param name="Most">How many ingredients go into one meal.</param>
/// <param name="Better">How much more a cooked meal fills than its ingredients would raw.</param>
/// <param name="NamedBetter">How much more again, for a dish of several ingredients.</param>
/// <param name="MinutesEach">How long an effect lasts for each ingredient that adds to it.</param>
/// <param name="Warms">How much of the cold a warming meal takes away, in the numbers of the climate.</param>
/// <param name="Cools">How much of the heat a cooling one does.</param>
/// <param name="Heals">How many times faster health comes back after a healing one.</param>
public sealed record CookRules(ItemKind Makes, int Most, int Ticks, float Better, float NamedBetter, int MinutesEach, int MostMinutes,
    float Warms, float Cools, float Heals, IReadOnlyList<Dish> Dishes)
{
    /// <summary>The dish with exactly these ingredients, or null.</summary>
    public Dish? DishOf(IReadOnlyCollection<ItemKind> pot)
    {
        var kinds = pot.ToHashSet();
        return Dishes.FirstOrDefault(d => kinds.SetEquals(d.Of));
    }

    /// <summary>What comes of these ingredients.</summary>
    public Meal Cook(IReadOnlyCollection<ItemKind> pot)
    {
        var dish = DishOf(pot);
        float better = Better * (dish is { Of.Count: > 1 } ? NamedBetter : 1f);
        byte Cooked(Func<ItemKind, int> what) => (byte)Math.Clamp(MathF.Round(pot.Sum(what) * better), 0f, Vitals.Full);
        var (effect, adding) = (dish?.Effect ?? Effect.None, pot.Count);
        // A seasoning brings out what the other ingredients have in them, unless they work against each other.
        if (effect == Effect.None && pot.Any(i => i.Seasoning) && pot.Select(i => i.Effect).Where(e => e != Effect.None).Distinct().ToList() is [var only])
            (effect, adding) = (only, pot.Count(i => i.Seasoning || i.Effect == only));
        int minutes = effect == Effect.None ? 0 : Math.Min(MostMinutes, MinutesEach * adding);
        return new Meal((byte)(dish == null ? 0 : dish.Index + 1), Cooked(i => i.Food), Cooked(i => i.Water), effect, (byte)minutes);
    }

    /// <summary>How much an effect changes what the weather feels like: above 0 against the cold, below 0 against the heat.</summary>
    public float Eases(Effect effect) => effect switch { Effect.Warming => Warms, Effect.Cooling => -Cools, _ => 0f };

    /// <summary>How many times faster than usual someone heals.</summary>
    public float Hastens(Effect effect) => effect == Effect.Healing ? Heals : 1f;
}
