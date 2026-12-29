using System.Numerics;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Solid boxes, with the character treated as an upright box. Optionally flooded.</summary>
internal sealed class BoxCollision(params (Vector3 Min, Vector3 Max)[] boxes) : ICollisionWorld
{
    public float Water = float.NaN;
    public Vector3 Flow;
    /// <summary>The only place where a hook holds on.</summary>
    public Vector3? Hooks;
    public ushort HookFrame;

    public bool Hook(Vector3 from, Vector3 to, out Vector3 at, out ushort frame)
    {
        (at, frame) = (Hooks ?? to, HookFrame);
        return Hooks is { } h && Vector3.Distance(from, h) <= Vector3.Distance(from, to) && Vector3.Distance(from + Vector3.Normalize(to - from) * Vector3.Distance(from, h), h) < 0.5f;
    }

    public bool HookHolds(Vector3 at) => Hooks != null;

    public float WaterAt(Vector3 feet, out Vector3 flow)
    {
        flow = Flow;
        return Water;
    }

    public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        const float r = Locomotion.CapsuleRadius, gap = 0.001f;
        float first = float.MaxValue;
        hit = default;
        foreach (var (min, max) in boxes)
        {
            Vector3 lo = min - new Vector3(r, Locomotion.CapsuleHeight, r), hi = max + new Vector3(r, 0, r);
            float enter = float.MinValue, leave = float.MaxValue;
            Vector3 normal = default;
            bool apart = false;
            for (int axis = 0; axis < 3; axis++)
            {
                float p = feet[axis], m = motion[axis];
                if (MathF.Abs(m) < 1e-9f)
                {
                    apart |= p <= lo[axis] || p >= hi[axis];
                    continue;
                }
                float a = ((m > 0 ? lo[axis] : hi[axis]) - p) / m, b = ((m > 0 ? hi[axis] : lo[axis]) - p) / m;
                if (a > enter)
                {
                    enter = a;
                    normal = default;
                    normal[axis] = -MathF.Sign(m);
                }
                leave = MathF.Min(leave, b);
            }
            if (apart || enter > leave || leave <= 0f || enter > 1f || enter < -0.05f || enter >= first)
                continue;
            first = enter;
            float length = motion.Length();
            hit = new SweepHit { Travel = motion * MathF.Max(0f, enter - gap / length), Normal = normal };
        }
        return first < float.MaxValue;
    }
}

public class MovementTests
{
    private static readonly (Vector3, Vector3) Floor = (new(-200, -1, -200), new(200, 0, 200));
    /// <summary>A plateau whose face is at z = -5.</summary>
    private static (Vector3, Vector3) Plateau(float height) => (new(-50, 0, -100), new(50, height, -5));

