namespace Cloudwall.Shared.World.Towns;

/// <summary>What people do once it is dark.</summary>
public enum NightCustom : byte
{
    Usual,
    /// <summary>They lie down wherever they live.</summary>
    Asleep,
    /// <summary>They sit around the middle of the square.</summary>
    Fireside,
    Dancing,
    /// <summary>They kneel around the square, and look at its middle.</summary>
    Vigil,
    /// <summary>They walk around the square in a line.</summary>
    Rounds,
}

/// <summary>What all of them do together every few minutes by day.</summary>
public enum BreakCustom : byte
{
    None,
    /// <summary>They sit down in small circles.</summary>
    Meal,
    /// <summary>They lie down where they are.</summary>
    Nap,
    Dance,
    /// <summary>They kneel where they are, and all look the same way.</summary>
    Prayer,
    /// <summary>They stand in rows before one of them.</summary>
    RollCall,
}

/// <summary>Someone who isn't like the others there.</summary>
public enum Oddity : byte
{
    /// <summary>Follows whoever comes.</summary>
    Shadow,
    /// <summary>Is always asleep.</summary>
    Sleeper,
    /// <summary>Dances alone.</summary>
    Dancer,
    /// <summary>Kneels all day.</summary>
    Pious,
    /// <summary>Runs around the square.</summary>
    Runner,
    /// <summary>Runs away from strangers.</summary>
    Timid,
    /// <summary>Stands at the edge of the island, and looks out over the clouds.</summary>
    Gazer,
    /// <summary>Has something to say to everyone, and waves both arms at it.</summary>
    Speaker,
    /// <summary>Picks pockets where nobody else does.</summary>
    Pickpocket,
    /// <summary>Two who always go together.</summary>
    Inseparable,
}

/// <summary>What people on one island are used to, apart from how they treat strangers. Each part is drawn on its own, so that hardly two places are alike.</summary>
public sealed record Customs(NightCustom Night, BreakCustom Break, IReadOnlyList<Oddity> Odd)
{
    public static readonly Customs Usual = new(NightCustom.Usual, BreakCustom.None, []);
    public const int MostOdd = 3;

    private static readonly NightCustom[] Nights = [NightCustom.Usual, NightCustom.Usual, NightCustom.Usual, NightCustom.Asleep, NightCustom.Asleep, NightCustom.Asleep, NightCustom.Fireside, NightCustom.Fireside, NightCustom.Fireside, NightCustom.Dancing, NightCustom.Vigil, NightCustom.Rounds];
    private static readonly BreakCustom[] Breaks = [BreakCustom.None, BreakCustom.None, BreakCustom.None, BreakCustom.None, BreakCustom.Meal, BreakCustom.Meal, BreakCustom.Nap, BreakCustom.Dance, BreakCustom.Prayer, BreakCustom.RollCall];

    public static Customs Of(uint seed)
    {
        var dice = new Dice(seed ^ 0xC057035u);
        var (night, pause) = (Nights[dice.Next(Nights.Length)], Breaks[dice.Next(Breaks.Length)]);
        var left = Enum.GetValues<Oddity>().ToList();
        var odd = new List<Oddity>();
        for (int many = dice.Next(MostOdd + 1); many > 0; many--)
        {
            int pick = dice.Next(left.Count);
            odd.Add(left[pick]);
            left.RemoveAt(pick);
        }
        return new Customs(night, pause, odd);
    }

    /// <summary>What someone who arrives would hear, with a space before it, or nothing. Who is odd there one has to find out.</summary>
    public string About => Night switch
    {
        NightCustom.Asleep => " Everyone sleeps at night.", NightCustom.Fireside => " They sit together at night.", NightCustom.Dancing => " They dance through the night.", NightCustom.Vigil => " They pray through the night.",
        NightCustom.Rounds => " They walk in a line at night.", _ => "",
    };
}

public static class Folks
{
    /// <summary>Whether villagers live there, and not only those who fight, or nobody.</summary>
    public static bool Settled(IslandFolk folk) => folk is not (IslandFolk.Nobody or IslandFolk.Warlike) && !Banded(folk);

    /// <summary>Whether bandits took it over.</summary>
    public static bool Banded(IslandFolk folk) => folk is IslandFolk.Robbers or IslandFolk.Drowsy or IslandFolk.Cowardly or IslandFolk.Lurking or IslandFolk.Greedy;

    /// <summary>Whether they have customs of their own. Stone doesn't, and wolves neither.</summary>
    public static bool HasCustoms(IslandFolk folk) => Settled(folk) && folk is not (IslandFolk.Haunted or IslandFolk.Moonstruck);
}
