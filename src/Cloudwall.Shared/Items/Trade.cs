using System.Globalization;
using System.Numerics;
using System.Text.Json.Serialization;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>What traders pay for. Saved by name, so never rename one.</summary>
public enum JobKind : byte { Bring, Hunt, Scout }

/// <summary>Something a trader pays for. Any trader does, so nobody has to find the same one again.</summary>
/// <param name="What">The id of an item, the name of a <see cref="CreatureKind"/>, or that of a place.</param>
/// <param name="Done">How many of the <paramref name="Count"/> were hunted, or 1 once the place was visited. Unused for what is brought.</param>
/// <param name="Place">Where to go, for a place.</param>
public sealed record Job(JobKind Kind, string What, int Count, int Pay, int Done = 0, Vector2 Place = default)
{
    /// <summary>How close someone must come to a place to have seen it.</summary>
    public const float SeenFrom = 60f;
    private const int LongestName = 40;

    /// <summary>Whether it can be paid, as far as that doesn't depend on what is in the pack.</summary>
    public bool Complete => Kind == JobKind.Bring || Done >= Count;

    public void Write(PacketWriter w)
    {
        w.Byte((byte)Kind);
        w.String(What);
        w.VarUInt((uint)Count);
        w.VarUInt((uint)Pay);
        w.VarUInt((uint)Done);
        w.Single(Place.X);
        w.Single(Place.Y);
    }

    public static Job Read(ref PacketReader r) => new((JobKind)r.Byte(), r.String(LongestName * 4), (int)r.VarUInt(), (int)r.VarUInt(), (int)r.VarUInt(), new Vector2(r.Single(), r.Single()));

    public static List<Job> ReadAll(ref PacketReader r)
    {
        var jobs = new List<Job>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed && jobs.Count < 50; n--)
            jobs.Add(Read(ref r));
        return jobs;
    }

    /// <summary>As saved: "Hunt,Wolf,3,30,1,0,0;Scout,Swamp 1,1,40,0,-126,1996".</summary>
    public static string Save(IEnumerable<Job> jobs) => string.Join(';', jobs.Select(j => string.Create(CultureInfo.InvariantCulture, $"{j.Kind},{j.What},{j.Count},{j.Pay},{j.Done},{j.Place.X},{j.Place.Y}")));

    /// <summary>Leaves out what can't be read, because a job is no reason to refuse a whole world.</summary>
    public static Job[] Load(string text)
    {
        var all = new List<Job>();
        foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (part.Split(',') is [var kind, var what, var count, var pay, var done, var x, var z] && Enum.TryParse<JobKind>(kind, out var k) && Enum.IsDefined(k)
                && int.TryParse(count, CultureInfo.InvariantCulture, out int c) && int.TryParse(pay, CultureInfo.InvariantCulture, out int p) && int.TryParse(done, CultureInfo.InvariantCulture, out int d)
                && float.TryParse(x, CultureInfo.InvariantCulture, out float px) && float.TryParse(z, CultureInfo.InvariantCulture, out float pz))
                all.Add(new Job(k, what, c, p, d, new Vector2(px, pz)));
        return [.. all];
    }
}

/// <summary>What a trader may have with them, and with which chance.</summary>
/// <param name="Themes">Who mostly sells it. Without any, everybody may have it.</param>
public sealed record StockLine(ItemKind Item, int Least, int Most, float Chance, IReadOnlyList<TradeTheme> Themes);

/// <param name="Offers">How many each trader has.</param>
/// <param name="AtOnce">How many someone can have taken on at the same time.</param>
/// <param name="ScoutPay">What visiting a place pays, and how much more for each kilometer to it.</param>
/// <param name="ScoutFrom">Places closer than this many meters are not worth paying for.</param>
public sealed record JobRules(int Offers, int AtOnce, IReadOnlyList<(ItemKind Item, int Count, int Pay)> Bring, IReadOnlyList<(CreatureKind Kind, int Count, int Pay)> Hunt, int ScoutPay, float ScoutPerKm, float ScoutFrom);

