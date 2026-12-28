namespace Cloudwall.Sounds;

/// <summary>A piece of sound in memory: one array of samples for each channel.</summary>
public sealed class Sound(int rate, float[][] channels)
{
    public const int Rate = 44100;
    public int Hz { get; } = rate;
    public float[][] Channels { get; } = channels;
    public int Length => Channels[0].Length;
    public double Seconds => (double)Length / Hz;

    public Sound Mono()
    {
        if (Channels.Length == 1)
            return this;
        var mono = new float[Length];
        foreach (var channel in Channels)
            for (int i = 0; i < mono.Length; i++)
                mono[i] += channel[i] / Channels.Length;
        return new Sound(Hz, [mono]);
    }

    public Sound Cut(int from, int length)
    {
        from = Math.Clamp(from, 0, Length);
        length = Math.Clamp(length, 0, Length - from);
        return new Sound(Hz, [.. Channels.Select(c => c.AsSpan(from, length).ToArray())]);
    }

    public Sound Each(Func<float[], float[]> change) => new(Hz, [.. Channels.Select(change)]);

    public Sound Louder(float times) => Each(c => [.. c.Select(s => s * times)]);

    /// <summary>Rounds off what is louder than a file can hold. A step begins with a click many times louder than the rest of it.</summary>
    public Sound Soft() => Each(c => [.. c.Select(s => MathF.Abs(s) < 0.6f ? s : MathF.Sign(s) * (0.6f + 0.34f * MathF.Tanh((MathF.Abs(s) - 0.6f) / 0.34f)))]);

    /// <summary>With another number of samples each second, by a windowed sinc.</summary>
    public Sound At(int hz)
    {
        if (hz == Hz)
            return this;
        double step = (double)Hz / hz, cut = Math.Min(1.0, 1.0 / step) * 0.96;
        int reach = (int)Math.Ceiling(24 / cut);
        return new Sound(hz, [.. Channels.AsParallel().AsOrdered().Select(c =>
        {
            var to = new float[(int)(c.Length / step)];
            for (int i = 0; i < to.Length; i++)
            {
                double at = i * step, sum = 0, weight = 0;
                for (int k = Math.Max(0, (int)at - reach); k <= Math.Min(c.Length - 1, (int)at + reach); k++)
                {
                    double x = k - at, w = 0.5 + 0.5 * Math.Cos(Math.PI * x / (reach + 1));
                    double s = Math.Abs(x) < 1e-9 ? cut : Math.Sin(Math.PI * cut * x) / (Math.PI * x);
                    sum += c[k] * s * w;
                    weight += s * w;
                }
                to[i] = (float)(sum / (weight == 0 ? 1 : weight));
            }
            return to;
        })]);
    }

    /// <summary>Played faster or slower, so the pitch changes as well.</summary>
    public Sound Pitched(double times) => times == 1.0 ? this : new Sound((int)(Hz * times), Channels).At(Hz);

    public Sound Without(float below, float above) => Each(c =>
    {
        if (below > 0f)
            c = Filter(Filter(c, below, true), below, true);
        return above > 0f && above < Hz / 2.2f ? Filter(Filter(c, above, false), above, false) : c;
    });

    private float[] Filter(float[] c, float hz, bool high)
    {
        // Second order, without a bump at the edge
        double w = 2 * Math.PI * hz / Hz, cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * 0.6);
        double a0 = 1 + alpha, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        double b1 = high ? -(1 + cos) / a0 : (1 - cos) / a0, b0 = Math.Abs(b1) / 2;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        var to = new float[c.Length];
        for (int i = 0; i < c.Length; i++)
        {
            double y = b0 * c[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, c[i], y1, y);
            to[i] = (float)y;
        }
        return to;
    }

    /// <summary>Quiet at both ends, or it would click.</summary>
    public Sound Faded(double begin, double end) => Each(c =>
    {
        var to = (float[])c.Clone();
        int a = Math.Min(to.Length, (int)(begin * Hz)), b = Math.Min(to.Length, (int)(end * Hz));
        for (int i = 0; i < a; i++)
            to[i] *= (float)i / a;
        for (int i = 0; i < b; i++)
            to[^(i + 1)] *= MathF.Pow((float)i / b, 1.5f);
        return to;
    });

    /// <summary>Its end laid over its beginning, so that it can go round and round.</summary>
    public Sound Looped(double overlap) => Each(c =>
    {
        int n = Math.Min(c.Length / 3, (int)(overlap * Hz));
        var to = c.AsSpan(0, c.Length - n).ToArray();
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / n;
            to[i] = c[i] * MathF.Sqrt(t) + c[c.Length - n + i] * MathF.Sqrt(1f - t);
        }
        return to;
    });

    // --- Measuring -----------------------------------------------------------------------------

    public float Peak => Channels.Max(c => c.Length == 0 ? 0f : c.Max(MathF.Abs));

    /// <summary>How loud the loudest part of it is to an ear, which hardly hears deep sounds. In decibels below full.</summary>
    public float Loudness(double window)
    {
        var heard = Without(150f, 0f);
        int n = Math.Max(1, Math.Min(Length, (int)(window * Hz)));
        double most = 0, sum = 0;
        for (int i = 0; i < Length; i++)
        {
            foreach (var c in heard.Channels)
                sum += c[i] * (double)c[i] / Channels.Length - (i >= n ? c[i - n] * (double)c[i - n] / Channels.Length : 0);
            if (i >= n - 1)
                most = Math.Max(most, sum / n);
        }
        return (float)(10 * Math.Log10(most + 1e-12));
    }

    /// <summary>How bright it sounds: the middle of all its frequencies.</summary>
    public float Brightness()
    {
        var c = Mono().Channels[0];
        // By how often it goes through zero, which is close enough for telling a thud from a hiss
        int crossings = 0, counted = 0;
        float floor = Peak * 0.03f;
        for (int i = 1; i < c.Length; i++)
        {
            if (MathF.Abs(c[i]) < floor && MathF.Abs(c[i - 1]) < floor)
                continue;
            counted++;
            crossings += c[i] >= 0 != c[i - 1] >= 0 ? 1 : 0;
        }
        return counted == 0 ? 0f : crossings * (float)Hz / counted / 2f;
    }

    /// <summary>The separate sounds in one recording, such as many blows one after another.</summary>
    public List<(int From, int Length)> Parts(double gap, float below)
    {
        var c = Mono().Without(60f, 0f).Channels[0];
        int hop = Hz / 200;
        var loud = new float[c.Length / hop + 1];
        for (int i = 0; i < c.Length; i++)
            loud[i / hop] += c[i] * c[i] / hop;
        float most = loud.Max(), floor = loud.Order().ElementAt(loud.Length / 10);
        float limit = MathF.Max(most * MathF.Pow(10f, -below / 10f), MathF.Min(floor * 6f, most * 0.05f));
        var parts = new List<(int, int)>();
        int begin = -1, quiet = 0;
        for (int i = 0; i <= loud.Length; i++)
        {
            bool on = i < loud.Length && loud[i] > limit;
            if (on)
            {
                begin = begin < 0 ? i : begin;
                quiet = 0;
            }
            else if (begin >= 0 && (++quiet > gap * 200 || i == loud.Length))
            {
                int from = Math.Max(0, begin - 1) * hop, to = Math.Min(c.Length, (i - quiet + 4) * hop);
                if (to - from > Hz / 50)
                    parts.Add((from, to - from));
                (begin, quiet) = (-1, 0);
            }
        }
        return parts;
    }
}
