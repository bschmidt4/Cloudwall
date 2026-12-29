using System.Numerics;

namespace Cloudwall.Shared.Sim;

public static partial class Locomotion
{
    /// <summary>How fast a glider flies when nobody leans forward or back.</summary>
    public const float GlideSpeed = 9f;
    /// <summary>How much leaning forward or back changes that.</summary>
    private const float GlideLean = 3f;
    private const float GlideTurn = 9f;
    /// <summary>How fast an opening glider stops a fall.</summary>
    private const float GlideBrake = 32f;
    /// <summary>Full stamina lasts 50 seconds.</summary>
    public const int GlideCost = 2;
    /// <summary>How many times faster someone sinks who is out of breath. Still slow enough to land unharmed.</summary>
    public const float GlideTired = 3f;
    /// <summary>Closer to the ground than this, a jump is meant for after landing.</summary>
    private const float LeastGlideHeight = 1.2f;

    /// <summary>How wide a column of rising wind is, and how fast it lifts a glider.</summary>
    public const float WindRadius = 6f, WindLift = 7f;
    private const float WindDrift = 5f;
    /// <summary>The wind fades out over this many meters.</summary>
    private const float WindFade = 6f;

    /// <summary>How fast wind, or the hot air above a fire, lifts a glider at a place, or 0 where there is none.</summary>
    public static float WindAt(FrameTable frames, double tick, Vector3 at)
    {
        foreach (var frame in frames.All)
        {
            if (frame.Wind <= 0f)
                continue;
            Vector3 local = at - frame.PositionAt(tick) - frame.WindFrom;
            float left = frame.Wind - local.Y;
            if (local.X * local.X + local.Z * local.Z < WindRadius * WindRadius && local.Y > -2f && left > 0f)
                return WindLift * MathF.Min(1f, left / WindFade);
        }
        return frames.HotAirAt(at, tick);
    }

    /// <summary>Opens a glider in the air, or folds it again.</summary>
    private static bool TurnGlider(ref MoveState s, Vector3 feet, bool jump, ICollisionWorld world, FrameTable frames, double tick)
    {
        if (s.Gliding && (s.Glider == 0 || s.Down > 0 || s.Burden != Burden.None))
            s.Set(MoveFlags.Gliding, false);
        if (!jump || s.Glider == 0 || s.Down > 0 || s.Stagger > 0 || s.AirTicks <= JumpGraceTicks || !s.Gliding && !MayOpen(s, feet, world, frames, tick))
            return false;
        s.Set(MoveFlags.Gliding, !s.Gliding);
        return true;
    }

    /// <summary>Whether a glider would open up here. A jump above burning grass is enough, as the air there carries them up at once.</summary>
    private static bool MayOpen(in MoveState s, Vector3 feet, ICollisionWorld world, FrameTable frames, double tick) => s.Glider > 0 && !s.Has(MoveFlags.Exhausted)
        && (!world.Sweep(feet, new Vector3(0f, -LeastGlideHeight, 0f), out _) || frames.HotAirAt(feet, tick) > 0f);

    /// <summary>The speed of someone who hangs from a glider.</summary>
    private static (Vector3 Horizontal, float Vertical) Glide(ref MoveState s, Vector3 feet, float vertical, Vector2 move, Vector3 direction, float yaw, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;
        float lift = WindAt(frames, tick, feet);
        Vector3 wish;
        if (lift > 0f)
        {
            // Carried by the wind, people drift wherever they lean, or stay where they are.
            wish = direction * WindDrift;
        }
        else
        {
            float speed = GlideSpeed + GlideLean * move.Y;
            wish = Forward(yaw) * speed;
            s.Spend(GlideCost);
        }
        s.Facing = yaw;
        var horizontal = Approach(s.Velocity with { Y = 0f }, wish, GlideTurn * dt);
        // Diving costs more height than it gains way, and flying slowly doesn't save any. It goes by how fast they really are, or leaning now and then would be free.
        float dive = Math.Clamp((horizontal.Length() - GlideSpeed) / GlideLean, 0f, 1f);
        float down = lift > 0f ? lift : -GlideSpeed / (s.Glider / 10f) * (1f + 0.6f * dive) / s.GlidePace * (s.Has(MoveFlags.Exhausted) ? GlideTired : 1f);
        vertical = vertical < down ? MathF.Min(down, vertical + GlideBrake * dt) : MathF.Max(down, vertical - Gravity * 0.5f * dt);
        return (horizontal, vertical);
    }
}
