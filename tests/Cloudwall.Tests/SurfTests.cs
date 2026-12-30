using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

public sealed class SurfTests
{
    /// <summary>Land whose height depends only on how far along Z one is. A wall may stand across it.</summary>
    private sealed class Hill(Func<float, float> height, float wall = float.NegativeInfinity, float water = float.NaN, bool snow = false) : ICollisionWorld
    {
        public float HeightAt(float z) => height(z);

        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
        {
            hit = default;
            Vector3 to = feet + motion;
            if (feet.Z >= wall && to.Z < wall)
            {
                hit = new SweepHit { Travel = motion * ((wall - feet.Z) / motion.Z), Normal = Vector3.UnitZ };
                return true;
            }
            if (feet.Y >= height(feet.Z) - 0.002f && to.Y >= height(to.Z) || motion.Y > 0f && to.Y >= height(to.Z))
                return false;
            float share = 0f;
            // Like the physics, it lets things sink in a little.
            const float slack = 0.002f;
            for (float t = 0.02f; t <= 1f && (feet + motion * t) is var p && p.Y >= height(p.Z) - slack; t += 0.02f)
                share = t;
            Vector3 at = feet + motion * share;
            float slope = (height(at.Z + 0.01f) - height(at.Z - 0.01f)) / 0.02f;
            if (share == 0f && motion.Y > -slope * -motion.Z - 1e-4f)
                return false;
            hit = new SweepHit { Travel = motion * share, Normal = Vector3.Normalize(new Vector3(0f, 1f, -slope)) };
            return true;
        }

        public float WaterAt(Vector3 feet, out Vector3 flow)
        {
            flow = default;
            return water;
        }

        public bool OnSnow(Vector3 feet) => snow;
    }

    private static uint _sequence;

    private static MoveState Start(Hill world, float speed = 4f) => new()
    {
        Position = new Vector3(0f, world.HeightAt(0f), 0f), Velocity = new Vector3(0f, 0f, -speed), Guard = Guard.Shield, Flags = MoveFlags.Grounded, Stamina = Locomotion.MaxStamina,
    };

    private static void Step(ref MoveState s, Hill world, Buttons buttons = Buttons.None, float forward = 0f, float side = 0f) =>
        Locomotion.Step(ref s, PlayerInput.Create(++_sequence, side, forward, 0f, buttons), world, new FrameTable(), _sequence);

    private static MoveState OnShield(Hill world)
    {
        var s = Start(world);
        Step(ref s, world, Buttons.Guard, 1f);
        Step(ref s, world, Buttons.Guard | Buttons.Jump, 1f);
        Assert.True(s.Surfing);
        return s;
    }

    [Fact]
    public void Jumping_with_a_raised_shield_slides_down_a_hill_and_out_on_the_flat()
    {
        var world = new Hill(z => z > -60f ? z * 0.4f : -24f);
        var s = OnShield(world);
        float best = 0f;
        int stopped = 0;
        for (int i = 0; i < 900 && stopped == 0; i++)
        {
            Step(ref s, world);
            best = MathF.Max(best, -s.Velocity.Z);
            Assert.True(s.Position.Y >= world.HeightAt(s.Position.Z) - 0.05f, $"below the ground at {s.Position}");
            if (!s.Surfing)
                stopped = i;
        }
        Assert.InRange(best, 11f, Locomotion.SurfMost);
        Assert.True(stopped > 0, "never comes to a stop");
        Assert.InRange(s.Position.Z, -140f, -80f);
        Assert.True(s.Grounded);
        Assert.Equal(0, s.Down);
    }

    [Fact]
    public void Without_a_shield_or_from_standing_still_a_jump_stays_a_jump()
    {
        var world = new Hill(z => z * 0.4f);
        var s = Start(world) with { Guard = Guard.Weapon };
        Step(ref s, world, Buttons.Guard | Buttons.Jump, 1f);
        Assert.False(s.Surfing);
        Assert.True(s.Velocity.Y > 0f);
        s = Start(world, 0f);
        Step(ref s, world, Buttons.Guard | Buttons.Jump);
        Assert.False(s.Surfing);
        s = Start(world);
        Step(ref s, world, Buttons.Jump, 1f);
        Assert.False(s.Surfing);
    }

