using System.Numerics;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Islands without buildings: from a meadow with one chest to a jungle where everything grows and lives.</summary>
public class NatureTests
{
    private static readonly IReadOnlyList<IslandShape> Some = [.. ThemeTests.Shapes(IslandTheme.Wild, 90, ThemeTests.Near), .. ThemeTests.Shapes(IslandTheme.Wild, 25, ThemeTests.Large)];

    private static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    [Fact]
    public void The_simplest_islands_are_grass_with_a_single_chest()
    {
        var bare = Some.Where(s => s.Nature!.Full == Fullness.Bare).ToList();
        Assert.True(bare.Count > 5);
        foreach (var shape in bare)
        {
            Assert.Single(shape.Chests);
            Assert.Empty(shape.Rooted);
            // And one thing that makes people wonder how it got there
            Assert.Single(shape.Walls.Except(shape.Relic?.Solids ?? []));
            Assert.Empty(shape.Small(LivingTests.Real.Wild));
            Assert.True(shape.Nature!.Blades.Grows > 0.8f);
            Assert.Contains("with a single chest.", shape.About);
            Assert.Null(shape.Hideout);
        }
    }

    [Fact]
    public void The_fullest_have_many_times_as_much_as_the_sparse_ones()
    {
        double Of(Fullness full, Func<IslandShape, int> count) => Some.Where(s => !s.Far && s.Nature!.Full == full).Average(count);
        var (trees, few) = (Of(Fullness.Teeming, s => s.Rooted.Count(p => p.IsTree)), Of(Fullness.Sparse, s => s.Rooted.Count(p => p.IsTree)));
        Assert.True(trees > 6 * few, $"{trees} and {few} trees");
        (trees, few) = (Of(Fullness.Teeming, s => s.Small(LivingTests.Real.Wild).Count), Of(Fullness.Sparse, s => s.Small(LivingTests.Real.Wild).Count));
        Assert.True(trees > 3 * few, $"{trees} and {few} plants");
    }

    [Fact]
    public void Hardly_two_of_them_are_alike()
    {
        var all = Enumerable.Range(1, 5000).Select(s => new Nature((uint)s)).ToList();
        Assert.Equal(Enum.GetValues<Fullness>().Length, all.Select(n => n.Full).Distinct().Count());
        Assert.Equal(Enum.GetValues<Spread>().Length, all.Select(n => n.Spread).Distinct().Count());
        Assert.Equal(Enum.GetValues<WildLife>().Length, all.Select(n => n.Life).Distinct().Count());
        Assert.Equal(Enum.GetValues<Drift>().Length, all.Select(n => n.Drift).Distinct().Count());
        Assert.Equal(Enum.GetValues<IslandStyle>().Length, all.Select(n => n.Style).Distinct().Count());
        Assert.Equal(Enum.GetValues<TreeForm>().Length, all.SelectMany(n => n.Trees).Select(t => t.Form).Distinct().Count());
        Assert.Equal(8, all.Select(n => n.Ground).Distinct().Count());
        // Not even counting colors, sizes and how the ground lies
        int kinds = all.Where(n => n.Full != Fullness.Bare).Select(n => (n.Ground, n.Among, n.Spread, string.Join(",", n.Trees.Select(t => t.Form)), n.Life, n.Plenty)).Distinct().Count();
        Assert.True(kinds > 3000, $"only {kinds}");
        Assert.True(all.Select(n => n.About).Distinct().Count() > 2000);
    }

    [Fact]
    public void The_same_seed_grows_the_same_island()
    {
        foreach (var (shape, again) in Some.Zip(ThemeTests.Shapes(IslandTheme.Wild, 20, ThemeTests.Near)))
        {
            Assert.Equal(shape.Name, again.Name);
            Assert.Equal(shape.About, again.About);
            Assert.Equal(shape.Vertices, again.Vertices);
            Assert.Equal(shape.Rooted, again.Rooted);
            Assert.Equal(shape.Chests, again.Chests);
        }
    }

