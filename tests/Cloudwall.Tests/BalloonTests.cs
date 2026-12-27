using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Balloons on their ropes: where they come to rest, and how they swing.</summary>
public sealed class BalloonTests
{
    private static string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
    private static readonly GameData Data = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));

    private static Building Hull(IEnumerable<(string Item, Place At)> pieces)
    {
        var hull = Shipyard.Empty(Data.Hulls);
        uint id = 0;
        foreach (var (item, at) in pieces)
            Assert.True(hull.Add(new Piece(++id, Data.PieceOf(Data.Find(item))!, at)));
        return hull;
    }

    private static Building Raider(bool backwards = false)
    {
        var plan = PirateShip.Plan(Data)!.Select((p, i) => new Piece((uint)i + 1, p.Kind, p.At));
        var hull = Shipyard.Empty(Data.Hulls);
        foreach (var piece in backwards ? plan.Reverse() : plan)
            Assert.True(hull.Add(piece));
        return hull;
    }

    [Fact]
    public void Each_hangs_on_one_rope_from_what_it_was_placed_on()
    {
        var hull = Hull([("keel", default), ("keel", new(0, 0, 1)), ("wood_pillar", default), ("balloon", new(0, 1, 0)), ("balloon", new(0, 0, 1))]);
        var (tie, middle) = hull.Floating[4];
        Assert.Equal(ShipFrame.Corner + new Vector3(0f, 3f, 0f), tie);
        // Straight above, as high as the rope lets it
        Assert.InRange(new Vector2(middle.X - tie.X, middle.Z - tie.Z).Length(), 0f, 0.6f);
        Assert.InRange(Vector3.Distance(tie, middle), Balloons.Reach - 0.05f, Balloons.Reach + 0.01f);
        // One on deck is tied to the middle of the deck.
        Assert.Equal(new Vector3(0f, 0f, 3f), hull.Floating[5].Tie);
    }

    [Fact]
    public void They_push_each_other_aside_and_rest_in_the_same_place_for_everyone()
    {
        Building one = Raider(), other = Raider(backwards: true);
        Assert.Equal(8, one.Floating.Count);
        // No two on the same rope, as there are enough pillars.
        Assert.Equal(8, one.Floating.Values.Select(f => f.Tie).Distinct().Count());
        foreach (var (id, (tie, middle)) in one.Floating)
        {
            Assert.Equal(tie, other.Floating[id].Tie);
            Assert.InRange(Vector3.Distance(middle, other.Floating[id].Middle), 0f, 0.001f);
            Assert.InRange(Vector3.Distance(tie, middle), 0f, Balloons.Reach + 0.01f);
            Assert.All(one.Floating.Where(f => f.Key != id), f => Assert.True(Vector3.Distance(f.Value.Middle, middle) > 2f * Balloons.Radius - 0.3f));
        }
        // Four around a single pillar have to share it.
        var crowd = Hull([("keel", default), ("wood_pillar", default), ("balloon", new(0, 1, 0)), ("balloon", new(-1, 1, 0)), ("balloon", new(0, 1, -1)), ("balloon", new(-1, 1, -1))]);
        Assert.Single(crowd.Floating.Values.Select(f => f.Tie).Distinct());
        foreach (var a in crowd.Floating)
            Assert.All(crowd.Floating.Where(f => f.Key != a.Key), f => Assert.True(Vector3.Distance(f.Value.Middle, a.Value.Middle) > 2f * Balloons.Radius - 0.3f));
    }

    [Fact]
    public void One_below_a_deck_stays_below_it()
    {
        var hull = Hull([("keel", default), ("wood_pillar", default), ("wood_pillar", new(1, 0, 0)), ("wood_floor", new(0, 1, 0)), ("balloon", default)]);
        Assert.InRange(hull.Floating[5].Middle.Y, 1f, 3f - 0.2f - Balloons.Radius + 0.1f);
        // And rises when it is taken away.
        hull.Remove(hull.Pieces.Single(p => p.Id == 4));
        Assert.InRange(hull.Floating[5].Middle.Y, Balloons.Reach - 0.1f, Balloons.Reach + 0.01f);
    }

    [Fact]
    public void Shots_hit_them_where_they_float()
    {
        var hull = Raider();
        foreach (var balloon in hull.Pieces.Where(p => p.Shape == PieceShape.Balloon))
        {
            Assert.Equal(hull.Floating[balloon.Id].Middle, hull.MiddleOf(balloon));
            Assert.Contains(hull.BoxesOf(balloon), b => b.DistanceTo(hull.MiddleOf(balloon)) == 0f);
            // From every side, even where it floats over the cells of others
            foreach (var side in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY })
                Assert.Contains(balloon, hull.Around(hull.MiddleOf(balloon) + side * 1.25f, 0.1f));
        }
    }

    private static float Off(SwayingBalloons sway, Building hull, Placed on) => sway.Ids.Select((id, i) => Vector3.Distance(on.ToLocal(sway.Balls[i]), hull.Floating[id].Middle)).Max();

    [Fact]
    public void They_hang_back_while_a_ship_flies_and_come_to_rest_again()
    {
        var hull = Raider();
        var sway = new SwayingBalloons();
        sway.Rig(hull);
        var on = new Placed(new(100f, 50f, 100f), 0.7f, default, 0f);
        float most = 0f;
        void Fly(float seconds, float speed, float spin, bool calm = false)
        {
            for (int i = 0; i < seconds * 144; i++)
            {
                float yaw = on.Yaw + spin / 144f;
                var way = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw)) * speed;
                on = new Placed(on.Middle + way / 144f, yaw, way, spin);
                sway.Move(on, 1f / 144f, default, [], i / 144.0);
                most = MathF.Max(most, Off(sway, hull, on));
                Assert.All(sway.Balls, b => Assert.True(float.IsFinite(b.X + b.Y + b.Z)));
            }
        }
        Fly(4f, 0f, 0f);
        // Only a breath of air moves them.
        Assert.InRange(most, 0.001f, 0.8f);
        most = 0f;
        Fly(6f, 12f, 0f);
        float back = sway.Ids.Select((id, i) => (on.ToLocal(sway.Balls[i]) - hull.Floating[id].Middle).Z).Average();
        // Ahead is -Z.
        Assert.True(back is > 0.4f and < 1.6f, string.Join("  ", sway.Ids.Select((id, i) => $"{hull.Floating[id].Tie}: {hull.Floating[id].Middle} -> {on.ToLocal(sway.Balls[i])}")));
        Fly(6f, 8f, 0.35f);
        // Shots go by where they rest, so they must never be far from there.
        Assert.InRange(most, 0.4f, 2.2f);
        Fly(8f, 0f, 0f);
        Assert.InRange(Off(sway, hull, on), 0f, 0.8f);
        for (int i = 0; i < sway.Count; i++)
        {
            var rope = sway.Ropes[i];
            Assert.InRange(Vector3.Distance(on.ToWorld(hull.Floating[sway.Ids[i]].Tie), rope[0]), 0f, 0.05f);
            Assert.InRange(rope.Zip(rope.Skip(1), Vector3.Distance).Sum(), 0f, Balloons.Rope * 1.1f);
        }
    }

    [Fact]
    public void People_and_shots_push_them()
    {
        var hull = Hull([("keel", default), ("balloon", default)]);
        var sway = new SwayingBalloons();
        sway.Rig(hull);
        var on = new Placed(default, 0f, default, 0f);
        for (int i = 0; i < 120; i++)
            sway.Move(on, 1f / 60f, default, [], 0.0);
        sway.Hit(2, new(6f, 0f, 0f));
        for (int i = 0; i < 15; i++)
            sway.Move(on, 1f / 60f, default, [], 0.0);
        Assert.True(sway.Balls[0].X > 0.5f);
        for (int i = 0; i < 900; i++)
            sway.Move(on, 1f / 60f, default, [], 0.0);
        Vector3 still = sway.Balls[0];
        // Someone climbs up beside it.
        Vector3 feet = still + new Vector3(-0.8f, -1f, 0f);
        for (int i = 0; i < 120; i++)
            sway.Move(on, 1f / 60f, default, [feet], 0.0);
        Assert.InRange(new Vector2(sway.Balls[0].X - feet.X, sway.Balls[0].Z - feet.Z).Length(), 1.2f, 3f);
    }
}