    [Fact]
    public void It_ends_with_the_shield_the_let_go_button_a_blow_or_water()
    {
        var world = new Hill(z => z * 0.4f);
        var s = OnShield(world);
        s.Guard = Guard.None;
        Step(ref s, world);
        Assert.False(s.Surfing);
        s = OnShield(world);
        Step(ref s, world, Buttons.Drop);
        Assert.False(s.Surfing);
        s = OnShield(world);
        s.Knock(new Vector3(3f, 3f, 0f), 20);
        Assert.False(s.Surfing);
        s = OnShield(world);
        s.Daze(10);
        Assert.False(s.Surfing);
        var lake = new Hill(z => z * 0.4f, water: -6f);
        s = OnShield(lake);
        for (int i = 0; i < 200 && s.Surfing; i++)
            Step(ref s, lake);
        Assert.False(s.Surfing);
        Assert.InRange(s.Position.Y, -9f, -6f);
    }

    [Theory]
    [InlineData(Buttons.Attack)]
    [InlineData(Buttons.Thrust)]
    [InlineData(Buttons.Overhead)]
    public void Any_strike_ends_it_and_nobody_gets_onto_a_shield_in_the_middle_of_one(Buttons strike)
    {
        var world = new Hill(z => z * 0.4f);
        var s = OnShield(world);
        Step(ref s, world, strike);
        Assert.False(s.Surfing);
        s = Start(world);
        s.Windup = 5;
        Step(ref s, world, Buttons.Guard | Buttons.Jump, 1f);
        Assert.False(s.Surfing);
    }

    [Fact]
    public void A_wall_at_full_speed_throws_them_down()
    {
        var world = new Hill(z => MathF.Max(-20f, z * 0.45f), wall: -50f);
        var s = OnShield(world);
        bool fell = false;
        for (int i = 0; i < 300 && s.Surfing; i++)
        {
            Step(ref s, world);
            fell |= s.Down > 0;
        }
        Assert.False(s.Surfing);
        Assert.True(fell);
        Assert.True(s.Position.Z >= -50.1f);
    }

    [Fact]
    public void Leaning_turns_leaning_back_brakes_and_snow_is_faster()
    {
        var world = new Hill(z => z * 0.3f);
        MoveState free = OnShield(world), left = free, brakes = free;
        for (int i = 0; i < 90; i++)
        {
            Step(ref free, world);
            Step(ref left, world, side: -1f);
            Step(ref brakes, world, forward: -1f);
        }
        Assert.True(left.Position.X < -5f, $"{left.Position}");
        Assert.InRange(free.Position.X, -0.1f, 0.1f);
        Assert.False(brakes.Surfing && brakes.Position.Z < free.Position.Z * 0.5f);
        var snow = new Hill(z => z * 0.3f, snow: true);
        var fast = OnShield(snow);
        for (int i = 0; i < 90; i++)
            Step(ref fast, snow);
        Assert.True(fast.Velocity.Z < free.Velocity.Z - 1f, $"{fast.Velocity.Z} and {free.Velocity.Z}");
    }

    [Fact]
    public void A_ramp_throws_them_into_the_air_and_they_land_on_the_shield()
    {
        // Down, up a short ramp, and down again behind it
        static float Height(float z) => z > -40f ? z * 0.45f : z > -48f ? -18f + (-40f - z) * 0.4f : -17f + (z + 48f) * 0.4f;
        var world = new Hill(z => MathF.Max(Height(z), -60f));
        var s = OnShield(world);
        int flew = 0, most = 0;
        for (int i = 0; i < 300 && s.Position.Z > -90f; i++)
        {
            Step(ref s, world);
            flew = s.Grounded ? 0 : flew + 1;
            most = Math.Max(most, flew);
        }
        Assert.True(most > 15, $"{most} ticks in the air");
        Assert.True(s.Surfing, $"fell off at {s.Position}");
    }

