namespace Cloudwall.Shared.World;

/// <summary>How the animals of an island behave where nobody lives. Each island has its own way.</summary>
public enum Temper : byte
{
    Usual,
    /// <summary>The harmless ones have never seen people. They come and have a look instead of running away.</summary>
    Bold,
    /// <summary>All of them run from people, even those with teeth.</summary>
    Skittish,
    /// <summary>When one runs all others near it run too, the same way.</summary>
    Stampeding,
    /// <summary>Hunters sleep by day, and see much further at night.</summary>
    Nocturnal,
    /// <summary>Hunters warn for a long time and don't go far from their home.</summary>
    Territorial,
    /// <summary>Hunters never give up.</summary>
    Relentless,
    /// <summary>Hunters go after the harmless ones too.</summary>
    Preying,
    /// <summary>Hunters leave people alone, unless someone hurts one of them.</summary>
    Peaceful,
    /// <summary>All hunters of the island are one pack.</summary>
    United,
    /// <summary>All harmless ones are one herd that never stays in one place.</summary>
    Migrating,
    /// <summary>The harmless ones walk behind whoever comes, one after the other.</summary>
    Trailing,
    /// <summary>The harmless ones drop and play dead instead of running.</summary>
    Feigning,
    /// <summary>Hunters walk behind people, and only attack those who don't look.</summary>
    Stalking,
    /// <summary>Hunters lie low, and attack without a warning whoever comes too close.</summary>
    Ambushing,
    /// <summary>Hunters fight each other.</summary>
    Feuding,
    /// <summary>One hunter is much stronger than the others. When it dies, they run from people.</summary>
    Led,
    /// <summary>When a harmless one runs, the hunters near it come and see why.</summary>
    Alarming,
    /// <summary>Hunters mind nobody by day, and never give up at night.</summary>
    Lunar,
    /// <summary>Hunters leave people alone until one animal of the island is killed. Then all of them come.</summary>
    Vengeful,
}

public static class Tempers
{
    private static readonly (Temper Temper, int Share)[] Shares = [(Temper.Usual, 25), (Temper.Bold, 10), (Temper.Skittish, 7), (Temper.Stampeding, 10), (Temper.Nocturnal, 10), (Temper.Territorial, 8), (Temper.Relentless, 7), (Temper.Preying, 11), (Temper.Peaceful, 6), (Temper.United, 6),
        (Temper.Migrating, 8), (Temper.Trailing, 8), (Temper.Feigning, 7), (Temper.Stalking, 8), (Temper.Ambushing, 8), (Temper.Feuding, 8), (Temper.Led, 8), (Temper.Alarming, 7), (Temper.Lunar, 7), (Temper.Vengeful, 6)];

    public static Temper Of(uint seed)
    {
        int roll = new Dice(seed ^ 0x7E39E2u).Next(Shares.Sum(s => s.Share));
        foreach (var (temper, share) in Shares)
            if ((roll -= share) < 0)
                return temper;
        return Temper.Usual;
    }

    /// <summary>What someone who arrives would say about it, with a space before it, or nothing.</summary>
    public static string About(Temper temper) => temper switch
    {
        Temper.Bold => " Its animals have never seen people.", Temper.Skittish => " Its animals run from every sound.", Temper.Stampeding => " When one animal runs there, all of them do.", Temper.Nocturnal => " Its hunters wake at night.",
        Temper.Territorial => " Its hunters guard their homes, and nothing else.", Temper.Relentless => " Its hunters never give up.", Temper.Preying => " Its hunters live off the herds.", Temper.Peaceful => " Its hunters leave people in peace.",
        Temper.United => " All its hunters are one pack.", Temper.Migrating => " Its herds never rest.", Temper.Trailing => " Its animals walk behind whoever comes.", Temper.Feigning => " Its animals play dead when they are afraid.",
        Temper.Stalking => " Its hunters only attack those who look away.", Temper.Ambushing => " Its hunters lie in wait.", Temper.Feuding => " Its hunters hate each other more than people.", Temper.Led => " Its hunters have a leader.",
        Temper.Alarming => " Its hunters listen to what the other animals fear.", Temper.Lunar => " Its hunters are peaceful, but not at night.", Temper.Vengeful => " Whoever kills there will be hunted.", _ => "",
    };
}