    [Fact]
    public void Chests_stand_on_level_ground_with_nothing_in_the_way()
    {
        foreach (var shape in Some)
        {
            // Those on rocks above the land come after the others.
            Assert.Equal(shape.Nature!.Chests + (shape.Relic?.Chests.Count ?? 0), shape.Chests.Count);
            foreach (var chest in shape.Chests.Take(shape.Nature.Chests))
            {
                for (int i = 0; i < 12; i++)
                    Assert.InRange(shape.GroundAt(chest.At.X + MathF.Cos(i * MathF.Tau / 12f) * 1.5f, chest.At.Z + MathF.Sin(i * MathF.Tau / 12f) * 1.5f) - chest.At.Y, -0.4f, 0.4f);
                Assert.All(shape.Rooted, p => Assert.True(Vector2.Distance(Flat(p.Position), Flat(chest.At)) > 1.5f));
            }
        }
    }

    [Fact]
    public void Trees_stand_apart_on_the_ground_and_out_of_the_wind()
    {
        foreach (var shape in Some)
        {
            var wind = shape.Site(SiteKind.Wind);
            for (int i = 0; i < shape.Rooted.Count; i++)
            {
                var p = shape.Rooted[i];
                Assert.InRange(shape.GroundAt(p.Position.X, p.Position.Z) - p.Position.Y, -0.5f, 0.5f);
                Assert.True(Vector2.Distance(Flat(p.Position), Flat(wind.At)) > wind.Radius);
                Assert.Equal(p.IsTree, shape.SortOf(p) != null);
                for (int k = 0; k < i; k++)
                    Assert.True(Vector2.Distance(Flat(p.Position), Flat(shape.Rooted[k].Position)) > (!p.IsTree && !shape.Rooted[k].IsTree ? shape.Rooted[k].Radius : 3.9f), $"{shape.Seed}: {p} and {shape.Rooted[k]}");
            }
            // Players name what they touch by its number.
            Assert.Equal(shape.Rooted.Count, shape.Rooted.Select(p => p.Index).Distinct().Count());
        }
    }

    [Fact]
    public void What_is_said_to_grow_everywhere_does()
    {
        var plenty = Some.Where(s => s.Nature!.Plenty != null).ToList();
        Assert.True(plenty.Count > 20);
        double there = plenty.Average(s => s.Small(LivingTests.Real.Wild).Count(p => p.Kind == s.Nature!.Plenty));
        Assert.True(there > 10, $"only {there}");
        Assert.All(plenty, s => Assert.True(s.Small(LivingTests.Real.Wild).Any(p => p.Kind == s.Nature!.Plenty), $"{s.Name}, {s.Style}, {s.Radius} m, {s.Nature!.Plenty}, {s.Small(LivingTests.Real.Wild).Count} others"));
    }

    [Fact]
    public void Animals_are_as_the_island_says()
    {
        var met = new HashSet<WildLife>();
        for (int seed = 0; seed < 8; seed++)
        {
            var s = new Session(new Vector3(0f, 200f, 0f), null, LivingTests.Real, islands: true, tame: false, islandSeed: seed, themes: [IslandTheme.Wild]);
            foreach (var island in s.Server.Islands!.All.Values)
            {
                var herd = s.Server.HerdOn(island.Id)!.All.Values.Where(c => c.Party == null && c.Band == null).ToList();
                var life = island.Shape.Nature!.Life;
                met.Add(life);
                if (life == WildLife.None)
                    Assert.Empty(herd);
                Assert.Equal(life is WildLife.Hunters or WildLife.Both, herd.Exists(c => c.Rules.Attack != null));
                if (life is WildLife.Herds or WildLife.Both)
                    Assert.True(herd.Count(c => c.Rules.Attack == null) >= 3);
            }
        }
        Assert.Equal(5, met.Count);
    }

    [Fact]
    public void A_lone_building_stands_by_itself_and_has_something_inside()
    {
        var alone = ThemeTests.Shapes(IslandTheme.Lone, 40, ThemeTests.Near).ToList();
        Assert.All(alone, s => Assert.NotEmpty(s.Chests));
        Assert.All(alone, s => Assert.True(s.Site(SiteKind.Town).Radius <= 20f));
    }

    [Fact]
    public void Towns_do_not_all_take_up_the_same_part_of_their_island()
    {
        var rooms = ThemeTests.Shapes(IslandTheme.Village, 40, ThemeTests.Large).Select(s => s.Site(SiteKind.Town).Radius).ToList();
        Assert.True(rooms.Max() > rooms.Min() * 1.5f);
    }
}
