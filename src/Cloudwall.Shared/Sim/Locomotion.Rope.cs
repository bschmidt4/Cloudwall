using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>A grapple: a click throws its hook, which holds on to anything solid. Holding the button pulls, and otherwise people swing from it.</summary>
public static partial class Locomotion
{
    /// <summary>What a throw takes, and what pulling and hanging take in each tick. A full bar is good for pulling 11 seconds or hanging 50.</summary>
    private const int ThrowCost = 120, PullCost = 9, SwingCost = 2;
    /// <summary>How fast the rope gets shorter, and how fast it gets longer while climbing down.</summary>
    private const float PullSpeed = 9f, PayOutSpeed = 5f;
    /// <summary>How much people can push themselves while they swing.</summary>
    private const float SwingPush = 7f;
    private const float FastestSwing = 24f;
    /// <summary>Nobody gets closer to the hook than this.</summary>
    private const float ShortestRope = 1.1f;
    /// <summary>How fast a jump off the rope goes up.</summary>
    private const float RopeHop = 6.5f;
    /// <summary>How much further than its length the rope gives before it slips out of one's hands, such as when whatever it holds on to moves away.</summary>
    private const float Slip = 8f;
    private const int FliesFor = 7;
    /// <summary>How many ticks go by between looks at whether what the hook holds on to is still there.</summary>
    private const int HoldsEvery = 8;
    /// <summary>The rope is tied to the chest.</summary>
    public const float ChestHeight = 1.1f;
    private static readonly Vector3 Chest = new(0f, ChestHeight, 0f);
    /// <summary>How much whoever hangs from a bolt can swing, and how fast that dies down.</summary>
    private const float HangPush = 5f, HangTires = 0.35f;

    /// <summary>Moves someone who has a bolt through them: the rope drags them to the ship that it came from, and there they hang from it.</summary>
    private static void Haul(ref MoveState s, Vector3 direction, ref Vector3 feet, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;
        if (!frames.Has(s.HookFrame))
        {
            s.Unhook();
            return;
        }
        Vector3 at = frames.At(s.HookFrame, tick).Middle + s.Hook, chest = feet + Chest, before = feet;
        float far = Vector3.Distance(at, chest);
        bool dragged = far > ShipRope.Hangs + 1.5f;
        s.Rope = MathF.Max(ShipRope.Hangs, MathF.Min(s.Rope, MathF.Max(far, ShipRope.Hangs)) - s.Speared * dt);
        // Measured from the hook, so that whoever hangs there goes along with the ship.
        Vector3 drifts = s.HookFrame == s.Frame ? default : frames.At(s.HookFrame, tick).VelocityAt(at) - frames.At(s.Frame, tick).VelocityAt(at);
        Vector3 own = (s.Velocity - drifts) * (1f - (dragged ? 2.5f : HangTires) * dt) + direction * (dragged ? 0f : HangPush * dt) - new Vector3(0f, Gravity * dt, 0f);
        Vector3 to = chest + own * dt - at;
        float length = to.Length();
        if (length > s.Rope)
            own = (at + to / length * MathF.Max(s.Rope, length - 2f * s.Speared * dt) - chest) / dt;
        Vector3 velocity = own + drifts;
        if (velocity.Length() > 60f)
            velocity = Vector3.Normalize(velocity) * 60f;
        Vector3 horizontal = velocity with { Y = 0f };
        float vertical = velocity.Y;
        SlideThroughAir(ref feet, ref horizontal, ref vertical, world, out _);
        bool held = Vector3.Distance(at, feet + Chest) > s.Rope + 1f;
        if (held)
            // Whatever is in the way can't hold them, or they would hang on the first post beside them.
            feet = before + velocity * dt;
        s.Velocity = held ? velocity : horizontal with { Y = vertical };
        // As limp as someone who lies on the ground
        s.Set(MoveFlags.Down, dragged);
        s.Set(MoveFlags.Grounded | MoveFlags.Climbing | MoveFlags.Swimming | MoveFlags.Gliding | MoveFlags.Sprinting, false);
        (s.AirTicks, s.JumpWait) = (byte.MaxValue, 0);
    }

    /// <summary>Where a hook would hold on if someone threw it now, or null.</summary>
    public static (Vector3 At, ushort Frame)? HookFrom(Vector3 feet, float yaw, float pitch, float reach, ICollisionWorld world, bool low = false)
    {
        // From where the camera looks past the head, like an arrow, so that it flies along the middle of the screen.
        Vector3 head = ArrowFlight.Shoulder(feet, yaw, low);
        if (world.Ray(ArrowFlight.Head(feet, low), head, out _))
            head = ArrowFlight.Head(feet, low);
        return world.Hook(head, head + CannonRules.Way(yaw, pitch) * reach, out var at, out ushort frame) ? (at, frame) : null;
    }

    /// <summary>Whether someone has enough breath left to throw it.</summary>
    public static bool CanThrow(in MoveState s) => !s.Has(MoveFlags.Exhausted) && s.Stamina > ThrowCost;

