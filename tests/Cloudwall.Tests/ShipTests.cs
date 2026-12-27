using System.Numerics;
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
}
