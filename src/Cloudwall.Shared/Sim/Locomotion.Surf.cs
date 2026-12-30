using System.Numerics;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    /// <summary>Nobody gets faster than this on a shield, however steep and long the slope is.</summary>
    public const float SurfMost = 20f;
    /// <summary>They must already be going this fast to jump onto one, and step off once they are slower than the other.</summary>
    private const float SurfStart = 2f, SurfLeast = 1.2f;
    /// <summary>How fast the jump onto it is at least.</summary>
    private const float SurfHop = 5.5f;
    /// <summary>Less than the real pull, as grass and stones hold on to the shield more the harder it presses on them.</summary>
    private const float SurfPull = 14f;
    private const float SurfRub = 1.6f, SurfRubSnow = 0.5f, SurfDrag = 0.013f, SurfDragSnow = 0.01f, SurfBrake = 8f;
    /// <summary>Deeper water stops a shield.</summary>
    private const float SurfDepth = 0.4f;
    /// <summary>A wall that takes this much speed ends it, and one that takes the other throws them down.</summary>
    private const float SurfStop = 4f, SurfCrash = 9f;
    /// <summary>Hitting the ground harder than this throws them off, in meters per second straight into it.</summary>
    private const float SurfHardest = 13f;
    private const byte SurfCrashTicks = 25;
    /// <summary>What each hop costs, or hopping along would be a sprint that costs nothing.</summary>
    private const int SurfHopCost = 170;

    /// <summary>Whether what someone does now can go on, or begin, on a shield under their feet.</summary>
    private static bool MaySurf(in MoveState s, float depth) => s is { Guard: Guard.Shield, Burden: Burden.None, Down: 0, Stagger: 0, Climbing: false, Swimming: false, Gliding: false, Rope: 0f, Speared: 0, Dodge: 0 }
        && depth <= SurfDepth && !Deed.Handless(s.Now) && !s.Under(Spell.Soar) && !s.Under(Spell.Dash) && !s.Under(Spell.Ram) && !s.Under(Spell.Skywalk) && !s.Under(Spell.Slam)
        // Those fall slowly, or walk on water, and need their own feet for that.
        && !s.Under(Spell.Feather) && !s.Under(Spell.Tread) && !(s.HexFor > 0 && s.Hex is Hex.Frozen or Hex.Adrift or Hex.Rooted or Hex.Slowed or Hex.Heavy);

    /// <summary>
    /// Whoever jumps while they hold a shield up and move lands on it, and slides wherever the ground goes down. Returns whether they did in this step. Otherwise it has yet to
    /// be taken in the usual way.
    /// </summary>
    /// <param name="leaves">Whether they do something now that they can only do on their own feet, or in the air.</param>
    private static bool Surf(ref MoveState s, in PlayerInput input, Vector3 direction, bool jump, bool leaves, float depth, ref Vector3 feet, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;
        Vector3 horizontal = s.Velocity with { Y = 0f };
        // Weight slows people on a shield half as much as on foot.
        float speed = horizontal.Length(), most = SurfMost * s.GlidePace;
        bool grounded = s.Grounded;
        if (!s.Surfing)
        {
            if (!jump || leaves || (input.Buttons & Buttons.Guard) == 0 || !grounded && s.AirTicks > JumpGraceTicks || speed < SurfStart || s.Has(MoveFlags.Exhausted) || !MaySurf(s, depth))
                return false;
            s.Disarm();
            s.Set(MoveFlags.Surfing, true);
            s.Spend(SurfHopCost);
            horizontal *= MathF.Max(1f, SurfHop * s.Pace / speed);
            speed = horizontal.Length();
            (s.Velocity, grounded, s.AirTicks, s.JumpWait) = (horizontal with { Y = JumpSpeed * 0.7f }, false, byte.MaxValue, 0);
            jump = false;
        }
        else if (!MaySurf(s, depth) || (input.Buttons & (Buttons.Drop | Buttons.Dodge)) != 0 || leaves || !grounded && jump && MayOpen(s, feet, world, frames, tick))
        {
            // They step off, and run or glide on from there.
            s.Set(MoveFlags.Surfing, false);
            return false;
        }

        s.Set(MoveFlags.Sprinting, false);
        // As on foot, a jump that is pressed just before they land still counts.
        if (jump)
            s.JumpWait = JumpGraceTicks + 1;
        if (speed > 0.1f && direction != Vector3.Zero)
        {
            Vector3 heading = horizontal / speed;
            float along = Vector3.Dot(heading, direction);
            if (along < -0.5f && grounded)
                speed = MathF.Max(0f, speed - SurfBrake * dt);
            else if (along >= -0.5f)
            {
                // Leaning turns them, less sharply the faster they are.
                float turn = Turn(MathF.Atan2(-heading.X, -heading.Z), MathF.Atan2(-direction.X, -direction.Z));
                float turns = (grounded ? 2.4f - 1.2f * MathF.Min(1f, speed / SurfMost) : 0.8f) * dt;
                heading = Forward(MathF.Atan2(-heading.X, -heading.Z) + Math.Clamp(turn, -turns, turns));
            }
            horizontal = heading * speed;
        }
        float vertical = s.Velocity.Y;

        if (s.JumpWait > 0)
            s.JumpWait--;
        if (grounded && (jump || s.JumpWait > 0) && !s.Has(MoveFlags.Exhausted))
        {
            s.JumpWait = 0;
            s.Spend(SurfHopCost);
            (grounded, vertical, s.AirTicks) = (false, JumpSpeed * 0.8f + Math.Clamp(vertical, 0f, 5f), byte.MaxValue);
        }

        if (grounded)
        {
            s.Recover(StaminaRecovery / 2);
            Vector3 up = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var under) && under.Normal.Y >= MinFloorY ? under.Normal : Vector3.UnitY;
            bool snow = world.OnSnow(feet);
            horizontal += new Vector3(up.X, 0f, up.Z) * (SurfPull * up.Y * dt);
            speed = horizontal.Length();
            float rub = ((snow ? SurfRubSnow : SurfRub) + (snow ? SurfDragSnow : SurfDrag) * speed * speed + depth * 20f) * dt;
            horizontal *= speed <= rub ? 0f : MathF.Min(most, speed - rub) / speed;
            float wanted = horizontal.Length();
            Vector3 before = feet;
            SlideAlongGround(ref feet, ref horizontal, world);
            if (wanted > 0f && new Vector2(feet.X - before.X, feet.Z - before.Z).Length() < wanted * dt * 0.3f)
                // Stuck on something. They don't stand there with all that speed for long.
                horizontal *= 0.8f;
            float left = horizontal.Length();
            // Where the ground falls away faster than they would, they fly.
            float falls = MathF.Min(s.Velocity.Y, wanted * 0.6f) - Gravity * frames.PullAt(s.Frame) * dt;
            float probe = StepHeight + wanted * dt * 0.9f;
            grounded = world.Sweep(feet, new Vector3(0f, -probe, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
            // What the slope asks for. A stone they get over throws nobody up.
            float follows = grounded ? -(floor.Normal.X * horizontal.X + floor.Normal.Z * horizontal.Z) / floor.Normal.Y : 0f;
            if (grounded && wanted > 6f && falls > follows + 1f && before.Y + falls * dt > feet.Y + floor.Travel.Y + 0.12f)
            {
                grounded = false;
                Vector3 rise = new(0f, MathF.Max(0f, before.Y + falls * dt - feet.Y), 0f);
                feet += world.Sweep(feet, rise, out var roof) ? roof.Travel : rise;
                vertical = falls;
            }
            else if (grounded)
            {
                feet += floor.Travel;
                vertical = follows;
            }
            else
                vertical = falls;
            if (wanted - left > SurfStop || grounded && left < SurfLeast)
                s.Set(MoveFlags.Surfing, false);
            if (wanted - left > SurfCrash)
            {
                (s.Down, vertical) = (SurfCrashTicks, 0f);
                s.Set(MoveFlags.Down, true);
            }
            if (grounded && !s.Surfing)
                vertical = 0f;
        }
        else
        {
            vertical = MathF.Max(vertical - Gravity * frames.PullAt(s.Frame) * dt, -MaxFallSpeed);
            Vector3 flew = horizontal with { Y = vertical };
            grounded = SlideThroughAir(ref feet, ref horizontal, ref vertical, world, out Vector3 met);
            // Going up a slope faster than it rises, they touch it without landing on it.
            grounded |= met.Y >= MinFloorY;
            if (grounded)
            {
                Vector3 up = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY ? floor.Normal : Vector3.UnitY;
                float hard = MathF.Max(0f, -Vector3.Dot(flew, up));
                // What goes along the slope stays, and what goes into it is lost.
                flew += up * hard;
                (horizontal, vertical) = (flew with { Y = 0f }, flew.Y);
                if (horizontal.Length() > most)
                    (horizontal, vertical) = (horizontal * (most / horizontal.Length()), vertical * (most / horizontal.Length()));
                if (hard > SurfHardest)
                {
                    s.Set(MoveFlags.Surfing, false);
                    vertical = 0f;
                }
            }
        }

        s.AirTicks = grounded ? (byte)0 : byte.MaxValue;
        s.Set(MoveFlags.Grounded, grounded);
        s.Velocity = horizontal with { Y = vertical };
        if (horizontal.LengthSquared() > 0.25f)
            s.Facing = MathF.Atan2(-horizontal.X, -horizontal.Z);
        return true;
    }

    /// <summary>The shorter way from one direction to another.</summary>
    private static float Turn(float from, float to) => MathF.IEEERemainder(to - from, MathF.Tau);
}
