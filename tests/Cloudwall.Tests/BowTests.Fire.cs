using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Grass that burns, arrows that burn, and food that lies beside a fire.</summary>
public sealed partial class BowTests
{
    private static (Session S, ClientSession Ann) InField(GameData? data = null)
    {
        var s = new Session(Field, data: data ?? Data);
        var ann = s.Join("Ann");
        s.Run(10);
        return (s, ann);
    }

    private static int Burning(GameServer s) => s.Frames.Fires.Squares.Values.Count(b => Wildfire.Burning(b, s.CurrentTick) > 0f);

    /// <summary>Lights the grass some way in front of Ann.</summary>
    private static Vector3 Light(Session s, float away = 14f, int steps = 9)
    {
        var at = new Vector3(Field.X, 0f, Field.Z - away);
        at.Y = s.Map.HeightAt(at.X, at.Z);
        s.Server.Ignite(at, null, steps);
        return at;
    }

    [Fact]
    public void A_bolt_of_fire_lights_the_grass_and_everyone_sees_the_same_fire()
    {
        var r = Staff("staff_fire");
        r.Target = () => Field + new Vector3(0f, 0f, -12f);
        r.AnnDoes = Press();
        r.Run(60);
        Assert.InRange(Burning(r.S.Server), 1, 12);
        // It spreads by chance, sometimes slowly.
        for (int i = 0; i < 20 && Burning(r.S.Server) < 6; i++)
            r.S.Run(SimConfig.TickRate);
        Assert.InRange(Burning(r.S.Server), 4, 200);
        foreach (var c in new[] { r.Ann, r.Ben })
            foreach (var (square, blaze) in r.S.Server.Frames.Fires.Squares.Where(q => q.Value.From + 10 < r.S.Server.CurrentTick))
                Assert.Equal(blaze, c.Frames.Fires.Squares[square]);
        // Someone who comes later sees it as well.
        var cid = r.S.Join("Cid");
        r.S.Run(20);
        Assert.True(cid.Frames.Fires.Squares.Count >= Burning(r.S.Server) - 8 && cid.Frames.Fires.Squares.Count > 3);
    }

    [Fact]
    public void A_fire_goes_out_by_itself_and_leaves_ground_that_does_not_burn_again_until_it_is_green()
    {
        var (s, _) = InField();
        var at = Light(s);
        Assert.Equal(1, s.Server.BurningSquares);
        s.Run(140 * SimConfig.TickRate);
        Assert.Equal(0, s.Server.BurningSquares);
        var fires = s.Server.Frames.Fires.Squares;
        Assert.InRange(fires.Count, 5, 400);
        // No further than it may go
        Assert.All(fires.Keys, q => Assert.True(Vector2.Distance(Wildfire.MiddleOf(q), new Vector2(at.X, at.Z)) < 10 * 1.5f * Wildfire.Size));
        Light(s);
        Assert.Equal(0, s.Server.BurningSquares);
        s.Run(140 * SimConfig.TickRate);
        Light(s);
        Assert.Equal(1, s.Server.BurningSquares);
    }

    [Fact]
    public void Fire_goes_with_the_wind()
    {
        float along = 0f;
        int count = 0;
        for (int i = 0; i < 6; i++)
        {
            var (s, _) = InField();
            var at = Light(s);
            s.Run(40 * SimConfig.TickRate);
            foreach (var square in s.Server.Frames.Fires.Squares.Keys)
                (along, count) = (along + Vector2.Dot(Wildfire.MiddleOf(square) - new Vector2(at.X, at.Z), SkyState.WindWay), count + 1);
        }
        Assert.InRange(along / count, 1.5f, 15f);
    }

    [Fact]
    public void Rain_puts_fires_out_and_keeps_new_ones_from_starting()
    {
        var (s, ann) = InField();
        Light(s);
        s.Run(5 * SimConfig.TickRate);
        Assert.NotEqual(0, s.Server.BurningSquares);
        ann.ChangeSky(SkyKind.Storm);
        // It has to begin first.
        for (int i = 0; i < 60 && s.Server.BurningSquares > 0; i++)
            s.Run(SimConfig.TickRate / 2);
        Assert.Equal(0, s.Server.BurningSquares);
        s.Run(20);
        Assert.All(s.Server.Frames.Fires.Squares, q => Assert.Equal(q.Value, ann.Frames.Fires.Squares[q.Key]));
        var wet = Field + new Vector3(0f, 0f, 9f);
        s.Run(30 * SimConfig.TickRate);
        s.Server.Ignite(wet with { Y = s.Map.HeightAt(wet.X, wet.Z) }, null);
        Assert.Equal(0, s.Server.BurningSquares);
    }

