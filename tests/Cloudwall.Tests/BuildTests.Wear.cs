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

/// <summary>Buildings wear in the weather, and can be repaired.</summary>
public sealed partial class BuildTests
{
    private const long Day = 86400;
    private static readonly WearRules Wear = Data.Wear!;

    /// <summary>A server whose clock only moves when told to.</summary>
    private static (Session S, Action<double> Pass) Timed(Session s)
    {
        long now = 1_800_000_000;
        s.Server.Clock = () => now;
        s.Server.LongestSecond = Day;
        s.Run(60);
        // In steps, because what is worn depends on what stands around it at the time.
        return (s, days =>
        {
            for (double left = days; left > 1e-9; left -= 0.1)
            {
                now += (long)(Math.Min(left, 0.1) * Day);
                s.Run(30);
            }
        });
    }

    /// <summary>One room: a foundation, two walls and a floor on top of them.</summary>
    private static uint[] Room(Session s, Vector3 at, string owner, string material = "wood", bool chest = false)
    {
        var before = s.Server.Builds!.Buildings.Values.SelectMany(b => b.Pieces).Select(p => p.Id).ToHashSet();
        var pieces = new List<(PieceKind, Place)>
        {
            (Kind(material + "_foundation"), new Place(0, 0, 0)), (Kind(material + "_wall"), new Place(0, 0, 0)), (Kind(material + "_wall"), new Place(0, 0, 1)), (Kind(material + "_floor"), new Place(0, 1, 0)),
        };
        if (chest)
            pieces.Add((Kind("chest"), new Place(0, 1, 0)));
        s.Server.AddBuilding(at with { Y = s.Map.HeightAt(at.X, at.Z) + 0.15f }, 0f, pieces, owner);
        return [.. s.Server.Builds.Buildings.Values.SelectMany(b => b.Pieces).Select(p => p.Id).Where(id => !before.Contains(id)).Order()];
    }

    private static bool Stands(Session s, uint piece) => s.Server.Builds!.Find(piece) != null;

    [Fact]
    public void A_roof_covers_what_is_below_it_and_the_walls_around_it()
    {
        var ground = Put("wood_foundation", 0, 0, 0);
        var wall = Put("wood_wall", 0, 0, 0);
        var far = Put("wood_wall", 0, 0, 1);
        var side = Put("wood_wall", 1, 0, 0, 1);
        var post = Put("wood_pillar", 1, 0, 1);
        Assert.All([ground, wall, far, side, post], p => Assert.False(_house.Roofed(p)));
        var floor = Put("wood_floor", 0, 1, 0);
        Assert.All([ground, wall, far, side, post], p => Assert.True(_house.Roofed(p)));
        Assert.False(_house.Roofed(floor));
        var upper = Put("wood_wall", 0, 1, 0);
        var roof = Put("wood_roof", 0, 1, 0, 0);
        Assert.All([floor, upper], p => Assert.True(_house.Roofed(p)));
        Assert.False(_house.Roofed(roof));
        // Beside the house there is no roof.
        Assert.False(_house.Roofed(Put("wood_foundation", 1, 0, 0)));
    }

    [Fact]
    public void An_abandoned_house_loses_its_roof_first_and_then_the_rest()
    {
        var (s, pass) = Timed(World());
        uint[] wood = Room(s, Ahead, "nobody"), stone = Room(s, Ahead + new Vector3(20, 0, 0), "nobody", "stone");
        pass(Wear.WoodDays - 0.3);
        Assert.All(wood, id => Assert.True(Stands(s, id)));
        pass(0.6);
        Assert.False(Stands(s, wood[3]));
        Assert.InRange(s.Server.WornOf(wood[1]), 0.24, 0.30);
        // Now that they are out in the open, the walls go too, and the bare foundation soon after.
        pass(Wear.WoodDays * 0.75 + 0.3);
        Assert.All(wood[1..], id => Assert.False(Stands(s, id)));
        pass(Wear.BareDays);
        Assert.False(Stands(s, wood[0]));
        Assert.All(stone, id => Assert.True(Stands(s, id)));
        pass(Wear.StoneDays - Wear.WoodDays * 1.75 - Wear.BareDays);
        Assert.False(Stands(s, stone[3]));
        Assert.True(Stands(s, stone[1]));
    }

