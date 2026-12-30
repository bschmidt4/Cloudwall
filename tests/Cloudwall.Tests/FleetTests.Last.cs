using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What the review at the end of the milestone found.</summary>
public sealed partial class FleetTests
{
    /// <summary>A ship that lies on open ground, with its deck a hand's breadth above it, and a place on the ground in front of its first keel.</summary>
    private static (Ship Ship, Vector3 Before) Docked(Session s)
    {
        var spot = Open(s, 0f);
        float top = Enumerable.Range(0, 400).Max(i => s.Map.HeightAt(spot.X - 10f + i % 20, spot.Z - 10f + i / 20));
        var ship = Launch(s, spot with { Y = top + 0.1f }, yaw: 0f);
        var before = spot + new Vector3(1.5f, 0f, -7f);
        return (ship, before with { Y = s.Map.HeightAt(before.X, before.Z) });
    }

    [Fact]
    public void A_tame_flyer_that_someone_sits_on_gets_away_from_a_ship_that_is_lost()
    {
        var s = Sky();
        var ann = Enter(s, "ann");
        var ship = Launch(s, High);
        s.Server.MoveTo(ann.LocalId, Now(s, ship).ToWorld(new(1.5f, 1.5f, 4f)));
        s.Run(60);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
        var kind = new FlyerKind(3);
        uint bird = s.Objects.AddFlyer(ship.Id, new ObjectPose(ann.Predicted.Position + new Vector3(0.4f, 0f, 0f), Quaternion.Identity), kind, "ann", 50f, holds: true);
        s.Run(5);
        ann.Mount(bird);
        s.Run(5);
        Assert.Equal((Burden.Flyer, true), (ann.Predicted.Burden, ann.Predicted.Grounded));
        s.Server.Lose(ship);
        for (int i = 0; i < 120 && (i < 2 || s.Server.TameFlights.Any()); i++)
            s.Run(30);
        Assert.Equal("ann", s.Objects.FlyerOf(Assert.Single(s.Objects.Flyers)).Owner);
    }

    [Fact]
    public void Horses_stop_before_a_ship_and_whoever_falls_onto_one_with_theirs_finds_it_where_it_last_stood()
    {
        var s = Sky();
        var ann = Enter(s, "ann");
        var (ship, before) = Docked(s);
        ann.Teleport(before.X, before.Z);
        s.Run(60);
        uint horse = s.Objects.Add(MountShape.Pose(before + new Vector3(0.8f, 0f, 0f), 0f), resting: true, ObjectForm.HorseOf(1), []);
        s.Run(20);
        ann.Mount(horse);
        s.Run(10);
        Assert.Equal(Burden.Horse, ann.Predicted.Burden);
        // Towards +Z, where the ship is
        _keys[ann] = (0f, -1f, 0f, Buttons.None);
        for (int i = 0; i < 150; i++)
        {
            s.Run(1);
            var there = s.Server.StateOf(ann.LocalId)!.Value;
            Assert.Equal((Burden.Horse, (ushort)0), (there.Burden, there.Frame));
        }
        _keys.Remove(ann);
        s.Run(10);
        var stood = s.Server.StateOf(ann.LocalId)!.Value.Position;
        Assert.InRange(Now(s, ship).ToLocal(stood).Z, -4f, 0.1f);

        s.Server.MoveTo(ann.LocalId, Now(s, ship).ToWorld(new(1.5f, 1.5f, 4f)));
        s.Run(60);
        Assert.Equal((Burden.None, ship.Id), (ann.Predicted.Burden, ann.Predicted.Frame));
        horse = Assert.Single(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Horse);
        Assert.Equal(0, s.Objects.FrameOf(horse));
        Assert.InRange(Vector3.Distance(s.Objects.PoseOf(horse)!.Value.Position, stood), 0f, 1f);
    }

    [Fact]
    public void Nobody_pulls_a_cart_onto_a_ship()
    {
        var s = Sky();
        var ann = Enter(s, "ann");
        var (ship, before) = Docked(s);
        ann.Teleport(before.X, before.Z);
        s.Run(60);
        var stands = s.Server.StateOf(ann.LocalId)!.Value.Position;
        var axle = stands - new Vector3(0f, 0f, CartShape.Longest);
        uint cart = s.Objects.Add(CartShape.Pose(axle with { Y = s.Map.HeightAt(axle.X, axle.Z) }, stands), resting: true, ObjectForm.Cart, []);
        s.Run(20);
        ann.Pull(cart);
        s.Run(10);
        Assert.Equal(Burden.Cart, ann.Predicted.Burden);
        Press(s, ann, 200, y: -1f);
        var there = s.Server.StateOf(ann.LocalId)!.Value;
        Assert.Equal((Burden.Cart, (ushort)0), (there.Burden, there.Frame));
        Assert.InRange(Now(s, ship).ToLocal(there.Position).Z, -4f, 0.1f);
        Assert.True(Vector3.Distance(there.Position, stands) > 1f);
    }

    [Fact]
    public void What_is_thrown_from_the_dock_or_dropped_from_above_lies_on_the_deck()
    {
        var s = Sky();
        var ann = Enter(s, "ann");
        var ship = Launch(s, High, yaw: 0f);
        ann.GiveItem(Item("stone"), 9);
        s.Run(10);
        // In the air above it, but not yet a part of it
        s.Server.Leave(0, Now(s, ship).ToWorld(new(3f, 9f, 1.5f)), [new ItemStack(Item("iron"), 4)], new Vector3(0.3f, 1f, 0f));
        s.Run(5);
        uint lies = Assert.Single(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Item("iron"));
        Assert.Equal(ship.Id, s.Objects.FrameOf(lies));
        // Past it, it falls to the ground.
        s.Server.Leave(0, Now(s, ship).ToWorld(new(30f, 9f, 1.5f)), [new ItemStack(Item("hide"), 1)], default);
        s.Run(5);
        Assert.Equal(0, s.Objects.FrameOf(Assert.Single(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Item("hide"))));
    }

    [Fact]
    public void A_ship_that_nobody_comes_back_to_falls_apart_after_some_days()
    {
        var s = Sky();
        var at = Open(s, 0.6f);
        Ship loose = Launch(s, at), tied = Launch(s, at + new Vector3(30f, 20f, 0f)), slept = Launch(s, at + new Vector3(-30f, 20f, 0f));
        var ann = Aboard(s, slept, "ann", new(1.5f, 0.1f, 2f));
        ann.GiveItem(Item("stone"), 1);
        s.Run(10);
        Leave(s, ann);
        Assert.Equal(1, s.Server.SleeperCount);
        s.Objects.DropAboard(loose.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("iron"), 5)]);
        (loose.Tied, slept.Tied) = (-1, -1);
        loose.Empty = slept.Empty = GameServer.GivenUp - 5;
        // It lies there and does not get any deeper.
        var low = Now(s, loose).Middle;
        s.Run(100);
        Assert.Contains(loose, s.Server.Ships.Values);
        Assert.InRange(low.Y - Now(s, loose).Middle.Y, 0f, 0.7f);
        s.Run(100);
        Assert.DoesNotContain(loose, s.Server.Ships.Values);
        Assert.Contains(slept, s.Server.Ships.Values);
        Assert.Contains(tied, s.Server.Ships.Values);
        Assert.Equal(0, All(s, "iron"));
    }
}
