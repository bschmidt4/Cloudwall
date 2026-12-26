using System;

namespace Cloudwall.Game.Client.Voice;

/// <summary>Tells speech from the hum of a room, for an open microphone.</summary>
public sealed class VoiceGate
{
    /// <summary>Quieter than this is never speech.</summary>
    private const float Least = 0.008f;
    private const float AboveNoise = 3f;
    /// <summary>Stays open for this many pieces of silence, so that it doesn't cut off the ends of words.</summary>
    private const int Linger = 12;
    private float _noise = Least;
    private int _open;

    public static float Volume(ReadOnlySpan<float> sound)
    {
        float sum = 0f;
        foreach (float s in sound)
            sum += s * s;
        return sound.IsEmpty ? 0f : MathF.Sqrt(sum / sound.Length);
    }

    public bool Hears(ReadOnlySpan<float> sound)
    {
        float volume = Volume(sound);
        if (volume > MathF.Max(Least, _noise * AboveNoise))
            _open = Linger;
        else if (_open > 0)
            _open--;
        // Follows silence at once, and noise that lasts within seconds. Speech has gaps, so it never gets used to that.
        _noise = volume < _noise ? volume : MathF.Min(volume, MathF.Max(_noise, 0.0005f) * 1.015f);
        return _open > 0;
    }
}
