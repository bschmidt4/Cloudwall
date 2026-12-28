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

    /// <summary>Touches stones in the order that someone was told, or else until they work out how it is done.</summary>
    /// <param name="look">How the puzzle stands now.</param>
    /// <param name="next">Which rune comes next, for whoever is told.</param>
    /// <returns>How many touches it took.</returns>
    private static int Solve(IslandShape shape, Func<byte[]> look, Action<PuzzleStep> touch, Func<bool> solved, Func<int, Rune> next)
    {
        var solver = new PuzzleSolver(shape);
        for (int steps = 0; steps < 200; steps++)
        {
            if (solved())
                return steps;
            byte[] before = look();
            var step = shape.Puzzle is PuzzleKind.Order or PuzzleKind.Voices ? new PuzzleStep(StoneOf(shape, next(steps))) : solver.Next(before);
            if (step is not { } now)
                return -1;
            touch(now);
            if (!solved() && shape.Puzzle is not (PuzzleKind.Order or PuzzleKind.Voices))
                solver.Saw(before, now, look());
        }
        return -1;
    }

    private static int StoneOf(IslandShape shape, Rune rune) => Enumerable.Range(0, shape.Stones.Count).Single(s => shape.Stones[s].Rune == rune);

    /// <summary>What a program does to a puzzle, without a server.</summary>
    private static void Do(IslandPuzzle puzzle, IslandShape shape, PuzzleStep step, ref uint tick)
    {
        Assert.True(puzzle.Touch(step.Stone, tick, shape.PlaceOf(step.Stone, puzzle.State) - Toward(shape, step.Way), step.With));
        // Balls take a while.
        for (int i = 0; i < 100; i++)
            puzzle.Update(++tick);
    }

    /// <summary>One step in a direction of the grid around the vault.</summary>
    private static Vector3 Toward(IslandShape shape, int way) =>
        Vector3.Transform(new Vector3(IslandShape.Way(way).X, 0f, IslandShape.Way(way).Z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, shape.VaultYaw)) * 1.4f;

    private static Func<int, Rune> Told(IslandPuzzle puzzle, IslandShape shape)
    {
        if (puzzle is VoicePuzzle voices)
        {
            for (int i = 0; i < shape.Plates.Count; i++)
                Assert.True(voices.Hold(i, true));
            return _ => Assert.Single(Enumerable.Range(0, shape.Plates.Count).Select(voices.Tells), t => t.Says == Whisper.Rune).Rune;
        }
        Assert.All(Enumerable.Range(0, shape.Tablets.Count), t => Assert.NotEmpty(puzzle.Read(t)));
        var clues = Enumerable.Range(0, shape.Tablets.Count).SelectMany(puzzle.Read).Distinct().ToDictionary(c => (int)c.Place, c => c.Rune);
        return i => clues[i];
    }

    public static TheoryData<PuzzleKind> Kinds => [.. Enum.GetValues<PuzzleKind>().Where(k => k != PuzzleKind.None)];

    [Theory, MemberData(nameof(Kinds))]
    public void Ten_thousand_puzzles_of_each_kind_can_be_solved(PuzzleKind kind)
    {
        // Working out the ground of an island takes much longer than its puzzle, so each serves for many. Some are far out.
        var shapes = Enumerable.Range(0, 9000).AsParallel().Select(i => new IslandShape((uint)i * 7 + 1, (i % 10 == 0 ? 120f : 55f) + i % 31 + (kind <= PuzzleKind.Wind && i % 2 == 0 ? 0f : 0.5f))).Where(s => s.Puzzle == kind).Take(500).ToList();
        Assert.Equal(500, shapes.Count);
        int most = 0;
        Parallel.For(0, 10000, i =>
        {
            var shape = shapes[i % shapes.Count];
            ulong secret = (ulong)i * 0x9E3779B97F4A7C15UL + 5;
            var puzzle = IslandPuzzle.For(shape, secret);
            Assert.False(puzzle.Solved);
            Assert.Equal(shape.StateCount, puzzle.State.Length);
            // Nobody gets there with two touches.
            var anything = Enumerable.Range(0, shape.Stones.Count).SelectMany(s => kind switch
            {
                PuzzleKind.Balls => Enumerable.Range(0, 4).Select(w => new PuzzleStep(s, w)), PuzzleKind.Elements => [new(s, 0, Element.Fire), new(s, 0, Element.Water)], _ => new PuzzleStep[] { new(s) },
            }).ToList();
            foreach (var a in anything)
                foreach (var b in anything)
                    if (i < 300)
                    {
                        var other = IslandPuzzle.For(shape, secret);
                        uint then = 1;
                        foreach (var step in new[] { a, b })
                        {
                            other.Touch(step.Stone, then, step.Stone < other.State.Length ? shape.PlaceOf(step.Stone, other.State) - Toward(shape, step.Way) : default, step.With);
                            for (int k = 0; k < 100; k++)
                                other.Update(++then);
                        }
                        Assert.False(other.Solved);
                    }
            uint tick = 1;
            int took = Solve(shape, () => [.. puzzle.State], s => Do(puzzle, shape, s, ref tick), () => puzzle.Solved, Told(puzzle, shape));
            Assert.True(took >= 0 && puzzle.Solved, $"island {i % shapes.Count}, secret {i}");
            lock (shapes)
                most = Math.Max(most, took);
        });
        Assert.InRange(most, 3, 60);
    }

    [Fact]
    public void Everything_that_belongs_to_a_puzzle_stands_free_and_can_be_reached()
    {
        var kinds = new HashSet<PuzzleKind>();
        Parallel.For(0, 600, i =>
        {
            // Those in old worlds, newer ones, and some far out
            float radius = (i % 5 == 4 ? 120f : 55f) + i % 31 + (i % 3 == 0 ? 0f : 0.5f);
            var shape = new IslandShape((uint)i, radius);
            lock (kinds)
                kinds.Add(shape.Puzzle);
            Assert.True(shape.Newer || shape.Puzzle <= PuzzleKind.Wind);
            Assert.Equal(shape.Walls, new IslandShape((uint)i, radius).Walls);
            Assert.Equal(shape.Puzzle == PuzzleKind.Order ? shape.Chests.Count : 0, shape.Tablets.Count);
            Assert.Equal(shape.Puzzle is PuzzleKind.Wind or PuzzleKind.Beams, shape.Mouth != null);
            Assert.InRange(shape.Stones.Count, 3, 8);
            var all = shape.Stones.Concat(shape.Tablets).Concat(shape.Marks).Concat(shape.Mouth is { } m ? [m] : []).ToList();
            // They stand in the open, and balls may lie on them.
            foreach (var plate in shape.Plates)
            {
                Assert.InRange(shape.GroundAt(plate.At.X, plate.At.Z) - plate.At.Y, -0.3f, 0.3f);
                Assert.All(shape.Walls, w => Assert.True(w.DistanceTo(plate.At + new Vector3(0f, 0.9f, 0f)) > 0.8f));
                Assert.DoesNotContain(shape.Rooted, p => Vector2.Distance(new(p.Position.X, p.Position.Z), new(plate.At.X, plate.At.Z)) < p.Radius + 1f);
            }
            if (shape.Puzzle == PuzzleKind.Balls)
            {
                // The stone that puts them back is close to the vault, where none ever rolls.
                var back = shape.Stones[^1];
                for (int x = -IslandShape.GridHalf; x <= IslandShape.GridHalf; x++)
                    for (int z = -IslandShape.GridHalf; z <= IslandShape.GridHalf; z++)
                        if ((x, z) != (0, 0))
                        {
                            Assert.True(Vector3.Distance(shape.CellAt((x, z)), back.At) > IslandShape.BallRadius + 0.6f);
                            Assert.InRange(shape.GroundAt(shape.CellAt((x, z)).X, shape.CellAt((x, z)).Z) - shape.CellAt((x, z)).Y, -0.3f, 0.3f);
                        }
                all.Remove(back);
            }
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
        Assert.Equal(Kinds.Count, kinds.Count);
    }

    private static void At(GatherTests.Session s, ClientSession who, WorldIslands.Island island, PuzzleStone stone) =>
        On(s, who, island, stone.At + Vector3.Transform(new Vector3(0f, 0f, 1.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, stone.Yaw)));

    private static void On(GatherTests.Session s, ClientSession who, WorldIslands.Island island, Vector3 to)
    {
        s.Server.PutAboard(who.LocalId, island.Id, to with { Y = island.Shape.GroundAt(to.X, to.Z) + 0.05f });
        s.Run(8);
    }

    [Theory]
    [InlineData(PuzzleKind.Glow)]
    [InlineData(PuzzleKind.Order)]
    [InlineData(PuzzleKind.Wind)]
    [InlineData(PuzzleKind.Beams)]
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
        int took = Solve(shape, () => [.. ben.PuzzleOn(id)!.Stones], step => Touch(step.Stone), () => ben.Frames.Get(id)!.Open, i => known![i]!.Value);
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
        var chest = again.Objects.Ids.Single(x => again.Objects.FrameOf(x) == id && Vector3.Distance(again.Objects.PoseOf(x)!.Value.Position - again.Server.Frames.At(id, again.Server.CurrentTick).Middle, shape.VaultChest.At) < 0.1f);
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

    [Theory, MemberData(nameof(Kinds))]
    public void A_puzzle_that_was_solved_right_before_the_server_stopped_counts(PuzzleKind kind)
    {
        var shape = Shape(kind);
        var puzzle = IslandPuzzle.For(shape, 77);
        uint tick = 1;
        bool After(byte[] state)
        {
            var again = IslandPuzzle.For(shape, 77, state);
            again.Update(1);
            return again.Solved;
        }
        Solve(shape, () => [.. puzzle.State], s => { Do(puzzle, shape, s, ref tick); Assert.Equal(puzzle.Solved, After(puzzle.State)); }, () => puzzle.Solved, Told(puzzle, shape));
        Assert.True(After(puzzle.State));
    }

    private static IslandShape Shape(PuzzleKind kind, bool far = false) => Enumerable.Range(0, 1000).Select(i => new IslandShape((uint)i, far ? 120.5f : 60.5f)).First(x => x.Puzzle == kind);

    [Fact]
    public void Islands_of_old_worlds_keep_the_puzzles_they_had()
    {
        // As they came out before there were more kinds
        string kinds = string.Concat(Enumerable.Range(0, 40).Select(i => (int)new IslandShape((uint)i, 60f).Puzzle));
        Assert.Equal("2202120022000020101112022011020202021222", kinds);
        var glow = Enumerable.Range(0, 100).Select(i => new IslandShape((uint)i, 60f)).First(x => x.Puzzle == PuzzleKind.Glow);
        Assert.Equal("010001", string.Concat(IslandPuzzle.For(glow, 77).State));
    }

    private GatherTests.Session With(PuzzleKind kind, out WorldIslands.Island island)
    {
        for (int i = 0; ; i++)
        {
            var store = new SqliteWorldStore(Path.Combine(_folder, $"with{i}.db"));
            _stores.Add(store);
            var s = AboardTests.Start(store);
            if (s.Server.Islands!.All.Values.FirstOrDefault(x => x.Shape is { Far: false } && x.Shape.Puzzle == kind) is { } found)
            {
                island = found;
                return s;
            }
        }
    }

    [Fact]
    public void Balls_roll_push_people_aside_and_open_the_vault_once_they_lie_still()
    {
        var s = With(PuzzleKind.Balls, out var island);
        var shape = island.Shape;
        ushort id = island.Id;
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        On(s, ben, island, shape.Doorstep + Toward(shape, 0) * 6f);
        Assert.Equal(shape.StateCount, ann.PuzzleOn(id) is { } seen ? seen.Moves.Length : ben.PuzzleOn(id)!.Moves.Length);
        var solver = new PuzzleSolver(shape);
        bool stood = false;
        while (!s.Server.Islands!.All[id].Puzzle.Solved)
        {
            byte[] now = [.. ben.PuzzleOn(id)!.Stones];
            var step = solver.Next(now)!.Value;
            Assert.True(step.Stone < shape.StateCount);
            Vector3 from = shape.PlaceOf(step.Stone, now);
            On(s, ann, island, from - Toward(shape, step.Way));
            int cells = (int)(IslandShape.RollTicks(now[step.Stone], shape.RollsTo(now, step.Stone, step.Way)) / 24);
            if (cells > 0 && !stood)
                // Right where it comes to rest
                On(s, ben, island, shape.CellAt(IslandShape.CellOf(shape.RollsTo(now, step.Stone, step.Way))));
            ann.Touch(id, step.Stone);
            s.Run(6);
            Assert.NotEqual(now, ben.PuzzleOn(id)!.Stones);
            // Nobody can push another one meanwhile, and the vault stays shut until it arrives.
            byte[] rolling = [.. ben.PuzzleOn(id)!.Stones];
            Assert.False(ben.Frames.Get(id)!.Open);
            ann.Touch(id, step.Stone);
            s.Run(10);
            Assert.Equal(rolling, ben.PuzzleOn(id)!.Stones);
            s.Run(100);
            foreach (byte cell in rolling)
                Assert.True(((s.Server.StateOf(ben.LocalId)!.Value.Position - shape.CellAt(IslandShape.CellOf(cell))) with { Y = 0f }).Length() > IslandShape.BallRadius + 0.2f);
            stood = true;
        }
        s.Run(5);
        Assert.True(ben.Frames.Get(id)!.Open);
        Assert.Equal(shape.StateCount, ben.Frames.Get(id)!.Balls.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nobody_wakes_up_inside_a_ball_that_came_to_rest_where_they_sleep(bool restart)
    {
        var s = With(PuzzleKind.Balls, out var island);
        var shape = island.Shape;
        ushort id = island.Id;
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        byte[] now = [.. island.Puzzle.State];
        var step = new PuzzleSolver(shape).Next(now)!.Value;
        var (stone, way) = (step.Stone, step.Way);
        byte to = shape.RollsTo(now, stone, way);
        Vector3 stop = shape.CellAt(IslandShape.CellOf(to));
        // Nobody is remembered who only looked in.
        s.Run(300);
        On(s, ben, island, stop);
        s.Clients.Remove(ben);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(20);
        On(s, ann, island, shape.PlaceOf(stone, now) - Toward(shape, way));
        ann.Touch(id, stone);
        s.Run(6);
        Assert.Equal(to, s.Server.Islands!.All[id].Puzzle.State[stone]);
        if (restart)
        {
            s.Server.SaveNow();
            s = AboardTests.Start(_stores[^1]);
        }
        s.Run(120);
        var back = s.Join("Ben");
        s.Run(20);
        Assert.Equal(id, back.Predicted.Frame);
        Assert.True(((back.Predicted.Position - stop) with { Y = 0f }).Length() > IslandShape.BallRadius + 0.2f, $"{back.Predicted.Position} {stop}");
    }

    [Fact]
    public void Balls_that_are_stuck_can_be_put_back()
    {
        var shape = Shape(PuzzleKind.Balls);
        var puzzle = IslandPuzzle.For(shape, 1);
        byte[] start = [.. puzzle.State];
        uint tick = 1;
        Assert.False(puzzle.Touch(shape.StateCount, tick));
        for (int i = 0, moved = 0; moved < 3; i++)
            if (puzzle.Touch(i % shape.StateCount, tick, shape.PlaceOf(i % shape.StateCount, puzzle.State) - Toward(shape, i % 4)))
            {
                moved++;
                tick += 100;
                Assert.False(puzzle.Update(tick) && !puzzle.Solved);
            }
        if (puzzle.State.SequenceEqual(start) || puzzle.Solved)
            return;
        byte[] was = [.. puzzle.State];
        Assert.True(puzzle.Touch(shape.StateCount, tick));
        Assert.Equal(start, puzzle.State);
        // They shrink where they were and grow where they come to, and never seem to roll through a wall.
        for (int i = 0; i < start.Length; i++)
            if (was[i] != start[i])
            {
                Assert.False(IslandShape.Rolls(start[i], puzzle.Moves[i]));
                Assert.InRange(shape.BallAt(start[i], puzzle.Moves[i], tick + 15).Size, 0f, 0.1f);
                Assert.Equal((shape.PlaceOf(i, start) + new Vector3(0f, IslandShape.BallRadius, 0f), 1f), shape.BallAt(start[i], puzzle.Moves[i], tick + 30));
            }
    }

    [Fact]
    public void Runes_only_answer_while_someone_stands_on_the_plate_and_only_they_are_told()
    {
        var s = With(PuzzleKind.Voices, out var island);
        var shape = island.Shape;
        ushort id = island.Id;
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        byte[] Runes() => [.. ben.PuzzleOn(id)!.Stones.Take(shape.Stones.Count)];
        void Touch(int stone)
        {
            At(s, ben, island, shape.Stones[stone]);
            ben.Touch(id, stone);
            s.Run(8);
        }
        Touch(0);
        Assert.All(Runes(), x => Assert.Equal(0, x));
        Assert.Equal(Whisper.Nothing, ben.Heeds.Says);
        On(s, ann, island, shape.Plates[0].At);
        s.Run(5);
        Assert.Equal((id, Whisper.Rune), (ann.Heeds.Island, ann.Heeds.Says));
        // Wrong
        var first = ann.Heeds.Rune;
        Touch(Enumerable.Range(0, shape.Stones.Count).First(i => shape.Stones[i].Rune != first));
        Assert.True(ben.PuzzleOn(id)!.Wrong);
        Assert.Equal(Whisper.Wait, ann.Heeds.Says);
        s.Run(70);
        Assert.All(Runes(), x => Assert.Equal(0, x));
        Assert.Equal((id, Whisper.Rune, first), ann.Heeds);
        Touch(StoneOf(shape, first));
        Assert.Equal(1, Runes().Count(x => x != 0));
        // Whoever goes away takes the voice with them.
        On(s, ann, island, shape.Doorstep);
        s.Run(5);
        Assert.Equal(Whisper.Nothing, ann.Heeds.Says);
        Assert.Equal(0, ben.PuzzleOn(id)!.Stones[^1]);
        On(s, ann, island, shape.Plates[0].At);
        s.Run(5);
        // The body of someone who left says nothing either.
        for (int i = 1; i < IslandShape.VoicesLength; i++)
        {
            Assert.False(ben.Frames.Get(id)!.Open);
            Touch(StoneOf(shape, ann.Heeds.Rune));
        }
        Assert.True(ben.Frames.Get(id)!.Open);
        Assert.Equal(Whisper.Nothing, ben.Heeds.Says);
        var chest = s.Objects.Ids.Single(x => s.Objects.FrameOf(x) == id && Vector3.Distance(s.Objects.PoseOf(x)!.Value.Position - s.Server.Frames.At(id, s.Server.CurrentTick).Middle, shape.VaultChest.At) < 0.1f);
        Assert.Equal(LivingTests.Real.Treasure!.Vault.Picks + 4, s.Objects.ContentsOf(chest)!.Count);
    }

    [Fact]
    public void Far_out_voices_need_two_people_on_plates_who_take_turns()
    {
        var shape = Shape(PuzzleKind.Voices, far: true);
        Assert.Equal(2, shape.Plates.Count);
        var puzzle = (VoicePuzzle)IslandPuzzle.For(shape, 5);
        Assert.True(puzzle.Hold(0, true));
        Assert.Equal(Whisper.Alone, puzzle.Tells(0).Says);
        Assert.False(puzzle.Touch(0, 1));
        Assert.True(puzzle.Hold(1, true));
        Assert.Equal((Whisper.Rune, Whisper.Wait), (puzzle.Tells(0).Says, puzzle.Tells(1).Says));
        Assert.True(puzzle.Touch(StoneOf(shape, puzzle.Tells(0).Rune), 1));
        Assert.Equal((Whisper.Wait, Whisper.Rune), (puzzle.Tells(0).Says, puzzle.Tells(1).Says));
        // Nobody stands there any more after a restart, and a mistake is forgotten.
        var again = (VoicePuzzle)IslandPuzzle.For(shape, 5, puzzle.State);
        Assert.False(again.Held);
        Assert.Equal(1, again.State.Count(x => x != 0));
        Assert.True(puzzle.Touch(Enumerable.Range(0, 8).First(i => puzzle.State[i] == 0 && shape.Stones[i].Rune != puzzle.Tells(1).Rune), 2));
        Assert.True(puzzle.Wrong);
        Assert.All(IslandPuzzle.For(shape, 5, puzzle.State).State, x => Assert.Equal(0, x));
    }

    [Fact]
    public void Fire_and_water_are_carried_to_bowls_and_do_not_last()
    {
        var s = With(PuzzleKind.Elements, out var island);
        var shape = island.Shape;
        ushort id = island.Id;
        var ann = s.Join("Ann");
        int flame = shape.StateCount, spring = flame + 1;
        void Touch(int stone)
        {
            At(s, ann, island, shape.Stones[stone]);
            ann.Touch(id, stone);
            s.Run(8);
        }
        Touch(0);
        byte[] start = [.. ann.PuzzleOn(id)!.Stones];
        Assert.Equal(island.Puzzle.State, start);
        Touch(flame);
        Assert.Equal(Element.Fire, ann.Carries.What);
        Touch(spring);
        Assert.Equal(Element.Water, ann.Carries.What);
        s.Run(20 * 30 + 5);
        Assert.Equal(Element.None, ann.Carries.What);
        // It also goes out for whoever leaves the island.
        Touch(flame);
        s.Server.MoveTo(ann.LocalId, new Vector3(200f, 50f, 0f));
        s.Run(5);
        Assert.Equal(Element.None, ann.Carries.What);
        int took = Solve(shape, () => [.. ann.PuzzleOn(id)!.Stones], step =>
        {
            byte[] before = ann.PuzzleOn(id)!.Stones;
            Touch(step.With == Element.Fire ? flame : spring);
            Touch(step.Stone);
            Assert.NotEqual(before, ann.PuzzleOn(id)!.Stones);
            Assert.Equal(Element.None, ann.Carries.What);
        }, () => ann.Frames.Get(id)!.Open, _ => default);
        Assert.True(took >= 4);
        Touch(flame);
        Assert.Equal(Element.None, ann.Carries.What);
    }

    [Fact]
    public void Saved_puzzles_of_another_kind_or_with_nonsense_in_them_start_anew()
    {
        foreach (var kind in Enum.GetValues<PuzzleKind>().Where(k => k != PuzzleKind.None))
        {
            var shape = Shape(kind);
            byte[] fresh = IslandPuzzle.For(shape, 9).State;
            Assert.Equal(fresh, IslandPuzzle.For(shape, 9, new byte[fresh.Length + 1]).State);
            Assert.Equal(fresh.Length, IslandPuzzle.For(shape, 9, [.. Enumerable.Repeat((byte)1, fresh.Length)]).State.Length);
        }
    }

    [Fact]
    public void What_is_being_saved_does_not_change_any_more()
    {
        var s = AboardTests.Start();
        var island = s.Server.Islands!.All.Values.First(i => i.Shape.Puzzle != PuzzleKind.Voices);
        var changes = new WorldChanges();
        island.Vaulted = true;
        s.Server.Islands.Collect(changes, 1);
        var saved = changes.Islands!.Single(i => i.Id == island.Id).Puzzle!;
        byte[] then = [.. saved];
        var step = island.Shape.Puzzle is PuzzleKind.Order ? new PuzzleStep(0) : new PuzzleSolver(island.Shape).Next(then)!.Value;
        Assert.True(island.Puzzle.Touch(step.Stone, 1, island.Shape.PlaceOf(step.Stone, then) - Toward(island.Shape, step.Way), step.With));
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
        var orders = Enumerable.Range(0, 200).Select(i => string.Join(",", Enumerable.Range(0, shape.Tablets.Count).SelectMany(IslandPuzzle.For(shape, (ulong)i).Read).OrderBy(c => c.Place).Select(c => c.Rune))).ToList();
        Assert.True(orders.Distinct().Count() > 180);
    }
}
