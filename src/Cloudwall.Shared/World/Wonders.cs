using System.Collections.Concurrent;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>What runs over an island and falls off its edge.</summary>
public enum StreamKind : byte { None, Water, Lava }

/// <summary>What is strange about an island, on top of everything else it is. Most have nothing of the kind, some two things at once.</summary>
/// <param name="Sky">The weather that never ends there, or null where it is that of its region.</param>
/// <param name="Burns">Whether fires burn there that never go out.</param>
/// <param name="Light">Whether everything weighs less there.</param>
public readonly record struct Wonders(SkyKind? Sky, StreamKind Stream, bool Burns, bool Light)
{
    /// <summary>How hard the ground pulls on a light island, as a part of the usual.</summary>
    public const float LightPull = 0.38f;

    public bool Any => Sky != null || Stream != StreamKind.None || Burns || Light;
    public float Pull => Light ? LightPull : 1f;
    /// <summary>Whether what falls there is snow.</summary>
    public bool Snows => Sky == SkyKind.Blizzard;

    private static readonly ConcurrentDictionary<(uint, float), Wonders> Known = new();

    /// <summary>Those of an island. Asked in every step of everyone who moves, so it remembers.</summary>
    public static Wonders On(uint seed, float radius)
    {
        var theme = IslandShape.ThemeOf(seed, radius);
        if (theme == IslandTheme.Vault)
            return default;
        if (Known.TryGetValue((seed, radius), out var known))
            return known;
        // Whoever looks for the next island asks about hundreds that never come.
        if (Known.Count > 4096)
            Known.Clear();
        return Known[(seed, radius)] = Heated(seed, radius, theme, Draw(seed, theme));
    }

    /// <summary>On newer islands, half of all wild ones that are black from ash also have the volcano that it came from.</summary>
    private static Wonders Heated(uint seed, float radius, IslandTheme theme, Wonders all) =>
        IslandShape.IsCrafted(radius) && theme == IslandTheme.Wild && all is { Stream: StreamKind.None, Snows: false } && new Nature(seed, false).Ground == Biome.Volcanic && new Dice(seed ^ 0x1A7Au).Next(2) == 0 ? all with { Stream = StreamKind.Lava } : all;

    private static Wonders Draw(uint seed, IslandTheme theme)
    {
        var dice = new Dice(seed ^ 0x57A4E6u);
        bool wild = theme == IslandTheme.Wild, bare = wild && Nature.FullnessOf(seed) == Fullness.Bare, empty = wild || theme is IslandTheme.Ruins or IslandTheme.Graveyard;
        if (dice.Next(100) >= (bare ? 15 : wild ? 45 : 20))
            return default;
        var all = default(Wonders);
        for (int left = dice.Next(4) == 0 ? 2 : 1; left > 0; left--)
            switch (dice.Next(12))
            {
                case < 4:
                    // Where people live it is only what they could live with.
                    all = all with { Sky = dice.Next(empty ? 14 : 8) switch { < 3 => SkyKind.Rain, < 6 => SkyKind.Storm, < 8 => SkyKind.Fog, < 10 => SkyKind.Blizzard, < 12 => SkyKind.Sandstorm, _ => SkyKind.Eruption } };
                    break;
                case < 7:
                    all = all with { Stream = StreamKind.Water };
                    break;
                case < 8:
                    all = all with { Stream = empty ? StreamKind.Lava : StreamKind.Water };
                    break;
                case < 10 when empty:
                    all = all with { Burns = true };
                    break;
                default:
                    all = all with { Light = true };
                    break;
            }
        // Buildings only stand in a blizzard where everything is built for snow.
        if (all.Snows && !wild && Town.LookOf(theme, seed) != IslandLook.Frosty)
            all = all with { Sky = SkyKind.Fog };
        // Nothing burns for long in the rain.
        return all.Burns && all.Sky is SkyKind.Rain or SkyKind.Storm or SkyKind.Blizzard ? all with { Sky = null } : all;
    }

    /// <summary>What someone who arrives would say about it, with a space before it, or nothing.</summary>
    public string About => string.Concat(
        Sky switch
        {
            SkyKind.Rain => " It never stops raining.", SkyKind.Storm => " A storm rages over it that never ends.", SkyKind.Fog => " Its fog never lifts.", SkyKind.Blizzard => " A blizzard blows there without end.",
            SkyKind.Sandstorm => " A sandstorm blows there without end.", SkyKind.Eruption => " Glowing rocks rain down on it.", _ => "",
        },
        Stream switch { StreamKind.Water => " A river falls off its edge.", StreamKind.Lava => " A river of lava runs off its edge.", _ => "" },
        Burns ? " Its fires never go out." : "", Light ? " Everything weighs less there." : "");
}
