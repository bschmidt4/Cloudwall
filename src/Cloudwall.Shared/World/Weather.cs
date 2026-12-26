namespace Cloudwall.Shared.World;

/// <summary>What the sky over a region does. Rain and storms are snow where the rules say so.</summary>
public enum SkyKind : byte { Clear, Cloudy, Rain, Storm }

/// <summary>How much there is of everything, from 0 to 1.</summary>
/// <param name="Falling">Rain or snow.</param>
public readonly record struct SkyState(float Clouds, float Falling, float Wind)
{
    /// <summary>From here on it wets people.</summary>
    public const float Wets = 0.25f;
    /// <summary>More than this, and trees no longer keep it off, nor does a roof without walls keep off the wind.</summary>
    public const float Heavy = 0.6f;
    /// <summary>A roof higher than this gives no shelter.</summary>
    public const float RoofReach = 15f;

    public static SkyState Of(SkyKind sky) => sky switch
    {
        SkyKind.Cloudy => new(0.7f, 0f, 0f),
        SkyKind.Rain => new(0.9f, 0.5f, 0.35f),
        SkyKind.Storm => new(1f, 1f, 1f),
        _ => default,
    };

    public static SkyState Lerp(in SkyState a, in SkyState b, float part) =>
        new(a.Clouds + (b.Clouds - a.Clouds) * part, a.Falling + (b.Falling - a.Falling) * part, a.Wind + (b.Wind - a.Wind) * part);
}

/// <summary>The sky over a region, on its way from one state to another. The server chooses it, and everyone works out the same from this.</summary>
/// <param name="Since">The tick at which it began to change.</param>
public readonly record struct RegionSky(SkyKind From, SkyKind To, uint Since)
{
    public const float FadeSeconds = 20f;

    public SkyState At(double tick) =>
        SkyState.Lerp(SkyState.Of(From), SkyState.Of(To), (float)Math.Clamp((tick - Since) / (FadeSeconds * SimConfig.TickRate), 0, 1));
}

/// <summary>How often a region has which sky, compared with each other.</summary>
/// <param name="Snow">Whether snow falls instead of rain. It doesn't wet anyone.</param>
public sealed record RegionWeather(float Clear, float Cloudy, float Rain, float Storm, bool Snow = false)
{
    /// <param name="roll">0 to 1.</param>
    public SkyKind Pick(float roll)
    {
        roll *= Clear + Cloudy + Rain + Storm;
        return (roll -= Clear) < 0f ? SkyKind.Clear : (roll -= Cloudy) < 0f ? SkyKind.Cloudy : (roll -= Rain) < 0f ? SkyKind.Rain : Storm > 0f ? SkyKind.Storm : Rain > 0f ? SkyKind.Rain : Cloudy > 0f ? SkyKind.Cloudy : SkyKind.Clear;
    }
}

/// <param name="ShortestMinutes">How long a sky lasts at least, and at most.</param>
/// <param name="WindChill">How much colder a storm's wind makes it, compared with the climate.</param>
public sealed record WeatherRules(float ShortestMinutes, float LongestMinutes, float WindChill, IReadOnlyDictionary<Biome, RegionWeather> Regions);
