using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What a ship is meant to do now.</summary>
/// <param name="Speed">Along its own axes: ahead is -Z.</param>
public readonly record struct ShipWish(Vector3 Speed, float Spin);

/// <summary>What a ship can do. All in meters or radians and seconds.</summary>
public sealed record ShipLimits(float Faster = 1.5f, float Slower = 2f, float Climb = 1.5f, float Sideways = 5f, float Twist = 0.3f);

/// <summary>Turns what a ship is meant to do into the stretches of its way.</summary>
public static class ShipHelm
{
    /// <summary>Everything is decided this many ticks before it happens, so that everyone hears of it in time.</summary>
    public const uint Lead = 8;
    /// <summary>How often the way may change when the wish did, and how often it does while it goes on in a curve.</summary>
    public const uint Soonest = 2, Often = 6;
    /// <summary>For how long a stretch speeds up, slows down or turns harder, at most and at least.</summary>
    private const byte Lasts = 15, Shortest = 3;

    /// <summary>The next stretch from this tick on, or null if the last one is still right.</summary>
    /// <param name="changed">Whether the wish is a new one.</param>
    public static ShipLeg? Next(in ShipLeg last, uint head, in ShipWish wish, bool changed, ShipLimits limits, FrameTable frames)
    {
        const float nearly = 0.02f, nearlyTurned = 0.002f;
        if (head < last.Start + (changed ? Soonest : Often))
            return null;
        Placed at = last.PlacedAt(head, frames);
        if (last.Parent != 0)
            at = at with { Middle = at.Middle - frames.At(last.Parent, head).Middle, Speed = at.Speed - frames.At(last.Parent, head).Speed };
        // The last stretch before it does what it should is only as long as that takes, or it would never quite get there.
        byte lasts = Lasts;
        if (wish.Spin == 0f)
        {
            float needs = MathF.Abs(at.Spin) / limits.Twist;
            var then = new Placed(default, at.Yaw + at.Spin * needs / 2f, default, 0f);
            Vector3 less = then.In(at.Speed) - wish.Speed;
            needs = MathF.Max(needs, MathF.Max(MathF.Abs(less.X) / limits.Sideways, MathF.Max(MathF.Abs(less.Y) / limits.Climb, MathF.Abs(less.Z) / MathF.Min(limits.Faster, limits.Slower))));
            lasts = (byte)Math.Clamp(MathF.Ceiling(needs * SimConfig.TickRate), Shortest, Lasts);
        }
        float over = lasts / (float)SimConfig.TickRate, spin = at.Spin, twist = 0f;
        if (MathF.Abs(wish.Spin - spin) < nearlyTurned)
            spin = wish.Spin;
        else
            twist = Math.Clamp((wish.Spin - spin) / over, -limits.Twist, limits.Twist);
        // Goes by where it looks once this stretch is over, or it would always lag behind in a curve.
        var later = new Placed(default, at.Yaw + spin * over + twist * over * over / 2f, default, 0f);
        Vector3 want = later.Out(wish.Speed), speed = at.Speed, push = default;
        if (Vector3.Distance(want, speed) < nearly)
            speed = want;
        else
        {
            Vector3 along = later.In((want - speed) / over), now = later.In(speed);
            float ahead = now.Z * along.Z >= 0f ? limits.Faster : limits.Slower;
            push = later.Out(new Vector3(Math.Clamp(along.X, -limits.Sideways, limits.Sideways), Math.Clamp(along.Y, -limits.Climb, limits.Climb), Math.Clamp(along.Z, -ahead, ahead)));
        }
        if (push == default && twist == 0f && spin == at.Spin && speed == at.Speed && (last.Push == default && last.Twist == 0f || head >= last.Start + last.Lasts))
            return null;
        return new ShipLeg(head, last.Parent, at.Middle, at.Yaw, speed, spin, push, twist, lasts);
    }
}
