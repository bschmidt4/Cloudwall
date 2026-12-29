namespace Cloudwall.Shared.Items;

/// <summary>What is better about a relic than about other things of its kind. Saved by name, so never rename one.</summary>
[Flags]
public enum Trait : byte { None = 0, Sharp = 1, Taut = 2, Tough = 4, Soaring = 8, Quick = 16, Warm = 32, Light = 64, Lasting = 128 }

/// <summary>How much better each trait makes something, as a part of what it is without. Warmth is added instead.</summary>
/// <param name="Second">How often a relic has two of them.</param>
public sealed record TraitRules(float Sharp, float Taut, float Tough, float Soaring, float Quick, float Warm, float Light, float Lasting, float Second)
{
    /// <summary>How much of every blow a single thing can take away at most.</summary>
    public const float MostArmor = 0.6f;

    public string? Problem => Sharp is not (> 0f and <= 2f) || Taut is not (> 0f and <= 2f) || Tough is not (> 0f and <= 2f) || Lasting is not (> 0f and <= 10f) ? "sharp, taut and tough must be more than 0 and at most 2, and lasting at most 10"
        : Soaring is not (> 0f and <= 1f) || Warm is not (> 0f and <= 3f) ? "soaring must be more than 0 and at most 1, and warm at most 3"
        : Quick is not (> 0f and <= 0.5f) || Light is not (> 0f and <= 0.9f) ? "quick must be more than 0 and at most 0.5, and light at most 0.9"
        : Second is not (>= 0f and <= 1f) ? "second must be 0 to 1" : null;

    /// <summary>The traits that would do something for an item.</summary>
    public static IReadOnlyList<Trait> For(ItemKind kind)
    {
        if (kind.Stack != 1 || kind.Large || kind.Found)
            return [];
        var all = new List<Trait>();
        void If(bool suits, Trait trait)
        {
            if (suits)
                all.Add(trait);
        }
        If(kind.Weapon != null, Trait.Sharp);
        If(kind.Bow != null, Trait.Taut);
        If(kind.Armor > 0f, Trait.Tough);
        If(kind.Glide > 0f, Trait.Soaring);
        If(kind.Weapon != null || kind.Bow != null, Trait.Quick);
        If(kind.Worn is WornOn.Head or WornOn.Body or WornOn.Back, Trait.Warm);
        // Halving next to nothing helps nobody.
        If(kind.Grams >= 1500, Trait.Light);
        If(kind.Uses > 0, Trait.Lasting);
        return all;
    }

    /// <summary>What a relic is like. Traits that don't suit it do nothing.</summary>
    public ItemKind Improve(ItemKind kind, Trait traits)
    {
        var suits = For(kind).Where(t => (traits & t) != 0).ToList();
        var better = kind;
        foreach (var trait in suits)
            better = trait switch
            {
                Trait.Sharp => better with { Weapon = better.Weapon! with { Damage = (int)MathF.Round(better.Weapon.Damage * (1f + Sharp)) } },
                Trait.Taut => better with { Bow = better.Bow! with { Damage = (int)MathF.Round(better.Bow.Damage * (1f + Taut)) } },
                Trait.Tough => better with { Armor = MathF.Min(MostArmor, better.Armor * (1f + Tough)) },
                Trait.Soaring => better with { Glide = MathF.Min(20f, better.Glide * (1f + Soaring)) },
                Trait.Quick when better.Weapon is { } weapon => better with { Weapon = weapon with { Seconds = MathF.Max(0.2f, weapon.Seconds * (1f - Quick)) } },
                Trait.Quick => better with { Bow = better.Bow! with { Seconds = MathF.Max(0.3f, better.Bow.Seconds * (1f - Quick)) } },
                Trait.Warm => better with { Warmth = better.Warmth + Warm },
                Trait.Light => better with { Grams = (int)MathF.Round(better.Grams * (1f - Light)) },
                _ => better with { Uses = (int)MathF.Min(ushort.MaxValue, MathF.Round(better.Uses * (1f + Lasting))) },
            };
        return suits.Count == 0 ? kind : better with { Name = $"{string.Join(", ", suits.Select((t, i) => i == 0 ? $"{t}" : $"{t}".ToLowerInvariant()))} {char.ToLowerInvariant(kind.Name[0])}{kind.Name[1..]}" };
    }
}
