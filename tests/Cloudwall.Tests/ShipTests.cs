using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>A solid hull that moves and turns, over a world that doesn't.</summary>
internal sealed class HullCollision(ushort id, ICollisionWorld hull, ICollisionWorld land) : ICollisionWorld
{
    private Placed _at;

    public void PlaceFrames(FrameTable frames, double tick) => _at = frames.At(id, tick);

    private bool OnHull(Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        bool any = hull.Sweep(_at.ToLocal(feet), _at.In(motion), out hit);
        hit = hit with { Travel = _at.Out(hit.Travel), Normal = _at.Out(hit.Normal) };
        return any;
    }

    public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        bool a = OnHull(feet, motion, out hit), b = land.Sweep(feet, motion, out var below);
        if (b && (!a || below.Travel.Length() < hit.Travel.Length()))
            hit = below;
        return a || b;
    }

    public float? Reaches(ushort ship, Vector3 feet, Vector3 motion) => ship == id && OnHull(feet, motion, out var hit) ? hit.Travel.Length() : null;

    public bool SweepBeside(ushort ship, Vector3 feet, Vector3 motion, out SweepHit hit) => ship == id ? land.Sweep(feet, motion, out hit) : Sweep(feet, motion, out hit);

    public bool Hook(Vector3 from, Vector3 to, out Vector3 at, out ushort frame)
    {
        bool holds = hull.Hook(_at.ToLocal(from), _at.ToLocal(to), out at, out _);
        (at, frame) = (_at.ToWorld(at), id);
        return holds;
    }

    public bool HookHolds(Vector3 at) => hull.HookHolds(_at.ToLocal(at));
}

/// <summary>Things that are steered through the world, turn, and carry people.</summary>
public class ShipTests
{
    private const ushort Id = ShipFrame.FirstId + 3;
    private static readonly (Vector3, Vector3) Deck = (new(-6, -0.6f, -12), new(6, 0, 12));

    private static ShipLeg Leg(uint start, Vector3 at, float yaw = 0f, Vector3 speed = default, float spin = 0f, Vector3 push = default, float twist = 0f, byte lasts = 0) => new(start, 0, at, yaw, speed, spin, push, twist, lasts);

    private static FrameTable With(params ShipLeg[] legs)
    {
        var frames = new FrameTable();
        var ship = new ShipFrame(Id) { Box = (new(-6, -0.6f, -12), new(6, 6, 12)) };
        foreach (var leg in legs)
            ship.Add(leg);
        frames.SetShip(ship);
        return frames;
    }

    private static ShipLeg Any(Random dice)
    {
        float Next(float most) => (dice.NextSingle() * 2f - 1f) * most;
        return new ShipLeg((uint)dice.Next(1, 5_000_000), 0, new(Next(6000f), Next(500f), Next(6000f)), Next(3.1f), new(Next(14f), Next(3f), Next(14f)), Next(0.35f), new(Next(5f), Next(1f), Next(5f)), Next(0.3f), (byte)dice.Next(30));
    }

    [Fact]
    public void Everyone_works_out_the_same_way()
    {
        var dice = new Random(5);
        var frames = new FrameTable();
        for (int i = 0; i < 10_000; i++)
        {
            var leg = Any(dice);
            var w = new PacketWriter();
            leg.Write(w);
            Assert.Equal(ShipLeg.Bytes, w.Length);
            var r = new PacketReader(w.Span);
            var read = ShipLeg.Read(ref r);
            Assert.True(r.Complete && read.Sound);
            double tick = leg.Start + dice.NextDouble() * 60.0;
            Assert.Equal(leg.PlacedAt(tick, frames), read.PlacedAt(tick, frames));
        }
    }

