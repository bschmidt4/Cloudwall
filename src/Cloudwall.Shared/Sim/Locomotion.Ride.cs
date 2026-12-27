using System.Numerics;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    /// <summary>How fast a horse goes: usually, in a hurry, and with a cart behind it.</summary>
    public const float TrotSpeed = 7f, GallopSpeed = 12f, TeamSpeed = 8f;
    /// <summary>How fast someone rows in still water, and drags a boat they sit in over the ground.</summary>
    public const float RowSpeed = 3.5f, BeachedSpeed = 0.9f;
    /// <summary>A current takes a boat along this many times as fast as someone who swims.</summary>
    public const float BoatDrift = 2f;
    /// <summary>How much faster everyone is on a road.</summary>
    public const float RoadSpeed = 1.1f;
    /// <summary>How deep a boat and a horse lie in the water.</summary>
    public const float BoatDraft = 0.3f, HorseDraft = 1.3f;
    private const float HorseAcceleration = 14f, BoatAcceleration = 5f, HorseSwimSpeed = 2.5f;
    /// <summary>What a horse or a boat with someone on it takes up. More than someone on foot, so that no horse fits through a door.</summary>
    public const float RiderRadius = 0.6f, RiderHeight = 2.5f;

    /// <summary>One tick of someone on a horse or in a boat. They can't do anything else there.</summary>
    /// <param name="fast">Whether they are in a hurry.</param>
    private static void Ride(ref MoveState s, Vector3 direction, bool fast, bool jump, ref Vector3 feet, float surface, Vector3 flow, ICollisionWorld narrow, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;
        // Whoever only sits in a boat goes where it goes.
        if (s.Burden == Burden.Seat)
        {
            s.Velocity = Vector3.Zero;
            (s.AirTicks, s.JumpWait) = (0, 0);
            s.Set(MoveFlags.Grounded, true);
            s.Recover(StaminaRecovery);
            return;
        }
        var world = narrow.Riding;
        bool boat = s.Burden == Burden.Boat, team = s.Burden == Burden.Team, grounded = s.Grounded, moving = direction != Vector3.Zero;
        float draft = boat ? BoatDraft : HorseDraft;
        Vector3 start = feet, horizontal = new(s.Velocity.X, 0f, s.Velocity.Z);
        float vertical = s.Velocity.Y;
        // Whatever swims rests on the ground only where the water is too shallow for it.
        if (surface - feet.Y > draft - 0.05f)
        {
            float speed = boat ? RowSpeed : HorseSwimSpeed;
            horizontal = Approach(horizontal, direction * (speed * s.Pace) + flow * (boat ? BoatDrift : 1f), (boat ? BoatAcceleration : AirAcceleration) * dt);
            float rise = Math.Clamp((surface - draft - feet.Y) * 5f, -3f, 3f);
            vertical = Approach(new Vector3(0f, vertical, 0f), new Vector3(0f, rise, 0f), 60f * dt).Y;
            Float(ref feet, ref horizontal, vertical, world);
            (vertical, grounded) = (0f, true);
        }
        else
        {
            bool road = !boat && narrow.OnRoad(feet);
            float speed = (boat ? BeachedSpeed : team ? TeamSpeed : fast ? GallopSpeed : TrotSpeed) * (road ? RoadSpeed : 1f)
                * WadeFactor(boat || !(surface > feet.Y) ? 0f : surface - feet.Y);
            horizontal = Approach(horizontal, direction * (speed * s.PaceOn(road)), (grounded ? HorseAcceleration * (moving ? 1f : 1.6f) : AirAcceleration) * dt);
            if (jump && !team && !boat && grounded)
            {
                vertical = JumpSpeed;
                grounded = false;
                s.AirTicks = byte.MaxValue;
            }
            if (grounded)
            {
                vertical = 0f;
                Vector3 before = feet;
                bool blocked = SlideAlongGround(ref feet, ref horizontal, world, RiderStep);
                grounded = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
                if (grounded)
                    feet += floor.Travel;
                else if (feet.Y > before.Y + StepHeight)
                    feet.Y = before.Y + StepHeight;
                if ((blocked || horizontal == Vector3.Zero) && grounded && Vector3.DistanceSquared(feet, before) < StuckDistance * StuckDistance)
                    feet = before;
            }
            else
            {
                vertical = MathF.Max(vertical - Gravity * dt, -MaxFallSpeed);
                grounded = SlideThroughAir(ref feet, ref horizontal, ref vertical, world, out _);
            }
        }
        s.Recover(StaminaRecovery);
        if (team)
            Haul(ref s, start, ref feet, ref horizontal, grounded, narrow, frames, tick);
        // A horse looks where it goes, and not at once where it is told to.
        if (moving)
            s.Facing = TurnTo(s.Facing, MathF.Atan2(-direction.X, -direction.Z), (boat ? 1.6f : 6f) * dt);
        s.AirTicks = grounded ? (byte)0 : s.AirTicks == byte.MaxValue ? byte.MaxValue : (byte)(s.AirTicks + 1);
        s.JumpWait = 0;
        s.Set(MoveFlags.Grounded, grounded);
        s.Set(MoveFlags.Sprinting, fast && !boat);
        s.Velocity = horizontal with { Y = vertical };
    }

    /// <summary>The rounded shape of a rider must get further over an edge than that of someone on foot.</summary>
    private const float RiderStep = 0.24f;

    private static float TurnTo(float from, float to, float most)
    {
        float turn = MathF.IEEERemainder(to - from, MathF.Tau);
        return MathF.IEEERemainder(from + Math.Clamp(turn, -most, most), MathF.Tau);
    }

    /// <summary>Moves something through the water, along whatever is in the way.</summary>
    private static void Float(ref Vector3 feet, ref Vector3 horizontal, float vertical, ICollisionWorld world)
    {
        Vector3 velocity = horizontal with { Y = vertical }, motion = velocity * SimConfig.TickDelta;
        for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-8f; i++)
        {
            if (!world.Sweep(feet, motion, out var hit))
            {
                feet += motion;
                break;
            }
            feet += hit.Travel;
            // Only as steep as they could walk up. Otherwise it stops there.
            Vector3 normal = hit.Normal.Y >= MinFloorY || hit.Normal.Y <= 0f ? hit.Normal : Vector3.Normalize(hit.Normal with { Y = 0f });
            Vector3 left = motion - hit.Travel;
            motion = left - normal * MathF.Min(0f, Vector3.Dot(left, normal));
            velocity -= normal * MathF.Min(0f, Vector3.Dot(velocity, normal));
        }
        horizontal = velocity with { Y = 0f };
    }
}
