using System.Collections.Concurrent;
using System.Numerics;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Arches, caves, stone forests, archipelagos and volcanoes.</summary>
public class LandformTests(ITestOutputHelper output)
{
    [Fact]
    public void No_rock_ever_hangs_on_ground_that_is_not_there()
    {
        // Many more than elsewhere, as only a few in a hundred are close enough to an edge for it to matter
        int arches = 0, built = 0;
        Parallel.For(1, 4000, i =>
        {
            float radius = (i % 3) switch { 0 => 160f, 1 => 60f, _ => 110f } + IslandShape.Themed;
            if (IslandShape.ThemeOf((uint)i * 31u, radius) != IslandTheme.Wild)
                return;
            var s = new IslandShape((uint)i * 31u, radius);
            if (s.Landform == Landform.Arch)
            {
                Interlocked.Increment(ref arches);
                if (s.Relic != null)
                    Interlocked.Increment(ref built);
            }
            Assert.All(s.Relic?.Crags ?? [], c => Assert.True(Array.TrueForAll(c.Points, p => float.IsFinite(p.X + p.Y + p.Z)), Name(s)));
            Assert.All(s.Relic?.Solids ?? [], b => Assert.True(float.IsFinite(b.Center.LengthSquared() + b.Size.LengthSquared() + b.Turn.LengthSquared()), Name(s)));
        });
        output.WriteLine($"{built} of {arches} arches");
        Assert.True(built > arches * 0.85f);
    }

    /// <summary>The first few wild islands of each kind.</summary>
    private static readonly ILookup<Landform, IslandShape> Some = ParallelEnumerable.Range(1, 900).AsOrdered()
        .Select(i => ((uint)i * 4177u, (i % 4) switch { 0 => 150f, 1 => 52f, 2 => 70f, _ => 92f } + IslandShape.Themed)).Where(i => IslandShape.ThemeOf(i.Item1, i.Item2) == IslandTheme.Wild)
        .Select(i => new IslandShape(i.Item1, i.Item2)).ToLookup(s => s.Landform);

    private static string Name(IslandShape s) => $"{s.Landform} {s.Seed} {s.Radius}";

    private static TownTests.Walker From(IslandShape s, Vector2 at) =>
        new(s.Relic!.Solids, s.Radius, at, p => s.GroundAt(p.X, p.Y) is var y && float.IsFinite(y) ? y : -60f);

    [Fact]
    public void Every_kind_occurs_and_most_islands_have_none()
    {
        foreach (var kind in Enum.GetValues<Landform>())
            output.WriteLine($"{kind}: {Some[kind].Count()}, {Some[kind].Count(s => s.Relic is { Crags.Count: > 0 })} with rocks");
        Assert.All(Enum.GetValues<Landform>(), k => Assert.NotEmpty(Some[k]));
        int all = Some.Sum(g => g.Count());
        Assert.InRange(Some[Landform.None].Count(), all * 0.2f, all * 0.7f);
        foreach (var kind in new[] { Landform.Arch, Landform.Cave, Landform.Pillars, Landform.Islets, Landform.Hanging })
            Assert.True(Some[kind].Count(s => s.Relic is { Crags.Count: > 0 }) >= Some[kind].Count() * 0.9f, $"{kind}");
        for (uint seed = 1; seed < 60; seed++)
            Assert.Equal(Landform.None, new IslandShape(seed, 60f + IslandShape.LaidThemed).Landform);
    }

    [Fact]
    public void Everyone_gets_the_same_rocks()
    {
        foreach (var s in Some.Where(g => g.Key != Landform.None).SelectMany(g => g.Take(6)))
        {
            var again = new IslandShape(s.Seed, s.Radius);
            Assert.Equal(s.Walls, again.Walls);
            Assert.Equal(s.Relic?.Crags.SelectMany(c => c.Points) ?? [], again.Relic?.Crags.SelectMany(c => c.Points) ?? []);
        }
    }

    [Fact]
    public void Rocks_are_whole_and_belong_to_their_island()
    {
        foreach (var s in Some.SelectMany(g => g))
            foreach (var crag in s.Relic?.Crags ?? [])
            {
                Assert.All(crag.Points, p => Assert.True(float.IsFinite(p.X + p.Y + p.Z) && new Vector2(p.X, p.Z).Length() < s.Radius * 1.12f, $"{Name(s)}: {p}"));
                Assert.All(crag.Corners, c => Assert.InRange(c, 0, crag.Points.Length - 1));
                Assert.Equal(crag.Points.Length, crag.Light.Length);
            }
    }

    [Fact]
    public void Caves_can_be_entered_and_the_chest_reached()
    {
        var problems = new ConcurrentBag<string>();
        var some = Some[Landform.Cave].Where(s => s.Relic?.Plots.Count == 1).Take(24).ToList();
        Parallel.ForEach(some, s =>
        {
            var plot = s.Relic!.Plots[0];
            var before = plot.At + new Vector2(MathF.Sin(plot.Yaw), MathF.Cos(plot.Yaw)) * 11f;
            var walker = From(s, before);
            if (!s.Chests.Any(c => Vector2.Distance(new(c.At.X, c.At.Z), plot.At) < 6f && walker.Reached(c.At, 1.4f, 0.9f)))
                problems.Add(Name(s));
        });
        Assert.True(some.Count >= 10);
        Assert.Empty(problems);
    }

