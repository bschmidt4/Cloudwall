namespace Cloudwall.Shared.World;

/// <summary>What time it is, as a part of the day from 0 to 1. 0 is sunrise. It follows the real clock, so it goes on while the server is off.</summary>
public static class DayTime
{
    /// <summary>How much of the day is light, sunrise and sunset included.</summary>
    public const float Sunset = 0.75f;
    /// <summary>How long it takes to get light or dark, as a part of the day.</summary>
    public const float Twilight = 0.05f;

    /// <summary>What it looks like on worlds without days: the middle of the morning.</summary>
    public const float Always = 0.25f;

    /// <param name="seconds">Since 1970.</param>
    public static float At(double seconds, int dayMinutes)
    {
        double length = dayMinutes * 60.0;
        return (float)(seconds % length / length);
    }

    /// <summary>1 by day, 0 by night, in between at sunrise and sunset. The night ends just as the sun rises.</summary>
    public static float Daylight(float time)
    {
        float t = time < Sunset ? MathF.Min(time, Sunset - time) / Twilight : 0f;
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
