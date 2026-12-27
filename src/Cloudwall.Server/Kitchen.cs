using System.Security.Cryptography;
using Cloudwall.Shared.Items;

namespace Cloudwall.Server;

/// <summary>
/// Knows which foods go well together. It all follows from one secret number that each world has of its own, so what is good
/// in one is not in another, nobody can look it up, and players can't read it out of the game either: they are only ever told
/// how something looks, how it smells and what came of it.
/// </summary>
/// <param name="secret">Never 0, which stands for a world that has none yet.</param>
public sealed class Kitchen(ulong secret, CookRules rules)
{
    /// <summary>From when on something is done and from when on it is too dark, in parts of the time it should cook.</summary>
    private const float DoneFrom = 0.85f, DoneTo = 1.45f, BurntFrom = 2f;
    /// <summary>How many tenths of a second something cooks in a tenth of a second of a pan, a pot with water, one that boiled dry, and in water once it is done.</summary>
    private const float InPan = 1.4f, InWater = 1f, InDry = 1.6f, Kept = 0.4f;

    private static readonly Effect[] Good = [Effect.Warming, Effect.Cooling, Effect.Tireless, Effect.Healing, Effect.Breathing, Effect.Strong, Effect.Sturdy, Effect.Filling];

    public static ulong NewSecret() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)) | 1UL;

    // --- The secret -----------------------------------------------------------------------------

    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    /// <summary>By id, because the numbers of items change when more are added to the game.</summary>
    private ulong Of(string id)
    {
        ulong hash = secret;
        foreach (char c in id)
            hash = Mix(hash ^ c);
        return hash;
    }

    /// <summary>The same number from 0 to 1 every time, for some foods in any order and one question about them.</summary>
    private float Fate(string question, params IEnumerable<ItemKind> foods)
    {
        ulong sum = 0;
        foreach (var food in foods)
            sum += Of(food.Id);
        return Mix(sum ^ Of(question)) / (float)ulong.MaxValue;
    }

    // --- On the fire ----------------------------------------------------------------------------

    /// <summary>How long an ingredient should cook here, in seconds.</summary>
    public float SecondsOf(ItemKind food) => food.Cook!.Seconds * (0.85f + 0.3f * Fate("time", food));

    private float DoneBy(ItemKind food, int tenths) => tenths / 10f / SecondsOf(food);

    public Stage StageOf(ItemKind food, int tenths) => DoneBy(food, tenths) switch
    {
        < 0.35f => Stage.Raw, < DoneFrom => Stage.Browning, <= DoneTo => Stage.Done, < BurntFrom => Stage.Dark, _ => Stage.Burnt,
    };

    /// <summary>How long something will have cooked a moment from now, in tenths of seconds.</summary>
    /// <param name="sips">How much water is around it.</param>
    public ushort Simmer(ItemKind food, int tenths, VesselKind vessel, int sips, int moment)
    {
        float pace = vessel.Sips == 0 ? InPan : sips == 0 ? InDry : DoneBy(food, tenths) < 1.1f ? InWater : Kept;
        return (ushort)Math.Min(ushort.MaxValue, tenths + Math.Max(1, (int)MathF.Round(moment * pace)));
    }

    /// <summary>From 0 to 1. Best shortly after it is done.</summary>
    private float DonenessOf(ItemKind food, int tenths) => DoneBy(food, tenths) switch
    {
        < DoneFrom and var d => d / DoneFrom * (d / DoneFrom) * 0.85f,
        <= DoneTo and var d => 1f - 0.12f * MathF.Abs(d - 1.12f) / 0.33f,
        var d => Math.Clamp(0.88f * (BurntFrom + 0.2f - d) / (BurntFrom + 0.2f - DoneTo), 0f, 1f),
    };

    // --- What goes together ---------------------------------------------------------------------

    /// <summary>How well some foods suit each other and the way they are cooked, from about -1 to 1. How much of each there is makes no difference.</summary>
    private float Harmony(IReadOnlyList<ItemKind> kinds, Style style)
    {
        string way = style switch { Style.Fried => "fried", Style.Baked => "baked", _ => "boiled" };
        float suits = kinds.Average(k => Fate(way, k) - 0.5f) * 0.6f;
        if (kinds.Count == 1)
            return suits;
        float pairs = 0f;
        for (int i = 0; i < kinds.Count; i++)
            for (int j = 0; j < i; j++)
                pairs += Fate("pair", kinds[i], kinds[j]) * 2f - 1f;
        // Among many pairs the good and the bad would nearly always even out, so that no big stew could ever be special.
        pairs = Math.Clamp(pairs / MathF.Pow(kinds.Count * (kinds.Count - 1) / 2f, 0.7f), -1.2f, 1.2f);
        // More than two have something of their own, so that nobody can work it out from the pairs alone.
        return pairs * 0.85f + suits + (kinds.Count > 2 ? (Fate("together", kinds) - 0.5f) * 0.7f : 0f);
    }

    /// <summary>How close the amounts are to what would be best for these foods, from 0 to 1.</summary>
    private float Balance(IReadOnlyList<(ItemKind Kind, int Count)> foods)
    {
        if (foods.Count == 1)
            return 0.6f;
        var kinds = foods.Select(f => f.Kind).ToList();
        ulong all = 0;
        foreach (var kind in kinds)
            all += Of(kind.Id);
        // A little of what seasons, and more or less as much of everything else.
        float Wants(ItemKind kind) => (kind.Seasoning ? 0.3f : 0.6f) + (kind.Seasoning ? 0.3f : 0.9f) * (Mix(all ^ Mix(Of(kind.Id))) / (float)ulong.MaxValue);
        float wanted = kinds.Sum(Wants);
        int count = foods.Sum(f => f.Count);
        return Math.Clamp(1f - 1.4f * foods.Sum(f => MathF.Abs((float)f.Count / count - Wants(f.Kind) / wanted)) / 2f, 0f, 1f);
    }

    private static List<(ItemKind Kind, int Count)> Sorted(IEnumerable<ItemKind> foods) => [.. foods.GroupBy(f => f).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key.Id, StringComparer.Ordinal)];

    private static Style StyleOf(VesselKind vessel, int sips, int count) => vessel.Sips == 0 ? Style.Fried : sips == 0 ? Style.Baked : sips * 2 >= count ? Style.Soup : Style.Stew;

    /// <summary>What it smells of while it cooks. That tells how well the foods suit each other, but nothing about the amounts.</summary>
    /// <param name="foods">What is in it, and for how many tenths of a second it has been.</param>
    public Smell SmellOf(VesselKind vessel, int sips, IReadOnlyList<(ItemKind Kind, int Tenths)> foods)
    {
        if (foods.Any(f => StageOf(f.Kind, f.Tenths) == Stage.Burnt))
            return Smell.Burnt;
        if (foods.All(f => StageOf(f.Kind, f.Tenths) == Stage.Raw))
            return Smell.None;
        return Harmony([.. Sorted(foods.Select(f => f.Kind)).Select(f => f.Kind)], StyleOf(vessel, sips, foods.Count)) switch { < -0.3f => Smell.Foul, < 0.15f => Smell.Plain, < 0.5f => Smell.Good, _ => Smell.Wonderful };
    }

    /// <summary>What becomes of something that just lies beside a fire. It fills more than raw, but nothing goes with it, and it dries out.</summary>
    public static Meal Roast(ItemKind food) =>
        new((byte)Math.Clamp(food.Food * 1.4f, 1f, 100f), (byte)(food.Water / 2), Grade: Grade.Plain, Style: Style.Roasted, Main: (ushort)(food.Index + 1));

    // --- Serving --------------------------------------------------------------------------------

    /// <summary>What comes of it if it is served now, and for how many.</summary>
    public (Meal Meal, int Portions) Serve(VesselKind vessel, int sips, IReadOnlyList<(ItemKind Kind, int Tenths)> foods)
    {
        var sorted = Sorted(foods.Select(f => f.Kind));
        List<ItemKind> kinds = [.. sorted.Select(f => f.Kind)];
        var style = StyleOf(vessel, sips, foods.Count);
        int portions = (foods.Count + rules.PerPortion - 1) / rules.PerPortion;

        float well = 0.45f + 0.36f * Harmony(kinds, style) + 0.22f * (Balance(sorted) * 2f - 1.2f) + 0.01f * (kinds.Count - 1);
        // Too much or too little water. A pot that boiled dry has other worries.
        if (sips > 0)
            well -= MathF.Min(0.2f, 0.05f * MathF.Abs(sips - Math.Clamp(foods.Count * (0.2f + 0.4f * Fate("water", kinds)), 1f, vessel.Sips)));
        float done = foods.Average(f => DonenessOf(f.Kind, f.Tenths)) * 0.65f + foods.Min(f => DonenessOf(f.Kind, f.Tenths)) * 0.35f;
        float good = Math.Clamp(well, 0f, 1f) * done;
        var grade = good switch { < 0.17f => Grade.Ruined, < 0.35f => Grade.Poor, < 0.55f => Grade.Plain, < 0.7f => Grade.Good, < 0.85f => Grade.Splendid, _ => Grade.Perfect };

        float better = 0.5f + 1.5f * good;
        byte Each(float all) => (byte)Math.Clamp(MathF.Round(all / portions), 0f, 100f);
        byte food = Math.Max((byte)1, Each(foods.Sum(f => f.Kind.Food) * better)), water = Each(foods.Sum(f => f.Kind.Water) * better + sips * 8f);

        var (effect, minutes, strength) = EffectOf(sorted, grade, good, portions);
        if (grade == Grade.Ruined || foods.Any(f => f.Kind.Cook!.Sort is FoodSort.Meat or FoodSort.Fish && DoneBy(f.Kind, f.Tenths) < 0.6f))
            (effect, minutes, strength) = (Effect.Queasy, 3, 2);
        // What there is most of, but a herb never gives its name to anything that has more in it.
        var names = sorted.OrderBy(f => f.Kind.Cook!.Sort == FoodSort.Herb).ThenByDescending(f => f.Count * f.Kind.Food).Select(f => (ushort)(f.Kind.Index + 1)).ToList();
        return (new Meal(food, water, effect, (byte)minutes, (byte)strength, grade, style, names[0], names.Count > 1 ? names[1] : (ushort)0), portions);
    }

    private (Effect Effect, int Minutes, int Strength) EffectOf(List<(ItemKind Kind, int Count)> foods, Grade grade, float good, int portions)
    {
        if (grade < Grade.Plain)
            return default;
        var kinds = foods.Select(f => f.Kind).ToList();
        var effect = Effect.None;
        int adding = 0, seasoning = foods.Where(f => f.Kind.Seasoning).Sum(f => f.Count);
        // Some mixes can do something that nothing in them can. The more is in them, the more likely that is.
        if (kinds.Count > 1 && Fate("gift", kinds) < 0.06f * kinds.Count)
            (effect, adding) = (Good[(int)(Fate("which", kinds) * 0.999f * Good.Length)], foods.Sum(f => f.Count));
        // Otherwise it brings out what is in the ingredients, unless that works against each other.
        else if ((seasoning > 0 || grade >= Grade.Good)
            && foods.Where(f => f.Kind.Effect != Effect.None).GroupBy(f => f.Kind.Effect).Select(g => (Effect: g.Key, Count: g.Sum(f => f.Count))).OrderByDescending(g => g.Count).ToList() is { Count: > 0 } all
            && (all.Count == 1 || all[0].Count >= 2 * all[1].Count))
            (effect, adding) = (all[0].Effect, all[0].Count + seasoning);
        return effect == Effect.None ? default
            : (effect, Math.Clamp((int)MathF.Round(rules.MinutesEach * (float)adding / portions * (0.5f + good)), 1, rules.MostMinutes), 
                // These two are all or nothing.
                effect is Effect.Tireless or Effect.Breathing || grade == Grade.Good ? 2 : grade >= Grade.Splendid ? 3 : 1);
    }
}
