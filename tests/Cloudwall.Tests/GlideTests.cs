using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using static Cloudwall.Tests.GatherTests;

namespace Cloudwall.Tests;

public sealed class GlideTests
{
    private static readonly FlatCollision Floor = new();

    private static MoveState Aloft(float height, byte glider = 60) => new() { Position = new(0f, height, 0f), Glider = glider, AirTicks = byte.MaxValue };

    /// <summary>Plays some ticks. The button is pressed in the first one if wanted.</summary>
    private static int Fly(ref MoveState s, int ticks, float x = 0f, float y = 0f, bool press = false, FrameTable? frames = null, Func<MoveState, bool>? until = null, float yaw = 0f)
    {
        frames ??= new FrameTable();
        for (int i = 0; i < ticks; i++)
        {
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, x, y, yaw, press && i == 0 ? Buttons.Jump : Buttons.None), Floor, frames, i);
            if (until?.Invoke(s) == true)
                return i + 1;
        }
        return ticks;
    }

    [Fact]
    public void A_glider_flies_six_meters_for_each_one_it_sinks()
    {
        var s = Aloft(100f);
        Fly(ref s, 60, press: true);
        Assert.True(s.Gliding);
        Vector3 from = s.Position;
        Fly(ref s, 300);
        Vector3 way = s.Position - from;
        Assert.InRange(-way.Z / -way.Y, 5.9f, 6.1f);
        Assert.InRange(-way.Z, 89f, 91f);
        // Leaning forward is faster but steeper, and leaning back slower without staying up longer.
        from = s.Position;
        Fly(ref s, 150, y: 1f);
        Assert.InRange((from - s.Position).Z / (from - s.Position).Y, 4f, 5.5f);
        from = s.Position;
        Fly(ref s, 150, y: -1f);
        Assert.InRange((from - s.Position).Z / (from - s.Position).Y, 3.5f, 5f);
    }

    [Fact]
    public void A_heavy_pack_makes_it_sink_faster_and_a_better_glider_slower()
    {
        float Sunk(byte glider, byte slow)
        {
            var s = Aloft(100f, glider) with { Slow = slow };
            Fly(ref s, 60, press: true);
            float from = s.Position.Y;
            Fly(ref s, 150);
            return from - s.Position.Y;
        }
        float usual = Sunk(60, 0);
        Assert.Equal(usual * 2f, Sunk(60, 50), 0.1f);
        Assert.Equal(usual * 0.75f, Sunk(80, 0), 0.1f);
    }

    [Fact]
    public void Opening_it_stops_even_a_long_fall_and_it_lands_softly()
    {
        var s = Aloft(400f);
        Fly(ref s, 120);
        Assert.Equal(-Locomotion.MaxFallSpeed, s.Velocity.Y);
        float from = s.Position.Y;
        Fly(ref s, 75, press: true);
        Assert.Equal(-1.5f, s.Velocity.Y, 0.01f);
        Assert.InRange(from - s.Position.Y, 30f, 70f);
        float fastest = 0f;
        s.Stamina = Locomotion.MaxStamina;
        s.Position.Y = 20f;
        Fly(ref s, 900, until: m =>
        {
            fastest = m.Grounded ? fastest : MathF.Min(fastest, m.Velocity.Y);
            return m.Grounded;
        });
        Assert.True(s.Grounded && !s.Gliding && fastest > -2f);
    }

    [Fact]
    public void It_lasts_for_fifty_seconds_and_then_folds()
    {
        var s = Aloft(500f);
        Fly(ref s, 1, press: true);
        int ticks = Fly(ref s, 3000, until: m => !m.Gliding);
        Assert.InRange(ticks / 30f, 48f, 52f);
        // Nor does it open again
        Fly(ref s, 5, press: true);
        Assert.False(s.Gliding);
    }

    [Fact]
    public void It_only_opens_in_the_air_with_a_glider_and_folds_when_pressed_again()
    {
        var s = Aloft(50f, glider: 0);
        Fly(ref s, 3, press: true);
        Assert.False(s.Gliding);
        s = Aloft(50f);
        Fly(ref s, 3, press: true);
        Assert.True(s.Gliding);
        Fly(ref s, 3, press: true);
        Assert.False(s.Gliding);
        // Close to the ground a press is a jump right after landing.
        s = Aloft(0.6f) with { Velocity = new(0f, -5f, 0f) };
        Fly(ref s, 1, press: true);
        Assert.False(s.Gliding);
        Fly(ref s, 6, until: m => m.Velocity.Y > 0f);
        Assert.True(s.Velocity.Y > 0f);
        // Nobody opens one with a log on their shoulder.
        s = Aloft(50f) with { Burden = Burden.Shoulder };
        Fly(ref s, 3, press: true);
        Assert.False(s.Gliding);
        // Whoever is knocked down lets go of it.
        s = Aloft(50f);
        Fly(ref s, 3, press: true);
        s.Knock(new Vector3(3f, 0f, 0f), 20);
        Fly(ref s, 2);
        Assert.False(s.Gliding);
    }

    [Fact]
    public void Others_see_someone_gliding_and_nothing_else()
    {
        foreach (var flags in new[] { MoveFlags.Gliding, MoveFlags.Climbing, MoveFlags.Swimming, MoveFlags.Dodging, MoveFlags.Staggered, MoveFlags.Down })
            Assert.Equal(flags, MoveState.FromSeen(new MoveState { Flags = flags }.Seen));
    }

    private static MovingFrame Island(float wind) => new(3, new(0f, 40f, 0f), new(0.7f, 0f, 0f), 0, 60f, 60f, wind + 30f, 1, new Vector3(20f, 5f, 0f), wind);

    [Fact]
    public void The_wind_lifts_to_its_top_and_no_further_and_only_gliders()
    {
        var frames = new FrameTable();
        frames.Set(Island(50f));
        var s = new MoveState { Frame = 3, Position = new(20f, 7f, 0f), Glider = 60, AirTicks = byte.MaxValue };
        Fly(ref s, 5, frames: frames);
        Assert.True(s.Velocity.Y < 0f);
        s = new MoveState { Frame = 3, Position = new(20f, 7f, 0f), Glider = 60, AirTicks = byte.MaxValue };
        Fly(ref s, 900, press: true, frames: frames);
        Assert.Equal((3, true, Locomotion.MaxStamina), (s.Frame, s.Gliding, s.Stamina));
        Assert.InRange(s.Position.Y, 53f, 55f);
        Assert.InRange(new Vector2(s.Position.X - 20f, s.Position.Z).Length(), 0f, 0.5f);
        // Leaning forward leaves it, on the way to anywhere.
        Fly(ref s, 60, y: 1f, frames: frames);
        Fly(ref s, 120, frames: frames);
        Assert.InRange(s.Velocity.Y, -1.6f, -1.4f);
        Assert.InRange(-s.Position.Z, 30f, 60f);
    }

    [Fact]
    public void Each_flight_wears_it_out_and_it_never_breaks_in_the_air()
    {
        var start = GatherTests.Land.Starts[0];
        var data = LivingTests.Real;
        var glider = data.Find("glider")!;
        var s = new Session(new Vector3(start.X, GatherTests.Land.HeightAt((int)start.X, (int)start.Z) + 0.1f, start.Z), data: data);
        var ann = s.Join("Ann");
        ann.GiveItem(glider.Index, 1);
        s.Run(10);
        bool flew = false;
        for (int flight = 0; flight < 2; flight++)
        {
            s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 11f, 0f));
            s.Run(8);
            int t = 0;
            s.Control = _ => (0f, 0f, 0f, t++ == 0 ? Buttons.Jump : Buttons.None);
            s.Run(10);
            flew |= ann.Predicted.Gliding;
            Assert.True(ann.Predicted.Gliding);
            // Nobody can let go of it on the way down.
            ann.DropItem(0, 1);
            s.Run(600);
            Assert.False(ann.Predicted.Gliding);
            Assert.Equal(flight + 1, ann.Pack.Slots[0].Wear);
        }
        Assert.True(flew);
    }

    [Fact]
    public void One_on_its_last_flight_can_be_folded_and_opened_again_until_it_has_landed()
    {
        var glider = LivingTests.Real.Find("glider")!;
        var s = Meadow();
        var ann = s.Join("Ann");
        ann.GiveItem(glider.Index, 1);
        s.Run(10);
        for (int i = 1; i < glider.Uses; i++)
            s.Server.PackOf(ann.LocalId).Use(0);
        s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 60f, 0f));
        s.Run(10);
        for (int press = 0; press < 5; press++)
        {
            int t = 0;
            s.Control = _ => (0f, 0f, 0f, t++ == 0 ? Buttons.Jump : Buttons.None);
            s.Run(12);
            Assert.Equal(press % 2 == 0, ann.Predicted.Gliding);
        }
        Assert.Equal(1, ann.Pack.CountOf(glider.Index));
        s.Run(1500);
        Assert.True(ann.Predicted.Grounded);
        Assert.Equal(0, ann.Pack.CountOf(glider.Index));
    }

    [Fact]
    public void A_hiccup_does_not_fold_it_while_the_button_is_held()
    {
        var s = Meadow();
        var ann = s.Join("Ann");
        ann.GiveItem(LivingTests.Real.Find("glider")!.Index, 1);
        s.Run(10);
        s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 60f, 0f));
        s.Run(10);
        s.Control = _ => (0f, 0f, 0f, Buttons.Jump);
        s.Run(12);
        Assert.True(ann.Predicted.Gliding);
        s.Silent = ann;
        s.Run(40);
        s.Silent = null;
        s.Run(20);
        Assert.True(ann.Predicted.Gliding);
    }

    [Fact]
    public void Whoever_leaves_in_flight_lands_unharmed_wherever_it_takes_them()
    {
        var s = Meadow();
        var ben = s.Join("Ben");
        var ann = s.Join("Ann");
        ann.GiveItem(LivingTests.Real.Find("glider")!.Index, 1);
        s.Run(10);
        s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 40f, 0f));
        s.Run(10);
        int t = 0;
        s.Control = _ => (0f, 0f, 0f, t++ < 2 ? Buttons.Jump : Buttons.None);
        s.Run(12);
        Assert.True(ann.Predicted.Gliding);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(40);
        Assert.Equal(Slumber.Asleep, ben.Entities.Values.Single(e => e.Slumber != Slumber.Awake).Slumber);
        ann = s.Join("Ann");
        s.Run(20);
        Assert.Equal(100, ann.Vitals!.Value.Health);
        Assert.Equal(1, ann.Pack.CountOf(LivingTests.Real.Find("glider")!.Index));
    }

    /// <summary>Somewhere flat, and away from where newcomers are safe.</summary>
    private static Session Meadow() => new(CombatTests.Field, data: LivingTests.Real);
}