    /// <summary>One press of the button throws the hook. Returns whether it flew, even if it held on to nothing.</summary>
    private static bool Throw(ref MoveState s, in PlayerInput input, bool clicked, Vector3 feet, ICollisionWorld world, FrameTable frames, double tick)
    {
        if (!clicked || s.Grapple == 0 || s.Rope > 0f || s.Burden != Burden.None || s.Down > 0 || s.Stagger > 0 || s.Dodge > 0 || s.AttackCooldown > 0 || !CanThrow(s))
            return false;
        s.Spend(ThrowCost);
        s.AttackCooldown = AttackTicks;
        s.Facing = input.YawRadians;
        if (HookFrom(feet, input.YawRadians, input.PitchRadians, s.Grapple, world, s.Crouching) is not var (at, frame))
            return true;
        (s.HookFrame, s.Hook, s.Rope) = (frame, at - frames.At(frame, tick).Middle, MathF.Max(ShortestRope, Vector3.Distance(at, feet + Chest)));
        // Whoever swims goes on doing so, or each throw would save them from drowning.
        s.Set(MoveFlags.Climbing | MoveFlags.Gliding, false);
        return true;
    }

    /// <summary>Moves someone who hangs from a rope or is pulled by it. Returns false if they only stand there with it, and walk as always.</summary>
    private static bool Swing(ref MoveState s, in PlayerInput input, Vector3 direction, bool jump, bool swims, ref Vector3 feet, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;
        // A click that is over by the time the hook gets there only ties the rope.
        bool pulls = (input.Buttons & Buttons.Attack) != 0 && s.AttackCooldown <= AttackTicks - FliesFor, down = (input.Buttons & Buttons.Drop) != 0;
        Vector3 at = frames.At(s.HookFrame, tick).Middle + s.Hook, chest = feet + Chest;
        float far = Vector3.Distance(at, chest);
        if (s.Grapple == 0 || s.Down > 0 || s.Burden != Burden.None || s.Has(MoveFlags.Exhausted) || far > s.Grapple + Slip || far > s.Rope + Slip
            || !frames.Has(s.HookFrame) || (long)tick % HoldsEvery == 0 && !world.HookHolds(at))
        {
            s.Unhook();
            return false;
        }
        if (jump)
        {
            s.Unhook();
            if (s.Grounded)
                return false;
            s.Velocity.Y += RopeHop;
        }
        else if ((s.Grounded || swims) && !pulls)
        {
            // The rope pays out by itself.
            s.Rope = MathF.Max(ShortestRope, far);
            if (far > s.Grapple)
                s.Unhook();
            return false;
        }
        s.Set(MoveFlags.Climbing | MoveFlags.Gliding, false);
        if (!swims)
            s.Set(MoveFlags.Swimming, false);
        Vector3 velocity = s.Velocity + direction * (SwingPush * dt) - new Vector3(0f, Gravity * dt, 0f);
        if (s.Rope > 0f)
        {
            s.Spend(pulls ? PullCost : SwingCost);
            if (pulls)
                // Something in the way holds them back, but doesn't tear the rope out of their hands.
                s.Rope = MathF.Max(ShortestRope, MathF.Min(s.Rope, MathF.Max(MathF.Min(s.Rope, far) - PullSpeed * dt, far - 1f)));
            else if (down)
                s.Rope = MathF.Min(s.Grapple, s.Rope + PayOutSpeed * dt);
            // Wherever they would get to, no further from the hook than the rope is long. What that takes away of their speed is what makes them swing.
            // How fast the hook moves for whoever is on another frame. On the same one it stays where it is, however that turns.
            Vector3 drifts = s.HookFrame == s.Frame ? default : frames.At(s.HookFrame, tick).VelocityAt(at) - frames.At(s.Frame, tick).VelocityAt(at);
            Vector3 hook = at + drifts * dt, next = chest + velocity * dt, to = next - hook;
            float length = to.Length();
            if (length > s.Rope)
                // A rope that is far too short, such as after a correction, must not throw anyone.
                velocity = (hook + to / length * MathF.Max(s.Rope, length - 2f * PullSpeed * dt) - chest) / dt;
        }
        if (velocity.Length() > MathF.Max(FastestSwing, s.Velocity.Length()))
            velocity = Vector3.Normalize(velocity) * MathF.Max(FastestSwing, s.Velocity.Length());
        s.Facing = input.YawRadians;
        Vector3 horizontal = velocity with { Y = 0f };
        float vertical = MathF.Max(velocity.Y, -MaxFallSpeed);
        bool grounded;
        Vector3 wall = default;
        // Pulled along the ground rather than up from it
        if (s.Grounded && vertical < 1f)
        {
            SlideAlongGround(ref feet, ref horizontal, world);
            grounded = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
            if (grounded)
                feet += floor.Travel;
            vertical = 0f;
        }
        else
            grounded = SlideThroughAir(ref feet, ref horizontal, ref vertical, world, out wall);
        s.Velocity = horizontal with { Y = vertical };
        s.Set(MoveFlags.Grounded, grounded);
        s.AirTicks = grounded ? (byte)0 : byte.MaxValue;
        s.JumpWait = 0;
        // Pulled up to a wall, they hold on to it if it can be climbed.
        if (!grounded && s.Rope > 0f && pulls && Vector3.Distance(at, feet + Chest) < ShortestRope + 0.9f && TryGrab(ref s, feet, wall, (at - chest) with { Y = 0f }, world))
        {
            s.Unhook();
            s.Velocity = default;
        }
        return true;
    }
}
