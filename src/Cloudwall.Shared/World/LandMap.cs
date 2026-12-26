using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Cloudwall.Shared.World;

public enum Biome : byte { Void, Meadow, Forest, Highlands, Mountains, Canyon }

/// <summary>A named place worth knowing about, such as a start point or a river mouth.</summary>
public readonly record struct Landmark(string Name, float X, float Z);

/// <summary>The raw contents of a map, one value per meter in each direction.</summary>
public sealed class LandData(int half)
{
    /// <summary>The map covers -Half to +Half meters both ways.</summary>
    public int Half { get; } = half;
    public int Stride => Half * 2 + 1;
    /// <summary>In steps of 1/64 m. Also filled in a little past the cliff edge, for drawing the rim.</summary>
    public short[] Height = new short[(half * 2 + 1) * (half * 2 + 1)];
    /// <summary>A <see cref="Biome"/>, plus <see cref="LandMap.Bedrock"/> where nobody may dig.</summary>
    public byte[] Kind = new byte[(half * 2 + 1) * (half * 2 + 1)];
    /// <summary>Water surface in steps of 1/64 m, or <see cref="LandMap.Dry"/>.</summary>
    public short[] Water = new short[(half * 2 + 1) * (half * 2 + 1)];
    /// <summary>Current in steps of 1/16 m/s.</summary>
    public sbyte[] FlowX = new sbyte[(half * 2 + 1) * (half * 2 + 1)], FlowZ = new sbyte[(half * 2 + 1) * (half * 2 + 1)];
    /// <summary>Distance to the cliff edge at evenly spaced angles.</summary>
    public float[] Edge = [];
    public Landmark[] Starts = [], Places = [];
}

/// <summary>
/// The untouched mainland, before anyone digs. It is generated once, saved to a file, and shipped
/// with both the game and the server, so everyone has exactly the same land.
/// </summary>
public sealed class LandMap
{
    public const float Step = 1f / 64f;
    public const short Dry = short.MinValue;
    public const byte Bedrock = 0x80;
    private const uint Magic = 0x504D5743;
    private const int Version = 1;

    private readonly LandData _d;
    private readonly int _half, _stride;

    /// <summary>A fingerprint of the contents. Saves and clients must match it.</summary>
    public ulong Id { get; }
    /// <summary>The largest distance from the center to the cliff edge.</summary>
    public float Radius { get; }
    public IReadOnlyList<float> Edge => _d.Edge;
    /// <summary>Where new players begin, one per region.</summary>
    public IReadOnlyList<Landmark> Starts => _d.Starts;
    public IReadOnlyList<Landmark> Places => _d.Places;

