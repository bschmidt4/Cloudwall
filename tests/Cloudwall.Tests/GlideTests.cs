using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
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
    public void Leaning_forward_now_and_then_costs_as_much_as_it_gains()
    {
        for (int every = 2; every <= 6; every++)
        {
            var s = Aloft(200f);
            Fly(ref s, 60, press: true);
            Vector3 from = s.Position;
            for (int i = 0; i < 300; i++)
                Fly(ref s, 1, y: i % every == 0 ? 0f : 1f);
            Vector3 way = from - s.Position;
            Assert.True(way.Z / way.Y < 6.05f, $"{way.Z / way.Y} with every {every}. tick");
        }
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
        Assert.Equal(usual * 4f / 3f, Sunk(60, 50), 0.1f);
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
    public void It_carries_for_fifty_seconds_and_then_sinks_fast_but_lands_softly()
    {
        var s = Aloft(500f);
        Fly(ref s, 1, press: true);
        int ticks = Fly(ref s, 3000, until: m => m.Velocity.Y < -1.6f && m.Position.Y < 450f);
        Assert.InRange(ticks / 30f, 48f, 52f);
        Fly(ref s, 60);
        Assert.Equal(-4.5f, s.Velocity.Y, 0.05f);
        // Whoever folds it can't open it again.
        var folded = s;
        Fly(ref folded, 5, press: true);
        Assert.False(folded.Gliding);
        Fly(ref folded, 5, press: true);
        Assert.False(folded.Gliding);
        // Even with the heaviest pack that is no fall.
        s.Slow = 50;
        s.Position.Y = 30f;
        float fastest = 0f;
        Fly(ref s, 900, until: m =>
        {
            fastest = m.Grounded ? fastest : MathF.Min(fastest, m.Velocity.Y);
            return m.Grounded;
        });
        Assert.True(s.Grounded);
        Assert.Equal(0f, LivingTests.Real.Combat!.FallHarm(-fastest));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_one_in_hand_is_used_and_others_see_which_it_is(bool holds)
    {
        var plain = LivingTests.Real.Find("glider")!;
        var silk = LivingTests.Real.Find("silk_glider")!;
        var s = Meadow();
        var ben = s.Join("Ben");
        var ann = s.Join("Ann");
        ann.GiveItem(plain.Index, 1);
        ann.GiveItem(silk.Index, 1);
        ann.Hold(holds ? 0 : 5);
        s.Run(10);
        s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 11f, 0f));
        s.Run(8);
        int t = 0;
        s.Control = _ => (0f, 0f, 0f, t++ < 2 ? Buttons.Jump : Buttons.None);
        s.Run(10);
        Assert.True(ann.Predicted.Gliding);
        Assert.Equal((ushort)(holds ? plain : silk).Index, ben.Entities[ann.LocalId].Wings);
        // Nobody changes it on the way.
        ann.Hold(holds ? 1 : 0);
        s.Run(10);
        Assert.Equal((ushort)(holds ? plain : silk).Index, ben.Entities[ann.LocalId].Wings);
        s.Run(600);
        Assert.False(ann.Predicted.Gliding);
        Assert.Equal(holds ? (1, 0) : (0, 1), (ann.Pack.Slots[0].Wear, ann.Pack.Slots[1].Wear));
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

    [Fact]
    public void Leaving_in_flight_wears_it_out_like_landing_even_on_its_last_flight()
    {
        var glider = LivingTests.Real.Find("glider")!;
        foreach (int before in new[] { 0, glider.Uses - 1 })
        {
            var s = Meadow();
            var ann = s.Join("Ann");
            ann.GiveItem(glider.Index, 1);
            s.Run(10);
            for (int i = 0; i < before; i++)
                s.Server.PackOf(ann.LocalId).Use(0);
            s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 40f, 0f));
            s.Run(10);
            int t = 0;
            s.Control = _ => (0f, 0f, 0f, t++ < 2 ? Buttons.Jump : Buttons.None);
            s.Run(12);
            Assert.True(ann.Predicted.Gliding);
            s.Clients.Remove(ann);
            s.Net.ServerEnd.Disconnect(0, "");
            s.Run(40);
            ann = s.Join("Ann");
            s.Run(20);
            Assert.Equal(100, ann.Vitals!.Value.Health);
            Assert.Equal(before == 0 ? 1 : 0, ann.Pack.CountOf(glider.Index));
            if (before == 0)
                Assert.Equal(1, ann.Pack.Slots[0].Wear);
        }
    }

    /// <summary>Where no other island is within reach of whoever flies beyond the first one.</summary>
    private static readonly int OpenSky = Enumerable.Range(1, 100).First(seed =>
    {
        var all = AboardTests.Start(null, seed: seed).Server.Islands!.All.Values;
        var first = all.MinBy(i => i.Id)!;
        Vector3 middle = first.Frame.PositionAt(0), at = middle + Vector3.Normalize(middle with { Y = 0f }) * (first.Frame.Radius + 90f);
        // Low enough beyond its edge that a full pack can't get there, and high enough for a light one. A glider flies 6 m for each one it sinks, or 4.5 m with a full pack.
        bool Within(float ratio) => Enumerable.Range(0, 48).Any(k => Enumerable.Range(1, 15).Any(n => (MathF.Tau * k / 48f, n * 0.05f * first.Frame.Radius) is var (angle, far)
            && new Vector3(MathF.Cos(angle) * far, 0f, MathF.Sin(angle) * far) is var spot && first.Shape.GroundAt(spot.X, spot.Z) < 20f - ((middle + spot - at) with { Y = 0f }).Length() / ratio));
        return !Within(4.8f) && Within(5.6f) && all.All(i => i == first || ((i.Frame.PositionAt(0) - at) with { Y = 0f }).Length() > i.Frame.Radius + 300f);
    });

    /// <summary>Someone in flight above an island, this far beyond its edge and above its middle.</summary>
    private static (Session S, ClientSession Ann, WorldIslands.Island Island) OverTheVoid(IWorldStore? store, float beyond, float above, int stones = 0)
    {
        var s = AboardTests.Start(store, seed: OpenSky);
        var island = s.Server.Islands!.All.Values.MinBy(i => i.Id)!;
        var ann = s.Join("Ann");
        ann.GiveItem(LivingTests.Real.Find("glider")!.Index, 1);
        if (stones > 0)
            ann.GiveItem(LivingTests.Real.Find("stone")!.Index, stones);
        s.Run(5);
        Vector3 middle = island.Frame.PositionAt(s.Server.CurrentTick), outward = Vector3.Normalize(middle with { Y = 0f });
        // Or high above it
        s.Server.MoveTo(ann.LocalId, middle + (beyond < 0f ? new Vector3(0f, island.Frame.Above + 40f, 0f) : outward * (island.Frame.Radius + beyond) + new Vector3(0f, above, 0f)));
        s.Run(5);
        int t = 0;
        s.Control = c => (0f, 0f, 0f, c == ann && t++ < 2 ? Buttons.Jump : Buttons.None);
        s.Run(20);
        Assert.True(ann.Predicted.Gliding);
        return (s, ann, island);
    }

    [Fact]
    public void A_restart_does_not_kill_whoever_glides_over_the_void()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-glide").FullName;
        try
        {
            using var store = new SqliteWorldStore(Path.Combine(folder, "world.db"));
            var (s, _, _) = OverTheVoid(store, 30f, 60f);
            s.Run(300 - 45);
            s.Server.SaveNow();
            var again = AboardTests.Start(store, seed: OpenSky);
            again.Run(40);
            Assert.Equal(100, again.Server.BodyOf("ann")!.Value.Health);
            var ann = again.Join("Ann");
            again.Run(20);
            Assert.Equal(1, ann.Pack.CountOf(LivingTests.Real.Find("glider")!.Index));
            // That was a flight like any other.
            Assert.Equal(1, ann.Pack.Slots[0].Wear);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Whoever_is_back_before_their_body_has_landed_flies_on()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-glide").FullName;
        try
        {
            using var store = new SqliteWorldStore(Path.Combine(folder, "world.db"));
            var (s, _, _) = OverTheVoid(store, 30f, 60f);
            s.Run(100);
            s.Server.SaveNow();
            var again = AboardTests.Start(store, seed: OpenSky);
            var ann = again.Join("Ann");
            Assert.True(again.Server.StateOf(ann.LocalId)!.Value.Gliding);
            again.Run(30);
            Assert.True(ann.Predicted.Gliding);
            Assert.Equal(-1.5f, again.Server.StateOf(ann.LocalId)!.Value.Velocity.Y, 0.01f);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Whoever_leaves_over_the_void_out_of_breath_still_gets_as_far_as_they_would_have()
    {
        var (s, ann, _) = OverTheVoid(null, 15f, 45f);
        s.Server.Exhaust(ann.LocalId);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(40);
        Assert.NotNull(s.Server.BodyOf("ann"));
    }

    [Fact]
    public void Whoever_leaves_in_flight_above_a_start_has_landed_when_they_are_back()
    {
        var start = GatherTests.Land.Starts[0];
        var s = new Session(new Vector3(start.X, new TerrainMap(GatherTests.Land).HeightAt(start.X, start.Z), start.Z), data: LivingTests.Real);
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
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(40);
        // Nobody lies around there.
        Assert.Equal(0, s.Server.SleeperCount);
        ann = s.Join("Ann");
        Assert.True(s.Server.StateOf(ann.LocalId)!.Value.Grounded);
        s.Run(60);
        Assert.Equal(100, ann.Vitals!.Value.Health);
        Assert.Equal(1, ann.Pack.Slots[0].Wear);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Whoever_leaves_over_the_void_gets_no_further_than_their_pack_lets_them(int full, bool arrives)
    {
        // Far enough that only a light pack gets them there.
        int stones = full * (int)(LivingTests.Real.Pack.MaxGrams / LivingTests.Real.Find("stone")!.Grams);
        var (s, ann, _) = OverTheVoid(null, 90f, 20f, stones);
        Assert.Equal(full == 0, s.Server.StateOf(ann.LocalId)!.Value.Slow == 0);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(40);
        Assert.Equal(arrives, s.Server.BodyOf("ann") != null);
    }

    [Fact]
    public void Whoever_leaves_high_above_an_island_drifts_along_with_it()
    {
        var (s, ann, island) = OverTheVoid(null, -1f, 0f);
        Assert.Equal(0, s.Server.StateOf(ann.LocalId)!.Value.Frame);
        Vector3 Local() => s.Server.StateOf(ann.LocalId)!.Value is var m ? m.Position - (m.Frame == 0 ? island.Frame.PositionAt(s.Server.CurrentTick) : default) : default;
        Vector3 left = Local();
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(300);
        ann = s.Join("Ann");
        Assert.Equal(island.Id, ann.Predicted.Frame);
        // In these seconds the island moved by 7 m.
        Assert.InRange(((Local() - left) with { Y = 0f }).Length(), 0f, 1.5f);
        Assert.InRange(ann.Predicted.Position.Y - island.Shape.GroundAt(ann.Predicted.Position.X, ann.Predicted.Position.Z), -0.5f, 0.6f);
    }

    /// <summary>Somewhere flat, and away from where newcomers are safe.</summary>
    private static Session Meadow() => new(CombatTests.Field, data: LivingTests.Real);
}
