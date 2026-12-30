using System.Globalization;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>How rare a find is. Saved as a number, so only ever add to the end. The same goes for everything else that finds are made of.</summary>
public enum FindGrade : byte { None, Odd, Relic, Wonder,
    /// <summary>What people wear and carry every day. It looks like what is found, but is no better than what can be made, and wears out.</summary>
    Used }

public enum BladeForm : byte { None, Straight, Leaf, Broad, Curved, Cleaver, Flame, Hook, Split, Tooth,
    /// <summary>No blade at all, but something to eat. See <see cref="Find.RollFruit"/>.</summary>
    Fruit,
    // Spears
    Pike, Trident, Glaive, Barbed,
    // What hits rather than cuts
    Mace, Maul, Axe, TwinAxe, Spiked,
    // Bows
    Longbow, Recurve, Hornbow, Winged,
    // Shields
    Round, Kite, Tower, Moon,
    // Staffs
    Crook, Fork, Ringed, Caged,
    // Charms
    Fang, Coin, Bottle, Gear, Knot,
    // Metal to forge
    Ingot, Geode,
    // What pushes whoever holds it
    Jet, Kicker, Lifter,
    // Things to throw
    Smooth, Studded, Hollow, Faceted,
    // For the head: soft ones, and then those of metal
    SoftCap, WideHat, PointedHat, TallHat, HeadWrap, Hood, PetalHat, OpenHelm, ClosedHelm, KettleHelm, HornedHelm, ShellHelm, Crown,
    // For the upper body, again first what is sewn
    Shirt, Tunic, Vest, WrapCoat, Doublet, PetalTunic, Breastplate, MailShirt, RibPlate, ShellPlate,
    // For the legs
    Trousers, Breeches, Baggy, LegWraps, Flared, PlateLegs, MailLegs,
    // For the feet
    Shoes, AnkleBoots, TallBoots, FootWraps, CurledShoes, PlateBoots, ClawBoots,
    // For the hands
    ShortGloves, LongGloves, Fingerless, ArmWraps, Gauntlets, Bracers, ShellGauntlets,
    // More for the upper body, and for the legs
    LongCoat, Robe, Skirt, Kilt, Layered,
    // What hangs down the back
    Cape, ShortCape, HalfCape, Mantle, WingCape, LeafCape,
    // What decides by luck
    Dice, TwoFates, Deck, MusicBox, Jar,
    // Figureheads
    Serpent, Stag, Raptor, Ram, Shark, Kraken,
    // Engines of ships
    Drum, Bellows, Heart,
    // Their cannons
    LongGun, Stout, Dragon,
    // Their wheels
    Spoked, Horned, SunWheel,
    // Their sails
    Square, Swallowtail, WingSail,
    // More to wear. For the upper body: what is forged, what is sewn, and what is only found far out
    FullPlate, Lamellar, Brigandine, HalfArmor, Gambeson, StuddedCoat, HunterJacket, ApronDress, Sweater, HoodedJacket, Regalia,
    // For the legs, the feet and the hands
    Overalls, Tassets, Chaps, TrainSkirt, Sabatons, FurBoots, Sandals, PlateArms, Mittens,
    // For the back, and for the head
    Poncho, Scarf, Train, GreatHelm, Sallet, Coif, FurHat, ConeHat, Mask, Plumed }

/// <summary>What a find is good for. Which one it is follows from its form.</summary>
public enum FindSort : byte { Blade, Fruit, Spear, Club, Bow, Shield, Staff, Charm, Metal, Engine, Orb, Hat, Top, Bottom, Boots, Gloves, Back, Luck,
    // Parts of ships, from here to the last of them
    Figurehead, ShipEngine, ShipCannon, Helm, Sail }

public enum Stuff : byte { None, Iron, Bronze, BlackIron, PaleSteel, Bone, SkyIron, StarGlass, Ember, Moonstone, StormCopper,
    // Only as metal to forge. Nothing that lies around is made of these.
    SunGold, HeartIron, VoidSteel, KingGlass, DeepAmber,
    // Only for soft things to wear, and from cloud silk on only far out
    Straw, Linen, Felt, Leather, Fur, CloudSilk, MoonWool, StormHide, StarVelvet }

/// <param name="Reach">How many meters further it reaches than others of that length.</param>
/// <param name="Heft">How heavy it is, compared with a plain one. What is heavy is slow and hits hard.</param>
/// <param name="Crush">How much more stamina it costs to stop its blows.</param>
/// <param name="Strange">Only found far out.</param>
/// <param name="Both">Always takes both hands.</param>
public sealed record FormKind(string Name, float Reach, float Heft, float Crush, bool Strange = false, FindSort Family = FindSort.Blade, bool Both = false);

/// <param name="Damage">How much more or less its blows do.</param>
/// <param name="Metal">Whether it draws lightning.</param>
/// <param name="Glow">How strongly it shines, from 0 to 1.</param>
/// <param name="Says">What players are told about it.</param>
/// <param name="Rare">Only as metal to forge, and better than anything else.</param>
public sealed record StuffKind(string Name, uint Color, float Heft, float Damage, float Crush, bool Metal, float Glow, string Says, bool Strange = false, bool Rare = false);

