using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Crews below deck, and what they do when things go wrong for them.</summary>
public sealed partial class FleetTests
{
    /// <summary>The free place on the lowest deck, with another deck above it, that is furthest from all stairs.</summary>
    private static Vector2 Cabin(Ship ship)
    {
        var stairs = ship.Home.Pieces.Where(p => p.Shape == PieceShape.Stairs).Select(p => new Vector2(p.At.X, p.At.Z) * PieceForm.Grid).ToList();
        return ship.Home.Pieces.Where(p => p.At.Level == 0 && p.Shape is PieceShape.Keel or PieceShape.Floor).Select(p => new Vector2(p.At.X, p.At.Z) * PieceForm.Grid)
            .Where(at => Decks.OnLevel(ship.Home, at.X, at.Y, 0) == 0f && Decks.TopAt(ship.Home, at.X, at.Y) >= 3f && !Decks.Covers(ship.Home, at, 0f, 0.4f))
            .MaxBy(at => stairs.Min(s => Vector2.Distance(s, at)));
    }

    [Theory]
    [InlineData("sloop")]
    [InlineData("brig")]
    [InlineData("frigate")]
    [InlineData("galleon")]
    public void Nobody_is_safe_from_them_below_deck(string name)
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, name)!;
        s.Run(60);
        var crew = CrewOf(s, ship);
        var herd = s.Server.HerdOn(ship.Id)!;
        var at = Cabin(ship);
        var ann = Sailor(s, ship, "Ann", new(at.X, 0.05f, at.Y));
        Assert.InRange(ann.Predicted.Position.Y, -0.1f, 0.3f);
        int beside = 0;
        bool hurt = false;
        for (int i = 0; i < 25 * 30; i++)
        {
            hurt |= ann.Vitals!.Value.Health < 100f;
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
            var there = crew.Select(c => herd.PositionOf(c, s.Server.CurrentTick)).ToList();
            Assert.DoesNotContain(there, p => float.IsNaN(p.Y));
            beside = Math.Max(beside, there.Count(p => Vector3.Distance(p, ann.Predicted.Position) < 4.5f && MathF.Abs(p.Y - ann.Predicted.Position.Y) < 1f));
        }
        var where = string.Join("; ", crew.Select(c => $"{c.Rules.Kind} {c.Mood} at {herd.PositionOf(c, s.Server.CurrentTick)}"));
        Assert.True(beside >= 2 && hurt, $"{beside} came to {ann.Predicted.Position}, hurt: {hurt}. {where}");
        // She sees them where they are.
        foreach (var c in crew.Where(c => ann.Creatures.ContainsKey(c.Id)))
        {
            double then = s.Server.CurrentTick - 10;
            Assert.True(Vector3.Distance(ann.Creatures[c.Id].PositionAt(then, s.Map), herd.PositionOf(c, then)) < 0.2f, $"{c.Rules.Kind} is at {herd.PositionOf(c, then)}, and not at {ann.Creatures[c.Id].PositionAt(then, s.Map)}");
        }
        // And they find the way back up.
        var other = Carrier(s, Now(s, ship).Middle + new Vector3(90f, 0f, 0f), rich: false);
        s.Server.PutAboard(ann.LocalId, other.Id, new(3f, 0.05f, 2f));
        s.Run(25 * 30);
        var stations = new Stations(ship.Home);
        where = string.Join("; ", crew.Select(c => $"{c.Rules.Kind} {c.Mood} at {herd.PositionOf(c, s.Server.CurrentTick)}, belongs at {c.Home}"));
        Assert.True(crew.Exists(c => c.Home == stations.Helm!.Value.At && c.AtPost(s.Server.CurrentTick)), $"nobody at the helm {stations.Helm}: {where}");
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void They_fly_on_while_someone_sits_in_a_cabin_without_a_door(float toTheWall)
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, "sloop")!;
        var door = ship.Home.Pieces.First(p => p.Shape == PieceShape.Doorway);
        var left = ship.Hull.Remove(door.Id).Prepend(new Piece(door.Id, Data.PieceOf(Data.Find("wood_wall")!)!, door.At)).ToList();
        while (left.RemoveAll(p => ship.Hull.Add(ship.Home, p)) > 0)
        {
        }
        Assert.Empty(left);
        s.Run(60);
        var at = Cabin(ship);
        var ann = Sailor(s, ship, "Ann", new(at.X, 0.05f, at.Y - toTheWall));
        int steers = 0;
        for (int i = 0; i < 60 * 30; i++)
        {
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
            steers += CrewOf(s, ship).Exists(c => c.Rules.Kind == CreatureKind.Chief && c.AtPost(s.Server.CurrentTick)) ? 1 : 0;
        }
        Assert.InRange(ann.Predicted.Position.Y, -0.1f, 0.3f);
        Assert.True(steers > 25 * 30, $"someone was only at the helm for {steers / 30} s. " + string.Join("; ", CrewOf(s, ship).Select(c => $"{c.Rules.Kind} {c.Mood} at {s.Server.HerdOn(ship.Id)!.PositionOf(c, s.Server.CurrentTick)} for {c.Home}")) + $" she is at {ann.Predicted.Position}, helm {ship.Throttle}");
    }

    [Fact]
    public void Those_with_bows_take_the_wheel_once_nobody_else_is_left()
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, "brig")!;
        var prey = Carrier(s, Now(s, ship).Middle + new Vector3(45f, 0f, 0f));
        var ann = Sailor(s, prey, "Ann", new(3f, 0.05f, 2f));
        s.Run(60);
        var herd = s.Server.HerdOn(ship.Id)!;
        foreach (var c in herd.All.Values.Where(c => c.Rules.Attack!.Range == 0f).ToList())
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
        Assert.NotEmpty(herd.All);
        var helm = new Stations(ship.Home).Helm!.Value.At;
        bool steers = false;
        for (int i = 0; i < 25 * 30 && !steers; i++)
        {
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
            steers = herd.All.Values.Any(c => c.Home == helm && c.AtPost(s.Server.CurrentTick));
        }
        Assert.True(steers);
    }

    [Fact]
    public void They_stay_hurt_for_a_while_at_their_posts_and_some_run_when_their_chief_falls()
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, "frigate")!;
        var prey = Carrier(s, Now(s, ship).Middle + new Vector3(120f, 0f, 0f), rich: false);
        var ann = Sailor(s, prey, "Ann", new(3f, 0.05f, 2f));
        s.Run(60);
        var herd = s.Server.HerdOn(ship.Id)!;
        var hit = herd.All.Values.First(c => c.Works && c.AtPost(s.Server.CurrentTick));
        herd.Hurt(hit, 10, s.Server.CurrentTick);
        s.Run(60);
        Assert.Equal(hit.Most - 10, hit.Health);
        var at = new Stations(ship.Home).Lookouts.MinBy(l => l.At.Y).At;
        s.Server.PutAboard(ann.LocalId, ship.Id, new(at.X, new Deck(ship.Home).GroundAt(at.X, at.Y) + 0.05f, at.Y));
        for (int i = 0; i < 90; i++)
        {
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
        }
        foreach (var chief in herd.All.Values.Where(c => c.Rules.Kind == CreatureKind.Chief).ToList())
            herd.Hurt(chief, 100_000, s.Server.CurrentTick);
        Assert.Contains(herd.All.Values, c => c.Mood == WorldCreatures.Mood.Fleeing);
    }
}