    [Fact]
    public void One_can_walk_below_an_arch()
    {
        var problems = new ConcurrentBag<string>();
        var some = Some[Landform.Arch].Where(s => s.Relic != null).Take(24).ToList();
        Parallel.ForEach(some, s =>
        {
            Vector2 a = s.Relic!.Plots[0].At, b = s.Relic.Plots[1].At, middle = (a + b) / 2f, ahead = Vector2.Normalize(new(b.Y - a.Y, a.X - b.X));
            var walker = From(s, middle + ahead * 5f);
            if (!walker.Reached(new Vector3(middle.X, s.GroundAt(middle.X, middle.Y), middle.Y), 0.5f, 0.6f))
                problems.Add(Name(s));
        });
        Assert.NotEmpty(some);
        Assert.Empty(problems);
    }

    [Fact]
    public void Bridges_lead_to_all_but_one_of_the_small_islands()
    {
        var problems = new ConcurrentBag<string>();
        int all = 0, most = 0;
        var some = Some[Landform.Islets].Where(s => s.Relic != null).Take(12).ToList();
        Parallel.ForEach(some, s =>
        {
            // From the land at the end of each bridge
            var ends = s.Relic!.Plots.Select(p => From(s, p.At - Vector2.Normalize(p.At) * 1.5f)).ToList();
            int there = s.Relic.Crags.Count(c => ends.Exists(w => w.Reached(c.Points[0], c.Points.Max(p => Vector2.Distance(new(p.X, p.Z), new(c.Points[0].X, c.Points[0].Z))) * 0.7f, 0.2f)));
            Interlocked.Add(ref all, s.Relic.Crags.Count);
            Interlocked.Add(ref most, there);
            if (there < s.Relic.Crags.Count - 1)
                problems.Add($"{Name(s)}: {there} of {s.Relic.Crags.Count}");
        });
        output.WriteLine($"{most} of {all} on {some.Count} islands");
        foreach (string p in problems)
            output.WriteLine(p);
        Assert.NotEmpty(some);
        Assert.Empty(problems);
    }

    [Fact]
    public void One_can_climb_from_the_land_to_the_chest_on_the_last_rock()
    {
        var problems = new ConcurrentBag<string>();
        var some = Some[Landform.Hanging].Where(s => s.Relic != null).Take(16).ToList();
        Parallel.ForEach(some, s =>
        {
            var chest = s.Relic!.Chests.Single();
            Assert.Contains(chest, s.Chests);
            var start = s.Relic.Plots[0].At;
            if (!From(s, start - Vector2.Normalize(start) * 1.5f).Reached(chest.At, 1.4f, 0.9f))
                problems.Add($"{Name(s)}: no way to {chest.At}");
            Assert.All(s.Relic.Hangs, h => Assert.True(float.IsFinite(h.At.X + h.At.Y + h.At.Z + h.Way.X + h.Way.Y + h.Length) && h.Length > 0.1f, $"{Name(s)}: {h}"));
            Assert.True(chest.At.Y > s.GroundAt(start.X, start.Y) + 6f, $"{Name(s)}: only {chest.At.Y - s.GroundAt(start.X, start.Y)} up");
        });
        foreach (string p in problems)
            output.WriteLine(p);
        Assert.True(some.Count >= 8);
        Assert.Empty(problems);
    }

    [Fact]
    public void One_can_walk_down_a_shaft_to_both_chests_and_out_again()
    {
        var problems = new ConcurrentBag<string>();
        var some = Some[Landform.Shaft].Take(12).ToList();
        Parallel.ForEach(some, s =>
        {
            var chests = s.Relic!.Chests;
            Assert.True(s.GroundAt(0f, 0f) < -s.PitDeep + 3f, $"{Name(s)}: only {s.GroundAt(0f, 0f)} deep");
            foreach (var below in s.Vertices.Skip(s.Vertices.Length / 2).Where(v => new Vector2(v.X, v.Z).Length() < s.PitWide))
                if (below.Y > s.GroundAt(below.X, below.Z) - 1.5f)
                    problems.Add($"{Name(s)}: {below} is only {s.GroundAt(below.X, below.Z) - below.Y} below the shaft");
            // Vines begin at the edge of the wall and hang into the shaft, clear of the ledge.
            Assert.True(s.Relic.Hangs.Count >= 8, $"{Name(s)}: only {s.Relic.Hangs.Count} vines");
            foreach (var h in s.Relic.Hangs)
                if (new Vector2(h.At.X, h.At.Z) is var lip && (s.GroundAt(lip.X, lip.Y) is var g && MathF.Abs(g - h.At.Y) > 0.4f || lip + h.Way * 3f is var under && s.GroundAt(under.X, under.Y) > h.At.Y - h.Length))
                    problems.Add($"{Name(s)}: a vine at {h.At} isn't at the edge");
            // A fall doesn't count as a way, so it also has to be possible from below to the top.
            var wind = s.Site(SiteKind.Wind).At;
            var out1 = From(s, new Vector2(chests[0].At.X + 2.2f, chests[0].At.Z));
            if (!out1.Reached(wind, s.Radius * 0.2f, 6f))
                problems.Add($"{Name(s)}: no way out");
            var down = From(s, new Vector2(wind.X, wind.Z));
            foreach (var chest in chests)
                if (!down.Reached(chest.At, 1.4f, 0.9f))
                    problems.Add($"{Name(s)}: no way to {chest.At}");
        });
        foreach (string p in problems)
            output.WriteLine(p);
        Assert.True(some.Count >= 6);
        Assert.Empty(problems);
    }