    [Fact]
    public void A_foundation_with_nothing_on_it_only_lasts_a_day_and_mountains_are_harsher()
    {
        var (s, pass) = Timed(World());
        s.Server.AddBuilding(Ahead with { Y = Ahead.Y + 0.1f }, 0f, [(Kind("stone_foundation"), new Place(0, 0, 0)), (Kind("wood_foundation"), new Place(1, 0, 0))], "nobody");
        uint house = Room(s, Ahead + new Vector3(20, 0, 0), "nobody")[3], high = Room(s, LivingTests.In("Mountains"), "nobody")[3];
        pass(Wear.BareDays - 0.2);
        Assert.Equal(10, s.Server.Builds!.Count);
        pass(0.4);
        Assert.Equal(8, s.Server.Builds.Count);
        Assert.Equal(Wear.Harsh[Biome.Mountains], s.Server.WornOf(high) / s.Server.WornOf(house), 2);
    }

    [Fact]
    public void Each_group_of_foundations_needs_something_on_it_to_last()
    {
        var (s, pass) = Timed(World());
        var slab = Kind("stone_foundation");
        // One pillar on the first three. The others only share its grid, one of them corner to corner.
        s.Server.AddBuilding(Ahead with { Y = Ahead.Y + 0.1f }, 0f, [(slab, new Place(0, 0, 0)), (slab, new Place(1, 0, 0)), (slab, new Place(2, 0, 0)), (Kind("stone_pillar"), new Place(0, 0, 0)),
            (slab, new Place(3, 0, 1)), (slab, new Place(6, 0, 0)), (slab, new Place(7, 0, 0))], "nobody");
        var house = Assert.Single(s.Server.Builds!.Buildings.Values);
        Assert.Equal([3, 6, 7], house.BareFoundations().Select(p => p.At.X).Order());
        pass(Wear.BareDays + 0.2);
        Assert.Equal([0, 0, 1, 2], house.Pieces.Select(p => p.At.X).Order());
    }

