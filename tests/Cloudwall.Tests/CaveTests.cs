using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Natural caves, which belong to nobody.</summary>
public sealed class CaveTests : IDisposable
{
    private static readonly LandMap Land = GatherTests.Land;
    private static readonly GameData Data = LivingTests.With(("maxKg", "900"));
    private static readonly TunnelRules Rules = Data.Tunnels!;
    private static readonly ushort Stone = Data.Find("stone")!.Index;
    /// <summary>Finding places for them takes a moment, so most tests share these.</summary>
    private static readonly Lazy<TerrainMap> Shared = new(() => new Session(new Vector3(Land.Starts[0].X, 100f, Land.Starts[0].Z), data: Data, caves: true).Map);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-caves").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static List<Cellar> CavesOf(TerrainMap map) => [.. map.Cellars.Where(c => c.Natural)];
    private static Vector3 In(Cellar c, RockCell cell) => Tunnels.MiddleOf(c, cell) with { Y = c.Height - (cell.InRoom ? Cellar.FloorDepth : Tunnels.FloorDepth) + 0.05f };

    /// <summary>A block to stand in with a vein beside it.</summary>
    private static (RockCell Stand, RockCell Vein) Workplace(TerrainMap map, Cellar cave) =>
        (from cell in map.DugFrom(cave.Id) where !cell.IsStairs from side in Enumerable.Range(0, 4) where map.RockAt(cave.Id, cell.Next(side)) is { Open: false } select (cell, cell.Next(side))).First();

    [Fact]
    public void A_new_world_has_caves_with_stone_away_from_the_starts_and_each_other()
    {
        var map = Shared.Value;
        var caves = CavesOf(map);
        Assert.InRange(caves.Count, 5, 12);
        foreach (var cave in caves)
        {
            Assert.All(Land.Starts, s => Assert.True(new Vector2(s.X - cave.X, s.Z - cave.Z).Length() >= Rules.CaveFromStart));
            Assert.All(caves, o => Assert.True(o.Id == cave.Id || new Vector2(o.X - cave.X, o.Z - cave.Z).Length() > Rules.CaveApart - 10));
            var open = map.DugFrom(cave.Id);
            Assert.InRange(open.Count, 25, 60);
            Assert.True(map.RockOf(cave.Id).Count(r => r.Value.Left == RockState.Full) >= 4);
            // All of it can be reached from the first room.
            var seen = new HashSet<RockCell> { new(0, 0) };
            var next = new Queue<RockCell>(seen);
            while (next.TryDequeue(out var at))
                for (int side = 0; side < 4; side++)
                    if (Tunnels.Joined(at, side, c => c.InRoom || open.Contains(c)) && seen.Add(at.Next(side)))
                        next.Enqueue(at.Next(side));
            Assert.Superset(open.ToHashSet(), seen);
        }
    }

    [Fact]
    public void The_rock_around_a_cave_has_no_gaps_and_stays_below_the_ground()
    {
        var map = Shared.Value;
        foreach (var cave in CavesOf(map))
        {
            var corners = new CaveShape(cave, map.DugFrom(cave.Id)).Corners;
            var edges = new Dictionary<(Vector3, Vector3), int>();
            for (int i = 0; i < corners.Count; i += 3)
                for (int k = 0; k < 3; k++)
                    edges[(corners[i + k], corners[i + (k + 1) % 3])] = edges.GetValueOrDefault((corners[i + k], corners[i + (k + 1) % 3])) + 1;
            float end = cave.Z + Cellar.OpeningLength;
            // Around the opening it meets the ground, and the sides of the doorway are cut up differently but straight.
            bool AtRim(Vector3 a, Vector3 b) => a.Y == cave.Height && b.Y == cave.Height;
            bool AtDoorway(Vector3 a, Vector3 b) => a.Z == end && b.Z == end && a.X == b.X && (a.X == cave.X || a.X == cave.X + cave.Width);
            foreach (var ((a, b), count) in edges)
                Assert.True(AtRim(a, b) || AtDoorway(a, b) || (count == 1 && edges.GetValueOrDefault((b, a)) == 1), $"a gap at {a - new Vector3(cave.X, cave.Height, cave.Z)} to {b - new Vector3(cave.X, cave.Height, cave.Z)}");
            foreach (var p in corners)
                if (!(p.X >= cave.X - 0.01f && p.X <= cave.X + cave.Width + 0.01f && p.Z <= end + 0.01f))
                    Assert.True(map.HeightAt(p.X, p.Z) > p.Y + 0.1f, $"sticks out of the ground at {p}");
        }
    }

