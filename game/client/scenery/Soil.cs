using System;
using System.Buffers.Binary;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// What blades of grass need to know about a square of ground, 32 meters wide: how high it lies, and how thickly, how tall and in what color
/// they grow at every meter, and what stands in their way at every half. See game/gpu/sward_pick.glsl.
/// </summary>
public sealed class Soil
{
    public const int Size = 32, Row = Size + 1, Fine = Size * 2;
    public const int Bytes = 16 + Row * Row * 12 + Fine * Fine;

    public (int X, int Z) Key;
    /// <summary>With one more all around, so that slopes match those of the neighbors.</summary>
    private readonly float[] _heights = new float[(Row + 2) * (Row + 2)];
    private readonly float[] _grows = new float[Row * Row], _tall = new float[Row * Row], _dry = new float[Row * Row];
    private readonly Color[] _tint = new Color[Row * Row];
    private readonly byte[] _mask = new byte[Fine * Fine];
    private bool _any;

    /// <summary>Starts on a square with nothing growing there yet.</summary>
    /// <param name="height">How high the ground lies at a point, or NaN where there is none.</param>
    public void Begin((int X, int Z) key, Func<int, int, float> height)
    {
        (Key, _any) = (key, false);
        for (int z = -1; z <= Row; z++)
            for (int x = -1; x <= Row; x++)
                _heights[(z + 1) * (Row + 2) + x + 1] = height(key.X * Size + x, key.Z * Size + z);
        Array.Clear(_grows);
        Array.Fill(_mask, (byte)255);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!float.IsFinite(Height(x, z) + Height(x + 1, z) + Height(x, z + 1) + Height(x + 1, z + 1)))
                    for (int i = 0; i < 4; i++)
                        _mask[(z * 2 + (i >> 1)) * Fine + x * 2 + (i & 1)] = 0;
    }

    /// <param name="x">From -1 to 33</param>
    public float Height(int x, int z) => _heights[(z + 1) * (Row + 2) + x + 1];

    /// <summary>How the ground rises toward higher numbers, in meters for each meter.</summary>
    public (float X, float Z) Slope(int x, int z)
    {
        float here = Height(x, z);
        float Near(int dx, int dz) => Height(x + dx, z + dz) is var h && float.IsFinite(h) ? h : here;
        return ((Near(1, 0) - Near(-1, 0)) / 2f, (Near(0, 1) - Near(0, -1)) / 2f);
    }

    /// <param name="grows">How thickly, from 0 to 1.</param>
    /// <param name="tint">Not as it would be stored in a picture, but as light.</param>
    public void Sow(int x, int z, float grows, float tall, float dry, Color tint)
    {
        int at = z * Row + x;
        (_grows[at], _tall[at], _dry[at], _tint[at]) = (grows, tall, dry, tint);
        _any |= grows > 0f;
    }

    /// <summary>Keeps grass away from under something square.</summary>
    /// <param name="ways">Half its size, along its own sides.</param>
    public void Clear(Vector2 middle, Vector2 ways, float yaw = 0f)
    {
        (float sin, float cos) = MathF.SinCos(yaw);
        Clear(middle, ways.Length(), d => MathF.Abs(d.X * cos - d.Y * sin) < ways.X && MathF.Abs(d.X * sin + d.Y * cos) < ways.Y);
    }

    /// <summary>Keeps grass away from around a point.</summary>
    public void Clear(Vector2 middle, float radius) => Clear(middle, radius, d => d.LengthSquared() < radius * radius);

    private void Clear(Vector2 middle, float reach, Func<Vector2, bool> inside)
    {
        float cx = middle.X - Key.X * Size, cz = middle.Y - Key.Z * Size;
        for (int z = Math.Max((int)((cz - reach) * 2f) - 1, 0); z < Math.Min((int)((cz + reach) * 2f) + 2, Fine); z++)
            for (int x = Math.Max((int)((cx - reach) * 2f) - 1, 0); x < Math.Min((int)((cx + reach) * 2f) + 2, Fine); x++)
                if (inside(new Vector2(x * 0.5f + 0.25f - cx, z * 0.5f + 0.25f - cz)))
                    _mask[z * Fine + x] = 0;
    }

    /// <summary>All of it, the way the graphics card reads it.</summary>
    public byte[] Pack()
    {
        var bytes = new byte[Bytes];
        var to = bytes.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(to, Key.X);
        BinaryPrimitives.WriteInt32LittleEndian(to[4..], Key.Z);
        if (!_any)
            return bytes;
        float low = float.MaxValue, high = float.MinValue;
        for (int z = 0; z < Row; z++)
            for (int x = 0; x < Row; x++)
                if (Height(x, z) is var h && float.IsFinite(h))
                    (low, high) = (MathF.Min(low, h), MathF.Max(high, h));
        float span = MathF.Max(high - low, 0.01f);
        BinaryPrimitives.WriteSingleLittleEndian(to[8..], low);
        BinaryPrimitives.WriteSingleLittleEndian(to[12..], span);
        static byte Part(float share) => (byte)(Math.Clamp(share, 0f, 1f) * 255f + 0.5f);
        static byte Shown(float light) => Part(MathF.Pow(MathF.Max(light, 0f), 1f / 2.2f));
        static short Lean(float slope) => (short)(Math.Clamp(slope, -4f, 4f) * 8191f);
        for (int z = 0; z < Row; z++)
            for (int x = 0; x < Row; x++)
            {
                int i = z * Row + x;
                var at = to[(16 + i * 12)..];
                float h = Height(x, z);
                var slope = Slope(x, z);
                BinaryPrimitives.WriteUInt16LittleEndian(at, float.IsFinite(h) ? (ushort)((h - low) / span * 65535f) : (ushort)0);
                (at[2], at[3]) = (Part(_tall[i]), Part(_dry[i]));
                (at[4], at[5], at[6]) = (Shown(_tint[i].R), Shown(_tint[i].G), Shown(_tint[i].B));
                at[7] = float.IsFinite(h) ? Part(_grows[i]) : (byte)0;
                BinaryPrimitives.WriteInt16LittleEndian(at[8..], Lean(slope.X));
                BinaryPrimitives.WriteInt16LittleEndian(at[10..], Lean(slope.Z));
            }
        _mask.CopyTo(to[(16 + Row * Row * 12)..]);
        return bytes;
    }
}