    public LandMap(LandData data)
    {
        _d = data;
        _half = data.Half;
        _stride = data.Stride;
        Radius = data.Edge.Max();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var block in Blocks(data))
            hash.AppendData(block.Span);
        hash.AppendData(MemoryMarshal.AsBytes<float>(data.Edge));
        foreach (var p in data.Starts.Concat(data.Places))
            hash.AppendData(MemoryMarshal.AsBytes<float>([p.X, p.Z]));
        Id = MemoryMarshal.Read<ulong>(hash.GetHashAndReset());
    }

    private static IEnumerable<ReadOnlyMemory<byte>> Blocks(LandData d)
    {
        yield return MemoryMarshal.AsBytes<short>(d.Height).ToArray();
        yield return d.Kind;
        yield return MemoryMarshal.AsBytes<short>(d.Water).ToArray();
        yield return MemoryMarshal.AsBytes<sbyte>(d.FlowX).ToArray();
        yield return MemoryMarshal.AsBytes<sbyte>(d.FlowZ).ToArray();
    }

    private int IndexOf(int x, int z) => (z + _half) * _stride + x + _half;
    private bool Inside(int x, int z) => x >= -_half && x <= _half && z >= -_half && z <= _half;

    /// <summary>Height at a whole-meter point, or NaN where there is no land.</summary>
    public float HeightAt(int x, int z) =>
        Inside(x, z) && IndexOf(x, z) is var i && _d.Kind[i] != 0 ? _d.Height[i] * Step : float.NaN;

    public bool IsLand(int x, int z) => Inside(x, z) && _d.Kind[IndexOf(x, z)] != 0;
    /// <summary>Ground beside the cliff edge, which can't be dug away.</summary>
    public bool IsBedrock(int x, int z) => !Inside(x, z) || (_d.Kind[IndexOf(x, z)] & Bedrock) != 0;
    public Biome BiomeAt(int x, int z) => Inside(x, z) ? (Biome)(_d.Kind[IndexOf(x, z)] & ~Bedrock) : Biome.Void;

    /// <summary>Height anywhere, blended between points. Also works a little way past the cliff edge.</summary>
    public float SurfaceAt(float x, float z)
    {
        int ix = Math.Clamp((int)MathF.Floor(x), -_half, _half - 1), iz = Math.Clamp((int)MathF.Floor(z), -_half, _half - 1);
        float u = Math.Clamp(x - ix, 0f, 1f), v = Math.Clamp(z - iz, 0f, 1f);
        int i = IndexOf(ix, iz);
        var h = _d.Height;
        return ((h[i] * (1 - u) + h[i + 1] * u) * (1 - v) + (h[i + _stride] * (1 - u) + h[i + _stride + 1] * u) * v) * Step;
    }

    public bool HasWater(int x, int z) => Inside(x, z) && _d.Water[IndexOf(x, z)] != Dry;

    /// <summary>Water surface at a whole-meter point, or NaN where it is dry.</summary>
    public float WaterAt(int x, int z) => HasWater(x, z) ? _d.Water[IndexOf(x, z)] * Step : float.NaN;

    /// <summary>Water surface anywhere, or NaN where it is dry. Water ends where the land does.</summary>
    public float WaterAt(float x, float z, out Vector3 flow)
    {
        flow = default;
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        if (!HasWater(ix, iz) || !HasWater(ix + 1, iz) || !HasWater(ix, iz + 1) || !HasWater(ix + 1, iz + 1))
            return float.NaN;
        int i = IndexOf(ix, iz);
        float u = x - ix, v = z - iz;
        flow = new Vector3(_d.FlowX[i] / 16f, 0f, _d.FlowZ[i] / 16f);
        var w = _d.Water;
        return ((w[i] * (1 - u) + w[i + 1] * u) * (1 - v) + (w[i + _stride] * (1 - u) + w[i + _stride + 1] * u) * v) * Step;
    }

    /// <summary>Distance from the center to the cliff edge in a direction (a unit vector). For visuals.</summary>
    public float EdgeRadius(float dirX, float dirZ)
    {
        float a = MathF.Atan2(dirZ, dirX) / MathF.Tau;
        a = (a < 0f ? a + 1f : a) * _d.Edge.Length;
        int i = (int)a;
        float k = a - i;
        return _d.Edge[i % _d.Edge.Length] * (1f - k) + _d.Edge[(i + 1) % _d.Edge.Length] * k;
    }

    public void Save(string path)
    {
        using var file = File.Create(path);
        using (var head = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            head.Write(Magic);
            head.Write(Version);
        }
        using var w = new BinaryWriter(new BrotliStream(file, CompressionLevel.Optimal));
        w.Write(_half);
        WriteDeltas(w, _d.Height);
        w.Write(_d.Kind);
        WriteDeltas(w, _d.Water);
        w.Write(MemoryMarshal.AsBytes<sbyte>(_d.FlowX));
        w.Write(MemoryMarshal.AsBytes<sbyte>(_d.FlowZ));
        w.Write(_d.Edge.Length);
        w.Write(MemoryMarshal.AsBytes<float>(_d.Edge));
        foreach (var list in new[] { _d.Starts, _d.Places })
        {
            w.Write(list.Length);
            foreach (var p in list)
            {
                w.Write(p.Name);
                w.Write(p.X);
                w.Write(p.Z);
            }
        }
    }

    // Neighboring heights are nearly equal, so their differences squeeze far better than the heights do.
    private static void WriteDeltas(BinaryWriter w, short[] values)
    {
        var low = new byte[values.Length];
        var high = new byte[values.Length];
        short last = 0;
        for (int i = 0; i < values.Length; i++)
        {
            short delta = unchecked((short)(values[i] - last));
            last = values[i];
            ushort zigzag = unchecked((ushort)((delta << 1) ^ (delta >> 15)));
            low[i] = (byte)zigzag;
            high[i] = (byte)(zigzag >> 8);
        }
        w.Write(low);
        w.Write(high);
    }

    public static LandMap Load(string path) => Load(File.ReadAllBytes(path));

    public static LandMap Load(byte[] file)
    {
        if (file.Length < 8 || BitConverter.ToUInt32(file) != Magic || BitConverter.ToInt32(file, 4) != Version)
            throw new InvalidDataException("This is not a Cloudwall map, or it was made by a different version.");
        using var r = new BinaryReader(new BrotliStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress));
        int half = r.ReadInt32();
        if (half is < 1 or > 8192)
            throw new InvalidDataException("The map's size makes no sense.");
        var d = new LandData(half);
        var stream = r.BaseStream;
        ReadDeltas(stream, d.Height);
        stream.ReadExactly(d.Kind);
        ReadDeltas(stream, d.Water);
        stream.ReadExactly(MemoryMarshal.AsBytes(d.FlowX.AsSpan()));
        stream.ReadExactly(MemoryMarshal.AsBytes(d.FlowZ.AsSpan()));
        d.Edge = new float[r.ReadInt32()];
        stream.ReadExactly(MemoryMarshal.AsBytes(d.Edge.AsSpan()));
        Landmark[] ReadList()
        {
            var list = new Landmark[r.ReadInt32()];
            for (int i = 0; i < list.Length; i++)
                list[i] = new Landmark(r.ReadString(), r.ReadSingle(), r.ReadSingle());
            return list;
        }
        d.Starts = ReadList();
        d.Places = ReadList();
        return new LandMap(d);
    }

    private static void ReadDeltas(Stream s, short[] values)
    {
        var low = new byte[values.Length];
        var high = new byte[values.Length];
        s.ReadExactly(low);
        s.ReadExactly(high);
        short last = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int zigzag = low[i] | high[i] << 8;
            last = unchecked((short)(last + (short)((zigzag >> 1) ^ -(zigzag & 1))));
            values[i] = last;
        }
    }
}
