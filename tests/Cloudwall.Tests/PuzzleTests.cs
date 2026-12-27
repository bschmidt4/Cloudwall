using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>The puzzles on cloud islands. Here a program solves them, with nothing but what a player could find out.</summary>
public sealed class PuzzleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-puzzle").FullName;
    private readonly List<SqliteWorldStore> _stores = [];
    public void Dispose()
    {
        _stores.ForEach(s => s.Dispose());
        Directory.Delete(_folder, true);
    }

    /// <summary>
    /// Touches stones until the puzzle is solved. First finds out what each does by touching it once, and then looks for the shortest way.
    /// </summary>
    /// <param name="look">How the stones stand now.</param>
    /// <returns>How many touches it took after finding out.</returns>
    private static int Solve(IslandShape shape, Func<byte[]> look, Action<int> touch, Func<bool> solved, Func<IEnumerable<(byte Place, Rune Rune)>> clues)
    {
        if (shape.Puzzle == PuzzleKind.Order)
        {
            var order = clues().ToDictionary(c => c.Place, c => c.Rune);
            for (byte i = 0; i < IslandShape.OrderLength; i++)
                touch(Enumerable.Range(0, shape.Stones.Count).Single(s => shape.Stones[s].Rune == order[i]));
            return IslandShape.OrderLength;
        }
        int count = shape.Stones.Count, turns = shape.Puzzle == PuzzleKind.Glow ? 2 : 4;
        var does = new int[count][];
        for (int i = 0; i < count; i++)
        {
            byte[] before = look();
            touch(i);
            if (solved())
                return 0;
            byte[] after = look();
            does[i] = [.. after.Select((s, k) => (s - before[k] + turns) % turns)];
        }
        int Number(byte[] s) => s.Aggregate(0, (n, v) => n * turns + v);
        byte[] start = look();
        var from = new Dictionary<int, (int Before, int Stone)> { [Number(start)] = (-1, -1) };
        var next = new Queue<byte[]>([start]);
        while (next.TryDequeue(out var now))
        {
            if (shape.Puzzle == PuzzleKind.Glow ? now.All(s => s == 1) : shape.Trace(now))
            {
                var way = new List<int>();
                for (int at = Number(now); from[at].Stone >= 0; at = from[at].Before)
                    way.Add(from[at].Stone);
                way.Reverse();
                way.ForEach(touch);
                return way.Count;
            }
            for (int i = 0; i < count; i++)
            {
                byte[] then = [.. now.Select((s, k) => (byte)((s + does[i][k]) % turns))];
                if (from.TryAdd(Number(then), (Number(now), i)))
                    next.Enqueue(then);
            }
        }
        return -1;
    }

    [Theory]
    [InlineData(PuzzleKind.Glow)]
    [InlineData(PuzzleKind.Order)]
    [InlineData(PuzzleKind.Wind)]
    public void Ten_thousand_puzzles_of_each_kind_can_be_solved(PuzzleKind kind)
    {
        // Working out the ground of an island takes much longer than its puzzle, so each serves for many.
        var shapes = Enumerable.Range(0, 4000).AsParallel().Select(i => new IslandShape((uint)i * 7 + 1, 55 + i % 31)).Where(s => s.Puzzle == kind).Take(500).ToList();
        Assert.Equal(500, shapes.Count);
        Parallel.For(0, 10000, i =>
        {
            var shape = shapes[i % shapes.Count];
            var puzzle = new IslandPuzzle(shape, (ulong)i * 0x9E3779B97F4A7C15UL + 5);
            Assert.False(puzzle.Solved);
            // Nobody gets there with two touches.
            for (int a = 0; a < shape.Stones.Count && i < 500; a++)
                for (int b = 0; b < shape.Stones.Count; b++)
                    Assert.False(new IslandPuzzle(shape, (ulong)i * 0x9E3779B97F4A7C15UL + 5) is var other && other.Touch(a, 1) && (other.Solved || other.Touch(b, 2) && other.Solved));
            uint tick = 1;
            int took = Solve(shape, () => [.. puzzle.State], s => Assert.True(puzzle.Touch(s, tick++)), () => puzzle.Solved, () => Enumerable.Range(0, shape.Tablets.Count).SelectMany(puzzle.Read));
            Assert.True(took >= 0 && puzzle.Solved, $"island {i % shapes.Count}, secret {i}");
        });
    }

    [Fact]
    public void Everything_that_belongs_to_a_puzzle_stands_free_and_can_be_reached()
    {
        var kinds = new HashSet<PuzzleKind>();
        Parallel.For(0, 300, i =>
        {
            var shape = new IslandShape((uint)i, 55 + i % 31);
            lock (kinds)
                kinds.Add(shape.Puzzle);
            Assert.Equal(shape.Walls, new IslandShape((uint)i, 55 + i % 31).Walls);
            Assert.Equal(shape.Puzzle == PuzzleKind.Order ? shape.Chests.Count : 0, shape.Tablets.Count);
            Assert.Equal(shape.Puzzle == PuzzleKind.Wind, shape.Mouth != null);
            Assert.InRange(shape.Stones.Count, 4, 8);
            var all = shape.Stones.Concat(shape.Tablets).Concat(shape.Mouth is { } m ? [m] : []).ToList();
            foreach (var s in all)
            {
                Assert.InRange(shape.GroundAt(s.At.X, s.At.Z) - s.At.Y, -0.3f, 0.3f);
                Assert.DoesNotContain(all, o => o != s && Vector3.Distance(o.At, s.At) < 2.5f);
                Assert.DoesNotContain(shape.Rooted, p => Vector2.Distance(new(p.Position.X, p.Position.Z), new(s.At.X, s.At.Z)) < p.Radius + 1.2f);
                Assert.True(new Vector2(s.At.X - shape.Site(SiteKind.Wind).At.X, s.At.Z - shape.Site(SiteKind.Wind).At.Z).Length() > Locomotion.WindRadius + 1f);
                // Nothing else stands where someone would stand to touch it.
                var front = s.At + Vector3.Transform(new Vector3(0f, 0.9f, 1.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, s.Yaw));
                Assert.All(shape.Walls, w => Assert.True(w.DistanceTo(front) > 0.4f));
            }
            // The door fills the way in, and the chest is behind it.
            Assert.All(shape.Walls, w => Assert.True(w.DistanceTo(shape.Door.Center) > 0.5f));
            Assert.Equal(1f, Vector3.Dot(Vector3.Normalize((shape.Door.Center - shape.VaultChest.At) with { Y = 0f }), Vector3.Transform(Vector3.UnitZ, shape.Door.Turn)), 0.01f);
        });
        Assert.Equal(3, kinds.Count);
    }

    private static void At(GatherTests.Session s, ClientSession who, WorldIslands.Island island, PuzzleStone stone)
    {
        var to = stone.At + Vector3.Transform(new Vector3(0f, 0f, 1.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, stone.Yaw));
        s.Server.PutAboard(who.LocalId, island.Id, to with { Y = island.Shape.GroundAt(to.X, to.Z) + 0.05f });
        s.Run(8);
    }

    [Theory]
    [InlineData(PuzzleKind.Glow)]
    [InlineData(PuzzleKind.Order)]
    [InlineData(PuzzleKind.Wind)]
    public void Players_open_the_vault_once_and_it_stays_open_after_a_restart(PuzzleKind kind)
    {
        string path = Path.Combine(_folder, $"{kind}.db");
        GatherTests.Session? s = null;
        SqliteWorldStore store = null!;
        WorldIslands.Island? island = null;
        for (int i = 0; island == null; i++)
        {
            store = new SqliteWorldStore(path = Path.Combine(_folder, $"{kind}{i}.db"));
            _stores.Add(store);
            s = AboardTests.Start(store);
            island = s.Server.Islands!.All.Values.FirstOrDefault(x => x.Shape.Puzzle == kind);
        }
        ushort id = island.Id;
        var (ann, ben) = (s!.Join("Ann"), s.Join("Ben"));
        At(s, ben, island, island.Shape.Stones[0]);
        Assert.Equal(island.Puzzle.State, ben.PuzzleOn(id)!.Stones);
        // Nothing happens from afar.
        ann.Touch(id, 0);
        s.Run(8);
        Assert.Equal(island.Puzzle.State, ben.PuzzleOn(id)!.Stones);
        var shape = island.Shape;
        for (int t = 0; t < shape.Tablets.Count; t++)
        {
            At(s, ann, island, shape.Tablets[t]);
            ann.Touch(id, ClientSession.FirstTablet + t);
            s.Run(8);
        }
        Assert.Null(ben.CluesFor(id));
        if (kind == PuzzleKind.Order)
        {
            // The wrong order first
            for (int i = 0; i < IslandShape.OrderLength; i++)
            {
                int stone = Enumerable.Range(0, shape.Stones.Count).Single(x => shape.Stones[x].Rune == ann.CluesFor(id)![IslandShape.OrderLength - 1 - i]);
                At(s, ben, island, shape.Stones[stone]);
                ben.Touch(id, stone);
                s.Run(8);
            }
            Assert.True(ann.PuzzleOn(id)!.Wrong);
            s.Run(70);
            Assert.All(ann.PuzzleOn(id)!.Stones, x => Assert.Equal(0, x));
        }
        // A server that is killed halfway goes on from there.
        At(s, ben, island, shape.Stones[0]);
        ben.Touch(id, 0);
        s.Run(8);
        byte[] stood = [.. ben.PuzzleOn(id)!.Stones];
        s.Server.SaveNow();
        var known = ann.CluesFor(id);
        Assert.Equal(stood, store.Load().Islands!.Single(x => x.Id == id).Puzzle);
        var again = AboardTests.Start(store);
        Assert.Equal(stood, again.Server.Islands!.All[id].Puzzle.State);
        island = again.Server.Islands!.All[id];
        ben = again.Join("Ben");
        var dan = again.Join("Dan");
        At(again, ben, island, shape.Stones[0]);
        Assert.Equal(stood, ben.PuzzleOn(id)!.Stones);
        Assert.False(ben.Frames.Get(id)!.Open);
        if (kind == PuzzleKind.Order)
        {
            // Whatever was touched already counts, so use it up.
            for (int i = 1; i < IslandShape.OrderLength; i++)
                Touch(i);
            again.Run(70);
        }
        void Touch(int stone)
        {
            At(again, ben, island, shape.Stones[stone]);
            ben.Touch(id, stone);
            again.Run(8);
        }
        int took = Solve(shape, () => [.. ben.PuzzleOn(id)!.Stones], Touch, () => ben.Frames.Get(id)!.Open, () => known!.Select((r, i) => ((byte)i, r!.Value)));
        Assert.True(took >= 0);
        Assert.True(ben.Frames.Get(id)!.Open);
        // Nobody far away is told, or their game would give away where others are, until they come close.
        Assert.False(dan.Frames.Get(id)!.Open);
        Assert.Null(dan.PuzzleOn(id));
        At(again, dan, island, shape.Stones[1]);
        Assert.True(dan.Frames.Get(id)!.Open);
        // Over and done with
        byte[] end = ben.PuzzleOn(id)!.Stones;
        Touch(1);
        Assert.Equal(end, ben.PuzzleOn(id)!.Stones);
        var chest = again.Objects.Ids.Single(x => again.Objects.FrameOf(x) == id && Vector3.Distance(again.Objects.PoseOf(x)!.Value.Position - again.Server.Frames.PositionAt(id, again.Server.CurrentTick), shape.VaultChest.At) < 0.1f);
        // Those far out hold more, and two essences.
        Assert.Equal(shape.Far ? LivingTests.Real.Treasure!.FarVault!.Picks + 2 : LivingTests.Real.Treasure!.Vault.Picks + 1, again.Objects.ContentsOf(chest)!.Count);
        again.Server.SaveNow();
        var last = AboardTests.Start(store);
        var cat = last.Join("Cat");
        At(last, cat, last.Server.Islands!.All[id], shape.Stones[0]);
        Assert.True(cat.Frames.Get(id)!.Open);
        // Still, when the next island comes and everyone hears of all of them anew.
        last.Server.SetFrame(last.Server.Frames.Get(id)!);
        last.Run(5);
        Assert.True(cat.Frames.Get(id)!.Open);
        Assert.True(last.Server.Islands!.All[id].Puzzle.Solved);
    }

    [Theory]
    [InlineData(PuzzleKind.Glow)]
    [InlineData(PuzzleKind.Order)]
    [InlineData(PuzzleKind.Wind)]
    public void A_puzzle_that_was_solved_right_before_the_server_stopped_counts(PuzzleKind kind)
    {
        var shape = Enumerable.Range(0, 100).Select(i => new IslandShape((uint)i, 60f)).First(x => x.Puzzle == kind);
        var puzzle = new IslandPuzzle(shape, 77);
        uint tick = 1;
        Solve(shape, () => [.. puzzle.State], s => { puzzle.Touch(s, tick++); Assert.Equal(puzzle.Solved, new IslandPuzzle(shape, 77, puzzle.State).Solved); },
            () => puzzle.Solved, () => Enumerable.Range(0, shape.Tablets.Count).SelectMany(puzzle.Read));
        Assert.True(new IslandPuzzle(shape, 77, puzzle.State).Solved);
    }

    [Fact]
    public void What_is_being_saved_does_not_change_any_more()
    {
        var s = AboardTests.Start();
        var island = s.Server.Islands!.All.Values.First();
        var changes = new WorldChanges();
        island.Vaulted = true;
        s.Server.Islands.Collect(changes, 1);
        var saved = changes.Islands!.Single(i => i.Id == island.Id).Puzzle!;
        byte[] then = [.. saved];
        Assert.True(island.Puzzle.Touch(0, 1));
        Assert.Equal(then, saved);
        Assert.NotEqual(then, island.Puzzle.State);
    }

    [Fact]
    public void Whoever_slept_where_a_vault_came_wakes_up_before_its_door()
    {
        var store = new SqliteWorldStore(Path.Combine(_folder, "inside.db"));
        _stores.Add(store);
        var s = AboardTests.Start(store);
        var (ann, ben, cat) = (s.Join("Ann"), s.Join("Ben"), s.Join("Cat"));
        var island = s.Server.Islands!.All.Values.First();
        var shape = island.Shape;
        var middle = shape.Site(SiteKind.Vault).At;
        // Whoever only just came would not be remembered at all.
        s.Run(310);
        var beside = shape.Doorstep + Vector3.Transform(new Vector3(0f, 0f, 2f), shape.Door.Turn);
        s.Server.PutAboard(ann.LocalId, island.Id, middle + new Vector3(0f, 0.05f, 0f));
        s.Server.PutAboard(ben.LocalId, island.Id, shape.Stones[0].At);
        s.Server.PutAboard(cat.LocalId, island.Id, beside);
        Assert.False(shape.Blocked(shape.Doorstep, false));
        Assert.False(shape.Blocked(middle, true));
        s.Server.SaveNow();
        var again = AboardTests.Start(store);
        foreach (string name in new[] { "Ann", "Ben" })
        {
            var back = again.Join(name).Predicted;
            Assert.Equal(island.Id, back.Frame);
            Assert.True(Vector3.Distance(back.Position, shape.Doorstep) < 0.6f, $"{name} is {Vector3.Distance(back.Position, shape.Doorstep)} m away");
        }
        Assert.True(Vector3.Distance(again.Join("Cat").Predicted.Position, beside) < 0.6f);
    }

    [Fact]
    public void Nobody_is_told_what_they_have_to_find_out()
    {
        var s = AboardTests.Start();
        var ann = s.Join("Ann");
        foreach (var island in s.Server.Islands!.All.Values)
        {
            // The secret is only ever used on the server, and what was sent so far says nothing about the order.
            Assert.Null(ann.CluesFor(island.Id));
            for (int t = 0; t < island.Shape.Tablets.Count; t++)
            {
                // From behind it, or from too far away
                At(s, ann, island, island.Shape.Stones[0]);
                ann.Touch(island.Id, ClientSession.FirstTablet + t);
                s.Run(8);
            }
            Assert.Null(ann.CluesFor(island.Id));
        }
        ann.Touch(999, 0);
        ann.Touch(1, 200);
        ann.Touch(1, 63);
        s.Run(5);
        Assert.True(ann.Joined);
    }

    [Fact]
    public void Two_secrets_make_two_puzzles_on_the_same_ground()
    {
        var shape = Enumerable.Range(0, 100).Select(i => new IslandShape((uint)i, 60f)).First(x => x.Puzzle == PuzzleKind.Order);
        var orders = Enumerable.Range(0, 200).Select(i => string.Join(",", Enumerable.Range(0, shape.Tablets.Count).SelectMany(new IslandPuzzle(shape, (ulong)i).Read).OrderBy(c => c.Place).Select(c => c.Rune))).ToList();
        Assert.True(orders.Distinct().Count() > 180);
    }
}
