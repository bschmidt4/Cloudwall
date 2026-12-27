using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>A log or trunk that is moving.</summary>
/// <param name="Turning">Around which axis it turns, as long as it turns radians per second.</param>
public readonly record struct RollingLog(ObjectForm Form, ObjectPose Pose, Vector3 Velocity, Vector3 Turning)
{
    /// <summary>The nearest points of it and of someone standing somewhere.</summary>
    /// <param name="arm">From the middle of the log to the point on its axis.</param>
    /// <returns>From there to the axis of the person.</returns>
    public static Vector3 Apart(in ObjectForm form, in ObjectPose now, Vector3 feet, out Vector3 arm)
    {
        Vector3 axis = Vector3.Transform(Vector3.UnitY, now.Rotation), low = feet + new Vector3(0f, Locomotion.CapsuleRadius, 0f);
        const float high = Locomotion.CapsuleHeight - 2f * Locomotion.CapsuleRadius;
        // The nearest points of two lines: that through the log, and that up through the person.
        Vector3 apart = low - now.Position;
        float slope = axis.Y, along = Vector3.Dot(apart, axis), t = 1f - slope * slope is > 1e-4f and var flat ? (along - apart.Y * slope) / flat : along;
        t = Math.Clamp(t, -form.HalfAxis, form.HalfAxis);
        float up = Math.Clamp((now.Position + axis * t - low).Y, 0f, high);
        t = Math.Clamp(Vector3.Dot(low + new Vector3(0f, up, 0f) - now.Position, axis), -form.HalfAxis, form.HalfAxis);
        arm = axis * t;
        return low + new Vector3(0f, up, 0f) - now.Position - arm;
    }
}

public static partial class Locomotion
{
    /// <summary>How far a log moves someone aside in one tick at most. A fast one goes over them in the end.</summary>
    private const float MostAside = 0.4f;

    /// <summary>
    /// Keeps someone out of logs and trunks that are moving. Those that lie still are solid like the ground, but these are never where the player's
    /// computer thinks they are, so they push instead of being in the way. Whoever rolls gets past them. Call right after each step.
    /// </summary>
    public static void KeepOffWood(ref MoveState s, ICollisionWorld world, IReadOnlyList<RollingLog> logs)
    {
        if (logs.Count == 0 || s.Frame != 0 || s.Dodge > 0 || s.Burden.Rides() || s.Burden == Burden.Flyer)
            return;
        foreach (var log in logs)
        {
            float reach = log.Form.Reach + CapsuleHeight;
            if (Vector3.DistanceSquared(log.Pose.Position, s.Position) > reach * reach)
                continue;
            Vector3 apart = RollingLog.Apart(log.Form, log.Pose, s.Position, out var arm);
            float touches = log.Form.Radius + CapsuleRadius, distance = apart.Length();
            if (distance >= touches)
                continue;
            Vector3 speed = log.Velocity + Vector3.Cross(log.Turning, arm), way;
            float aside;
            if (distance > 0.02f && apart.Y / distance > 0.5f)
                // They stand on it.
                (way, aside) = (apart / distance, touches - distance);
            else
            {
                // Sideways, because nobody can be pushed into the ground.
                var flat = apart with { Y = 0f };
                if (flat.Length() is var far && far < 0.02f)
                    flat = speed with { Y = 0f } is var ahead && ahead.Length() > 0.1f ? ahead : Vector3.Cross(Vector3.Transform(Vector3.UnitY, log.Pose.Rotation), Vector3.UnitY) + new Vector3(1e-3f, 0f, 0f);
                way = Vector3.Normalize(flat with { Y = 0f });
                aside = MathF.Sqrt(MathF.Max(0f, touches * touches - apart.Y * apart.Y)) - far;
            }
            Vector3 push = way * MathF.Min(aside, MostAside);
            s.Position += world.Sweep(s.Position, push, out var hit) ? hit.Travel : push;
            if (Vector3.Dot(s.Velocity - speed, way) is < 0f and var into)
                s.Velocity -= way * into;
            if (way.Y > 0.5f && !s.Swimming && !s.Climbing)
            {
                s.Set(MoveFlags.Grounded, true);
                s.AirTicks = 0;
            }
        }
    }
}
