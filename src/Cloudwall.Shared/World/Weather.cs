namespace Cloudwall.Shared.World;

/// <summary>What the sky over a region does. Rain and storms are snow where the rules say so. Add new ones at the end.</summary>
public enum SkyKind : byte { Clear, Cloudy, Rain, Storm, Blizzard, Sandstorm, Fog, Ash, Eruption }

/// <summary>How much there is of everything, from 0 to 1.</summary>
/// <param name="Falling">Rain or snow.</param>
/// <param name="Bolts">Lightning. It only strikes once this is full.</param>
/// <param name="Frost">What makes a blizzard worse than a storm.</param>
/// <param name="Ash">It falls from the sky, and nobody should breathe it.</param>
/// <param name="Fire">Glowing rocks fly out of the volcano once this is full.</param>
public readonly record struct SkyState(float Clouds, float Falling, float Wind, float Bolts = 0f, float Frost = 0f, float Sand = 0f, float Mist = 0f, float Ash = 0f, float Fire = 0f)
{
    /// <summary>From here on it wets people.</summary>
    public const float Wets = 0.25f;
    /// <summary>More than this, and trees no longer keep it off, nor does a roof without walls keep off the wind.</summary>
    public const float Heavy = 0.6f;
    /// <summary>From here on sand and ash hurt.</summary>
    public const float Harms = 0.7f;
    /// <summary>A roof higher than this gives no shelter.</summary>
    public const float RoofReach = 15f;

    /// <summary>Where the wind always blows to, looking from above: X and Z.</summary>
    public static readonly System.Numerics.Vector2 WindWay = System.Numerics.Vector2.Normalize(new(5f, 2.2f));

    /// <summary>How many times as wide as usual poison air lies in the hollows.</summary>
    public float Swell => 1f + Mist;

    public static SkyState Of(SkyKind sky) => sky switch
    {
        SkyKind.Cloudy => new(0.7f, 0f, 0f),
        SkyKind.Rain => new(0.9f, 0.5f, 0.35f),
        SkyKind.Storm => new(1f, 1f, 1f, Bolts: 1f),
        SkyKind.Blizzard => new(1f, 1f, 1f, Frost: 1f),
        SkyKind.Sandstorm => new(0.4f, 0f, 1f, Sand: 1f),
        SkyKind.Fog => new(0.6f, 0f, 0f, Mist: 1f),
        SkyKind.Ash => new(0.9f, 0f, 0f, Ash: 1f),
        SkyKind.Eruption => new(1f, 0f, 0f, Ash: 1f, Fire: 1f),
        _ => default,
    };

    public static SkyState Lerp(in SkyState a, in SkyState b, float part)
    {
        float Between(float from, float to) => from + (to - from) * part;
        return new(Between(a.Clouds, b.Clouds), Between(a.Falling, b.Falling), Between(a.Wind, b.Wind), Between(a.Bolts, b.Bolts), Between(a.Frost, b.Frost),
            Between(a.Sand, b.Sand), Between(a.Mist, b.Mist), Between(a.Ash, b.Ash), Between(a.Fire, b.Fire));
    }
}

/// <summary>The sky over a region, on its way from one state to another. The server chooses it, and everyone works out the same from this.</summary>
/// <param name="Since">The tick at which it began to change, or was announced if it is a strong one.</param>
public readonly record struct RegionSky(SkyKind From, SkyKind To, uint Since)
{
    public const float FadeSeconds = 20f;
    /// <summary>How long before it begins strong weather is announced. Long enough to find shelter, or to put on the right thing.</summary>
    public const float WarnSeconds = 60f;

    /// <summary>Whether it is so strong that it is announced, and doesn't last as long. A storm shows by itself what is coming.</summary>
    public static bool IsStrong(SkyKind sky) => sky >= SkyKind.Blizzard;

    private double Begins => Since + (IsStrong(To) && To != From ? WarnSeconds * SimConfig.TickRate : 0f);

    /// <summary>Whether strong weather is announced that hasn't begun yet.</summary>
    public bool IsComing(double tick) => tick < Begins && Begins > Since;

    public SkyState At(double tick) =>
        SkyState.Lerp(SkyState.Of(From), SkyState.Of(To), (float)Math.Clamp((tick - Begins) / (FadeSeconds * SimConfig.TickRate), 0, 1));
}

/// <summary>How often a region has which sky, compared with each other.</summary>
/// <param name="Snow">Whether snow falls instead of rain. It doesn't wet anyone.</param>
public sealed record RegionWeather(float Clear, float Cloudy, float Rain, float Storm, bool Snow = false, float Blizzard = 0f, float Sandstorm = 0f, float Fog = 0f, float Ash = 0f, float Eruption = 0f)
{
    /// <summary>In the order of <see cref="SkyKind"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<float> Chances { get; } = [Clear, Cloudy, Rain, Storm, Blizzard, Sandstorm, Fog, Ash, Eruption];

    /// <param name="roll">0 to 1.</param>
    /// <param name="except">Not this one.</param>
    public SkyKind Pick(float roll, SkyKind? except = null)
    {
        roll *= Chances.Where((_, i) => i != (int?)except).Sum();
        var last = SkyKind.Clear;
        for (int i = 0; i < Chances.Count; i++)
        {
            if (Chances[i] <= 0f || i == (int?)except)
                continue;
            last = (SkyKind)i;
            if ((roll -= Chances[i]) < 0f)
                break;
        }
        return last;
    }
}

/// <summary>What strong weather does. Times are in seconds, distances in meters and harm is out of 100.</summary>
/// <param name="ShortestMinutes">How long it lasts at least, and at most. Not storms.</param>
/// <param name="FrostChill">How much colder a blizzard makes it, on top of the wind.</param>
/// <param name="SandHarm">Health lost each second in the open. The same for ash.</param>
/// <param name="BoltSeconds">How often lightning strikes near someone in the open, on average. The same for rocks.</param>
/// <param name="BoltReach">How close to it is too close.</param>
/// <param name="RockGlass">How many of the rocks leave black glass behind, from 0 to 1.</param>
public sealed record StrongRules(float ShortestMinutes, float LongestMinutes, float FrostChill, float SandHarm, float AshHarm,
    float BoltSeconds, float BoltHarm, float BoltReach, float RockSeconds, float RockHarm, float RockReach, float RockGlass);

/// <param name="ShortestMinutes">How long a sky lasts at least, and at most.</param>
/// <param name="WindChill">How much colder a storm's wind makes it, compared with the climate.</param>
public sealed record WeatherRules(float ShortestMinutes, float LongestMinutes, float WindChill, StrongRules Strong, IReadOnlyDictionary<Biome, RegionWeather> Regions);

/// <summary>Something that comes down from the sky. Add new ones at the end.</summary>
public enum StrikeKind : byte { Lightning, Rock }

/// <summary>What the weather does to someone right now, apart from cold and heat.</summary>
public enum Trouble : byte { None, Sand, Ash }
