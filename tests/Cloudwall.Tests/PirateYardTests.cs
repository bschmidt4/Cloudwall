using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Every ship that is thought up has to be one that players could build too, and one that its crew can fight on.</summary>
public class PirateYardTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Ships_that_are_thought_up_hold_together_fly_and_can_be_fought_on(int kind)
    {
        var data = LivingTests.Real;
        var size = PirateYard.Sizes[kind];
        var seen = new HashSet<string>();
        const int all = 60;
        double pieces = 0, tons = 0, speed = 0, climb = 0;
        int least = int.MaxValue, most = 0, broad = 0, deep = 0, round = 0;
        double slowest = 0;
        for (int seed = 0; seed < all; seed++)
        {
            string name = $"{size.Name}-{seed}";
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = PirateYard.Build(size, seed, data);
            slowest = Math.Max(slowest, System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            Assert.True(plan != null, $"There is no {name}.");
            var design = ShipDesign.Of(name, plan, data.Hulls);
            Assert.True(design != null && design.Pieces.Count == plan.Count, name);
            var hull = Shipyard.Empty(data.Hulls);
            uint id = 0;
            foreach (var (piece, at) in design.Pieces)
                Assert.True(hull.Add(new Piece(++id, piece, at)), name);
            Assert.All(hull.Pieces, p => Assert.True(p.Strength > 0, $"{name}: {p.Shape} at {p.At}"));
            var shape = ShipShape.Of(hull);
            Assert.InRange((float)shape.LiftGrams / shape.Grams, 1.15f, 1.6f);
            Assert.InRange(hull.Pieces.Count, 30, data.Ships!.Pieces);
            var stations = new Stations(hull);
            Assert.NotNull(stations.Helm);
            Assert.InRange(stations.Guns.Count, size.Guns.From * 2, size.Guns.To * 2);
            Assert.Equal(stations.Guns.Count, hull.Pieces.Count(p => PieceForm.IsGun(p.Shape)));
            Assert.Contains(hull.Pieces, p => p.Shape == PieceShape.Cannon);
            Assert.Contains(hull.Pieces, p => p.Shape == PieceShape.Chest);
            Assert.Contains(hull.Pieces, p => PieceForm.OnMast(p.Shape));
            Assert.Contains(hull.Pieces, p => Prow.Is(p.Shape));
            seen.Add(design.Write());
            broad += hull.At(new Slot(SlotKind.Cell, -1, 0, 1)) != null ? 1 : 0;
            deep += hull.Pieces.Any(p => p.Shape == PieceShape.Floor && p.At is { Level: 1, Z: 0 }) ? 1 : 0;
            round += hull.Pieces.Any(p => Prow.Is(p.Shape) && p.At.Turn == 2) ? 1 : 0;
            (pieces, tons, climb) = (pieces + hull.Pieces.Count, tons + shape.Grams / 1e6, climb + data.Ships.Rise(shape));
            speed += data.Ships.Speed(shape.Engines + shape.Sails * 0.6f, shape);
            (least, most) = (Math.Min(least, hull.Pieces.Count), Math.Max(most, hull.Pieces.Count));
        }
        output.WriteLine($"{size.Name}: {pieces / all:0} pieces ({least} to {most}), {tons / all:0.0} t, {speed / all:0.0} m/s, climbs {climb / all:0.0} m/s, {seen.Count} different ones, {broad} broad, {deep} with rooms below, {round} with a round stern, {slowest:0} ms at most");
        Assert.True(seen.Count > all * 0.95, $"{seen.Count} different ones");
    }

    [Fact]
    public void The_same_name_is_always_the_same_ship()
    {
        var dice = new Random(3);
        for (int i = 0; i < 20; i++)
        {
            string name = PirateFleet.Pick(1 + i % 7, dice);
            Assert.Equal(PirateFleet.PiecesOf(name, LivingTests.Real), PirateFleet.PiecesOf(name, LivingTests.Real));
        }
        Assert.Equal("man-of-war", PirateFleet.KindOf("man-of-war-12"));
        Assert.Equal("brig", PirateFleet.KindOf("brig"));
    }
}
