using System.Numerics;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>How differently towns lie in their land.</summary>
public sealed class LayTests
{
    private static readonly Lazy<List<IslandShape>> Villages = new(() =>
        [.. Enumerable.Range(1, 20_000).Select(i => (uint)i).Where(s => IslandShape.ThemeOf(s, ThemeTests.Near) == IslandTheme.Village).Take(24).Select(s => new IslandShape(s, ThemeTests.Near))]);

    [Fact]
    public void Everything_there_is_comes_up_and_nothing_all_the_time()
    {
        var all = Enumerable.Range(0, 600).Select(i => new Lay(IslandTheme.Village, (uint)i, 40f, new Vector2(0f, 35f))).ToList();
        void Even<T>(Func<Lay, T> what) where T : struct, Enum
        {
            var counts = Enum.GetValues<T>().Select(v => all.Count(l => what(l).Equals(v))).ToList();
            Assert.All(counts, c => Assert.InRange(c, 600 / counts.Count / 4, 300));
        }
        Even(l => l.Relief);
        Even(l => l.Web);
        Even(l => l.Approach);
        Even(l => l.Grouping);
        Even(l => l.Court);
        Even(l => l.Skyline);
    }

    [Fact]
    public void Most_towns_are_not_on_level_land_and_nowhere_is_it_too_steep_to_walk()
    {
        int hilly = 0;
        for (uint seed = 0; seed < 150; seed++)
        {
            var lay = new Lay(IslandTheme.Village, seed, 40f, new Vector2(0f, 35f));
            hilly += lay.Highest - lay.Lowest > 4f ? 1 : 0;
            for (float x = -36f; x < 36f; x += 1.3f)
                for (float z = -36f; z < 36f; z += 1.3f)
                    if (new Vector2(x, z).Length() < 36f && new Vector2(lay.Above(new(x + 0.5f, z)) - lay.Above(new(x, z)), lay.Above(new(x, z + 0.5f)) - lay.Above(new(x, z))).Length() * 2f is var steep)
                        Assert.True(steep < 1.1f, $"seed {seed}: {lay.Relief} is {steep:F2} steep");
        }
        Assert.True(hilly > 100, $"only {hilly} of 150");
    }

    [Fact]
    public void Houses_of_one_town_stand_at_different_heights_and_reach_higher_in_some_than_in_others()
    {
        var spans = Villages.Value.Select(v => v.Town!.Parts.Max(p => p.Center.Y) - v.Town!.Parts.Min(p => p.Center.Y)).Order().ToList();
        Assert.True(spans[^1] > spans[0] * 1.7f, string.Join(" ", spans.Select(s => $"{s:F0}")));
    }

    [Fact]
    public void The_same_island_is_always_the_same()
    {
        foreach (var village in Villages.Value.Take(4))
        {
            var again = new IslandShape(village.Seed, ThemeTests.Near);
            Assert.Equal(village.Town!.Solids, again.Town!.Solids);
        }
    }

    private static IEnumerable<IslandShape> Of(IslandTheme theme, int many) =>
        Enumerable.Range(1, 60_000).Select(i => (uint)i).Where(s => IslandShape.ThemeOf(s, ThemeTests.Near) == theme).Take(many).Select(s => new IslandShape(s, ThemeTests.Near));

    [Theory]
    [InlineData(IslandTheme.Mushrooms, Kit.ChimneyTop)]
    [InlineData(IslandTheme.Igloos, Kit.ChimneyTop)]
    [InlineData(IslandTheme.Vineyard, Kit.Watchtower)]
    [InlineData(IslandTheme.Orchard, Kit.Ore)]
    [InlineData(IslandTheme.Chess, Kit.Tombstone)]
    public void Nothing_stands_around_a_place_that_belongs_to_another_kind(IslandTheme theme, Kit stranger) =>
        Assert.All(Of(theme, 12), shape => Assert.DoesNotContain(shape.Town!.Parts, p => p.Kit == stranger));

    [Fact]
    public void Houses_of_one_island_share_a_roof_and_two_colors_for_walls()
    {
        foreach (var biome in Enum.GetValues<Biome>())
            for (uint seed = 0; seed < 20; seed++)
            {
                var dice = new Dice(seed);
                var style = Style.Of(IslandLook.Plain, biome, ref dice).Settled(new Dice(seed));
                var houses = Enumerable.Range(0, 30).Select(_ => style.Next(ref dice)).ToList();
                Assert.All(houses, h => Assert.True(Vector3.Distance(h.RoofTint, style.RoofTint) < 0.5f && Vector3.Distance(h.Accent, style.Accent) < 0.4f));
                Assert.All(houses, h => Assert.True(Vector3.Distance(h.WallTint, style.WallTint) < 0.2f || style.Other is { } other && Vector3.Distance(h.WallTint, other) < 0.2f));
            }
    }
}
