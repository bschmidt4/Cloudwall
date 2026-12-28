namespace Cloudwall.Sounds;

/// <summary>Unpacks FLAC, after its description in RFC 9639.</summary>
public sealed class Flac(byte[] data)
{
    private long _bit;

    private uint Bits(int n)
    {
        uint value = 0;
        while (n > 0)
        {
            int free = 8 - (int)(_bit & 7), take = Math.Min(free, n);
            value = value << take | (uint)(data[_bit >> 3] >> (free - take) & (1 << take) - 1);
            _bit += take;
            n -= take;
        }
        return value;
    }

    private int Signed(int n) => n == 0 ? 0 : (int)(Bits(n) << (32 - n)) >> (32 - n);

    private int Zeros()
    {
        int n = 0;
        while (Bits(1) == 0)
            n++;
        return n;
    }

    public Sound Read()
    {
        _bit = 32;
        int hz = 0, channels = 0, depth = 0;
        for (bool last = false; !last;)
        {
            last = Bits(1) == 1;
            uint kind = Bits(7), size = Bits(24);
            long next = _bit + size * 8L;
            if (kind == 0)
            {
                _bit += 80;
                (hz, channels, depth) = ((int)Bits(20), (int)Bits(3) + 1, (int)Bits(5) + 1);
            }
            _bit = next;
        }
        var all = Enumerable.Range(0, channels).Select(_ => new List<float>()).ToArray();
        while ((_bit >> 3) + 8 < data.Length && data[_bit >> 3] == 0xFF && (data[(_bit >> 3) + 1] & 0xFC) == 0xF8)
        {
            _bit += 16;
            uint sizeCode = Bits(4), rateCode = Bits(4), layout = Bits(4), depthCode = Bits(3);
            Bits(1);
            // The number of the frame, written like a letter in UTF-8
            for (uint first = Bits(8); (first & 0xC0) == 0xC0; first <<= 1)
                Bits(8);
            int size = sizeCode switch { 1 => 192, <= 5 => 576 << (int)sizeCode - 2, 6 => (int)Bits(8) + 1, 7 => (int)Bits(16) + 1, _ => 256 << (int)sizeCode - 8 };
            if (rateCode is 12)
                Bits(8);
            else if (rateCode is 13 or 14)
                Bits(16);
            Bits(8);
            int bits = depthCode switch { 1 => 8, 2 => 12, 4 => 16, 5 => 20, 6 => 24, 7 => 32, _ => depth };
            int count = layout < 8 ? (int)layout + 1 : 2;
            var parts = new int[count][];
            for (int c = 0; c < count; c++)
                parts[c] = Part(size, bits + (layout == 8 && c == 1 || layout == 9 && c == 0 || layout == 10 && c == 1 ? 1 : 0));
            for (int i = 0; i < size && layout >= 8; i++)
            {
                int a = parts[0][i], b = parts[1][i];
                if (layout == 8)
                    b = a - b;
                else if (layout == 9)
                    a += b;
                else
                {
                    int mid = a << 1 | b & 1;
                    (a, b) = (mid + b >> 1, mid - b >> 1);
                }
                (parts[0][i], parts[1][i]) = (a, b);
            }
            float scale = 1f / (1L << bits - 1);
            for (int c = 0; c < channels; c++)
                foreach (int s in parts[Math.Min(c, count - 1)])
                    all[c].Add(s * scale);
            _bit = (_bit + 7 & ~7L) + 16;
        }
        return new Sound(hz, [.. all.Select(a => a.ToArray())]);
    }

    private int[] Part(int size, int bits)
    {
        Bits(1);
        uint kind = Bits(6);
        int wasted = Bits(1) == 1 ? Zeros() + 1 : 0;
        bits -= wasted;
        var s = new int[size];
        if (kind == 0)
            Array.Fill(s, Signed(bits));
        else if (kind == 1)
            for (int i = 0; i < size; i++)
                s[i] = Signed(bits);
        else if (kind is >= 8 and <= 12)
        {
            int order = (int)kind - 8;
            for (int i = 0; i < order; i++)
                s[i] = Signed(bits);
            Rest(s, order);
            for (int i = order; i < size; i++)
                s[i] += order switch
                {
                    0 => 0, 1 => s[i - 1], 2 => 2 * s[i - 1] - s[i - 2], 3 => 3 * s[i - 1] - 3 * s[i - 2] + s[i - 3],
                    _ => 4 * s[i - 1] - 6 * s[i - 2] + 4 * s[i - 3] - s[i - 4],
                };
        }
        else if (kind >= 32)
        {
            int order = (int)kind - 31;
            for (int i = 0; i < order; i++)
                s[i] = Signed(bits);
            int precision = (int)Bits(4) + 1, shift = Signed(5);
            var weights = new int[order];
            for (int i = 0; i < order; i++)
                weights[i] = Signed(precision);
            Rest(s, order);
            for (int i = order; i < size; i++)
            {
                long sum = 0;
                for (int k = 0; k < order; k++)
                    sum += (long)weights[k] * s[i - 1 - k];
                s[i] += (int)(sum >> shift);
            }
        }
        else
            throw new InvalidDataException($"flac with a part of kind {kind}");
        if (wasted > 0)
            for (int i = 0; i < size; i++)
                s[i] <<= wasted;
        return s;
    }

    private void Rest(int[] s, int order)
    {
        int width = Bits(2) == 0 ? 4 : 5, parts = 1 << (int)Bits(4), at = order;
        for (int p = 0; p < parts; p++)
        {
            int end = s.Length / parts * (p + 1), rice = (int)Bits(width);
            if (rice == (1 << width) - 1)
            {
                int raw = (int)Bits(5);
                for (; at < end; at++)
                    s[at] = Signed(raw);
                continue;
            }
            for (; at < end; at++)
            {
                uint value = (uint)Zeros() << rice | Bits(rice);
                s[at] = (int)(value >> 1) ^ -(int)(value & 1);
            }
        }
    }
}
