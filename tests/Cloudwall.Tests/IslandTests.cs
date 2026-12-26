using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

public class IslandTests
{
    [Fact]
    public void Same_seed_same_island_and_different_seeds_differ()
    {
        var a = new IslandShape(5, 40);
        Assert.Equal(a.Vertices, new IslandShape(5, 40).Vertices);
        Assert.NotEqual(a.Vertices, new IslandShape(6, 40).Vertices);
    }

    [Fact]
    public void Island_is_watertight_apart_from_the_shared_rim()
    {
        for (uint seed = 0; seed < 30; seed++)
        {
            var island = new IslandShape(seed, 50);
            // Every edge must be shared by exactly two triangles, or players could fall through.
            var edges = new Dictionary<(System.Numerics.Vector3, System.Numerics.Vector3), int>();
            for (int i = 0; i < island.Indices.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    var from = island.Vertices[island.Indices[i + k]];
                    var to = island.Vertices[island.Indices[i + (k + 1) % 3]];
                    edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                }
            Assert.All(edges, e => Assert.True(e.Value == 1 && edges.ContainsKey((e.Key.Item2, e.Key.Item1))));
        }
    }

    [Fact]
    public void Islands_have_level_places_for_what_stands_on_them()
    {
        var styles = new HashSet<(IslandStyle, Biome)>();
        var names = new HashSet<string>();
        for (uint seed = 0; seed < 300; seed++)
        {
            var island = new IslandShape(seed, 55 + seed % 31);
            styles.Add((island.Style, island.Biome));
            names.Add(island.Name);
            Assert.True(island.Sites.Count >= 4, $"{seed} has {island.Sites.Count} sites");
            Assert.InRange(island.Highest, 0f, 45f);
            foreach (var site in island.Sites)
                for (int i = 0; i <= 24; i++)
                {
                    float a = MathF.Tau * i / 24f, far = i == 24 ? 0f : site.Radius;
                    Assert.InRange(island.GroundAt(site.At.X + MathF.Cos(a) * far, site.At.Z + MathF.Sin(a) * far) - site.At.Y, -0.3f, 0.3f);
                }
        }
        Assert.Equal(25, styles.Count);
        Assert.True(names.Count > 280);
    }

    [Fact]
    public void The_height_of_the_ground_is_that_of_its_triangles()
    {
        var island = new IslandShape(11, 60);
        Assert.True(float.IsNaN(island.GroundAt(70f, 0f)));
        for (int i = 0; i < island.TopIndexCount; i += 3)
        {
            Vector3 a = island.Vertices[island.Indices[i]], b = island.Vertices[island.Indices[i + 1]], c = island.Vertices[island.Indices[i + 2]], middle = (a + b + c) / 3f;
            Assert.Equal(middle.Y, island.GroundAt(middle.X, middle.Z), 0.01f);
        }
    }

    private static readonly IslandRules Rules = LivingTests.Real.Islands!;

    private static WorldIslands Islands(int seed, WorldChanges? saved = null, uint tick = 1) => new(GatherTests.Land, Rules, saved, tick, LivingTests.Real.PoorestGlide, new Random(seed));

    [Fact]
    public void Islands_pass_every_part_of_the_cliffs_close_enough_to_glide_to()
    {
        var sides = new HashSet<int>();
        for (int world = 0; world < 12; world++)
        {
            var islands = Islands(world);
            Assert.Equal(Rules.Count, islands.All.Count);
            foreach (var island in islands.All.Values)
            {
                var (frame, _, leaves, lost, gone) = island;
                Assert.True(leaves < lost && lost < gone && frame.LeavesAt == leaves);
                float least = float.MaxValue;
                uint reached = 0;
                for (uint t = 1; t < gone; t += 150)
                {
                    Vector3 at = frame.PositionAt(t);
                    float gap = islands.GapAt(new(at.X, at.Z), frame.Radius);
                    least = MathF.Min(least, gap);
                    if (gap <= Rules.Reach)
                        reached += 150;
                    Assert.True(gap > Rules.LeastGap - 3f);
                }
                if (frame.PositionAt(1) is var from && islands.GapAt(new(from.X, from.Z), frame.Radius) > Rules.Reach && Vector3.Dot(from, frame.Velocity) < 0f)
                {
                    Assert.InRange(least, Rules.LeastGap - 3f, Rules.MostGap + 8f);
                    Assert.InRange(reached / 30f / 60f, 7f, 40f);
                }
                // Its wind ends above any cliff nearby, and its middle is below all of them.
                var (low, high) = islands.CliffsBy(frame, leaves);
                var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
                float top = frame.Origin.Y + frame.WindFrom.Y + frame.Wind;
                Assert.True(frame.Origin.Y + shape.Site(SiteKind.Vault).At.Y <= low - Rules.Below + 0.1f);
                Assert.True(top >= high + Rules.WindAbove - 0.1f);
                // Nor does it carry anyone much higher than they have breath for.
                if (high >= low)
                    Assert.InRange(top - high, 0f, 90f);
                // From there someone gets home until the very end.
                for (uint t = 1; t <= leaves; t += 300)
                    if (islands.GapAt(new(frame.PositionAt(t).X, frame.PositionAt(t).Z), frame.Radius) <= Rules.Reach)
                        Assert.Equal((ushort)0, islands.LandingFrom(frame.PositionAt(t) + frame.WindFrom with { Y = frame.WindFrom.Y + frame.Wind - 1f }, LivingTests.Real.PoorestGlide + 0.1f, Locomotion.MaxStamina, uint.MaxValue)?.Frame);
                sides.Add((int)((MathF.Atan2(from.Z, from.X) + MathF.PI) / MathF.Tau * 7.99f));
            }
        }
        Assert.Equal(8, sides.Count);
    }

