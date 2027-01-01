using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// Where things that stand by themselves can be set up, such as workbenches, campfires, carts and boats. The server decides with it, and the client
/// shows the same place beforehand.
/// </summary>
public static class Standing
{
    /// <summary>How far in front of someone a bench or fire goes.</summary>
    public const float Nearest = 1.5f, Furthest = 3f;

    /// <summary>A level place in a direction from someone, or null if it is too steep, too deep in water, or something solid is in the way.</summary>
    /// <param name="yaw">The direction.</param>
    /// <param name="ahead">How far away. Only for benches and fires, as the others need a certain distance.</param>
    /// <param name="turned">How it is turned from facing them. For benches and fires too.</param>
    public static ObjectPose? Spot(ICollisionWorld world, Vector3 feet, ObjectForm form, float yaw, float ahead = Nearest, float turned = 0f)
    {
        if (form.Rideable)
            return Afloat(world, feet, form, yaw);
        (float sin, float cos) = MathF.SinCos(yaw);
        Vector3 forward = new(-sin, 0f, -cos), side = new(cos, 0f, -sin);
        if (form.Wheeled)
            return LevelGround(world, feet, forward, side, CartShape.Longest, CartShape.Longest + CartShape.Length / 2f - Locomotion.CapsuleRadius, CartShape.Width / 2f - Locomotion.CapsuleRadius) is { } under
                ? CartShape.Pose((feet + forward * CartShape.Longest) with { Y = under }, feet) : null;
        ahead = Math.Clamp(ahead, Nearest, Furthest);
        (sin, cos) = MathF.SinCos(yaw + turned);
        return LevelGround(world, feet, forward, new(cos, 0f, -sin), ahead, ahead, form.Length / 2f - Locomotion.CapsuleRadius) is { } ground
            ? new ObjectPose((feet + forward * ahead) with { Y = ground }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw + turned)) : null;
    }

    /// <summary>Tries the way with a person's own shape: somewhat up, ahead, and down onto the ground.</summary>
    private static float? LevelGround(ICollisionWorld world, Vector3 feet, Vector3 forward, Vector3 side, float ahead, float clear, float half)
    {
        const float lift = 0.6f;
        Vector3 up = new(0f, lift, 0f);
        if (world.Sweep(feet, up, out _))
            return null;
        float lowest = float.MaxValue, highest = float.MinValue, middle = 0f;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 start = feet + up, aside = side * (half * i);
            if (i != 0 && world.Sweep(start, aside, out _))
                return null;
            start += aside;
            if (world.Sweep(start, forward * clear, out _))
                return null;
            start += forward * ahead;
            if (!world.Sweep(start, new Vector3(0f, -2f * lift, 0f), out var floor) || floor.Normal.Y < 0.8f)
                return null;
            float height = start.Y + floor.Travel.Y;
            (lowest, highest) = (MathF.Min(lowest, height), MathF.Max(highest, height));
            if (i == 0)
                middle = height;
            if (world.WaterAt(start with { Y = height }, out _) > height + 0.3f)
                return null;
        }
        return highest - lowest < 0.5f ? middle : null;
    }

    /// <summary>For boats and horses, on the water or beside it.</summary>
    private static ObjectPose? Afloat(ICollisionWorld world, Vector3 feet, ObjectForm form, float yaw)
    {
        const float lift = 0.6f;
        float draft = form.Kind == ObjectKind.Boat ? form.Hull.Draft : 0.3f, ahead = MathF.Max(2.6f, form.Reach + 0.8f);
        (float sin, float cos) = MathF.SinCos(yaw);
        Vector3 forward = new(-sin, 0f, -cos), start = feet + new Vector3(0f, lift, 0f);
        if (world.Sweep(feet, new Vector3(0f, lift, 0f), out _) || world.Sweep(start, forward * (ahead + 1f), out _))
            return null;
        Vector3 at = start + forward * ahead;
        float? floor = world.Sweep(at, new Vector3(0f, -2.5f, 0f), out var hit) && hit.Normal.Y > 0.7f ? at.Y + hit.Travel.Y : null;
        float water = world.WaterAt(at, out _) - draft;
        if (floor == null && float.IsNaN(water))
            return null;
        at.Y = floor is { } ground && !(water > ground) ? ground : water;
        return MathF.Abs(at.Y - feet.Y) > 1.8f ? null : MountShape.Pose(at, yaw);
    }
}
