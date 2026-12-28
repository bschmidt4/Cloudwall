using System.Collections.Frozen;
using System.Globalization;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>How someone does what a strange fruit taught them. Saved as a number, so only ever add to the end, here and below.</summary>
public enum Way : byte
{
    None,
    /// <summary>Weaker, but ready again much sooner.</summary>
    Quick,
    /// <summary>Stronger, with a longer rest.</summary>
    Mighty,
    /// <summary>What stays for a while stays longer.</summary>
    Lasting,
    /// <summary>Throws back whoever stands close.</summary>
    Windy,
    /// <summary>Gives back some health.</summary>
    Soothing,
    /// <summary>Sets the grass on fire where it begins.</summary>
    Blazing,
    /// <summary>Happens once more a second later.</summary>
    Echoing,
    /// <summary>Three at once, side by side. Only found staffs do that.</summary>
    Splitting,
    /// <summary>Weaker, but reaches much further around.</summary>
    Wide,
}

/// <summary>What each use takes.</summary>
public enum Price : byte { None, Breath, Food, Water, Health }

/// <summary>What is worse for good for whoever has such a power.</summary>
public enum Flaw : byte { None, Cold, Heat, Hunger, Thirst, Falls, Fire, Lightning, Noise, Healing }

/// <summary>
/// The one power that someone has from a strange fruit. Nobody else in the world has the same, though others may have something like it. Its parts
/// are saved, as with <see cref="Find"/>, so that it stays what it is when there are more to choose from.
/// </summary>
/// <param name="Might">From 0 to 255, like <paramref name="Reach"/>: how strong it is among those of its kind. Those have a longer rest for it.</param>
/// <param name="First">The beginning of its name, and <paramref name="Second"/> the end.</param>
/// <param name="Cue">What sets it off. The first ones that people had were saved without it, and all had a button.</param>
public readonly record struct Gift(Spell Deed, Way Way, Price Price, Flaw Flaw, byte Might, byte Reach, byte First, byte Second, Cue Cue = Cue.Press)
{
    public const int Bytes = 9;
    /// <summary>The worse ones feel the weather, hunger and so on this many times as much.</summary>
    public const float Worse = 1.5f;
    /// <summary>What a soothing one gives back.</summary>
    public const float Soothes = 12f;
    /// <summary>How far a windy one throws people back, and how fast.</summary>
    public const float WindReach = 5f, WindSpeed = 7f;
    /// <summary>What someone of stone still feels of a blow.</summary>
    public const float StoneFeels = 0.2f;
    public const uint EchoTicks = SimConfig.TickRate;

    // Only ever add to the end of these, or old ones change their names.
    private static readonly string[] Firsts = ["Hollow", "Wandering", "Last", "Silver", "Sleepless", "Crooked", "Gentle", "Drowned", "Burning", "Quiet", "Stubborn", "Borrowed", "Laughing", "Falling", "Patient", "Hungry", "Second", "Nameless", "Bright", "Old"];
    private static readonly string[] Seconds = ["Heron", "Bell", "Moon", "Giant", "Lantern", "Tide", "Fox", "Mountain", "Thread", "Kite", "Hand", "Thunder", "Garden", "Feather", "King", "Door", "Whale", "Spark", "Shepherd", "Mirror"];

    public bool Made => Deed != Spell.None;
    /// <summary>Whether it is made only of what there is, and that goes together.</summary>
    public bool Fine => Suits(Deed, Way, Price, Cue) && Flaw is > Flaw.None and <= Flaw.Healing && First < Firsts.Length && Second < Seconds.Length;
    public string Name => Made ? $"{Firsts[First % Firsts.Length]} {Seconds[Second % Seconds.Length]}" : "";

    /// <summary>Two with the same of these are the same power, whatever their measurements.</summary>
    public (Spell, Way, Cue, Price, Flaw) Same => Items.Deed.Legendary(Deed) ? (Deed, Way.None, Cue.Press, Price.None, Flaw.None) : (Deed, Way, Cue, Price, Flaw);
    /// <summary>Whether it goes off by itself, without a button.</summary>
    public bool Automatic => Cue is not (Cue.Press or Cue.Stored);
    /// <summary>How often it can be used before it has to rest.</summary>
    public int Charges => Deed == Spell.Recall ? 2 : Cue == Cue.Stored || Cue == Cue.Struck && !Clings(Deed) ? Items.Deed.Charges : 1;

    /// <summary>Whether it changes whoever does it for a while.</summary>
    public static bool Clings(Spell deed) => Items.Deed.Of(deed) is { Clings: true };

    /// <summary>Whether there is anything about a deed that can be stronger.</summary>
    private static bool Mightier(Deed deed) => !deed.Clings && (deed.Tells == "" || deed.Does != Spell.Meteor && (deed.Hex != Hex.None || deed.Throws != Throws.None || deed.Tells.Contains("{hurts}") || deed.Tells.Contains("{strength}")));
    private static bool Heals(Spell deed) => deed is Spell.Mend or Spell.Moonwell or Spell.Siphon or Spell.Leech or Spell.Rewind;
    /// <summary>Whether it is all over at once, so that it could happen again.</summary>
    private static bool Instant(Deed deed) => deed.Does is Spell.Bolt or Spell.Gust or Spell.Pull or Spell.Quake or Spell.Mend || deed.Bursts && deed.Does is not (Spell.Thunder or Spell.Meteor or Spell.Spikes);

    public static bool Suits(Spell does, Way way, Price price, Cue cue = Cue.Press) => Items.Deed.Legendary(does) ? (way, price, cue) == (Way.None, Price.None, Cue.Press) : Items.Deed.Of(does) is { } deed && price is > Price.None and <= Price.Health && Suits(deed, cue) && way switch
    {
        Way.Quick => true,
        // Being stone, light or on water is all or nothing.
        Way.Mighty => Mightier(deed),
        Way.Lasting => deed.Lasts && deed.Shape != DeedShape.Runner || deed.Hex != Hex.None || does is Spell.Ward or Spell.Rally,
        Way.Windy => deed.Shape is DeedShape.Self or DeedShape.Move or DeedShape.Trick or DeedShape.Field or DeedShape.Around && deed.Throws == Throws.None && does is not (Spell.Gust or Spell.Pull or Spell.Quake or Spell.Tread or Spell.Fish or Spell.Spider),
        Way.Soothing => price != Price.Health && !Heals(does),
        Way.Blazing => deed.Tells == "" ? does is not (Spell.Bolt or Spell.Tread or Spell.Mend) : deed.Nature != Nature.Element && deed.Shape is DeedShape.Self or DeedShape.Move or DeedShape.Around or DeedShape.Cloak && does != Spell.Fish && !Items.Deed.Hides(does),
        Way.Echoing => Instant(deed),
        Way.Wide => does is Spell.Quake or Spell.Mend || deed.Tells != "" && deed.Shape is DeedShape.Around or DeedShape.Cone or DeedShape.Aimed or DeedShape.Field or DeedShape.Far or DeedShape.Cloak,
        _ => false,
        // Nobody should be able to trade health for health.
    } && !(Heals(does) && price == Price.Health);

    /// <summary>Whether something can set a deed off. What goes off by itself must make sense wherever someone looks.</summary>
    public static bool Suits(Deed deed, Cue cue) => cue switch
    {
        Cue.Press => true,
        Cue.Stored => !deed.Clings && deed.Does is not (Spell.Recall or Spell.Rewind or Spell.Meteor or Spell.Moonwell or Spell.Ward or Spell.Mend),
        Cue.Struck => Items.Deed.Evades(deed.Does),
        Cue.Dodge or Cue.Kill => Follows(deed) && deed.Does != Spell.Rewind,
        // In a pinch, not something that takes them somewhere
        Cue.Low => Follows(deed) && deed.Does != Spell.Magnet,
        // They look at whom they strike.
        Cue.Third => Follows(deed) && deed.Does != Spell.Rewind || deed.Shape is DeedShape.Cone or DeedShape.One or DeedShape.Line or DeedShape.Runner || deed.Does is Spell.Bolt or Spell.Gust or Spell.Pull,
        _ => false,
    };

    /// <summary>Whether a deed is of use to someone who didn't choose the moment.</summary>
    private static bool Follows(Deed deed) => deed.Shape switch
    {
        DeedShape.Self => deed.Does is Spell.Giant or Spell.Tiny or Spell.Swift or Spell.Wolf or Spell.Bear or Spell.Bounce or Spell.Vanish or Spell.Fury or Spell.Keen or Spell.Shade or Spell.Leech or Spell.Decoy,
        DeedShape.Around or DeedShape.Field or DeedShape.Cloak => true,
        DeedShape.Trick => deed.Does is Spell.Quake or Spell.Ward or Spell.Mend or Spell.Rally or Spell.Magnet or Spell.Rewind,
        _ => false,
    };

    /// <summary>In which ways each deed can be done, and what sets it off then: everything that differs in play.</summary>
    public static FrozenDictionary<Spell, (Way Way, Cue Cue)[]> Kinds { get; } = Items.Deed.All.Keys.ToFrozenDictionary(does => does,
        does => (from way in Enum.GetValues<Way>() from cue in Enum.GetValues<Cue>() where Suits(does, way, Price.Breath, cue) select (way, cue)).ToArray());

    /// <summary>Everything that could be, apart from measurements and names.</summary>
    public static IEnumerable<Gift> All =>
        (from deed in Kinds.Keys.Order() from kind in Kinds[deed] from price in Enum.GetValues<Price>() from flaw in Enum.GetValues<Flaw>()
        where flaw != Flaw.None && Suits(deed, kind.Way, price, kind.Cue) select new Gift(deed, kind.Way, price, flaw, 128, 128, 0, 0, kind.Cue)).Concat(Legends);

    /// <summary>The legendary ones. Whoever has one takes nothing but time for it.</summary>
    public static IEnumerable<Gift> Legends => Items.Deed.All.Values.Where(d => d.Nature == Nature.Legend).Select(d => d.Does).Order().Select(d => new Gift(d, Way.None, Price.None, Flaw.Cold, 128, 128, 0, 0));
    /// <summary>How many of 100 fruits teach a legendary one, as long as there is one that nobody has.</summary>
    public const int LegendaryChance = 4;

    /// <summary>How likely each nature is, out of 100.</summary>
    public static int Likely(Nature nature) => nature switch { Nature.Body => 48, Nature.Mind => 30, Nature.Force => 15, Nature.Element => 7, _ => 0 };

    /// <summary>A power that nobody has, or none if there is none left.</summary>
    /// <param name="taken">Those that people have.</param>
    /// <param name="next">Gives a random number from 0 to one less than it is given.</param>
    public static Gift Roll(IEnumerable<Gift> taken, GiftRules rules, Func<int, int> next)
    {
        var had = taken.Where(g => g.Made).Select(g => g.Same).ToHashSet();
        Gift Named(Gift g) => g with { Might = (byte)next(256), Reach = (byte)next(256), First = (byte)next(Firsts.Length), Second = (byte)next(Seconds.Length) };
        if (next(100) < LegendaryChance && Legends.Where(l => rules.Of(l.Deed) != null && !had.Contains(l.Same)).ToList() is { Count: > 0 } free)
            return Named(free[next(free.Count)] with { Flaw = (Flaw)(1 + next((int)Flaw.Healing)) });
        // Within a nature, each deed is as likely as any other, however many ways there are to do it.
        var natures = rules.Deeds.Select(d => Items.Deed.Of(d.Does)!).GroupBy(d => d.Nature).Select(g => (Nature: g.Key, Deeds: g.Select(d => d.Does).ToList())).ToList();
        for (int tries = 0; tries < 200; tries++)
        {
            int at = next(natures.Sum(n => Likely(n.Nature)));
            var deeds = natures.First(n => (at -= Likely(n.Nature)) < 0).Deeds;
            var deed = deeds[next(deeds.Count)];
            var (way, cue) = Kinds[deed][next(Kinds[deed].Length)];
            var gift = new Gift(deed, way, (Price)(1 + next((int)Price.Health)), (Flaw)(1 + next((int)Flaw.Healing)), 0, 0, 0, 0, cue);
            if (Suits(deed, way, gift.Price, cue) && !had.Contains(gift.Same))
                return Named(gift);
        }
        // Hardly any are left, so look for them.
        var left = All.Where(g => rules.Of(g.Deed) != null && !had.Contains(g.Same)).ToList();
        return left.Count == 0 ? default : Named(left[next(left.Count)]);
    }

    /// <summary>What it does, as if it were a staff.</summary>
    public SpellKind? KindBy(GiftRules rules)
    {
        if (rules.Of(Deed) is not { } kind)
            return null;
        if (Items.Deed.Legendary(Deed))
            return kind;
        float might = 0.9f + 0.2f * Might / 255f, reach = 0.88f + 0.24f * Reach / 255f;
        (float strong, float rest) = Way switch { Way.Quick => (0.75f, 0.5f), Way.Mighty => (1.25f, 1.4f), Way.Wide => (0.8f, 1f), _ => (1f, 1f) };
        if (Cue == Cue.Stored)
            (strong, rest) = (strong * 0.8f, rest * 1.8f);
        // What comes by itself comes when it is needed.
        else if (Automatic)
            rest *= 1.3f;
        if (Items.Deed.Of(Deed) is { Tells: not "" } deed)
        {
            bool clings = deed.Clings, moves = deed.Shape == DeedShape.Move && kind.Hurts == 0f;
            // What does nothing that could be weaker doesn't get as far.
            float less = !clings && !Mightier(deed) ? MathF.Min(1f, strong) : 1f, wide = Way == Way.Wide ? 1.4f : 1f;
            float longer = Way == Way.Lasting ? 1.6f : 1f;
            return kind with
            {
                Cost = Price == Price.Breath ? kind.Cost : (int)MathF.Ceiling(kind.Cost / 5f), Rest = kind.Rest * rest * might * reach * (Price == Price.Breath ? 1f : 0.75f),
                // How high and far someone jumps goes by the square of this.
                Strength = kind.Strength * (moves ? MathF.Sqrt(might * strong) : clings ? 1f : might * strong),
                Reach = kind.Reach * reach * wide * (kind.Far == 0f ? less : 1f), Far = kind.Far * reach * less,
                Hurts = kind.Hurts * might * strong, Holds = kind.Holds * might * MathF.Sqrt(strong) * longer,
                Seconds = deed.Shape == DeedShape.Runner || Deed == Spell.Rewind ? kind.Seconds : kind.Seconds * might * longer * (clings && Way == Way.Quick ? 0.75f : 1f),
            };
        }
        // How high someone gets goes by the square of how fast they leave the ground, and a small leap would be no better than a jump.
        if (Deed == Spell.Leap)
            strong = MathF.Sqrt(MathF.Max(0.75f, strong));
        // Who pays with what they have to find first may do it more often.
        rest *= might * reach * (Price == Price.Breath ? 1f : 0.75f);
        // Reaching far is all that jumps have. Hits are checked against where people were, so there is a limit to that.
        float far = kind.Reach * reach * (Deed == Spell.Blink ? strong : 1f);
        return kind with
        {
            Cost = Price == Price.Breath ? kind.Cost : (int)MathF.Ceiling(kind.Cost / 5f), Rest = kind.Rest * rest,
            Strength = Deed is Spell.Stone or Spell.Feather or Spell.Tread ? kind.Strength : kind.Strength * might * strong,
            Reach = Deed == Spell.Blink ? MathF.Min(10f, far) : far,
            Seconds = kind.Seconds * (Clings(Deed) ? might : 1f) * (Way == Way.Lasting ? 1.6f : Way == Way.Quick && Clings(Deed) ? 0.75f : 1f),
        };
    }

    // --- What players are told -----------------------------------------------------------------

    private static string Told(string tells, SpellKind k) => tells.Replace("{hurts} health", $"{k.Hurts:0} health").Replace("{hurts}", $"{k.Hurts:0} damage").Replace("{reach}", $"{k.Reach:0.#}").Replace("{far}", $"{k.Far:0}")
        .Replace("{seconds}", $"{k.Seconds:0.#}").Replace("{holds}", $"{k.Holds:0.#}").Replace("{strength}", $"{k.Strength:0}");

    /// <summary>What it does, such as "throw a bolt of fire", to go after "you can".</summary>
    public string Does(GiftRules rules)
    {
        if (KindBy(rules) is not { } k)
            return "";
        string deed = Deed switch
        {
            Spell.Bolt => $"throw a bolt of fire from your hand that does {k.Strength:0}",
            Spell.Gust => $"throw back everyone in front of you up to {k.Reach:0} meters away, and arrows too",
            Spell.Ward => $"raise a dome that takes {k.Strength:0} damage for everyone in it, for {k.Seconds:0} seconds",
            Spell.Blink => $"jump up to {k.Reach:0.#} meters through the air in an instant",
            Spell.Pull => $"pull everyone in front of you closer, from up to {k.Reach:0} meters away",
            Spell.Quake => $"stamp so hard that everyone within {k.Reach:0.#} meters falls over",
            Spell.Stone => $"turn to stone for {k.Seconds:0.#} seconds. You can't move, nothing throws you over, and blows do a fifth",
            Spell.Feather => $"become light as a feather for {k.Seconds:0.#} seconds, so that you jump high and no fall hurts",
            Spell.Tread => $"walk on water for {k.Seconds:0} seconds",
            Spell.Leap => $"leap {k.Strength * k.Strength / (2f * Locomotion.Gravity):0.#} meters high, and land unharmed from as far",
            Spell.Mend => $"give {k.Strength:0} health to everyone within {k.Reach:0.#} meters, and to yourself",
            _ => Told(Items.Deed.Of(Deed)!.Tells, k),
        };
        return deed + Way switch
        {
            Way.Windy => ". It also throws back whoever stands close", Way.Soothing => $". It also gives you {Soothes:0} health",
            Way.Blazing => ". It also sets the grass on fire", Way.Echoing => ". It happens again a second later", _ => "",
        };
    }

    /// <summary>What sets it off, to go before what it does.</summary>
    public string When => Cue switch
    {
        Cue.Struck => $"When a blow is about to hit you, it misses and lets you", Cue.Dodge => "Rolling out of the way of a blow lets you", Cue.Third => "Every third blow in a row lets you",
        Cue.Low => "Having less than a quarter of your health left lets you", Cue.Kill => "Killing something lets you", _ => "You can",
    };
    private string Often => Automatic ? $", by itself{(Charges > 1 ? $", {Charges} times before it has to rest" : "")}" : Cue == Cue.Stored ? $". You can do so {Charges} times in a row" : "";

    public string Costs(GiftRules rules) => KindBy(rules) is not { } k ? ""
        : Deed == Spell.Landrise ? $"The longer you hold it, the longer it rests, up to {k.Hours:0.#} hours. Nobody else in the world can do this"
        : Items.Deed.Legendary(Deed) ? $"Afterwards it rests for {k.Hours:0.#} hours. Nobody else in the world can do this"
        : $"Each time takes {(Price == Price.Breath ? $"{k.Cost}% of your breath" : $"{k.Cost} {Price.ToString().ToLowerInvariant()}")} and {(Charges > 1 ? "the last one " : "")}{k.Rest:0.#} seconds of rest{(Clings(Deed) ? " afterwards" : "")}";

    public string Weakness => Flaw switch
    {
        Flaw.Cold => "Cold gets to you faster", Flaw.Heat => "Heat gets to you faster", Flaw.Hunger => "You get hungry faster", Flaw.Thirst => "You get thirsty faster",
        Flaw.Falls => "Falls hurt you more", Flaw.Fire => "Fire hurts you more", Flaw.Lightning => "You draw lightning", Flaw.Noise => "Animals notice you from further away", _ => "Your wounds heal more slowly",
    };

    /// <summary>All there is to know about it.</summary>
    public string Tells(GiftRules rules) => $"{When} {Does(rules)}{Often}. {Costs(rules)}. Your weakness: {Weakness.ToLowerInvariant()}";

    // --- Sent and saved -------------------------------------------------------------------------

    private byte[] ToBytes() => [(byte)Deed, (byte)Way, (byte)Price, (byte)Flaw, Might, Reach, First, Second, (byte)Cue];
    private static Gift From(ReadOnlySpan<byte> b) => new((Spell)b[0], (Way)b[1], (Price)b[2], (Flaw)b[3], b[4], b[5], b[6], b[7], (Cue)b[8]);

    public void Write(PacketWriter w)
    {
        w.Bool(Made);
        if (Made)
            foreach (byte b in ToBytes())
                w.Byte(b);
    }

    public static Gift Read(ref PacketReader r)
    {
        if (!r.Bool())
            return default;
        Span<byte> all = stackalloc byte[Bytes];
        for (int i = 0; i < Bytes; i++)
            all[i] = r.Byte();
        return From(all);
    }

    public string ToText() => Convert.ToHexString(ToBytes());

    /// <summary>Null if it is none.</summary>
    public static Gift? Parse(string text)
    {
        // The first ones had no cue.
        if (text.Length != 2 * Bytes && text.Length != 2 * Bytes - 2)
            return null;
        Span<byte> all = stackalloc byte[Bytes];
        all[Bytes - 1] = (byte)Cue.Press;
        for (int i = 0; i < text.Length / 2; i++)
            if (!byte.TryParse(text.AsSpan(2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out all[i]))
                return null;
        return From(all) is { Fine: true } gift ? gift : null;
    }
}

/// <summary>What strange fruits teach, before what makes each one different. From rules.json, under "gifts".</summary>
/// <param name="Deeds">Costs are in percent of all breath, or five times what is taken from food, water or health.</param>
public sealed record GiftRules(SpellKind[] Deeds)
{
    public SpellKind? Of(Spell deed) => Array.Find(Deeds, d => d.Does == deed);

    /// <summary>Whether everything that a deed tells of is there, and nothing goes too far.</summary>
    private static bool Sound(Deed deed, SpellKind d)
    {
        foreach (var (name, value, most) in new[]
                 { ("hurts", d.Hurts, 65f), ("reach", d.Reach, 60f), ("far", d.Far, d.Does == Spell.Anchor ? 500f : 60f), ("seconds", d.Seconds, 90f), ("holds", d.Holds, 12f), ("strength", d.Strength, 60f) })
            if (!(value >= 0f && value <= most) || value == 0f && deed.Tells.Contains($"{{{name}}}"))
                return false;
        return d.Warns is >= 0f and <= 5f && (deed.Shape is not (DeedShape.Aimed or DeedShape.Far or DeedShape.Runner or DeedShape.Line or DeedShape.One) || d.Far >= 1f)
            && (deed.Shape is not (DeedShape.Aimed or DeedShape.Far or DeedShape.Runner or DeedShape.Line or DeedShape.Cone or DeedShape.Around or DeedShape.Field or DeedShape.Cloak) || d.Reach >= 0.5f)
            && (!deed.Lasts || d.Seconds >= 0.5f) && (deed.Hex == Hex.None || d.Holds > 0f);
    }

    public string? Problem
    {
        get
        {
            if (Deeds is not { Length: > 0 } || Deeds.Select(d => d.Does).Distinct().Count() < Deeds.Length)
                return "deeds must name at least one, and none twice";
            foreach (var d in Deeds)
                if (!(Deed.Legendary(d.Does) ? d is { Cost: 0, Rest: >= 1f and <= 10f, Hours: >= 0f and <= 100f } && Sound(Deed.Of(d.Does)!, d) : d.Cost is >= 5 and <= 100 && d.Rest is >= 1f and <= 300f && d.Burns is >= 0f and <= 1000f && d.Does switch
                {
                    Spell.Bolt => d.Strength is >= 1f and <= 100f && d.Speed is >= 10f and <= 200f,
                    Spell.Gust or Spell.Pull or Spell.Quake => d.Strength is >= 1f and <= 20f && d.Reach is >= 1f and <= 16f,
                    Spell.Ward => d.Strength is >= 1f and <= 5000f && d.Reach is >= 1f and <= 8f && d.Seconds is >= 1f and <= 60f,
                    Spell.Blink => d.Reach is >= 1f and <= 10f,
                    Spell.Stone or Spell.Feather or Spell.Tread => d.Seconds is >= 1f and <= 120f,
                    // Whoever leaps higher would be hurt by coming down.
                    Spell.Leap => d.Strength is >= 8f and <= 15f,
                    Spell.Mend => d.Strength is >= 1f and <= 100f && d.Reach is >= 1f and <= 15f,
                    _ => Deed.Of(d.Does) is { Tells: not "" } deed && Sound(deed, d),
                }))
                    return $"the numbers of {d.Does.ToString().ToLowerInvariant()} make no sense";
            return null;
        }
    }
}
