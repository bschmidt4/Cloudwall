using System.Globalization;

namespace Cloudwall.Sounds;

/// <summary>
/// Plays sheet music written as text in art/music, on recordings of real instruments. A piece has sections, each with a line for every
/// instrument, and an order in which they come. "D3+A3:4" are two notes together for four beats, "r:2" is a rest, and "|" only helps to count.
/// </summary>
public sealed class Music(Recipe recipe)
{
    private const int Hz = Sound.Rate;

    /// <param name="Release">How long a note takes to fade once it is let go, in seconds.</param>
    /// <param name="Rings">Whether notes ring on until the harmony changes, as with a pedal or on open strings.</param>
    private sealed record Kind(string Files, float Gain, float Pan, double Attack, double Release, bool Rings);

    private static readonly Dictionary<string, Kind> Kinds = new()
    {
        ["piano"] = new("meta-sound/systems/instruments/meta-piano/ogg/INSPiano_Vel0{0}_*", 0.9f, -0.12f, 0.004, 1.1, true),
        ["guitar"] = new("meta-sound/systems/instruments/meta-nylon-guitar/ogg/INSGuitarNylon_*Vel01Finger_*", 0.75f, 0.22f, 0.002, 0.7, true),
        ["harp"] = new("vsco/Strings/Harp/*", 0.7f, 0.3f, 0.002, 1.2, true),
        ["cello"] = new("vsco/Strings/Cello Section/susvib/*_v1_1*", 0.5f, 0.2f, 0.5, 1.1, false),
        ["viola"] = new("vsco/Strings/Viola Section/susvib/*_v1_1*", 0.42f, -0.25f, 0.7, 1.3, false),
        ["violin"] = new("vsco/Strings/Violin Section/susVib/*_v1*", 0.34f, -0.35f, 0.8, 1.4, false),
        ["flute"] = new("vsco/Woodwinds/Flute/susNV/*_v1*", 0.4f, 0.1f, 0.12, 0.5, false),
        // Struck short, for tunes
        ["bells"] = new("vsco/Percussion/Glock/*", 0.4f, 0.15f, 0.001, 1.6, true),
        ["trumpet"] = new("vsco/Brass/Trumpet/susvib/*", 0.4f, 0.15f, 0.012, 0.35, false),
        ["horn"] = new("vsco/Brass/F Horn/sus/*", 0.5f, -0.25f, 0.02, 0.5, false),
    };

    private sealed record Sample(double Key, Sound Sound, float Gain);
    private readonly Dictionary<string, List<Sample>> _samples = [];

    private sealed record Note(double At, double For, int Key, float Loud);

    private static int KeyOf(string name)
    {
        int step = "C D EF G A B".IndexOf(name[0]);
        int i = 1;
        for (; i < name.Length && name[i] is '#' or 's' or 'b'; i++)
            step += name[i] == 'b' ? -1 : 1;
        return step + 12 * (int.Parse(name[i..], CultureInfo.InvariantCulture) + 1);
    }

    /// <summary>The recordings of an instrument, tuned by what is really heard in them, whatever their names say.</summary>
    private async Task<List<Sample>> Samples(string instrument, int layer)
    {
        string id = instrument + layer;
        if (_samples.TryGetValue(id, out var have))
            return have;
        var list = new System.Collections.Concurrent.ConcurrentBag<Sample>();
        // Some of these call the C in the middle C3, others C4.
        await Parallel.ForEachAsync(recipe.Find(string.Format(CultureInfo.InvariantCulture, Kinds[instrument].Files, layer)), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (file, _) =>
        {
            string name = Path.GetFileNameWithoutExtension(file);
            var note = name.Split('_').FirstOrDefault(p => p.Length is 2 or 3 && p[0] is >= 'A' and <= 'G' && char.IsDigit(p[^1]));
            if (note == null)
                return;
            int called = KeyOf(note);
            if (instrument == "piano" && called is < 28 or > 92)
                return;
            var sound = Files.Read(await recipe.Fetch(file)).At(Hz);
            if (sound.Channels.Length == 1)
                sound = new Sound(Hz, [sound.Channels[0], sound.Channels[0]]);
            // Without the silence before it
            float limit = sound.Peak * 0.04f;
            int begin = Enumerable.Range(0, sound.Length).First(i => MathF.Abs(sound.Channels[0][i]) > limit || MathF.Abs(sound.Channels[1][i]) > limit);
            sound = sound.Cut(Math.Max(0, begin - 60), sound.Length);
            double heard = Tuned(sound, called);
            list.Add(new Sample(heard, sound, 1f / MathF.Pow(10f, sound.Loudness(0.4) / 20f) * 0.1f));
        });
        // How loud each was recorded differs from key to key. Evened out halfway, it still sounds like one instrument.
        float usual = list.Select(s => s.Gain).Order().ElementAt(list.Count / 2);
        List<Sample> even = [.. list.Select(s => s with { Gain = usual * MathF.Pow(s.Gain / usual, 0.7f) }).OrderBy(s => s.Key)];
        Console.WriteLine($"  {id}: {even.Count} recordings from {even[0].Key:0.0} to {even[^1].Key:0.0}, furthest from its name {even.Max(s => Math.Abs(s.Key - Math.Round(s.Key))):0.00}, "
            + $"shortest {even.Min(s => s.Sound.Seconds):0.0} s");
        return _samples[id] = even;
    }

