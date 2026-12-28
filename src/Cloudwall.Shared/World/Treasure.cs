using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.World;

/// <param name="Chance">Compared with that of everything else in the same table.</param>
/// <param name="Traits">What could be better about it, or nothing if it is not a relic.</param>
/// <param name="Find">How rare it is, for finds.</param>
public sealed record Loot(ItemKind Item, int Least, int Most, float Chance, IReadOnlyList<Trait> Traits, FindGrade Find = FindGrade.None);

/// <summary>What can be in one kind of chest.</summary>
/// <param name="Picks">How many different things are in each.</param>
/// <param name="Second">How often a relic has two traits.</param>
public sealed record LootTable(int Picks, IReadOnlyList<Loot> Of, float Second)
{
    /// <param name="style">How finds are made there. Without one each has a style of its own.</param>
    /// <param name="strange">Whether those may look like nothing on land.</param>
    public ItemStack[] Fill(ref Dice dice, Craftwork? style = null, bool strange = false)
    {
        var left = Of.ToList();
        var stacks = new List<ItemStack>();
        for (int i = 0; i < Picks && left.Count > 0; i++)
        {
            float roll = dice.Between(0f, left.Sum(l => l.Chance));
            var pick = left.Find(l => (roll -= l.Chance) < 0f) ?? left[^1];
            // One chest never holds two of a kind, however rare.
            left.RemoveAll(l => l.Item == pick.Item);
            stacks.Add(GameData.New(pick.Item, pick.Least + dice.Next(pick.Most - pick.Least + 1)) with
            {
                Traits = TraitsFor(pick, ref dice), Find = pick.Find == FindGrade.None ? default : pick.Item.Fruit ? Find.RollFruit(ref dice) : Find.Roll(pick.Find, style ?? Craftwork.Any(strange, ref dice), ref dice),
            });
        }
        return [.. stacks];
    }

    private Trait TraitsFor(Loot pick, ref Dice dice)
    {
        if (pick.Traits.Count == 0)
            return Trait.None;
        int first = dice.Next(pick.Traits.Count);
        if (pick.Traits.Count == 1 || dice.Between(0f, 1f) >= Second)
            return pick.Traits[first];
        int second = dice.Next(pick.Traits.Count - 1);
        return pick.Traits[first] | pick.Traits[second < first ? second : second + 1];
    }
}

/// <summary>What the chests on cloud islands hold.</summary>
/// <param name="Essences">What is in the chest of a vault besides that.</param>
/// <param name="FarRuins">What the ruins far out hold.</param>
/// <param name="FarVault">What the vaults far out hold, besides two essences.</param>
public sealed record TreasureRules(LootTable Ruins, LootTable Vault, LootTable Essences, LootTable FarRuins, LootTable FarVault)
{
    public ItemStack[] ForRuin(bool far, ref Dice dice, Craftwork? style = null) => (far ? FarRuins : Ruins).Fill(ref dice, style, far);
    /// <param name="together">Whether it takes more than one person to open it. Then there is more to share.</param>
    public ItemStack[] ForVault(bool far, bool together, ref Dice dice, Craftwork? style = null)
    {
        var (vault, more) = (far ? FarVault : Vault, together ? 1 : 0);
        return [.. (vault with { Picks = vault.Picks + more * 2 }).Fill(ref dice, style, far), .. (Essences with { Picks = Essences.Picks * (far ? 2 : 1) + more }).Fill(ref dice)];
    }
}
