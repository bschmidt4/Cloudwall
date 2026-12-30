using System.Collections.Concurrent;
using System.Numerics;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Outlines, edges, cliffs and undersides of newer islands.</summary>
public class ShoreTests(ITestOutputHelper output)
{
    private static readonly IslandShape[] Some = [.. ParallelEnumerable.Range(1, 240).AsOrdered().Select(i => new IslandShape((uint)i * 7919u, (i % 4) switch { 0 => 160f, 1 => 48f, 2 => 70f, _ => 92f } + IslandShape.Themed))];

    [Fact]
    public void Islands_have_every_outline_and_every_underside()
    {
        Assert.All(Some, s => Assert.True(s.Shaped));
        Assert.Equal(Enum.GetValues<Outline>(), Some.Select(s => s.Outline).Distinct().Order());
        Assert.Equal(Enum.GetValues<Underside>(), Some.Select(s => s.Underside).Distinct().Order());
        Assert.False(new IslandShape(5, 60f + IslandShape.LaidThemed).Shaped);
    }

    [Fact]
    public void The_ground_is_found_wherever_there_is_some()
    {
        var problems = new ConcurrentBag<string>();
        Parallel.ForEach(Some, s =>
        {
            int missed = 0;
            for (int i = 0; i < s.TopIndexCount; i += 3)
            {
                Vector3 middle = (s.Vertices[s.Indices[i]] + s.Vertices[s.Indices[i + 1]] + s.Vertices[s.Indices[i + 2]]) / 3f;
                if (!(MathF.Abs(s.GroundAt(middle.X, middle.Z) - middle.Y) < 0.02f))
                    missed++;
            }
            // Below, the first corner of each triangle has to be under the ground above it.
            int through = 0;
            for (int i = s.TopIndexCount; i < s.Indices.Length; i += 3)
            {
                Vector3 middle = (s.Vertices[s.Indices[i]] + s.Vertices[s.Indices[i + 1]] + s.Vertices[s.Indices[i + 2]]) / 3f;
                if (s.GroundAt(middle.X, middle.Z) < middle.Y - 0.3f)
                    through++;
            }
            if (missed + through > 0)
                problems.Add($"{s.Seed} {s.Radius} {s.Outline} {s.Underside} {s.Style} {s.Theme}: {missed} missed, {through} where the rock comes through");
        });
        foreach (string p in problems.Order().Take(30))
            output.WriteLine(p);
        Assert.Empty(problems);
    }

    [Fact]
    public void The_ground_never_comes_through_a_floor()
    {
        int floors = 0;
        var problems = new ConcurrentBag<string>();
        Parallel.For(0, 1500, i =>
        {
            var s = new IslandShape((uint)i * 13u + 4000u, 50f + i % 9 * 5f + IslandShape.Themed);
            // The lowest floor that stairs lead to is one storey above the one on the ground.
            foreach (var house in (s.Town?.Levels ?? []).GroupBy(l => (l.At.X, l.At.Z)))
            {
                var (at, reach) = house.MinBy(l => l.At.Y);
                if (reach < 2f)
                    continue;
                Interlocked.Increment(ref floors);
                for (int k = 0; k < 9; k++)
                    if (s.GroundAt(at.X + (k % 3 - 1) * reach * 0.4f, at.Z + (k / 3 - 1) * reach * 0.4f) is var ground && ground > at.Y - House.Storey + 0.015f)
                        problems.Add($"{s.Seed} {s.Radius} {s.Theme}: the ground is at {ground} in the house at {at}");
            }
        });
        output.WriteLine($"{floors} floors");
        Assert.True(floors > 300);
        Assert.Empty(problems.Order());
    }

    [Fact]
    public void Hardly_any_window_is_behind_furniture()
    {
        int all = 0, before = 0;
        Parallel.For(0, 400, i =>
        {
            var parts = new IslandShape((uint)i * 17u + 3u, 60f + i % 5 * 8f + IslandShape.Themed).Town?.Parts ?? [];
            var panes = parts.Where(p => p.Kit is Kit.WindowWood or Kit.WindowStone).ToList();
            foreach (var tall in parts.Where(p => p.Kit is Kit.Shelf or Kit.ShelfBooks or Kit.ShelfPlates or Kit.ShelfGoods or Kit.Wardrobe))
            {
                Interlocked.Increment(ref all);
                if (panes.Exists(w => MathF.Abs(w.Center.Y - tall.Center.Y - 1f) < 1.6f && new Vector2(w.Center.X - tall.Center.X, w.Center.Z - tall.Center.Z).Length() < 0.75f))
                    Interlocked.Increment(ref before);
            }
        });
        output.WriteLine($"{before} of {all}");
        Assert.True(all > 500);
        Assert.True(before < all * 0.03f, $"{before} of {all} stand before a window");
    }