    /// <summary>The key that a recording really has: its own, or that an octave off, and by how much it is out of tune.</summary>
    private static double Tuned(Sound sound, int called)
    {
        var c = sound.Mono().Channels[0];
        int from = Math.Min(c.Length / 4, Hz / 3), n = Math.Min(c.Length - from, Hz * 2 / 3);
        double best = 0, key = called;
        var window = Enumerable.Range(0, n / 2 + 1).Select(i => 0.5 - 0.5 * Math.Cos(4 * Math.PI * i / n)).ToArray();
        for (int octave = -1; octave <= 1; octave++)
            for (double off = -0.6; off <= 0.6; off += 0.02)
            {
                double hz = 440 * Math.Pow(2, (called + octave * 12 + off - 69) / 12);
                double score = 0;
                // The first five overtones, of which a note has all
                for (int h = 1; h <= 5; h++)
                {
                    double w = 2 * Math.PI * hz * h / Hz, re = 0, im = 0;
                    if (hz * h > Hz * 0.4)
                        break;
                    // Turning a pointer a little further each time gives the same as a sine and a cosine, only much faster.
                    double x = 1, y = 0, dx = Math.Cos(2 * w), dy = Math.Sin(2 * w);
                    for (int i = 0; i < n; i += 2)
                    {
                        double s = c[from + i] * window[i / 2];
                        re += s * x;
                        im += s * y;
                        (x, y) = (x * dx - y * dy, x * dy + y * dx);
                    }
                    score += Math.Sqrt(re * re + im * im) / Math.Sqrt(h);
                }
                // An octave too low has every second overtone only, and one too high misses the lowest.
                score *= octave == 0 ? 1.0 : 0.8;
                if (score > best)
                    (best, key) = (score, called + octave * 12 + off);
            }
        return key;
    }

    /// <summary>Single notes of an instrument, each as long as a breath, for whoever plays it in the game.</summary>
    public async Task Notes(string instrument, string[] keys, string to)
    {
        const double breath = 5;
        for (int i = 0; i < keys.Length; i++)
        {
            var samples = await Samples(instrument, 1);
            int key = KeyOf(keys[i]);
            var sample = samples.MinBy(s => Math.Abs(s.Key - key))!;
            var dry = new[] { new float[(int)((breath + 0.4) * Hz)], new float[(int)((breath + 0.4) * Hz)] };
            Add(dry, [new float[dry[0].Length], new float[dry[0].Length]], sample, Kinds[instrument] with { Attack = 0.03, Release = 0.35 }, Math.Pow(2, (key - sample.Key) / 12), 0, breath, sample.Gain);
            // Whoever blows runs out of breath in the end.
            var one = new Sound(Hz, dry).Mono().Without(120f, 11000f).Faded(0.004, 1.2);
            one = one.Louder(MathF.Pow(10f, (-19f - one.Loudness(3.0)) / 20f));
            if (one.Peak > 0.9f)
                one = one.Louder(0.9f / one.Peak);
            Directory.CreateDirectory(to);
            // Files with only one channel can't be read again.
            Files.WriteOgg(Path.Combine(to, $"{instrument}-{i + 1}.ogg"), new Sound(Hz, [one.Channels[0], one.Channels[0]]), 0.4f);
            Console.WriteLine($"{keys[i]}: from {sample.Key:0.0}, {one.Seconds:0.0} s, loud {one.Loudness(3.0):0.0}, peak {one.Peak:0.00}");
        }
    }

    // --- Reading -------------------------------------------------------------------------------

    private sealed record Line(string Instrument, float Loud, string Notes);

