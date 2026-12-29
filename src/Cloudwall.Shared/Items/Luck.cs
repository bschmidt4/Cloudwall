using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>What luck brings someone. Told to clients as a number, so only ever add to the end.</summary>
public enum Fate : byte
{
    Nothing,
    // Good
    Mend, Haste, Feast, Gold, Shelter, Breath, Thunder, Burst,
    // The best there is
    Treasure, Riches, Steed,
    // Neither
    Hop, Together, Fish, Hares, Fog,
    // Bad
    Hunger, Weak, Dizzy, Hurled, Frozen, Flames,
    // Worst
    Bolt, Rock, Bear, Wolves, Swarm, Halved,
}

/// <summary>How welcome that is.</summary>
public enum Tone : byte { Worst, Bad, Odd, Good, Best }

/// <summary>What the tune of a music box does to everyone who hears it. Told apart by number, so only ever add to the end.</summary>
public enum Tune : byte { Hop, Haste, Mend, Weary, Drift, Calm }

/// <summary>How things that decide by luck work. From rules.json, under "luck". Rests are in seconds.</summary>
/// <param name="Gold">How many coins it brings at most. The least is half of that.</param>
/// <param name="Riches">The same for the best of luck.</param>
/// <param name="BoxSeconds">How long a music box plays, and <paramref name="BoxReach"/> how far away it is heard, in meters.</param>
public sealed record LuckRules(float DiceRest, float CoinRest, float DeckRest, float BoxRest, int Gold, int Riches, float BoxSeconds, float BoxReach)
{
    public string? Problem => !(new[] { DiceRest, CoinRest, DeckRest, BoxRest }.All(r => r is >= 1f and <= 7200f)) ? "every rest must be 1 to 7200 seconds"
        : Gold is not (>= 2 and <= 1000) || Riches is not (>= 2 and <= 1000) ? "gold and riches must be 2 to 1000"
        : BoxSeconds is not (>= 3f and <= 120f) || BoxReach is not (>= 3f and <= 60f) ? "boxSeconds must be 3 to 120 and boxReach 3 to 60" : null;

    public float RestOf(BladeForm form) => form switch { BladeForm.Dice => DiceRest, BladeForm.TwoFates => CoinRest, BladeForm.Deck => DeckRest, BladeForm.MusicBox => BoxRest, _ => 1f };
}

/// <summary>
/// What dice, coins, cards, music boxes and jars can bring. Which numbers or cards bring what follows from how each was made, so that everyone
/// can read it beforehand. What it will be this time only the server knows, or the thing itself as it comes to rest.
/// </summary>
public static class Luck
{
    public const int FewestCards = 7, MostCards = 12;

    /// <summary>What someone could bring themselves on purpose, but would not want.</summary>
    private static readonly ImmutableArray<Fate> Worst = [Fate.Bolt, Fate.Rock, Fate.Bear, Fate.Wolves, Fate.Swarm, Fate.Halved], Bad = [Fate.Hunger, Fate.Weak, Fate.Dizzy, Fate.Hurled, Fate.Frozen, Fate.Flames],
        Odd = [Fate.Hop, Fate.Together, Fate.Fish, Fate.Hares, Fate.Fog], Good = [Fate.Mend, Fate.Haste, Fate.Feast, Fate.Gold, Fate.Shelter, Fate.Breath, Fate.Thunder, Fate.Burst], Best = [Fate.Treasure, Fate.Riches, Fate.Steed];

    /// <summary>What a coin can bring: to its owner, or to whoever they fight.</summary>
    public static readonly ImmutableArray<Fate> OfCoins = [Fate.Mend, Fate.Haste, Fate.Shelter, Fate.Breath, Fate.Burst, Fate.Thunder];
    /// <summary>What can be in a jar.</summary>
    public static readonly ImmutableArray<Fate> OfJars = [Fate.Bolt, Fate.Bolt, Fate.Swarm, Fate.Swarm, Fate.Gold, Fate.Gold, Fate.Riches, Fate.Steed, Fate.Hares, Fate.Fish, Fate.Flames, Fate.Fog];

    public static Tone ToneOf(Fate fate) => fate switch
    {
        Fate.Nothing or >= Fate.Hop and <= Fate.Fog => Tone.Odd, <= Fate.Burst => Tone.Good, <= Fate.Steed => Tone.Best, <= Fate.Flames => Tone.Bad, _ => Tone.Worst,
    };

    /// <summary>In words, to go after "It brings" or a colon.</summary>
    public static string Tell(Fate fate) => fate switch
    {
        Fate.Mend => "all your health", Fate.Haste => "quick feet for a minute", Fate.Feast => "a full stomach", Fate.Gold => "some coins", Fate.Shelter => "a dome around you", Fate.Breath => "all your breath",
        Fate.Thunder => "lightning on whoever is after you", Fate.Burst => "a blast that throws everyone else back", Fate.Treasure => "a rare find", Fate.Riches => "a heap of coins", Fate.Steed => "a horse",
        Fate.Hop => "a jump into the air for everyone", Fate.Together => "everyone close together", Fate.Fish => "fish from the sky", Fate.Hares => "a lot of rabbits", Fate.Fog => "a cloud to hide in",
        Fate.Hunger => "hunger and thirst", Fate.Weak => "weak arms for half a minute", Fate.Dizzy => "a spinning head", Fate.Hurled => "a hard throw backwards", Fate.Frozen => "ice around you", Fate.Flames => "a ring of fire",
        Fate.Bolt => "lightning on you", Fate.Rock => "a glowing rock on you", Fate.Bear => "a bear", Fate.Wolves => "wolves", Fate.Swarm => "scorpions", Fate.Halved => "the loss of half your health", _ => "nothing",
    };

