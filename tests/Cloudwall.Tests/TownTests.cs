using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>The buildings of islands, over many seeds: that people can get everywhere in them, and that nothing stands in anything else.</summary>
public abstract class TownTests(IslandTheme theme, ITestOutputHelper output)
{

    private static readonly float[] Sizes = [45.25f, 62.25f, 90.25f, 120.25f, 170.25f, 200.25f];

    internal (Town Town, Vector2 Landing, float Room) Draw(uint seed)
    {
        float radius = Sizes[seed % (uint)Sizes.Length], room = Town.RoomFor(theme, radius);
        var landing = new Vector2(MathF.Sin(seed), MathF.Cos(seed)) * (room - 5f);
        return (TownPlan.Build(theme, seed, (Biome)(1 + seed % 5), Vector3.Zero, room, landing, radius > IslandShape.FarFrom), landing, room);
    }

    [Fact]
    public void Someone_who_arrives_can_walk_to_every_chest_and_every_floor()
    {
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        int chests = 0, levels = 0, most = 0;
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, i =>
        {
            uint seed = (uint)i * 7919u + 3u;
            var (town, landing, room) = Draw(seed);
            var walker = new Walker(town.Solids, room + 4f, landing);
            foreach (var chest in town.Chests)
                if (!walker.Reached(chest.At, 1.4f, 0.9f))
                    problems.Add($"{theme} {i}: no way to the chest at {chest.At}");
            foreach (var (at, reach) in town.Levels)
                if (!walker.Reached(at, reach, 0.15f))
                    problems.Add($"{theme} {i}: no way up to the floor at {at}");
            foreach (var (at, _) in town.Stands)
                if (!walker.Reached(new Vector3(at.X, 0f, at.Y), 0.8f, 0.5f))
                    problems.Add($"{theme} {i}: no way to the stand at {at}");
            Interlocked.Add(ref chests, town.Chests.Count);
            Interlocked.Add(ref levels, town.Levels.Count);
            lock (problems)
                most = Math.Max(most, town.Solids.Count);
        });
        output.WriteLine($"{chests} chests, {levels} floors, at most {most} solid parts, {problems.Count} problems");
        foreach (string problem in problems.Order().Take(40))
            output.WriteLine(problem);
        Assert.Empty(problems);
        Assert.True(chests >= 24);
    }

    [Fact]
    public void Nothing_stands_where_people_land_or_past_the_level_ground()
    {
        for (uint seed = 0; seed < 60; seed++)
        {
            var (town, landing, room) = Draw(seed);
            foreach (var solid in town.Solids)
            {
                Assert.True(solid.DistanceTo(new Vector3(landing.X, solid.Center.Y, landing.Y)) > 3.5f, $"{theme} {seed}: {solid} stands in the wind");
                Assert.True(new Vector2(solid.Center.X, solid.Center.Z).Length() < room + 3f, $"{theme} {seed}: {solid} hangs over the edge");
            }
        }
    }

    [Fact]
    public void The_same_seed_builds_the_same_and_another_one_something_else()
    {
        for (uint seed = 0; seed < 6; seed++)
        {
            Town once = Draw(seed).Town, again = Draw(seed).Town, other = Draw(seed + 6).Town;
            Assert.Equal(once.Parts, again.Parts);
            Assert.Equal(once.Solids, again.Solids);
            Assert.Equal(once.Chests, again.Chests);
            Assert.NotEqual(once.Parts.Count, other.Parts.Count);
        }
    }

    [Fact]
    public void There_is_enough_to_see_and_not_more_than_computers_can_take()
    {
        int least = int.MaxValue, solids = 0, parts = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (uint seed = 0; seed < 60; seed++)
        {
            var town = Draw(seed).Town;
            least = Math.Min(least, town.Houses);
            solids = Math.Max(solids, town.Solids.Count);
            parts = Math.Max(parts, town.Parts.Count);
        }
        output.WriteLine($"at least {least} houses, at most {solids} solid and {parts} drawn parts, {clock.Elapsed.TotalMilliseconds / 60:F1} ms each");
        Assert.True(least >= theme switch { IslandTheme.Ruins or IslandTheme.Labyrinth => 0, IslandTheme.Farm => 2, IslandTheme.Castle => 1, IslandTheme.Village => 4, IslandTheme.City => 4, _ => 1 }, $"only {least} houses");
        Assert.True(solids < 9000, $"{solids} solid parts");
    }

    /// <summary>
    /// Walks everywhere that someone could, in small squares and at any height: up steps and slopes as the players' feet manage, down as
    /// far as a fall that doesn't hurt, and only where a body fits.
    /// </summary>
    internal sealed class Walker
    {
        private const float Cell = 0.2f, Step = 0.38f, Fall = 3.3f;
        private readonly int _wide;
        private readonly float _half;
        private readonly List<(float Low, float High)>?[] _solid;
        private readonly List<float>?[] _been;
        private static readonly (int X, int Z)[] Body = [(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1)];

        public Walker(IReadOnlyList<SolidBox> solids, float half, Vector2 from)
        {
            (_half, _wide) = (half, (int)(half * 2f / Cell) + 1);
            (_solid, _been) = (new List<(float, float)>?[_wide * _wide], new List<float>?[_wide * _wide]);
            foreach (var box in solids)
                Fill(box);
            var open = new Queue<(int X, int Z, float Y)>();
            Go(Index(from.X), Index(from.Y), 0f, open);
            while (open.TryDequeue(out var at))
                foreach (var (dx, dz) in Body.AsSpan(1, 4))
                    if (at.X + dx >= 1 && at.Z + dz >= 1 && at.X + dx < _wide - 1 && at.Z + dz < _wide - 1)
                        Go(at.X + dx, at.Z + dz, at.Y, open);
        }

        private int Index(float v) => (int)MathF.Round((v + _half) / Cell);

        private void Fill(SolidBox box)
        {
            float reach = box.Size.Length() / 2f;
            var back = Quaternion.Conjugate(box.Turn);
            Vector3 up = Vector3.Transform(Vector3.UnitY, back), half = box.Size / 2f;
            for (int x = Math.Max(0, Index(box.Center.X - reach)); x <= Math.Min(_wide - 1, Index(box.Center.X + reach)); x++)
                for (int z = Math.Max(0, Index(box.Center.Z - reach)); z <= Math.Min(_wide - 1, Index(box.Center.Z + reach)); z++)
                {
                    // Where an upright line through the middle of the square enters and leaves it
                    var start = Vector3.Transform(new Vector3(x * Cell - _half, box.Center.Y, z * Cell - _half) - box.Center, back);
                    float low = -100f, high = 100f;
                    for (int i = 0; i < 3 && low <= high; i++)
                        if (MathF.Abs(up[i]) < 1e-4f)
                            (low, high) = MathF.Abs(start[i]) <= half[i] ? (low, high) : (1f, 0f);
                        else if ((-half[i] - start[i]) / up[i] is var a && (half[i] - start[i]) / up[i] is var b)
                            (low, high) = (MathF.Max(low, MathF.Min(a, b)), MathF.Min(high, MathF.Max(a, b)));
                    if (low < high)
                        (_solid[x * _wide + z] ??= []).Add((box.Center.Y + low, box.Center.Y + high));
                }
        }

        /// <summary>Steps onto a square from a height, if there is something to stand on and room for a body.</summary>
        private void Go(int x, int z, float from, Queue<(int, int, float)> open)
        {
            float y = 0f;
            foreach (var (_, high) in _solid[x * _wide + z] ?? [])
                if (high <= from + Step && high > y)
                    y = high;
            if (y < from - Fall || (_been[x * _wide + z] ??= []).Exists(h => MathF.Abs(h - y) < 0.05f))
                return;
            foreach (var (dx, dz) in Body)
                foreach (var (low, high) in _solid[(x + dx) * _wide + z + dz] ?? [])
                    if (low < y + 1.75f && high > y + 0.5f)
                        return;
            _been[x * _wide + z]!.Add(y);
            open.Enqueue((x, z, y));
        }

        public bool Reached(Vector3 at, float within, float up)
        {
            int far = (int)(within / Cell);
            for (int x = -far; x <= far; x++)
                for (int z = -far; z <= far; z++)
                    if (x * x + z * z <= far * far && Index(at.X) + x is var i && Index(at.Z) + z is var k && i >= 0 && k >= 0 && i < _wide && k < _wide && (_been[i * _wide + k]?.Exists(h => MathF.Abs(h - at.Y) < up) ?? false))
                        return true;
            return false;
        }
    }
}
public sealed class CastleTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Castle, output);
public sealed class VillageTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Village, output);
public sealed class CityTownTests(ITestOutputHelper output) : TownTests(IslandTheme.City, output);
public sealed class FarmTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Farm, output);
public sealed class RuinsTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Ruins, output);
public sealed class TempleTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Temple, output);
public sealed class PalaceTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Palace, output);
public sealed class CampTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Camp, output);
public sealed class GraveyardTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Graveyard, output);
public sealed class GardenTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Garden, output);
public sealed class ArenaTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Arena, output);
public sealed class AcademyTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Academy, output);
public sealed class LoneTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Lone, output);
public sealed class LabyrinthTownTests(ITestOutputHelper output) : TownTests(IslandTheme.Labyrinth, output);
