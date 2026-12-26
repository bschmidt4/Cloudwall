using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Cloudwall.Shared.World;

public enum Biome : byte { Void, Meadow, Forest, Highlands, Mountains, Canyon, Swamp, Jungle, Volcanic }

/// <summary>A named place worth knowing about, such as a start point or a river mouth.</summary>
public readonly record struct Landmark(string Name, float X, float Z);

/// <summary>The raw contents of a map, one value per meter in each direction. Only for making one: a large land takes half a gigabyte.</summary>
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
/// with both the game and the server, so everyone has exactly the same land. It is kept squeezed in tiles
/// of 64 m, and each is only unpacked once someone looks at it. Safe to read from several threads.
/// </summary>
public sealed class LandMap
{
    public const float Step = 1f / 64f;
    public const short Dry = short.MinValue;
    public const byte Bedrock = 0x80;
    /// <summary>Part of an old road.</summary>
    public const byte Road = 0x40;
    private const byte JustBiome = 0x0F;
    /// <summary>How many meters are between two points of the rough picture of the whole land.</summary>
    public const int OverviewStep = 8;
    private const uint Magic = 0x504D5743;
    private const int Version = 2, Size = TerrainMap.TileSize, Points = Size * Size;

    private sealed class Tile
    {
        public required short[] Height;
        /// <summary>One for each point, or a single one if all are the same.</summary>
        public required byte[] Kind;
        /// <summary>Null if everything is dry.</summary>
        public short[]? Water;
        public sbyte[]? FlowX, FlowZ;
        /// <summary>Whether someone looked at it since it was last decided what to forget.</summary>
        public bool Used;

        public byte KindAt(int i) => Kind.Length == 1 ? Kind[0] : Kind[i];
    }

    private static readonly Tile Nothing = new() { Height = new short[Points], Kind = [0] };

    private readonly int _half, _across;
    private readonly Tile?[] _tiles;
    /// <summary>The squeezed tiles, and where each begins and the last one ends. Empty for a land that was only just made.</summary>
    private readonly byte[] _packed = [];
    private readonly int[] _from = [];
    private readonly float[] _edge;
    private readonly short[] _roughHeight;
    /// <summary>A <see cref="Biome"/>, plus <see cref="Bedrock"/> for water.</summary>
    private readonly byte[] _roughKind;

    /// <summary>A fingerprint of the contents. Saves and clients must match it.</summary>
    public ulong Id { get; }
    /// <summary>The largest distance from the center to the cliff edge.</summary>
    public float Radius { get; }
    public IReadOnlyList<float> Edge => _edge;
    /// <summary>Where new players begin.</summary>
    public IReadOnlyList<Landmark> Starts { get; }
    public IReadOnlyList<Landmark> Places { get; }
    /// <summary>For tests: how many tiles are unpacked.</summary>
    public int Unpacked => _tiles.Count(t => t != null && t != Nothing);

