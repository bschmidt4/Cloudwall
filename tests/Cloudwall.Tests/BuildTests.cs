using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed partial class BuildTests : IDisposable
{
    private static string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    /// <summary>The real rules, except that building is allowed at the start points.</summary>
    private static readonly GameData Data = GameData.Parse(At("items.json"), At("rules.json").Replace("\"startClear\": 60", "\"startClear\": 0"), At("recipes.json"), At("pieces.json"));
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-build").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static PieceKind Kind(string item) => Data.PieceOf(Data.Find(item))!;

    // --- The grid -------------------------------------------------------------------------------

    private uint _id;
    private readonly Building _house = new(1, Vector3.Zero, 0f, Data.Building);

    private Piece Put(string item, int x, int level, int z, int turn = 0)
    {
        var place = new Place(x, level, z, turn);
        Assert.Equal(BuildProblem.None, _house.Fits(Kind(item), place));
        var piece = new Piece(++_id, Kind(item), place);
        Assert.True(_house.Add(piece));
        return piece;
    }

    private BuildProblem Try(string item, int x, int level, int z, int turn = 0) => _house.Fits(Kind(item), new Place(x, level, z, turn));

    [Fact]
    public void Only_foundations_stand_on_the_ground_and_everything_else_needs_support()
    {
        Assert.Equal(BuildProblem.Unsupported, Try("wood_wall", 0, 0, 0));
        Assert.Equal(BuildProblem.Unsupported, Try("wood_floor", 0, 0, 0));
        Assert.Equal(BuildProblem.Uneven, Try("wood_foundation", 0, 1, 0));
        Put("wood_foundation", 0, 0, 0);
        Assert.Equal(BuildProblem.Taken, Try("wood_foundation", 0, 0, 0));
        Assert.Equal(90, Put("wood_wall", 0, 0, 0).Strength);
        Assert.Equal(BuildProblem.Taken, Try("wood_window", 0, 0, 0, 2));
        // The far side of the foundation is the near side of the next cell.
        Assert.Equal(90, Put("wood_wall", 0, 0, 1).Strength);
        Assert.Equal(80, Put("wood_floor", 0, 1, 0).Strength);
        Assert.Equal(80, Put("wood_wall", 0, 1, 0).Strength);
        Assert.Equal(BuildProblem.Unsupported, Try("wood_wall", 5, 0, 5));
    }

    [Fact]
    public void Floors_reach_out_only_so_far()
    {
        Put("wood_foundation", 0, 0, 0);
        Put("wood_wall", 0, 0, 0);
        int reached = 0;
        while (Try("wood_floor", reached, 1, 0) == BuildProblem.None)
            Put("wood_floor", reached++, 1, 0);
        // Two of them rest on the wall, because it ends where the second begins.
        Assert.Equal(5, reached);
        Assert.Equal(BuildProblem.Unsupported, Try("wood_floor", reached, 1, 0));
        // Another wall below makes it firm again.
        Put("wood_foundation", 3, 0, 0);
        Put("wood_wall", 3, 0, 0);
        Assert.Equal(BuildProblem.None, Try("wood_floor", reached, 1, 0));
    }

    [Fact]
    public void Doors_need_a_doorway_and_chests_a_floor()
    {
        Put("wood_foundation", 0, 0, 0);
        Assert.Equal(BuildProblem.NeedsDoorway, Try("wood_door", 0, 0, 0));
        Put("wood_doorway", 0, 0, 0);
        Put("wood_door", 0, 0, 0);
        Assert.Equal(BuildProblem.NeedsFloor, Try("chest", 0, 1, 0));
        Put("chest", 0, 0, 0, 3);
        // Stairs would run right through the chest.
        Assert.Equal(BuildProblem.Taken, Try("wood_stairs", 0, 0, 0));
    }

    [Fact]
    public void Stairs_keep_the_way_up_open()
    {
        Put("wood_foundation", 0, 0, 0);
        Put("wood_stairs", 0, 0, 0);
        Assert.Equal(BuildProblem.Taken, Try("wood_floor", 0, 1, 0));
        Put("wood_foundation", 1, 0, 0);
        Put("wood_wall", 1, 0, 0);
        Put("wood_floor", 1, 1, 0);
        Assert.Equal(BuildProblem.Taken, Try("wood_stairs", 1, 0, 0));
    }

    [Fact]
    public void Stairs_can_lead_up_from_the_ground()
    {
        Assert.Equal(BuildProblem.Unsupported, Try("wood_stairs", 0, -1, 1, 0));
        var ground = Put("wood_foundation", 0, 0, 0);
        // Rising toward -Z, from the cell in front of it
        var steps = Put("wood_stairs", 0, -1, 1, 0);
        Assert.Equal(BuildProblem.Taken, Try("wood_foundation", 0, 0, 1));
        Assert.Equal(BuildProblem.Uneven, Try("wood_wall", 1, -1, 0));
        Assert.Equal([steps], _house.Remove(ground));
        var w = new PacketWriter();
        steps.Write(w.Begin(MessageType.PieceBuilt));
        var r = new PacketReader(w.Span[1..]);
        Assert.Equal(steps.At, Piece.Read(ref r, Data)!.At);
    }

    [Fact]
    public void Wood_cant_carry_stone()
    {
        Put("wood_foundation", 0, 0, 0);
        Assert.Equal(BuildProblem.Unsupported, Try("stone_wall", 0, 0, 0));
        Put("stone_foundation", 1, 0, 0);
        Put("stone_wall", 1, 0, 0);
        Assert.Equal(BuildProblem.None, Try("wood_floor", 1, 1, 0));
    }

    [Fact]
    public void What_nothing_holds_up_any_more_falls()
    {
        var ground = Put("wood_foundation", 0, 0, 0);
        var near = Put("wood_wall", 0, 0, 0);
        var far = Put("wood_wall", 0, 0, 1);
        var floor = Put("wood_floor", 0, 1, 0);
        var chest = Put("chest", 0, 1, 0);
        Assert.Empty(_house.Remove(near));
        Assert.Equal(80, floor.Strength);
        Assert.Equal([floor, chest], _house.Remove(far));
        Assert.Equal([ground], _house.Pieces);
        // Nothing is left behind that could still hold something.
        Assert.Equal(BuildProblem.Unsupported, Try("wood_wall", 0, 1, 0));
    }

    /// <summary>The server and every client must agree on what falls, whatever order they heard of it in.</summary>
    [Fact]
    public void Strength_depends_only_on_what_stands_not_on_how_it_came_about()
    {
        string[] items = [.. Data.Pieces.Where(p => p.Shape != PieceShape.Hatch).Select(p => p.Item.Id)];
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            var a = new Building(1, Vector3.Zero, 0f, Data.Building);
            uint id = 0;
            for (int step = 0; step < 500; step++)
            {
                if (a.Pieces.Count > 1 && random.Next(5) == 0)
                {
                    a.Remove(a.Pieces.ElementAt(random.Next(a.Pieces.Count)));
                    continue;
                }
                var kind = Kind(a.Pieces.Count < 4 ? "stone_foundation" : items[random.Next(items.Length)]);
                var place = new Place(random.Next(4), random.Next(4), random.Next(4), PieceForm.OnPoint(kind.Shape) ? random.Next(16) : PieceForm.Turns(kind.Shape) ? random.Next(4) : 0);
                if (a.Fits(kind, place) == BuildProblem.None)
                    a.Add(new Piece(++id, kind, place));
            }
            var b = new Building(1, Vector3.Zero, 0f, Data.Building);
            foreach (var piece in a.Pieces.OrderBy(_ => random.Next()))
                Assert.True(b.Add(new Piece(piece.Id, piece.Kind, piece.At)));
            Assert.All(a.Pieces, p => Assert.True(p.Strength > 0));
            var there = b.Pieces.ToDictionary(p => p.Id);
            Assert.All(a.Pieces, p => Assert.Equal(p.Strength, there[p.Id].Strength));
            if (a.Pieces.Count == 0)
                continue;
            var gone = a.Pieces.ElementAt(random.Next(a.Pieces.Count));
            Assert.Equal(a.Remove(gone).Select(p => p.Id), b.Remove(there[gone.Id]).Select(p => p.Id));
        }
    }

    [Fact]
    public void A_piece_survives_the_wire()
    {
        var w = new PacketWriter();
        var piece = new Piece(70_000, Kind("wood_door"), new Place(-60, 20, 60, 3)) { Open = true, Shallow = true };
        piece.Write(w.Begin(MessageType.PieceBuilt));
        var r = new PacketReader(w.Span[1..]);
        var back = Piece.Read(ref r, Data)!;
        Assert.True(r.Complete);
        Assert.Equal((piece.Id, piece.Kind, piece.At, true, true), (back.Id, back.Kind, back.At, back.Open, back.Shallow));
    }

    // --- Where someone looks --------------------------------------------------------------------

    private static readonly Vector3 Start = StartOf(0);
    private static Vector3 StartOf(int i)
    {
        var at = GatherTests.Land.Starts[i];
        return new Vector3(at.X, new TerrainMap(GatherTests.Land).HeightAt(at.X, at.Z) + 0.1f, at.Z);
    }

    [Fact]
    public void A_piece_goes_where_someone_looks()
    {
        var map = new BuildingMap(Data.Building);
        var ground = new TerrainMap(GatherTests.Land);
        var aim = Start + new Vector3(0, 0, -4);
        var first = map.Snap(Kind("wood_foundation"), aim, 0.3f, 0, ground)!.Value;
        Assert.Equal(0u, first.Building);
        Assert.Equal(0.3f, first.Yaw, 3);
        Assert.True(map.TryOpen(first, out var planned));
        Assert.True(Vector2.Distance(new(aim.X, aim.Z), new(planned.MiddleOf(PieceShape.Foundation, first.At).X, planned.MiddleOf(PieceShape.Foundation, first.At).Z)) < 0.1f);
        Assert.Null(map.Snap(Kind("wood_wall"), aim, 0f, 0, ground));

        var house = map.Open(5, first.Origin, first.Yaw);
        map.Add(house, new Piece(1, Kind("wood_foundation"), first.At));
        // Beside it: the next cell, on the same grid
        var beside = house.ToWorld(new Vector3(4.4f, 0f, 1.5f));
        Assert.Equal(new Site(5, new Place(1, 0, 0)), map.Snap(Kind("wood_foundation"), beside, 1f, 0, ground));
        // Its far edge, seen from +Z
        var edge = house.ToWorld(new Vector3(1.4f, 0.4f, 0.2f));
        Assert.Equal(new Place(0, 0, 0), map.Snap(Kind("wood_wall"), edge, 0.3f, 0, ground)!.Value.At);
        // Turned around, it stands on the same edge.
        Assert.Equal(new Place(0, 0, 0, 2), map.Snap(Kind("wood_doorway"), edge, 0.3f, 1, ground)!.Value.At);
        // On the ground in front, stairs lead up to it.
        Assert.Equal(new Place(0, -1, 1, 0), map.Snap(Kind("wood_stairs"), house.ToWorld(new Vector3(1.5f, -0.2f, 4f)), 0.3f, 0, ground)!.Value.At);
        // Inside, they rise away from whoever builds them.
        Assert.Equal(new Place(0, 0, 0, 0), map.Snap(Kind("wood_stairs"), house.ToWorld(new Vector3(1.5f, 0.5f, 1.5f)), 0.3f, 0, ground)!.Value.At);
        Assert.Equal(new Place(0, 0, 0, 1), map.Snap(Kind("wood_stairs"), house.ToWorld(new Vector3(1.5f, 0.5f, 1.5f)), 0.3f + MathF.PI / 2f, 0, ground)!.Value.At);
    }

    // --- Together with others -------------------------------------------------------------------

    private Session World(string? file = null, Vector3? spawn = null) => new(spawn ?? Start, file == null ? null : new SqliteWorldStore(Path.Combine(_folder, file)), Data);

    private static ClientSession Join(Session s, string name, params string[] things)
    {
        var c = s.Join(name);
        foreach (string item in things)
            c.GiveItem(Data.Find(item)!.Index, 1);
        s.Run(10);
        return c;
    }

    private static int Has(ClientSession c, string item) => c.Pack.CountOf(Data.Find(item)!.Index);

    /// <summary>Gives a player something to build and has them take it in hand.</summary>
    private static void Carry(Session s, ClientSession c, string item)
    {
        c.GiveItem(Data.Find(item)!.Index, 1);
        s.Run(5);
        c.Hold(c.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == Data.Find(item)!.Index));
        s.Run(5);
        Assert.Equal(item, c.InHand?.Id);
    }

    private static Site Foundation(Vector3 at, float yaw = 0f) =>
        new BuildingMap(Data.Building).Snap(Kind("wood_foundation"), at, yaw, 0, new TerrainMap(GatherTests.Land))!.Value;

    private static BuildProblem Build(Session s, ClientSession c, string item, Site site)
    {
        int before = Has(c, item), held = c.Hand;
        Carry(s, c, item);
        var problem = BuildProblem.None;
        void Note(BuildProblem p) => problem = p;
        c.BuildRefused += Note;
        c.Place(site, fromHand: true);
        s.Run(10);
        c.BuildRefused -= Note;
        // It is either built or still in hand.
        Assert.Equal(problem != BuildProblem.None, Has(c, item) > before);
        int hand = c.Hand;
        c.Hold(held);
        if (problem != BuildProblem.None)
        {
            c.DropItem(hand, 1);
            s.Run(40);
            foreach (uint id in s.Objects.Ids.Where(i => s.Objects.FormOf(i)!.Value.Kind == ObjectKind.Drop).ToList())
                s.Objects.Remove(id);
        }
        return problem;
    }

    private static readonly Vector3 Ahead = Start + new Vector3(0, 0, -4);

    [Fact]
    public void Two_players_see_the_same_house_and_it_survives_a_restart()
    {
        uint chest, door;
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "house.db")))
        {
            var s = new Session(Start, store, Data);
            ClientSession ann = Join(s, "Ann", "stone", "stone"), ben = Join(s, "Ben");
            Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", Foundation(Ahead)));
            uint house = Assert.Single(ann.Builds!.Buildings.Keys);
            Assert.Equal(BuildProblem.None, Build(s, ann, "wood_doorway", new Site(house, new Place(0, 0, 1))));
            Assert.Equal(BuildProblem.None, Build(s, ann, "wood_door", new Site(house, new Place(0, 0, 1))));
            Assert.Equal(BuildProblem.None, Build(s, ann, "chest", new Site(house, new Place(0, 0, 0, 1))));
            Assert.Equal(4, ben.Builds!.Count);
            door = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Door).Id;
            chest = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Chest).Id;
            ann.UsePiece(door);
            s.Run(10);
            Assert.True(ben.Builds.Find(door)!.Value.Piece.Open);
            ann.UsePiece(chest);
            s.Run(10);
            Assert.Equal(chest, ann.ChestId);
            ann.MoveInChest(false, 0, true, 3, 2);
            s.Run(10);
            Assert.Equal(2, ann.Chest!.Slots[3].Count);
            Assert.True(ann.Pack.Empty);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "house.db")))
        {
            var s = new Session(Start, store, Data);
            var ann = Join(s, "Ann");
            Assert.Equal(4, ann.Builds!.Count);
            Assert.True(ann.Builds.Find(door)!.Value.Piece.Open);
            ann.UsePiece(chest);
            s.Run(10);
            Assert.Equal(2, ann.Chest!.Slots[3].Count);
            ann.MoveInChest(true, 3, false, 0, 2);
            s.Run(10);
            Assert.Equal(2, ann.Pack.Slots[0].Count);
            Assert.True(ann.Chest!.Empty);
        }
    }

    [Fact]
    public void Nobody_else_may_build_dig_or_open_until_they_are_allowed()
    {
        var s = World();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben", "stone_shovel", "stone_hammer");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Build(s, ann, "wood_doorway", new Site(house, new Place(0, 0, 1)));
        Build(s, ann, "wood_door", new Site(house, new Place(0, 0, 1)));
        uint door = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Door).Id;
        var wall = new Site(house, new Place(0, 0, 0, 1));

        Assert.Equal(BuildProblem.Claimed, Build(s, ben, "wood_wall", wall));
        // Nor something of their own right beside it.
        Assert.Equal(BuildProblem.Claimed, Build(s, ben, "wood_foundation", Foundation(Start + new Vector3(4, 0, 0))));
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        ben.Hold(0);
        var spot = Start + new Vector3(2, 0, 1);
        float before = s.Map.HeightAt(spot.X, spot.Z);
        ben.Dig(spot, false);
        s.Run(20);
        ben.UsePiece(door);
        s.Run(10);
        ben.Hold(1);
        ben.TakeDown(door);
        s.Run(10);
        Assert.Equal([BuildProblem.Claimed, BuildProblem.Private, BuildProblem.Private], refused);
        Assert.Equal(before, s.Map.HeightAt(spot.X, spot.Z));

        // Only someone they have met can be allowed.
        ann.Allow("Ben", true);
        s.Run(10);
        Assert.Empty(ann.People);
        ann.Greet(ben.LocalId);
        s.Run(20);
        ben.Greet(ann.LocalId);
        s.Run(20);
        ann.Allow("Ben", true);
        s.Run(10);
        Assert.Equal([("Ben", true)], ann.People);
        Assert.Equal(BuildProblem.None, Build(s, ben, "wood_wall", wall));
        ben.UsePiece(door);
        s.Run(10);
        Assert.True(ann.Builds.Find(door)!.Value.Piece.Open);

        // What a friend built there stays the owner's.
        ann.Allow("Ben", false);
        s.Run(10);
        refused.Clear();
        ben.Hold(1);
        ben.TakeDown(ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Wall).Id);
        s.Run(10);
        Assert.Equal([BuildProblem.Private], refused);
    }

    [Fact]
    public void A_mistake_comes_back_whole_but_later_only_half_of_it_does()
    {
        var s = World();
        long now = 1000;
        s.Server.Clock = () => now;
        var ann = Join(s, "Ann", "stone_hammer");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        Build(s, ann, "wood_wall", new Site(house, new Place(0, 0, 0)));
        uint wall = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Wall).Id;
        ann.Hold(1);
        ann.TakeDown(wall);
        s.Run(10);
        Assert.Equal([BuildProblem.NeedsHammer], refused);
        ann.Hold(0);
        ann.TakeDown(wall);
        s.Run(10);
        Assert.Equal(1, Has(ann, "wood_wall"));
        Assert.Equal(1, ann.Builds.Count);
        Assert.Equal(1, ann.Pack.Slots[0].Wear);
        ann.DropItem(ann.Brought, 1);
        s.Run(40);

        Build(s, ann, "wood_wall", new Site(house, new Place(0, 0, 0)));
        now += Data.Building.FullRefundMinutes * 60;
        uint ground = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Foundation).Id;
        ann.TakeDown(ground);
        s.Run(40);
        // The wall fell too. Half of six and half of four planks, together.
        Assert.Null(ann.Shoulder);
        Assert.Equal(0, ann.Builds.Count);
        Assert.Empty(ann.Builds.Buildings);
        var planks = s.Objects.Ids.Select(s.Objects.ContentsOf).Where(c => c is [var one] && one.Item == Data.Find("plank")!.Index);
        Assert.Equal(5, planks.Sum(c => c![0].Count));
    }

    [Fact]
    public void A_full_chest_must_be_emptied_first_and_spills_when_its_floor_falls()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone_hammer", "branch");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Build(s, ann, "chest", new Site(house, new Place(0, 0, 0, 2)));
        var pieces = ann.Builds.Buildings[house].Pieces;
        uint chest = pieces.Single(p => p.Shape == PieceShape.Chest).Id, ground = pieces.Single(p => p.Shape == PieceShape.Foundation).Id;
        ann.UsePiece(chest);
        s.Run(10);
        ann.MoveInChest(false, 1, true, 0, 1);
        s.Run(10);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.TakeDown(chest);
        s.Run(10);
        Assert.Equal([BuildProblem.NotEmpty], refused);
        ann.TakeDown(ground);
        s.Run(20);
        Assert.Equal(0u, ann.ChestId);
        Assert.Null(ann.Chest);
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Data.Find("branch")!.Index);
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Data.Find("chest")!.Index);
    }

    [Fact]
    public void Nothing_is_built_on_top_of_someone_or_far_away_or_near_the_start()
    {
        var s = World();
        ClientSession ann = Join(s, "Ann");
        // On themselves: a foundation only lifts them, because their feet are in the top of it.
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", Foundation(Start)));
        s.Run(10);
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Assert.True(s.Server.StateOf(ann.LocalId)!.Value.Position.Y >= Start.Y - 0.2f);
        Assert.Equal(BuildProblem.Blocked, Build(s, ann, "wood_stairs", new Site(house, new Place(0, 0, 0))));
        Assert.Equal(BuildProblem.TooFar, Build(s, ann, "wood_foundation", Foundation(Start + new Vector3(0, 0, -14))));

        var real = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));
        var strict = new Session(Start, null, real);
        var ben = Join(strict, "Ben");
        Assert.Equal(BuildProblem.NearStart, Build(strict, ben, "wood_foundation", Foundation(Ahead)));
    }

    [Fact]
    public void A_hatch_makes_a_cellar_and_a_house_lines_up_with_it()
    {
        var s = World();
        var ann = Join(s, "Ann");
        Carry(s, ann, "hatch");
        ann.PlaceHatch(Start + new Vector3(0, 0, 2));
        s.Run(20);
        Assert.Equal(0, Has(ann, "hatch"));
        var cellar = Assert.Single(ann.Terrain!.Cellars);
        // Over the room, but not over the way down
        var over = new Vector3(cellar.X + 1f, cellar.Height, cellar.Z + 7f);
        var site = ann.Builds!.Snap(Kind("wood_foundation"), over, 0.7f, 0, ann.Terrain)!.Value;
        Assert.Equal(0f, site.Yaw);
        ann.Teleport(over.X, over.Z + 4f);
        s.Run(20);
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", site));
        var (building, piece) = ann.Builds.Find(Assert.Single(Assert.Single(ann.Builds.Buildings.Values).Pieces).Id)!.Value;
        Assert.True(piece.Shallow);
        // It must stay clear of the room below.
        var slab = Assert.Single(building.BoxesOf(piece));
        Assert.True(slab.Center.Y - slab.Size.Y / 2f > cellar.Height - Cellar.CeilingDepth + 0.3f);
        ann.Teleport(cellar.X + 1f, cellar.Z - 2f);
        s.Run(20);
        Assert.Equal(BuildProblem.Uneven, Build(s, ann, "wood_foundation", new Site(building.Id, new Place(0, 0, 0))));
        Carry(s, ann, "hatch");
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.PlaceHatch(new Vector3(cellar.X, cellar.Height, cellar.Z - 1f));
        s.Run(20);
        Assert.Equal([BuildProblem.Uneven], refused);
        Assert.Equal(1, Has(ann, "hatch"));
    }

    [Fact]
    public void A_house_can_be_made_right_where_it_goes_out_of_what_is_in_the_pack()
    {
        var s = World();
        var ann = Join(s, "Ann");
        ann.GiveItem(Data.Find("plank")!.Index, 10);
        ann.GiveItem(Data.Find("stone")!.Index, 20);
        s.Run(10);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        int planks = Has(ann, "plank");
        int Cost(string item, string of) => Data.RecipeFor(Data.Find(item)!)!.Needs.Where(n => n.Kind.Id == of).Sum(n => n.Count);
        ann.Place(Foundation(Ahead), Kind("wood_foundation"));
        s.Run(10);
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Assert.Equal(planks -= Cost("wood_foundation", "plank"), Has(ann, "plank"));
        ann.Place(new Site(house, new Place(0, 0, 0)), Kind("wood_wall"));
        s.Run(10);
        Assert.Equal((2, planks -= Cost("wood_wall", "plank")), (ann.Builds.Count, Has(ann, "plank")));
        ann.Place(new Site(house, new Place(0, 0, 1)), Kind("wood_wall"));
        s.Run(10);
        ann.PlaceHatch(Start + new Vector3(0, 0, 2), Kind("hatch"));
        s.Run(10);
        Assert.Equal([BuildProblem.Materials, BuildProblem.Materials], refused);
        Assert.Empty(s.Map.Cellars);
        ann.GiveItem(Data.Find("plank")!.Index, 10);
        s.Run(5);
        ann.PlaceHatch(Start + new Vector3(0, 0, 2), Kind("hatch"));
        s.Run(20);
        Assert.Single(s.Map.Cellars);
        Assert.Equal((planks + 10 - Cost("hatch", "plank"), 20 - Cost("hatch", "stone")), (Has(ann, "plank"), Has(ann, "stone")));
        Assert.Equal(2, refused.Count);
    }

    [Fact]
    public void Ground_under_a_house_cant_be_dug_even_by_its_owner()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone_shovel");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        float before = s.Map.HeightAt(Ahead.X, Ahead.Z);
        ann.Dig(Ahead, false);
        s.Run(20);
        Assert.Equal(before, s.Map.HeightAt(Ahead.X, Ahead.Z));
        ann.Dig(Start + new Vector3(0, 0, 4), false);
        s.Run(20);
        Assert.NotEqual(new TerrainMap(GatherTests.Land).HeightAt(Start.X, Start.Z + 4), s.Map.HeightAt(Start.X, Start.Z + 4));
    }

    [Fact]
    public void A_bench_can_be_taken_along_and_a_piece_cant_go_through_it()
    {
        var s = World();
        var ann = Join(s, "Ann", "stone_hammer");
        var at = Start + new Vector3(0, 0, -1.5f);
        at.Y = s.Map.HeightAt(at.X, at.Z);
        uint bench = s.Objects.Add(new ObjectPose(at, Quaternion.Identity), resting: true, ObjectForm.Bench);
        Assert.Equal(BuildProblem.Blocked, Build(s, ann, "wood_foundation", Foundation(at)));
        ann.TakeBench(bench);
        s.Run(10);
        Assert.Null(s.Objects.FormOf(bench));
        Assert.Equal(1, Has(ann, "workbench"));
    }
}
