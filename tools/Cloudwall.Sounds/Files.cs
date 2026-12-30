using System.Buffers.Binary;
using System.Text;
using NLayer;
using NVorbis;
using OggVorbisEncoder;
using Encoding = System.Text.Encoding;

namespace Cloudwall.Sounds;

/// <summary>Reads and writes files of sound.</summary>
public static class Files
{
    public static Sound Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return Encoding.ASCII.GetString(data, 0, 4) switch
        {
            "RIFF" => Wav(data),
            "OggS" => data.AsSpan(0, Math.Min(200, data.Length)).IndexOf("OpusHead"u8) >= 0 ? Opus(data) : Ogg(data),
            "fLaC" => new Flac(data).Read(),
            _ => Mp3(data),
        };
    }

    private static Sound Split(int hz, int channels, List<float> mixed)
    {
        var to = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            to[c] = new float[mixed.Count / channels];
            for (int i = 0; i < to[c].Length; i++)
                to[c][i] = mixed[i * channels + c];
        }
        return new Sound(hz, to);
    }

    private static Sound Ogg(byte[] data)
    {
        using var reader = new VorbisReader(new MemoryStream(data));
        var all = new List<float>();
        var some = new float[8192 * reader.Channels];
        while (reader.ReadSamples(some, 0, some.Length) is > 0 and var n)
            all.AddRange(some.AsSpan(0, n));
        return Split(reader.SampleRate, reader.Channels, all);
    }

    private static Sound Opus(byte[] data)
    {
        int channels = data[data.AsSpan().IndexOf("OpusHead"u8) + 9];
        var reader = new Concentus.Oggfile.OpusOggReadStream(Concentus.OpusCodecFactory.CreateDecoder(48000, channels), new MemoryStream(data));
        var all = new List<float>();
        while (reader.HasNextPacket)
            foreach (short s in reader.DecodeNextPacket() ?? [])
                all.Add(s / 32768f);
        return Split(48000, channels, all);
    }

    private static Sound Mp3(byte[] data)
    {
        using var reader = new MpegFile(new MemoryStream(data));
        var all = new List<float>();
        var some = new float[8192];
        while (reader.ReadSamples(some, 0, some.Length) is > 0 and var n)
            all.AddRange(some.AsSpan(0, n));
        return Split(reader.SampleRate, reader.Channels, all);
    }

    private static Sound Wav(byte[] data)
    {
        int at = 12, format = 1, channels = 1, hz = 44100, bits = 16;
        while (at + 8 <= data.Length)
        {
            string id = Encoding.ASCII.GetString(data, at, 4);
            int size = (int)Math.Min((uint)(data.Length - at - 8), BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4)));
            var body = data.AsSpan(at + 8, size);
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                hz = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
            }
            else if (id == "data")
            {
                int each = bits / 8;
                var all = new List<float>(size / each);
                for (int i = 0; i + each <= size; i += each)
                {
                    var s = body[i..];
                    all.Add((format, bits) switch
                    {
                        (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(s),
                        (3, 64) => (float)BinaryPrimitives.ReadDoubleLittleEndian(s),
                        (1, 8) => (s[0] - 128) / 128f,
                        (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                        (1, 24) => ((s[0] << 8 | s[1] << 16 | s[2] << 24) >> 8) / 8388608f,
                        (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                        _ => throw new InvalidDataException($"wav of format {format} with {bits} bits"),
                    });
                }
                return Split(hz, channels, all);
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("no sound in it");
    }

    public static void WriteWav(string path, Sound sound)
    {
        int channels = sound.Channels.Length, size = sound.Length * channels * 2;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + size);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)channels);
        w.Write(sound.Hz);
        w.Write(sound.Hz * channels * 2);
        w.Write((short)(channels * 2));
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(size);
        for (int i = 0; i < sound.Length; i++)
            foreach (var c in sound.Channels)
                w.Write((short)Math.Clamp(MathF.Round(c[i] * 32767f), -32768f, 32767f));
    }

    public static void WriteOgg(string path, Sound sound, float quality)
    {
        // What the encoder writes for a single channel, the engine can't read.
        if (sound.Channels.Length == 1)
            sound = new Sound(sound.Hz, [sound.Channels[0], sound.Channels[0]]);
        var info = VorbisInfo.InitVariableBitRate(sound.Channels.Length, sound.Hz, quality);
        // The same number each time, so that the same sound gives the same file
        var stream = new OggStream(1);
        stream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        stream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(new Comments()));
        stream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        using var file = File.Create(path);
        void Flush(bool all)
        {
            while (stream.PageOut(out var page, all))
            {
                file.Write(page.Header);
                file.Write(page.Body);
            }
        }
        Flush(true);
        var state = ProcessingState.Create(info);
        const int step = 1024;
        for (int at = 0; at <= sound.Length; at += step)
        {
            int n = Math.Min(step, sound.Length - at);
            if (n > 0)
                state.WriteData([.. sound.Channels.Select(c => c.AsSpan(at, n).ToArray())], n);
            if (at + step > sound.Length)
                state.WriteEndOfStream();
            while (!stream.Finished && state.PacketOut(out var packet))
            {
                stream.PacketIn(packet);
                Flush(false);
            }
        }
        Flush(true);
    }
}
