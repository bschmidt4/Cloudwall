using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Microsoft.Data.Sqlite;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What an independent review of building found.</summary>
public sealed partial class BuildTests
{
    private static GameData Rules(string find, string replace) => GameData.Parse(At("items.json"),
        At("rules.json").Replace("\"startClear\": 60", "\"startClear\": 0").Replace(find, replace), At("recipes.json"), At("pieces.json"));

    private static uint AddBench(Session s, Vector3 at) =>
        s.Objects.Add(new ObjectPose(at with { Y = s.Map.HeightAt(at.X, at.Z) }, Quaternion.Identity), resting: true, ObjectForm.Bench);

    private static uint? BenchIn(Session s) => s.Objects.Ids.Where(i => s.Objects.FormOf(i)!.Value.Kind == ObjectKind.Bench).Select(i => (uint?)i).SingleOrDefault();

    private static List<BuildProblem> Refusals(ClientSession c)
    {
        var all = new List<BuildProblem>();
        c.BuildRefused += all.Add;
        return all;
    }

    [Fact]
    public void A_bench_that_was_taken_along_can_be_set_up_again()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone_hammer");
        ann.TakeBench(AddBench(s, Start + new Vector3(0, 0, -1.5f)));
        s.Run(10);
        Assert.Null(BenchIn(s));
        Assert.Equal(1, Has(ann, "workbench"));
        Assert.True(ann.StandBrought(0f));
        s.Run(60);
        Assert.Equal(0, Has(ann, "workbench"));
        Assert.NotNull(BenchIn(s));
        Assert.DoesNotContain(s.Objects.Ids, i => s.Objects.FormOf(i)!.Value.Kind == ObjectKind.Drop);
    }

    [Fact]
    public void A_false_height_doesnt_get_around_a_claim()
    {
        var s = World();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben", "stone_shovel");
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", Foundation(Ahead)));
        // About 8.5 m from the nearest edge
        var spot = Ahead + new Vector3(10f, 0f, 0f);
        ben.Teleport(spot.X, spot.Z);
        s.Run(10);
        var refused = Refusals(ben);
        float before = s.Map.HeightAt(spot.X, spot.Z);
        ben.Dig(spot with { Y = before + 5.5f }, false);
        s.Run(20);
        Assert.Equal([BuildProblem.Claimed], refused);
        Assert.Equal(before, s.Map.HeightAt(spot.X, spot.Z));
        Carry(s, ben, "hatch");
        ben.PlaceHatch(spot with { Y = before + 5.5f });
        s.Run(20);
        Assert.Equal([BuildProblem.Claimed, BuildProblem.Claimed], refused);
        Assert.Empty(s.Map.Cellars);
    }

    [Fact]
    public void A_cellar_belongs_to_whoever_dug_it_even_after_a_restart()
    {
        Cellar cellar;
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "cellar.db")))
        {
            var s = new Session(Start, store, Data);
            var ann = Join(s, "Ann");
            Carry(s, ann, "hatch");
            ann.PlaceHatch(Start + new Vector3(0, 0, 2));
            s.Run(20);
            cellar = Assert.Single(s.Map.Cellars);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "cellar.db")))
        {
            var s = new Session(Start, store, Data);
            Assert.Equal(cellar, Assert.Single(s.Map.Cellars));
            ClientSession ben = Join(s, "Ben"), ann = Join(s, "Ann");
            var over = new Vector3(cellar.X + 1f, cellar.Height, cellar.Z + 7f);
            foreach (var who in new[] { ben, ann })
            {
                who.Teleport(over.X, over.Z + 4f);
                s.Run(20);
                var site = who.Builds!.Snap(Kind("wood_foundation"), over, 0f, 0, who.Terrain!)!.Value;
                Assert.True(site.AtCellar);
                Assert.Equal(who == ben ? BuildProblem.Claimed : BuildProblem.None, Build(s, who, "wood_foundation", site));
            }
        }
    }

    [Fact]
    public void Cellars_and_players_from_older_saves_are_as_they_were()
    {
        string path = Path.Combine(_folder, "old-cellar.db");
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges { LandId = GatherTests.Land.Id };
            changes.Cellars.Add(new Cellar(3, 10, 20, 5f));
            changes.CellarOwners.Add((3, "ann"));
            changes.Players.Add(new PlayerRecord("Ann", 0, new MoveState(), float.NaN, []));
            store.Save(changes);
        }
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "ALTER TABLE cellars DROP COLUMN margin; ALTER TABLE cellars DROP COLUMN owner; ALTER TABLE cellars DROP COLUMN idle; ALTER TABLE cellars DROP COLUMN cave; DROP TABLE rock; ALTER TABLE objects DROP COLUMN owner; ALTER TABLE objects DROP COLUMN health; DROP TABLE islands; ALTER TABLE players DROP COLUMN health; ALTER TABLE players DROP COLUMN food; "
                + "ALTER TABLE players DROP COLUMN look; ALTER TABLE players DROP COLUMN figure; ALTER TABLE players DROP COLUMN identity; ALTER TABLE players DROP COLUMN effect_strength; ALTER TABLE players DROP COLUMN water; ALTER TABLE players DROP COLUMN exposure; ALTER TABLE players DROP COLUMN wet; ALTER TABLE objects DROP COLUMN burns; ALTER TABLE objects DROP COLUMN island; ALTER TABLE players DROP COLUMN effect; ALTER TABLE players DROP COLUMN effect_for; DROP TABLE plants; DROP TABLE crops; DROP TABLE trees; ALTER TABLE pieces DROP COLUMN worn; ALTER TABLE pieces DROP COLUMN sleeper; ALTER TABLE players DROP COLUMN slept; ALTER TABLE players DROP COLUMN fate; ALTER TABLE players DROP COLUMN cause; ALTER TABLE players DROP COLUMN fate_by; ALTER TABLE players DROP COLUMN bed_ready; ALTER TABLE players DROP COLUMN powers; ALTER TABLE players DROP COLUMN clan_ready; ALTER TABLE players DROP COLUMN jobs; DROP TABLE clans; DROP TABLE ships; DROP TABLE bans; DROP TABLE deeds; DROP TABLE reports; DROP TABLE losses; ALTER TABLE pieces DROP COLUMN burns; UPDATE facts SET value = '4' WHERE name = 'version'";
            command.ExecuteNonQuery();
        }
        using var again = new SqliteWorldStore(path);
        var world = again.Load();
        var cellar = Assert.Single(world.Cellars);
        Assert.Equal((7, 15), (cellar.MinX, cellar.MaxX));
        Assert.Empty(world.CellarOwners);
        Assert.Equal(new Vitals(), Assert.Single(world.Players).Vitals);

        var w = new PacketWriter();
        cellar.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(cellar, Cellar.Read(ref r));
    }

    [Fact]
    public void A_world_from_the_middle_of_a_change_is_repaired_without_mixing_anything_up()
    {
        string path = Path.Combine(_folder, "half-done.db");
        new SqliteWorldStore(path).Dispose();
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "ALTER TABLE players DROP COLUMN wet";
            command.ExecuteNonQuery();
        }
        var vitals = new Vitals { Health = 71f, Food = 62f, Water = 53f, Exposure = -14f, WetFor = 25f, Effect = Effect.Warming, EffectFor = 36f };
        using (var store = new SqliteWorldStore(path))
        {
            var changes = new WorldChanges { LandId = GatherTests.Land.Id };
            changes.Players.Add(new PlayerRecord("Ann", 2, new MoveState { Position = new(1, 2, 3), Stamina = 44 }, 5f, []) { Vitals = vitals, Figure = Figure.Woman, Guise = Guise.Any(Figure.Woman, new Random(5)) });
            store.Save(changes);
        }
        Assert.Equal(GatherTests.Land.Id, SqliteWorldStore.LandOf(path));
        using var again = new SqliteWorldStore(path);
        var ann = Assert.Single(again.Load().Players);
        Assert.Equal((vitals, Figure.Woman, Guise.Any(Figure.Woman, new Random(5))), (ann.Vitals, ann.Figure, ann.Guise));
        Assert.Equal((2, 44, new Vector3(1, 2, 3)), (ann.Start, ann.State.Stamina, ann.State.Position));
        // Not while another server has it open
        Assert.Throws<InvalidOperationException>(() => SqliteWorldStore.LandOf(path));
    }

    [Fact]
    public void Nobody_works_or_gathers_through_a_wall()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone_axe");
        var at = Start + new Vector3(0, 0, -1.5f);
        at.Y = s.Map.HeightAt(at.X, at.Z) + LogShape.Radius;
        uint log = s.Objects.Add(new ObjectPose(at, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)), resting: true);
        s.Wall = (from, to) => to.Z < Start.Z - 0.8f != from.Z < Start.Z - 0.8f;
        s.Run(60, ann, at);
        Assert.Equal(0, ann.Pack.Slots[0].Wear);
        // Bare hands don't roll it either.
        ann.Hold(1);
        s.Run(60, ann, at);
        Assert.False(s.Objects.IsMoving(log));
        s.Wall = null;
        ann.Hold(0);
        s.Run(60, ann, at);
        Assert.True(ann.Pack.Slots[0].Wear > 0);

        var flora = s.Map.Flora;
        var tile = TerrainMap.TileOf((int)Start.X, (int)Start.Z);
        var find = flora.FindsIn(tile).First();
        ann.Teleport(find.Position.X, find.Position.Z);
        s.Run(20);
        var id = new PropId((short)tile.X, (short)tile.Z, find.Index);
        s.Wall = (_, _) => true;
        ann.Gather(id);
        s.Run(10);
        Assert.NotNull(flora.Find(id));
        s.Wall = null;
        ann.Gather(id);
        s.Run(10);
        Assert.Null(flora.Find(id));
    }

    [Fact]
    public void A_bench_in_a_claim_is_private_near_the_start_too()
    {
        var strict = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));
        var s = new Session(Start, null, strict);
        var house = Start + new Vector3(63f, 0f, 0f);
        house.Y = s.Map.HeightAt(house.X, house.Z) + 1f;
        s.Server.AddBuilding(house, 0f, [(Kind("wood_foundation"), default)], "ann");
        var at = Start + new Vector3(58f, 0f, 0f);
        uint bench = AddBench(s, at);
        ClientSession ben = Join(s, "Ben", "stone_hammer"), ann = Join(s, "Ann", "stone_hammer");
        var refused = Refusals(ben);
        foreach (var who in new[] { ben, ann })
        {
            who.Teleport(at.X, at.Z + 1.5f);
            s.Run(20);
            who.TakeBench(bench);
            s.Run(10);
        }
        Assert.Equal([BuildProblem.Private], refused);
        Assert.Equal((0, 1), (Has(ben, "workbench"), Has(ann, "workbench")));
    }

    [Fact]
    public void Pieces_that_stricter_rules_no_longer_hold_fall_when_the_world_opens()
    {
        string path = Path.Combine(_folder, "strict.db");
        var origin = Ahead with { Y = Ahead.Y + 1f };
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data);
            s.Server.AddBuilding(origin, 0f,
                [(Kind("wood_foundation"), default), (Kind("wood_wall"), default), .. Enumerable.Range(0, 4).Select(i => (Kind("wood_floor"), new Place(0, 1, i))),
                 (Kind("chest"), new Place(0, 1, 3))], "ann");
            Assert.Equal(7, s.Server.Builds!.Count);
            s.Server.SaveNow();
        }
        for (int i = 0; i < 2; i++)
        {
            using var store = new SqliteWorldStore(path);
            var s = new Session(Start, store, Rules("\"up\": 10, \"side\": 25", "\"up\": 10, \"side\": 40"));
            // Two floors and the chest on the last one
            Assert.Equal(i == 0 ? 3 : 0, s.Server.FellOnLoad);
            Assert.Equal(4, s.Server.Builds!.Count);
            Assert.All(s.Server.Builds.Buildings.Values.Single().Pieces, p => Assert.True(p.Strength > 0));
            s.Run(60);
            Assert.Equal(3, s.Objects.Ids.Sum(id => s.Objects.ContentsOf(id)?.Sum(c => c.Count) ?? 0));
            s.Server.SaveNow();
        }
    }

    [Fact]
    public void Two_buildings_cant_run_through_each_other()
    {
        var map = new BuildingMap(Data.Building);
        var a = map.Open(1, Vector3.Zero, 0f);
        uint id = 0;
        void Add(Building b, string item, Place at) => Assert.True(map.Add(b, new Piece(++id, Kind(item), at)));
        Add(a, "wood_foundation", default);
        Add(a, "wood_wall", default);
        Add(a, "wood_floor", new Place(1, 0, 0));
        Add(a, "wood_stairs", new Place(0, -1, 1, 0));

        bool Runs(PieceShape shape, Place at, Vector3 origin, float yaw = 0f) => map.OverlapsAnother(new Building(0, origin, yaw, Data.Building), shape, at, false);
        // On its floor, its stairs, and across its wall
        Assert.True(Runs(PieceShape.Foundation, default, new Vector3(4f, 0.5f, 0.5f)));
        Assert.True(Runs(PieceShape.Foundation, default, new Vector3(0.5f, 0f, 3.2f), 0.2f));
        Assert.True(Runs(PieceShape.Wall, new Place(0, 0, 0, 1), new Vector3(1.5f, 0.5f, -1.5f)));
        Assert.True(Runs(PieceShape.Floor, new Place(0, 0, 0), new Vector3(0.2f, 1.5f, -1f)));
        // Right beside it, or above it
        Assert.False(Runs(PieceShape.Foundation, default, new Vector3(-3f, 0.4f, 0f)));
        Assert.False(Runs(PieceShape.Floor, new Place(0, 0, 0), new Vector3(0f, 3.25f, 0f)));
        // The same building is no obstacle to itself.
        Assert.False(map.OverlapsAnother(a, PieceShape.Wall, new Place(0, 0, 0), false));
    }

    [Fact]
    public void Boxes_overlap_only_when_they_go_into_each_other()
    {
        var box = new SolidBox(Vector3.Zero, new Vector3(2f), Quaternion.Identity);
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f);
        Assert.True(box.Overlaps(new SolidBox(new Vector3(1.8f, 0, 0), new Vector3(2f), Quaternion.Identity), 0.15f));
        Assert.False(box.Overlaps(new SolidBox(new Vector3(1.9f, 0, 0), new Vector3(2f), Quaternion.Identity), 0.15f));
        // A corner reaches further than a side.
        Assert.True(box.Overlaps(new SolidBox(new Vector3(2.2f, 0, 0), new Vector3(2f), turned), 0.15f));
        Assert.False(box.Overlaps(new SolidBox(new Vector3(1.9f, 0, 1.9f), new Vector3(2f), turned), 0f));
        Assert.True(box.Overlaps(box, 0.15f));
    }

    [Fact]
    public void Ground_cant_be_raised_or_tunneled_into_what_is_built()
    {
        var ground = new TerrainMap(GatherTests.Land);
        var map = new BuildingMap(Data.Building);
        map.Protect(ground);
        var origin = Start with { Y = Start.Y + 0.6f };
        var house = map.Open(1, origin, 0f);
        map.Add(house, new Piece(1, Kind("wood_foundation"), default));
        map.Add(house, new Piece(2, Kind("wood_floor"), new Place(1, 0, 0)));
        map.Add(house, new Piece(3, Kind("wood_floor"), new Place(2, 0, 0)));
        var below = origin + new Vector3(7.5f, 0f, 1.5f);
        Assert.True(ground.Dig(below, raise: true).Empty);
        Assert.False(ground.Dig(below, raise: false).Empty);

        // Stairs that go down where the far end of a cellar's room would be
        var other = new TerrainMap(GatherTests.Land);
        var hatch = Start + new Vector3(-20f, 0f, 0f);
        Assert.True(other.CanPlaceCellar(hatch));
        var stairs = new BuildingMap(Data.Building);
        stairs.Protect(other);
        float top = other.HeightAt((int)MathF.Round(hatch.X), (int)MathF.Round(hatch.Z));
        var beside = stairs.Open(1, new Vector3(MathF.Round(hatch.X) - 0.5f, top + 0.15f, MathF.Round(hatch.Z) + 13.2f), 0f);
        stairs.Add(beside, new Piece(1, Kind("wood_foundation"), default));
        Assert.True(other.CanPlaceCellar(hatch));
        stairs.Add(beside, new Piece(2, Kind("wood_stairs"), new Place(0, Place.Below, -1, 2)));
        Assert.False(other.CanPlaceCellar(hatch));
    }

    [Fact]
    public void Away_from_a_cellar_a_house_can_be_turned_and_follows_the_ground()
    {
        var ground = new TerrainMap(GatherTests.Land);
        ground.AddCellar(new Cellar(1, (int)Start.X, (int)Start.Z, Start.Y + 3f));
        var map = new BuildingMap(Data.Building);
        var beside = map.Snap(Kind("wood_foundation"), Start + new Vector3(1f, 0f, 7f), 0.7f, 0, ground)!.Value;
        Assert.True(beside.AtCellar);
        var away = map.Snap(Kind("wood_foundation"), Start + new Vector3(11.5f, 0f, 7f), 0.7f, 0, ground)!.Value;
        Assert.False(away.AtCellar);
        Assert.Equal(0.7f, away.Yaw, 3);
    }

    [Theory]
    [InlineData("\"claimReach\": 10,", "claimReach")]
    [InlineData("\"startClear\": 0,", "startClear")]
    [InlineData("\"slowPercentEach\": 5,", "slowPercentEach")]
    public void A_missing_rule_is_an_error_instead_of_none_at_all(string line, string name) =>
        Assert.Contains(name, Assert.Throws<InvalidDataException>(() => Rules(line, "")).Message);

    [Fact]
    public void Closing_a_chest_while_news_about_it_is_on_its_way_keeps_it_closed()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Build(s, ann, "chest", new Site(house, new Place(0, 0, 0, 2)));
        uint chest = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Chest).Id;
        ann.UsePiece(chest);
        s.Run(10);
        int opened = 0;
        ann.ChestChanged += () => opened += ann.Chest != null ? 1 : 0;
        ann.MoveInChest(false, 0, true, 0, 1);
        ann.CloseChest();
        s.Run(10);
        Assert.Equal((0, 0u), (opened, ann.ChestId));
        // It can be opened again.
        ann.UsePiece(chest);
        s.Run(10);
        Assert.Equal((1, chest), (opened, ann.ChestId));
        Assert.Equal(1, ann.Chest!.Slots[0].Count);
    }
}