    public async Task Play(string file, string to)
    {
        string title = "", name = Path.GetFileNameWithoutExtension(file);
        double beat = 60, pedal = 4, tail = 9;
        bool strict = false;
        string[] order = [];
        var sections = new Dictionary<string, List<Line>>();
        List<Line>? here = null;
        foreach (var raw in File.ReadAllLines(file))
        {
            string text = raw.Split("//")[0].Trim();
            if (text == "")
                continue;
            if (text.StartsWith('['))
            {
                sections[text.Trim('[', ']')] = here = [];
                continue;
            }
            int colon = text.IndexOf(':');
            string head = text[..colon].Trim(), rest = text[(colon + 1)..].Trim();
            if (here != null)
            {
                var words = head.Split(' ');
                float loud = words.ElementAtOrDefault(1) switch { "ppp" => 0.3f, "pp" => 0.45f, "p" => 0.62f, "mp" => 0.8f, "mf" => 1f, "f" => 1.2f, _ => 0.7f };
                here.Add(new Line(words[0], loud, rest));
            }
            else if (head == "title")
                title = rest;
            else if (head == "beats a minute")
                beat = double.Parse(rest, CultureInfo.InvariantCulture);
            else if (head == "pedal")
                pedal = double.Parse(rest, CultureInfo.InvariantCulture);
            // For tunes that something in the game keeps time with: how long they ring on, and no lingering
            else if (head == "exact, and rings on for")
                (strict, tail) = (true, double.Parse(rest, CultureInfo.InvariantCulture));
            else if (head == "order")
                order = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
        var random = new Random(name.Sum(c => c * 31));
        var played = new Dictionary<string, List<Note>>();
        double at = 0;
        foreach (var part in order)
        {
            double longest = 0;
            foreach (var line in sections[part])
            {
                double t = 0;
                foreach (var token in line.Notes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "|"))
                {
                    var bits = token.Split(':');
                    double beats = bits.Length > 1 ? double.Parse(bits[1], CultureInfo.InvariantCulture) : 1;
                    if (bits[0] != "r")
                    {
                        var keys = bits[0].Split('+').Select(KeyOf).Order().ToArray();
                        for (int i = 0; i < keys.Length; i++)
                        {
                            // The top note sings, and no two are alike.
                            float loud = line.Loud * (i == keys.Length - 1 ? 1f : 0.8f) * (t % pedal == 0 ? 1.05f : 0.95f) * (0.92f + 0.16f * random.NextSingle());
                            var kind = Kinds[line.Instrument];
                            double lasts = kind.Rings ? Math.Max(beats, pedal - t % pedal) : beats;
                            (played.TryGetValue(line.Instrument, out var notes) ? notes : played[line.Instrument] = [])
                                .Add(new Note(at + t + (kind.Rings ? i * 0.028 : 0), lasts, keys[i], loud));
                        }
                    }
                    t += beats;
                }
                if (longest != 0 && Math.Abs(t - longest) > 0.001)
                    Console.WriteLine($"  {name} [{part}] {line.Instrument}: {t} beats instead of {longest}");
                longest = Math.Max(longest, t);
            }
            at += longest;
        }
        // A person never keeps time like a clock: they linger at the end of a phrase.
        double Seconds(double beats) => strict ? 60 / beat * beats : 60 / beat * (beats + 0.10 * Math.Sin(beats * Math.PI / 8) + 0.05 * Math.Sin(beats * Math.PI / 16 + 1) - 0.05 * Math.Sin(1))
            + Math.Max(0, beats - (at - 8)) * 60 / beat * 0.12;
        var dry = new[] { new float[(int)((Seconds(at) + tail) * Hz)], new float[(int)((Seconds(at) + tail) * Hz)] };
        var wet = new[] { new float[dry[0].Length], new float[dry[0].Length] };
        foreach (var (instrument, notes) in played)
        {
            var kind = Kinds[instrument];
            foreach (var note in notes)
            {
                var samples = await Samples(instrument, instrument == "piano" ? note.Loud < 0.6f ? 1 : 2 : 1);
                var sample = samples.MinBy(s => Math.Abs(s.Key - note.Key))!;
                double begin = Seconds(note.At) + random.NextDouble() * (strict ? 0.004 : 0.016), lasts = Seconds(note.At + note.For) - Seconds(note.At);
                Add(dry, wet, sample, kind, Math.Pow(2, (note.Key - sample.Key) / 12), begin, lasts, note.Loud * note.Loud * sample.Gain);
            }
        }
        var room = Room.Fill(wet);
        for (int c = 0; c < 2; c++)
            for (int i = 0; i < dry[c].Length; i++)
                dry[c][i] = dry[c][i] * 0.8f + room[c][i] * 0.55f;
        var all = new Sound(Hz, dry).Without(28f, 9000f).Faded(strict ? 0.001 : 0.01, strict ? tail * 0.8 : 4);
        all = all.Louder(MathF.Pow(10f, ((strict ? -17f : -20f) - all.Loudness(strict ? 1.0 : 3.0)) / 20f));
        if (all.Peak > 0.9f)
            all = all.Louder(0.9f / all.Peak);
        Directory.CreateDirectory(to);
        Files.WriteOgg(Path.Combine(to, name + ".ogg"), all, 0.45f);
        Console.WriteLine($"{name} ({title}): {all.Seconds / 60:0}:{all.Seconds % 60:00}, {played.Sum(p => p.Value.Count)} notes, loud {all.Loudness(3.0):0.0}, peak {all.Peak:0.00}");
    }

