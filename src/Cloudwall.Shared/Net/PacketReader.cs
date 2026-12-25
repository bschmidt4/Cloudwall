using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Cloudwall.Shared.Net;

/// <summary>
/// Reads a message that may be malformed or hostile. It never throws: a bad read sets
/// <see cref="Failed"/> and returns zeros, so handlers read everything and then check once.
/// </summary>
public ref struct PacketReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _data = data;

    public bool Failed { get; private set; }
    public readonly int Remaining => _data.Length;

    /// <summary>True when every read succeeded and nothing is left over.</summary>
    public readonly bool Complete => !Failed && _data.IsEmpty;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (Failed || count < 0 || count > _data.Length)
        {
            Failed = true;
            _data = default;
            return default;
        }
        var span = _data[..count];
        _data = _data[count..];
        return span;
    }

    public byte Byte() => Take(1) is { Length: 1 } s ? s[0] : (byte)0;
    public sbyte SByte() => (sbyte)Byte();
    public bool Bool() => Byte() != 0;
    public ushort UInt16() => Take(2) is { Length: 2 } s ? BinaryPrimitives.ReadUInt16LittleEndian(s) : (ushort)0;
    public short Int16() => Take(2) is { Length: 2 } s ? BinaryPrimitives.ReadInt16LittleEndian(s) : (short)0;
    public uint UInt32() => Take(4) is { Length: 4 } s ? BinaryPrimitives.ReadUInt32LittleEndian(s) : 0u;
    public ulong UInt64() => Take(8) is { Length: 8 } s ? BinaryPrimitives.ReadUInt64LittleEndian(s) : 0ul;

    /// <summary>Rejects NaN and infinity, which would otherwise poison the simulation.</summary>
    public float Single()
    {
        var s = Take(4);
        if (s.Length != 4)
            return 0f;
        float v = BinaryPrimitives.ReadSingleLittleEndian(s);
        if (float.IsFinite(v))
            return v;
        Failed = true;
        return 0f;
    }

    public Vector3 Vector3() => new(Single(), Single(), Single());

    public uint VarUInt()
    {
        uint value = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            byte b = Byte();
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return value;
        }
        Failed = true;
        return 0;
    }

    public string String(int maxBytes)
    {
        uint count = VarUInt();
        if (count > maxBytes)
        {
            Failed = true;
            return "";
        }
        return Encoding.UTF8.GetString(Take((int)count));
    }

    public ReadOnlySpan<byte> Bytes(int maxBytes)
    {
        uint count = VarUInt();
        if (count > maxBytes)
        {
            Failed = true;
            return default;
        }
        return Take((int)count);
    }
}