    [Fact]
    public void Lightning_sets_a_patch_of_grass_on_fire_that_burns_for_a_while_even_in_the_rain()
    {
        var (s, ann) = InField();
        ann.ChangeSky(SkyKind.Storm);
        s.Run(40 * SimConfig.TickRate);
        var at = Field with { Z = Field.Z - 14f, Y = s.Map.HeightAt(Field.X, Field.Z - 14f) };
        s.Server.Aim(StrikeKind.Lightning, at.X, at.Z);
        uint lands = Assert.Single(s.Server.Strikes, q => Vector3.Distance(q.At, at) < 11f).Lands;
        while (s.Server.CurrentTick < lands - 3)
            s.Run(1);
        // She knows of the flames before it strikes, and then all of them are there at once.
        var fires = ann.Frames.Fires.Squares.Values;
        Assert.NotEmpty(fires);
        Assert.All(fires, b => Assert.Equal((0f, 1f), (Wildfire.Burning(b, lands), Wildfire.Burning(b, lands + 2.0))));
        s.Run(8);
        int lit = s.Server.BurningSquares;
        Assert.InRange(lit, 2, 9);
        s.Run(5 * SimConfig.TickRate);
        Assert.Equal(lit, s.Server.BurningSquares);
        // It carries a glider up, for her as well as for the server.
        foreach (var side in new[] { s.Server.Frames, ann.Frames })
            Assert.True(side.HotAirAt(at + new Vector3(0f, 4f, 0f), s.Server.CurrentTick) > 2f);
        s.Run(12 * SimConfig.TickRate);
        Assert.Equal(0, s.Server.BurningSquares);
        Assert.Equal(lit, s.Server.Frames.Fires.Squares.Count);
    }

