using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.World;

/// <param name="Chance">Compared with that of everything else in the same table.</param>
public sealed record Loot(ItemKind Item, int Least, int Most, float Chance);

/// <summary>What can be in one kind of chest.</summary>
/// <param name="Picks">How many different things are in each.</param>
public sealed record LootTable(int Picks, IReadOnlyList<Loot> Of)
{
    public ItemStack[] Fill(ref Dice dice)
    {
        var left = Of.ToList();
        var stacks = new List<ItemStack>();
        for (int i = 0; i < Picks && left.Count > 0; i++)
        {
            float roll = dice.Between(0f, left.Sum(l => l.Chance));
            var pick = left.Find(l => (roll -= l.Chance) < 0f) ?? left[^1];
            left.Remove(pick);
            stacks.Add(GameData.New(pick.Item, pick.Least + dice.Next(pick.Most - pick.Least + 1)));
        }
        return [.. stacks];
    }
}

/// <summary>What the chests on cloud islands hold.</summary>
public sealed record TreasureRules(LootTable Ruins, LootTable Vault);
