namespace Cloudwall.Shared.Items;

/// <summary>What a cooked meal does to whoever eats it, for some minutes. At most 15 kinds, because it shares a byte with its strength.</summary>
public enum Effect : byte
{
    None,
    /// <summary>The cold is easier to bear.</summary>
    Warming,
    /// <summary>The heat is easier to bear.</summary>
    Cooling,
    /// <summary>Stamina comes back faster.</summary>
    Tireless,
    /// <summary>Health comes back faster.</summary>
    Healing,
    /// <summary>Poison air does nothing.</summary>
    Breathing,
    /// <summary>The only bad one: hunger comes faster, and nothing heals.</summary>
    Queasy,
    /// <summary>Blows do more.</summary>
    Strong,
    /// <summary>Everything that hurts does so less.</summary>
    Sturdy,
    /// <summary>Hunger comes more slowly.</summary>
    Filling,
}

/// <summary>How well something was cooked.</summary>
public enum Grade : byte { None, Ruined, Poor, Plain, Good, Splendid, Perfect }

/// <summary>What kind of dish came of it, which depends on what it was cooked in.</summary>
public enum Style : byte { None, Fried, Baked, Stew, Soup, Roasted }

/// <summary>What sort of food an ingredient is. Only for the name of the dish, and because raw meat and fish make people sick.</summary>
public enum FoodSort : byte { Green, Meat, Fish, Fruit, Grain, Herb }

/// <summary>How far along an ingredient is that is on the fire. Everybody can see that.</summary>
public enum Stage : byte { Raw, Browning, Done, Dark, Burnt }

/// <summary>What the pot smells of, which is a hint at how well its contents go together.</summary>
public enum Smell : byte { None, Foul, Plain, Good, Wonderful, Burnt }

/// <summary>What eating something gives. Every cooked meal is different, so each carries its own.</summary>
/// <param name="Strength">How strong the effect is, from 1 to 3.</param>
/// <param name="Main">One more than the item that it is mostly made of, or 0 for old meals and raw food.</param>
/// <param name="Side">The same for what comes second.</param>
public readonly record struct Meal(byte Food, byte Water, Effect Effect = Effect.None, byte Minutes = 0, byte Strength = 0, Grade Grade = Grade.None, Style Style = Style.None, ushort Main = 0, ushort Side = 0)
{
    public bool Edible => Food > 0 || Water > 0;
}

/// <summary>How an ingredient cooks.</summary>
/// <param name="Seconds">About how long it takes. Every world is a little different.</param>
/// <param name="As">What it is called in a dish, such as "meat".</param>
public sealed record CookKind([property: System.Text.Json.Serialization.JsonRequired] float Seconds, [property: System.Text.Json.Serialization.JsonRequired] string As, FoodSort Sort = FoodSort.Green);

/// <summary>Something to cook in, which is put on a fire.</summary>
/// <param name="Most">How many ingredients fit in.</param>
/// <param name="Sips">How many drinks of water do. 0 for a pan.</param>
public sealed record VesselKind([property: System.Text.Json.Serialization.JsonRequired] int Most, int Sips = 0);

/// <summary>How cooking works, as far as everybody may know. What goes well together is a secret of each world that only its server knows.</summary>
/// <param name="Makes">The item that every meal is.</param>
/// <param name="PerPortion">How many ingredients make one portion.</param>
/// <param name="MinutesEach">How long an effect lasts for each ingredient in a portion that adds to it.</param>
/// <param name="SipSeconds">How long it takes until a drink of water has boiled away.</param>
/// <param name="Warms">How much of the cold a warming meal takes away, in the numbers of the climate.</param>
/// <param name="Cools">How much of the heat a cooling one does.</param>
/// <param name="Heals">How many times faster health comes back after a healing one.</param>
/// <param name="Strong">How much more blows do, as a part of what they do.</param>
/// <param name="Sturdy">How much less harm does.</param>
/// <param name="Filling">How much more slowly hunger comes.</param>
/// <param name="Queasy">How many times faster it comes for someone queasy.</param>
public sealed record CookRules(ItemKind Makes, int PerPortion, int MinutesEach, int MostMinutes, float SipSeconds, float Warms, float Cools, float Heals, float Strong, float Sturdy, float Filling, float Queasy)
{
    /// <summary>How much the strength of an effect changes what it does. Meals from before there were strengths are ordinary.</summary>
    public static float Of(byte strength) => strength switch { 1 => 0.65f, 3 => 1.4f, _ => 1f };