    private static void Run(ref MoveState s, ICollisionWorld world, int ticks, float x, float y, Buttons buttons = Buttons.None, Func<MoveState, bool>? until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, x, y, 0, buttons), world, new FrameTable(), i);
            if (until?.Invoke(s) == true)
                return;
        }
    }

    private static MoveState OnWall(ICollisionWorld world)
    {
        var s = new MoveState { Position = new Vector3(0, 0.01f, -3) };
        Run(ref s, world, 60, 0, 1);
        Assert.False(s.Climbing);
        Run(ref s, world, 40, 0, 1, Buttons.Jump, m => m.Climbing);
        Assert.True(s.Climbing);
        return s;
    }

    [Fact]
    public void Jumping_at_a_wall_and_holding_forward_climbs_to_the_top()
    {
        var world = new BoxCollision(Floor, Plateau(12));
        var s = OnWall(world);
        Run(ref s, world, 600, 0, 1, until: m => m.Grounded);
        Assert.True(s.Grounded);
        Assert.Equal(12f, s.Position.Y, 0.1f);
        Assert.True(s.Position.Z < -5f);
    }

    [Fact]
    public void Whoever_gets_their_hands_onto_a_ledge_is_up_there_soon()
    {
        var world = new BoxCollision(Floor, Plateau(12));
        var s = OnWall(world);
        float below = 0f;
        int reached = 0, up = 0;
        for (int i = 0; i < 600 && !s.Grounded; i++)
        {
            Run(ref s, world, 1, 0, 1);
            if (12f - s.Position.Y > Locomotion.VaultReach + 0.1f)
            {
                (below, reached) = (s.Velocity.Y, i);
                Assert.Null(Locomotion.LedgeOver(s.Position, s.Facing, Locomotion.VaultReach, world));
            }
            up = i;
        }
        Assert.Equal(Locomotion.ClimbSpeed, below, 0.05f);
        Assert.InRange(up - reached, 5, 30);
        Assert.True(s.Grounded && s.Position.Y > 11.9f);
    }

    [Fact]
    public void Whoever_climbs_a_mast_gets_to_stand_on_it_if_they_stop_there()
    {
        var world = new BoxCollision(Floor, (new(-0.2f, 0, -5.4f), new(0.2f, 12, -5)));
        var s = OnWall(world);
        Run(ref s, world, 600, 0, 1, until: m => !m.Climbing);
        Run(ref s, world, 40, 0, 0);
        Assert.True(s.Grounded);
        Assert.Equal(12f, s.Position.Y, 0.05f);
    }

    [Fact]
    public void Nobody_pulls_themselves_up_where_there_is_no_room_or_without_wanting_to()
    {
        // A roof right above the edge
        var world = new BoxCollision(Floor, Plateau(12), (new(-50, 12.6f, -100), new(50, 13f, -5)));
        var s = OnWall(world);
        Run(ref s, world, 600, 0, 1, until: m => m.Position.Y > 10.6f);
        Assert.Null(Locomotion.LedgeOver(s.Position, s.Facing, Locomotion.VaultReach, world));

        var free = new BoxCollision(Floor, Plateau(12));
        s = OnWall(free);
        Run(ref s, free, 600, 0, 1, until: m => m.Position.Y > 10.6f);
        Assert.Equal(12f - s.Position.Y, Locomotion.LedgeOver(s.Position, s.Facing, Locomotion.VaultReach, free)!.Value, 0.02f);
        float at = s.Position.Y;
        Run(ref s, free, 30, 0, 0);
        Assert.True(s.Climbing);
        Assert.Equal(at, s.Position.Y, 0.01f);
    }

    [Fact]
    public void Pushing_almost_straight_at_a_wall_from_rest_still_slides_along_it()
    {
        var world = new BoxCollision(Floor, Plateau(12));
        var s = new MoveState { Position = new Vector3(0, 0.01f, -5 + Locomotion.CapsuleRadius + 0.002f) };
        Run(ref s, world, 5, 0, 0);
        Run(ref s, world, 60, 0.1f, 1);
        Assert.InRange(s.Position.X, 0.3f, 2f);
        // Straight at it, nothing moves.
        float x = s.Position.X;
        Run(ref s, world, 30, 0, 0);
        x = s.Position.X;
        Run(ref s, world, 60, 0, 1);
        Assert.Equal(x, s.Position.X, 3);
    }

    [Fact]
    public void A_full_stamina_bar_climbs_about_25_meters_then_falls()
    {
        var world = new BoxCollision(Floor, Plateau(60));
        var s = OnWall(world);
        float highest = 0;
        Run(ref s, world, 900, 0, 1, until: m =>
        {
            highest = MathF.Max(highest, m.Position.Y);
            return m.Grounded;
        });
        Assert.True(s.Grounded && s.Has(MoveFlags.Exhausted));
        Assert.InRange(highest, 22f, 29f);
    }

    [Fact]
    public void Climbers_can_let_go_jump_off_and_leap_up()
    {
        var world = new BoxCollision(Floor, Plateau(30));
        var start = OnWall(world);
        Run(ref start, world, 90, 0, 1);

        var s = start;
        Run(ref s, world, 1, 0, 0, Buttons.Drop);
        Assert.False(s.Climbing);

        s = start;
        Run(ref s, world, 10, 0, 0, Buttons.Jump);
        Assert.False(s.Climbing);
        Assert.True(s.Position.Z > start.Position.Z + 0.5f);

        s = start;
        Run(ref s, world, 20, 0, 1, Buttons.Jump);
        Assert.True(s.Position.Y > start.Position.Y + 0.9f);
        Assert.True(s.Stamina < start.Stamina - 250);
        Run(ref s, world, 20, 0, 1);
        Assert.True(s.Climbing);
    }

    [Fact]
    public void Low_obstacles_are_not_climbed()
    {
        var world = new BoxCollision(Floor, Plateau(0.8f));
        var s = new MoveState { Position = new Vector3(0, 0.01f, -3) };
        bool climbed = false;
        for (int i = 0; i < 90; i++)
        {
            Run(ref s, world, 1, 0, 1, i % 30 == 25 && s.Position.Y < 0.5f ? Buttons.Jump : Buttons.None);
            climbed |= s.Climbing;
        }
        Assert.False(climbed);
        Assert.Equal(0.8f, s.Position.Y, 0.1f);
    }

    [Fact]
    public void Sprinting_lasts_ten_seconds_and_comes_back()
    {
        var world = new BoxCollision(Floor);
        var s = new MoveState { Position = new Vector3(0, 0.01f, 190) };
        Run(ref s, world, 10, 0, 0);
        int ticks = 0;
        while (!s.Has(MoveFlags.Exhausted) && ticks++ < 1000)
            Run(ref s, world, 1, 0, 1, Buttons.Sprint);
        Assert.InRange(ticks, 290, 310);
        Run(ref s, world, 10, 0, 1, Buttons.Sprint);
        Assert.False(s.Has(MoveFlags.Sprinting));
        Run(ref s, world, 130, 0, 0);
        Assert.Equal(Locomotion.MaxStamina, s.Stamina);
        Assert.False(s.Has(MoveFlags.Exhausted));
    }

    [Fact]
    public void Swimmers_float_drift_and_tire()
    {
        var world = new BoxCollision(Floor) { Water = 6f, Flow = new Vector3(0.9f, 0, 0) };
        var s = new MoveState { Position = new Vector3(0, 9f, 0) };
        Run(ref s, world, 150, 0, 0);
        Assert.True(s.Swimming);
        Assert.Equal(6f - 1.35f, s.Position.Y, 0.1f);
        Assert.InRange(s.Velocity.X, 0.8f, 1f);
        Run(ref s, world, 700, 0, 1, until: m => m.Stamina == 0);
        Assert.Equal(0, s.Stamina);
    }

    [Fact]
    public void Swimmers_walk_out_on_a_beach_and_wade_without_flickering()
    {
        // Steps rising out of the water, each low enough to walk up.
        var steps = Enumerable.Range(0, 20).Select(i => (new Vector3(-50, -1, -60), new Vector3(50, i * 0.3f, -5f - i * 1.5f)));
        var world = new BoxCollision([Floor, .. steps]) { Water = 3f };
        var s = new MoveState { Position = new Vector3(0, 2f, 0) };
        Run(ref s, world, 30, 0, 0);
        Assert.True(s.Swimming);
        int changes = 0;
        bool was = true;
        Run(ref s, world, 600, 0, 1, until: m =>
        {
            changes += m.Swimming != was ? 1 : 0;
            was = m.Swimming;
            return m.Grounded && m.Position.Y > 3.2f;
        });
        Assert.True(s.Position.Y > 3.2f, $"stopped at {s.Position} {s.Flags}");
        Assert.InRange(changes, 1, 3);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(8, false)]
    public void A_jump_just_after_walking_off_an_edge_still_works(int late, bool jumps)
    {
        var world = new BoxCollision(Floor, (new(-5, 0, -5), new(5, 3, 5)));
        var s = new MoveState { Position = new Vector3(0, 3.01f, 0) };
        Run(ref s, world, 200, 0, 1, until: m => m.AirTicks == late && m.Position.Z < -5);
        Assert.False(s.Grounded);
        float highest = 0;
        // Pressing again in the air must not jump a second time.
        for (int i = 0; i < 40; i++)
        {
            Run(ref s, world, 1, 0, 1, i % 2 == 0 ? Buttons.Jump : Buttons.None);
            if (i < 12) highest = MathF.Max(highest, s.Position.Y);
            else Assert.True(s.Position.Y <= highest + 0.1f);
        }
        Assert.Equal(jumps, highest > 3.5f);
        Assert.True(highest < 4.6f, $"reached {highest}");
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(8, false)]
    public void A_jump_pressed_just_before_landing_still_works(int early, bool jumps)
    {
        var world = new BoxCollision(Floor);
        var start = new MoveState { Position = new Vector3(0, 2, 0), AirTicks = 255 };
        var s = start;
        int fall = 0;
        Run(ref s, world, 60, 0, 0, until: m => { fall++; return m.Grounded; });
        s = start;
        Run(ref s, world, fall - early, 0, 0);
        Run(ref s, world, 1, 0, 0, Buttons.Jump);
        float highest = 0;
        Run(ref s, world, early + 1, 0, 0);
        Run(ref s, world, 10, 0, 0, until: m => { highest = MathF.Max(highest, m.Position.Y); return false; });
        Assert.Equal(jumps, highest > 0.5f);
    }

    [Fact]
    public void Hopping_along_does_not_make_sprinting_free()
    {
        var world = new BoxCollision((new(-20, -1, -2000), new(20, 0, 20)));
        var s = new MoveState { Position = new Vector3(0, 0.01f, 0) };
        Run(ref s, world, 10, 0, 0);
        int ticks = 0;
        for (; ticks < 900 && !s.Has(MoveFlags.Exhausted); ticks++)
            Run(ref s, world, 1, 0, 1, s.Grounded && !s.Has(MoveFlags.JumpHeld) ? Buttons.Sprint | Buttons.Jump : Buttons.Sprint);
        Assert.InRange(ticks, 290, 330);
    }

    [Fact]
    public void Bouncing_between_two_walls_gains_no_more_than_climbing()
    {
        // Two walls 1.7 m apart
        var world = new BoxCollision(Floor, (new(-50, 0, -100), new(50, 200, -5)), (new(-50, 0, -3.3f), new(50, 200, 90)));
        var s = new MoveState { Position = new Vector3(0, 0.01f, -4.2f) };
        float highest = 0, y = 1;
        for (int i = 0; i < 1800; i++)
        {
            if (s.Climbing)
                y = s.Facing is > 1.5f or < -1.5f ? 1 : -1;
            // Climbers face the wall they hold, so push toward the opposite one and jump off without going forward.
            Run(ref s, world, 1, 0, s.Climbing ? 0 : y, i % 2 == 0 ? Buttons.Jump : Buttons.None);
            highest = MathF.Max(highest, s.Position.Y);
        }
        Assert.InRange(highest, 1f, 29f);
    }

    [Fact]
    public void Swimmers_cannot_climb_the_air_above_the_water()
    {
        var world = new BoxCollision(Floor, Plateau(40)) { Water = 6f };
        var s = new MoveState { Position = new Vector3(0, 4.6f, -4) };
        float highest = 0;
        Run(ref s, world, 400, 0, 1, Buttons.Drop, until: m =>
        {
            highest = MathF.Max(highest, m.Position.Y);
            return false;
        });
        Assert.True(highest < 6.5f, $"rose to {highest:0.0} m, water is at 6 m");
    }
}
