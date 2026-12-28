namespace Cloudwall.Shared.Sim;

/// <summary>
/// Hears when someone whistles for their bird. A whistle is one clean tone, much higher than any voice, while speech is made of many at once and
/// hissing of none.
/// </summary>
/// <param name="rate">How many samples a second the sound has.</param>
public sealed class WhistleEar(int rate)
{
    private const float Lowest = 800f, Highest = 4800f, Step = 12.5f, Least = 0.012f, Pure = 0.7f;
    /// <summary>So many of the last pieces must be a tone, of about 20 ms each. After that it has to stop before another one counts.</summary>
    private const int Enough = 9, Remembered = 24, Quiet = 12;
    private uint _tones;
    private int _still = Quiet;
    private bool _told;

    /// <summary>The tone in a piece of sound in Hz, or 0 if it is anything else.</summary>
    public static float ToneIn(ReadOnlySpan<float> sound, int rate)
    {
        float all = 0f, most = 0f, best = 0f;
        foreach (float s in sound)
            all += s * s;
        if (all < Least * Least * sound.Length)
            return 0f;
        // How much of the sound each tone makes up by itself
        for (float tone = Lowest; tone < Highest; tone += Step)
        {
            float times = 2f * MathF.Cos(MathF.Tau * tone / rate), last = 0f, before = 0f;
            foreach (float s in sound)
                (last, before) = (s + times * last - before, last);
            float power = last * last + before * before - times * last * before;
            if (power > most)
                (most, best) = (power, tone);
        }
        return 2f * most > Pure * all * sound.Length ? best : 0f;
    }

    /// <summary>Whether a whistle was just heard, given the next piece of sound. True once for each.</summary>
    public bool Hears(ReadOnlySpan<float> sound)
    {
        bool tone = ToneIn(sound, rate) > 0f;
        _tones = (_tones << 1 | (tone ? 1u : 0u)) & (1u << Remembered) - 1;
        _still = tone ? 0 : _still + 1;
        if (_still >= Quiet)
            _told = false;
        if (_told)
            _tones = 0;
        return !_told && System.Numerics.BitOperations.PopCount(_tones) >= Enough && (_told = true);
    }
}
