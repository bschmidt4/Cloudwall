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
            var island = new IslandShape(seed, seed % 3 == 0 ? 160 : 50);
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

    internal static WorldIslands Islands(int seed, WorldChanges? saved = null, uint tick = 1) => new(GatherTests.Land, Rules, saved, tick, LivingTests.Real.PoorestGlide, new Random(seed));

    [Fact]
    public void The_way_to_the_cliffs_is_measured_to_the_nearest_of_all_places_on_the_edge()
    {
        var islands = Islands(1);
        var land = GatherTests.Land;
        int count = (int)(land.Radius * MathF.Tau / 4f);
        var rim = Enumerable.Range(0, count).Select(i => MathF.Tau * i / count).Select(a => new Vector2(MathF.Cos(a), MathF.Sin(a))).Select(w => w * land.EdgeRadius(w.X, w.Y)).ToArray();
        var random = new Random(3);
        for (int i = 0; i < 2000; i++)
        {
            var at = new Vector2(random.NextSingle() * 2f - 1f, random.NextSingle() * 2f - 1f) * land.Radius * (i % 2 == 0 ? 1.4f : 4f);
            Assert.Equal(rim.Min(r => Vector2.Distance(r, at)) - 20f, islands.GapAt(at, 20f), 0.01f);
        }
    }

    [Fact]
    public void Islands_pass_every_part_of_the_cliffs_close_enough_to_glide_to()
    {
        var sides = new HashSet<int>();
        for (int world = 0; world < 12; world++)
        {
            var islands = Islands(world);
            Assert.Equal(Rules.Count, NearOnes(islands).Count);
            foreach (var island in NearOnes(islands))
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
                    if (frame.FallsAt == 0)
                        Assert.InRange(least, Rules.LeastGap - 3f, Rules.MostGap + 8f);
                    float stay = float.Lerp(Rules.LeastStay, Rules.MostStay, (frame.Radius - Rules.LeastRadius) / (Rules.MostRadius - Rules.LeastRadius));
                    Assert.InRange(reached / 30f / 60f, stay * 0.9f - 1f, stay * 1.1f + 1f);
                }
                // Its wind ends above any cliff nearby, and its middle is below all of them.
                var (low, high) = islands.CliffsBy(frame, leaves);
                var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
                float top = frame.Origin.Y + frame.WindFrom.Y + frame.Wind;
                Assert.True(frame.Origin.Y + shape.Heart.Y <= low - Rules.Below + 0.1f);
                Assert.True(top >= high + Rules.WindAbove - 0.1f);
                // Nor does it carry anyone much higher than they have breath for.
                if (high >= low)
                    Assert.InRange(top - high, 0f, 95f);
                // From there someone gets home until the very end.
                for (uint t = 1; t <= leaves; t += 300)
                    if (islands.GapAt(new(frame.PositionAt(t).X, frame.PositionAt(t).Z), frame.Radius) <= Rules.Reach)
                        Assert.Equal((ushort)0, islands.LandingFrom(frame.PositionAt(t) + frame.WindFrom with { Y = frame.WindFrom.Y + frame.Wind - 1f }, LivingTests.Real.PoorestGlide + 0.1f, Locomotion.MaxStamina, uint.MaxValue)?.Frame);
                sides.Add((int)((MathF.Atan2(from.Z, from.X) + MathF.PI) / MathF.Tau * 7.99f));
            }
        }
        Assert.Equal(8, sides.Count);
    }

    private static List<WorldIslands.Island> NearOnes(WorldIslands islands) => [.. islands.All.Values.Where(i => !i.Shape.Far)];

    [Fact]
    public void Large_islands_stay_far_out_and_for_as_long_as_their_size_says()
    {
        var far = Rules.Far!;
        int falling = 0, seen = 0;
        for (int world = 0; world < 20; world++)
        {
            var islands = Islands(world);
            Assert.InRange(islands.All.Count - NearOnes(islands).Count, 1, far.Count);
            foreach (var island in islands.All.Values.Where(i => i.Shape.Far))
            {
                var frame = island.Frame;
                Assert.InRange(frame.Radius, far.LeastRadius, far.MostRadius);
                Assert.InRange(island.Shape.Chests.Count, island.Shape.Theme == Cloudwall.Shared.World.Towns.IslandTheme.Vault ? 4 : 0, island.Shape.Theme == Cloudwall.Shared.World.Towns.IslandTheme.Vault ? 9 : 16);
                seen++;
                falling += frame.FallsAt != 0 ? 1 : 0;
                for (uint t = 1; t < island.LeavesAt; t += 3000)
                    Assert.True(islands.GapAt(new(frame.PositionAt(t).X, frame.PositionAt(t).Z), frame.Radius) > far.LeastGap - 3f);
                // It has already come part of the way.
                float stay = float.Lerp(far.LeastStay, far.MostStay, (frame.Radius - far.LeastRadius) / (far.MostRadius - far.LeastRadius));
                Assert.InRange(island.LeavesAt / 30f / 60f, 0f, stay * 1.6f);
                Assert.True(island.LeavesAt < island.LostAt && island.LostAt < island.GoneAt && frame.LeavesAt == island.LeavesAt);
            }
        }
        Assert.InRange(falling, seen / 10, seen / 2);
    }

    [Fact]
    public void Some_islands_break_loose_and_fall()
    {
        var island = Enumerable.Range(0, 20).SelectMany(w => NearOnes(Islands(w))).First(i => i.Frame.FallsAt != 0);
        var frame = island.Frame;
        Assert.Equal((frame.FallsAt, frame.FallsAt + MovingFrame.FallTicks), (island.LeavesAt, island.LostAt));
        Assert.Equal(frame.Origin.Y, frame.PositionAt(frame.FallsAt).Y);
        // Slowly at first, so that whoever is quick still gets away, and far below everything in the end.
        Assert.InRange(frame.Origin.Y - frame.PositionAt(frame.FallsAt + 10 * 30).Y, 10f, 25f);
        Assert.InRange(frame.Origin.Y - frame.PositionAt(island.LostAt).Y, 300f, 450f);
        // How fast it falls is how its place changes.
        double then = frame.FallsAt + 700;
        Assert.True(Vector3.Distance((frame.PositionAt(then + 1) - frame.PositionAt(then - 1)) * 15f, frame.VelocityAt(then)) < 0.05f);
        // Nobody who jumps off changes how fast they really move.
        var frames = new FrameTable();
        frames.Set(frame);
        var s = new MoveState { Frame = frame.Id, Position = new Vector3(frame.Radius + 6.1f, 0f, 0f), Velocity = new Vector3(3f, 0f, 0f) };
        frames.Reframe(ref s, then, new FlatCollision());
        Assert.Equal(0, s.Frame);
        Assert.True(Vector3.Distance(s.Velocity, frame.VelocityAt(then) + new Vector3(3f, 0f, 0f)) < 0.001f);
        // What the server tells everyone is enough to know that.
        var w = new PacketWriter();
        frame.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(frame with { Open = false }, MovingFrame.Read(ref r));
    }

    [Fact]
    public void Islands_are_only_in_the_clouds_while_nobody_can_be_aboard()
    {
        int rose = 0, sank = 0;
        for (int world = 0; world < 5; world++)
        {
            var islands = Islands(world);
            foreach (var island in islands.All.Values)
            {
                var frame = island.Frame;
                float lostAt = island.Shape.Far ? Rules.Far!.LostAt : Rules.LostAt;
                for (uint t = 1; t < island.GoneAt; t += 300)
                {
                    float sunk = frame.SunkAt(t);
                    if (t < island.LostAt && islands.GapAt(new(frame.PositionAt(t).X, frame.PositionAt(t).Z), frame.Radius) <= lostAt + 15f)
                        Assert.True(sunk == 0f, $"{world}: {island.Id} is {sunk} m too low at {t}");
                    // Everything on it is moved along with it, so its place says it all.
                    Assert.Equal(frame.RouteAt(t).Y - sunk, frame.PositionAt(t).Y, 0.001f);
                    if (sunk > 0f && frame.FellFor(t + 1) == 0f)
                        Assert.True(Vector3.Distance((frame.PositionAt(t + 1.0) - frame.PositionAt(t - 1.0)) * 15f, frame.VelocityAt(t)) < 0.06f);
                    (rose, sank) = (rose + (sunk > 0f && t < island.LeavesAt ? 1 : 0), sank + (sunk > 0f && t > island.LostAt ? 1 : 0));
                }
                // Nobody sees one of them go.
                if (frame.FallsAt == 0)
                    Assert.True(frame.PositionAt(island.GoneAt).Y + island.Shape.Highest < -130f, $"{world}: {island.Id} is still at {frame.PositionAt(island.GoneAt).Y}");
                var held = frame with { Held = (2000, 9000) };
                Assert.Equal(frame.SunkAt(20_000), held.SunkAt(27_000), 0.01f);
            }
        }
        Assert.True(rose > 20 && sank > 20, $"{rose} and {sank}");
    }

    [Fact]
    public void Small_and_large_islands_have_room_for_everything()
    {
        for (uint seed = 0; seed < 200; seed++)
            foreach (float radius in new[] { 45f, 50f, 110f, 200f })
            {
                var shape = new IslandShape(seed, radius);
                Assert.True(shape.Sites.Any(s => s.Kind == SiteKind.Vault) && shape.Sites.Any(s => s.Kind == SiteKind.Wind) && shape.Chests.Count >= (shape.Far ? 4 : 1), $"{seed} of {radius} m has {shape.Sites.Count} sites");
                Assert.InRange(shape.Highest, 0f, MathF.Max(45f, radius * 0.5f));
                foreach (var site in shape.Sites)
                    for (int i = 0; i < 12; i++)
                        Assert.InRange(shape.GroundAt(site.At.X + MathF.Cos(i * MathF.Tau / 12f) * site.Radius, site.At.Z + MathF.Sin(i * MathF.Tau / 12f) * site.Radius) - site.At.Y, -0.5f, 0.5f);
            }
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
            Assert.InRange(NearOnes(islands).Count, Rules.Count - 2, Rules.Count);
            Assert.InRange(islands.All.Count - NearOnes(islands).Count, 0, Rules.Far!.Count);
            // Those that fall are out of everyone's way.
            var frames = islands.All.Values.Where(i => tick < i.LeavesAt || i.Frame.FallsAt == 0).Select(i => i.Frame).ToList();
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
    public void A_falling_island_takes_only_those_along_who_stand_on_it()
    {
        var islands = Islands(3);
        var island = islands.Drop(NearOnes(islands).First().Id, 1000);
        var frames = new FrameTable();
        frames.Set(island.Frame);
        var ground = island.Shape.Heart;
        ushort On(Vector3 local, double tick) => frames.FrameFor(frames.At(island.Id, tick).Middle + local, island.Id, tick);
        Vector3 high = ground with { Y = island.Shape.Highest + 14f };
        Assert.Equal(island.Id, On(high, 1000));
        Assert.Equal(0, On(high, 1001));
        Assert.Equal(island.Id, On(ground, 1300));
        Assert.Equal(island.Id, On(ground + new Vector3(0f, 2f, 0f), 1300));
    }

    [Fact]
    public void Nobody_who_falls_asleep_in_the_air_is_put_on_an_island_that_falls()
    {
        var islands = Islands(3);
        var island = NearOnes(islands).First(i => i.Frame.FallsAt == 0);
        Vector3 above = island.Frame.PositionAt(1) + new Vector3(0f, 90f, 0f);
        Assert.Equal(island.Id, islands.LandingFrom(above, 5f, Locomotion.MaxStamina, 1)?.Frame);
        islands.Drop(island.Id, 40);
        Assert.NotEqual(island.Id, islands.LandingFrom(above, 5f, Locomotion.MaxStamina, 41)?.Frame);
        // Nor on one that will by the time they get there.
        islands.Drop(island.Id, 45);
        Vector3 beside = above + new Vector3(island.Frame.Radius + 40f, 0f, 0f);
        Assert.NotEqual(island.Id, islands.LandingFrom(beside, 5f, Locomotion.MaxStamina, 1)?.Frame);
    }

    [Fact]
    public void An_island_goes_on_falling_after_a_restart_from_where_it_was()
    {
        var before = Islands(5);
        ushort id = NearOnes(before).First().Id;
        var fell = before.Drop(id, 1000);
        // Twice, as the second time it doesn't begin at full height.
        uint tick = 1000 + 600, start = 7;
        for (int i = 0; i < 2; i++)
        {
            var changes = new WorldChanges();
            before.Collect(changes, tick);
            var after = Islands(6, changes, start);
            var now = after.All[id];
            foreach (uint later in new[] { 0u, 90u, 300u })
            {
                Assert.True(Vector3.Distance(fell.Frame.PositionAt(tick + later), now.Frame.PositionAt(start + later)) < 0.1f);
                Assert.True(Vector3.Distance(fell.Frame.VelocityAt(tick + later), now.Frame.VelocityAt(start + later)) < 0.01f);
            }
            Assert.Equal(fell.LostAt - tick, now.LostAt - start);
            (before, fell, tick, start) = (after, now, start + 200, 30);
        }
    }

    [Fact]
    public void The_largest_islands_have_some_of_everything_that_grows_there()
    {
        var wild = LivingTests.Real.Wild!;
        for (uint seed = 1; seed < 40; seed++)
        {
            var shape = IslandShape.Of(seed, 200f);
            var small = shape.Small(wild).Select(p => p.Kind).ToHashSet();
            Assert.Contains(PropKind.Branch, small);
            Assert.Contains(PropKind.Stone, small);
            // Whatever is rare enough on the land may be missing.
            foreach (var plant in wild.Plants.Where(p => p.Grows.GetValueOrDefault(shape.Biome) > 0.004f))
                Assert.Contains(plant.Kind, small);
        }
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
            Assert.InRange((long)was.LeavesAt - 9001 - (now.LeavesAt - 50), was.LeavesAt < 9001 ? long.MinValue : -900, 900);
            if (was.Frame.FallsAt > 9001)
                Assert.Equal(was.Frame.FallsAt - 9001, now.Frame.FallsAt - 50);
            else
                Assert.Equal(was.Frame.FallsAt == 0, now.Frame.FallsAt == 0);
        }
        Assert.Contains(after.All.Values, i => i.Frame.FallsAt != 0);
    }
}
