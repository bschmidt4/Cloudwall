using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Building;

/// <summary>How buildings wear in the weather, and what repairs take.</summary>
/// <param name="WoodDays">How long a piece out in the open lasts.</param>
/// <param name="Roofed">How many times as long it lasts under a roof.</param>
/// <param name="BareDays">How long a foundation lasts if nothing was ever built on it or any beside it.</param>
/// <param name="MendShare">Which part of its materials it takes to repair a piece that is about to fall apart.</param>
/// <param name="SmallBase">Whoever has more pieces than this pays more for each: twice as much for four times as many.</param>
/// <param name="Harsh">Regions where everything wears faster, and how many times.</param>
public sealed record WearRules(float WoodDays, float StoneDays, float Roofed, float BareDays, float MendShare, int SmallBase, IReadOnlyDictionary<Biome, float> Harsh)
{
    /// <summary>Less than this isn't worth repairing.</summary>
    public const float Least = 0.05f;
    /// <summary>How long a blow with the hammer takes.</summary>
    public const uint MendTicks = SimConfig.TickRate / 3;

    /// <summary>How many seconds a piece lasts from new. It wears evenly.</summary>
    public double Seconds(PieceMaterial material, bool roofed, bool bare, Biome region) =>
        Math.Min(bare ? BareDays : double.MaxValue, (material == PieceMaterial.Stone ? StoneDays : WoodDays) * (roofed ? Roofed : 1.0)) * 86400.0 / Harsh.GetValueOrDefault(region, 1f);

    /// <summary>What it takes to make a piece like new.</summary>
    /// <param name="worn">From 0 to 1.</param>
    /// <param name="owned">How many pieces its owner has in all.</param>
    public List<(ItemKind Kind, int Count)> Cost(Recipe? recipe, double worn, int owned)
    {
        double share = worn * MendShare * Math.Sqrt(Math.Max(1.0, (double)owned / SmallBase));
        // Never more than taking it down and making a new one would. Whole logs can't be used for repairs.
        return [.. (recipe?.Needs ?? []).Where(n => !n.Kind.Large).Select(n => (n.Kind, Math.Clamp((int)Math.Ceiling(n.Count * share - 1e-6), 1, n.Count - Back(n.Count, worn))))];
    }

    /// <summary>How much of a material comes back from a piece that is taken down: half, and less if it is worn.</summary>
    public static int Back(int count, double worn) => (int)(count / 2 * (1.0 - worn) + 0.5);
}
