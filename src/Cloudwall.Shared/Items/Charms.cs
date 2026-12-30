using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>What wakes a charm. Saved as a number, so only ever add to the end, here and below.</summary>
public enum Moment : byte
{
    None,
    /// <summary>They stop a blow in the very last moment.</summary>
    Parry,
    /// <summary>They stop a blow in any other way.</summary>
    Block,
    /// <summary>They roll out of the way of one.</summary>
    Dodge,
    /// <summary>Their overhead strike lands.</summary>
    Heavy,
    /// <summary>They strike three times in a row without a long pause.</summary>
    Third,
    /// <summary>Their arrow or ball hits someone.</summary>
    Shot,
    /// <summary>They kill something.</summary>
    Kill,
    /// <summary>They have less than a quarter of their health left.</summary>
    Low,
    /// <summary>They land so hard that it hurts.</summary>
    Fall,
}

/// <summary>What a charm does then.</summary>
public enum CharmDeed : byte
{
    None,
    /// <summary>Throws everyone around back.</summary>
    Push,
    /// <summary>Drags everyone around closer.</summary>
    Drag,
    /// <summary>Sets the grass on fire.</summary>
    Flame,
    /// <summary>Raises a small dome.</summary>
    Ward,
    /// <summary>Gives back health.</summary>
    Heal,
    /// <summary>Gives back breath.</summary>
    Breath,
    /// <summary>They run faster for a while.</summary>
    Haste,
    /// <summary>The other stumbles.</summary>
    Daze,
    /// <summary>The other is poisoned.</summary>
    Venom,
    /// <summary>The other is hurt as well.</summary>
    Bite,
}

/// <summary>A small thing on the belt with one rule: when something happens, it does something, and that takes something.</summary>
/// <param name="Might">How strong it is, about 1 to 1.6.</param>
public sealed record CharmKind(Moment When, CharmDeed Does, Price Price, float Might)
{
    /// <summary>How long someone runs faster, and how many percent.</summary>
    public const float HasteSeconds = 6f;
    public int HastePercent => (int)MathF.Round(18f * Might);
    public float DazeSeconds => 0.6f * Might;
    /// <summary>How much health it gives, or takes from the other.</summary>
    public float Health => MathF.Round((Does == CharmDeed.Heal ? 12f : Does == CharmDeed.Venom ? 14f : 9f) * Might);
    /// <summary>In percent of all breath.</summary>
    public int Breath => (int)MathF.Round(30f * Might);
    /// <summary>What it does to everyone around.</summary>
    public SpellKind? Spell => Does switch
    {
        CharmDeed.Push => new SpellKind(Sim.Spell.Quake, 0, 0f, 8f * MathF.Sqrt(Might), 4f), CharmDeed.Drag => new SpellKind(Sim.Spell.Pull, 0, 0f, 11f, 7f * MathF.Sqrt(Might)),
        CharmDeed.Ward => new SpellKind(Sim.Spell.Ward, 0, 0f, 35f * Might, 2.5f, Seconds: 5f), _ => null,
    };

    /// <summary>What it takes each time: percent of breath, or points of the rest.</summary>
    public int Cost => Price switch { Price.Breath => 15, Price.Health => 6, _ => 4 };
    /// <summary>For how many seconds nothing wakes it again. What happens all the time wakes it less often.</summary>
    public float Rest => (Does switch { CharmDeed.Ward or CharmDeed.Heal => 22f, CharmDeed.Push or CharmDeed.Drag or CharmDeed.Haste => 12f, CharmDeed.Daze => 14f, _ => 8f }) * (When switch { Moment.Parry or Moment.Low => 0.8f, Moment.Block or Moment.Third => 1.25f, _ => 1f });

    /// <summary>Whether someone else is always part of it.</summary>
    private static bool Meets(Moment when) => when is Moment.Parry or Moment.Block or Moment.Dodge or Moment.Heavy or Moment.Third or Moment.Shot;

    public static bool Suits(Moment when, CharmDeed does, Price price) => when is > Moment.None and <= Moment.Fall && does is > CharmDeed.None and <= CharmDeed.Bite && price is > Price.None and <= Price.Health
        && (does is not (CharmDeed.Daze or CharmDeed.Venom or CharmDeed.Bite) || Meets(when))
        // Nobody should be able to trade something for itself, or die of being nearly dead.
        && !(does == CharmDeed.Heal && price == Price.Health) && !(does == CharmDeed.Breath && price == Price.Breath) && !(when is Moment.Low or Moment.Fall && price == Price.Health)
        // Those who shoot are far away.
        && !(when == Moment.Shot && does is CharmDeed.Push or CharmDeed.Drag);

    public static IReadOnlyList<(Moment When, CharmDeed Does, Price Price)> All { get; } =
        [.. from when in Enum.GetValues<Moment>() from does in Enum.GetValues<CharmDeed>() from price in Enum.GetValues<Price>() where Suits(when, does, price) select (when, does, price)];

    /// <summary>What happens, in words.</summary>
    public string Gives => Does switch
    {
        CharmDeed.Push => $"everyone within {Spell!.Reach:0.#} meters is thrown back", CharmDeed.Drag => $"everyone within {Spell!.Reach:0.#} meters is dragged closer",
        CharmDeed.Flame => When is Moment.Low or Moment.Fall ? "the grass around you catches fire" : "the grass there catches fire", CharmDeed.Ward => $"a dome takes the next {Spell!.Strength:0} damage for you",
        CharmDeed.Heal => $"you get {Health:0} health back", CharmDeed.Breath => $"you get {Breath}% of your breath back", CharmDeed.Haste => $"you run {HastePercent}% faster for {HasteSeconds:0} seconds",
        CharmDeed.Daze => "the other stumbles", CharmDeed.Venom => $"the other is poisoned for {Health:0}", _ => $"the other loses {Health:0} more health",
    };

    /// <summary>The whole rule in words.</summary>
    public string Tells
    {
        get
        {
            string when = When switch
            {
                Moment.Parry => "you stop a blow in the last moment", Moment.Block => "you block a blow", Moment.Dodge => "you roll out of the way of a blow", Moment.Heavy => "your heavy strike lands",
                Moment.Third => "you land three strikes in a row", Moment.Shot => "your shot hits", Moment.Kill => "you kill something", Moment.Low => "you fall below a quarter of your health", _ => "you land hard",
            };
            return $"When {when}, {Gives}. Takes {(Price == Price.Breath ? $"{Cost}% of your breath" : $"{Cost} {Price.ToString().ToLowerInvariant()}")}, then rests for {Rest:0} seconds";
        }
    }
}
