using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>Where a loose object is and how it is turned, in world space.</summary>
public readonly record struct ObjectPose(Vector3 Position, Quaternion Rotation)
{
    /// <param name="turn">The packed rotation. Packing a rounded one again can give a slightly different answer.</param>
    public void Write(PacketWriter w, uint turn)
    {
        w.Vector3(Position);
        w.UInt32(turn);
    }

    public static ObjectPose Read(ref PacketReader r) => new(r.Vector3(), PackedRotation.Unpack(r.UInt32()));

    public static ObjectPose Blend(in ObjectPose a, in ObjectPose b, float k) =>
        new(Vector3.Lerp(a.Position, b.Position, k), Quaternion.Slerp(a.Rotation, b.Rotation, k));
}

public enum ObjectKind : byte
{
    Log,
    /// <summary>Dropped items. Players can walk through these.</summary>
    Drop,
}

/// <summary>A log lies along its own Y axis. Its ends are rounded for collision, which rolls more steadily.</summary>
public static class LogShape
{
    public const float Length = 3f, Radius = 0.28f;
}

/// <summary>A bundle of dropped items.</summary>
public static class DropShape
{
    public const float Width = 0.4f, Height = 0.3f;
}

/// <summary>Fits a rotation into 4 bytes, accurate to about 0.2 degrees.</summary>
public static class PackedRotation
{
    // The largest of the four numbers can be worked out from the others, which are never above 0.7071.
    private const float Limit = 0.70710678f;
    private const int Steps = 1023;

    public static uint Pack(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        ReadOnlySpan<float> v = [q.X, q.Y, q.Z, q.W];
        int largest = 0;
        for (int i = 1; i < 4; i++)
            if (MathF.Abs(v[i]) > MathF.Abs(v[largest]))
                largest = i;
        float sign = v[largest] < 0f ? -1f : 1f;
        uint packed = (uint)largest;
        for (int i = 0; i < 4; i++)
            if (i != largest)
                packed = packed << 10 | (uint)Math.Clamp(MathF.Round((v[i] * sign / Limit + 1f) * 0.5f * Steps), 0f, Steps);
        return packed;
    }

    public static Quaternion Unpack(uint packed)
    {
        int largest = (int)(packed >> 30);
        Span<float> v = stackalloc float[4];
        float sum = 0f;
        for (int i = 3; i >= 0; i--)
        {
            if (i == largest)
                continue;
            v[i] = ((packed & Steps) / (float)Steps * 2f - 1f) * Limit;
            sum += v[i] * v[i];
            packed >>= 10;
        }
        v[largest] = MathF.Sqrt(MathF.Max(0f, 1f - sum));
        return Quaternion.Normalize(new Quaternion(v[0], v[1], v[2], v[3]));
    }
}
