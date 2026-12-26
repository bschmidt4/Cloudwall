namespace Cloudwall.Shared.Sim;

public enum Loudness : byte { Whisper, Talk, Shout }

/// <summary>How far voices carry, in meters.</summary>
/// <param name="Voices">How many people someone can hear at once. If more talk, these are the clearest.</param>
public sealed record VoiceRules(float Whisper, float Talk, float Shout, int Voices)
{
    /// <summary>How much sound one message holds.</summary>
    public const int FrameMs = 40;
    public const int FramesPerSecond = 1000 / FrameMs;
    /// <summary>The most one message of sound may take.</summary>
    public const int MaxBytes = 160;
    /// <summary>Up to this part of its range, a voice is as loud as it gets.</summary>
    private const float Near = 0.08f;

    public string? Problem => !(Whisper >= 1f && Talk >= Whisper && Shout >= Talk && Shout <= SimConfig.InterestEnter) ? $"whisper, talk and shout must be 1 to {SimConfig.InterestEnter}, each at least as far as the one before"
        : Voices is < 1 or > 16 ? "voices must be 1 to 16" : null;

    public float Range(Loudness loudness) => loudness switch { Loudness.Whisper => Whisper, Loudness.Talk => Talk, _ => Shout };

    /// <summary>How loud a voice is this far away, from 1 to 0 where it can't be heard any more.</summary>
    public float Gain(Loudness loudness, float distance)
    {
        float range = Range(loudness);
        float left = Math.Clamp((range - distance) / (range * (1f - Near)), 0f, 1f);
        return left * left;
    }
}