    [Fact]
    public void Only_its_people_can_repair_a_house_with_a_hammer_and_materials()
    {
        var (s, pass) = Timed(World());
        ClientSession ann = Join(s, "Ann", "stone_hammer"), ben = Join(s, "Ben", "stone_hammer");
        ushort plank = Data.Find("plank")!.Index;
        ben.GiveItem(plank, 10);
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", Foundation(Ahead)));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_wall", new Site(house, new Place(0, 0, 1))));
        uint wall = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Wall).Id;
        List<BuildProblem> no = Refusals(ann), his = Refusals(ben);
        void Try(ClientSession c)
        {
            c.Mend(wall);
            s.Run(15);
        }
        // Nothing to do yet, and it costs nothing.
        Try(ann);
        Assert.Empty(no);
        pass(Wear.WoodDays * 0.8);
        ann.Inspect(wall);
        ben.Inspect(wall);
        s.Run(10);
        Assert.InRange(ann.Condition!.Value.Worn, 0.78f, 0.82f);
        // 4 planks when new, half of that for all of it, and 80% of that is 1.6
        Assert.Equal([(Data.Items[plank], 2)], ann.Condition.Value.Cost);
        Assert.InRange(ben.Condition!.Value.Worn, 0.78f, 0.82f);
        Assert.Empty(ben.Condition.Value.Cost);
        Try(ben);
        Try(ann);
        Assert.Equal([BuildProblem.Private], his);
        Assert.Equal([BuildProblem.Materials], no);
        ann.GiveItem(plank, 5);
        s.Run(10);
        ann.Hold(3);
        s.Run(5);
        Try(ann);
        Assert.Equal(BuildProblem.NeedsHammer, no[^1]);
        ann.Hold(0);
        s.Run(5);
        Try(ann);
        Assert.Equal(2, no.Count);
        Assert.Equal(0.0, s.Server.WornOf(wall));
        Assert.Equal(3, ann.Pack.CountOf(plank));
        Assert.Equal(0f, ann.Condition!.Value.Worn);
        Assert.Equal(1, ann.Pack.Slots[0].Wear);
        // It lasts as long again, if what it stands on does.
        ann.Mend(ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Foundation).Id);
        s.Run(15);
        Assert.Equal(0, ann.Pack.CountOf(plank));
        pass(Wear.WoodDays * 0.8);
        Assert.True(Stands(s, wall));
    }

    [Fact]
    public void Large_bases_pay_more_but_never_more_than_for_a_new_piece()
    {
        var recipe = Data.RecipeFor(Data.Find("stone_wall")!);
        int Cost(double worn, int owned) => Assert.Single(Wear.Cost(recipe, worn, owned)).Count;
        Assert.Equal(5, Cost(1.0, 1));
        Assert.Equal(5, Cost(1.0, Wear.SmallBase));
        Assert.Equal(10, Cost(1.0, Wear.SmallBase * 4));
        Assert.Equal(10, Cost(1.0, Wear.SmallBase * 100));
        Assert.Equal(1, Cost(0.05, 1));
        // Taking it down and making it again would cost 10, of which 3 come back.
        Assert.Equal(7, Cost(0.5, Wear.SmallBase * 100));
    }

    [Fact]
    public void Wear_survives_a_restart_and_stands_still_while_the_server_is_off()
    {
        uint wall;
        double before;
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "worn.db")))
        {
            var (s, pass) = Timed(new Session(Start, store, Data));
            wall = Room(s, Ahead, "nobody")[3];
            pass(Wear.WoodDays / 2.0);
            before = s.Server.WornOf(wall);
            Assert.InRange(before, 0.45, 0.55);
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(Path.Combine(_folder, "worn.db"));
        var later = new Session(Start, again, Data);
        later.Server.Clock = () => 1_900_000_000;
        later.Run(60);
        Assert.InRange(later.Server.WornOf(wall), before - 1e-5, before + 1e-5);
    }

    [Fact]
    public void Short_evenings_add_up_and_a_sleeping_computer_wears_nothing()
    {
        uint floor = 0;
        for (int evening = 0; evening < 5; evening++)
        {
            using var store = new SqliteWorldStore(Path.Combine(_folder, "evenings.db"));
            var (s, pass) = Timed(new Session(Start, store, Data));
            if (evening == 0)
                floor = Room(s, Ahead, "nobody", "stone")[3];
            pass(0.1);
            s.Server.LongestSecond = 60;
            pass(10);
            s.Server.SaveNow();
            Assert.InRange(s.Server.WornOf(floor) * Wear.StoneDays, 0.1 * (evening + 1) - 0.01, 0.18 * (evening + 1));
        }
    }

    [Fact]
    public void Even_a_little_wear_is_saved_in_the_end()
    {
        uint floor;
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "little.db")))
        {
            var (s, pass) = Timed(new Session(Start, store, Data));
            floor = Room(s, Ahead, "nobody", "stone")[3];
            pass(0.1);
            // Saves by itself, and is then killed.
            s.Run(5 * SimConfig.TickRate);
            store.Flush();
        }
        using var again = new SqliteWorldStore(Path.Combine(_folder, "little.db"));
        Assert.True(new Session(Start, again, Data).Server.WornOf(floor) > 0.004);
    }

    [Fact]
    public void A_chest_that_crumbles_leaves_what_was_in_it()
    {
        var (s, pass) = Timed(World());
        var ann = Join(s, "Ann", "stone", "stone");
        Assert.Equal(BuildProblem.None, Build(s, ann, "wood_foundation", Foundation(Ahead)));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Assert.Equal(BuildProblem.None, Build(s, ann, "chest", new Site(house, new Place(0, 0, 0, 1))));
        uint chest = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Chest).Id;
        ann.UsePiece(chest);
        s.Run(10);
        ann.MoveInChest(false, 0, true, 3, 2);
        s.Run(10);
        pass(Wear.WoodDays + 0.2);
        Assert.False(Stands(s, chest));
        Assert.Equal(0u, ann.ChestId);
        Assert.Empty(ann.Builds.Buildings);
        ushort stone = Data.Find("stone")!.Index;
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Any(i => i.Item == stone && i.Count == 2) == true);
    }

    [Fact]
    public void Taking_down_something_worn_gives_less_back()
    {
        var recipe = Data.RecipeFor(Data.Find("stone_wall")!)!;
        ushort stone = recipe.Needs.Single().Kind.Index;
        int Back(double worn)
        {
            var (s, pass) = Timed(World());
            var ann = Join(s, "Ann", "stone_hammer");
            Assert.Equal(BuildProblem.None, Build(s, ann, "stone_foundation", new BuildingMap(Data.Building).Snap(Kind("stone_foundation"), Ahead, 0f, 0, new TerrainMap(GatherTests.Land))!.Value));
            uint house = Assert.Single(ann.Builds!.Buildings.Keys);
            Assert.Equal(BuildProblem.None, Build(s, ann, "stone_wall", new Site(house, new Place(0, 0, 1))));
            pass(Wear.StoneDays * worn + 0.01);
            ann.TakeDown(ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Wall).Id);
            s.Run(20);
            return s.Objects.Ids.SelectMany(id => s.Objects.ContentsOf(id) ?? []).Where(i => i.Item == stone).Sum(i => i.Count);
        }
        Assert.Equal(5, Back(0.0));
        Assert.Equal(1, Back(0.8));
    }
}