/// <summary>How strong finds are, in damage a second, and what traders ask for them. From rules.json, under "finds".</summary>
/// <param name="Spread">How much better or worse than that one can be, as a part of it.</param>
/// <param name="MostDamage">What no blow of them goes beyond. An overhead strike does twice as much.</param>
/// <param name="Staffs">What found staffs start from.</param>
public sealed record FindRules(float Odd, float Relic, float Wonder, float Spread, int MostDamage, float OddValue, float RelicValue, float WonderValue, Sim.SpellKind[]? Staffs = null, float Used = 36f, float UsedValue = 6f)
{
    public string? Problem => !(Used > 0f && Used <= Odd) || !(UsedValue >= 0f && UsedValue <= OddValue) ? "used and usedValue must be above 0 and at most as much as with odd" : !(Odd > 0f && Odd <= Relic && Relic <= Wonder && Wonder <= 200f) ? "odd, relic and wonder must be above 0, at most 200, and each at least as much as the one before"
        : Spread is not (>= 0f and <= 0.5f) ? "spread must be 0 to 0.5" : MostDamage is not (>= 10 and <= 100) ? "mostDamage must be 10 to 100"
        : OddValue is not (>= 0f and <= 10_000f) || RelicValue is not (>= 0f and <= 10_000f) || WonderValue is not (>= 0f and <= 10_000f) ? "the values must be 0 to 10000" : Staffs == null ? null : Staffs.Select(s => s.Does).Distinct().Count() < Staffs.Length ? "staffs must not name anything twice"
        : Array.Find(Staffs, s => !(s.Cost is >= 5 and <= 100 && s.Rest is >= 0.5f and <= 8f && s.Strength is >= 0f and <= 1000f && s.Reach is >= 0f and <= 16f && s.Speed is >= 0f and <= 200f && s.Seconds is >= 0f and <= 60f && s.Burns is >= 0f and <= 1000f
            && Find.StaffDeeds.Contains(s.Does))) is { } odd ? $"the numbers of the staff of {odd.Does.ToString().ToLowerInvariant()} make no sense" : null;

    public float RateOf(FindGrade grade) => grade switch { FindGrade.Wonder => Wonder, FindGrade.Relic => Relic, FindGrade.Used => Used, _ => Odd };
    public float ValueOf(FindGrade grade) => grade switch { FindGrade.Wonder => WonderValue, FindGrade.Relic => RelicValue, FindGrade.Used => UsedValue, _ => OddValue };
}

