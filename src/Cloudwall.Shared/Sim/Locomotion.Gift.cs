using System.Numerics;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    /// <summary>Nobody jumps through the air twice in a row, with a staff and by themselves, or they would get further than hits allow for.</summary>
    private const byte BetweenBlinks = 20;
    /// <summary>How much of the usual weight is left of someone light as a feather, and how fast they fall at most.</summary>
    private const float FeatherWeight = 0.35f, FeatherFall = 2.5f;
    /// <summary>How fast it slows down someone who was already falling, in meters per second each second.</summary>
    private const float FeatherBrake = 70f;

    /// <summary>Whoever is no deeper than this comes up to walk on the water.</summary>
    private const float UpFrom = 1.2f;

    /// <summary>Lets the time of someone's power pass. Returns whether they called on it just now.</summary>
    private static bool CallGift(ref MoveState s, in PlayerInput given)
    {
        s.Gifted = false;
        if (s.GiftWait > 0)
            s.GiftWait--;
        if (s.GiftFor > 0)
            s.GiftFor--;
        if (s.HexFor > 0 && --s.HexFor == 0)
            s.Hex = Hex.None;
        bool called = (given.Buttons & Buttons.Gift) != 0 && !s.GiftHeld;
        s.GiftHeld = (given.Buttons & Buttons.Gift) != 0;
        return called;
    }

    /// <summary>Uses the power someone has from a strange fruit. What it does to others is up to the server.</summary>
    /// <param name="fell">Whether they were in the air until now.</param>
    private static void UseGift(ref MoveState s, in PlayerInput input, bool fell, ICollisionWorld world, FrameTable frames, double tick)
    {
        if (!s.GiftReady || s.GiftAlone || s.Down > 0 || s.Stagger > 0 || s.Dodge > 0 || s.Gift == Spell.Leap && !s.Grounded || s.Gift is Spell.Airstep or Spell.Slam && s.Grounded || s.Under(Hex.Silenced) || Holds(s))
            return;
        if (s.Gift is Spell.Blink or Spell.Sidestep)
        {
            if (s.SpellWait > 0)
                return;
            if (fell && s.Grounded)
            {
                // As with staffs: they have to feel the ground first. It comes one tick later.
                s.GiftHeld = false;
                return;
            }
        }
        PayGift(ref s);
        s.Gifted = true;
        s.AttackCooldown = Math.Max(s.AttackCooldown, CastTicks);
        s.Facing = input.YawRadians;
        if (s.Gift == Spell.Blink)
        {
            Blink(ref s, input, s.GiftReach / 10f, world, frames, tick);
            s.SpellWait = Math.Max(s.SpellWait, BetweenBlinks);
        }
        else if (s.Gift == Spell.Leap)
            JumpFar(ref s, input.YawRadians, s.GiftReach / 10f);
        else
            MoveBy(ref s, input, world, frames, tick);
    }

    private static void JumpFar(ref MoveState s, float yaw, float speed)
    {
        (float sin, float cos) = MathF.SinCos(yaw);
        s.Velocity = new Vector3(-sin * speed * 0.7f, speed, -cos * speed * 0.7f);
        s.Set(MoveFlags.Grounded, false);
        (s.AirTicks, s.JumpWait) = (byte.MaxValue, 0);
    }

    private static float FallLikeAFeather(float vertical) =>
        vertical < -FeatherFall ? MathF.Min(-FeatherFall, vertical + FeatherBrake * SimConfig.TickDelta) : MathF.Max(vertical - Gravity * FeatherWeight * SimConfig.TickDelta, -FeatherFall);

    /// <summary>Whether someone who walks on water is on it or only just below, so that they neither wade nor swim.</summary>
    private static bool Treads(in MoveState s, float depth) => s.Under(Spell.Tread) && !s.Swimming && !s.Climbing && depth < UpFrom;

    /// <summary>Keeps someone up who walks on water.</summary>
    /// <param name="walked">Whether they stood on something before this step and did not jump.</param>
    private static void StandOnWater(in MoveState s, ref Vector3 feet, ref float vertical, ref bool grounded, bool walked, ICollisionWorld world)
    {
        if (!s.Under(Spell.Tread) || s.Climbing || vertical > 0f)
            return;
        float surface = world.WaterAt(feet, out _);
        if (float.IsNaN(surface) || feet.Y < surface - UpFrom || !(feet.Y < surface || !grounded && walked && feet.Y < surface + StepHeight))
            return;
        // Not up through a bridge
        if (surface > feet.Y && world.Sweep(feet, new Vector3(0f, surface - feet.Y, 0f), out _))
            return;
        (feet.Y, vertical, grounded) = (surface, 0f, true);
    }
}