    [Fact]
    public void Islands_leave_for_good_and_others_come_without_ever_touching()
    {
        var islands = Islands(3);
        var seen = new HashSet<ushort>(islands.All.Keys);
        uint tick = 1;
        for (int s = 0; s < 6 * 3600; s += 20)
        {
            for (int i = 0; i < 20; i++)
                islands.Update(tick += 30);
            seen.UnionWith(islands.All.Keys);
            Assert.InRange(islands.All.Count, Rules.Count - 2, Rules.Count);
            var frames = islands.All.Values.Select(i => i.Frame).ToList();
            foreach (var a in frames)
                foreach (var b in frames)
                    if (a != b)
                        Assert.True(Vector3.Distance(a.PositionAt(tick), b.PositionAt(tick)) > a.Radius + b.Radius + 40f);
        }
        Assert.InRange(seen.Count, 20, 100);
        Assert.Equal(seen.Count, seen.Max());
    }

    [Fact]
    public void Whoever_stays_aboard_too_long_is_lost_with_everything_awake_or_asleep()
    {
        var land = GatherTests.Land.Starts[0];
        var s = new GatherTests.Session(new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z), data: LivingTests.Real, islands: true);
        var (ann, ben, cat) = (s.Join("Ann"), s.Join("Ben"), s.Join("Cat"));
        foreach (var c in s.Clients)
            c.GiveItem(LivingTests.Real.Find("stone")!.Index, 5);
        s.Run(20);
        Assert.Equal(s.Server.Islands!.All.Keys.Order(), ann.Frames.All.Select(f => f.Id).Order());
        var island = s.Server.Islands.All.Values.MaxBy(i => i.LostAt)!;
        var deaths = new List<(string, DeathCause)>();
        ann.Died += (cause, _) => deaths.Add(("Ann", cause));
        cat.Died += (cause, _) => deaths.Add(("Cat", cause));
        // The world waits until just before it is too late.
        s.Server.CurrentTick = island.LostAt / 30 * 30 - 25;
        var shape = new IslandShape(island.Frame.ShapeSeed, island.Frame.Radius);
        s.Server.PutAboard(ann.LocalId, island.Id, new Vector3(0f, shape.GroundAt(0f, 0f) + 0.1f, 0f));
        s.Server.PutAboard(ben.LocalId, island.Id, new Vector3(5f, shape.GroundAt(5f, 0f) + 0.1f, 0f));
        s.Run(2);
        s.Clients.Remove(ben);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(15);
        Assert.Empty(deaths);
        s.Run(45);
        Assert.Equal([("Ann", DeathCause.Lost)], deaths);
        Assert.Equal((0, 5), (ann.Pack.CountOf(LivingTests.Real.Find("stone")!.Index), cat.Pack.CountOf(LivingTests.Real.Find("stone")!.Index)));
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.FrameOf(id) == island.Id || s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop);
        // And then the island itself is gone, for everyone.
        s.Server.CurrentTick = island.GoneAt / 30 * 30 + 1;
        s.Run(40);
        Assert.DoesNotContain(island.Id, ann.Frames.All.Select(f => f.Id));
        Sleep? told = null;
        var back = new ClientSession(s.Net.AddClient(), "Ben", null, GatherTests.Land);
        back.Slept += sleep => told = sleep;
        s.Clients.Add(back);
        s.Run(20);
        Assert.Equal((SleepFate.Killed, DeathCause.Lost), (told!.Value.Fate, told.Value.Cause));
        Assert.True(back.Pack.Empty);
    }

    [Fact]
    public void Islands_go_on_where_they_were_after_a_restart()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "world.db");
        var before = Islands(5);
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges();
            before.Collect(changes, 9001);
            store.Save(changes);
        }
        using var again = new SqliteWorldStore(path);
        var saved = again.Load();
        var after = Islands(6, saved, 50);
        Assert.Equal(before.NextId, after.NextId);
        Assert.Equal(before.All.Keys.Order(), after.All.Keys.Order());
        foreach (var (id, was) in before.All)
        {
            var now = after.All[id];
            Assert.Equal((was.Secret, was.Frame.ShapeSeed, was.Frame.Wind, was.Frame.Radius, was.Frame.Above), (now.Secret, now.Frame.ShapeSeed, now.Frame.Wind, now.Frame.Radius, now.Frame.Above));
            Assert.True(Vector3.Distance(was.Frame.PositionAt(9001 + 600), now.Frame.PositionAt(50 + 600)) < 0.05f);
            Assert.InRange((long)was.LeavesAt - 9001 - (now.LeavesAt - 50), was.LeavesAt < 9001 ? long.MinValue : -300, 300);
        }
    }
}
