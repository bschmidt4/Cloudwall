using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>What ships can be built of, and what that makes of them.</summary>
public sealed class ShipBuildTests
{
    private static string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    private static readonly GameData Data = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));
    private static ShipRules Rules => Data.Ships!;

    private static PieceKind Kind(string item) => Data.PieceOf(Data.Find(item))!;

    private uint _id;
    private Building _ship = new(1, ShipFrame.Corner, 0f, Data.Hulls);

    private BuildProblem Try(string item, int x, int level, int z, int turn = 0) => _ship.Fits(Kind(item), new Place(x, level, z, turn));

    private Piece Put(string item, int x, int level, int z, int turn = 0)
    {
        var place = new Place(x, level, z, turn);
        Assert.Equal(BuildProblem.None, _ship.Fits(Kind(item), place));
        var piece = new Piece(++_id, Kind(item), place);
        Assert.True(_ship.Add(piece));
        return piece;
    }

    [Fact]
    public void A_ship_begins_with_a_keel_and_everything_hangs_together_from_it()
    {
        foreach (string item in new[] { "wood_floor", "helm", "balloon", "sail", "engine", "chest", "wood_wall" })
            Assert.NotEqual(BuildProblem.None, Try(item, 0, 0, 0));
        Assert.Equal(BuildProblem.Unsupported, Try("keel", 1, 0, 0));
        Assert.Equal(BuildProblem.Uneven, Try("keel", 0, 1, 0));
        Put("keel", 0, 0, 0);
        // As strong at the far end as at the first one, but not around a corner.
        Assert.Equal(BuildProblem.Unsupported, Try("keel", 1, 0, 1));
        for (int z = 1; z < 5; z++)
            Assert.Equal(100, Put("keel", 0, 0, z).Strength);
        Assert.Equal(75, Put("wood_floor", 1, 0, 4).Strength);
        Assert.Equal(BuildProblem.Unsupported, Try("keel", 2, 0, 4));
        Assert.Equal(75, Put("chest", 1, 0, 4, 3).Strength);
        Assert.Equal(90, Put("wood_wall", 0, 0, 5).Strength);
    }

    [Fact]
    public void A_design_survives_being_written_down_and_nonsense_does_not()
    {
        // In any order, and all of it comes back in one that can be built.
        var design = ShipDesign.Of("Small", [(Kind("balloon"), new(1, 1, 0)), (Kind("wood_pillar"), new(2, 0, 0)), (Kind("helm"), new(0, 0, -1)), (Kind("wood_floor"), new(1, 0, 0)), (Kind("keel"), new(0, 0, -1)), (Kind("keel"), default)], Data.Hulls)!;
        Assert.Equal((6, "keel", default(Place)), (design.Pieces.Count, design.Pieces[0].Kind.Item.Id, design.Pieces[0].At));
        var again = ShipDesign.Read("Small", design.Write(), Data)!;
        Assert.Equal(design.Pieces, again.Pieces);
        Assert.Equal((300_000L, true), (again.Shape(Data.Hulls).LiftGrams, again.Shape(Data.Hulls).Helm));
        Assert.Contains((Data.Find("plank")!, 34), ShipDesign.Needs(design.Pieces.Select(p => p.Kind), Data));
        foreach (string bad in new[] { "", "keel", "keel 0 0 0 x", "keel 0 0 0 0; nothing 1 0 0 0", "keel 0 0 0 0; keel 5 0 0 0", "wood_floor 0 0 0 0", "keel 0 0 0 0; keel 0 0 0 0", "keel 0 0 0 9", "keel 999 0 0 0", "keel 0 0 0 0; wood_foundation 1 0 0 0" })
            Assert.Null(ShipDesign.Read("Bad", bad, Data));
    }

    [Fact]
    public void Houses_and_ships_have_pieces_of_their_own()
    {
        Put("keel", 0, 0, 0);
        foreach (string item in new[] { "wood_foundation", "stone_floor", "stone_wall", "bed" })
            Assert.Equal(BuildProblem.NotOnShips, Try(item, 0, 0, 1));
        var house = new Building(2, Vector3.Zero, 0f, Data.Building);
        house.Add(new Piece(1, Kind("wood_foundation"), default));
        foreach (string item in new[] { "keel", "helm", "balloon", "sail", "engine" })
            Assert.Equal(BuildProblem.OnlyOnShips, house.Fits(Kind(item), default));
        Assert.Equal(BuildProblem.None, house.Fits(Kind("wood_wall"), default));
    }

    [Fact]
    public void What_is_no_longer_joined_to_the_first_keel_falls()
    {
        for (int z = 0; z < 4; z++)
            Put("keel", 0, 0, z);
        var sail = Put("sail", 0, 0, 3);
        var floor = Put("wood_floor", 1, 0, 3);
        var helm = Put("helm", 1, 0, 3);
        var engine = Put("engine", 1, 0, 3);
        var pillar = Put("wood_pillar", 2, 0, 4);
        var balloon = Put("balloon", 1, 1, 3);
        // Two ways around, and either is enough.
        Put("keel", -1, 0, 0);
        Put("keel", -1, 0, 1);
        var bridge = Put("keel", -1, 0, 2);
        Assert.Empty(_ship.Remove(_ship.At(new Slot(SlotKind.Cell, 0, 0, 1))!));
        Assert.All(_ship.Pieces.Where(p => p.Shape == PieceShape.Keel), p => Assert.Equal(100, p.Strength));
        var fallen = _ship.Remove(bridge);
        Assert.Equal(new HashSet<Piece>([sail, floor, helm, engine, pillar, balloon, .. fallen.Where(p => p.Shape == PieceShape.Keel)]), [.. fallen]);
        Assert.Equal(2, fallen.Count(p => p.Shape == PieceShape.Keel));
        Assert.Equal(3, _ship.Pieces.Count);
    }

    [Fact]
    public void Balloons_need_something_below_them_and_carry_nothing_themselves()
    {
        Put("keel", 0, 0, 0);
        Assert.Equal(BuildProblem.Unsupported, Try("balloon", 0, 1, 0));
        Put("wood_pillar", 0, 0, 0);
        var first = Put("balloon", 0, 1, 0);
        Assert.Equal(80, first.Strength);
        // It has a corner in common with the pillar.
        Put("balloon", -1, 1, -1);
        Assert.Equal(BuildProblem.Unsupported, Try("balloon", 1, 1, 0));
        Assert.Equal(BuildProblem.Unsupported, Try("wood_wall", 0, 1, 1));
        Assert.Equal(BuildProblem.Unsupported, Try("balloon", 0, 2, 0));
    }

    [Fact]
    public void Things_on_deck_leave_each_other_room()
    {
        Put("keel", 0, 0, 0);
        Assert.Equal(BuildProblem.Uneven, Try("helm", 0, 0, 0, 1));
        Put("helm", 0, 0, 0);
        Put("keel", 0, 0, 1);
        Assert.Equal(BuildProblem.OneHelm, Try("helm", 0, 0, 1));
        // A mast fits between a helm and a chest, and so does the rope of a balloon.
        Assert.Equal(BuildProblem.None, Try("balloon", 0, 0, 0));
        Assert.Equal(BuildProblem.NeedsFloor, Try("sail", 1, 0, 0));
        Put("sail", 0, 0, 0);
        Assert.Equal(BuildProblem.Taken, Try("engine", 0, 0, 0));
        Put("chest", 0, 0, 0, 2);
        Put("balloon", 0, 0, 1);
        Assert.Equal(BuildProblem.None, Try("chest", 0, 0, 1, 1));
        // Nobody could get up these stairs any more.
        Put("keel", 0, 0, 2);
        Put("wood_stairs", 0, 0, 2);
        Assert.Equal(BuildProblem.Taken, Try("balloon", 0, 1, 2));
        Assert.Equal(BuildProblem.Taken, Try("engine", 0, 0, 2));
    }

    [Fact]
    public void Ships_only_get_so_large()
    {
        Put("keel", 0, 0, 0);
        for (int z = 1; z < 9; z++)
            Put("keel", 0, 0, z);
        Assert.Equal(BuildProblem.ShipTooLarge, Try("keel", 0, 0, 9));
        Assert.Equal(BuildProblem.ShipTooLarge, Try("keel", 0, 0, -1));
        // The walls and pillars around it still have their place.
        Put("wood_wall", 0, 0, 9);
        Put("wood_wall", 0, 0, 0);
        Put("keel", 1, 0, 0);
        Put("keel", 2, 0, 0);
        Put("keel", -1, 0, 0);
        Put("keel", -2, 0, 0);
        Assert.Equal(BuildProblem.ShipTooLarge, Try("keel", 3, 0, 0));
        Assert.Equal(BuildProblem.ShipTooLarge, Try("keel", -3, 0, 0));
        Put("wood_wall", 3, 0, 0, 1);
        for (int level = 0; level < 5; level++)
            Put("wood_pillar", 0, level, 4);
        Assert.Equal(BuildProblem.ShipTooLarge, Try("balloon", 0, 5, 4));
        Assert.Equal(BuildProblem.ShipTooLarge, Try("wood_stairs", 0, -1, 0));
        // Taking down what sticks out makes room at the other end.
        _ship.Remove(_ship.At(new Slot(SlotKind.Edge, 0, 0, 9))!);
        _ship.Remove(_ship.At(new Slot(SlotKind.Cell, 0, 0, 8))!);
        Assert.Equal(BuildProblem.None, Try("keel", 0, 0, -1));
        for (int level = 0; level < 3; level++)
        for (int z = 0; z < 8; z++)
            foreach (var (item, x) in new[] { ("wood_floor", 1), ("wood_floor", -1), ("wood_wall", 0), ("wood_wall", 1), ("wood_wall", -1), ("wood_pillar", 0), ("wood_pillar", 1) })
                if (_ship.Pieces.Count < Rules.Pieces && Try(item, x, level, z) == BuildProblem.None)
                    Put(item, x, level, z);
        Assert.Equal(Rules.Pieces, _ship.Pieces.Count);
        Assert.Equal(BuildProblem.Full, Try("chest", 0, 0, 0));
    }

    [Fact]
    public void A_small_ship_flies_and_heavy_ones_need_more_balloons()
    {
        Put("keel", 0, 0, 0);
        Put("keel", 0, 0, 1);
        foreach (int z in new[] { 0, 1 })
            foreach (int x in new[] { -1, 1 })
                Put("wood_floor", x, 0, z);
        Put("helm", 0, 0, 0);
        Put("sail", 0, 0, 1);
        for (int i = 0; i < 4; i++)
            Put("wood_pillar", i % 2 * 3 - 1, 0, i / 2 * 2);
        var bare = ShipShape.Of(_ship);
        Assert.Equal(-2f, Rules.Rise(bare));
        // The pillars are in the corners, and each holds the balloon above its cell.
        Put("balloon", -1, 1, 0);
        Put("balloon", 1, 1, 0);
        var shape = ShipShape.Of(_ship);
        Assert.Equal((14, 470_000L, 600_000L, 1f, 0f, true, 9f), (_ship.Pieces.Count, shape.Grams, shape.LiftGrams, shape.Sails, shape.Engines, shape.Helm, shape.Length));
        Assert.Equal(Rules.Climb, Rules.Rise(shape));
        Assert.Equal(0f, Rules.Rise(shape, 130_000));
        Assert.InRange(Rules.Rise(shape, 70_000), 1.2f, 1.6f);
        Assert.InRange(Rules.Rise(shape, 200_000), -0.5f, -0.3f);
        Assert.InRange(Rules.Speed(0.4f, shape), 6f, 7f);
        Assert.InRange(Rules.Speed(1f, shape), 9f, 10f);
        Assert.Equal(0f, Rules.Speed(0f, shape));
        Assert.Equal(Rules.Turn, Rules.Spin(shape));
    }

    /// <summary>Everyone has to agree on what falls, in whatever order they heard of it.</summary>
    [Fact]
    public void Strength_depends_only_on_what_there_is()
    {
        var kinds = Data.Pieces.Where(p => p.OnShips).ToList();
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            var a = new Building(1, ShipFrame.Corner, 0f, Data.Hulls);
            uint id = 0;
            a.Add(new Piece(++id, Kind("keel"), default));
            for (int step = 0; step < 1500; step++)
            {
                if (a.Pieces.Count > 1 && random.Next(40) == 0)
                {
                    a.Remove(a.Pieces.Where(p => p.At != default || p.Shape != PieceShape.Keel).ElementAt(random.Next(a.Pieces.Count - 1)));
                    continue;
                }
                var kind = random.Next(4) == 0 ? Kind("keel") : kinds[random.Next(kinds.Count)];
                var place = new Place(random.Next(-2, 3), random.Next(random.Next(1, 5)), random.Next(-3, 4), PieceForm.Turns(kind.Shape) ? random.Next(4) : 0);
                if (a.Fits(kind, place) == BuildProblem.None)
                    a.Add(new Piece(++id, kind, place));
            }
            Assert.True(a.Pieces.Count > 25, $"only {a.Pieces.Count} pieces");
            var b = new Building(1, ShipFrame.Corner, 0f, Data.Hulls);
            foreach (var piece in a.Pieces.OrderBy(_ => random.Next()))
                Assert.True(b.Add(new Piece(piece.Id, piece.Kind, piece.At)));
            var there = b.Pieces.ToDictionary(p => p.Id);
            Assert.All(a.Pieces, p => Assert.True(p.Strength > 0 && p.Strength == there[p.Id].Strength, $"{p.Shape} at {p.At}: {p.Strength} and {there[p.Id].Strength}"));
            var gone = a.Pieces.OrderByDescending(p => p.Shape == PieceShape.Keel).First(p => p.Shape != PieceShape.Keel || p.At != default);
            Assert.Equal(a.Remove(gone).Select(p => p.Id), b.Remove(there[gone.Id]).Select(p => p.Id));
        }
    }

    [Theory]
    [InlineData("\"item\": \"keel\", \"shape\": \"keel\", \"material\": \"wood\", \"on\": \"ships\"", "\"item\": \"keel\", \"shape\": \"keel\", \"material\": \"wood\"")]
    [InlineData("\"item\": \"bed\", \"shape\": \"bed\", \"material\": \"wood\"", "\"item\": \"bed\", \"shape\": \"bed\", \"material\": \"wood\", \"on\": \"air\"")]
    [InlineData("\"item\": \"wood_floor\", \"shape\": \"floor\", \"material\": \"wood\", \"on\": \"both\"", "\"item\": \"wood_floor\", \"shape\": \"floor\", \"material\": \"stone\", \"on\": \"both\"")]
    [InlineData(", \"lift\": 300", "")]
    [InlineData("\"push\": 2", "\"lift\": 2")]
    public void Wrong_ship_pieces_are_reported(string right, string wrong)
    {
        string pieces = At("pieces.json");
        Assert.Contains(right, pieces);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), pieces.Replace(right, wrong)));
    }
}
