using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Throwing a grapple, being pulled by it and swinging from it.</summary>
public class RopeTests
{
    private static readonly (Vector3, Vector3) Floor = (new(-200, -1, -200), new(200, 0, 200));
    private const byte Reach = 30;
    private static readonly Vector3 Branch = new(0f, 20f, -10f);

    /// <summary>Where someone has to look to see a place.</summary>
    private static (float Yaw, float Pitch) Look(Vector3 feet, Vector3 at) => BowTests.Aim(feet, at, default, 1e6f);

    private static MoveState Standing(Vector3 at = default) => new() { Position = at + new Vector3(0f, 0.01f, 0f), Flags = MoveFlags.Grounded, Stamina = Locomotion.MaxStamina, Grapple = Reach };

    /// <summary>Someone who has just thrown their hook at a branch.</summary>
    private static MoveState Hooked(BoxCollision world, Vector3 branch, FrameTable? frames = null, Vector3 from = default)
    {
        world.Hooks = branch;
        var s = Standing(from);
        var (yaw, pitch) = Look(from, branch);
        Assert.True(Locomotion.Step(ref s, PlayerInput.Create(0, 0f, 0f, yaw, Buttons.Attack, pitch), world, frames ?? new FrameTable(), 0));
        Assert.True(s.Rope > 0f);
        return s;
    }

    private static int _tick;