    [Fact]
    public void Even_a_single_square_lifts_a_glider_but_not_as_high()
    {
        float Top(int wide)
        {
            var frames = new FrameTable();
            for (int i = 0; i < wide * wide; i++)
                frames.Fires.Set((i % wide, i / wide), new Blaze(0, 100_000, 0f));
            var s = new MoveState { Position = new(1f, 0.7f, 1f), Glider = 60, AirTicks = byte.MaxValue };
            for (int i = 0; i < 300; i++)
                Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, i == 0 ? Buttons.Jump : Buttons.None), new FlatCollision(), frames, 150 + i);
            Assert.True(s.Gliding);
            return s.Position.Y;
        }
        Assert.InRange(Top(1), 6f, Wildfire.LeastLiftHeight + 1f);
        Assert.InRange(Top(3), 18f, Wildfire.LiftHeight + 1f);
    }

    [Fact]
    public void A_campfire_lifts_a_glider_a_little_unless_a_roof_is_above_it()
    {
        var (s, ann) = InField();
        s.Server.AddFire(Field);
        s.Run(20);
        Vector3 above = Field + new Vector3(0.5f, 3f, 0f);
        foreach (var side in new[] { s.Server.Frames, ann.Frames })
        {
            Assert.InRange(side.HotAirAt(above, s.Server.CurrentTick), 3f, FireShape.Lift);
            Assert.Equal(0f, side.HotAirAt(above + new Vector3(4f, 0f, 0f), s.Server.CurrentTick));
            Assert.Equal(0f, side.HotAirAt(Field + new Vector3(0f, FireShape.LiftHeight + 0.5f, 0f), s.Server.CurrentTick));
        }
        s.Wall = (from, to) => MathF.Min(from.Y, to.Y) < Field.Y + 2.5f && MathF.Max(from.Y, to.Y) > Field.Y + 2.5f;
        Assert.Equal(0f, s.Server.Frames.HotAirAt(above, s.Server.CurrentTick));
    }

    [Fact]
    public void Everyone_hears_of_a_square_before_hot_air_rises_there()
    {
        var s = new Session(Field, data: Data, delay: 3);
        var ann = s.Join("Ann");
        Light(s);
        int spread = 0;
        for (int i = 0; i < 15 * SimConfig.TickRate; i++)
        {
            s.Run(1);
            foreach (var (square, blaze) in s.Server.Frames.Fires.Squares.Skip(1).Where(q => q.Value.From == s.Server.CurrentTick))
            {
                Assert.True(ann.Frames.Fires.Squares.TryGetValue(square, out var known) && known == blaze);
                spread++;
            }
        }
        Assert.InRange(spread, 3, 400);
    }

    [Fact]
    public void Nothing_burns_where_people_start_or_build()
    {
        var (s, ann) = InField();
        var start = GatherTests.Land.Starts[0];
        s.Server.Ignite(new Vector3(start.X + 5f, s.Map.HeightAt(start.X + 5f, start.Z), start.Z), null);
        Assert.Equal(0, s.Server.BurningSquares);
        var spot = Field + new Vector3(0f, 0f, -7f);
        ann.GiveItem(Data.Find("wood_foundation")!.Index, 1);
        s.Run(10);
        ann.Place(ann.Builds!.Snap(Data.PieceOf(Data.Find("wood_foundation"))!, spot, 0f, 0, ann.Terrain!)!.Value);
        s.Run(20);
        Assert.Single(s.Server.Builds!.Buildings);
        Light(s, away: 7f);
        Assert.Equal(0, s.Server.BurningSquares);
        // Lit right outside, it never comes in.
        int reach = Data.Building!.ClaimReach;
        for (int away = 9; away < 25; away++)
            Light(s, 7f + away);
        Assert.NotEqual(0, s.Server.BurningSquares);
        s.Run(60 * SimConfig.TickRate);
        Assert.All(s.Server.Frames.Fires.Squares.Keys, q => Assert.Empty(s.Server.Builds!.PiecesNear(new Vector3(Wildfire.MiddleOf(q).X, spot.Y, Wildfire.MiddleOf(q).Y), reach - 1)));
    }

    [Fact]
    public void Flames_hurt_who_stands_in_them_and_name_who_lit_them()
    {
        var r = Staff("staff_fire", away: 10f);
        DeathCause? died = null;
        string by = "";
        r.Ben.Died += (cause, who) => (died, by) = (cause, who);
        // They have to know each other's names first.
        Vector3 far = r.Ben.Predicted.Position;
        r.Ben.Teleport(Field.X, Field.Z - 2f);
        r.S.Run(20);
        r.Ann.Greet(r.Ben.LocalId);
        r.S.Run(10);
        r.Ben.Greet(r.Ann.LocalId);
        r.S.Run(10);
        r.Ben.Teleport(far.X, far.Z);
        r.S.Run(20);
        // At his feet, but not at him
        r.Target = () => Field + new Vector3(0.9f, -0.4f, -9.2f);
        r.AnnDoes = Press();
        r.Run(90);
        Assert.NotEqual(0, Burning(r.S.Server));
        // Leaving at once doesn't help her.
        r.S.Clients.Remove(r.Ann);
        r.S.Net.ServerEnd.Disconnect(0, "");
        for (int i = 0; i < 40 && died == null; i++)
        {
            var hot = r.S.Server.Frames.Fires.Squares.Where(q => Wildfire.Burning(q.Value, r.S.Server.CurrentTick) > 0.3f).OrderByDescending(q => q.Value.From).Select(q => Wildfire.MiddleOf(q.Key)).FirstOrDefault();
            if (hot != default)
                r.Ben.Teleport(hot.X, hot.Y);
            r.S.Run(30);
        }
        Assert.Equal(DeathCause.Burnt, died);
        Assert.Equal("Ann", by);
    }

    /// <summary>Has Ann make a campfire in front of her.</summary>
    private static uint Campfire(Session s, ClientSession ann)
    {
        ann.GiveItem(Data.Find("stone")!.Index, 5);
        ann.GiveItem(Data.Find("branch")!.Index, 4);
        s.Run(5);
        ann.Craft(Data.RecipeFor(Data.Find("campfire")!)!, 1);
        s.Run(30 * 6);
        return ann.Objects.Values.Single(o => o.Kind == ObjectKind.Campfire).Id;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_arrow_is_lit_at_a_campfire_and_sets_the_grass_on_fire(bool facing)
    {
        var r = new Range(predicts: true);
        uint fire = Campfire(r.S, r.Ann);
        Vector3 at = r.S.Objects.PoseOf(fire)!.Value.Position, way = (at - r.Ann.Predicted.Position) with { Y = 0f };
        // Aimed at the ground some way beyond the fire, or at the other side
        way = Vector3.Normalize(facing ? way : -way);
        r.Target = () => r.Ann.Predicted.Position + way * 9f + new Vector3(0f, -0.3f, 0f);
        r.AnnDoes = Draw(40);
        var looks = new HashSet<ShotLook>();
        for (int i = 0; i < 90; i++)
        {
            r.T = i;
            r.S.Run(1);
            looks.UnionWith(r.Ben.Arrows.Select(a => a.Look));
            looks.UnionWith(r.Ann.Arrows.Where(a => a.Id != 0).Select(a => a.Look));
        }
        Assert.Equal([facing ? ShotLook.FireArrow : ShotLook.Arrow], looks);
        Assert.Equal(facing, Burning(r.S.Server) > 0);
    }

    [Fact]
    public void An_arrow_catches_fire_on_its_way_through_flames_and_hurts_more()
    {
        var r = new Range(20f, predicts: true);
        var looks = new HashSet<ShotLook>();
        // Low enough that it passes through the flames
        var middle = Field + new Vector3(0f, 0f, -17f);
        r.S.Server.Ignite(middle with { Y = r.S.Map.HeightAt(middle.X, middle.Z) }, null, steps: 0);
        r.S.Run(40);
        r.Target = () => r.Ben.Predicted.Position + new Vector3(0f, 0.35f, 0f);
        r.AnnDoes = Draw(40);
        r.Blows.Clear();
        r.Hurt.Clear();
        for (int i = 0; i < 90; i++)
        {
            r.T = i;
            r.S.Run(1);
            looks.UnionWith(r.Ben.Arrows.Select(a => a.Look));
        }
        Assert.Contains(ShotLook.FireArrow, looks);
        Assert.Equal(Full + 5, r.Hurt[0]);
    }

    [Fact]
    public void Hot_air_carries_a_glider_up_from_just_above_the_flames()
    {
        var frames = new FrameTable();
        for (int x = -3; x <= 3; x++)
            for (int z = -3; z <= 3; z++)
                frames.Fires.Set((x, z), new Blaze(100, 100 + Wildfire.BurnTicks, 0f));
        Assert.Equal(0f, Locomotion.WindAt(frames, 90, default));
        Assert.InRange(Locomotion.WindAt(frames, 200, new Vector3(0f, 3f, 0f)), 5f, Wildfire.Lift);
        Assert.Equal(0f, Locomotion.WindAt(frames, 200, new Vector3(0f, Wildfire.LiftHeight + 1f, 0f)));
        Assert.Equal(0f, Locomotion.WindAt(frames, 200, new Vector3(20f, 3f, 0f)));
        // Someone jumps and opens it at once, which would be far too low anywhere else.
        var s = new MoveState { Position = new(0f, 0.7f, 0f), Glider = 60, AirTicks = byte.MaxValue };
        var ground = new FlatCollision();
        for (int i = 0; i < 180; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, i == 0 ? Buttons.Jump : Buttons.None), ground, frames, 150 + i);
        Assert.True(s.Gliding);
        Assert.InRange(s.Position.Y, 15f, Wildfire.LiftHeight + 1f);
    }

    [Fact]
    public void Raw_food_beside_a_fire_is_roasted()
    {
        var (s, ann) = InField();
        uint fire = Campfire(s, ann);
        var meat = Data.Find("raw_meat")!;
        var at = s.Objects.PoseOf(fire)!.Value.Position;
        uint near = s.Objects.Add(new ObjectPose(at + new Vector3(1.1f, 0f, 0f), Quaternion.Identity), true, new ObjectForm(ObjectKind.Drop), [new ItemStack(meat.Index, 2)]), far = s.Objects.Add(new ObjectPose(at + new Vector3(4f, 0f, 0f), Quaternion.Identity), true, new ObjectForm(ObjectKind.Drop), [new ItemStack(meat.Index, 2)]);
        Assert.NotEqual(near, far);
        s.Run(20 * SimConfig.TickRate);
        var piles = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).OrderBy(o => Vector3.Distance(s.Objects.PoseOf(o.Id)!.Value.Position, at)).Select(o => s.Objects.ContentsOf(o.Id)!.Single()).ToList();
        Assert.Equal(2, piles.Count);
        Assert.Equal("Roasted meat", Data.NameOf(piles[0]));
        Assert.Equal((2, Grade.Plain), (piles[0].Count, piles[0].Meal.Grade));
        Assert.True(piles[0].Meal.Food > meat.Food);
        Assert.Equal(meat.Index, piles[1].Item);
    }
}
