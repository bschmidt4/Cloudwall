using System.Numerics;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    /// <summary>Ticks after using a staff before a weapon can strike, whatever is in hand by then.</summary>
    private const byte CastTicks = 10;

    /// <summary>One press of the button uses the staff once. Returns whether it did.</summary>
    /// <param name="wanted">Whether they pressed the button just now, and can do anything.</param>
    private static bool UpdateSpell(ref MoveState s, in PlayerInput input, bool wanted, ICollisionWorld world, FrameTable frames, double tick)
    {
        CoolDown(ref s, input);
        if (!wanted || s.Under(Hex.Silenced) || s.Guarded > 0 || s.AttackCooldown > 0 || s.SpellWait > 0 || s.Has(MoveFlags.Exhausted) || s.Stamina < s.SpellCost || s.Spell == Spell.Leap && !s.Grounded)
            return false;
        s.Spend(s.SpellCost);
        (s.SpellWait, s.AttackCooldown) = (s.SpellRest, CastTicks);
        s.Facing = input.YawRadians;
        if (s.Spell == Spell.Leap)
            JumpFar(ref s, input.YawRadians, s.SpellReach / 10f);
        if (s.Spell == Spell.Blink)
            {
            Blink(ref s, input, s.SpellReach / 10f, world, frames, tick);
            s.GiftWait = Math.Max(s.GiftWait, BetweenBlinks);
        }
        return true;
    }

    /// <summary>
    /// Moves someone to where they look, until something is in the way. It goes in short steps like walking, only all at once, so whatever stops a
    /// walker stops this too. How fast they were falling stays, or it would save anyone from a fall.
    /// </summary>
    /// <param name="left">How far it goes, in meters.</param>
    private static void Blink(ref MoveState s, in PlayerInput input, float left, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float each = 1f;
        Vector3 origin = frames.At(s.Frame, tick).Middle, feet = origin + s.Position;
        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        (float up, float along) = MathF.SinCos(Math.Clamp(input.PitchRadians, SpellKind.BlinkDown, SpellKind.BlinkUp));
        Vector3 way = new(-sin * along, up, -cos * along);
        var chest = new Vector3(0f, CapsuleHeight / 2f, 0f);
        while (left > 0.01f)
        {
            Vector3 motion = way * MathF.Min(each, left), before = feet;
            left -= each;
            bool stopped = false;
            for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-6f; i++)
            {
                if (!world.Sweep(feet, motion, out var hit))
                {
                    feet += motion;
                    break;
                }
                feet += hit.Travel;
                Vector3 rest = motion - hit.Travel;
                if (hit.Normal.Y >= MinFloorY)
                    // Along the ground, up or down with it.
                    motion = new Vector3(rest.X, -(hit.Normal.X * rest.X + hit.Normal.Z * rest.Z) / hit.Normal.Y, rest.Z);
                else if (!TryStepUp(ref feet, rest with { Y = 0f }, world, 0.14f))
                    (stopped, motion) = (true, default);
                else
                    break;
            }
            // Whatever the shapes say, never to the other side of a wall.
            if (world.WallBetween(before + chest, feet + chest))
            {
                feet = before;
                break;
            }
            if (stopped)
                break;
        }
        s.Position = feet - origin;
        s.Set(MoveFlags.Grounded, false);
        s.AirTicks = byte.MaxValue;
        frames.Reframe(ref s, tick, world);
    }
}
