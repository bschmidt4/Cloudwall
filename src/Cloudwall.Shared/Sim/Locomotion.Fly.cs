using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>Riding something that flies, and holding on to it before it wants that.</summary>
public static partial class Locomotion
{
    /// <summary>How far the feet of a flying animal are below those of whoever sits on it.</summary>
    public const float FlyerBelow = 0.7f;
    /// <summary>It throws itself around this many times, each for this many ticks. For the first few of them it does no harm to lean the wrong way.</summary>
    public const int BuckTurns = 15, BuckTurnTicks = 24, BuckGrace = 11;
    public const ushort BuckTicks = BuckTurns * BuckTurnTicks;
    private const int BuckCost = 45;
    /// <summary>Whoever has less stamina than this is thrown off. That leaves enough to open a glider.</summary>
    public const ushort ThrownAt = 600;
    private const float BuckSpeed = 10f, BuckCircle = 0.5f, BuckRise = 5f;

    /// <summary>What it does when nobody is in a hurry, when nobody leads it, on the ground, and when it is out of breath, each as part of its speed.</summary>
    private const float FlyerCruise = 0.7f, FlyerDrift = 0.3f, FlyerTired = 0.6f;
    private const float FlyerWalk = 3.5f, FlyerTurn = 13f, FlyerLift = 14f, FlyerTiredSink = 3f, FlyerTakeOff = 4.5f;
    /// <summary>How much faster it goes down than up.</summary>
    private const float FlyerDive = 1.6f;
    /// <summary>Rested completely after this many ticks on the ground.</summary>
    private const int FlyerRest = 12 * SimConfig.TickRate;
    /// <summary>How much breath one gets back in each tick on the ground.</summary>
    public static int RestOf(FlyerKind kind) => Math.Max(1, kind.Breath / FlyerRest);
    /// <summary>Higher than this the air is too thin.</summary>
    public const float FlyerCeiling = 500f;

