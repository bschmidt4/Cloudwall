using System.Numerics;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.Sim;

/// <summary>What it takes to load a gun that is held in both hands. Loaded, it is another kind of item, so everything that happens to items also keeps the ball in it.</summary>
/// <param name="Into">What it is once it is loaded.</param>
public sealed record GunLoad(ItemKind Into, ItemKind Powder, ItemKind Ball, int Ticks)
{
    public IReadOnlyList<(ItemKind Kind, int Count)> Needs => [(Powder, 1), (Ball, 1)];
}

/// <summary>A cannon is pulled like a cart, and points away from whoever pulls it. The ball in it is its cargo.</summary>
/// <param name="Powder">What it takes for one shot, and how much.</param>
/// <param name="Damage">What it does to whoever or whatever is hit, built things too.</param>
/// <param name="Speed">In meters a second.</param>
/// <param name="Turn">How far to each side it can aim without being turned, in degrees.</param>
/// <param name="Lowest">How far up it can aim, in degrees.</param>
public sealed record CannonRules(ItemKind Powder, int PowderEach, ItemKind Ball, int LoadTicks, float Damage, float Speed, float Turn, float Lowest, float Highest)
{
    public IReadOnlyList<(ItemKind Kind, int Count)> Needs => PowderEach > 0 ? [(Powder, PowderEach), (Ball, 1)] : [(Ball, 1)];

    /// <summary>What the barrel turns around, above the spot between the wheels, and how far its end is from there.</summary>
    public const float Pivot = 1f, Muzzle = 1.75f;

    /// <summary>The nearest it can aim to where someone looks.</summary>
    public (float Yaw, float Pitch) Aim(in ObjectPose pose, float yaw, float pitch)
    {
        // It is pulled along its -Z, so the barrel points along +Z.
        Vector3 along = Vector3.Transform(Vector3.UnitZ, pose.Rotation);
        return Aim(MathF.Atan2(-along.X, -along.Z), yaw, pitch);
    }

    /// <param name="straight">The way it points while nobody aims it.</param>
    public (float Yaw, float Pitch) Aim(float straight, float yaw, float pitch)
    {
        float side = Turn * MathF.PI / 180f;
        return (straight + Math.Clamp(MathF.IEEERemainder(yaw - straight, MathF.Tau), -side, side), Math.Clamp(pitch, Lowest * MathF.PI / 180f, Highest * MathF.PI / 180f));
    }

    /// <summary>Which way to look to hit something, with how far the ball falls on the way.</summary>
    public (float Yaw, float Pitch) Towards(in ObjectPose pose, Vector3 at) => Towards(Middle(pose), at);

    /// <param name="middle">What the barrel turns around.</param>
    /// <param name="moving">How fast the cannon itself moves, which carries the ball along.</param>
    public (float Yaw, float Pitch) Towards(Vector3 middle, Vector3 at, Vector3 moving = default)
    {
        float pitch = 0f, seconds = 0f;
        Vector3 to = at - middle;
        for (int i = 0; i < 4; i++)
        {
            to = at - middle - moving * seconds;
            float far = MathF.Max(0.1f, new Vector2(to.X, to.Z).Length());
            seconds = far / (Speed * MathF.Cos(pitch));
            pitch = Math.Clamp(MathF.Atan2(to.Y + ArrowFlight.Gravity / 2f * seconds * seconds, far), -1.4f, 1.4f);
        }
        return (MathF.Atan2(-to.X, -to.Z), pitch);
    }

    public static Vector3 Middle(in ObjectPose pose) => pose.Position + new Vector3(0f, Pivot, 0f);

    public static Vector3 Way(float yaw, float pitch)
    {
        (float sin, float cos) = MathF.SinCos(yaw);
        (float up, float level) = MathF.SinCos(pitch);
        return new Vector3(-sin * level, up, -cos * level);
    }
}
