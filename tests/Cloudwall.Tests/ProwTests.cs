using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>The rounded ends of ships, and the ships of pirates that have them.</summary>
public sealed class ProwTests
{
    private static string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    private static readonly GameData Data = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));
    private readonly Building _ship = Shipyard.Empty(Data.Hulls);
    private uint _id;

    private static PieceKind Kind(string item) => Data.PieceOf(Data.Find(item))!;
    private BuildProblem Try(string item, int x, int level, int z, int turn = 0) => _ship.Fits(Kind(item), new Place(x, level, z, turn));

    private Piece Put(string item, int x, int level, int z, int turn = 0)
    {
        Assert.Equal(BuildProblem.None, Try(item, x, level, z, turn));
        var piece = new Piece(++_id, Kind(item), new Place(x, level, z, turn));
        Assert.True(_ship.Add(piece));
        return piece;
    }

    [Fact]
    public void A_wide_prow_fills_all_of_its_cells_and_carries_nothing()
    {
        Put("keel", 0, 0, 0);
        Put("wood_floor", -1, 0, 0);
        Put("wood_floor", 1, 0, 0);
        Assert.Equal(BuildProblem.Unsupported, Try("hull_3", -1, 0, -2));
        // The other way round, its back would be in the air.
        Assert.Equal(BuildProblem.Unsupported, Try("hull_3", 1, 0, -1, 2));
        var prow = Put("hull_3", -1, 0, -1);
        for (int x = -1; x <= 1; x++)
        {
            Assert.Same(prow, _ship.At(new Slot(SlotKind.Cell, x, 0, -1)));
            Assert.Equal(BuildProblem.Taken, Try("wood_floor", x, 0, -1));
            Assert.Equal(BuildProblem.NeedsFloor, Try("chest", x, 0, -1));
            Assert.Equal(BuildProblem.NeedsFloor, Try("sail", x, 0, -1));
        }
        Assert.Equal(BuildProblem.Unsupported, Try("hull_1", 0, 0, -2));
        Assert.Equal((-1, 2, -1, 1), _ship.Span());
        Assert.Equal(4, _ship.Pieces.Count);
        Assert.Single(_ship.Around(_ship.MiddleOf(prow), 5f), prow);
        Assert.Contains(prow, _ship.Around(new Vector3(3f, 0f, -3f), 0.1f));
        // The deck and the side are solid, right to the middle of the front, and it is all within its cells.
        var boxes = _ship.BoxesOf(prow);
        Assert.Contains(boxes, b => b.DistanceTo(new Vector3(3f, -0.1f, -2f)) == 0f);
        Assert.Contains(boxes, b => b.DistanceTo(new Vector3(0f, 2.8f, -4.4f)) < 0.1f);
        Assert.Equal(3, HullColumns.Of(_ship).Count(c => c.Center.Z < -1.5f));

        // It falls without the deck behind it, and leaves nothing.
        Assert.Contains(prow, _ship.Remove(_ship.At(new Slot(SlotKind.Cell, 0, 0, 0))!));
        Assert.All(Enumerable.Range(-1, 3), x => Assert.Null(_ship.At(new Slot(SlotKind.Cell, x, 0, -1))));
    }

    [Theory]
    [InlineData("hull_1", 1), InlineData("hull_2", 2), InlineData("hull_3", 3), InlineData("half_hull_1", 1), InlineData("half_hull_2", 2), InlineData("half_hull_3", 3)]
    public void It_can_be_turned_to_every_side(string item, int wide)
    {
        Put("keel", 0, 0, 0);
        foreach (int z in new[] { -1, 1 })
            Put("keel", 0, 0, z);
        foreach (int z in new[] { 0, -1, 1 })
            foreach (int x in new[] { -1, 1 })
                Put("wood_floor", x, 0, z);
        // The first cell of each is such that all of them are beside the deck.
        foreach (var (x, z, turn) in new[] { (-1, -2, 0), (-2, 1, 1), (1, 2, 2), (2, -1, 3) })
        {
            var prow = Put(item, x, 0, z, turn);
            Assert.Equal(wide, Prow.CellsOf(prow.Shape, prow.At).Count(c => Math.Max(Math.Abs(c.X), Math.Abs(c.Z)) == 2 && Math.Min(Math.Abs(c.X), Math.Abs(c.Z)) <= 1));
            Vector3 ahead = Vector3.Transform(-Vector3.UnitZ, _ship.PoseOf(prow).Turn), middle = _ship.MiddleOf(prow);
            Assert.True(Vector3.Dot(ahead, middle) > 5.9f);
            Assert.All(_ship.BoxesOf(prow), b => Assert.True(Vector3.Dot(ahead, b.Center) > 4.4f));
        }
    }

    [Fact]
    public void Those_above_each_other_make_one_side_as_high_as_the_walls()
    {
        Put("keel", 0, 0, 0);
        Put("wood_wall", 0, 0, 0, 1);
        Put("wood_floor", 0, 1, 0);
        var (low, high) = (Put("hull_1", 0, 0, -1), Put("half_hull_1", 0, 1, -1));
        float Bottom(Piece p) => _ship.BoxesOf(p).Min(b => b.Center.Y - b.Size.Y / 2f);
        Assert.Equal(-PieceForm.KeelDepth, Bottom(low), 2);
        Assert.Equal(PieceForm.Grid - PieceForm.Thick, Bottom(high), 2);
        float Top(Piece p) => _ship.BoxesOf(p).Max(b => b.Center.Y + b.Size.Y / 2f);
        Assert.Equal(PieceForm.Grid, Top(low), 2);
        Assert.Equal(PieceForm.Grid * 1.5f, Top(high), 2);
        // And there is a room in the lower one.
        Assert.DoesNotContain(_ship.BoxesOf(low), b => b.DistanceTo(new Vector3(0f, 1.2f, -2.4f)) < 0.35f);
    }

    [Fact]
    public void A_sail_hangs_on_a_mast_and_falls_with_it()
    {
        Put("keel", 0, 0, 0);
        Assert.Equal(BuildProblem.NeedsMast, Try("mast_sail", 0, 0, 0));
        var mast = Put("wood_pillar", 0, 0, 0);
        Assert.Equal(BuildProblem.NeedsMast, Try("mast_sail", 0, 1, 0));
        var sail = Put("mast_sail", 0, 0, 0);
        Assert.Equal(BuildProblem.Taken, Try("mast_sail", 0, 0, 0, 1));
        // On two masts beside each other they make one wide sail.
        Put("wood_pillar", 1, 0, 0);
        Put("mast_sail", 1, 0, 0);
        Assert.Equal(2f * sail.Kind.Push, ShipShape.Of(_ship).Sails);
        Assert.Contains(sail, _ship.Remove(mast));
        Assert.Equal(sail.Kind.Push, ShipShape.Of(_ship).Sails);
    }

    [Theory]
    [InlineData("wood_half_wall", 1.5f)]
    [InlineData("wood_quarter_wall", 0.75f)]
    public void Low_walls_stand_on_a_deck_and_hold_up_nothing(string item, float height)
    {
        Put("keel", 0, 0, 0);
        var wall = Put(item, 0, 0, 0, 1);
        Assert.Equal(height, _ship.BoxesOf(wall).Max(b => b.Center.Y + b.Size.Y / 2f), 3);
        Assert.Equal(BuildProblem.Unsupported, Try("wood_floor", 0, 1, 0));
        Assert.Equal(BuildProblem.Unsupported, Try("wood_wall", 0, 1, 0, 1));
        Assert.Equal(BuildProblem.Taken, Try("wood_wall", 0, 0, 0, 1));
    }

    [Fact]
    public void Every_design_of_the_pirates_can_be_built_and_flies()
    {
        foreach (string name in PirateFleet.Names)
        {
            var pieces = PirateFleet.PiecesOf(name, Data);
            var design = ShipDesign.Of(name, pieces, Data.Hulls);
            Assert.True(design != null && design.Pieces.Count == pieces.Count, name);
            var shape = design.Shape(Data.Hulls);
            Assert.True(shape.LiftGrams > shape.Grams * 1.05 && shape.Helm, $"{name}: {shape}");
            Assert.Equal(design.Pieces, ShipDesign.Read(name, design.Write(), Data)!.Pieces);
        }
    }
}
