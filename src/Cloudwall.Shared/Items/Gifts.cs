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
    // From here on only found staffs.
    /// <summary>Three at once, side by side.</summary>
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
public readonly record struct Gift(Spell Deed, Way Way, Price Price, Flaw Flaw, byte Might, byte Reach, byte First, byte Second)
{
    public const int Bytes = 8;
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
    public bool Fine => Suits(Deed, Way, Price) && Flaw is > Flaw.None and <= Flaw.Healing && First < Firsts.Length && Second < Seconds.Length;
    public string Name => Made ? $"{Firsts[First % Firsts.Length]} {Seconds[Second % Seconds.Length]}" : "";

    /// <summary>Two with the same of these are the same power, whatever their measurements.</summary>
    public (Spell, Way, Price, Flaw) Same => (Deed, Way, Price, Flaw);

    /// <summary>Whether something stays for a while, on whoever does it or around them.</summary>
    public static bool Stays(Spell deed) => Clings(deed) || deed == Spell.Ward;
    /// <summary>Whether it changes whoever does it for a while.</summary>
    public static bool Clings(Spell deed) => deed is Spell.Stone or Spell.Feather or Spell.Tread;

    public static bool Suits(Spell deed, Way way, Price price) => deed is > Spell.None and <= Spell.Mend && price is > Price.None and <= Price.Health && way switch
    {
        Way.Quick => true,
        // Being stone, light or on water is all or nothing.
        Way.Mighty => !Clings(deed),
        Way.Lasting => Stays(deed),
        Way.Windy => deed is not (Spell.Gust or Spell.Pull or Spell.Quake or Spell.Tread),
        // Nobody should be able to trade health for health.
        Way.Soothing => deed != Spell.Mend && price != Price.Health,
        Way.Blazing => deed is not (Spell.Bolt or Spell.Tread or Spell.Mend),
        Way.Echoing => deed is Spell.Bolt or Spell.Gust or Spell.Pull or Spell.Quake or Spell.Mend,
        _ => false,
    } && !(deed == Spell.Mend && price == Price.Health);

    /// <summary>Everything that could be, apart from measurements and names.</summary>
    public static IReadOnlyList<Gift> All { get; } =
    [
        .. from deed in Enum.GetValues<Spell>() from way in Enum.GetValues<Way>() from price in Enum.GetValues<Price>() from flaw in Enum.GetValues<Flaw>()
        where flaw != Flaw.None && Suits(deed, way, price) select new Gift(deed, way, price, flaw, 128, 128, 0, 0),
    ];

    /// <summary>A power that nobody has, or none if there is none left.</summary>
    /// <param name="taken">Those that people have.</param>
    /// <param name="next">Gives a random number from 0 to one less than it is given.</param>
    public static Gift Roll(IEnumerable<Gift> taken, GiftRules rules, Func<int, int> next)
    {
        var had = taken.Where(g => g.Made).Select(g => g.Same).ToHashSet();
        // Each deed is as likely as any other, however many ways there are to do it.
        var left = All.Where(g => rules.Of(g.Deed) != null && !had.Contains(g.Same)).GroupBy(g => g.Deed).Select(g => g.ToList()).ToList();
        if (left.Count == 0)
            return default;
        var some = left[next(left.Count)];
        return some[next(some.Count)] with { Might = (byte)next(256), Reach = (byte)next(256), First = (byte)next(Firsts.Length), Second = (byte)next(Seconds.Length) };
    }

    /// <summary>What it does, as if it were a staff.</summary>
    public SpellKind? KindBy(GiftRules rules)
    {
        if (rules.Of(Deed) is not { } kind)
            return null;
        float might = 0.9f + 0.2f * Might / 255f, reach = 0.88f + 0.24f * Reach / 255f;
        (float strong, float rest) = Way switch { Way.Quick => (0.75f, 0.5f), Way.Mighty => (1.25f, 1.4f), _ => (1f, 1f) };
        // How high someone gets goes by the square of how fast they leave the ground, and a small leap would be no better than a jump.
        if (Deed == Spell.Leap)
            strong = MathF.Sqrt(strong);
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
            _ => $"give {k.Strength:0} health to everyone within {k.Reach:0.#} meters, and to yourself",
        };
        return deed + Way switch
        {
            Way.Windy => ". It also throws back whoever stands close", Way.Soothing => $". It also gives you {Soothes:0} health",
            Way.Blazing => ". It also sets the grass on fire", Way.Echoing => ". It happens again a second later", _ => "",
        };
    }

    public string Costs(GiftRules rules) => KindBy(rules) is not { } k ? ""
        : $"Each time takes {(Price == Price.Breath ? $"{k.Cost}% of your breath" : $"{k.Cost} {Price.ToString().ToLowerInvariant()}")} and {k.Rest:0.#} seconds of rest{(Clings(Deed) ? " afterwards" : "")}";

    public string Weakness => Flaw switch
    {
        Flaw.Cold => "Cold gets to you faster", Flaw.Heat => "Heat gets to you faster", Flaw.Hunger => "You get hungry faster", Flaw.Thirst => "You get thirsty faster",
        Flaw.Falls => "Falls hurt you more", Flaw.Fire => "Fire hurts you more", Flaw.Lightning => "You draw lightning", Flaw.Noise => "Animals notice you from further away", _ => "Your wounds heal more slowly",
    };

    /// <summary>All there is to know about it.</summary>
    public string Tells(GiftRules rules) => $"You can {Does(rules)}. {Costs(rules)}. Your weakness: {Weakness.ToLowerInvariant()}";

    // --- Sent and saved -------------------------------------------------------------------------

    private byte[] ToBytes() => [(byte)Deed, (byte)Way, (byte)Price, (byte)Flaw, Might, Reach, First, Second];
    private static Gift From(ReadOnlySpan<byte> b) => new((Spell)b[0], (Way)b[1], (Price)b[2], (Flaw)b[3], b[4], b[5], b[6], b[7]);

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
        if (text.Length != 2 * Bytes)
            return null;
        Span<byte> all = stackalloc byte[Bytes];
        for (int i = 0; i < Bytes; i++)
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

    public string? Problem
    {
        get
        {
            if (Deeds is not { Length: > 0 } || Deeds.Select(d => d.Does).Distinct().Count() < Deeds.Length)
                return "deeds must name at least one, and none twice";
            foreach (var d in Deeds)
                if (!(d.Cost is >= 5 and <= 100 && d.Rest is >= 1f and <= 300f && d.Burns is >= 0f and <= 1000f && d.Does switch
                {
                    Spell.Bolt => d.Strength is >= 1f and <= 100f && d.Speed is >= 10f and <= 200f,
                    Spell.Gust or Spell.Pull or Spell.Quake => d.Strength is >= 1f and <= 20f && d.Reach is >= 1f and <= 16f,
                    Spell.Ward => d.Strength is >= 1f and <= 5000f && d.Reach is >= 1f and <= 8f && d.Seconds is >= 1f and <= 60f,
                    Spell.Blink => d.Reach is >= 1f and <= 10f,
                    Spell.Stone or Spell.Feather or Spell.Tread => d.Seconds is >= 1f and <= 120f,
                    // Whoever leaps higher would be hurt by coming down.
                    Spell.Leap => d.Strength is >= 8f and <= 15f,
                    Spell.Mend => d.Strength is >= 1f and <= 100f && d.Reach is >= 1f and <= 15f,
                    _ => false,
                }))
                    return $"the numbers of {d.Does.ToString().ToLowerInvariant()} make no sense";
            return null;
        }
    }
}
