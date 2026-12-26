using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Seedlings, planting trees, and branches and stones that come back.</summary>
public sealed class ForestTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = GatherTests.Land;
    /// <summary>Every cleared spot that can have a seedling gets one at the next chance.</summary>
    private static readonly GameData Eager = LivingTests.With(("spreadHours", "0.001"));
    private const long Start = 2_000_000_000;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-forest").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ushort Item(string id) => Data.Find(id)!.Index;
    private static int Slot(ClientSession c, string item) => c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(item));

    /// <summary>A broadleaf in the forest, away from where people arrive, with others of its kind around it.</summary>
    private static readonly (PropId Id, Prop Prop) Oak = FindOak();

    private static (PropId, Prop) FindOak()
    {
        var map = new TerrainMap(Land);
        for (int i = 0; i < 900; i++)
        {
            var tile = (i % 30 - 15, i / 30 - 15);
            foreach (var p in map.Flora.InTile(tile))
            {
                float Away(Prop o) => Vector2.Distance(new(o.Position.X, o.Position.Z), new(p.Position.X, p.Position.Z));
                if (p.Kind == PropKind.Broadleaf && Land.BiomeAt((int)p.Position.X, (int)p.Position.Z) == Biome.Forest
                    && Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(p.Position.X, p.Position.Z)) > 90f)
                    && map.Flora.InTile(tile).Count(o => o.Kind == PropKind.Broadleaf && Away(o) is > 0f and < 18f) >= 3
                    && map.Flora.InTile(tile).All(o => o == p || Away(o) > 5f))
                {
                    var alone = new TerrainMap(Land);
                    var id = new PropId((short)tile.Item1, (short)tile.Item2, p.Index);
                    alone.Flora.Remove(id);
                    if (ForestRules.Check(alone, null, null, (int)p.Position.X, (int)p.Position.Z) == BuildProblem.None)
                        return (id, p);
                }
            }
        }
        throw new InvalidOperationException("There is no such tree.");
    }

    private static readonly Vector3 Beside = Oak.Prop.Position + new Vector3(0f, 0.05f, 2.5f);
    private static (int X, int Z) Spot => ((int)Oak.Prop.Position.X, (int)Oak.Prop.Position.Z);

    private static LivingTests.World Open(out Func<long, long> pass, IWorldStore? store = null, GameData? data = null, Vector3? at = null, long start = Start)
    {
        var w = new LivingTests.World(at ?? Beside, data ?? Data, store);
        long now = start;
        w.Server.Clock = () => now;
        pass = seconds => now += seconds;
        return w;
    }

    private static void Give(LivingTests.World w, ClientSession c, string item, int count = 1)
    {
        c.GiveItem(Item(item), count);
        w.Run(4);
    }

    private static bool WaitFor(LivingTests.World w, Func<bool> done, int ticks = 2000)
    {
        while (!done() && ticks-- > 0)
            w.Run(1);
        return done();
    }

    /// <summary>Takes away a tree the way felling does, but without the work.</summary>
    private static void Clear(LivingTests.World w, params PropId[] ids)
    {
        foreach (var id in ids)
        {
            w.Map.Flora.Remove(id);
            foreach (var c in w.Clients)
                c.Terrain!.Flora.Remove(id);
        }
    }

    // --- Spreading ------------------------------------------------------------------------------

    [Fact]
    public void A_felled_tree_is_replaced_by_a_seedling_that_grows_up()
    {
        var w = Open(out var pass, data: Eager);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Clear(w, Oak.Id);
        Assert.True(WaitFor(w, () => ann.Terrain!.Flora.NewAt(Oak.Id) != null));
        w.Run(5);
        foreach (var flora in new[] { w.Map.Flora, ann.Terrain!.Flora, bob.Terrain!.Flora })
        {
            Assert.Equal(PropKind.Broadleaf, flora.NewAt(Oak.Id)!.Value.Kind);
            Assert.Null(flora.Find(Oak.Id));
            Assert.Contains(flora.SeedlingsIn(Oak.Id.Tile), s => s.Index == Oak.Id.Index);
        }
        pass(8 * 3600 - 10);
        w.Run(320);
        Assert.Null(w.Map.Flora.Find(Oak.Id));
        pass(20);
        w.Run(320);
        foreach (var flora in new[] { w.Map.Flora, ann.Terrain!.Flora, bob.Terrain!.Flora })
        {
            var tree = flora.Find(Oak.Id)!.Value;
            Assert.Equal((Oak.Prop.Position.X, Oak.Prop.Position.Z), (tree.Position.X, tree.Position.Z));
            Assert.Equal(w.Map.Flora.Find(Oak.Id), tree);
            Assert.DoesNotContain(flora.SeedlingsIn(Oak.Id.Tile), s => s.Index == Oak.Id.Index);
            Assert.True(flora.Covers(Spot.X, Spot.Z));
        }
        // And it can be felled again.
        Clear(w, Oak.Id);
        Assert.Null(w.Map.Flora.Find(Oak.Id));
        Assert.Null(w.Map.Flora.NewAt(Oak.Id));
    }

    [Fact]
    public void Land_without_a_tree_left_nearby_stays_bare()
    {
        var w = Open(out _, data: Eager);
        var all = from x in Enumerable.Range(Oak.Id.TileX - 1, 3) from z in Enumerable.Range(Oak.Id.TileZ - 1, 3) from p in w.Map.Flora.InTile((x, z)) where p.IsTree
                  select (Id: new PropId((short)x, (short)z, p.Index), Far: Vector2.Distance(new(p.Position.X, p.Position.Z), new(Spot.X, Spot.Z)));
        foreach (var (id, _) in all.Where(t => t.Far < 45f).ToList())
            w.Map.Flora.Remove(id);
        w.Run(1850);
        Assert.Null(w.Map.Flora.NewAt(Oak.Id));
        // Only its edge fills up again.
        Assert.NotEmpty(all.Where(t => t.Far is > 25f and < 45f && w.Map.Flora.NewAt(t.Id) != null).ToList());
        Assert.Empty(all.Where(t => t.Far < 24f && w.Map.Flora.NewAt(t.Id) != null).ToList());
    }

    [Fact]
    public void Nothing_spreads_into_a_base_and_boulders_never_come_back()
    {
        var w = Open(out _, data: Eager);
        var wood = Data.PieceOf(Data.Find("wood_foundation"))!;
        w.Server.AddBuilding(Oak.Prop.Position + new Vector3(8f, 1f, 0f), 0f, [(wood, default)], "ann");
        var boulders = from x in Enumerable.Range(-6, 12) from z in Enumerable.Range(-6, 12) from p in w.Map.Flora.InTile((x, z)) where !p.IsTree select new PropId((short)x, (short)z, p.Index);
        var gone = boulders.Take(40).Append(Oak.Id).ToList();
        foreach (var id in gone)
            w.Map.Flora.Remove(id);
        w.Run(1850);
        Assert.All(gone, id => Assert.Null(w.Map.Flora.NewAt(id)));
    }

    [Fact]
    public void Someone_in_the_way_only_delays_a_tree()
    {
        var w = Open(out var pass, at: Oak.Prop.Position + new Vector3(0.6f, 0.05f, 0f));
        var ann = w.Join("Ann");
        Clear(w, Oak.Id);
        Give(w, ann, "acorn");
        ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
        w.Run(5);
        pass(9 * 3600);
        w.Run(320);
        Assert.Null(w.Map.Flora.Find(Oak.Id));
        ann.Teleport(Spot.X + 6f, Spot.Z);
        w.Run(320);
        Assert.NotNull(w.Map.Flora.Find(Oak.Id));
    }

    [Fact]
    public void What_is_in_a_tunnel_below_a_tree_is_not_in_its_way()
    {
        var w = Open(out var pass);
        Clear(w, Oak.Id);
        w.Map.Flora.SetNew(Oak.Id.Tile, Oak.Id.Index, null);
        var ann = w.Join("Ann");
        Give(w, ann, "acorn");
        ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
        w.Run(5);
        var below = Oak.Prop.Position - new Vector3(0f, 6f, 0f);
        w.Server.Objects!.Add(new ObjectPose(below, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f)), resting: true);
        Assert.False(w.Server.Objects.IsClear(Oak.Prop.Position, 1.5f));
        pass(9 * 3600);
        w.Run(320);
        Assert.NotNull(w.Map.Flora.Find(Oak.Id));
    }

    [Fact]
    public void A_seedling_from_a_clock_that_was_ahead_still_grows()
    {
        var w = Open(out var pass);
        var ann = w.Join("Ann");
        Clear(w, Oak.Id);
        Give(w, ann, "acorn");
        ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
        w.Run(5);
        pass(-100 * 86400);
        w.Run(320);
        Assert.NotNull(w.Map.Flora.NewAt(Oak.Id));
        pass(8 * 3600 + 10);
        w.Run(320);
        Assert.NotNull(w.Map.Flora.Find(Oak.Id));
    }

    [Fact]
    public void Dead_trees_come_back_even_if_none_is_left()
    {
        var w = Open(out _, data: Eager);
        var all = (from x in Enumerable.Range(-20, 40) from z in Enumerable.Range(-20, 40) from p in w.Map.Flora.InTile((x, z)) where p.Kind == PropKind.DeadTree
            select new PropId((short)x, (short)z, p.Index)).ToList();
        Assert.NotEmpty(all);
        Clear(w, [.. all]);
        w.Run(1850);
        Assert.True(all.Count(id => w.Map.Flora.NewAt(id) != null) > all.Count * 0.8, $"{all.Count(id => w.Map.Flora.NewAt(id) != null)} of {all.Count}");
    }

    // --- Planting -------------------------------------------------------------------------------

    [Fact]
    public void Cut_trunks_give_seeds()
    {
        var w = Open(out _);
        var ann = w.Join("Ann");
        Give(w, ann, "stone_axe", 1);
        ann.Teleport(Spot.X, Spot.Z + 1f);
        w.Run(5);
        w.Play = c => (0, 0, 0, Buttons.Attack);
        Assert.True(WaitFor(w, () => w.Map.Flora.Find(Oak.Id) == null, 900));
        w.Play = null;
        w.Run(150);
        var trunk = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Trunk);
        ann.Teleport(trunk.Latest.Position.X, trunk.Latest.Position.Z + 0.8f);
        w.Run(5);
        w.Play = c => (0, 0, 0, Buttons.Attack);
        Assert.True(WaitFor(w, () => ann.Objects.Values.All(o => o.Kind != ObjectKind.Trunk), 900));
        w.Play = null;
        w.Run(60);
        Assert.Equal(2, ann.Objects.Values.Single(o => o.Kind == ObjectKind.Drop && o.Items.Item == Item("acorn")).Items.Count);
    }

    [Fact]
    public void Planted_trees_survive_restarts_at_every_age()
    {
        string path = Path.Combine(_folder, "world.db");
        NewTree young;
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(out _, store);
            var ann = w.Join("Ann");
            Clear(w, Oak.Id);
            Give(w, ann, "acorn", 3);
            ann.Plant(Slot(ann, "acorn"), Spot.X + 1, Spot.Z);
            w.Run(5);
            Assert.Equal(2, ann.Pack.CountOf(Item("acorn")));
            young = w.Map.Flora.NewAt(Oak.Id)!.Value;
            Assert.Equal((Spot.X + 1, Spot.Z), young.At(Oak.Id.Tile));
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(out var pass, store, start: Start + 8 * 3600 - 60);
            var ann = w.Join("Ann");
            Assert.Equal(young, ann.Terrain!.Flora.NewAt(Oak.Id));
            ann.Teleport(Spot.X + 5f, Spot.Z);
            pass(61);
            w.Run(320);
            Assert.True(ann.Terrain.Flora.NewAt(Oak.Id)!.Value.Grown);
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(out _, store, start: Start + 9 * 3600);
            var tree = w.Join("Ann").Terrain!.Flora.Find(Oak.Id)!.Value;
            Assert.Equal((Spot.X + 1f, (float)Spot.Z), (tree.Position.X, tree.Position.Z));
            Clear(w, Oak.Id);
        }
    }

    [Fact]
    public void A_felled_planted_tree_stays_gone_after_a_restart()
    {
        string path = Path.Combine(_folder, "felled.db");
        using (var store = new SqliteWorldStore(path))
        {
            var w = Open(out var pass, store);
            var ann = w.Join("Ann");
            Clear(w, Oak.Id);
            Give(w, ann, "acorn");
            Give(w, ann, "stone_axe");
            ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
            w.Run(5);
            pass(9 * 3600);
            w.Run(320);
            Assert.NotNull(w.Map.Flora.Find(Oak.Id));
            w.Server.SaveNow();
            ann.Hold(Slot(ann, "stone_axe"));
            ann.Teleport(Spot.X, Spot.Z + 1f);
            w.Run(5);
            w.Play = c => (0, 0, 0, Buttons.Attack);
            Assert.True(WaitFor(w, () => w.Map.Flora.Find(Oak.Id) == null, 900));
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            Assert.Empty(store.Load().Trees);
            var w = Open(out _, store);
            Assert.Null(w.Map.Flora.Find(Oak.Id));
        }
    }

    [Fact]
    public void Trees_need_room_soil_and_permission()
    {
        var w = Open(out _);
        var ann = w.Join("Ann");
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        Clear(w, Oak.Id);
        Give(w, ann, "acorn", 5);
        void Plant(int x, int z)
        {
            ann.Plant(Slot(ann, "acorn"), x, z);
            w.Run(70);
        }
        Plant(Spot.X, Spot.Z);
        Assert.Empty(refused);
        // In the same square, and too close by in another one
        Plant(Spot.X, Spot.Z + 1);
        Assert.Equal([BuildProblem.TreesTooClose], refused);
        var canyon = LivingTests.In("Canyon");
        var dry = Enumerable.Range(0, 200).Select(i => (X: (int)canyon.X + 65 + i % 20, Z: (int)canyon.Z + i / 20)).First(p => Land.BiomeAt(p.X, p.Z) == Biome.Canyon && ForestRules.Check(w.Map, null, null, p.X, p.Z) == BuildProblem.None);
        ann.Teleport(dry.X + 1f, dry.Z);
        w.Run(10);
        Plant(dry.X, dry.Z);
        Assert.Equal([BuildProblem.TreesTooClose, BuildProblem.Soil], refused);
        var wood = Data.PieceOf(Data.Find("wood_foundation"))!;
        var home = Oak.Prop.Position + new Vector3(9f, 1f, 0f);
        w.Server.AddBuilding(home, 0f, [(wood, default)], "bob");
        ann.Teleport(Spot.X, Spot.Z + 1.5f);
        w.Run(10);
        Plant(Spot.X, Spot.Z + 2);
        Assert.Equal([BuildProblem.TreesTooClose, BuildProblem.Soil, BuildProblem.Claimed], refused);
        // Nor may a stranger pull up what grows there.
        ann.Harvest(Spot.X, Spot.Z, early: true);
        w.Run(5);
        Assert.NotNull(w.Map.Flora.NewAt(Oak.Id));
        Assert.Equal(4, ann.Pack.CountOf(Item("acorn")));
    }

    [Fact]
    public void Seedlings_can_be_pulled_up_and_are_cleared_by_building()
    {
        var w = Open(out _);
        var ann = w.Join("Ann");
        Clear(w, Oak.Id);
        Give(w, ann, "acorn");
        ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
        w.Run(5);
        Assert.Equal(0, ann.Pack.CountOf(Item("acorn")));
        ann.Harvest(Spot.X, Spot.Z, early: true);
        w.Run(5);
        Assert.Equal(1, ann.Pack.CountOf(Item("acorn")));
        Assert.Null(ann.Terrain!.Flora.NewAt(Oak.Id));
        ann.Plant(Slot(ann, "acorn"), Spot.X, Spot.Z);
        w.Run(5);
        Assert.NotNull(ann.Terrain!.Flora.NewAt(Oak.Id));
        ann.Teleport(Spot.X + 4f, Spot.Z);
        Give(w, ann, "wood_foundation");
        w.Run(10);
        float highest = new[] { -2f, 0f, 2f }.SelectMany(x => new[] { -2f, 0f, 2f }.Select(z => Land.SurfaceAt(Spot.X + x, Spot.Z + z))).Max();
        ann.Place(new Site(0, default, new Vector3(Spot.X, highest + 0.3f, Spot.Z)));
        w.Run(10);
        Assert.Equal(1, w.Server.Builds!.Count);
        Assert.Null(w.Map.Flora.NewAt(Oak.Id));
        Assert.Null(ann.Terrain.Flora.NewAt(Oak.Id));
    }

    [Fact]
    public void A_wild_seedling_beside_a_planted_one_does_not_hold_it_back()
    {
        var w = Open(out var pass);
        var ann = w.Join("Ann");
        Clear(w, Oak.Id);
        Give(w, ann, "acorn");
        // In the next square over, 2 or 3 m from the wild one
        var (x, z) = Enumerable.Range(0, 49).Select(i => (X: Spot.X + i % 7 - 3, Z: Spot.Z + i / 7 - 3)).First(p => NewTree.SpotOf(p.X, p.Z).Id != Oak.Id && ForestRules.Check(w.Map, null, null, p.X, p.Z) == BuildProblem.None);
        ann.Teleport(Spot.X, Spot.Z + 6f);
        w.Run(5);
        ann.Plant(Slot(ann, "acorn"), x, z);
        w.Run(5);
        var planted = NewTree.SpotOf(x, z).Id;
        Assert.NotNull(w.Map.Flora.NewAt(planted));
        var (_, dx, dz) = NewTree.SpotOf(Spot.X, Spot.Z);
        w.Map.Flora.SetNew(Oak.Id.Tile, Oak.Id.Index, new NewTree(Oak.Id.Index, PropKind.Broadleaf, dx, dz, false, 0f));
        pass(9 * 3600);
        w.Run(320);
        Assert.NotNull(w.Map.Flora.Find(planted));
    }

    [Fact]
    public void Someone_who_was_away_sees_that_a_planted_tree_is_gone()
    {
        // In a tile where nothing was ever taken
        var map = new TerrainMap(Land);
        var (x, z) = (from i in Enumerable.Range(0, 40_000) let at = (X: i % 200 * 7 - 700, Z: i / 200 * 7 - 700)
                      where Land.BiomeAt(at.X, at.Z) == Biome.Meadow && map.Flora.NaturalAt(NewTree.SpotOf(at.X, at.Z).Id) == null && ForestRules.Check(map, null, null, at.X, at.Z) == BuildProblem.None
                          && Land.Starts.All(s => Vector2.Distance(new(s.X, s.Z), new(at.X, at.Z)) > 80f)
                      select at).First();
        var far = Land.Starts.MaxBy(s => Vector2.Distance(new(s.X, s.Z), new(x, z)))!;
        Assert.True(Vector2.Distance(new(far.X, far.Z), new(x, z)) > 14 * 64);
        var w = Open(out _, at: new Vector3(x, Land.SurfaceAt(x, z + 2) + 0.05f, z + 2));
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "acorn");
        ann.Plant(Slot(ann, "acorn"), x, z);
        w.Run(10);
        var id = NewTree.SpotOf(x, z).Id;
        Assert.NotNull(bob.Terrain!.Flora.NewAt(id));
        bob.Teleport(far.X, far.Z);
        w.Run(30);
        ann.Harvest(x, z, early: true);
        w.Run(10);
        Assert.Null(w.Map.Flora.NewAt(id));
        Assert.NotNull(bob.Terrain.Flora.NewAt(id));
        bob.Teleport(x, z + 2f);
        w.Run(30);
        Assert.Null(bob.Terrain.Flora.NewAt(id));
    }

    // --- Branches and stones --------------------------------------------------------------------

    [Fact]
    public void Branches_and_stones_come_back_sooner_where_people_arrive()
    {
        var flora = new Flora(Land);
        (PropId Id, Prop Prop) Find(bool beginning) =>
            (from x in Enumerable.Range(-14, 28) from z in Enumerable.Range(-14, 28) from p in flora.FindsIn((x, z)) where flora.IsBeginning(p.Position.X, p.Position.Z) == beginning
             select (new PropId((short)x, (short)z, p.Index), p)).First();
        foreach (var (find, hours) in new[] { (Find(true), 1), (Find(false), 6) })
        {
            string path = Path.Combine(_folder, $"finds{hours}.db");
            using (var store = new SqliteWorldStore(path))
            {
                var w = Open(out _, store, at: find.Prop.Position + new Vector3(0, 0.05f, 0.5f));
                var ann = w.Join("Ann");
                ann.Gather(find.Id);
                w.Run(5);
                Assert.Equal(1, ann.Pack.CountOf(Data.YieldOf(find.Prop.Kind)!.Value.Item));
                Assert.Null(ann.Terrain!.Flora.Find(find.Id));
                w.Server.SaveNow();
            }
            using (var store = new SqliteWorldStore(path))
            {
                var w = Open(out var pass, store, at: find.Prop.Position + new Vector3(0, 0.05f, 0.5f), start: Start + hours * 3600 - 30);
                var ann = w.Join("Ann");
                w.Run(320);
                Assert.Null(ann.Terrain!.Flora.Find(find.Id));
                pass(60);
                w.Run(320);
                Assert.NotNull(ann.Terrain.Flora.Find(find.Id));
            }
        }
    }

    [Fact]
    public void What_was_picked_up_before_anything_came_back_does_so_too()
    {
        var flora = new Flora(Land);
        var find = flora.FindsIn((3, 3)).First();
        string path = Path.Combine(_folder, "older.db");
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges { LandId = Land.Id };
            changes.GoneProps.Add((3, 3, new GoneProps().With(find.Index)));
            store.Save(changes);
        }
        using (var store = new SqliteWorldStore(path))
        {
            // The server looks at the clock while it opens the world.
            var w = Open(out var pass, store, start: DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            w.Run(320);
            Assert.False(w.Map.Flora.Stands((3, 3), find));
            pass(7 * 3600);
            w.Run(320);
            Assert.True(w.Map.Flora.Stands((3, 3), find));
        }
    }

    // --- Messages and rules ---------------------------------------------------------------------

    [Fact]
    public void Every_place_belongs_to_one_spot()
    {
        for (int x = -130; x < 130; x += 7)
            for (int z = -130; z < 130; z += 3)
            {
                var (id, dx, dz) = NewTree.SpotOf(x, z);
                var tree = new NewTree(id.Index, PropKind.Pine, dx, dz, false, 0f);
                Assert.True(tree.Valid);
                Assert.Equal((x, z), tree.At(id.Tile));
                Assert.Equal(TerrainMap.TileOf(x, z), id.Tile);
            }
        foreach (var p in new Flora(Land).InTile(Oak.Id.Tile))
            Assert.Equal(p.Index, NewTree.SpotOf((int)p.Position.X, (int)p.Position.Z).Id.Index);
    }

    [Theory]
    [InlineData("\"growHours\": 8", "\"growHours\": 0")]
    [InlineData("\"acorn\": { \"tree\": \"broadleaf\"", "\"acorn\": { \"tree\": \"rock\"")]
    [InlineData("\"acorn\": {", "\"root\": {")]
    [InlineData("\"acorn\": {", "\"nothing\": {")]
    [InlineData("\"tree\": \"pine\"", "\"tree\": \"broadleaf\"")]
    [InlineData("\"seedsPerTree\": 2", "\"seedsPerTree\": 21")]
    public void Mistakes_in_the_rules_are_reported(string from, string to)
    {
        Assert.Contains(from, Data.RulesText);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText, Data.RulesText.Replace(from, to), Data.RecipesText, Data.PiecesText, Data.DishesText));
    }
}
