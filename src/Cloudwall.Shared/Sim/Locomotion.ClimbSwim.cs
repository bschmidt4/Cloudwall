using System.Numerics;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    public const float ClimbSpeed = 1.8f;
    public const float SwimSpeed = 2.4f;
    public const float FastSwimSpeed = 4f;

    /// <summary>Full stamina lasts about 14 seconds of climbing, or 25 m.</summary>
    private const int ClimbCost = 7;
    private const int HangCost = 2;
    private const int LeapCost = 300;
    /// <summary>More than climbing the same height costs, so bouncing between two walls gains nothing.</summary>
    private const int JumpOffCost = 150;
    private const int SwimCost = 5;
    private const int FastSwimCost = 14;
    private const int FloatCost = 1;

    /// <summary>Feet this far under the surface means out of depth.</summary>
    private const float SwimDepth = 1.45f;
    public const float FloatDepth = 1.35f;
    private const float OutOfWater = 0.2f;
    /// <summary>Falling faster than this, there is no catching hold of a wall.</summary>
    private const float MaxGrabSpeed = 14f;
    /// <summary>Overhangs steeper than this can't be climbed.</summary>
    private const float MaxOverhang = -0.35f;
    private const float WallReach = 0.7f;
    /// <summary>How far above their feet climbers get their hands onto a ledge. From there they pull themselves up at once.</summary>
    public const float VaultReach = 1.75f;
    private const float VaultPace = 2.3f;

    /// <summary>Wading slows a character down, to half speed when chest deep.</summary>
    private static float WadeFactor(float depth) => 1f - 0.5f * Math.Clamp((depth - 0.4f) / 1f, 0f, 1f);

    private static Vector3 Forward(float yaw) => new(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));

    private static bool IsWall(Vector3 normal) => normal.Y < MinFloorY && normal.Y > MaxOverhang;

    /// <summary>Takes hold of a wall the character is moving into, if it is taller than chest height.</summary>
    private static bool TryGrab(ref MoveState s, Vector3 feet, Vector3 wall, Vector3 wish, ICollisionWorld world)
    {
        if (s.Has(MoveFlags.Exhausted) || !IsWall(wall) || wish == Vector3.Zero)
            return false;
        var toward = new Vector3(-wall.X, 0f, -wall.Z);
        if (toward.LengthSquared() < 0.01f)
            return false;
        toward = Vector3.Normalize(toward);
        if (Vector3.Dot(wish, toward) < 0.5f * wish.Length())
            return false;
        var chest = new Vector3(0f, 0.9f, 0f);
        if (world.Sweep(feet, chest, out _) || !world.Sweep(feet + chest, toward, out var hit) || !IsWall(hit.Normal) || hit.Smooth)
            return false;
        s.Facing = MathF.Atan2(-toward.X, -toward.Z);
        s.Set(MoveFlags.Climbing, true);
        s.Set(MoveFlags.Swimming, false);
        s.Set(MoveFlags.Grounded, false);
        s.Set(MoveFlags.Sprinting, false);
        return true;
    }

    /// <summary>How far above their feet the top of the wall is that someone holds on to, or null if it is out of reach or there is no room on it.</summary>
    public static float? LedgeOver(Vector3 feet, float facing, float reach, ICollisionWorld world)
    {
        Vector3 toward = Forward(facing), up = new(0f, reach, 0f);
        if (world.Sweep(feet, up, out _) || !world.Sweep(feet, toward * WallReach, out var wall))
            return null;
        Vector3 over = toward * (wall.Travel.Length() + CapsuleRadius + 0.1f);
        return !world.Sweep(feet + up, over, out _) && world.Sweep(feet + up + over, -up, out var top) && top.Normal.Y >= MinFloorY && reach + top.Travel.Y is > 0.05f and var rise ? rise : null;
    }

    private static void Climb(ref MoveState s, ref Vector3 feet, Vector2 move, bool jump, bool drop, ICollisionWorld world)
    {
        Vector3 toward = Forward(s.Facing);
        void LetGo(ref MoveState state, Vector3 velocity)
        {
            state.Set(MoveFlags.Climbing, false);
            state.Velocity = velocity;
        }
        if (drop || s.Has(MoveFlags.Exhausted))
        {
            LetGo(ref s, Vector3.Zero);
            return;
        }
        if (jump)
        {
            bool leapUp = move.Y > 0f;
            if (!s.Under(Spell.Spider))
                s.Spend(leapUp ? LeapCost : JumpOffCost);
            LetGo(ref s, leapUp ? new Vector3(0f, 7f, 0f) : toward * -4.5f + new Vector3(0f, 5f, 0f));
            return;
        }

        if (!world.Sweep(feet, toward * WallReach, out var wall))
        {
            // Nothing in front: this is the top, so hop onto it, and not past it if it is only a mast. Otherwise the wall was taken away.
            LetGo(ref s, move.Y > 0f ? toward * 2f + new Vector3(0f, 2.5f, 0f) : Vector3.Zero);
            return;
        }
        // Someone may climb from a cliff onto a wall that is too smooth. A ledge at the top can still be reached.
        if (wall.Smooth && wall.Normal.Y < 0.3f)
        {
            LetGo(ref s, Vector3.Zero);
            return;
        }
        if (wall.Normal.Y >= MinFloorY)
        {
            feet += wall.Travel;
            bool stand = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
            LetGo(ref s, stand ? Vector3.Zero : toward * 3f + new Vector3(0f, 4f, 0f));
            s.Set(MoveFlags.Grounded, stand);
            return;
        }

        Vector3 n = wall.Normal;
        var outward = new Vector3(n.X, 0f, n.Z);
        if (outward.LengthSquared() > 0.01f)
        {
            toward = -Vector3.Normalize(outward);
            s.Facing = MathF.Atan2(-toward.X, -toward.Z);
        }
        if (n.Y < MaxOverhang)
            move.Y = MathF.Min(move.Y, 0f);

        Vector3 up = Vector3.Normalize(Vector3.UnitY - n * n.Y);
        Vector3 right = Vector3.Normalize(Vector3.Cross(toward, up));
        Vector3 before = feet;
        feet += wall.Travel;
        float pace = move.Y > 0f && LedgeOver(feet, s.Facing, VaultReach, world) != null ? VaultPace : 1f;
        Vector3 motion = (up * move.Y * pace + right * move.X) * (ClimbSpeed * (s.Under(Spell.Spider) ? 2f : 1f) * s.Pace * SimConfig.TickDelta);
        for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-8f; i++)
        {
            if (!world.Sweep(feet, motion, out var hit))
            {
                feet += motion;
                break;
            }
            feet += hit.Travel;
            if (hit.Normal.Y >= MinFloorY && move.Y < 0f)
            {
                LetGo(ref s, Vector3.Zero);
                s.Set(MoveFlags.Grounded, true);
                return;
            }
            Vector3 left = motion - hit.Travel;
            motion = left - hit.Normal * MathF.Min(0f, Vector3.Dot(left, hit.Normal));
        }
        // Don't climb sideways or down off the end of the wall. Upward is how you reach the top.
        if (move.Y <= 0f && move != Vector2.Zero && !world.Sweep(feet, toward * WallReach, out _))
            feet = before;

        bool moved = Vector3.DistanceSquared(before, feet) > 1e-6f;
        s.Velocity = (feet - before) / SimConfig.TickDelta;
        if (!s.Under(Spell.Spider))
            s.Spend(moved ? ClimbCost : HangCost);
    }

    private static void Swim(ref MoveState s, ref Vector3 feet, Vector3 direction, bool fast, bool drop, float surface, Vector3 flow, ICollisionWorld world)
    {
        const float dt = SimConfig.TickDelta;
        if (!(surface - feet.Y > OutOfWater))
        {
            // Pushed up out of the water, or carried past the end of it, such as over a waterfall.
            s.Set(MoveFlags.Swimming, false);
            return;
        }
        bool moving = direction != Vector3.Zero;
        if (moving)
            s.Facing = MathF.Atan2(-direction.X, -direction.Z);
        Vector3 horizontal = Approach(new Vector3(s.Velocity.X, 0f, s.Velocity.Z),
            direction * ((fast ? FastSwimSpeed : SwimSpeed) * (s.Under(Spell.Fish) ? 3f : 1f) * s.Pace) + flow, AirAcceleration * dt);
        // Float up to the surface, or slow down after diving in.
        float rise = Math.Clamp((surface - FloatDepth - feet.Y) * 4f, -3f, 3f);
        float vertical = Approach(new Vector3(0f, s.Velocity.Y, 0f), new Vector3(0f, rise, 0f), 40f * dt).Y;

        Vector3 velocity = horizontal with { Y = vertical }, motion = velocity * dt, wall = default;
        bool touchedFloor = false;
        for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-8f; i++)
        {
            if (!world.Sweep(feet, motion, out var hit))
            {
                feet += motion;
                break;
            }
            feet += hit.Travel;
            if (hit.Normal.Y >= MinFloorY)
                touchedFloor = true;
            else
                wall = hit.Normal;
            Vector3 left = motion - hit.Travel;
            motion = left - hit.Normal * MathF.Min(0f, Vector3.Dot(left, hit.Normal));
            velocity -= hit.Normal * MathF.Min(0f, Vector3.Dot(velocity, hit.Normal));
        }
        s.Velocity = velocity;
        s.Spend(s.Under(Spell.Fish) ? 0 : !moving ? FloatCost : fast ? FastSwimCost : SwimCost);
        if (touchedFloor && surface - feet.Y < SwimDepth - 0.05f)
        {
            s.Set(MoveFlags.Swimming, false);
            s.Set(MoveFlags.Grounded, true);
        }
        else if (!drop && TryGrab(ref s, feet, wall, direction, world))
        {
            s.Velocity = Vector3.Zero;
        }
        else if (Vector3.Dot(wall, direction) < -0.3f && surface - feet.Y > OutOfWater + 0.1f)
        {
            // A ledge too low to grab: kick upward to get over it.
            s.Velocity.Y = 2.5f;
        }
    }
}