    [Fact]
    public void There_is_something_to_find_where_nothing_grows()
    {
        var bare = new ConcurrentBag<bool>();
        Parallel.For(0, 500, i =>
        {
            var s = new IslandShape((uint)i * 31u + 9u, 60f + i % 5 * 9f + IslandShape.Themed);
            if (s.Nature is not { Full: Fullness.Bare })
            {
                Assert.True(s.Relic == null || s.Nature is { Full: Fullness.Sparse } || s.Landform != Landform.None);
                return;
            }
            bare.Add(s.Relic is { Parts.Count: > 0 });
            foreach (var plot in s.Relic?.Plots ?? [])
                Assert.True(float.IsFinite(s.GroundAt(plot.At.X, plot.At.Y)), $"{s.Seed} {s.Radius}: something hangs over the edge");
        });
        output.WriteLine($"{bare.Count(b => b)} of {bare.Count}");
        Assert.NotEmpty(bare);
        Assert.True(bare.Count(b => b) >= bare.Count * 0.95f);
        Assert.Null(new IslandShape(5, 60f + IslandShape.LaidThemed).Relic);
    }

    [Fact]
    public void Everything_that_stands_there_has_ground_under_it()
    {
        foreach (var s in Some)
        {
            foreach (var site in s.Sites)
                for (int i = 0; i < 16; i++)
                {
                    (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 16f);
                    Assert.True(float.IsFinite(s.GroundAt(site.At.X + sin * site.Radius, site.At.Z + cos * site.Radius)), $"{s.Seed} {s.Radius} {s.Outline} {s.Theme}: {site} reaches over the edge");
                }
            foreach (var p in s.Rooted)
                Assert.True(MathF.Abs(s.GroundAt(p.Position.X, p.Position.Z) - p.Position.Y) < 0.05f, $"{s.Seed}: {p} doesn't stand on the ground");
        }
    }

    [Fact]
    public void Gardens_and_scenes_lie_on_land_and_on_nothing_else()
    {
        int towns = 0, meadows = 0;
        foreach (var s in Some.Where(s => s.Town != null))
        {
            var its = s.Town!.Meadows;
            towns++;
            meadows += its.Count;
            for (int i = 0; i < its.Count; i++)
            {
                Assert.True(float.IsFinite(s.GroundAt(its[i].At.X, its[i].At.Y)), $"{s.Seed} {s.Theme}: {its[i]} is not on land");
                for (int k = 0; k < i; k++)
                    Assert.False(its[i].Meets(its[k], -0.05f), $"{s.Seed} {s.Theme}: {its[i]} and {its[k]}");
            }
        }
        output.WriteLine($"{meadows} on {towns} islands");
        Assert.True(meadows > towns * 3);
    }

    [Fact]
    public void Harbors_lie_around_water_deep_enough_to_swim_in()
    {
        int found = 0;
        for (uint seed = 1; found < 12; seed++)
        {
            float radius = (seed % 2 == 0 ? 90f : 160f) + IslandShape.Themed;
            if (IslandShape.ThemeOf(seed, radius) != Cloudwall.Shared.World.Towns.IslandTheme.Harbor)
                continue;
            found++;
            var s = new IslandShape(seed, radius);
            var at = s.Cove!.At + new Vector2(s.Sites[0].At.X, s.Sites[0].At.Z);
            Assert.InRange(s.WaterAt(at.X, at.Y, out _) - s.GroundAt(at.X, at.Y), 1.8f, 2.6f);
            // All around it the land is higher than the water, or it would hang in the air.
            for (int i = 0; i < 48; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 48f);
                float far = 1f;
                while (s.ByCove(at + new Vector2(sin, cos) * far, 1.2f))
                    far += 0.25f;
                Assert.True(s.GroundAt(at.X + sin * far, at.Y + cos * far) > s.CoveLevel, $"{seed}: water over the shore");
                Assert.True(float.IsNaN(s.WaterAt(at.X + sin * far, at.Y + cos * far, out _)));
            }
            Assert.DoesNotContain(s.Rooted, p => s.ByCove(new Vector2(p.Position.X, p.Position.Z), 0f));
        }
        Assert.Null(new IslandShape(5, 60f + IslandShape.LaidThemed).Cove);
    }

    /// <summary>Whoever can't walk up a cliff can still climb it. But on most islands there has to be a way for tired people.</summary>
    [Fact]
    public void Most_chests_can_be_reached_on_foot()
    {
        int chests = 0, reached = 0;
        Parallel.ForEach(Some.Where(s => s.Town == null && s.Chests.Count > 0), s =>
        {
            const float step = 0.75f, steepest = 0.75f;
            int half = (int)(s.Radius / step) + 1;
            var wind = s.Site(SiteKind.Wind).At;
            var seen = new HashSet<(int, int)>();
            var next = new Queue<(int X, int Z)>();
            next.Enqueue(((int)(wind.X / step), (int)(wind.Z / step)));
            seen.Add(next.Peek());
            while (next.TryDequeue(out var at))
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var to = (X: at.X + dx, Z: at.Z + dz);
                    // Down goes from any height.
                    if (Math.Abs(to.X) <= half && Math.Abs(to.Z) <= half && s.GroundAt(to.X * step, to.Z * step) - s.GroundAt(at.X * step, at.Z * step) < steepest && seen.Add(to))
                        next.Enqueue(to);
                }
            foreach (var chest in s.Chests)
            {
                Interlocked.Increment(ref chests);
                if (seen.Any(c => Vector2.Distance(new(c.Item1 * step, c.Item2 * step), new(chest.At.X, chest.At.Z)) < 2.5f))
                    Interlocked.Increment(ref reached);
            }
        });
        output.WriteLine($"{reached} of {chests} chests");
        Assert.True(chests > 40 && reached > chests * 0.9f, $"{reached} of {chests}");
    }
}