    [Fact]
    public void Hopping_along_on_the_flat_is_no_free_sprint()
    {
        var world = new Hill(_ => 0f);
        var s = Start(world, Locomotion.SprintSpeed);
        int i = 0;
        for (; i < 900 && s.Stamina > 0; i++)
            Step(ref s, world, i % 2 == 0 ? Buttons.Guard | Buttons.Jump : Buttons.Guard, 1f);
        Assert.InRange(i, 100, 600);
        Assert.InRange(-s.Position.Z / (i * SimConfig.TickDelta), 3f, Locomotion.SprintSpeed);
    }

    [Theory]
    [InlineData(Hex.Rooted)]
    [InlineData(Hex.Slowed)]
    [InlineData(Hex.Frozen)]
    public void Hexes_that_hold_people_hold_them_on_a_shield_too(Hex hex)
    {
        var world = new Hill(z => z * 0.4f);
        var s = OnShield(world);
        for (int i = 0; i < 60; i++)
            Step(ref s, world);
        Assert.True(s.Surfing);
        (s.Hex, s.HexFor) = (hex, 90);
        for (int i = 0; i < 40; i++)
            Step(ref s, world, Buttons.Guard);
        Assert.False(s.Surfing);
        Assert.InRange(new Vector2(s.Velocity.X, s.Velocity.Z).Length(), 0f, 0.1f);
    }

    [Fact]
    public void A_glider_opens_high_up_but_a_jump_close_to_the_ground_is_the_next_hop()
    {
        var world = new Hill(z => z > -20f ? 0f : -40f);
        var s = OnShield(world) with { Glider = 60 };
        for (int i = 0; i < 60 && !s.Grounded; i++)
            Step(ref s, world, s.Velocity.Y < -4.5f && !s.Has(MoveFlags.JumpHeld) ? Buttons.Jump : Buttons.None);
        Step(ref s, world);
        Assert.True(s is { Surfing: true, Grounded: false, Velocity.Y: > 3f }, $"{s.Flags} {s.Velocity}");
        for (int i = 0; i < 200 && s.Position.Y > -8f; i++)
            Step(ref s, world, s.Grounded && i % 2 == 0 ? Buttons.Jump : Buttons.None);
        Step(ref s, world, Buttons.Jump);
        Assert.True(s is { Surfing: false, Gliding: true }, $"{s.Flags} at {s.Position}");
    }

    [Fact]
    public void Others_see_it_and_it_survives_the_way_to_the_client()
    {
        var s = new MoveState { Flags = MoveFlags.Surfing | MoveFlags.Grounded };
        Assert.Equal(MoveFlags.Surfing | MoveFlags.Grounded, MoveState.FromSeen(s.Seen));
        var w = new PacketWriter();
        s.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(s.Flags, MoveState.Read(ref r).Flags);
        s.Calm();
        Assert.False(s.Surfing);
    }

    [Fact]
    public void On_a_server_it_wears_the_shield_and_others_see_it()
    {
        var s = new GatherTests.Session(CombatTests.Field, data: LivingTests.Real) { Predicts = true };
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        ann.GiveItem(LivingTests.Real.Find("wooden_shield")!.Index, 1);
        s.Run(20);
        ann.Wear(ann.Pack.Slots.ToList().FindIndex(i => !i.Empty));
        s.Run(20);
        int arm = ann.Pack.SlotFor(WornOn.Arm), worn = ann.Pack.All[arm].Wear;
        bool seen = false;
        int slid = 0;
        for (int round = 0; round < 3; round++)
            for (int i = 0; i < 150; i++)
            {
                s.Control = c => c != ann ? default : (0f, 1f, 0f, ann.Predicted.Surfing || i > 60 ? Buttons.None : i > 15 ? Buttons.Guard | Buttons.Jump : i > 10 ? Buttons.Guard : Buttons.None);
                s.Run(1);
                slid += ann.Predicted.Surfing && ann.Predicted.Grounded ? 1 : 0;
                seen |= ben.Entities.Values.Any(e => (MoveState.FromSeen(e.Sample(ben.ViewTick(s.Now)).Flags) & MoveFlags.Surfing) != 0);
            }
        Assert.True(slid > 90, $"slid for {slid} ticks");
        Assert.True(seen);
        Assert.InRange(ann.Pack.All[arm].Wear - worn, 1, 6);
        Assert.Equal(0f, ann.LargestCorrection, 1);
    }
}