    [Fact]
    public void Caves_stay_the_same_and_are_only_made_once()
    {
        string path = Path.Combine(_folder, "caves.db");
        ulong print;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(default, store, Data, caves: true);
            Assert.Equal(Shared.Value.Fingerprint(), print = s.Map.Fingerprint());
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var again = new Session(default, store, Data, caves: true);
            Assert.Equal(print, again.Map.Fingerprint());
            Assert.Equal(CavesOf(Shared.Value), CavesOf(again.Map));
        }
    }

    [Fact]
    public void Caves_keep_away_from_what_people_built_before_there_were_any()
    {
        var first = CavesOf(Shared.Value)[0];
        string path = Path.Combine(_folder, "old.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(default, store, Data);
            Assert.Empty(s.Map.Cellars);
            var at = new Vector3(first.X, first.Height, first.Z);
            var kind = Data.Pieces.First(k => k.Shape == PieceShape.Foundation);
            s.Server.AddBuilding(at, 0f, [(kind, default)], "ann");
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(default, store, Data, caves: true);
            Assert.NotEmpty(CavesOf(s.Map));
            Assert.All(CavesOf(s.Map), c => Assert.True(c.DistanceTo(first.X, first.Z) > Rules.CaveClear + Data.Building.ClaimReach));
            Assert.NotEmpty(s.Server.Builds!.Buildings);
        }
    }

    [Fact]
    public void Caves_keep_away_from_things_and_crops_that_people_left_in_the_open()
    {
        var caves = CavesOf(Shared.Value);
        string path = Path.Combine(_folder, "left.db");
        using (var store = new SqliteWorldStore(path))
        {
            var (a, b) = (caves[0], caves[1]);
            var s = new Session(new Vector3(a.X, a.Height + 1f, a.Z), store, Data);
            var ann = s.Join("Ann");
            ann.DropLog(ann.Predicted.Position + new Vector3(1f, 1f, 0f));
            s.Run(30);
            Assert.True(s.Objects.Count > 0);
            // She logs out somewhere else, or it would be her that they keep away from.
            ann.Teleport(Land.Starts[0].X, Land.Starts[0].Z);
            s.Run(30);
            s.Server.SaveNow();
            var changes = new WorldChanges { LandId = Land.Id };
            changes.Crops.Add(new SavedCrop(b.X + 2, b.Z + 2, "root", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "ann"));
            store.Save(changes);
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(default, store, Data, caves: true);
            Assert.NotEmpty(CavesOf(s.Map));
            Assert.All(CavesOf(s.Map), c => Assert.True(c.DistanceTo(caves[0].X, caves[0].Z) > 10f && c.DistanceTo(caves[1].X, caves[1].Z) > 10f));
            Assert.Single(s.Server.Crops!.All);
        }
    }

    [Fact]
    public void Nothing_hangs_over_the_way_down()
    {
        var map = Shared.Value;
        foreach (var cave in CavesOf(map))
            foreach (var tile in new[] { TerrainMap.TileOf(cave.X, cave.Z), TerrainMap.TileOf(cave.X + 4, cave.Z + 5) })
                foreach (var prop in map.Flora.FindsIn(tile).Concat(map.Flora.PlantsIn(tile)))
                    if (map.Flora.Stands(tile, prop))
                        Assert.False(float.IsNaN(map.HeightAt(prop.Position.X, prop.Position.Z)));
    }

    private sealed class CountingStore : IWorldStore
    {
        public int Saves;
        public WorldChanges Load() => new();
        public void Save(WorldChanges changes) => Saves++;
        public void Flush() { }
        public void Dispose() { }
    }

    [Fact]
    public void A_world_with_caves_is_not_saved_again_and_again_while_nothing_happens()
    {
        using var store = new CountingStore();
        var s = new Session(default, store, Data, caves: true);
        s.Run(200);
        Assert.InRange(store.Saves, 1, 1);
    }

    [Fact]
    public void Anyone_mines_in_a_cave_but_nobody_owns_it_or_digs_further()
    {
        var cave = CavesOf(Shared.Value)[0];
        var (stand, vein) = Workplace(Shared.Value, cave);
        string path = Path.Combine(_folder, "mine.db");
        using var store = new SqliteWorldStore(path);
        var s = new Session(In(cave, stand), store, Data, caves: true);
        var ann = s.Join("Ann");
        var ben = s.Join("Ben");
        foreach (var c in new[] { ann, ben })
            c.GiveItem(Data.Find("stone_pick")!.Index, 1);
        s.Run(20);
        int dug = s.Map.DugFrom(cave.Id).Count;
        s.Until(() => ann.Pack.CountOf(Stone) >= 40, ann, Tunnels.MiddleOf(cave, vein), 4000);
        // Those hold far more than one below a base.
        Assert.Equal(9, (int)ben.Terrain!.RockAt(cave.Id, vein)!.Value.Left!.Value);
        s.Until(() => ben.Pack.CountOf(Stone) >= 2, ben, Tunnels.MiddleOf(cave, vein), 1000);
        // About one in seven stones comes with what fire powder is made of.
        Assert.InRange(ann.Pack.CountOf(Data.Find("saltpeter")!.Index), 1, 30);
        // At a wall without a vein, nothing happens.
        var solid = (from cell in s.Map.DugFrom(cave.Id) where !cell.IsStairs from side in Enumerable.Range(0, 4)
            let next = cell.Next(side) where s.Map.RockAt(cave.Id, next) == null && !next.InRoom && !next.IsStairs select (cell, side)).First();
        var toward = solid.side switch { 0 => -Vector3.UnitX, 1 => Vector3.UnitX, 2 => -Vector3.UnitZ, _ => Vector3.UnitZ };
        Assert.Null(s.Map.RockInFront(In(cave, solid.cell), toward, 2.2f));
        Assert.Equal(dug, s.Map.DugFrom(cave.Id).Count);
        s.Server.SaveNow();
        store.Flush();
        store.Dispose();
        using var saved = new SqliteWorldStore(path);
        Assert.Empty(saved.Load().CellarOwners);
    }

    [Fact]
    public void Nobody_builds_or_digs_at_the_mouth_of_a_cave()
    {
        var cave = CavesOf(Shared.Value)[0];
        var s = new Session(new Vector3(cave.X - 6f, cave.Height + 0.5f, cave.Z), data: Data, caves: true);
        var ann = s.Join("Ann");
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.GiveItem(Data.Find("hatch")!.Index, 1);
        s.Run(20);
        ann.PlaceHatch(ann.Predicted.Position + new Vector3(-3f, 0f, 0f));
        s.Run(10);
        Assert.Equal([BuildProblem.NearCave], refused);
        var spot = new Vector3(cave.X - 7f, 0f, cave.Z);
        float before = s.Map.HeightAt(spot.X, spot.Z);
        ann.GiveItem(Data.Find("stone_shovel")!.Index, 1);
        ann.Dig(spot, raise: false);
        s.Run(20);
        Assert.Equal(before, s.Map.HeightAt(spot.X, spot.Z));
    }

    [Fact]
    public void A_vein_is_not_reached_from_the_stairs_or_around_a_corner()
    {
        var map = Shared.Value;
        foreach (var cave in CavesOf(map))
            foreach (var cell in map.DugFrom(cave.Id))
                for (int i = 0; i < 16; i++)
                {
                    var forward = new Vector3(MathF.Sin(i * MathF.Tau / 16f), 0f, MathF.Cos(i * MathF.Tau / 16f));
                    if (map.RockInFront(In(cave, cell), forward, 2.2f) is not { } hit)
                        continue;
                    Assert.False(map.RockAt(cave.Id, hit.Cell)!.Value.Open);
                    Assert.Contains(Enumerable.Range(0, 4), side => map.RockAt(cave.Id, hit.Cell.Next(side)) is { Open: true } && !hit.Cell.Next(side).IsStairs);
                }
    }
}