/// <summary>Traders who wander along the old roads with a guard and a pack animal.</summary>
/// <param name="Parties">How many there are.</param>
/// <param name="ReturnMinutes">How long after one is killed another sets out.</param>
/// <param name="HaltMinutes">How long they rest at the end of each road. Then they have new things as well.</param>
/// <param name="Purse">With how many coins they set out. They can't pay more than they have.</param>
/// <param name="BuysFor">Which part of its value they pay for something.</param>
/// <param name="WantedFor">How many times as much for things they look for.</param>
/// <param name="RelicFor">How many times as much a relic is worth.</param>
/// <param name="GrudgeMinutes">For how long no trader deals with someone who killed one of them.</param>
/// <param name="Wants">How many kinds of things each of them looks for.</param>
public sealed record TradeRules(ItemKind Coin, int Parties, float ReturnMinutes, float HaltMinutes, int Purse, float BuysFor, float WantedFor, float RelicFor, float GrudgeMinutes, int Wants,
    IReadOnlyList<StockLine> Stock, CreatureRules Trader, CreatureRules Guard, CreatureRules Mule, JobRules Jobs)
{
    /// <summary>How far away one can talk to a trader.</summary>
    public const float Reach = 3.5f;
    public const int MostParties = 200;

    /// <summary>How many coins this many of something cost.</summary>
    public static int Cost(ItemKind kind, int count) => Math.Max(1, (int)MathF.Ceiling(kind.Value * count - 0.001f));

    /// <summary>How many coins a trader pays for something. 0 if they don't want it, or too few of it.</summary>
    public int Worth(in ItemStack stack, GameData data, bool wanted)
    {
        if (stack.Empty)
            return 0;
        var kind = data.KindOf(stack);
        float worn = kind.Uses > 0 ? 1f - (float)stack.Wear / kind.Uses : 1f;
        return (int)MathF.Floor(kind.Value * stack.Count * BuysFor * (wanted ? WantedFor : 1f) * (stack.Traits != Trait.None ? RelicFor : 1f) * worn + 0.001f);
    }

    /// <summary>Those who live where traders have their stalls. They are like traders, but have nothing on them.</summary>
    public CreatureRules Villager { get; } = Trader with { Kind = CreatureKind.Villager, Gives = [] };

    public CreatureRules? Of(CreatureKind kind) => kind switch { CreatureKind.Trader => Trader, CreatureKind.Villager => Villager, CreatureKind.Guard => Guard, CreatureKind.Mule => Mule, _ => null };
}

/// <summary>How it went with a trader, or with others who live on islands.</summary>
public enum TradeResult : byte
{
    Bought, Sold, TookJob, Paid, GaveUp,
    TooFewCoins, NoRoom, PurseEmpty, Worthless, TooManyJobs, NotDone, Gone,
    /// <summary>They attacked a trader not long ago.</summary>
    Grudge,
    /// <summary>Not where new players arrive, or it would be a market where nobody can be robbed.</summary>
    NotHere,
    /// <summary>Someone attacks them.</summary>
    Scared,
    /// <summary>They think someone like that is beneath them.</summary>
    Beneath,
    /// <summary>Someone beat the bandits or beasts before their home, and gets coins.</summary>
    Thanks,
    /// <summary>They give everyone a present, once. Tells which item instead of how many coins.</summary>
    Gift,
    /// <summary>One of them took coins out of someone's pocket, and that person hit them and has the coins back.</summary>
    Robbed, GotBack,
    /// <summary>In a game of catch it is someone's turn now, or they caught one of the others.</summary>
    Tagged, Caught,
    /// <summary>In a game of hide and seek: they hide now, one was found, and how many are left, or all were.</summary>
    HideBegins, Found, FoundAll,
    /// <summary>In a race: it begins in so many seconds, someone left before that, or came first, or second.</summary>
    RaceBegins, TooEarly, RaceWon, RaceLost,
    /// <summary>Someone who crept up on one of them was seen, or not.</summary>
    SeenMoving, CreptUp,
    /// <summary>People knelt before someone, who gets a present. The same for a whole story, for hearing what others whisper, and for ending a quarrel.</summary>
    Revered, Listened, Overheard, Reconciled,
    /// <summary>Someone ate what a person held in their hand, and paid that many coins.</summary>
    Ate,
    /// <summary>Those who seemed friendly are not.</summary>
    Betrayed,
    /// <summary>Bandits want that many coins, or got them.</summary>
    TollAsked, TollPaid,
    /// <summary>The guns of an island are being aimed at someone, one was fired as a warning, someone set foot where they are meant for that, or nobody is left to fire them.</summary>
    GunsAim, GunsWarn, GunsWake, GunsSilent,
    /// <summary>They only trade by day.</summary>
    Closed,
    /// <summary>There is no room to lay anything out.</summary>
    NoSpace,
    /// <summary>To take on a job someone has to put an arrow through the note.</summary>
    NeedsArrow,
    /// <summary>Someone else is selling them something.</summary>
    Occupied,
    /// <summary>Someone bowed to those who look past everyone, danced or prayed along, or sat still until the shy were no longer afraid. Each gets a present.</summary>
    Noticed, DancedAlong, PrayedAlong, Trusted,
}