    private static void Add(float[][] dry, float[][] wet, Sample sample, Kind kind, double step, double begin, double lasts, float loud)
    {
        var from = sample.Sound.Channels;
        int start = (int)(begin * Hz), end = Math.Min(dry[0].Length, start + (int)((lasts + kind.Release) * Hz));
        double length = from[0].Length - 2, at = 0;
        // Bowed and blown notes that last longer than their recording go back into the middle of it, one laid over the other.
        double turn = length * 0.72, back = length * 0.38, blend = Math.Min(length * 0.2, Hz * 0.9);
        for (int i = start; i < end; i++, at += step)
        {
            if (kind.Rings ? at >= length : false)
                break;
            double t = (double)(i - start) / Hz;
            float level = loud * kind.Gain * (float)(Math.Min(1, t / kind.Attack) * (t < lasts ? 1 : Math.Pow(Math.Max(0, 1 - (t - lasts) / kind.Release), 2)));
            if (!kind.Rings && at >= turn + blend)
                at -= turn - back;
            for (int c = 0; c < 2; c++)
            {
                float s = Read(from[c], at);
                if (!kind.Rings && at > turn)
                {
                    float over = (float)((at - turn) / blend);
                    s = s * MathF.Sqrt(1 - over) + Read(from[c], at - turn + back) * MathF.Sqrt(over);
                }
                s *= level * (c == 0 ? 1 - Math.Max(0, kind.Pan) : 1 + Math.Min(0, kind.Pan));
                dry[c][i] += s;
                wet[c][i] += s;
            }
        }
    }

    private static float Read(float[] c, double at)
    {
        int i = (int)at;
        float t = (float)(at - i);
        float a = c[Math.Max(0, i - 1)], b = c[i], d = c[i + 1], e = c[Math.Min(c.Length - 1, i + 2)];
        return b + 0.5f * t * (d - a + t * (2 * a - 5 * b + 4 * d - e + t * (3 * (b - d) + e - a)));
    }

    /// <summary>A large, soft hall: sound that goes round between eight walls and gets duller each time.</summary>
    private static class Room
    {
        private static readonly int[] Ways = [1557, 1933, 2389, 2767, 3251, 3677, 4129, 4787];

        public static float[][] Fill(float[][] from)
        {
            var lines = Ways.Select(w => new float[w + 32]).ToArray();
            var dull = new float[8];
            var to = new[] { new float[from[0].Length], new float[from[0].Length] };
            var was = new float[8];
            float low = 0f;
            for (int i = 0; i < from[0].Length; i++)
            {
                float sum = 0f;
                for (int k = 0; k < 8; k++)
                {
                    // Each way changes its length a little all the time, or it would ring like metal.
                    double wander = 10 + 9 * Math.Sin(i * (0.4 + k * 0.07) * 2 * Math.PI / Hz + k);
                    double at = i - Ways[k] - wander;
                    float s = 0f;
                    if (at > 0)
                    {
                        long a = (long)at;
                        float t = (float)(at - a);
                        int size = lines[k].Length;
                        s = lines[k][a % size] * (1 - t) + lines[k][(a + 1) % size] * t;
                    }
                    dull[k] += (s - dull[k]) * 0.34f;
                    was[k] = dull[k];
                    sum += dull[k];
                }
                // About four seconds until nothing is left
                float enter = 0.5f * (from[0][i] + from[1][i]);
                low += (enter - low) * 0.02f;
                for (int k = 0; k < 8; k++)
                    lines[k][i % lines[k].Length] = (was[k] - sum * 0.25f) * MathF.Pow(10f, -3f * Ways[k] / Hz / 4.2f) + (k % 2 == 0 ? from[0][i] : from[1][i]) * 0.35f - low * 0.2f;
                to[0][i] = was[0] + was[2] - was[4] + was[6];
                to[1][i] = was[1] - was[3] + was[5] + was[7];
            }
            return to;
        }
    }
}