    public LandMap(LandData d)
    {
        (_half, _edge, Starts, Places) = (d.Half, d.Edge, d.Starts, d.Places);
        Radius = d.Edge.Max();
        // One more than fits, for the last row of points
        _across = _half * 2 / Size + 1;
        _tiles = new Tile[_across * _across];
        Parallel.For(0, _across, tz =>
        {
            for (int tx = 0; tx < _across; tx++)
                _tiles[tz * _across + tx] = Cut(d, tx * Size, tz * Size);
        });
        int rough = _half * 2 / OverviewStep + 1;
        (_roughHeight, _roughKind) = (new short[rough * rough], new byte[rough * rough]);
        for (int z = 0; z < rough; z++)
            for (int x = 0; x < rough; x++)
            {
                int i = z * OverviewStep * d.Stride + x * OverviewStep;
                _roughHeight[z * rough + x] = d.Height[i];
                _roughKind[z * rough + x] = (byte)(d.Kind[i] & JustBiome | (d.Water[i] != Dry && d.Water[i] > d.Height[i] ? Bedrock : 0));
            }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes<short>(d.Height));
        hash.AppendData(d.Kind);
        hash.AppendData(MemoryMarshal.AsBytes<short>(d.Water));
        hash.AppendData(MemoryMarshal.AsBytes<sbyte>(d.FlowX));
        hash.AppendData(MemoryMarshal.AsBytes<sbyte>(d.FlowZ));
        hash.AppendData(MemoryMarshal.AsBytes<float>(d.Edge));
        foreach (var p in d.Starts.Concat(d.Places))
            hash.AppendData(MemoryMarshal.AsBytes<float>([p.X, p.Z]));
        Id = MemoryMarshal.Read<ulong>(hash.GetHashAndReset());
    }

    private static Tile Cut(LandData d, int x0, int z0)
    {
        var height = new short[Points];
        var kind = new byte[Points];
        var water = new short[Points];
        sbyte[] flowX = new sbyte[Points], flowZ = new sbyte[Points];
        Array.Fill(water, Dry);
        for (int z = 0; z < Size && z0 + z < d.Stride; z++)
            for (int x = 0; x < Size && x0 + x < d.Stride; x++)
            {
                int from = (z0 + z) * d.Stride + x0 + x, to = z * Size + x;
                (height[to], kind[to], water[to], flowX[to], flowZ[to]) = (d.Height[from], d.Kind[from], d.Water[from], d.FlowX[from], d.FlowZ[from]);
            }
        bool wet = water.AsSpan().ContainsAnyExcept(Dry);
        return new Tile
        {
            Height = height, Kind = kind.AsSpan().ContainsAnyExcept(kind[0]) ? kind : [kind[0]],
            Water = wet ? water : null, FlowX = wet ? flowX : null, FlowZ = wet ? flowZ : null,
        };
    }

    private Tile TileAt(int x, int z)
    {
        int i = ((z + _half) >> 6) * _across + ((x + _half) >> 6);
        var tile = Volatile.Read(ref _tiles[i]) ?? Unpack(i);
        if (!tile.Used)
            tile.Used = true;
        return tile;
    }

    /// <summary>With this many tiles unpacked, those are forgotten that nobody looked at lately. They can be unpacked again at any time.</summary>
    public const int Plenty = 4096;
    private int _unpacked;

    private void Forget()
    {
        // Whoever still reads one that is forgotten just keeps it for that long.
        int kept = 0;
        for (int i = 0; i < _tiles.Length; i++)
            if (Volatile.Read(ref _tiles[i]) is { } tile && tile != Nothing)
            {
                if (!tile.Used)
                    Volatile.Write(ref _tiles[i], null);
                else
                    kept++;
                tile.Used = false;
            }
        Volatile.Write(ref _unpacked, Math.Min(kept, Plenty - Plenty / 8));
    }

    private static int IndexOf(int x, int z) => (z & 63) * Size + (x & 63);
    private bool Inside(int x, int z) => x >= -_half && x <= _half && z >= -_half && z <= _half;
    private short RawAt(int x, int z) => TileAt(x, z).Height[IndexOf(x, z)];

    /// <summary>Height at a whole-meter point, or NaN where there is no land.</summary>
    public float HeightAt(int x, int z) =>
        Inside(x, z) && TileAt(x, z) is var t && IndexOf(x, z) is var i && t.KindAt(i) != 0 ? t.Height[i] * Step : float.NaN;

    public bool IsLand(int x, int z) => Inside(x, z) && TileAt(x, z).KindAt(IndexOf(x, z)) != 0;
    /// <summary>Ground beside the cliff edge, which can't be dug away.</summary>
    public bool IsBedrock(int x, int z) => !Inside(x, z) || (TileAt(x, z).KindAt(IndexOf(x, z)) & Bedrock) != 0;
    public Biome BiomeAt(int x, int z) => Inside(x, z) ? (Biome)(TileAt(x, z).KindAt(IndexOf(x, z)) & JustBiome) : Biome.Void;
    public bool IsRoad(int x, int z) => Inside(x, z) && (TileAt(x, z).KindAt(IndexOf(x, z)) & Road) != 0;

    /// <summary>Height anywhere, blended between points. Also works a little way past the cliff edge.</summary>
    public float SurfaceAt(float x, float z)
    {
        int ix = Math.Clamp((int)MathF.Floor(x), -_half, _half - 1), iz = Math.Clamp((int)MathF.Floor(z), -_half, _half - 1);
        float u = Math.Clamp(x - ix, 0f, 1f), v = Math.Clamp(z - iz, 0f, 1f);
        return ((RawAt(ix, iz) * (1 - u) + RawAt(ix + 1, iz) * u) * (1 - v) + (RawAt(ix, iz + 1) * (1 - u) + RawAt(ix + 1, iz + 1) * u) * v) * Step;
    }

    /// <summary>What the land is like at the nearest point of the rough picture, for far away and for looking over all of it. Unpacks nothing.</summary>
    public (float Height, Biome Biome, bool Wet) RoughlyAt(float x, float z)
    {
        int across = _half * 2 / OverviewStep + 1;
        int i = Math.Clamp((int)MathF.Round((z + _half) / OverviewStep), 0, across - 1) * across + Math.Clamp((int)MathF.Round((x + _half) / OverviewStep), 0, across - 1);
        return (_roughHeight[i] * Step, (Biome)(_roughKind[i] & JustBiome), (_roughKind[i] & Bedrock) != 0);
    }

    public bool HasWater(int x, int z) => Inside(x, z) && TileAt(x, z).Water is { } water && water[IndexOf(x, z)] != Dry;
    /// <summary>Whether there is any water in a tile.</summary>
    public bool HasWater((int X, int Z) tile) => Inside(tile.X * Size, tile.Z * Size) && TileAt(tile.X * Size, tile.Z * Size).Water != null;

    /// <summary>Water surface at a whole-meter point, or NaN where it is dry.</summary>
    public float WaterAt(int x, int z) => HasWater(x, z) ? TileAt(x, z).Water![IndexOf(x, z)] * Step : float.NaN;

    /// <summary>Water surface anywhere, or NaN where it is dry. Water ends where the land does.</summary>
    public float WaterAt(float x, float z, out Vector3 flow)
    {
        flow = default;
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        if (!HasWater(ix, iz) || !HasWater(ix + 1, iz) || !HasWater(ix, iz + 1) || !HasWater(ix + 1, iz + 1))
            return float.NaN;
        var tile = TileAt(ix, iz);
        int i = IndexOf(ix, iz);
        float u = x - ix, v = z - iz;
        flow = new Vector3(tile.FlowX![i] / 16f, 0f, tile.FlowZ![i] / 16f);
        int Raw(int px, int pz) => TileAt(px, pz).Water![IndexOf(px, pz)];
        return ((Raw(ix, iz) * (1 - u) + Raw(ix + 1, iz) * u) * (1 - v) + (Raw(ix, iz + 1) * (1 - u) + Raw(ix + 1, iz + 1) * u) * v) * Step;
    }

    /// <summary>Distance from the center to the cliff edge in a direction (a unit vector). For visuals.</summary>
    public float EdgeRadius(float dirX, float dirZ)
    {
        float a = MathF.Atan2(dirZ, dirX) / MathF.Tau;
        a = (a < 0f ? a + 1f : a) * _edge.Length;
        int i = (int)a;
        float k = a - i;
        return _edge[i % _edge.Length] * (1f - k) + _edge[(i + 1) % _edge.Length] * k;
    }

    // --- The file -------------------------------------------------------------------------------

    public void Save(string path)
    {
        // Squeezed as well as possible, because that happens once and every player downloads the result.
        var tiles = new byte[_tiles.Length][];
        Parallel.For(0, tiles.Length, i => tiles[i] = Pack(Volatile.Read(ref _tiles[i]) ?? Unpack(i)));
        using var body = new MemoryStream();
        using (var w = new BinaryWriter(new BrotliStream(body, CompressionLevel.SmallestSize, leaveOpen: true)))
        {
            w.Write(Id);
            w.Write(_half);
            w.Write(_edge.Length);
            w.Write(MemoryMarshal.AsBytes<float>(_edge));
            foreach (var list in new[] { Starts, Places })
            {
                w.Write(list.Count);
                foreach (var p in list)
                {
                    w.Write(p.Name);
                    w.Write(p.X);
                    w.Write(p.Z);
                }
            }
            w.Write(Deltas(_roughHeight, _half * 2 / OverviewStep + 1));
            w.Write(_roughKind);
            foreach (var tile in tiles)
                w.Write(tile.Length);
        }
        using var file = new BinaryWriter(File.Create(path));
        file.Write(Magic);
        file.Write(Version);
        int head = (int)body.Length;
        foreach (var tile in tiles)
            body.Write(tile);
        file.Write(SHA256.HashData(body.GetBuffer().AsSpan(0, (int)body.Length)));
        file.Write(head);
        file.Write(body.GetBuffer(), 0, (int)body.Length);
    }

    /// <summary>Where the squeezed part begins: after the magic number, the version, a checksum and the length of what comes first.</summary>
    private const int Start = 4 + 4 + 32 + 4;

    public static LandMap Load(string path) => Load(File.ReadAllBytes(path));
    public static LandMap Load(byte[] file) => new(file);

    private LandMap(byte[] file)
    {
        if (file.Length < Start || BitConverter.ToUInt32(file) != Magic || BitConverter.ToInt32(file, 4) != Version)
            throw new InvalidDataException("This is not a Cloudwall map, or it was made by a different version.");
        int head = BitConverter.ToInt32(file, Start - 4);
        if (head < 0 || head > file.Length - Start || !SHA256.HashData(file.AsSpan(Start)).AsSpan().SequenceEqual(file.AsSpan(8, 32)))
            throw new InvalidDataException("The map is damaged. Please install the game again.");
        using var r = new BinaryReader(new BrotliStream(new MemoryStream(file, Start, head), CompressionMode.Decompress));
        Id = r.ReadUInt64();
        _half = r.ReadInt32();
        if (_half is < 1 or > 8192 || _half % Size != 0)
            throw new InvalidDataException("The map's size makes no sense.");
        _edge = new float[r.ReadInt32()];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(_edge.AsSpan()));
        Radius = _edge.Max();
        Landmark[] ReadList()
        {
            var list = new Landmark[r.ReadInt32()];
            for (int i = 0; i < list.Length; i++)
                list[i] = new Landmark(r.ReadString(), r.ReadSingle(), r.ReadSingle());
            return list;
        }
        Starts = ReadList();
        Places = ReadList();
        int rough = _half * 2 / OverviewStep + 1;
        var deltas = new byte[rough * rough * 2];
        r.BaseStream.ReadExactly(deltas);
        _roughHeight = Undo(deltas, rough);
        r.BaseStream.ReadExactly(_roughKind = new byte[rough * rough]);
        _across = _half * 2 / Size + 1;
        _tiles = new Tile[_across * _across];
        (_packed, _from) = (file, new int[_tiles.Length + 1]);
        _from[0] = Start + head;
        for (int i = 0; i < _tiles.Length; i++)
            _from[i + 1] = _from[i] + r.ReadInt32();
        if (_from[^1] != file.Length)
            throw new InvalidDataException("The map is damaged. Please install the game again.");
    }

    private Tile Unpack(int i)
    {
        var tile = _from[i] == _from[i + 1] ? Nothing : Unpack(_packed.AsSpan(_from[i], _from[i + 1] - _from[i]));
        // Two threads may do this at once. Both get the same, so it doesn't matter whose stays.
        Volatile.Write(ref _tiles[i], tile);
        if (tile != Nothing && Interlocked.Increment(ref _unpacked) == Plenty)
            Forget();
        return tile;
    }

    private const byte OneKind = 1, Wet = 2;

    private static byte[] Pack(Tile t)
    {
        if (t.Kind.Length == 1 && t.Kind[0] == 0 && t.Water == null && !t.Height.AsSpan().ContainsAnyExcept((short)0))
            return [];
        using var raw = new MemoryStream();
        raw.WriteByte((byte)((t.Kind.Length == 1 ? OneKind : 0) | (t.Water != null ? Wet : 0)));
        raw.Write(Deltas(t.Height, Size));
        raw.Write(t.Kind);
        if (t.Water != null)
        {
            raw.Write(Deltas(t.Water, Size));
            raw.Write(MemoryMarshal.AsBytes<sbyte>(t.FlowX));
            raw.Write(MemoryMarshal.AsBytes<sbyte>(t.FlowZ));
        }
        var packed = new byte[BrotliEncoder.GetMaxCompressedLength((int)raw.Length)];
        if (!BrotliEncoder.TryCompress(raw.GetBuffer().AsSpan(0, (int)raw.Length), packed, out int length, quality: 11, window: 18))
            throw new InvalidOperationException("A tile could not be squeezed.");
        return packed[..length];
    }

    private static Tile Unpack(ReadOnlySpan<byte> packed)
    {
        var raw = new byte[1 + Points * 7];
        if (!BrotliDecoder.TryDecompress(packed, raw, out _))
            throw new InvalidDataException("The map is damaged. Please install the game again.");
        int at = 1;
        ReadOnlySpan<byte> Take(int count) => raw.AsSpan((at += count) - count, count);
        var height = Undo(Take(Points * 2), Size);
        var kind = Take((raw[0] & OneKind) != 0 ? 1 : Points).ToArray();
        return (raw[0] & Wet) == 0 ? new Tile { Height = height, Kind = kind } : new Tile
        {
            Height = height, Kind = kind, Water = Undo(Take(Points * 2), Size),
            FlowX = MemoryMarshal.Cast<byte, sbyte>(Take(Points)).ToArray(), FlowZ = MemoryMarshal.Cast<byte, sbyte>(Take(Points)).ToArray(),
        };
    }

    // Ground mostly goes on as it did before, so what differs from that squeezes far better than the heights do.
    private static short Guess(ReadOnlySpan<short> v, int i, int across)
    {
        int x = i % across;
        if (i < across)
            return x == 0 ? (short)0 : v[i - 1];
        return x == 0 ? v[i - across] : unchecked((short)(v[i - 1] + v[i - across] - v[i - across - 1]));
    }

    private static byte[] Deltas(short[] values, int across)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            short delta = unchecked((short)(values[i] - Guess(values, i, across)));
            ushort zigzag = unchecked((ushort)((delta << 1) ^ (delta >> 15)));
            (bytes[i], bytes[values.Length + i]) = ((byte)zigzag, (byte)(zigzag >> 8));
        }
        return bytes;
    }

    private static short[] Undo(ReadOnlySpan<byte> bytes, int across)
    {
        var values = new short[bytes.Length / 2];
        for (int i = 0; i < values.Length; i++)
        {
            int zigzag = bytes[i] | bytes[values.Length + i] << 8;
            values[i] = unchecked((short)(Guess(values, i, across) + (short)((zigzag >> 1) ^ -(zigzag & 1))));
        }
        return values;
    }
}