    /// <summary>How much an effect changes what the weather feels like: above 0 against the cold, below 0 against the heat.</summary>
    public float Eases(Effect effect, byte strength = 2) => effect switch { Effect.Warming => Warms, Effect.Cooling => -Cools, _ => 0f } * Of(strength);

    /// <summary>How many times faster than usual someone heals.</summary>
    public float Hastens(Effect effect, byte strength = 2) => effect switch { Effect.Healing => 1f + (Heals - 1f) * Of(strength), Effect.Queasy => 0f, _ => 1f };

    /// <summary>How many times faster than usual someone gets hungry.</summary>
    public float Hungers(Effect effect, byte strength = 2) => effect switch { Effect.Filling => 1f - Filling * Of(strength), Effect.Queasy => Queasy, _ => 1f };

    /// <summary>By how much someone's blows are multiplied.</summary>
    public float Strikes(Effect effect, byte strength = 2) => effect == Effect.Strong ? 1f + Strong * Of(strength) : 1f;

    /// <summary>By how much what hurts someone is.</summary>
    public float Suffers(Effect effect, byte strength = 2) => effect == Effect.Sturdy ? 1f - Sturdy * Of(strength) : 1f;
}

/// <summary>What everybody can see of a pot or pan on a fire.</summary>
/// <param name="Vessel">The item it is.</param>
/// <param name="In">What is cooking in it, in the order in which it went in.</param>
/// <param name="Ready">What is left to serve, if it was served already. Then nothing else is in it.</param>
public sealed record PotView(ushort Vessel, int Sips, Smell Smell, IReadOnlyList<(ushort Item, Stage Stage)> In, ItemStack Ready)
{
    /// <summary>More than fits in any vessel.</summary>
    public const int Limit = 20;

    public bool Bare => In.Count == 0 && Ready.Empty;

    /// <summary>How much is in it, in short, so that nobody takes anything else than what they saw.</summary>
    public byte Seen => (byte)(Ready.Empty ? In.Count : 100 + Math.Min((int)Ready.Count, 100));

    public static void Write(Net.PacketWriter w, PotView? pot)
    {
        w.VarUInt(pot == null ? 0u : pot.Vessel + 1u);
        if (pot == null)
            return;
        w.Byte((byte)pot.Sips);
        w.Byte((byte)pot.Smell);
        pot.Ready.Write(w);
        w.Byte((byte)pot.In.Count);
        foreach (var (item, stage) in pot.In)
            w.VarUInt(item * 8u + (uint)stage);
    }

    /// <summary>Returns null as well if there is no pot. Whether anything was wrong is up to the reader.</summary>
    public static PotView? Read(ref Net.PacketReader r, int items)
    {
        if (r.VarUInt() is not (> 0 and var vessel) || r.Failed)
            return null;
        int sips = r.Byte();
        var smell = (Smell)r.Byte();
        var ready = ItemStack.Read(ref r);
        int count = r.Byte();
        if (r.Failed || vessel > items || count > Limit || !ready.Empty && ready.Item >= items)
            return null;
        var all = new (ushort, Stage)[count];
        for (int i = 0; i < count; i++)
        {
            uint code = r.VarUInt();
            if (r.Failed || code / 8 >= items)
                return null;
            all[i] = ((ushort)(code / 8), (Stage)(code % 8));
        }
        return new PotView((ushort)(vessel - 1), sips, smell, all, ready);
    }
}