/// <summary>
/// What makes one find different from all others: which parts it is made of and their measurements. The parts are saved rather than a single
/// number they could be worked out from, so that old finds stay the same when new ways to make them are added.
/// </summary>
/// <param name="Trim">Which color its guard and ornament have, and <paramref name="Wrap"/> that of its grip.</param>
/// <param name="Length">From 0 to 255, like the other measurements.</param>
/// <param name="Bend">How far it bends back.</param>
/// <param name="Might">How strong it is among those of its grade.</param>
/// <param name="Deed">What a staff or a figurehead does, what wakes a charm, or what a thing to throw does where it lands. 0 for all else.</param>
/// <param name="Twist">How a staff does it, or what a charm does.</param>
/// <param name="Cost">What that takes, for charms.</param>
/// <param name="First">The beginning of its name, and <paramref name="Second"/> the end.</param>
public readonly partial record struct Find(FindGrade Grade, BladeForm Form, Stuff Stuff, byte Guard, byte Grip, byte Pommel, byte Ornament, byte Trim, byte Wrap,
    byte Length, byte Width, byte Bend, byte Might, byte First, byte Second, byte Deed = 0, byte Twist = 0, byte Cost = 0)
{
    public const int Bytes = 18;
    public const int Guards = 6, Grips = 4, Pommels = 5, Ornaments = 5, Colors = 12;
    /// <summary>How many kinds of body strange fruits have. Only ever add to them.</summary>
    public const int Bodies = 20;
    /// <summary>From here on a blade takes both hands.</summary>
    private const float Long = 2.85f;

    private static readonly FormKind[] FormKinds =
    [
        new("Plain", 0f, 1f, 1f), new("Straight", 0f, 1f, 1f), new("Leaf-shaped", -0.05f, 0.95f, 1f), new("Broad", -0.1f, 1.25f, 1.25f), new("Curved", 0f, 0.85f, 1f), new("Cleaving", -0.15f, 1.3f, 1.4f),
        new("Flame-shaped", 0.1f, 1.1f, 1.15f, true), new("Hooked", 0f, 1f, 1.35f, true), new("Split", 0.05f, 1.15f, 1.1f, true), new("Toothed", -0.1f, 0.9f, 1.2f, true), new("Strange", 0f, 1f, 1f, true, FindSort.Fruit),
        new("Pointed", 0f, 0.9f, 1f, Family: FindSort.Spear, Both: true), new("Three-pronged", -0.1f, 1.1f, 1.4f, Family: FindSort.Spear, Both: true), new("Sword-headed", -0.05f, 1.25f, 1.2f, Family: FindSort.Spear, Both: true), new("Barbed", 0.1f, 1f, 1.1f, true, FindSort.Spear, true),
        new("Round-headed", 0f, 1.1f, 1.8f, Family: FindSort.Club), new("Two-handed", 0.35f, 1.5f, 2.4f, Family: FindSort.Club, Both: true), new("Single-edged", 0.05f, 1.05f, 1.4f, Family: FindSort.Club), new("Double-edged", 0.1f, 1.3f, 1.6f, Family: FindSort.Club), new("Spiked", 0f, 1.2f, 2f, true, FindSort.Club),
        new("Long", 0f, 1.15f, 1f, Family: FindSort.Bow), new("Recurved", 0f, 0.85f, 1f, Family: FindSort.Bow), new("Horned", 0f, 1f, 1f, Family: FindSort.Bow), new("Winged", 0f, 1.3f, 1f, true, FindSort.Bow),
        new("Round", 0f, 0.85f, 1f, Family: FindSort.Shield), new("Pointed", 0f, 1f, 1f, Family: FindSort.Shield), new("Tall", 0f, 1.35f, 1f, Family: FindSort.Shield), new("Crescent", 0f, 0.95f, 1f, true, FindSort.Shield),
        new("Crooked", 0f, 1f, 1f, Family: FindSort.Staff), new("Forked", 0f, 1f, 1f, Family: FindSort.Staff), new("Ringed", 0f, 1f, 1f, Family: FindSort.Staff), new("Caged", 0f, 1f, 1f, true, FindSort.Staff),
        new("Fang", 0f, 1f, 1f, Family: FindSort.Charm), new("Coin", 0f, 1f, 1f, Family: FindSort.Charm), new("Bottle", 0f, 1f, 1f, Family: FindSort.Charm), new("Gear", 0f, 1f, 1f, Family: FindSort.Charm), new("Knot", 0f, 1f, 1f, Family: FindSort.Charm),
        new("Bar", 0f, 1f, 1f, Family: FindSort.Metal), new("Raw lump", 0f, 1f, 1f, Family: FindSort.Metal),
        new("Jet", 0f, 1f, 1f, Family: FindSort.Engine), new("Kicker", 0f, 1f, 1f, Family: FindSort.Engine), new("Lifter", 0f, 1f, 1f, Family: FindSort.Engine),
        new("Bouncing", 0f, 0.8f, 1f, Family: FindSort.Orb), new("Sticking", 0f, 1.1f, 1f, Family: FindSort.Orb), new("Floating", 0f, 0.4f, 1f, Family: FindSort.Orb), new("Heavy", 0f, 1.8f, 1f, Family: FindSort.Orb),
        new("Cap", 0f, 0.8f, 1f, Family: FindSort.Hat), new("Wide hat", 0f, 1.2f, 1f, Family: FindSort.Hat), new("Pointed hat", 0f, 1.1f, 1f, Family: FindSort.Hat), new("Tall hat", 0f, 1.2f, 1f, Family: FindSort.Hat), new("Head wrap", 0f, 1.1f, 1f, Family: FindSort.Hat), new("Hood", 0f, 1.6f, 1f, Family: FindSort.Hat), new("Petal hat", 0f, 1f, 1f, true, FindSort.Hat),
        new("Open helmet", 0f, 1f, 1f, Family: FindSort.Hat), new("Closed helmet", 0f, 1.5f, 1f, Family: FindSort.Hat), new("Kettle hat", 0f, 1.15f, 1f, Family: FindSort.Hat), new("Horned helmet", 0f, 1.25f, 1f, true, FindSort.Hat), new("Shell helmet", 0f, 1.3f, 1f, true, FindSort.Hat), new("Crown", 0f, 0.5f, 1f, true, FindSort.Hat),
        new("Shirt", 0f, 0.8f, 1f, Family: FindSort.Top), new("Tunic", 0f, 1.1f, 1f, Family: FindSort.Top), new("Vest", 0f, 0.7f, 1f, Family: FindSort.Top), new("Wrapped jacket", 0f, 1.2f, 1f, Family: FindSort.Top), new("Doublet", 0f, 1.2f, 1f, Family: FindSort.Top), new("Petal tunic", 0f, 1f, 1f, true, FindSort.Top),
        new("Breastplate", 0f, 1.1f, 1f, Family: FindSort.Top), new("Mail shirt", 0f, 0.85f, 1f, Family: FindSort.Top), new("Ribbed armor", 0f, 0.9f, 1f, true, FindSort.Top), new("Shell armor", 0f, 1.2f, 1f, true, FindSort.Top),
        new("Trousers", 0f, 1f, 1f, Family: FindSort.Bottom), new("Breeches", 0f, 0.7f, 1f, Family: FindSort.Bottom), new("Baggy trousers", 0f, 1.2f, 1f, Family: FindSort.Bottom), new("Wrapped trousers", 0f, 1.1f, 1f, Family: FindSort.Bottom), new("Flared trousers", 0f, 1.1f, 1f, true, FindSort.Bottom),
        new("Leg plates", 0f, 1.1f, 1f, Family: FindSort.Bottom), new("Mail trousers", 0f, 0.9f, 1f, Family: FindSort.Bottom),
        new("Shoes", 0f, 0.7f, 1f, Family: FindSort.Boots), new("Ankle boots", 0f, 1f, 1f, Family: FindSort.Boots), new("Tall boots", 0f, 1.4f, 1f, Family: FindSort.Boots), new("Foot wraps", 0f, 0.6f, 1f, Family: FindSort.Boots), new("Curled shoes", 0f, 0.8f, 1f, true, FindSort.Boots),
        new("Plated boots", 0f, 1.1f, 1f, Family: FindSort.Boots), new("Clawed boots", 0f, 1f, 1f, true, FindSort.Boots),
        new("Gloves", 0f, 0.8f, 1f, Family: FindSort.Gloves), new("Long gloves", 0f, 1.2f, 1f, Family: FindSort.Gloves), new("Fingerless gloves", 0f, 0.7f, 1f, Family: FindSort.Gloves), new("Arm wraps", 0f, 0.8f, 1f, Family: FindSort.Gloves),
        new("Gauntlets", 0f, 1.1f, 1f, Family: FindSort.Gloves), new("Bracers", 0f, 0.8f, 1f, Family: FindSort.Gloves), new("Shell gauntlets", 0f, 1f, 1f, true, FindSort.Gloves),
        new("Long coat", 0f, 1.6f, 1f, Family: FindSort.Top), new("Robe", 0f, 1.5f, 1f, Family: FindSort.Top), new("Skirt", 0f, 0.9f, 1f, Family: FindSort.Bottom), new("Kilt", 0f, 0.8f, 1f, Family: FindSort.Bottom), new("Layered skirt", 0f, 1.2f, 1f, true, FindSort.Bottom),
        new("Cape", 0f, 1f, 1f, Family: FindSort.Back), new("Short cape", 0f, 0.6f, 1f, Family: FindSort.Back), new("Half cape", 0f, 0.7f, 1f, Family: FindSort.Back), new("Mantle", 0f, 1.6f, 1f, Family: FindSort.Back), new("Winged cape", 0f, 1f, 1f, true, FindSort.Back), new("Feathered cape", 0f, 1.3f, 1f, true, FindSort.Back),
        new("dice", 0f, 1f, 1f, Family: FindSort.Luck), new("coin of two fates", 0f, 1f, 1f, Family: FindSort.Luck), new("Deck of cards", 0f, 1f, 1f, Family: FindSort.Luck), new("music box", 0f, 1f, 1f, Family: FindSort.Luck), new("jar", 0f, 1f, 1f, Family: FindSort.Luck),
        new("serpent", 0f, 1f, 1f, Family: FindSort.Figurehead), new("stag", 0f, 1f, 1f, Family: FindSort.Figurehead), new("bird of prey", 0f, 0.8f, 1f, Family: FindSort.Figurehead), new("ram", 0f, 1.2f, 1f, Family: FindSort.Figurehead), new("shark", 0f, 1.1f, 1f, Family: FindSort.Figurehead), new("kraken", 0f, 1f, 1f, true, FindSort.Figurehead),
        new("Drum", 0f, 1f, 1f, Family: FindSort.ShipEngine), new("Bellows", 0f, 0.85f, 1f, Family: FindSort.ShipEngine), new("Beating heart", 0f, 1f, 1f, true, FindSort.ShipEngine),
        new("Long", 0f, 1f, 1f, Family: FindSort.ShipCannon), new("Stout", 0f, 1.25f, 1f, Family: FindSort.ShipCannon), new("Dragon-mouthed", 0f, 1.1f, 1f, true, FindSort.ShipCannon),
        new("Spoked", 0f, 1f, 1f, Family: FindSort.Helm), new("Horned", 0f, 1f, 1f, Family: FindSort.Helm), new("Sun-shaped", 0f, 1f, 1f, true, FindSort.Helm),
        new("Square", 0f, 1f, 1f, Family: FindSort.Sail), new("Swallow-tailed", 0f, 1f, 1f, Family: FindSort.Sail), new("Wing-shaped", 0f, 0.9f, 1f, true, FindSort.Sail),
        new("Full plate", 0f, 1.35f, 1f, Family: FindSort.Top), new("Lamellar armor", 0f, 1.15f, 1f, Family: FindSort.Top), new("Brigandine", 0f, 1f, 1f, Family: FindSort.Top), new("Half armor", 0f, 0.75f, 1f, Family: FindSort.Top),
        new("Padded jacket", 0f, 1.4f, 1f, Family: FindSort.Top), new("Studded coat", 0f, 1.3f, 1f, Family: FindSort.Top), new("Hunter's jacket", 0f, 1.35f, 1f, Family: FindSort.Top), new("Apron and shirt", 0f, 1f, 1f, Family: FindSort.Top), new("Sweater", 0f, 1f, 1f, Family: FindSort.Top), new("Hooded jacket", 0f, 1.1f, 1f, Family: FindSort.Top), new("Regalia", 0f, 1.7f, 1f, true, FindSort.Top),
        new("Overalls", 0f, 1.2f, 1f, Family: FindSort.Bottom), new("Tassets", 0f, 1.1f, 1f, Family: FindSort.Bottom), new("Chaps", 0f, 1.15f, 1f, Family: FindSort.Bottom), new("Trailing skirt", 0f, 1.3f, 1f, true, FindSort.Bottom),
        new("Sabatons", 0f, 1.15f, 1f, Family: FindSort.Boots), new("Fur boots", 0f, 1.2f, 1f, Family: FindSort.Boots), new("Sandals", 0f, 0.5f, 1f, Family: FindSort.Boots), new("Arm plates", 0f, 1.2f, 1f, Family: FindSort.Gloves), new("Mittens", 0f, 0.9f, 1f, Family: FindSort.Gloves),
        new("Poncho", 0f, 1.1f, 1f, Family: FindSort.Back), new("Scarf", 0f, 0.4f, 1f, Family: FindSort.Back), new("Train", 0f, 1.5f, 1f, true, FindSort.Back),
        new("Great helm", 0f, 1.6f, 1f, Family: FindSort.Hat), new("Sallet", 0f, 1.2f, 1f, Family: FindSort.Hat), new("Mail coif", 0f, 0.9f, 1f, Family: FindSort.Hat), new("Fur hat", 0f, 1.1f, 1f, Family: FindSort.Hat), new("Cone hat", 0f, 1f, 1f, Family: FindSort.Hat), new("Mask", 0f, 0.7f, 1f, true, FindSort.Hat), new("Plumed helmet", 0f, 1.2f, 1f, true, FindSort.Hat),
    ];

    private static readonly StuffKind[] StuffKinds =
    [
        new("plain", 0xB0B4BC, 1f, 1f, 1f, false, 0f, ""),
        new("iron", 0x8C98AC, 1f, 1.04f, 1f, true, 0f, "Iron bites a little deeper, but draws lightning"),
        new("bronze", 0xE8A848, 1.05f, 1f, 1.35f, true, 0f, "Bronze is hard to block, but draws lightning"),
        new("black iron", 0x474C63, 1.35f, 1.02f, 1.6f, true, 0f, "Black iron is heavy and breaks guards, but draws lightning"),
        new("pale steel", 0xDCEBFF, 0.85f, 1f, 1f, true, 0f, "Pale steel is light and quick, but draws lightning"),
        new("bone", 0xF4E6C0, 0.8f, 0.98f, 1f, false, 0f, "Bone is light and draws no lightning"),
        new("sky iron", 0x86CCF4, 0.72f, 1f, 1f, false, 0.25f, "Sky iron weighs next to nothing and draws no lightning", true),
        new("star glass", 0xC49CFF, 0.95f, 1.08f, 0.75f, false, 0.55f, "Star glass cuts deepest of all, but is easy to block", true),
        new("ember stone", 0xFF7A3C, 1.15f, 1.02f, 1.2f, false, 0.9f, "Ember stone never stops glowing and lights the way", true),
        new("moonstone", 0xB4FFE4, 0.9f, 1.03f, 1f, false, 0.7f, "Moonstone shines softly in the dark", true),
        new("storm copper", 0x4CE0B0, 1.1f, 1.06f, 1.5f, true, 0.35f, "Storm copper hits like thunder, and draws lightning", true),
        new("sun gold", 0xFFD23C, 1.2f, 1.2f, 1.3f, true, 0.6f, "Sun gold cuts deeper than anything you could dig up, but draws lightning", true, true),
        new("heart iron", 0xE8446A, 1f, 1.18f, 1.8f, true, 0.3f, "Heart iron breaks guards like nothing else, but draws lightning", true, true),
        new("void steel", 0x5A3CB8, 0.62f, 1.16f, 1f, false, 0.35f, "Void steel is the lightest metal there is, and draws no lightning", true, true),
        new("king's glass", 0x66F0FF, 0.9f, 1.26f, 0.8f, false, 0.7f, "King's glass has the keenest edge of all, but is easy to block", true, true),
        new("deep amber", 0xFF9A1E, 0.85f, 1.18f, 1.2f, false, 1f, "Deep amber glows like a fire and draws no lightning", true, true),
        new("straw", 0xEBCB74, 0.35f, 1f, 1f, false, 0f, "Straw keeps the sun off and hardly weighs anything"),
        new("linen", 0xF3EAD8, 0.4f, 1f, 1f, false, 0f, "Linen stays cool in the heat"),
        new("felt", 0xC9A77C, 0.6f, 1f, 1f, false, 0f, "Felt is good against cold and heat alike"),
        new("leather", 0xB87844, 1f, 1f, 1f, false, 0f, "Leather stops a little of every blow"),
        new("fur", 0xD9B48A, 1f, 1f, 1f, false, 0f, "Fur is the warmest thing on land"),
        new("cloud silk", 0xE6F4FF, 0.2f, 1f, 1f, false, 0.08f, "Cloud silk weighs nothing and stays cooler than linen", true),
        new("moon wool", 0xCFFFEA, 0.5f, 1f, 1f, false, 0.2f, "Moon wool is warmer than any fur, and shines softly", true),
        new("storm hide", 0x5E7FA6, 0.9f, 1f, 1f, false, 0f, "Storm hide is as tough as thin metal, and draws no lightning", true),
        new("star velvet", 0x9A6CE0, 0.6f, 1f, 1f, false, 0.15f, "Star velvet swallows every sound", true),
    ];

    /// <summary>What guards, ornaments and grips are painted in.</summary>
    private static readonly uint[] Paints = [0xE8C04A, 0xD8DDE6, 0xD9713C, 0xC93A3A, 0x2F9E7A, 0x3A7BD5, 0x8A4FD0, 0xE86AA6, 0x3B3F4C, 0xF2EAD6, 0x64C8E8, 0x8FBF3F];

    /// <summary>One of them by its number. Whoever belongs together wears two or three of these.</summary>
    public static uint PaintOf(int number) => Paints[(uint)number % (uint)Paints.Length];

    /// <summary>What those colors are called, for what dyes in items.json.</summary>
    public static readonly System.Collections.Immutable.ImmutableArray<string> PaintNames = ["gold", "silver", "orange", "red", "green", "blue", "purple", "pink", "black", "cream", "sky", "lime"];

    // Only ever add to the end of these, or old finds change their names.
    private static readonly string[] Firsts = ["Ash", "Brim", "Cinder", "Dusk", "Elder", "Frost", "Gale", "Hollow", "Iron", "Jade", "Kestrel", "Lantern", "Mourn", "Night", "Oath", "Pale", "Quiet", "Raven", "Storm", "Thorn", "Umber", "Vesper", "Widow", "Yearn",
        "Cloud", "Ember", "Grave", "Hush", "Moon", "Rift", "Salt", "Sun"];
    private static readonly string[] Seconds = ["bite", "song", "fall", "tongue", "mark", "wake", "call", "reach", "tooth", "vow", "light", "end", "whisper", "splitter", "spite", "mercy", "dance", "hand", "feather", "sorrow", "gleam", "keeper", "thirst", "wing"];

    public bool Made => Grade != FindGrade.None;
    /// <summary>Whether it is something special, and not only the best that people could make.</summary>
    public bool Rare => Grade is FindGrade.Relic or FindGrade.Wonder;
    /// <summary>How often it can be used before it breaks. Only what was in use before does.</summary>
    public int Uses => Grade == FindGrade.Used ? Hard || Family == FindSort.Shield ? 180 : 120 : 0;
    /// <summary>Whether it leaves no hand for a shield.</summary>
    public bool TwoHanded => Shape.Both || Family is FindSort.Blade or FindSort.Club && Reach >= Long;
    /// <summary>The id of the item that stands for all of its sort in items.json.</summary>
    public string ItemId => Family switch
    {
        FindSort.Fruit => "strange_fruit", FindSort.Bottom => "found_legs", FindSort.Orb => "found_ball", FindSort.ShipEngine => "found_ship_engine", FindSort.ShipCannon => "found_ship_cannon",
        var other => "found_" + other.ToString().ToLowerInvariant(),
    };
    public FormKind Shape => FormKinds[(int)Form < FormKinds.Length ? (int)Form : 0];
    public StuffKind Of => StuffKinds[(int)Stuff < StuffKinds.Length ? (int)Stuff : 0];
    public uint TrimColor => Paints[Trim % Paints.Length];
    public uint WrapColor => Paints[Wrap % Paints.Length];

    /// <summary>Whether it is made only of what there is.</summary>
    public bool Fine => Grade is > FindGrade.None and <= FindGrade.Used && Form > BladeForm.None && (int)Form < FormKinds.Length && Stuff > Stuff.None && (int)Stuff < StuffKinds.Length
        && Guard < Guards && Grip < Grips && Pommel < Pommels && Ornament < Ornaments && Trim < Colors && Wrap < Colors && First < Firsts.Length && Second < Seconds.Length
        && (Form != BladeForm.Fruit || Might < Bodies) && (!Of.Rare || Family is FindSort.Metal or FindSort.Spear or FindSort.Club or FindSort.Bow or FindSort.Shield or FindSort.Blade) && IsCloth(Stuff) == (Clothes && !Hard) && SuitsDeeds;

    /// <summary>What it is, such as "Curved bronze blade".</summary>
    public string Sort => Family switch
    {
        FindSort.Fruit => "Strange fruit",
        FindSort.Blade => $"{Shape.Name} {Of.Name} blade",
        FindSort.Club => $"{Shape.Name} {Of.Name} {(Form is BladeForm.Axe or BladeForm.TwinAxe ? "axe" : "club")}",
        FindSort.Charm => $"{Shape.Name} charm of {Of.Name}",
        FindSort.Metal => $"{Shape.Name} of {Of.Name}",
        FindSort.Engine => $"{Shape.Name} of {Of.Name}",
        FindSort.Hat or FindSort.Top or FindSort.Bottom or FindSort.Boots or FindSort.Gloves or FindSort.Back => $"{Shape.Name} of {Of.Name}",
        FindSort.Orb => $"{Shape.Name} ball of {Of.Name}",
        FindSort.Luck => Form == BladeForm.Deck ? Shape.Name : Form == BladeForm.Jar ? $"Sealed {Of.Name} jar" : $"{char.ToUpperInvariant(Of.Name[0])}{Of.Name[1..]} {Shape.Name}",
        FindSort.Figurehead => $"{char.ToUpperInvariant(Of.Name[0])}{Of.Name[1..]} {Shape.Name}",
        FindSort.ShipEngine => $"{Shape.Name} engine of {Of.Name}",
        FindSort.ShipCannon => $"{Shape.Name} ship cannon of {Of.Name}",
        FindSort.Helm => $"{Shape.Name} wheel of {Of.Name}",
        FindSort.Sail => $"{Shape.Name} sail with rings of {Of.Name}",
        var other => $"{Shape.Name} {Of.Name} {other.ToString().ToLowerInvariant()}",
    };
    /// <summary>Only what is rare has a name of its own.</summary>
    public string Name => Grade == FindGrade.Used ? $"Used {char.ToLowerInvariant(Sort[0])}{Sort[1..]}" : !Rare || Family is FindSort.Fruit or FindSort.Metal ? Sort : Firsts[First % Firsts.Length] + Seconds[Second % Seconds.Length];

    /// <summary>How far it strikes, in meters. The longer it is, the further.</summary>
    public float Reach => Family switch
    {
        FindSort.Spear => Math.Clamp(2.95f + 0.55f * Length / 255f + Shape.Reach, 2.9f, 3.6f),
        FindSort.Club => Math.Clamp(1.95f + 0.5f * Length / 255f + Shape.Reach, 1.95f, 2.8f),
        _ => Math.Clamp(2.05f + 0.9f * Length / 255f + Shape.Reach, 1.95f, 3.05f),
    };
    private float Heft => Shape.Heft * Of.Heft * (0.75f + 0.5f * Width / 255f) * (0.8f + 0.5f * Length / 255f);

    /// <summary>What such a thing is like. All of a grade are about as strong: what reaches far or breaks guards hits less hard for it.</summary>
    public ItemKind Improve(ItemKind kind, FindRules rules)
    {
        if (Form == BladeForm.Fruit)
            return kind with { Find = this, Color = WrapColor, Value = rules.ValueOf(Grade) };
        if (!Made)
            return kind;
        if (Family is not (FindSort.Blade or FindSort.Spear or FindSort.Club) || kind.Weapon is not { } weapon)
            return ImproveOther(kind, rules);
        float reach = Reach, crush = Shape.Crush * Of.Crush;
        bool both = Shape.Both || reach >= Long;
        float rate = rules.RateOf(Grade) * (1f + rules.Spread * (Might / 127.5f - 1f)) * Of.Damage * (Family == FindSort.Spear ? 0.86f - 0.15f * (reach - 2.9f) : 1.08f - 0.24f * (reach - 2.05f)) * (both ? 1.08f : 1f) / (1f + 0.15f * MathF.Max(0f, crush - 1f));
        // A heavy one that would hit too hard is quicker instead, or nobody would want it.
        float seconds = Math.Clamp(0.36f + 0.27f * Heft, 0.45f, 0.8f);
        seconds = MathF.Max(0.3f, MathF.Min(seconds, rules.MostDamage / rate));
        // The game goes by whole ticks, so damage has to go by them too.
        seconds = MathF.Round(seconds * SimConfig.TickRate) / SimConfig.TickRate;
        return kind with
        {
            Name = Name, Find = this, Uses = Uses, Color = Of.Color, Metal = Of.Metal, Grams = (int)MathF.Round(1800f * Heft), Value = rules.ValueOf(Grade),
            Weapon = weapon with { Damage = Math.Min(rules.MostDamage, (int)MathF.Round(rate * seconds)), Reach = reach, Seconds = seconds, Crush = crush, TwoHanded = both, Best = Family switch { FindSort.Spear => Sim.Strike.Thrust, FindSort.Club => Sim.Strike.Overhead, _ => Sim.Strike.Slash } },
        };
    }

    /// <summary>One that nobody has ever seen, in the style of where it is found.</summary>
    /// <param name="dice">Must come from something only the server knows.</param>
    public static Find Roll(FindGrade grade, Craftwork style, ref Dice dice)
    {
        // Near the land they look like something a smith could have made. Far out anything goes.
        byte Size(ref Dice d) => (byte)(style.Strange ? d.Next(256) : 60 + d.Next(136));
        var form = dice.Next(3) > 0 ? style.Form : Craftwork.AnyForm(style.Strange, ref dice);
        return new Find(grade, form, dice.Next(3) > 0 ? style.Main : style.Other, style.Guard, (byte)dice.Next(Grips), (byte)dice.Next(Pommels),
            // The plainest have none.
            grade == FindGrade.Odd ? (byte)0 : style.Ornament, style.Trim, dice.Next(2) == 0 ? style.Wrap : (byte)dice.Next(Colors),
            Size(ref dice), Size(ref dice), Size(ref dice), (byte)dice.Next(256), (byte)dice.Next(Firsts.Length), (byte)dice.Next(Seconds.Length));
    }

    /// <summary>A strange fruit. Its parts only make its looks: might is its body, guard what grows on that, first and second the details, and grip and pommel are its pattern and stem. They have nothing to do with what it teaches,
    /// which is decided when someone eats it, or people would soon know which to look for.</summary>
    public static Find RollFruit(ref Dice dice) => new(FindGrade.Wonder, BladeForm.Fruit, (Stuff)((int)Stuff.SkyIron + dice.Next(5)), (byte)dice.Next(Guards), (byte)dice.Next(Grips), (byte)dice.Next(Pommels), 0,
        (byte)dice.Next(Colors), (byte)dice.Next(Colors), (byte)dice.Next(256), (byte)dice.Next(256), (byte)dice.Next(256),
        (byte)dice.Next(Bodies), (byte)dice.Next(Firsts.Length), (byte)dice.Next(Seconds.Length));

    public void Write(PacketWriter w)
    {
        foreach (byte b in ToBytes())
            w.Byte(b);
    }

    public static Find Read(ref PacketReader r)
    {
        Span<byte> all = stackalloc byte[Bytes];
        for (int i = 0; i < Bytes; i++)
            all[i] = r.Byte();
        return From(all);
    }

    private byte[] ToBytes() => [(byte)Grade, (byte)Form, (byte)Stuff, Guard, Grip, Pommel, Ornament, Trim, Wrap, Length, Width, Bend, Might, First, Second, Deed, Twist, Cost];
    private static Find From(ReadOnlySpan<byte> b) => new((FindGrade)b[0], (BladeForm)b[1], (Stuff)b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17]);

    /// <summary>As saved.</summary>
    public string ToText() => Convert.ToHexString(ToBytes());

    public static Find Parse(string text)
    {
        // Once there is more to a find, older ones are shorter and have none of it.
        if (text.Length is 0 or > 2 * Bytes || text.Length % 2 != 0)
            throw new FormatException();
        Span<byte> all = stackalloc byte[Bytes];
        for (int i = 0; i < text.Length / 2; i++)
            all[i] = byte.Parse(text.AsSpan(2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return From(all) is { Fine: true } find ? find : throw new FormatException();
    }
}

/// <summary>
/// How things are made in one place. Everything found on an island has the same look, and once the island is gone nothing like it is ever
/// found again. It is no secret, unlike what lies in which chest.
/// </summary>
/// <param name="Strange">Whether it is far out, where things look like nothing on land.</param>
/// <param name="Hat">What people mostly wear on their heads there, and <paramref name="Cloth"/> what they sew. <paramref name="Top"/> and the rest are the same for elsewhere.</param>
public sealed record Craftwork(bool Strange, BladeForm Form, Stuff Main, Stuff Other, byte Guard, byte Ornament, byte Trim, byte Wrap, BladeForm Hat, Stuff Cloth, BladeForm Top, BladeForm Bottom, BladeForm Boots, BladeForm Gloves, BladeForm Back)
{
    public static Craftwork Of(uint seed, bool strange)
    {
        var dice = new Dice(seed ^ 0x5F1D3C27u);
        return Any(strange, ref dice);
    }

    public static Craftwork Any(bool strange, ref Dice dice)
    {
        var main = AnyStuff(strange, ref dice);
        Stuff other;
        do
            // Even far out something of it may be ordinary.
            other = AnyStuff(strange && dice.Next(3) > 0, ref dice);
        while (other == main);
        return new Craftwork(strange, AnyForm(strange, ref dice), main, other, (byte)dice.Next(Find.Guards), (byte)(1 + dice.Next(Find.Ornaments - 1)), (byte)dice.Next(Find.Colors), (byte)dice.Next(Find.Colors), Find.FormOf(FindSort.Hat, strange, ref dice), AnyCloth(strange, ref dice),
            Find.FormOf(FindSort.Top, strange, ref dice), Find.FormOf(FindSort.Bottom, strange, ref dice), Find.FormOf(FindSort.Boots, strange, ref dice), Find.FormOf(FindSort.Gloves, strange, ref dice), Find.FormOf(FindSort.Back, strange, ref dice));
    }

    /// <summary>What people there mostly wear in one place.</summary>
    internal BladeForm Usual(FindSort sort) => sort switch { FindSort.Hat => Hat, FindSort.Top => Top, FindSort.Bottom => Bottom, FindSort.Boots => Boots, FindSort.Back => Back, _ => Gloves };

    internal static Stuff AnyCloth(bool strange, ref Dice dice) => strange && dice.Next(3) > 0 ? (Stuff)((int)Stuff.CloudSilk + dice.Next(4)) : (Stuff)((int)Stuff.Straw + dice.Next(5));
    internal static BladeForm AnyForm(bool strange, ref Dice dice) => strange && dice.Next(4) > 0 ? (BladeForm)((int)BladeForm.Flame + dice.Next(4)) : (BladeForm)((int)BladeForm.Straight + dice.Next(5));
    private static Stuff AnyStuff(bool strange, ref Dice dice) => (Stuff)((int)(strange ? Stuff.SkyIron : Stuff.Iron) + dice.Next(5));
}
