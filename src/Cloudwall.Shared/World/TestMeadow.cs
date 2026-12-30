using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Kind = Cloudwall.Shared.Items.Nature;

namespace Cloudwall.Shared.World;

/// <summary>
/// A meadow with rows of chests, to try things out: one for each power that a strange fruit can teach, and one for every other sort of loot. Server
/// and client both work out where it is, so the client can write above each chest what is in it.
/// </summary>
public static class TestMeadow
{
    /// <param name="Label">What to write above it.</param>
    /// <param name="Item">Its id.</param>
    /// <param name="Kind">Which of its sort: a <see cref="Spell"/>, <see cref="CharmDeed"/>, <see cref="Stuff"/> or <see cref="BladeForm"/>, or -1 for any.</param>
    public readonly record struct Spot(string Label, string Item, int Kind, int Count, Vector2 At);

    /// <param name="Name">What is in this row.</param>
    public sealed record Row(string Name, Vector2 At, IReadOnlyList<Spot> Spots);

    /// <summary>On each side of the path in the middle.</summary>
    private const int Each = 10;
    private const float Between = 2.2f, Rows = 4.6f, Path = 2.4f;

    /// <summary>Everything there is, as names of rows and what is in them.</summary>
    private static IEnumerable<(string Name, List<(string Label, string Item, int Kind, int Count)> Things)> All(GameData data)
    {
        static string Big(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        static string Apart(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        foreach (var nature in Enum.GetValues<Kind>().OrderByDescending(n => n == Kind.Legend))
            if (Deed.All.Values.Where(d => d.Nature == nature && data.Gifts?.Of(d.Does) != null).OrderBy(d => d.Does).Select(d => (Big(d.Call), "strange_fruit", (int)d.Does, 1)).ToList() is { Count: > 0 } fruits)
                yield return ($"{(nature == Kind.Legend ? "Legendary" : nature)} fruits", fruits);
        yield return ("Essences", [.. data.Items.Where(i => i.Grants != null).Select(i => (Big(i.Name.Replace("Essence of ", "")), i.Id, -1, 10))]);
        yield return ("Staffs", [.. Find.StaffDeeds.Select(d => (Big(Deed.Of(d)!.Call), "found_staff", (int)d, 1))]);
        yield return ("Charms", [.. Enum.GetValues<CharmDeed>().Where(d => d != CharmDeed.None).Select(d => (Apart($"{d}"), "found_charm", (int)d, 1))]);
        yield return ("Luck", [.. Enum.GetValues<BladeForm>().Where(f => new Find(FindGrade.Relic, f, Stuff.Iron, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0).Family == FindSort.Luck).Select(f => (Apart($"{f}"), "found_luck", (int)f, 1))]);
        yield return ("Balls", [.. Find.OrbDeeds.Select(d => (d == Spell.None ? "Plain" : Big(Deed.Of(d)!.Call), "found_ball", (int)d, 1))]);
        yield return ("Engines", [.. new[] { BladeForm.Jet, BladeForm.Kicker, BladeForm.Lifter }.Select(f => ($"{f}", "found_engine", (int)f, 1))]);
        yield return ("Weapons", [("Blade", "found_blade", -1, 1), ("Spear", "found_spear", -1, 1), ("Club or axe", "found_club", -1, 1), ("Bow", "found_bow", -1, 1), ("Shield", "found_shield", -1, 1)]);
        yield return ("Clothes", [("Hat", "found_hat", -1, 1), ("Top", "found_top", -1, 1), ("Trousers", "found_legs", -1, 1), ("Boots", "found_boots", -1, 1), ("Gloves", "found_gloves", -1, 1), ("Cape", "found_back", -1, 1)]);
        yield return ("Metals to forge", [.. Enumerable.Range((int)Stuff.SunGold, 5).Select(s => (Apart($"{(Stuff)s}"), "found_metal", s, 1))]);
        yield return ("Ship parts", [("Wheel", "found_helm", -1, 1), ("Sail", "found_sail", -1, 1)]);
        yield return ("Supplies", [.. new[] { ("Coins", "coin", 100), ("Arrows", "arrow", 20), ("Fruit", "fruit", 20), ("Bandages", "bandage", 10), ("Glider", "glider", 1), ("Water", "water_flask", 1) }.Where(t => data.Find(t.Item2) != null).Select(t => (t.Item1, t.Item2, -1, t.Item3))]);
    }

    /// <summary>The rows, and where people arrive, who then look along the path.</summary>
    public static (IReadOnlyList<Row> Rows, Vector2 Arrive) Plan(LandMap land, GameData data)
    {
        // Long rows go on in the next one.
        var parts = All(data).SelectMany(r => r.Things.Chunk(Each).Select((t, i) => (Name: i == 0 ? r.Name : $"{r.Name} ({i + 1})", Things: t))).ToList();
        int deep = (parts.Count + 1) / 2;
        float half = Path + Each * Between, back = deep * Rows;
        var start = new Vector2(land.Starts[0].X, land.Starts[0].Z);
        Vector2 best = start;
        float least = float.MaxValue;
        // As flat as it gets nearby, on grass and beside every road. Where people arrive nobody can harm anyone.
        for (float x = -700f; x <= 700f; x += 14f)
            for (float z = -700f; z <= 700f; z += 14f)
            {
                if (new Vector2(x, z).Length() < 140f)
                    continue;
                float slope = 0f, before = float.NaN;
                for (float dz = -8f; dz <= back + 8f && slope < least; dz += 7f)
                    for (float dx = -half - 4f; dx <= half + 4f && slope < least; dx += 7f)
                    {
                        var (px, pz) = (start.X + x + dx, start.Y + z + dz);
                        float high = land.BiomeAt((int)px, (int)pz) == Biome.Meadow && !land.IsRoad((int)px, (int)pz) && !land.HasWater((int)px, (int)pz) ? land.SurfaceAt(px, pz) : float.NaN;
                        if (!float.IsFinite(high))
                            slope = float.MaxValue;
                        else if (dx > -half - 4f)
                            slope = MathF.Max(slope, MathF.Abs(high - before));
                        before = high;
                    }
                if (slope < least)
                    (best, least) = (start + new Vector2(x, z), slope);
            }
        var rows = new List<Row>();
        for (int i = 0; i < parts.Count; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f, z = best.Y + i / 2 * Rows + 5f;
            rows.Add(new Row(parts[i].Name, new Vector2(best.X + side * Path, z), [.. parts[i].Things.Select((t, k) => new Spot(t.Label, t.Item, t.Kind, t.Count, new Vector2(best.X + side * (Path + (k + 0.6f) * Between), z)))]));
        }
        return (rows, best);
    }

    /// <summary>How far around the middle everything is.</summary>
    public const float Wide = 45f;
}
