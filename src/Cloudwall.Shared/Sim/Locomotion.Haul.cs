using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>Something large that a character has hold of. They can only walk until they let go.</summary>
public enum Burden : byte
{
    None, Shoulder, Cart,
    /// <summary>They ride a horse.</summary>
    Horse,
    /// <summary>The horse they ride pulls a cart.</summary>
    Team,
    /// <summary>They row a boat.</summary>
    Boat,
    /// <summary>They sit in a boat that someone else rows.</summary>
    Seat,
    /// <summary>They ride something that flies, with both hands free to fight. Their place is that of their own feet, see <see cref="Locomotion.FlyerBelow"/>.</summary>
    Flyer,
    /// <summary>They stand at the helm of a ship and steer it. Whatever they press is for the ship.</summary>
    Helm,
}

public static class Burdens
{
    public static bool Pulls(this Burden b) => b is Burden.Cart or Burden.Team;
    /// <summary>Whether they are on a horse or in a boat.</summary>
    public static bool Rides(this Burden b) => b is >= Burden.Horse and <= Burden.Seat;
    /// <summary>Whether they are on anything at all.</summary>
    public static bool Mounted(this Burden b) => b is >= Burden.Horse and <= Burden.Flyer;
    /// <summary>Whether they can keep hold of it there. Large things can be carried aboard a ship, but not to an island, and carts stay on the land.</summary>
    public static bool Allows(this Burden b, ushort frame) => b switch
    {
        Burden.Helm => FrameTable.IsShip(frame),
        Burden.Shoulder => frame == 0 || FrameTable.IsShip(frame),
        _ => frame == 0,
    };
}

public static partial class Locomotion
{
    /// <summary>The steepest rise a cart can be pulled up: about 24 degrees.</summary>
    private const float MaxCartRise = 0.45f;
    /// <summary>The same on bare rock, for caves. A cart that rolled into one has to come out again.</summary>
    private const float MaxRockRise = 0.95f;
    /// <summary>How deep the wheels can go into water.</summary>
    private const float MaxCartDepth = 0.8f;
    private const float WheelLift = 0.35f, WheelDrop = 0.6f;
    private const float MaxCartStep = 0.32f;
    /// <summary>A horse is longer than a person, so its cart stays further back.</summary>
    private const float HorseLength = 0.6f;
    /// <summary>Someone who gets this far from the end of the shafts, or this far above or below the wheels, has lost hold.</summary>
    private const float CartSlip = 1.6f, MaxCartTilt = 2.2f;

    /// <summary>
    /// Pulls the cart along behind a character, or pushes it back when they walk into it. If the wheels can't follow, the
    /// character stays where they were.
    /// </summary>
    /// <param name="before">Where they stood before this step.</param>
    private static void Haul(ref MoveState s, Vector3 before, ref Vector3 feet, ref Vector3 velocity, bool grounded, ICollisionWorld world, FrameTable frames, double tick)
    {
        static Vector3 Flat(Vector3 v) => v with { Y = 0f };
        // Someone may have raised or dug away the ground below the wheels.
        float buried = world.GroundAt(s.Axle) - s.Axle.Y;
        if (buried is > 0.05f and < MaxBuried)
            s.Axle.Y += buried;
        else if (world.SweepWheels(s.Axle, new Vector3(0f, -MaxCartTilt, 0f), out var below))
            s.Axle += below.Travel;
        // A ship came in under it.
        if (OverShip(s.Axle, world, frames, tick))
        {
            s.Unhitch();
            return;
        }
        Vector3 to = Flat(feet - s.Axle);
        float distance = to.Length();
        float more = s.Burden == Burden.Team ? HorseLength : 0f, shortest = CartShape.Shortest + more, longest = CartShape.Longest + more;
        if (distance > longest + CartSlip || distance < 0.2f || MathF.Abs(feet.Y - s.Axle.Y) > MaxCartTilt)
        {
            s.Unhitch();
            return;
        }
        // More than the longest pulls it along, less than the shortest pushes it back.
        float gap = distance - Math.Clamp(distance, shortest, longest);
        if (gap == 0f)
            return;
        Vector3 motion = to / distance * Math.Clamp(gap, -MaxCartStep, MaxCartStep);
        if (Roll(ref s.Axle, motion, world, frames, tick))
            return;
        // It is stuck, so only let them move in a way that slackens the shafts.
        float gapBefore = Flat(before - s.Axle).Length();
        gapBefore -= Math.Clamp(gapBefore, shortest, longest);
        if (MathF.Abs(gap) <= MathF.Abs(gapBefore))
            return;
        if (!grounded)
        {
            s.Unhitch();
            return;
        }
        feet = before;
        velocity = Vector3.Zero;
    }

    /// <summary>Whether the first solid thing right below a place is a ship.</summary>
    private static bool OverShip(Vector3 at, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float above = 0.5f, below = 0.8f;
        foreach (var ship in frames.Ships)
            if (ship.Contains(ship.PlacedAt(tick, frames).ToLocal(at), alreadyAboard: true))
                return world.Ray(at + new Vector3(0f, above, 0f), at - new Vector3(0f, below, 0f), out _, out ushort found) && found != 0;
        return false;
    }

    /// <summary>
    /// Horses, boats and carts stay on the land, as a ship would fly off from under them. They stop before a deck, and whoever comes down
    /// on one with them loses hold of them.
    /// </summary>
    /// <param name="stood">Whether they were on the ground before this step, which was at <paramref name="before"/>.</param>
    private static void KeepOffShips(ref MoveState s, bool stood, Vector3 before, ref Vector3 feet, ICollisionWorld world, FrameTable frames, double tick)
    {
        // Whoever only sits in a boat goes where it goes.
        if (!(s.Burden.Pulls() || s.Burden.Rides()) || s.Burden == Burden.Seat || !s.Grounded || !OverShip(feet, world, frames, tick))
            return;
        if (stood && !OverShip(before, world, frames, tick))
            (feet, s.Velocity) = (before, Vector3.Zero);
        else
            s.LetGo();
    }

    /// <summary>Rolls the wheels over the ground. Returns false, and leaves them alone, if something is in the way.</summary>
    private static bool Roll(ref Vector3 axle, Vector3 motion, ICollisionWorld world, FrameTable frames, double tick)
    {
        Vector3 p = axle, lift = new(0f, WheelLift, 0f);
        p += world.SweepWheels(p, lift, out var up) ? up.Travel : lift;
        if (world.SweepWheels(p, motion, out _))
            return false;
        p += motion;
        // No floor means a drop too high for the wheels, such as the edge of the world.
        if (!world.SweepWheels(p, new Vector3(0f, -(p.Y - axle.Y) - WheelDrop, 0f), out var down) || down.Normal.Y < MinFloorY)
            return false;
        p += down.Travel;
        if (OverShip(p, world, frames, tick))
            return false;
        float rise = -(down.Normal.X * motion.X + down.Normal.Z * motion.Z) / (down.Normal.Y * motion.Length());
        // One that is too deep already may still come out toward the shore.
        float depth = world.WaterAt(p, out _) - p.Y;
        // Below ground, where no height of it is known, there may be no other way out.
        if (rise > (float.IsNaN(world.GroundAt(p)) ? MaxRockRise : MaxCartRise) && p.Y > axle.Y || depth > MaxCartDepth && !(depth < world.WaterAt(axle, out _) - axle.Y))
            return false;
        axle = p;
        return true;
    }
}