    [Fact]
    public void Its_speed_is_how_fast_its_place_changes_and_turning_there_and_back_changes_nothing()
    {
        var dice = new Random(6);
        for (int i = 0; i < 500; i++)
        {
            var leg = Any(dice) with { At = new(3f, 4f, 5f) };
            var frames = With(leg);
            double tick = leg.Start + 2 + dice.NextDouble() * 60.0;
            Placed at = frames.At(Id, tick);
            var local = new Vector3(dice.NextSingle() * 10f, dice.NextSingle() * 5f, dice.NextSingle() * -12f);
            Vector3 world = at.ToWorld(local), moved = (frames.At(Id, tick + 0.5).ToWorld(local) - frames.At(Id, tick - 0.5).ToWorld(local)) * SimConfig.TickRate;
            Assert.True(Vector3.Distance(moved, at.VelocityAt(world)) < 0.05f, $"{moved} {at.VelocityAt(world)}");
            Assert.True(Vector3.Distance(at.ToLocal(world), local) < 1e-4f);
            Assert.True(MathF.Abs(MathF.IEEERemainder(at.FacingIn(at.FacingOut(1f)) - 1f, MathF.Tau)) < 1e-5f);
            // Its bow is where its yaw points, like someone's nose.
            Assert.True(Vector3.Distance(at.Out(-Vector3.UnitZ), new Vector3(-MathF.Sin(at.Yaw), 0f, -MathF.Cos(at.Yaw))) < 1e-5f);
            var pose = new ObjectPose(local, Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f));
            Vector3 tip = local + Vector3.Transform(Vector3.UnitX, pose.Rotation);
            Assert.True(Vector3.Distance(at.ToWorld(pose).Position + Vector3.Transform(Vector3.UnitX, at.ToWorld(pose).Rotation), at.ToWorld(tip)) < 1e-3f);
        }
    }

    [Fact]
    public void News_may_come_late_twice_or_in_any_order()
    {
        var frames = new FrameTable();
        var legs = new List<ShipLeg> { Leg(100, new(0f, 50f, 0f), 0.5f, new(5f, 0f, 0f), 0.1f, new(1f, 0.2f, -1f), 0.05f, 15) };
        for (int i = 1; i < 60; i++)
        {
            uint start = legs[^1].Start + 6;
            Placed there = legs[^1].PlacedAt(start, frames);
            legs.Add(Leg(start, there.Middle, there.Yaw, there.Speed, there.Spin, new(MathF.Sin(i), 0f, MathF.Cos(i)), 0.02f * MathF.Sin(i), 15));
            // It goes on from where it was, without a jump.
            Placed next = legs[^1].PlacedAt(start, frames);
            Assert.Equal((there.Middle, there.Speed), (next.Middle, next.Speed));
        }
        var ordered = With([.. legs]);
        var dice = new Random(3);
        var mixed = With([.. legs.Concat(legs).OrderBy(_ => dice.Next())]);
        for (double tick = legs[^1].Start - 100; tick < legs[^1].Start + 60; tick += 0.7)
            Assert.Equal(ordered.At(Id, tick), mixed.At(Id, tick));
        Assert.InRange(ordered.Ship(Id)!.Legs.Count, 40, 43);
        Assert.Equal(ordered.Ship(Id)!.Legs, mixed.Ship(Id)!.Legs);
    }

    [Fact]
    public void News_about_islands_leaves_ships_where_they_are_and_one_that_is_tied_moves_along()
    {
        var frames = With(Leg(1, new(100f, 0f, 0f)));
        var island = new MovingFrame(3, new Vector3(500f, 20f, 0f), new Vector3(1f, 0f, 0f), 0, 60f, 30f, 60f, FallsAt: 3000);
        frames.Replace([island]);
        Assert.Equal(new Vector3(100f, 0f, 0f), frames.At(Id, 50).Middle);
        Assert.True(frames.Has(Id) && frames.Has(3) && frames.Has(0) && !frames.Has(4));
        frames.Ship(Id)!.Add(Leg(60, new(70f, -3f, 0f)) with { Parent = 3 });
        foreach (uint tick in new uint[] { 60, 1000, 3300 })
            Assert.Equal((island.PositionAt(tick) + new Vector3(70f, -3f, 0f), island.VelocityAt(tick)), (frames.At(Id, tick).Middle, frames.At(Id, tick).Speed));
        frames.Replace([]);
        Assert.True(frames.Has(Id));
    }

    /// <summary>One way to be on a ship.</summary>
    private static MoveState Aboard(Vector3 at) => new() { Frame = Id, Position = at, Stamina = Locomotion.MaxStamina, Flags = MoveFlags.Grounded };

    private static readonly ShipLeg Circling = Leg(0, new(2000f, 300f, -3000f), 1f, new(9f, 1.5f, -4f), 0.3f);

    /// <summary>What someone does in each tick: where to, how they are turned, and what they press.</summary>
    private static (float X, float Y, float Yaw, Buttons Buttons) Does(string what, int i) => what switch
    {
        "walk" => (0.3f, 1f, i * 0.02f, Buttons.None),
        "sprint" => (MathF.Sin(i * 0.05f), MathF.Cos(i * 0.05f), 0f, Buttons.Sprint),
        "jump" => (0f, i % 80 < 40 ? 1f : -1f, 0.4f, i % 40 == 5 ? Buttons.Jump : Buttons.None),
        "dodge" => (1f, 0f, 0.2f * i, i % 50 == 5 ? Buttons.Dodge : Buttons.None),
        "climb" => (0f, 1f, 0f, i is > 60 and < 64 ? Buttons.Jump : Buttons.None),
        "swing" => (0.4f, 0f, 0f, i is 3 ? Buttons.Attack : i is > 20 and < 60 ? Buttons.Attack : Buttons.None),
        "blink" => (0f, 0f, 1.2f, i % 60 == 10 ? Buttons.Attack : Buttons.None),
        _ => default,
    };

    [Theory]
    [InlineData("stand")]
    [InlineData("walk")]
    [InlineData("sprint")]
    [InlineData("jump")]
    [InlineData("dodge")]
    [InlineData("climb")]
    [InlineData("swing")]
    [InlineData("blink")]
    public void Whatever_people_do_on_a_ship_that_turns_and_climbs_goes_as_on_land(string what)
    {
        BoxCollision Boxes() => new((new(-80, -0.6f, -80), new(80, 0, 80)), (new(-80, 0, -80), new(80, 6, -10))) { Hooks = what == "swing" ? new Vector3(0f, 5f, 0f) : null };
        var frames = With(Circling);
        frames.Ship(Id)!.Box = (new(-80, -1, -80), new(80, 6, 80));
        var (land, hull) = (Boxes(), new HullCollision(Id, Boxes(), new BoxCollision()));
        MoveState here = Aboard(what == "swing" ? new(-0.45f, 0f, 3f) : new(0.5f, 0f, 0f)) with { Grapple = (byte)(what == "swing" ? 20 : 0) };
        if (what == "blink")
            (here.Spell, here.SpellCost, here.SpellReach, here.SpellRest) = (Spell.Blink, 100, 30, 20);
        MoveState there = here with { Frame = 0 };
        bool climbed = false, hung = false, flew = false;
        float far = 0f;
        for (int i = 0; i < 400; i++)
        {
            var (x, y, yaw, buttons) = Does(what, i);
            hull.PlaceFrames(frames, i);
            var turned = PlayerInput.Create((uint)i, x, y, yaw + frames.At(Id, i).Yaw, buttons, what == "swing" ? 0.848f : 0f);
            // The same way that was sent, or its rounding would count as a difference.
            var still = turned with { };
            Locomotion.Step(ref here, turned, hull, frames, i);
            Locomotion.Step(ref there, PlayerInput.Create((uint)i, x, y, frames.At(Id, i).FacingIn(still.YawRadians), buttons, what == "swing" ? 0.848f : 0f), land, new FrameTable(), i);
            Assert.True(here.Frame == Id, $"{i}: on {here.Frame} at {frames.At(Id, i).ToLocal(here.Position)}, {here.Flags}; {there.Position} {there.Flags}");
            Assert.True(Vector3.Distance(here.Position, there.Position) < 0.05f, $"{i}: {here.Position} instead of {there.Position}");
            Assert.True(Vector3.Distance(here.Velocity, there.Velocity) < 0.1f || Vector3.Distance(here.Position, there.Position) < 0.01f, $"{i}: {here.Velocity} instead of {there.Velocity}");
            Assert.True(MathF.Abs(MathF.IEEERemainder(here.Facing - there.Facing, MathF.Tau)) < 0.01f, $"{i}: faces {here.Facing} instead of {there.Facing}");
            Assert.Equal(there.Flags, here.Flags);
            (climbed, hung, flew) = (climbed | here.Climbing, hung | here.Rope > 0f, flew | !here.Grounded);
            far = MathF.Max(far, Vector3.Distance(here.Position, new(0.5f, 0f, 0f)));
        }
        Assert.Equal((what == "climb", what == "swing"), (climbed, hung));
        Assert.Equal(what != "stand", far > 0.5f);
    }

    [Fact]
    public void Whoever_stands_still_for_an_hour_stays_where_they_are()
    {
        var frames = With(Circling with { Speed = new(0.1f, 0f, 0f) });
        var hull = new HullCollision(Id, new BoxCollision(Deck), new BoxCollision());
        var s = Aboard(new(4f, 0f, 9f)) with { Facing = 0.7f };
        for (int i = 0; i < 3600 * 30; i++)
        {
            hull.PlaceFrames(frames, i);
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, Buttons.None), hull, frames, i);
        }
        Assert.True(s.Frame == Id && s.Grounded);
        Assert.InRange(Vector3.Distance(s.Position, new(4f, 0f, 9f)), 0f, 0.01f);
        Assert.Equal(0.7f, s.Facing);
    }

    [Fact]
    public void Whoever_steps_ashore_stays_there_and_whoever_steps_aboard_goes_along()
    {
        // It lies beside a dock of the same height, and turns away from it.
        var frames = With(Leg(0, new(0f, 10f, 0f)), Leg(300, new(0f, 10f, 0f), 0f, new(-3f, 0f, 0f), 0.2f));
        var dock = new BoxCollision((new(6.1f, 0f, -50f), new(60f, 10f, 50f)));
        var hull = new HullCollision(Id, new BoxCollision(Deck), dock);
        var s = Aboard(new(4f, 0f, 0f));
        var stays = new MoveState { Position = new(7f, 10f, 0f), Flags = MoveFlags.Grounded, Stamina = Locomotion.MaxStamina };
        void Go(ref MoveState who, int from, int to, float x)
        {
            for (int i = from; i < to; i++)
            {
                hull.PlaceFrames(frames, i);
                Locomotion.Step(ref who, PlayerInput.Create((uint)i, x, 0f, 0f, Buttons.None), hull, frames, i);
            }
        }
        Go(ref s, 0, 30, 1f);
        Assert.Equal(0, s.Frame);
        Assert.Equal(10f, s.Position.Y, 0.05f);
        Go(ref s, 30, 90, -1f);
        Assert.Equal(Id, s.Frame);
        Go(ref s, 90, 500, 0f);
        Assert.Equal(Id, s.Frame);
        Assert.True(frames.At(Id, 499).ToWorld(s.Position).X < -10f);
        // Someone who only stands beside it isn't carried off, however close it is.
        Go(ref stays, 0, 500, 0f);
        Assert.Equal((0, new Vector3(7f, 10f, 0f)), (stays.Frame, stays.Position));
    }

    [Fact]
    public void Whoever_falls_off_keeps_the_speed_of_the_place_where_they_stood()
    {
        var frames = With(Circling);
        var hull = new HullCollision(Id, new BoxCollision(Deck), new BoxCollision());
        var s = Aboard(new(5.5f, 0f, 11f));
        for (int i = 0; i < 300 && s.Frame == Id; i++)
        {
            hull.PlaceFrames(frames, i);
            Placed at = frames.At(Id, i);
            Vector3 world = at.ToWorld(s.Position), moves = at.Out(s.Velocity) + at.VelocityAt(world);
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 1f, 0f, at.Yaw, Buttons.None), hull, frames, i);
            if (s.Frame != 0)
                continue;
            Assert.True(Vector3.Distance(s.Position, at.Middle) > 5f);
            // Only what falling and pushing off add in one tick
            Assert.InRange(Vector3.Distance(s.Velocity, moves), 0f, 1.2f);
        }
        Assert.Equal(0, s.Frame);
    }

    [Fact]
    public void A_rope_to_a_ship_that_leaves_pulls_and_one_on_the_same_ship_does_not()
    {
        var frames = With(Leg(0, new(0f, 20f, 0f), 0f, new(6f, 0f, 0f)));
        var hull = new HullCollision(Id, new BoxCollision(Deck) { Hooks = new Vector3(0f, -0.5f, 0f) }, new BoxCollision((new(-500f, -1f, -500f), new(500f, 0f, 500f))));
        var s = new MoveState { Position = new(0f, 15f, 0f), Grapple = 20, Rope = 5f, HookFrame = Id, Hook = new(0f, -0.5f, 0f), Stamina = Locomotion.MaxStamina };
        for (int i = 0; i < 150; i++)
        {
            hull.PlaceFrames(frames, i);
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, Buttons.None), hull, frames, i);
        }
        Placed at = frames.At(Id, 149);
        Assert.True(s.Rope > 0f);
        Assert.InRange(Vector3.Distance(frames.At(s.Frame, 149).ToWorld(s.Position), at.Middle), 3f, 9f);
        // It holds on only as long as the ship is there.
        frames.RemoveShip(Id);
        Locomotion.Step(ref s, PlayerInput.Create(151, 0f, 0f, 0f, Buttons.None), hull, frames, 150);
        Assert.Equal(0f, s.Rope);
    }

    // --- In the way of one ----------------------------------------------------------------------

    /// <summary>Someone on the ground in the way of a ship that flies along +X at 6 m/s, whose bow has not reached them yet.</summary>
    private static (FrameTable Frames, HullCollision World, MoveState Who) InTheWay(params (Vector3, Vector3)[] more)
    {
        var land = new BoxCollision([(new(-200, -1, -200), new(200, 0, 200)), .. more]);
        var world = new HullCollision(Id, new BoxCollision((new(-6, 0.1f, -12), new(6, 3, 12))), land);
        var frames = With(Leg(1, new(-10f, 0f, 0f), speed: new(6f, 0f, 0f)));
        frames.Ship(Id)!.Box = (new(-6, 0.1f, -12), new(6, 3, 12));
        return (frames, world, new MoveState { Position = new(0f, 0.001f, 0f), Stamina = Locomotion.MaxStamina, Flags = MoveFlags.Grounded });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void A_ship_pushes_whoever_is_in_its_way_even_if_their_steps_come_late(uint every)
    {
        var (frames, world, who) = InTheWay();
        uint last = 1;
        for (uint tick = 2; tick < 120; tick++)
        {
            if (tick % every != 0)
                continue;
            world.PlaceFrames(frames, tick);
            Locomotion.Step(ref who, default, world, frames, tick, last);
            last = tick;
            float bow = frames.At(Id, tick).Middle.X + 6f;
            Assert.Equal(0, who.Frame);
            Assert.True(who.Position.X >= bow + Locomotion.CapsuleRadius - 0.02f || bow < 0f, $"{who.Position} is inside, the bow is at {bow} in tick {tick}");
        }
        Assert.InRange(who.Position.X, 15f, 21f);
        Assert.InRange(who.Position.Y, 0f, 0.05f);
    }

    [Fact]
    public void Whoever_is_squeezed_against_a_wall_ends_up_on_deck_and_not_in_the_wall()
    {
        var (frames, world, who) = InTheWay((new(4f, 0f, -50f), new(5f, 10f, 50f)));
        for (uint tick = 2; tick < 70; tick++)
        {
            world.PlaceFrames(frames, tick);
            Locomotion.Step(ref who, default, world, frames, tick);
            Assert.True(frames.At(who.Frame, tick).ToWorld(who.Position).X < 4f - Locomotion.CapsuleRadius + 0.05f || who.Frame == Id, $"{who.Position} on {who.Frame} in tick {tick}");
        }
        Assert.Equal(Id, who.Frame);
        Assert.InRange(who.Position.Y, 2.9f, 3.1f);
    }

    [Fact]
    public void A_ship_that_leaves_or_lies_still_moves_nobody()
    {
        foreach (var speed in new[] { new Vector3(-6f, 0f, 0f), default, new Vector3(0f, 2f, 0f) })
        {
            var (_, world, who) = InTheWay();
            var frames = With(Leg(1, new(-6.4f, 0f, 0f), speed: speed));
            frames.Ship(Id)!.Box = (new(-6, 0.1f, -12), new(6, 3, 12));
            for (uint tick = 2; tick < 60; tick++)
            {
                world.PlaceFrames(frames, tick);
                Locomotion.Step(ref who, default, world, frames, tick);
            }
            Assert.Equal((0, new Vector3(0f, 0.001f, 0f)), (who.Frame, who.Position with { Y = 0.001f }));
        }
    }

    // --- Steering -------------------------------------------------------------------------------

    [Fact]
    public void It_gets_as_fast_as_it_is_meant_to_be_within_its_limits_and_then_says_no_more()
    {
        var frames = new FrameTable();
        var limits = new ShipLimits();
        var ship = new ShipFrame(Id);
        ship.Add(Leg(1, new(0f, 100f, 0f), 0.7f));
        var wish = new ShipWish(new(0f, 1f, -9f), 0f);
        int legs = 0;
        Placed before = ship.PlacedAt(2, frames);
        for (uint tick = 2; tick < 900; tick++)
        {
            if (tick == 400)
                wish = new(default, 0.2f);
            if (tick == 700)
                wish = default;
            if (ShipHelm.Next(ship.Last, tick + ShipHelm.Lead, wish, tick is 400 or 700, limits, frames) is { } leg)
            {
                Assert.Equal(tick + ShipHelm.Lead, leg.Start);
                ship.Add(leg);
                legs++;
                Assert.True(tick is < 250 or (>= 400 and < 640) or >= 700 and < 800, $"news in tick {tick}: {leg}");
            }
            Placed now = ship.PlacedAt(tick, frames);
            Assert.True(MathF.Abs(now.Speed.Y - before.Speed.Y) < limits.Climb / 30f + 1e-3f && MathF.Abs(now.Spin - before.Spin) < limits.Twist / 30f + 1e-3f);
            Assert.True(new Vector2(now.Speed.X - before.Speed.X, now.Speed.Z - before.Speed.Z).Length() < limits.Slower / 30f + 0.02f, $"{before.Speed} {now.Speed} in tick {tick}");
            Assert.True(Vector3.Distance(now.Middle, before.Middle + (now.Speed + before.Speed) / 60f) < 0.002f);
            before = now;
            if (tick == 390)
                Assert.True(Vector3.Distance(now.Speed, now.Out(wish.Speed)) < 1e-3f);
        }
        Assert.Equal((default, 0f), (before.Speed, before.Spin));
        Assert.InRange(legs, 10, 90);
    }

    // --- Who hears of it ------------------------------------------------------------------------

    private static Ship Launch(GatherTests.Session s, Vector3 at, string owner = "ann")
    {
        var floor = LivingTests.Real.PieceOf(LivingTests.Real.Find("wood_floor"))!;
        return s.Server.Launch(Enumerable.Range(-2, 5).Select(z => (floor, new Shared.Building.Place(0, 0, z))), at, 0.3f, owner);
    }

    [Fact]
    public void Everyone_near_knows_where_a_ship_is_and_nobody_far_away()
    {
        var start = new Vector3(0f, 10f, 0f);
        var s = new GatherTests.Session(start, data: LivingTests.Real);
        var ann = s.Join("ann");
        var ship = Launch(s, start + new Vector3(0f, 80f, 0f));
        ship.Steered = tick => new ShipWish(new(0f, MathF.Sin(tick / 200 % 5), -7f), 0.1f * (tick / 150 % 3));
        s.Run(20);
        var ben = s.Join("ben");
        for (int i = 0; i < 400; i++)
        {
            s.Run(1);
            foreach (var c in s.Clients)
                foreach (double back in new[] { 0.0, 3.5, 7.0 })
                    Assert.Equal(s.Server.Frames.At(ship.Id, s.Server.CurrentTick - back), c.Frames.At(ship.Id, s.Server.CurrentTick - back));
        }
        Assert.Equal(0f, ann.LargestShipJump);
        Assert.True(ann.Frames.Ship(ship.Id) is { Mine: true, Hull.Count: 5 } && ben.Frames.Ship(ship.Id) is { Mine: false });
        // The middle of its first cell is what it turns around.
        Assert.Equal((new Vector3(-1.5f, -0.2f, -7.5f), new Vector3(1.5f, 0f, 7.5f)), ben.Frames.Ship(ship.Id)!.Box);
        s.Server.MoveTo(ben.LocalId, start + new Vector3(2500f, 0f, 0f));
        s.Run(10);
        Assert.Null(ben.Frames.Ship(ship.Id));
        Assert.NotNull(ann.Frames.Ship(ship.Id));
        s.Server.MoveTo(ben.LocalId, start);
        s.Run(10);
        Assert.Equal(s.Server.Frames.At(ship.Id, s.Server.CurrentTick), ben.Frames.At(ship.Id, s.Server.CurrentTick));
    }

    [Fact]
    public void News_of_many_ships_fits_into_small_packets_and_one_that_flies_straight_is_silent()
    {
        var start = new Vector3(0f, 10f, 0f);
        var s = new GatherTests.Session(start, data: LivingTests.Real);
        var ann = s.Join("ann");
        for (int i = 0; i < 40; i++)
            Launch(s, start + new Vector3(i * 10f - 200f, 80f, 0f)).Steered = tick => new ShipWish(new(0f, 0f, -5f), tick < 300 ? 0.2f : 0f);
        s.Run(250);
        Assert.Equal(40, ann.Frames.Ships.Count);
        s.Run(450);
        long before = ann.BytesReceived;
        s.Run(60);
        long quiet = ann.BytesReceived - before;
        Assert.True(quiet < 60 * 60, $"{quiet} bytes in two seconds");
        foreach (var ship in s.Server.Ships.Values)
            Assert.Equal(s.Server.Frames.At(ship.Id, s.Server.CurrentTick), ann.Frames.At(ship.Id, s.Server.CurrentTick));
    }
}