    /// <summary>One tick on the back of a flying animal.</summary>
    private static void Fly(ref MoveState s, in PlayerInput input, Vector2 move, Vector3 direction, ref Vector3 feet, float surface, ICollisionWorld narrow)
    {
        const float dt = SimConfig.TickDelta;
        var world = narrow.Riding;
        var kind = new FlyerKind(s.Flyer);
        bool up = (input.Buttons & Buttons.Jump) != 0, down = (input.Buttons & Buttons.Drop) != 0, fast = false, grounded = s.Grounded;
        Vector3 low = feet - new Vector3(0f, FlyerBelow, 0f), horizontal = s.Velocity with { Y = 0f };
        float vertical = s.Velocity.Y, yaw = input.YawRadians;
        if (s.Buck > 0)
        {
            int ago = BuckTicks - s.Buck--;
            Vector2 lean = kind.LeanAt(ago / BuckTurnTicks);
            if (ago % BuckTurnTicks >= BuckGrace && Vector2.Dot(move, lean) < 0.65f)
            {
                s.Stamina = (ushort)Math.Max(ThrownAt, s.Stamina - BuckCost);
                if (s.Stamina <= ThrownAt)
                {
                    s.LetGo();
                    s.Set(MoveFlags.Grounded, false);
                    s.AirTicks = byte.MaxValue;
                    s.Velocity = horizontal * 0.6f + new Vector3(0f, 5f, 0f);
                    return;
                }
            }
            s.Facing = MathF.IEEERemainder(s.Facing + BuckCircle * dt, MathF.Tau);
            horizontal = Approach(horizontal, Forward(s.Facing) * BuckSpeed, FlyerTurn * dt);
            vertical = MathF.Sin(ago * MathF.Tau / (2 * BuckTurnTicks)) * BuckRise;
            if (grounded && vertical <= 0f)
                vertical = BuckRise;
            grounded = false;
            // Once it gives in, whoever holds on gets a fresh start.
            if (s.Buck == 0)
                s.FlyerBreath = (ushort)(kind.Breath / 2);
        }
        else
        {
            bool tired = s.FlyerBreath == 0;
            fast = (input.Buttons & Buttons.Sprint) != 0 && move.Y > 0f && !tired && !grounded;
            if (grounded && up && s.FlyerBreath >= 5 * SimConfig.TickRate)
            {
                grounded = false;
                vertical = FlyerTakeOff;
            }
            if (grounded)
            {
                horizontal = Approach(horizontal, direction * FlyerWalk, GroundAcceleration * dt);
                s.FlyerBreath = (ushort)Math.Min(kind.Breath, s.FlyerBreath + RestOf(kind));
            }
            else
            {
                Vector3 ahead = Forward(yaw), wish = move == Vector2.Zero ? ahead * (kind.Speed * FlyerDrift)
                    // Backwards only means to stay where it is.
                    : (direction - ahead * MathF.Min(0f, move.Y)) * (kind.Speed * (fast ? 1f : FlyerCruise));
                horizontal = Approach(horizontal, wish * ((tired ? FlyerTired : 1f) * s.GlidePace), FlyerTurn * dt);
                float rise = tired ? -FlyerTiredSink : up && !down ? feet.Y < FlyerCeiling ? kind.Climb : 0f : 0f;
                if (down)
                    rise = -MathF.Max(FlyerTiredSink, kind.Climb * FlyerDive);
                vertical = Approach(new Vector3(0f, vertical, 0f), new Vector3(0f, rise, 0f), FlyerLift * dt).Y;
                // Going down costs nothing, and climbing or hurrying twice as much.
                s.FlyerBreath = (ushort)Math.Max(0, s.FlyerBreath - (down ? 0 : 1) - (fast || rise > 0f ? 1 : 0));
            }
            // Whoever fights looks at the other.
            bool fights = s.Windup > 0 || s.Guarded > 0 || s.AttackCooldown > 0;
            s.Facing = fights ? yaw : grounded ? move == Vector2.Zero ? s.Facing : TurnTo(s.Facing, MathF.Atan2(-direction.X, -direction.Z), 6f * dt) : TurnTo(s.Facing, yaw, 5f * dt);
            if (!fights)
                s.Recover(StaminaRecovery);
        }

        if (grounded)
        {
            vertical = 0f;
            Vector3 before = low;
            bool blocked = SlideAlongGround(ref low, ref horizontal, world, RiderStep);
            grounded = world.Sweep(low, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
            if (grounded)
                low += floor.Travel;
            else if (low.Y > before.Y + StepHeight)
                low.Y = before.Y + StepHeight;
            if ((blocked || horizontal == Vector3.Zero) && grounded && Vector3.DistanceSquared(low, before) < StuckDistance * StuckDistance)
                low = before;
        }
        else
            grounded = SlideThroughAir(ref low, ref horizontal, ref vertical, world, out _) && s.Buck == 0;
        // It rests on water like a duck.
        if (low.Y < surface - FlyerDraft)
        {
            low.Y = MathF.Min(surface - FlyerDraft, low.Y + 4f * dt);
            vertical = MathF.Max(0f, vertical);
            grounded = s.Buck == 0;
        }
        else if (!grounded && vertical <= 0f && s.Grounded && low.Y < surface + 0.05f)
            grounded = s.Buck == 0;
        feet = low + new Vector3(0f, FlyerBelow, 0f);
        s.AirTicks = grounded ? (byte)0 : byte.MaxValue;
        s.JumpWait = 0;
        s.Set(MoveFlags.Grounded, grounded);
        s.Set(MoveFlags.Sprinting, fast);
        s.Set(MoveFlags.Climbing | MoveFlags.Swimming | MoveFlags.Gliding | MoveFlags.DodgeHeld, false);
        s.Velocity = horizontal with { Y = vertical };
    }

    /// <summary>How deep a flying animal lies in the water.</summary>
    public const float FlyerDraft = 0.3f;
}
