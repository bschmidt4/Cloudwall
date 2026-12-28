using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.Sim;

/// <summary>A ballista on a ship. Its bolt sticks in other ships, and the rope on it pulls both together.</summary>
/// <param name="Aims">How it is aimed, loaded and shot, like a cannon without powder.</param>
/// <param name="Length">How long the rope is.</param>
/// <param name="Reel">How fast it pulls two ships together, in meters a second.</param>
/// <param name="CutTicks">How long it takes to cut through.</param>
/// <param name="Stab">What a bolt does to people it goes through.</param>
/// <param name="Drag">How fast it then pulls them over, in meters a second.</param>
public sealed record BallistaRules(CannonRules Aims, float Length, float Reel, int CutTicks, float Stab, float Drag);

/// <summary>
/// A bolt with a rope: in the air, stuck in a ship and holding it, or still stuck there after the rope was cut, with what is left of that hanging
/// from it. With neither a flight nor a ship to stick in, it is gone.
/// </summary>
/// <param name="Id">Every bolt has its own.</param>
/// <param name="Ballista">The piece that its rope comes from, or 0 once that was cut.</param>
/// <param name="From">The ship with that, or 0.</param>
/// <param name="Arrow">The bolt while it flies, and otherwise 0.</param>
/// <param name="To">The ship that it sticks in, or 0.</param>
/// <param name="At">Where it went into that, along its own axes.</param>
/// <param name="Way">Which way it points there.</param>
/// <param name="Who">The player it went through, who is dragged to the ballista, or 0.</param>
/// <param name="Catch">The kind of whoever else it caught, plus 1, or 0. <paramref name="At"/> is where that was then, along the axes of the ship with the ballista.</param>
/// <param name="Since">When that was.</param>
public readonly record struct ShipRope(uint Id, uint Ballista, ushort From, uint Arrow, ushort To, Vector3 At, Vector3 Way, uint Who = 0, byte Catch = 0, uint Since = 0)
{
    public bool Gone => Arrow == 0 && To == 0 && Who == 0 && Catch == 0;
    /// <summary>How much rope is left between that place and the chest of someone who was pulled all the way over, and hangs there beside the ship.</summary>
    public const float Hangs = 2.7f;

    /// <summary>What the rope of a ballista runs over beyond the side of the ship.</summary>
    public static Vector3 Goal(Building.Building hull, Piece gun) => ShipCannon.Middle(hull, gun) + CannonRules.Way(ShipCannon.Straight(gun), 0f) * 2.1f + new Vector3(0f, 0.3f, 0f);

    /// <summary>Where someone is who was caught, along the axes of the ship that pulls them over.</summary>
    /// <param name="to">What <see cref="Goal"/> says.</param>
    /// <param name="feet">How far their chest is above their feet, which is what this gives.</param>
    public Vector3 CaughtAt(Vector3 to, double tick, float drag, float feet = Locomotion.ChestHeight)
    {
        Vector3 goal = to - new Vector3(0f, Hangs + feet, 0f), way = goal - At;
        float far = way.Length(), gone = (float)Math.Max(0.0, tick - Since) * SimConfig.TickDelta * drag;
        return far < 0.01f || gone >= far ? goal : At + way * (gone / far);
    }
    /// <summary>Whether it ties two ships together.</summary>
    public bool Holds => From != 0 && To != 0;
    /// <summary>How long a bolt is, and how much of that comes out on the other side of a wall.</summary>
    public const float Bolt = 2.2f, Through = 0.75f;
    public Vector3 Tail => At + Way * (Through - Bolt);


    /// <summary>How near a rope someone has to be to cut it. Whoever stands behind the wall that its bolt is in reaches around it.</summary>
    public const float Reach = 3f;

    /// <summary>How far someone with their feet there would have to reach to touch a rope between two places: down to their knees, or up above their head.</summary>
    public static float ReachTo(Vector3 feet, Vector3 from, Vector3 to) =>
        MathF.Min(DistanceTo(feet + new Vector3(0f, 0.5f, 0f), from, to), MathF.Min(DistanceTo(feet + new Vector3(0f, 1.1f, 0f), from, to), DistanceTo(feet + new Vector3(0f, 2f, 0f), from, to)));

    /// <summary>How far a place is from the straight line between its ends.</summary>
    public static float DistanceTo(Vector3 place, Vector3 from, Vector3 to)
    {
        Vector3 along = to - from;
        float share = along.LengthSquared() < 0.01f ? 0f : Math.Clamp(Vector3.Dot(place - from, along) / along.LengthSquared(), 0f, 1f);
        return Vector3.Distance(place, from + along * share);
    }

    /// <summary>Where it begins and ends in the world, or null if one of the ships isn't known.</summary>
    public (Vector3 From, Vector3 To)? Ends(FrameTable frames, double tick)
    {
        uint id = Ballista;
        if (!Holds || frames.Ship(From) is not { Hull: { } hull } ship || frames.Ship(To) is not { } other || hull.Buildings.Values.FirstOrDefault() is not { } home || hull.Find(id)?.Piece is not { } piece)
            return null;
        return (ship.PlacedAt(tick, frames).ToWorld(ShipCannon.Middle(home, piece)), other.PlacedAt(tick, frames).ToWorld(Tail));
    }

    /// <summary>The space between two hulls, seen from above, and the way from the first to the other. Less than 0 if they overlap.</summary>
    public static (float Gap, Vector3 Way) Between(SolidBox[] mine, in Placed at, SolidBox[] theirs, in Placed there)
    {
        (float best, Vector3 way) = (float.MaxValue, default);
        foreach (var a in mine)
        {
            Vector3 middle = at.ToWorld(a.Center), local = there.ToLocal(middle);
            foreach (var b in theirs)
            {
                var half = b.Size / 2f;
                Vector3 off = new(b.Center.X + Math.Clamp(local.X - b.Center.X, -half.X, half.X) - local.X, 0f, b.Center.Z + Math.Clamp(local.Z - b.Center.Z, -half.Z, half.Z) - local.Z);
                if (off.Length() is var far && far - a.Size.X / 2f < best)
                    (best, way) = (far - a.Size.X / 2f, far > 0.01f ? there.Out(off / far) : default);
            }
        }
        return (best, way);
    }
}
