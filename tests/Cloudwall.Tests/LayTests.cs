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
}
