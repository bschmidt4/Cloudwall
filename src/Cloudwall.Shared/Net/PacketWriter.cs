using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Cloudwall.Shared.Net;

/// <summary>Reusable buffer for building one message.</summary>
public sealed class PacketWriter(int capacity = 1024)
{
    private byte[] _buffer = new byte[capacity];

    public int Length { get; private set; }
    public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, Length);

    public PacketWriter Begin(MessageType type)
    {
        Length = 0;
        Byte((byte)type);
        return this;
    }

    public void Clear() => Length = 0;

    private Span<byte> Take(int count)
    {
        if (Length + count > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Length + count));
        var span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }

    public void Byte(byte v) => Take(1)[0] = v;
    public void SByte(sbyte v) => Take(1)[0] = (byte)v;
    public void Bool(bool v) => Take(1)[0] = v ? (byte)1 : (byte)0;
    public void UInt16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), v);
    public void Int16(short v) => BinaryPrimitives.WriteInt16LittleEndian(Take(2), v);
    public void UInt32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), v);
    public void UInt64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), v);
    public void Single(float v) => BinaryPrimitives.WriteSingleLittleEndian(Take(4), v);

    public void Vector3(Vector3 v)
    {
        Single(v.X);
        Single(v.Y);
        Single(v.Z);
    }

    /// <summary>Small numbers take one byte, larger ones up to five.</summary>
    public void VarUInt(uint v)
    {
        while (v >= 0x80)
        {
            Byte((byte)(v | 0x80));
            v >>= 7;
        }
        Byte((byte)v);
    }

    public void String(string s)
    {
        int count = Encoding.UTF8.GetByteCount(s);
        VarUInt((uint)count);
        Encoding.UTF8.GetBytes(s, Take(count));
    }

    public void Bytes(ReadOnlySpan<byte> data)
    {
        VarUInt((uint)data.Length);
        data.CopyTo(Take(data.Length));
    }

    /// <summary>Overwrites a value written earlier, such as a count that wasn't known yet.</summary>
    public void PatchUInt16(int position, ushort v) =>
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(position, 2), v);
}