    private static int Run(ref MoveState s, ICollisionWorld world, int ticks, Buttons buttons = Buttons.None, float y = 0f, FrameTable? frames = null, Func<MoveState, bool>? until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, y, 0f, buttons), world, frames ?? new FrameTable(), ++_tick);
            if (until?.Invoke(s) == true)
                return i + 1;
        }
        return ticks;
    }

    private static float Off(in MoveState s, Vector3 branch) => Vector3.Distance(s.Position + new Vector3(0f, 1.1f, 0f), branch);

    [Fact]
    public void Holding_the_button_pulls_someone_up_and_they_hang_there_until_they_jump_off()
    {
        var world = new BoxCollision(Floor);
        var s = Hooked(world, Branch);
        // It takes hold, but nobody moves until they pull.
        Run(ref s, world, 15);
        Assert.True(s is { Grounded: true, Rope: > 0f });
        int ticks = Run(ref s, world, 200, Buttons.Attack, until: m => Off(m, Branch) < 1.6f);
        Assert.InRange(ticks / 30f, 1.5f, 3.5f);
        Run(ref s, world, 10, Buttons.Attack);
        Run(ref s, world, 60);
        Assert.InRange(Off(s, Branch), 0.8f, 1.3f);
        ushort before = s.Stamina;
        Run(ref s, world, 30);
        Assert.Equal(60, before - s.Stamina);
        float hung = s.Position.Y;
        Run(ref s, world, 1, Buttons.Jump);
        Assert.Equal(0f, s.Rope);
        Assert.False(s.Gliding);
        float highest = 0f;
        Run(ref s, world, 20, Buttons.Jump, until: m => (highest = MathF.Max(highest, m.Position.Y)) < 0f);
        Assert.InRange(highest - hung, 0.5f, 2.5f);
    }

    [Fact]
    public void Someone_swings_on_a_rope_that_never_gets_longer_and_never_gains_speed_from_nothing()
    {
        var world = new BoxCollision(Floor);
        var s = Hooked(world, Branch, from: new Vector3(0f, 0f, 6f));
        Run(ref s, world, 200, Buttons.Attack, until: m => m.Position.Y > 6f);
        float rope = s.Rope, highest = s.Position.Y, front = float.MaxValue;
        for (int i = 0; i < 300; i++)
        {
            Run(ref s, world, 1);
            Assert.True(Off(s, Branch) < rope + 0.15f, $"{Off(s, Branch)} m on {rope} m of rope");
            front = MathF.Min(front, s.Position.Z);
            if (i > 60)
                Assert.True(s.Position.Y < highest + 0.5f);
            else
                // They still go up a little at first, as fast as they were pulled.
                highest = MathF.Max(highest, s.Position.Y);
        }
        // Past the hook and up on the other side.
        Assert.True(front < Branch.Z - 2f, $"only to {front}");
        Assert.Equal(rope, s.Rope);
        // Climbing down makes it longer.
        Run(ref s, world, 20, Buttons.Drop);
        Assert.InRange(s.Rope - rope, 3f, 3.6f);
    }

    [Fact]
    public void Walking_away_pays_the_rope_out_until_it_ends()
    {
        var world = new BoxCollision(Floor);
        var s = Hooked(world, new Vector3(0f, 5f, -10f));
        int ticks = Run(ref s, world, 600, y: -1f, until: m => m.Rope == 0f);
        Assert.InRange(ticks, 60, 400);
        Assert.InRange(Off(s, new Vector3(0f, 5f, -10f)), Reach - 0.1f, Reach + 1f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hook_on_a_moving_island_takes_someone_along(bool falls)
    {
        // Hung from the underside of something that drifts by overhead.
        var frames = new FrameTable();
        _tick = 0;
        frames.Set(new MovingFrame(7, new Vector3(0f, 40f, 0f), new Vector3(3f, 0f, 0f), 0, 5f, 5f, 20f, FallsAt: falls ? 200u : 0u));
        var world = new BoxCollision(Floor) { HookFrame = 7 };
        var s = Hooked(world, new Vector3(0f, 25f, -5f), frames);
        Vector3 Hook(int tick) => frames.PositionAt(7, tick) + s.Hook;
        Run(ref s, world, 40, Buttons.Attack, frames: frames);
        float worst = 0f;
        for (int i = 0; i < 200; i++)
        {
            Run(ref s, world, 1, frames: frames);
            worst = MathF.Max(worst, Off(s, Hook(_tick + 1)) - s.Rope);
        }
        Assert.InRange(worst, -1f, 0.1f);
        Assert.InRange(s.Position.X, 15f, 40f);
        // Whatever takes the island away takes the rope as well.
        frames.Remove(7);
        Run(ref s, world, 1, frames: frames);
        Assert.Equal(0f, s.Rope);
    }

    [Fact]
    public void The_rope_slips_when_someone_is_out_of_breath_struck_down_or_puts_the_grapple_away()
    {
        var world = new BoxCollision(Floor);
        MoveState Up()
        {
            var s = Hooked(world, Branch);
            Run(ref s, world, 60, Buttons.Attack);
            Assert.True(s is { Grounded: false, Rope: > 0f });
            return s;
        }
        var tired = Up();
        tired.Stamina = 20;
        Run(ref tired, world, 30);
        Assert.True(tired.Rope == 0f && tired.Has(MoveFlags.Exhausted));
        var struck = Up();
        struck.Knock(new Vector3(2f, 1f, 0f), 30);
        Run(ref struck, world, 2);
        Assert.Equal(0f, struck.Rope);
        var other = Up();
        other.Grapple = 0;
        Run(ref other, world, 1);
        Assert.Equal(0f, other.Rope);
        // What it holds on to is taken away.
        var loose = Up();
        world.Hooks = null;
        Run(ref loose, world, 9);
        Assert.Equal(0f, loose.Rope);
    }

    [Fact]
    public void A_throw_that_finds_nothing_still_costs_breath_and_holding_the_button_throws_only_once()
    {
        var world = new BoxCollision(Floor);
        var s = Standing();
        int throws = 0;
        for (int i = 0; i < 60; i++)
            throws += Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, Buttons.Attack), world, new FrameTable(), i) ? 1 : 0;
        Assert.Equal(1, throws);
        Assert.Equal(0f, s.Rope);
        s.Stamina = 0;
        s.Set(MoveFlags.Exhausted, true);
        world.Hooks = Branch;
        Run(ref s, world, 1);
        Assert.False(Locomotion.Step(ref s, PlayerInput.Create(99, 0f, 0f, 0f, Buttons.Attack), world, new FrameTable(), 99));
    }

    [Theory]
    [InlineData(1.1f)]
    [InlineData(0.4f)]
    [InlineData(2.5f)]
    public void Someone_is_pulled_along_level_ground_to_a_hook_no_higher_than_they_are(float high)
    {
        var world = new BoxCollision(Floor);
        var s = Hooked(world, new Vector3(0f, high, -25f));
        int ticks = Run(ref s, world, 200, Buttons.Attack, until: m => m.Position.Z < -23f);
        Assert.InRange(ticks / 30f, 2f, 3.5f);
        // A wall in between only holds them up.
        world = new BoxCollision(Floor, (new(-5f, 0f, -10f), new(5f, 6f, -9f)));
        s = Hooked(world, new Vector3(0f, high, -25f));
        Run(ref s, world, 120, Buttons.Attack);
        Assert.True(s.Rope > 0f);
    }

    [Fact]
    public void Throwing_the_hook_does_not_save_anyone_from_drowning()
    {
        var world = new BoxCollision(Floor) { Water = 12f, Hooks = new Vector3(0f, 11f, -20f) };
        var s = Standing(new Vector3(0f, 10.6f, 0f)) with { Flags = MoveFlags.Swimming, Stamina = 700 };
        for (int i = 0; i < 1200 && s.Stamina > 0; i++)
        {
            ushort before = s.Stamina;
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, i % 20 == 0 ? Buttons.Attack : Buttons.None, 0.1f), world, new FrameTable(), i);
            Assert.True(s.Stamina <= before, $"got breath back in tick {i}");
        }
        Assert.True(s is { Stamina: 0, Swimming: true }, $"{s.Stamina} {s.Flags} {s.Position} rope {s.Rope}");
    }

    [Fact]
    public void Someone_with_a_grapple_in_hand_can_dodge()
    {
        var world = new BoxCollision(Floor);
        var s = Standing();
        Run(ref s, world, 1, Buttons.Dodge);
        Assert.True(s.Has(MoveFlags.Dodging) && s.Dodge > 0);
        Run(ref s, world, 5);
        Assert.True(s.Dodge > 0 && s.Position.Length() > 1f);
    }

    [Fact]
    public void The_rope_survives_the_way_over_the_network()
    {
        var s = Standing() with { Rope = 12.5f, HookFrame = 9, Hook = new Vector3(1f, 2f, 3f) };
        foreach (var sent in new[] { s, Standing(), Standing() with { Grapple = 0 } })
        {
            var w = new PacketWriter();
            sent.Write(w.Begin(MessageType.Snapshot));
            var r = new PacketReader(w.Span);
            r.Byte();
            var got = MoveState.Read(ref r);
            Assert.False(r.Failed);
            Assert.Equal((sent.Grapple, sent.Rope, sent.HookFrame, sent.Hook), (got.Grapple, got.Rope, got.HookFrame, got.Hook));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Everyone_near_sees_the_rope_and_each_throw_wears_the_grapple(int delay)
    {
        var field = BowTests.Field;
        var session = new Session(field, data: LivingTests.Real, delay: delay) { Predicts = true };
        Vector3 branch = field + new Vector3(0f, 14f, -6f);
        session.Hooks = branch;
        var (ann, ben) = (session.Join("Ann"), session.Join("Ben"));
        ann.GiveItem(LivingTests.Real.Find("grapple")!.Index, 1);
        session.Run(20);
        var (yaw, pitch) = Look(ann.Predicted.Position, branch);
        var does = Buttons.None;
        session.Pitch = c => c == ann ? pitch : 0f;
        session.Control = c => (0f, 0f, yaw, c == ann ? does : Buttons.None);
        session.Run(20);
        int corrections = ann.Corrections;
        does = Buttons.Attack;
        session.Run(50);
        Assert.True(ann.Predicted is { Rope: > 0f, Grounded: false });
        Assert.Equal(corrections, ann.Corrections);
        Assert.True(ben.Entities[ann.LocalId].Rope is (0, var at) && Vector3.Distance(at, branch) < 0.01f);
        // It wears once they let go, so that it never breaks while someone hangs from it.
        Assert.Equal(0, ann.Pack.Slots[0].Wear);
        // Whoever comes later sees it as well.
        var cid = session.Join("Cid");
        Assert.NotNull(cid.Entities[ann.LocalId].Rope);
        does = Buttons.Jump;
        session.Run(15);
        Assert.Null(ben.Entities[ann.LocalId].Rope);
        Assert.Equal(1, ann.Pack.Slots[0].Wear);
        Assert.Equal(0f, ann.Predicted.Rope);
        Assert.Equal(corrections, ann.Corrections);
        // Putting it away is letting go.
        does = Buttons.None;
        session.Server.MoveTo(ann.LocalId, field);
        session.Run(40);
        does = Buttons.Attack;
        session.Run(30);
        Assert.True(ann.Predicted.Rope > 0f);
        ann.MoveItem(0, 5, 1);
        session.Run(15);
        Assert.Equal(2, ann.Pack.Slots[5].Wear);
        Assert.Equal(0f, ann.Predicted.Rope);
    }

    [Theory]
    [InlineData("\"grapple\": 30", "\"grapple\": 90")]
    [InlineData("\"grapple\": 30", "\"grapple\": 30, \"glide\": 5")]
    [InlineData("\"grapple\": 30", "\"grapple\": -1")]
    public void A_grapple_that_cannot_work_is_refused(string right, string wrong)
    {
        var data = LivingTests.Real;
        Assert.Contains(right, data.ItemsText);
        Assert.Throws<InvalidDataException>(() => Cloudwall.Shared.Items.GameData.Parse(data.ItemsText.Replace(right, wrong), data.RulesText, data.RecipesText, data.PiecesText, data.DishesText));
    }
}