    public static string Tell(Tune tune) => tune switch
    {
        Tune.Hop => "nobody can keep their feet on the ground", Tune.Haste => "everyone runs faster", Tune.Mend => "everyone's wounds close", Tune.Weary => "nobody can strike hard", Tune.Drift => "everyone begins to float", _ => "every animal stands still",
    };

    /// <summary>Everything that was rolled goes into it, so no two are alike.</summary>
    private static Dice DiceOf(in Find f)
    {
        uint h = 2166136261;
        foreach (byte b in (ReadOnlySpan<byte>)[(byte)f.Form, (byte)f.Stuff, f.Guard, f.Grip, f.Pommel, f.Trim, f.Wrap, f.Length, f.Width, f.Bend, f.Might, f.First, f.Second])
            h = (h ^ b) * 16777619;
        return new Dice(h);
    }

    private static Fate Any(ImmutableArray<Fate> of, ref Dice dice) => of[dice.Next(of.Length)];

    /// <summary>What a throw of a pair of dice brings, from 2 to 12. The rarest numbers are the best and the worst, and what is rare itself is kinder.</summary>
    public static Fate OfThrow(in Find pair, int number)
    {
        var dice = DiceOf(pair);
        var all = new Fate[13];
        for (int i = 2; i <= 12; i++)
            all[i] = Any(i switch { 2 => Worst, 3 or 4 => Bad, 5 => pair.Grade == FindGrade.Wonder ? Odd : Bad, 6 => Odd, 7 => pair.Grade == FindGrade.Odd ? Odd : Good, 12 => Best, _ => Good }, ref dice);
        // One that is lucky for most would be boring without this.
        all[3] = Any(Worst, ref dice);
        return number is >= 2 and <= 12 ? all[number] : Fate.Nothing;
    }

    public static Fate OfCoin(in Find coin)
    {
        var dice = DiceOf(coin);
        return Any(OfCoins, ref dice);
    }

    public static Tune OfBox(in Find box) => (Tune)(box.Might % 6);

    /// <summary>The cards of a deck. Which of them comes next nobody knows.</summary>
    public static Fate[] OfDeck(in Find deck)
    {
        var dice = DiceOf(deck);
        int count = FewestCards + dice.Next(MostCards - FewestCards + 1);
        var all = new List<Fate> { Any(Best, ref dice), Any(Worst, ref dice), Any(Worst, ref dice) };
        while (all.Count < count)
            all.Add(Any(dice.Next(10) switch { < 5 => Good, < 7 => Odd, 7 when deck.Grade == FindGrade.Wonder => Best, _ => Bad }, ref dice));
        return Shuffled(all, ref dice);
    }

    /// <summary>Which cards are left, given one bit for each that was drawn.</summary>
    public static List<int> CardsLeft(in Find deck, ushort drawn)
    {
        int count = OfDeck(deck).Length;
        return [.. Enumerable.Range(0, count).Where(i => (drawn >> i & 1) == 0)];
    }

    private static Fate[] Shuffled(List<Fate> all, ref Dice dice)
    {
        for (int i = all.Count - 1; i > 0; i--)
        {
            int k = dice.Next(i + 1);
            (all[i], all[k]) = (all[k], all[i]);
        }
        return [.. all];
    }

    /// <summary>Which number of a die is up. What faces up as it lies unturned is the 1, and opposite sides make 7.</summary>
    public static int FaceOf(in Quaternion turn)
    {
        var up = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(turn));
        float x = MathF.Abs(up.X), y = MathF.Abs(up.Y), z = MathF.Abs(up.Z);
        return y >= x && y >= z ? up.Y > 0f ? 1 : 6 : x >= z ? up.X > 0f ? 2 : 5 : up.Z > 0f ? 3 : 4;
    }

    /// <summary>Whether the side of a coin with the sun on it is up.</summary>
    public static bool Heads(in Quaternion turn) => Vector3.Transform(Vector3.UnitY, turn).Y > 0f;
}

/// <summary>Something that decides by luck, as everyone near is told.</summary>
/// <param name="By">Who used it.</param>
/// <param name="Frame">The island it is on, and <paramref name="At"/> where on that.</param>
/// <param name="Roll">The number of the dice, 1 for heads and 0 for tails, or which card it is.</param>
/// <param name="Seconds">How long it takes until that shows, or how long a music box plays.</param>
public readonly record struct LuckInfo(uint By, Find Find, ushort Frame, Vector3 At, float Yaw, byte Roll, Fate Fate, float Seconds);