    [Fact]
    public void A_root_leads_up_to_the_chest_on_the_largest_mushroom()
    {
        var problems = new ConcurrentBag<string>();
        var some = Some[Landform.Spores].Take(12).ToList();
        Parallel.ForEach(some, s =>
        {
            var chest = s.Relic!.Chests.Single();
            var at = new Vector2(chest.At.X, chest.At.Z);
            if (!Enumerable.Range(0, 4).Any(i => at + new Vector2(MathF.Sin(i * 1.57f), MathF.Cos(i * 1.57f)) * 6f is var from && float.IsFinite(s.GroundAt(from.X, from.Y)) && From(s, from).Reached(chest.At, 1.4f, 0.9f)))
            {
                var walkers = Enumerable.Range(0, 4).Select(i => at + new Vector2(MathF.Sin(i * 1.57f), MathF.Cos(i * 1.57f)) * 6f).Where(f => float.IsFinite(s.GroundAt(f.X, f.Y))).Select(f => From(s, f)).ToList();
                var steps = s.Relic.Solids.Where(b => b.Size.Y == 0.6f || MathF.Abs(b.Size.X - 1.615f) < 0.02f).ToList();
                string way = string.Concat(steps.Select(b => walkers.Exists(w => w.Reached(b.Center + new Vector3(0f, 0.3f, 0f), 0.5f, 0.6f)) ? "#" : "."));
                int gap = way.LastIndexOf('#') + 1;
                problems.Add($"{Name(s)}: no way up to {chest.At}, {way} {(gap < steps.Count ? steps[gap].Center - chest.At : default)}");
            }
        });
        foreach (string p in problems)
            output.WriteLine(p);
        Assert.True(some.Count >= 5);
        Assert.Empty(problems);
    }

    [Fact]
    public void The_air_is_poison_between_mushrooms_but_not_above_it_where_people_land_or_in_a_cave()
    {
        foreach (var s in Some[Landform.Spores])
        {
            foreach (var air in s.Relic!.Airs)
            {
                Assert.True(s.Foul(air.At), Name(s));
                Assert.False(s.Foul(air.At + new Vector3(0f, BadAir.Depth + 0.5f, 0f)));
                Assert.False(s.Foul(air.At + new Vector3(air.Radius + 0.5f, 0f, 0f)) && s.Relic.Airs.Count == 1);
            }
            foreach (var site in s.Sites)
                Assert.False(s.Foul(site.At), $"{Name(s)}: {site}");
        }
        Assert.Contains(Some[Landform.Spores], s => s.Relic!.Airs.Count >= 3);
        Assert.All(Some[Landform.Cave], s => Assert.False(s.Foul(s.Heart)));
    }

    [Fact]
    public void Lava_stands_in_the_crater_of_a_volcano_and_nothing_grows_there()
    {
        foreach (var s in Some[Landform.Volcano])
        {
            float rim = Enumerable.Range(0, 16).Average(i => s.GroundAt(MathF.Sin(i * MathF.Tau / 16f) * s.Crater, MathF.Cos(i * MathF.Tau / 16f) * s.Crater));
            Assert.True(rim > s.Radius * 0.25f, $"{Name(s)}: only {rim} high");
            Assert.True(s.GroundAt(0f, 0f) < rim - 1f, $"{Name(s)}: {s.GroundAt(0f, 0f)} within {rim}, crater {s.Crater}, {s.Stream.Count} steps from {s.Stream.FirstOrDefault()}");
            if (s.Stream.Count > 0)
                Assert.True(s.Scorches(new Vector2(0.5f, 0.5f)), $"{Name(s)}: no lava");
            Assert.All(s.Rooted.Where(p => p.IsTree), p => Assert.True(new Vector2(p.Position.X, p.Position.Z).Length() > s.Radius * 0.3f));
        }
        Assert.True(Some[Landform.Volcano].Count(s => s.Stream.Count > 0) >= Some[Landform.Volcano].Count() * 0.9f);
    }
}
