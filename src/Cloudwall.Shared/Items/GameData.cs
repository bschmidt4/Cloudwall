using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <param name="Index">Its place in the list. Used on the network, but never in saves.</param>
/// <param name="Id">Never changes. Used in saves.</param>
/// <param name="Uses">How often it can be used before it breaks. 0 if it doesn't wear out.</param>
/// <param name="Color">0xRRGGBB, until there are real pictures.</param>
/// <param name="Power">How much a tool does with each hit. Stone tools have 1.</param>
/// <param name="Large">Too large for a pack. Carried one at a time on the shoulder, or in a cart.</param>
/// <param name="Stands">What it becomes when it is set up, for things that are used where they stand.</param>
/// <param name="Food">How much of a full stomach eating it gives, and how much water.</param>
/// <param name="BurnSeconds">How much longer a fire burns with it.</param>
/// <param name="Effect">What it can do once it is cooked well, or with a seasoning.</param>
/// <param name="Seasoning">Brings out the effect of whatever it is cooked with.</param>
/// <param name="Worn">Where it can be worn, if it can.</param>
/// <param name="Warmth">How much of the cold it takes away when worn, in the numbers of the climate.</param>
/// <param name="Shade">How much of the heat.</param>
/// <param name="Weapon">How it strikes, if it was made for that.</param>
/// <param name="Armor">Which part of every blow it takes away when worn.</param>
/// <param name="Bow">How it shoots, if it is a bow.</param>
/// <param name="Arrow">What it does when shot from one.</param>
/// <param name="Glide">How many meters it glides for each one it sinks, if it is a glider.</param>
/// <param name="Breaks">What each swing with it does to what others built.</param>
/// <param name="Blast">What it does when it goes off, if it can be set and lit.</param>
/// <param name="Loads">What it takes to load it, if it is an empty gun.</param>
/// <param name="Spell">What it does, if it is a staff.</param>
/// <param name="Filters">Keeps poison air out when worn.</param>
/// <param name="Dry">Keeps the rain off when worn.</param>
/// <param name="Metal">Draws lightning when worn or held.</param>
/// <param name="Grapple">How long its rope is in meters, or 0 if it is no grapple.</param>
/// <param name="Hides">By how much closer someone who wears it can come before animals notice, from 0 to 1.</param>
/// <param name="Holds">How many drinks of water fit in. How many are missing is kept as its wear.</param>
/// <param name="Value">What a trader asks for one, in coins. 0 if they don't deal in it.</param>
/// <param name="Cook">How it cooks, if it is an ingredient.</param>
/// <param name="Vessel">What fits in, if it is something to cook in.</param>
/// <param name="Found">Whether nobody can make it, and each one is different. See <see cref="Items.Find"/>.</param>
/// <param name="Find">What makes this one different.</param>
/// <param name="Family">What kind of find it is, for those.</param>
/// <param name="Steady">How much of the usual stamina it costs to stop a blow with it, for shields.</param>
/// <param name="Way">How a found staff does what it does.</param>
/// <param name="Engine">How it pushes whoever holds it.</param>
/// <param name="Orb">How it flies when it is thrown.</param>
/// <param name="Charm">What rule it has, for charms.</param>
/// <param name="Part">What is better about it than about a plain one, for found parts of ships.</param>
/// <param name="Lies">How large it is while it lies on the ground, in meters: across, high and along. Nothing if nobody said. See <see cref="Lying"/>.</param>
/// <param name="Rolls">Whether it is round.</param>
/// <param name="Toy">Whether it is only there for a moment to see how it falls. Nobody can pick it up or keep it.</param>
/// <param name="Dyes">Which color it gives to found clothes, or less than 0 for none. See <see cref="Items.Find.PaintNames"/>.</param>
/// <param name="Rocket">Whether it flies up and bursts into stars of its color once it is lit.</param>
/// <param name="Flute">Whether whoever holds it can play it.</param>
/// <param name="Snow">Whether it is a ball of snow, which anyone can throw.</param>
/// <param name="Fruit">Whether it teaches whoever eats it something that nobody else can do. See <see cref="Gift"/>.</param>
public sealed record ItemKind(ushort Index, string Id, string Name, int Grams, int Stack, int Uses, uint Color, ToolKind Tool, int Power, bool Large = false, ObjectKind? Stands = null,
    int Food = 0, int Water = 0, int BurnSeconds = 0, Effect Effect = Effect.None, bool Seasoning = false,
    WornOn Worn = WornOn.None, float Warmth = 0f, float Shade = 0f, int Holds = 0, WeaponKind? Weapon = null, float Armor = 0f, BowKind? Bow = null, ArrowKind? Arrow = null, bool Cures = false, float Glide = 0f, Power? Grants = null,
    float Breaks = 0f, BlastKind? Blast = null, GunLoad? Loads = null, SpellKind? Spell = null, bool Filters = false, bool Dry = false, float Hides = 0f, bool Metal = false, float Value = 0f, int Grapple = 0, CookKind? Cook = null, VesselKind? Vessel = null, BoatKind Boat = default, bool Found = false, Find Find = default, bool Fruit = false,
    FindSort Family = FindSort.Blade, float Steady = 1f, Way Way = Way.None, EngineKind? Engine = null, OrbKind? Orb = null, CharmKind? Charm = null, PartKind? Part = null, System.Numerics.Vector3 Lies = default, bool Rolls = false, bool Toy = false, int Dyes = -1, bool Rocket = false, bool Flute = false, bool Snow = false)
{
    /// <summary>What stands there once it is made or put down.</summary>
    public ObjectForm? Form => Stands is not { } kind ? null : kind == ObjectKind.Boat ? ObjectForm.BoatOf(Boat) : new ObjectForm(kind);
    /// <summary>Whether it can be eaten as it is, or cooked.</summary>
    public bool Edible => Food > 0 || Water > 0;
}

/// <summary>Where something is worn. Each has a slot of its own.</summary>
public enum WornOn : byte { None, Head, Body, Arm,
    /// <summary>On the belt. There is room for <see cref="Pack.CharmSlots"/>, unlike anywhere else.</summary>
    Charm,
    // The other charms come first.
    Legs = Charm + Pack.CharmSlots, Feet, Hands, Back }

/// <param name="Damage">What a slash does. For the others see <see cref="Strikes"/>.</param>
/// <param name="Reach">How far it strikes, in meters.</param>
/// <param name="Seconds">From one strike to the next.</param>
/// <param name="Crush">How much more stamina it costs to stop its blows.</param>
/// <param name="TwoHanded">Leaves no hand for a shield.</param>
/// <param name="Best">Which strike it was made for. That one does more.</param>
public sealed record WeaponKind(
    [property: JsonRequired] int Damage, [property: JsonRequired] float Reach, [property: JsonRequired] float Seconds, float Crush = 1f, bool TwoHanded = false, Strike Best = Strike.Slash)
{
    public float DamageOf(Strike strike) => Damage * strike.Kind().Damage * ((strike.IsSlash() ? Strike.Slash : strike.Base()) == Best ? Strikes.BestDamage : 1f);
    /// <summary>Longer than the ways a player can move while someone far away still sees them where they were.</summary>
    public const float LongestReach = 4f;
    [JsonIgnore]
    public byte Ticks => (byte)MathF.Round(Seconds * SimConfig.TickRate);
}

/// <param name="Damage">What it adds to that of the arrow when fully drawn.</param>
/// <param name="Speed">How fast an arrow flies then, in meters a second.</param>
/// <param name="Seconds">Until it is fully drawn.</param>
/// <param name="Gun">Whether it is a loaded gun, which needs no arrow and always shoots with full strength.</param>
/// <param name="Range">How far it does all its damage, in meters. At twice that it does a quarter. 0 if that makes no difference.</param>
public sealed record BowKind([property: JsonRequired] int Damage, [property: JsonRequired] float Speed, [property: JsonRequired] float Seconds, bool Gun = false, float Range = 0f)
{
    public float ShareAt(float distance) => Range <= 0f ? 1f : Math.Clamp(1f - 0.75f * (distance - Range) / Range, 0.25f, 1f);

    [JsonIgnore]
    public byte Ticks => (byte)MathF.Round(Seconds * SimConfig.TickRate);
}

/// <param name="Keeps">How often it is still good after it hit something, from 0 to 1.</param>
public sealed record ArrowKind([property: JsonRequired] int Damage, [property: JsonRequired] float Keeps, int Poison = 0);

public enum ToolKind : byte { None, Axe, Pick, Shovel, Hammer, Rod }

/// <summary>How trees and boulders are taken apart. Pairs are for the smallest and the largest.</summary>
public sealed record GatherRules(
    (int Small, int Large) TreeHits, (int Small, int Large) BoulderHits, (int Small, int Large) BoulderStones,
    int TrunkHitsPerLog, int LogHits, int PlanksPerLog, int BranchesPerTree, int NotchCounts, ItemKind Branch, ItemKind Stone, ItemKind Plank, ItemKind Log)
{
    /// <summary>A half-felled tree or half-cut log is whole again if nobody touches it for this long.</summary>
    public const int ForgetMinutes = 10;

    private static int Between((int Small, int Large) range, float size) => (int)MathF.Round(range.Small + (range.Large - range.Small) * size);

    public int HitsFor(in Prop prop) => Between(prop.IsTree ? TreeHits : BoulderHits, prop.Size);
    /// <summary>Goes by volume more than by width.</summary>
    public int StonesFrom(in Prop boulder) => Between(BoulderStones, boulder.Size * boulder.Size);
    public int HitsFor(in ObjectForm form) => form.Kind == ObjectKind.Trunk ? form.Logs * TrunkHitsPerLog : LogHits;
}

/// <param name="CartHolds">How many large things fit in a cart.</param>
/// <param name="SlowPercentEach">How much slower each of them makes whoever pulls it.</param>
/// <param name="BoatHolds">How many fit in a longboat, and then in the others.</param>
public sealed record HaulRules([property: JsonRequired] int CartHolds, [property: JsonRequired] int SlowPercentEach, int BoatHolds = 6, int CanoeHolds = 1, int RaftHolds = 4)
{
    /// <summary>How many fit into a cart or a boat.</summary>
    public int HoldsOf(in ObjectForm form) => form.Kind != ObjectKind.Boat ? CartHolds : form.Boat switch { BoatKind.Canoe => CanoeHolds, BoatKind.Raft => RaftHolds, _ => BoatHolds };
}

/// <param name="SlowestPercent">How much slower a player is when carrying the most they can.</param>
public sealed record PackRules(int Slots, int ComfortGrams, int MaxGrams, int SlowestPercent);

/// <summary>Items and rules from the files in game/data. The server reads them and sends them to everyone who joins.</summary>
public sealed partial class GameData
{
    private readonly ConcurrentDictionary<(ushort Item, Trait Traits), ItemKind> _relics = [];
    private readonly ConcurrentDictionary<(ushort Item, Find Find), ItemKind> _finds = [];
    /// <summary>There is no end to them, so not all can be remembered.</summary>
    private const int MostFinds = 4096;
    public const int MaxStack = 999, MaxSlots = 64, MaxItems = 4096;
    /// <summary>Limit for each file, so a hostile server can't send something enormous.</summary>
    public const int MaxText = 256 * 1024;

    private readonly Dictionary<string, ItemKind> _byId = [];

    public IReadOnlyList<ItemKind> Items { get; }
    public PackRules Pack { get; }
    /// <summary>How far the worst glider takes someone with the heaviest pack for each meter down, if they don't fly quite straight.</summary>
    public float PoorestGlide => Items.Where(i => i.Glide > 0f).Select(i => i.Glide).DefaultIfEmpty(6f).Min() * MoveState.GlidePaceAt(Pack.SlowestPercent) * 0.87f;
    public int DropMinutes { get; }
    /// <summary>Null if nothing can be gathered here.</summary>
    public GatherRules? Gathering { get; }
    public HaulRules Hauling { get; }
    public IReadOnlyList<Recipe> Recipes { get; }
    /// <summary>Digging needs a shovel, unless this world has none.</summary>
    public bool HasShovels { get; }
    /// <summary>The files as written, for sending on.</summary>
    public string ItemsText { get; }
    public string RulesText { get; }
    public string RecipesText { get; }
    public string PiecesText { get; }
    /// <summary>How long large things, other than logs, stay on the ground.</summary>
    public int LargeDropHours { get; }
    /// <summary>How long logs and trunks lie that nobody touches, and how long carts and benches stand, while the server runs.</summary>
    public int LogDays { get; }
    public int StandDays { get; }
    public BuildRules Building { get; }
    /// <summary>Null if nobody can build ships.</summary>
    public ShipRules? Ships { get; }
    /// <summary>The rules for building, as they are for the hull of a ship.</summary>
    public BuildRules Hulls => _hulls ??= Building with { Ship = Ships };
    private BuildRules? _hulls;
    public IReadOnlyList<PieceKind> Pieces { get; }
    /// <summary>Null if there are no days or needs here.</summary>
    public LivingRules? Living { get; }
    /// <summary>Null on worlds where the sky is always clear.</summary>
    public WeatherRules? Weather { get; }
    /// <summary>Null on worlds where buildings last for ever.</summary>
    public WearRules? Wear { get; }
    /// <summary>Null if nobody can dig tunnels here.</summary>
    public TunnelRules? Tunnels { get; }
    /// <summary>Null if nothing can be picked here.</summary>
    public WildRules? Wild { get; }
    /// <summary>Null if there are no campfires here.</summary>
    public FireRules? Fires { get; }
    /// <summary>Null if nothing can be cooked here.</summary>
    public CookRules? Cooking { get; }
    /// <summary>Null if no animals live here.</summary>
    public AnimalRules? Animals { get; }
    /// <summary>Null if there is nothing to catch here.</summary>
    public FishRules? Fishing { get; }
    /// <summary>Null if nothing can be planted here.</summary>
    public FarmRules? Farming { get; }
    /// <summary>Null if nothing cut down or picked up from the ground ever comes back.</summary>
    public ForestRules? Forest { get; }
    /// <summary>Null on worlds where nobody can be hurt.</summary>
    public CombatRules? Combat { get; }
    /// <summary>What happens to people who are away, or null if they simply vanish.</summary>
    public SleepRules? Sleep { get; }
    /// <summary>Null where no cloud islands come.</summary>
    public IslandRules? Islands { get; }
    /// <summary>Animals that fly, or null for a world without any.</summary>
    public FlyerRules? Flyers { get; }
    /// <summary>Null if chests on islands are empty.</summary>
    public TreasureRules? Treasure { get; }
    /// <summary>Null if relics are no better than other things.</summary>
    public TraitRules? Traits { get; }
    /// <summary>How strong finds are, or null without any.</summary>
    public FindRules? Finds { get; }
    /// <summary>How things that decide by luck work, or null if they do nothing.</summary>
    public LuckRules? Luck { get; }
    /// <summary>What strange fruits teach, or null without any.</summary>
    public GiftRules? Gifts { get; }
    /// <summary>Null if essences do nothing.</summary>
    public PowerRules? Powers { get; }
    /// <summary>Null if nobody can talk.</summary>
    public VoiceRules? Voice { get; }
    /// <summary>Null if nobody can break what others built.</summary>
    public RaidRules? Raiding { get; }
    /// <summary>Null if there are no hostile people, and nothing else goes on.</summary>
    public BanditRules? Bandits { get; }
    /// <summary>Null if no traders wander around.</summary>
    public TradeRules? Trade { get; }
    /// <summary>Null if there are no cannons.</summary>
    public CannonRules? Cannon { get; }
    /// <summary>For those that are built on ships.</summary>
    public CannonRules? ShipCannon { get; }
    /// <summary>What shoots a bolt with a rope at another ship.</summary>
    public BallistaRules? Ballista { get; }
    /// <summary>How what is built on a ship is aimed and loaded, or null if it doesn't shoot.</summary>
    public CannonRules? GunOf(PieceKind kind) => kind.Shape switch
    {
        PieceShape.Cannon when ShipCannon is { } plain && kind.Item.Part is { } part => plain with { Damage = plain.Damage * part.Harm, Speed = plain.Speed * part.Flies, LoadTicks = (int)(plain.LoadTicks * part.Loads) },
        PieceShape.Cannon => ShipCannon, PieceShape.Ballista => Ballista?.Aims, _ => null,
    };
    private readonly Dictionary<ushort, ItemKind> _emptied = [];
    /// <summary>What a loaded gun is after a shot, or null for anything else.</summary>
    public ItemKind? Emptied(ItemKind gun) => _emptied.GetValueOrDefault(gun.Index);
    /// <summary>The snowball, if there is one.</summary>
    public ItemKind? Snowball => _snowball ??= Items.FirstOrDefault(i => i.Snow);
    private ItemKind? _snowball;
    /// <summary>Whether this is shot out of a gun or cannon.</summary>
    public bool IsBall(ItemKind kind) => kind == Cannon?.Ball || kind == Ballista?.Aims.Ball || Items.Any(i => i.Loads?.Ball == kind);
    /// <summary>Null if there is only stone in rock.</summary>
    public MineralRules? Minerals { get; }
    /// <summary>Null if there are no clans.</summary>
    public ClanRules? Clans { get; }
    private readonly Dictionary<ItemKind, PieceKind> _pieceOf = [];

    private sealed record ItemLine(
        [property: JsonRequired] string Id, [property: JsonRequired] string Name, [property: JsonRequired] decimal Kg,
        int Stack = 1, int Uses = 0, string Color = "ffffff", string Tool = "", int Power = 1, bool Large = false, string Stands = "",
        int Food = 0, int Water = 0, float BurnMinutes = 0f, string Effect = "", bool Seasoning = false,
        string Worn = "", float Warmth = 0f, float Shade = 0f, int Holds = 0, WeaponKind? Weapon = null, float Armor = 0f, BowKind? Bow = null, ArrowKind? Arrow = null, bool Cures = false, float Glide = 0f, string Grants = "",
        float Breaks = 0f, BlastKind? Blast = null, GunLine? Loads = null, SpellKind? Spell = null, bool Filters = false, bool Dry = false, float Hides = 0f, bool Metal = false, float Value = 0f, int Grapple = 0, CookKind? Cook = null, VesselKind? Vessel = null, bool Found = false, bool Fruit = false, string Sort = "", float[]? Lies = null, bool Rolls = false, bool Toy = false, string Dyes = "", bool Rocket = false, bool Flute = false, bool Snow = false);
    private sealed record StockLineText([property: JsonRequired] string Item, int Least = 1, int Most = 1, float Chance = 1f, string[]? By = null);
    private sealed record BringLine([property: JsonRequired] string Item, [property: JsonRequired] int Count, [property: JsonRequired] int Pay);
    private sealed record HuntLine([property: JsonRequired] string Animal, [property: JsonRequired] int Count, [property: JsonRequired] int Pay);
    private sealed record JobsLine([property: JsonRequired] int Offers, [property: JsonRequired] int AtOnce, [property: JsonRequired] BringLine[] Bring, [property: JsonRequired] HuntLine[] Hunt,
        [property: JsonRequired] int ScoutPay, [property: JsonRequired] float ScoutPerKm, [property: JsonRequired] float ScoutFrom);
    private sealed record TravellerLine([property: JsonRequired] int Health, [property: JsonRequired] float Walk, [property: JsonRequired] float Flee, FierceRules? Attack = null);
    private sealed record TradeLine([property: JsonRequired] string Coin, [property: JsonRequired] int Parties, [property: JsonRequired] float ReturnMinutes, [property: JsonRequired] float HaltMinutes,
        [property: JsonRequired] int Purse, [property: JsonRequired] float BuysFor, [property: JsonRequired] float WantedFor, [property: JsonRequired] float RelicFor, [property: JsonRequired] float GrudgeMinutes,
        [property: JsonRequired] int Wants, [property: JsonRequired] StockLineText[] Stock, [property: JsonRequired] TravellerLine Trader, [property: JsonRequired] TravellerLine Guard, [property: JsonRequired] TravellerLine Mule,
        [property: JsonRequired] JobsLine Jobs);
    private sealed record BanditLine([property: JsonRequired] int Health, [property: JsonRequired] float Walk, [property: JsonRequired] float Flee, [property: JsonRequired] float Alarm,
        [property: JsonRequired] Dictionary<string, int> Gives, [property: JsonRequired] FierceRules Attack);
    private sealed record CampLine([property: JsonRequired] float ReturnMinutes, [property: JsonRequired] Crew[] Sizes, [property: JsonRequired] LootTableLine[] Loot);
    private sealed record AmbushLine([property: JsonRequired] int Count, [property: JsonRequired] float ReturnMinutes, [property: JsonRequired] float FromStart, [property: JsonRequired] float Notice, [property: JsonRequired] Crew[] Crews);
    private sealed record EventLine([property: JsonRequired] float EveryMinutes, [property: JsonRequired] float LastsMinutes, [property: JsonRequired] float From, [property: JsonRequired] float To, [property: JsonRequired] float Heard,
        [property: JsonRequired] float FallSeconds, [property: JsonRequired] float BeastStrength, [property: JsonRequired] Crew Robbers, [property: JsonRequired] LootTableLine Star, [property: JsonRequired] LootTableLine Beast, [property: JsonRequired] LootTableLine Robbed);
    private sealed record BanditsLine([property: JsonRequired] BanditLine Bandit, [property: JsonRequired] BanditLine Archer, [property: JsonRequired] BanditLine Chief,
        [property: JsonRequired] CampLine Camps, [property: JsonRequired] AmbushLine Ambushes, [property: JsonRequired] EventLine Events, PirateLine? Pirates = null);
    private sealed record PirateLine([property: JsonRequired] int Each, [property: JsonRequired] float CalmMinutes, [property: JsonRequired] float ReturnMinutes, [property: JsonRequired] float Worth,
        [property: JsonRequired] float Sees, [property: JsonRequired] float ChaseMinutes, [property: JsonRequired] float Range, [property: JsonRequired] float LoadSeconds, [property: JsonRequired] float Miss,
        [property: JsonRequired] float Strength, [property: JsonRequired] Crew Crew, [property: JsonRequired] LootTableLine Loot, [property: JsonRequired] Crew Hideout, [property: JsonRequired] LootTableLine HideoutLoot);
    private sealed record GunLine([property: JsonRequired] string Into, [property: JsonRequired] string Powder, [property: JsonRequired] string Ball, [property: JsonRequired] float Seconds);
    private sealed record CannonLine([property: JsonRequired] string Powder, [property: JsonRequired] int PowderEach, [property: JsonRequired] string Ball, [property: JsonRequired] float LoadSeconds,
        [property: JsonRequired] float Damage, [property: JsonRequired] float Speed, [property: JsonRequired] float Turn, [property: JsonRequired] float Lowest, [property: JsonRequired] float Highest, AimLine? Ship = null);
    private sealed record BallistaLine([property: JsonRequired] string Bolt, [property: JsonRequired] float LoadSeconds, [property: JsonRequired] float Damage, [property: JsonRequired] float Speed,
        [property: JsonRequired] float Turn, [property: JsonRequired] float Lowest, [property: JsonRequired] float Highest, [property: JsonRequired] float Rope, [property: JsonRequired] float Reel, [property: JsonRequired] float CutSeconds, [property: JsonRequired] float Stab, [property: JsonRequired] float Drag);
    private sealed record AimLine([property: JsonRequired] float Turn, [property: JsonRequired] float Lowest, [property: JsonRequired] float Highest);
    private sealed record RecipeLine(
        [property: JsonRequired] string Makes, [property: JsonRequired] Dictionary<string, int> Needs, [property: JsonRequired] decimal Seconds,
        [property: JsonRequired] string At, int Count = 1);
    private sealed record PackLine(
        [property: JsonRequired] int Slots, [property: JsonRequired] decimal ComfortKg,
        [property: JsonRequired] decimal MaxKg, [property: JsonRequired] int SlowestPercent);
    private sealed record GatherLine(
        [property: JsonRequired] int[] TreeHits, [property: JsonRequired] int[] BoulderHits, [property: JsonRequired] int[] BoulderStones,
        [property: JsonRequired] int TrunkHitsPerLog, [property: JsonRequired] int LogHits, [property: JsonRequired] int PlanksPerLog,
        [property: JsonRequired] int BranchesPerTree, [property: JsonRequired] int NotchCounts);
    private sealed record LivingLine(
        int DayMinutes, float FoodMinutes, float WaterMinutes, float StarveMinutes, float HealMinutes, float ExposeMinutes, float RecoverMinutes,
        float ExposedMinutes, int DrinkGives, Dictionary<string, RegionClimate> Climate, float WetChill, int WetSeconds, float Shelter);
    private sealed record WeatherLine(float ShortestMinutes, float LongestMinutes, float WindChill, StrongRules Strong, Dictionary<string, RegionWeather> Regions);
    private sealed record WearLine(float WoodDays, float StoneDays, float Roofed, float BareDays, float MendShare, int SmallBase, Dictionary<string, float> Harsh);
    private sealed record PlantLine(string Item, int Count, Dictionary<string, float> Grows);
    private sealed record WildLine(float RegrowMinutes, Dictionary<string, PlantLine> Plants);
    private sealed record TameLine([property: JsonRequired] string[] Eats, [property: JsonRequired] int Meals, [property: JsonRequired] float Seconds);
    private sealed record CreatureLine(int Health, float Walk, float Flee, float Alarm, Dictionary<string, int> Gives, Dictionary<string, float> Lives, FierceRules? Attack = null, TameLine? Tame = null);
    private sealed record AnimalLine(float ReturnMinutes, Dictionary<string, CreatureLine> Kinds, DangerRules? Danger = null);
    private sealed record CatchLine([property: JsonRequired] string Item, [property: JsonRequired] float Chance, string In = "", string At = "");
    private sealed record FishLine(float ShortestWait, float LongestWait, float BiteSeconds, CatchLine[] Catches);
    private sealed record CropLine(int Gives, string[] Soil);
    private sealed record FarmLine(float GrowMinutes, float KeepHours, int MostEach, Dictionary<string, CropLine> Crops);
    private sealed record SeedLine(string Tree, string[] Soil);
    private sealed record ForestLine(float GrowHours, float SpreadHours, float SpreadMeters, int SeedsPerTree, float FindsHours, float StartFindsHours, Dictionary<string, SeedLine> Seeds);
    private sealed record CookLine(string Makes, int PerPortion, int MinutesEach, int MostMinutes, float SipSeconds, float Warms, float Cools, float Heals, float Strong, float Sturdy, float Filling, float Queasy);
    private sealed record RulesFile([property: JsonRequired] PackLine Pack, [property: JsonRequired] int DropMinutes, GatherLine? Gathering = null, HaulRules? Hauling = null,
        int LargeDropHours = 24, int LogDays = 14, int StandDays = 30, BuildRules? Building = null, LivingLine? Living = null, WildLine? Wild = null, FireRules? Fires = null, CookLine? Cooking = null, AnimalLine? Animals = null,
        FishLine? Fishing = null, FarmLine? Farming = null, ForestLine? Forest = null, WeatherLine? Weather = null, WearLine? Wear = null, TunnelRules? Tunnels = null, CombatRules? Combat = null, SleepRules? Sleep = null, IslandRules? Islands = null, FlyerRules? Flyers = null, TreasureLine? Treasure = null, TraitRules? Traits = null, PowerRules? Powers = null, FindRules? Finds = null, GiftRules? Gifts = null, LuckRules? Luck = null, VoiceRules? Voice = null, ClanRules? Clans = null, RaidRules? Raiding = null, MineralLine? Minerals = null, CannonLine? Cannon = null, BallistaLine? Ballista = null, TradeLine? Trade = null, BanditsLine? Bandits = null, ShipRules? Ships = null);
    private sealed record CaveLine([property: JsonRequired] string Item, [property: JsonRequired] float Chance);
    private sealed record BoulderLine([property: JsonRequired] string Item, [property: JsonRequired] int Least, [property: JsonRequired] int Most, float Chance = 1f);
    private sealed record MineralLine([property: JsonRequired] CaveLine Cave, [property: JsonRequired] Dictionary<string, CaveLine> Caves, [property: JsonRequired] Dictionary<string, BoulderLine[]> Boulders);
    private sealed record LootLine([property: JsonRequired] string Item, int Least = 1, int Most = 1, float Chance = 1f, bool Relic = false, string Find = "");
    private sealed record LootTableLine([property: JsonRequired] int Picks, [property: JsonRequired] LootLine[] Of, float? Second = null);
    private sealed record TreasureLine([property: JsonRequired] LootTableLine Ruins, [property: JsonRequired] LootTableLine Vault, [property: JsonRequired] LootTableLine Essences,
        [property: JsonRequired] LootTableLine FarRuins, [property: JsonRequired] LootTableLine FarVault);
    private sealed record PieceLine([property: JsonRequired] string Item, [property: JsonRequired] string Shape, [property: JsonRequired] string Material, string On = "land", int Lift = 0, float Push = 0f, string Like = "", string Look = "");

    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelled setting must not be ignored silently.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Nor may a missing one count as 0, which could turn a rule off.
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<Strike>(JsonNamingPolicy.CamelCase, allowIntegerValues: false), new JsonStringEnumConverter<Spell>(JsonNamingPolicy.CamelCase, allowIntegerValues: false), new JsonStringEnumConverter<FoodSort>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>No items at all, with ordinary rules. Must come after <see cref="Format"/>, which it needs.</summary>
    public static GameData Empty { get; } = Parse("[]",
        """{ "pack": { "slots": 24, "comfortKg": 40, "maxKg": 60, "slowestPercent": 50 }, "dropMinutes": 60 }""");

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex IdPattern();

    /// <summary>Throws <see cref="InvalidDataException"/> with a readable reason if anything is wrong.</summary>
    public static GameData Parse(string items, string rules, string recipes = "[]", string pieces = "[]")
    {
        try
        {
            return new GameData(items, rules, recipes, pieces);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The game data can't be read: {e.Message}", e);
        }
    }

    private ItemKind Named(string id, string where)
    {
        Check(id != null && _byId.ContainsKey(id), $"rules.json: {where}: \"{id}\" is not in items.json.");
        Check(_byId[id!] is { Large: false, Uses: 0 }, $"rules.json: {where}: {id} must be small and not wear out.");
        return _byId[id!];
    }

    private static int Ticks(float seconds, string where)
    {
        Check(seconds is >= 0.1f and <= 600f, $"{where}: loading must take 0.1 to 600 seconds.");
        return (int)MathF.Round(seconds * SimConfig.TickRate);
    }

    /// <summary>An empty gun and the same one loaded are two items that belong together.</summary>
    private void ReadGuns(ItemLine[] lines, List<ItemKind> kinds)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Loads is not { } load)
                continue;
            var empty = kinds[i];
            string id = empty.Id;
            Check(empty is { Large: false, Stack: 1, Tool: ToolKind.None, Weapon: null, Bow: null, Arrow: null, Holds: 0, Worn: WornOn.None }, $"items.json: {id} is a gun, so it can't be good for anything else, or stack.");
            Check(load.Into != null && _byId.TryGetValue(load.Into, out var full) && full is { Bow.Gun: true } && full.Uses == empty.Uses && !_emptied.ContainsKey(full.Index),
                $"items.json: {id} must load into a gun of its own that has as many uses.");
            empty = empty with { Loads = new GunLoad(_byId[load.Into!], Named(load.Powder, id), Named(load.Ball, id), Ticks(load.Seconds, id)) };
            kinds[i] = _byId[id] = empty;
            _emptied[empty.Loads.Into.Index] = empty;
        }
        foreach (var kind in kinds)
            Check(kind.Bow is not { Gun: true } || _emptied.ContainsKey(kind.Index), $"items.json: nothing loads into {kind.Id}.");
    }

    private LootTable ReadLoot(LootTableLine? table, string name, string section = "treasure")
    {
        string where = $"rules.json: {section}: {name}";
        Check(table is { Of.Length: > 0 } && table.Picks is >= 1 and <= 16, $"{where} needs picks of 1 to 16 and something to pick from.");
        var all = new List<Loot>();
        foreach (var line in table!.Of)
        {
            Check(line is { Item: not null } && _byId.ContainsKey(line.Item), $"{where}: \"{line?.Item}\" is not in items.json.");
            var item = _byId[line!.Item];
            Check(!item.Toy, $"{where}: {item.Id} is only there for a moment.");
            Check(!item.Large, $"{where}: {item.Id} is large, so it doesn't fit in a chest.");
            Check(line.Least >= 1 && line.Most >= line.Least && line.Most <= item.Stack, $"{where}: least and most of {item.Id} must be 1 to {item.Stack}.");
            Check(line.Chance is > 0f and <= 1000f, $"{where}: the chance of {item.Id} must be more than 0 and at most 1000.");
            Check(!line.Relic || Traits != null && TraitRules.For(item).Count > 0, $"{where}: {item.Id} can't be a relic. That needs traits, and something they could make better.");
            var grade = FindGrade.None;
            Check(item.Found == (line.Find != "") && (!item.Found || Finds != null && Enum.TryParse(line.Find, ignoreCase: true, out grade) && grade is > FindGrade.None and <= FindGrade.Wonder && char.IsAsciiLetter(line.Find[0])),
                $"{where}: {item.Id} needs a \"find\" of odd, relic or wonder if it is one, and none otherwise. That needs finds.");
            Check(item is not { Found: true, Family: FindSort.Staff } || Finds?.Staffs is { } staffs && Cloudwall.Shared.Items.Find.StaffDeeds.All(d => Array.Exists(staffs, s => s.Does == d)), $"{where}: {item.Id} needs one of each kind under staffs in finds.");
            all.Add(new Loot(item, line.Least, line.Most, line.Chance, line.Relic ? TraitRules.For(item) : [], grade));
        }
        Check(table.Second is null or >= 0f and <= 1f, $"{where}: second must be 0 to 1.");
        return new LootTable(table.Picks, all, table.Second ?? Traits?.Second ?? 0f);
    }

    private GameData(string items, string rules, string recipes, string pieces)
    {
        (ItemsText, RulesText, RecipesText, PiecesText) = (items, rules, recipes, pieces);
        var file = JsonSerializer.Deserialize<RulesFile>(rules, Format) ?? throw new InvalidDataException("The rules are empty.");
        if (file.Pack == null)
            throw new InvalidDataException("rules.json: pack is empty.");
        Pack = new PackRules(file.Pack.Slots, Grams(file.Pack.ComfortKg), Grams(file.Pack.MaxKg), file.Pack.SlowestPercent);
        DropMinutes = file.DropMinutes;
        Check(Pack.Slots is >= 1 and <= MaxSlots, $"rules.json: slots must be 1 to {MaxSlots}.");
        Check(Pack.ComfortGrams < Pack.MaxGrams, "rules.json: maxKg must be more than comfortKg.");
        Check(Pack.SlowestPercent is >= 0 and <= 90, "rules.json: slowestPercent must be 0 to 90.");
        Check(DropMinutes is >= 1 and <= 100_000, "rules.json: dropMinutes must be 1 to 100000.");

        var lines = JsonSerializer.Deserialize<ItemLine[]>(items, Format) ?? throw new InvalidDataException("The item list is empty.");
        Check(lines.Length <= MaxItems, $"items.json: there can be at most {MaxItems} items.");
        var kinds = new List<ItemKind>();
        foreach (var line in lines)
        {
            Check(line is { Id: not null, Name: not null, Color: not null }, "items.json: something is empty.");
            Check(IdPattern().IsMatch(line.Id), $"items.json: \"{line.Id}\" is not a usable id. Use small letters, numbers and _.");
            Check(line.Name.Length is >= 1 and <= 40, $"items.json: {line.Id} needs a name of up to 40 letters.");
            Check(line.Stack is >= 1 and <= MaxStack, $"items.json: the stack of {line.Id} must be 1 to {MaxStack}.");
            Check(line.Uses is >= 0 and <= ushort.MaxValue, $"items.json: the uses of {line.Id} must be 0 to {ushort.MaxValue}.");
            Check(line.Uses == 0 || line.Stack == 1, $"items.json: {line.Id} wears out, so its stack must be 1.");
            Check(line.Tool is "" or "axe" or "pick" or "shovel" or "hammer" or "rod", $"items.json: the tool of {line.Id} must be axe, pick, shovel, hammer or rod.");
            Check(!line.Large || line is { Stack: 1, Uses: 0, Tool: "" }, $"items.json: {line.Id} is large, so it can't stack, wear out or be a tool.");
            Check(line.Stands is "" or "bench" or "cart" or "fire" or "cannon" or "boat" or "canoe" or "raft", $"items.json: {line.Id} can only stand as a bench, cart, fire, cannon, boat, canoe or raft.");
            Check(line.Stands != "cannon" || file.Cannon != null, $"items.json: {line.Id} is a cannon, so rules.json needs cannon.");
            Check(line.Stands != "fire" || file.Fires != null, $"items.json: {line.Id} is a fire, so rules.json needs fires.");
            Check(line.Food is >= 0 and <= 100 && line.Water is >= 0 and <= 100, $"items.json: the food and water of {line.Id} must be 0 to 100.");
            Check(line.BurnMinutes is >= 0f and <= 1000f, $"items.json: the burnMinutes of {line.Id} must be 0 to 1000.");
            Check((line.Food == 0 && line.Water == 0 && line.BurnMinutes == 0f) || line is { Large: false, Uses: 0 }, $"items.json: {line.Id} is large or wears out, so it can't be eaten or burned.");
            Check(line.Effect == "" && !line.Seasoning || line.Food > 0 || line.Water > 0, $"items.json: {line.Id} can only have an effect or be a seasoning if it can be eaten.");
            Check(line.Worn is "" or "head" or "body" or "arm" or "legs" or "feet" or "hands" or "back" or "charm" && (line.Worn == "charm") == (line.Sort == "charm"), $"items.json: {line.Id} can only be worn on the head, body, arm, legs, feet, hands or back, or as a charm if it is a find of that sort.");
            Check(line.Worn == "" || line is { Large: false, Stack: 1, Holds: 0, Tool: "", Weapon: null }, $"items.json: {line.Id} is worn, so it can't be large, stack, hold water, or be a tool or weapon.");
            Check(line.Armor is >= 0f and <= 0.4f && (line.Armor == 0f || line.Worn != ""), $"items.json: the armor of {line.Id} must be 0 to 0.4, and needs a place where it is worn.");
            Check(line.Weapon is null || line is { Large: false, Stack: 1, Tool: "", Holds: 0 }, $"items.json: {line.Id} is a weapon, so it can't be large, stack, hold water or be a tool.");
            Check(line.Weapon is null or { Damage: >= 1 and <= 100, Reach: >= 1f and <= WeaponKind.LongestReach, Seconds: >= 0.2f and <= 3f, Crush: >= 0.1f and <= 10f },
                $"items.json: the weapon {line.Id} needs a damage of 1 to 100, a reach of 1 to {WeaponKind.LongestReach}, 0.2 to 3 seconds and a crush of 0.1 to 10.");
            Check((line.Bow == null && line.Arrow == null) || line is { Large: false, Tool: "", Holds: 0, Worn: "", Weapon: null, Food: 0, Water: 0 } && (line.Bow == null || line.Arrow == null),
                $"items.json: {line.Id} is a bow or an arrow, so it can't be both, large, worn, eaten, hold water or be a tool or weapon.");
            Check(line.Bow is null || line.Stack == 1, $"items.json: the bow {line.Id} can't stack.");
            Check(line.Arrow is null || line.Uses == 0, $"items.json: the arrow {line.Id} can't wear out.");
            Check(line.Bow is null or { Damage: >= 0 and <= 100, Speed: >= 10f and <= 300f, Seconds: >= 0.3f and <= 5f, Range: >= 0f and <= 1000f }, $"items.json: the bow {line.Id} needs a damage of 0 to 100, a speed of 10 to 300, 0.3 to 5 seconds and a range of 0 to 1000.");
            Check(line.Arrow is null or { Damage: >= 1 and <= 100, Keeps: >= 0f and <= 1f, Poison: >= 0 and <= 100 }, $"items.json: the arrow {line.Id} needs a damage of 1 to 100, a poison of 0 to 100 and must keep 0 to 1.");
            Check(!line.Cures || line.Food > 0 || line.Water > 0, $"items.json: {line.Id} can only cure if it can be eaten.");
            Check(line.Glide is 0f or >= 1f and <= 20f && (line.Glide == 0f || line is { Large: false, Stack: 1, Tool: "", Weapon: null, Holds: 0, Worn: "" }), $"items.json: the glide of {line.Id} must be 1 to 20, and it can't be large, stack, be worn, hold water or be a tool or weapon.");
            Check(line.Grants is "" or "health" or "stamina" or "running" or "gliding" or "carrying", $"items.json: {line.Id} can only grant health, stamina, running, gliding or carrying.");
            Check(line.Grants == "" || line is { Large: false, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f }, $"items.json: {line.Id} grants a power, so it can't be good for anything else.");
            Check(line.Breaks is >= 0f and <= 10_000f && (line.Breaks == 0f || line.Tool is "axe" or "pick"), $"items.json: only an axe or a pick can break anything, and {line.Id} must break 0 to 10000.");
            Check(line.Blast is null || line is { Large: false, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "" } && line.Blast.Fine,
                $"items.json: the blast of {line.Id} has a number that is too small or too large, or it is good for something else as well.");
            Check(!line.Flute || line is { Large: false, Stack: 1, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "", Blast: null, Spell: null, Loads: null, Rocket: false },
                $"items.json: the flute {line.Id} is good for something else as well.");
            Check(!line.Snow || line is { Large: false, Stack: > 1, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "", Blast: null, Spell: null, Loads: null, Rocket: false, Flute: false, Value: 0f },
                $"items.json: the snowball {line.Id} must stack, be worth nothing and be good for nothing else.");
            Check(!line.Rocket || line is { Large: false, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "", Blast: null, Spell: null, Loads: null },
                $"items.json: the rocket {line.Id} is good for something else as well.");
            Check(line.Spell is null || line is { Large: false, Stack: 1, Uses: > 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "", Blast: null, Loads: null } && line.Spell.Fine,
                $"items.json: the spell of {line.Id} has a number that is missing, too small or too large, or it is good for something else as well, or never wears out.");
            Check(line.Grapple is 0 or >= 5 and <= 60 && (line.Grapple == 0 || line is { Large: false, Stack: 1, Uses: > 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Grants: "", Blast: null, Loads: null, Spell: null }),
                $"items.json: the rope of {line.Id} must be 5 to 60 m long, and it must wear out and be good for nothing else.");
            Check(line.Warmth is >= 0f and <= 3f && line.Shade is >= 0f and <= 3f, $"items.json: the warmth and shade of {line.Id} must be 0 to 3.");
            Check(line.Worn != "" || line is { Warmth: 0f, Shade: 0f }, $"items.json: {line.Id} can only have warmth or shade if it is worn.");
            Check(line.Hides is >= 0f and <= 0.8f, $"items.json: {line.Id} must hide 0 to 0.8.");
            Check(line.Worn != "" || line is { Filters: false, Dry: false, Hides: 0f }, $"items.json: {line.Id} can only filter the air, keep someone dry or hide them if it is worn.");
            Check(line.Holds is >= 0 and <= 100, $"items.json: {line.Id} must hold 0 to 100 drinks.");
            Check(line.Holds == 0 || line is { Large: false, Stack: 1, Uses: 0, Food: 0, Water: 0, BurnMinutes: 0f }, $"items.json: {line.Id} holds water, so it can't be large, stack, wear out, be eaten or burn.");
            Check((line.Cook != null) == (line.Food > 0 || line.Water > 0), $"items.json: {line.Id} needs cook if it can be eaten, and only then.");
            Check(line.Cook is null or { Seconds: >= 1f and <= 600f, As.Length: >= 1 and <= 20 }, $"items.json: {line.Id} must cook for 1 to 600 seconds, and needs a word of up to 20 letters for what it is called in a dish.");
            Check(line.Vessel is null || line is { Large: false, Stack: 1, Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, BurnMinutes: 0f, Weapon: null } && line.Vessel is { Most: >= 1 and <= PotView.Limit, Sips: >= 0 and <= 20 },
                $"items.json: {line.Id} is something to cook in, so it must fit 1 to {PotView.Limit} ingredients and 0 to 20 drinks, and it can't be large, stack, wear out or be good for anything else.");
            Check(line.Sort == "" || line.Found && !line.Fruit && Enum.TryParse<FindSort>(line.Sort, ignoreCase: true, out var called) && called > FindSort.Fruit && Enum.IsDefined(called) && char.IsAsciiLetter(line.Sort[0]), $"items.json: {line.Id} must be found, and its sort spear, club, bow, shield, staff, charm, metal, engine, orb, hat, top, bottom, boots, gloves, back, luck, figurehead, shipengine, shipcannon, helm or sail.");
            var family = line.Fruit ? FindSort.Fruit : line.Sort == "" ? FindSort.Blade : Enum.Parse<FindSort>(line.Sort, ignoreCase: true);
            Check(!line.Found || line is { Uses: 0, Stack: 1, Value: 0f, Food: 0, Water: 0, Tool: "", Grants: "", Spell: null } && line.Large == family is FindSort.Figurehead or FindSort.ShipEngine or FindSort.ShipCannon && (line.Weapon != null) == (family is FindSort.Blade or FindSort.Spear or FindSort.Club) && (line.Bow != null) == (family == FindSort.Bow) && line.Worn == (family switch { FindSort.Shield => "arm", FindSort.Charm => "charm", FindSort.Hat => "head", FindSort.Top => "body", FindSort.Bottom => "legs", FindSort.Boots => "feet", FindSort.Gloves => "hands", FindSort.Back => "back", _ => "" }),
                $"items.json: {line.Id} is a find, so it must not wear out, stack or have a value, and it must be just what its sort says: a weapon, a bow, something to wear in the right place, a charm, something large for a ship, or nothing else.");
            Check(!line.Toy || line.Found && family == FindSort.Luck, $"items.json: {line.Id} is a toy, so its sort must be luck.");
            Check(!line.Fruit || line.Found, $"items.json: {line.Id} is a strange fruit, so it must be \"found\".");
            Check(line.Dyes == "" || Cloudwall.Shared.Items.Find.PaintNames.Contains(line.Dyes), $"items.json: {line.Id} must dye {string.Join(", ", Cloudwall.Shared.Items.Find.PaintNames)}.");
            Check(line.Value is >= 0f and <= 10_000f && (line.Value == 0f || !line.Large), $"items.json: the value of {line.Id} must be 0 to 10000, and nobody deals in large things.");
            Check(line.Stands == "" || line is { Uses: 0, Holds: 0, Worn: "", Tool: "", Food: 0, Water: 0, Weapon: null, Bow: null, Arrow: null, Glide: 0f, Found: false }, $"items.json: {line.Id} stands, so it can't be good for anything else.");
            Check(line.Power is >= 1 and <= 100, $"items.json: the power of {line.Id} must be 1 to 100.");
            Check(uint.TryParse(line.Color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color) && line.Color.Length == 6,
                $"items.json: the color of {line.Id} must look like 8a6240.");
            Check(line.Lies is null || line.Lies.Length == 3 && line.Lies.All(m => m is >= 0.02f and <= 4f), $"items.json: {line.Id} must say with three numbers of 0.02 to 4 m how it lies: across, high and along.");
            Check(!line.Rolls || line.Lies is [var x, var y, var z] && x == y && y == z, $"items.json: {line.Id} rolls, so it must be as wide as it is high and long.");
            var kind = new ItemKind((ushort)kinds.Count, line.Id, line.Name, Grams(line.Kg), line.Stack, line.Uses, color,
                line.Tool == "" ? ToolKind.None : Enum.Parse<ToolKind>(line.Tool, ignoreCase: true), line.Power, line.Large,
                line.Stands switch { "" => null, "bench" => ObjectKind.Bench, "fire" => ObjectKind.Campfire, "cannon" => ObjectKind.Cannon, "boat" or "canoe" or "raft" => ObjectKind.Boat, _ => ObjectKind.Cart },
                line.Food, line.Water, (int)MathF.Round(line.BurnMinutes * 60f), EffectCalled(line.Effect, $"items.json: the effect of {line.Id}"), line.Seasoning,
                line.Worn switch { "head" => WornOn.Head, "body" => WornOn.Body, "arm" => WornOn.Arm, "charm" => WornOn.Charm, "legs" => WornOn.Legs, "feet" => WornOn.Feet, "hands" => WornOn.Hands, "back" => WornOn.Back, _ => WornOn.None }, line.Warmth, line.Shade, line.Holds, line.Weapon, line.Armor, line.Bow, line.Arrow, line.Cures, line.Glide,
                line.Grants == "" ? null : Enum.Parse<Power>(line.Grants, ignoreCase: true), line.Breaks, line.Blast, Spell: line.Snow ? Sim.Snowball.Throw : line.Spell, Orb: line.Snow ? Sim.Snowball.Flies : null, Filters: line.Filters, Dry: line.Dry, Hides: line.Hides, Metal: line.Metal, Value: line.Value, Grapple: line.Grapple, Cook: line.Cook, Vessel: line.Vessel,
                Boat: line.Stands switch { "canoe" => BoatKind.Canoe, "raft" => BoatKind.Raft, _ => BoatKind.Longboat }, Found: line.Found, Fruit: line.Fruit, Family: family, Lies: line.Lies is [var wide, var high, var along] ? new(wide, high, along) : default, Rolls: line.Rolls || family == FindSort.Orb, Toy: line.Toy, Dyes: Cloudwall.Shared.Items.Find.PaintNames.IndexOf(line.Dyes), Rocket: line.Rocket, Flute: line.Flute, Snow: line.Snow);
            Check(_byId.TryAdd(kind.Id, kind), $"items.json: {line.Id} is listed twice.");
            kinds.Add(kind);
        }
        ReadGuns(lines, kinds);
        Items = kinds;
        HasShovels = kinds.Exists(k => k.Tool == ToolKind.Shovel);
        if (file.Gathering is { } g)
            Gathering = new GatherRules(Pair(g.TreeHits, "treeHits"), Pair(g.BoulderHits, "boulderHits"), Pair(g.BoulderStones, "boulderStones"),
                Amount(g.TrunkHitsPerLog, "trunkHitsPerLog"), Amount(g.LogHits, "logHits"), Amount(g.PlanksPerLog, "planksPerLog"),
                Amount(g.BranchesPerTree, "branchesPerTree"), Amount(g.NotchCounts, "notchCounts"), Needed("branch"), Needed("stone"), Needed("plank"), Needed("log"));
        Check(Gathering is not { Log.Large: false }, "items.json: log must be large.");
        Hauling = file.Hauling ?? new HaulRules(8, 5);
        Check(Hauling.CartHolds is >= 1 and <= 50, "rules.json: cartHolds must be 1 to 50.");
        Check(Hauling.BoatHolds is >= 1 and <= 50 && Hauling.CanoeHolds is >= 0 and <= 50 && Hauling.RaftHolds is >= 0 and <= 50, "rules.json: boatHolds must be 1 to 50, canoeHolds and raftHolds 0 to 50.");
        Check(Hauling.SlowPercentEach is >= 0 and <= 50, "rules.json: slowPercentEach must be 0 to 50.");
        Recipes = ReadRecipes(recipes);
        LargeDropHours = file.LargeDropHours;
        (LogDays, StandDays) = (file.LogDays, file.StandDays);
        Check(LogDays is >= 1 and <= 10_000 && StandDays is >= 1 and <= 10_000, "rules.json: logDays and standDays must be 1 to 10000.");
        Check(LargeDropHours is >= 1 and <= 1000, "rules.json: largeDropHours must be 1 to 1000.");
        Building = file.Building ?? new BuildRules(10, 0, 10, 16, new MaterialRules(10, 25, 40), new MaterialRules(7, 45, 60));
        Check(Building is { Wood: not null, Stone: not null }, "rules.json: building needs wood and stone.");
        Check(Building.ClaimReach is >= 0 and <= 50, "rules.json: claimReach must be 0 to 50.");
        Check(Building.StartClear is >= 0 and <= 300, "rules.json: startClear must be 0 to 300.");
        Check(Building.FullRefundMinutes is >= 0 and <= 10_000, "rules.json: fullRefundMinutes must be 0 to 10000.");
        Check(Building.ChestSlots is >= 1 and <= MaxSlots, $"rules.json: chestSlots must be 1 to {MaxSlots}.");
        foreach (var m in new[] { Building.Wood, Building.Stone })
            Check(m is { Up: >= 1 and <= 100, Side: >= 1 and <= 100, Hang: >= 1 and <= 100 }, "rules.json: up, side and hang must be 1 to 100.");
        Ships = file.Ships;
        Check(Ships?.Problem == null, $"rules.json: for ships, {Ships?.Problem}.");
        Living = file.Living is { } living ? ReadLiving(living) : null;
        Weather = file.Weather is { } weather ? ReadWeather(weather) : null;
        Wear = file.Wear is { } wear ? ReadWear(wear) : null;
        Tunnels = file.Tunnels;
        if (Tunnels is { } t)
        {
            Check(t.BlockHits is >= 1 and <= 10_000 && t.VeinHits is >= 1 and <= 10_000, "rules.json: blockHits and veinHits must be 1 to 10000.");
            Check(t.BlockStones is >= 0 and <= MaxStack, $"rules.json: blockStones must be 0 to {MaxStack}.");
            Check(t.MostBlocks is >= 0 and <= 500, "rules.json: mostBlocks must be 0 to 500.");
            Check(t.VeinChance is >= 0f and <= 0.5f, "rules.json: veinChance must be 0 to 0.5.");
            Check(t.VeinStones is >= 1 and <= 100_000, "rules.json: veinStones must be 1 to 100000.");
            Check(t.VeinDays is >= 0.0001f and <= 10_000f && t.IdleDays is >= 0.0001f and <= 10_000f, "rules.json: veinDays and idleDays must be 0.0001 to 10000.");
            Check(t.RichChance is >= 0f and <= 1f, "rules.json: richChance must be 0 to 1.");
            Check(t.RichStones is >= 1 and <= 100_000 && t.RichHits is >= 1 and <= 10_000, "rules.json: richStones must be 1 to 100000 and richHits 1 to 10000.");
            Check(t.RichDays is >= 0.0001f and <= 10_000f, "rules.json: richDays must be 0.0001 to 10000.");
            Check(t.CavesPerKm is >= 0f and <= 20f, "rules.json: cavesPerKm must be 0 to 20.");
            Check(t.CaveFromStart is >= 0 and <= 10_000 && t.CaveApart is >= 150 and <= 10_000, "rules.json: caveFromStart must be 0 to 10000 and caveApart 150 to 10000.");
            Check(t.CaveClear is >= 0 and <= 60, "rules.json: caveClear must be 0 to 60.");
        }
        Combat = file.Combat;
        if (Combat is { } combat)
        {
            Check(combat.FistDamage is >= 0 and <= 1000 && combat.ToolDamage is >= 0 and <= 1000, "rules.json: fistDamage and toolDamage must be 0 to 1000.");
            Check(combat.HealDelay is >= 0f and <= 3600f, "rules.json: healDelay must be 0 to 3600.");
            Check(combat.SafeFall >= 1.5f && combat.DeadlyFall > combat.SafeFall && combat.DeadlyFall <= CombatRules.HighestFall, $"rules.json: safeFall must be at least 1.5, and deadlyFall more than that and at most {(int)CombatRules.HighestFall}.");
            Check(combat.SafeLog is >= 0f and <= 1000f && combat.DeadlyLog > combat.SafeLog, "rules.json: safeLog must be 0 to 1000, and deadlyLog more than that.");
            Check(combat.Peace is >= 0 and <= 10_000, "rules.json: peace must be 0 to 10000.");
        }
        Flyers = file.Flyers;
        Check(Flyers?.Problem == null, $"rules.json: flyers: {Flyers?.Problem}.");
        Islands = file.Islands;
        Check(Islands?.Problem == null, $"rules.json: islands: {Islands?.Problem}.");
        Traits = file.Traits;
        Check(Traits?.Problem == null, $"rules.json: traits: {Traits?.Problem}.");
        Powers = file.Powers;
        Check(Powers?.Problem == null, $"rules.json: powers: {Powers?.Problem}.");
        Gifts = file.Gifts;
        Check(Gifts?.Problem == null, $"rules.json: gifts: {Gifts?.Problem}.");
        Check(Gifts != null || !Items.Any(i => i.Fruit), "rules.json: strange fruits need gifts.");
        Finds = file.Finds;
        Luck = file.Luck;
        Check(Luck?.Problem == null, $"rules.json: luck: {Luck?.Problem}.");
        Check(Luck == null || Items.Any(i => i.Toy), "items.json: with luck there must be a toy to throw.");
        Check(Finds?.Problem == null, $"rules.json: finds: {Finds?.Problem}.");
        if (file.Cannon is { } cannon)
        {
            Cannon = new CannonRules(Named(cannon.Powder, "cannon"), cannon.PowderEach, Named(cannon.Ball, "cannon"), Ticks(cannon.LoadSeconds, "cannon"), cannon.Damage, cannon.Speed, cannon.Turn, cannon.Lowest, cannon.Highest);
            Check(cannon.PowderEach is >= 1 and <= 100 && cannon.Damage is >= 0f and <= 100_000f && cannon.Speed is >= 10f and <= 300f, "rules.json: cannon: powderEach must be 1 to 100, damage 0 to 100000 and speed 10 to 300.");
            Check(cannon.Turn is >= 0f and <= 45f && cannon.Lowest is >= -30f and <= 0f && cannon.Highest is >= 0f and <= 60f, "rules.json: cannon: turn must be 0 to 45, lowest -30 to 0 and highest 0 to 60.");
            if (cannon.Ship is { } aim)
            {
                Check(aim.Turn is >= 0f and <= 45f && aim.Lowest is >= -30f and <= 0f && aim.Highest is >= 0f and <= 60f, "rules.json: cannon: ship: turn must be 0 to 45, lowest -30 to 0 and highest 0 to 60.");
                ShipCannon = Cannon with { Turn = aim.Turn, Lowest = aim.Lowest, Highest = aim.Highest };
            }
        }
        if (file.Ballista is { } ballista)
        {
            var bolt = Named(ballista.Bolt, "ballista");
            Ballista = new BallistaRules(new CannonRules(bolt, 0, bolt, Ticks(ballista.LoadSeconds, "ballista"), ballista.Damage, ballista.Speed, ballista.Turn, ballista.Lowest, ballista.Highest),
                ballista.Rope, ballista.Reel, Ticks(ballista.CutSeconds, "ballista"), ballista.Stab, ballista.Drag);
            Check(ballista.Stab is >= 0f and <= 1000f && ballista.Drag is >= 2f and <= 30f, "rules.json: ballista: stab must be 0 to 1000 and drag 2 to 30.");
            Check(ballista.Damage is >= 0f and <= 100_000f && ballista.Speed is >= 10f and <= 300f && ballista.Rope is >= 10f and <= 150f && ballista.Reel is >= 0.5f and <= 10f,
                "rules.json: ballista: damage must be 0 to 100000, speed 10 to 300, rope 10 to 150 and reel 0.5 to 10.");
            Check(ballista.Turn is >= 0f and <= 45f && ballista.Lowest is >= -30f and <= 0f && ballista.Highest is >= 0f and <= 60f, "rules.json: ballista: turn must be 0 to 45, lowest -30 to 0 and highest 0 to 60.");
        }
        Pieces = ReadPieces(pieces);
        // Making something never makes a pack heavier, or much of it could not be carried at all.
        _packed = [.. Items.Select(i => i.Large || i.Found || i.Stands == null && PieceOf(i) == null || RecipeFor(i) is not { } recipe ? i.Grams : Math.Min(i.Grams, recipe.Needs.Sum(n => n.Kind.Grams * n.Count) / recipe.Count))];
        Raiding = file.Raiding;
        Check(Raiding?.Problem == null, $"rules.json: raiding: {Raiding?.Problem}.");
        Minerals = file.Minerals is { } minerals ? ReadMinerals(minerals) : null;
        Clans = file.Clans;
        Check(Clans?.Problem == null, $"rules.json: clans: {Clans?.Problem}.");
        Voice = file.Voice;
        Check(Voice?.Problem == null, $"rules.json: voice: {Voice?.Problem}.");
        Treasure = file.Treasure is { } treasure ? new TreasureRules(ReadLoot(treasure.Ruins, "ruins"), ReadLoot(treasure.Vault, "vault"), ReadLoot(treasure.Essences, "essences"),
            ReadLoot(treasure.FarRuins, "farRuins"), ReadLoot(treasure.FarVault, "farVault")) : null;
        Sleep = file.Sleep;
        if (Sleep is { } sleep)
        {
            Check(Combat != null, "rules.json: sleep needs combat.");
            Check(sleep.SleepDays is >= 0.0001f and <= 10_000f, "rules.json: sleepDays must be 0.0001 to 10000.");
            Check(sleep.SleeperLoses is >= 0f and <= 1f, "rules.json: sleeperLoses must be 0 to 1.");
            Check(sleep.BedMinutes is >= 0f and <= 10_000f, "rules.json: bedMinutes must be 0 to 10000.");
        }
        Wild = file.Wild is { } wild ? ReadWild(wild) : null;
        Fires = file.Fires;
        if (Fires is { } fires)
        {
            Check(fires.MostMinutes is >= 0.05f and <= 10_000f, "rules.json: mostMinutes must be 0.05 to 10000.");
            Check(fires.StartMinutes >= 0f && fires.StartMinutes <= fires.MostMinutes, "rules.json: startMinutes must be 0 to mostMinutes.");
            Check(fires.Warmth is >= 0f and <= 10f, "rules.json: warmth must be 0 to 10.");
            Check(fires.Reach is >= 1f and <= 30f, "rules.json: reach must be 1 to 30.");
        }
        Animals = file.Animals is { } animals ? ReadAnimals(animals) : null;
        Trade = file.Trade is { } trade ? ReadTrade(trade) : null;
        Bandits = file.Bandits is { } bandits ? ReadBandits(bandits) : null;
        Fishing = file.Fishing is { } fishing ? ReadFishing(fishing) : null;
        Farming = file.Farming is { } farming ? ReadFarming(farming) : null;
        Forest = file.Forest is { } forest ? ReadForest(forest) : null;
        Cooking = file.Cooking is { } cooking ? ReadCooking(cooking) : null;
    }

    private static Effect EffectCalled(string? name, string where)
    {
        if (name == "")
            return Effect.None;
        Check(name is "warming" or "cooling" or "tireless" or "healing" or "breathing", $"{where} must be warming, cooling, tireless, healing or breathing.");
        return Enum.Parse<Effect>(name, ignoreCase: true);
    }

    private CookRules ReadCooking(CookLine c)
    {
        var makes = Find(c.Makes ?? "");
        Check(makes is { Large: false, Uses: 0, Edible: false, BurnSeconds: 0 }, $"rules.json: \"{c.Makes}\" can't be what cooking makes. It needs an item that is not large, does not wear out, and has no food of its own.");
        Check(Items.All(i => i.Vessel == null || i.Vessel.Most <= makes.Stack * c.PerPortion), "rules.json: a full pot must not make more portions than stack.");
        Check(c.PerPortion is >= 1 and <= 10, "rules.json: perPortion must be 1 to 10.");
        Check(c.MinutesEach is >= 0 and <= 40 && c.MostMinutes is >= 0 and <= 40, "rules.json: minutesEach and mostMinutes must be 0 to 40.");
        Check(c.SipSeconds is >= 1f and <= 3600f, "rules.json: sipSeconds must be 1 to 3600.");
        Check(c.Warms is >= 0f and <= 3f && c.Cools is >= 0f and <= 3f, "rules.json: warms and cools must be 0 to 3.");
        Check(c.Heals is >= 1f and <= 20f, "rules.json: heals must be 1 to 20.");
        Check(c.Strong is >= 0f and <= 1f && c.Sturdy is >= 0f and <= 0.5f && c.Filling is >= 0f and <= 0.6f, "rules.json: strong must be 0 to 1, sturdy 0 to 0.5 and filling 0 to 0.6.");
        Check(c.Queasy is >= 1f and <= 10f, "rules.json: queasy must be 1 to 10.");
        return new CookRules(makes, c.PerPortion, c.MinutesEach, c.MostMinutes, c.SipSeconds, c.Warms, c.Cools, c.Heals, c.Strong, c.Sturdy, c.Filling, c.Queasy);
    }

    private ItemKind? IngredientOf(ushort more) => more > 0 && more <= Items.Count ? Items[more - 1] : null;

    /// <summary>Such as "Splendid trout and root stew". It tells what is in it, but not how much of it, nor what else.</summary>
    public string NameOf(in ItemStack stack)
    {
        if (IngredientOf(stack.Meal.Main)?.Cook is not { } main)
            return KindOf(stack).Name;
        string? side = IngredientOf(stack.Meal.Side)?.Cook?.As;
        string both = side == null ? main.As : $"{main.As} and {side}", with = side == null ? main.As : $"{main.As} with {side}";
        string name = stack.Meal.Style switch
        {
            Style.Fried => $"fried {with}",
            Style.Baked => $"baked {with}",
            Style.Roasted => $"roasted {with}",
            _ when main.Sort == FoodSort.Grain => side == null ? "porridge" : $"{side} porridge",
            Style.Soup when main.Sort == FoodSort.Herb => $"{both} tea",
            Style.Soup => $"{both} soup",
            _ when main.Sort == FoodSort.Fruit => $"stewed {with}",
            _ => $"{both} stew",
        };
        name = stack.Meal.Grade switch { Grade.Ruined => "ruined ", Grade.Poor => "poor ", Grade.Good => "tasty ", Grade.Splendid => "splendid ", Grade.Perfect => "perfect ", _ => "" } + name;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>Its own color, or a mix of those of the ingredients for a meal.</summary>
    public uint ColorOf(in ItemStack stack)
    {
        if (IngredientOf(stack.Meal.Main) is not { } main)
            return Items[stack.Item].Color;
        uint side = (IngredientOf(stack.Meal.Side) ?? main).Color, mixed = 0;
        float dark = stack.Meal.Grade switch { Grade.Ruined => 0.3f, Grade.Poor => 0.65f, _ => 1f };
        for (int shift = 0; shift < 24; shift += 8)
            mixed |= (uint)Math.Clamp((((main.Color >> shift) & 255) * 0.5f + ((side >> shift) & 255) * 0.25f + ((0xB07A48u >> shift) & 255) * 0.25f) * dark, 0f, 255f) << shift;
        return mixed;
    }

    /// <summary>What something is like, with whatever is better about it if it is a relic. Compare kinds by their index, as relics differ from the rest of their kind.</summary>
    public ItemKind KindOf(in ItemStack stack) => stack.Find.Made && Finds is { } strengths ? KindOf(stack.Item, stack.Find, strengths) : stack.Traits == Trait.None || Traits is not { } rules ? Items[stack.Item]
        : _relics.GetOrAdd((stack.Item, stack.Traits), key => rules.Improve(Items[key.Item], key.Traits));

    private ItemKind KindOf(ushort item, in Find find, FindRules rules)
    {
        if (_finds.TryGetValue((item, find), out var known))
            return known;
        if (_finds.Count >= MostFinds)
            _finds.Clear();
        return _finds[(item, find)] = find.Improve(Items[item], rules);
    }

    /// <summary>What eating one gives, raw or cooked.</summary>
    public Meal FoodOf(in ItemStack stack)
    {
        if (stack.Empty || stack.Meal != default)
            return stack.Meal;
        var kind = Items[stack.Item];
        return kind.Holds == 0 ? new Meal((byte)kind.Food, (byte)kind.Water) : stack.Wear < kind.Holds ? new Meal(0, (byte)(Living?.DrinkGives ?? 0)) : default;
    }

    /// <summary>Some of an item as it is when it was just made. What holds water is empty then.</summary>
    public static ItemStack New(ItemKind kind, int count) => new(kind.Index, (ushort)count, (ushort)kind.Holds);

    private static Dictionary<Biome, float> PerRegion(Dictionary<string, float> given, string what, float most)
    {
        var all = new Dictionary<Biome, float>();
        foreach (var (region, value) in given)
        {
            Check(Enum.TryParse<Biome>(region, ignoreCase: true, out var biome) && biome != Biome.Void && Enum.IsDefined(biome) && char.IsAsciiLetter(region[0]),
                $"rules.json: there is no region called \"{region}\".");
            Check(value >= 0f && value <= most, $"rules.json: {what} from 0 to {most}.");
            all[biome] = value;
        }
        return all;
    }

    private AnimalRules ReadAnimals(AnimalLine a)
    {
        Check(a.ReturnMinutes is >= 0.05f and <= 100_000f, "rules.json: returnMinutes must be 0.05 to 100000.");
        Check(a.Kinds != null, "rules.json: the kinds of animals are empty.");
        var kinds = new List<CreatureRules>();
        foreach (var (name, line) in a.Kinds)
        {
            Check(Enum.TryParse<CreatureKind>(name, ignoreCase: true, out var kind) && (kind < CreatureKind.Trader || kind > CreatureKind.Villager) && char.IsAsciiLetter(name[0]), $"rules.json: there is no animal called \"{name}\".");
            bool fierce = kind is > CreatureKind.Fowl and not CreatureKind.Horse;
            Check(line?.Attack != null == fierce, $"rules.json: {name} {(fierce ? "needs an" : "can't have an")} attack.");
            Check(line!.Tame != null == (kind == CreatureKind.Horse), $"rules.json: {name} {(kind == CreatureKind.Horse ? "needs" : "can't have")} tame.");
            Check(line.Tame is null or { Eats.Length: > 0, Meals: >= 1 and <= 100, Seconds: >= 0f and <= 600f }, $"rules.json: {name} must eat something, 1 to 100 times, and chew for 0 to 600 seconds.");
            var eats = (line.Tame?.Eats ?? []).Select(id => Find(id ?? "")).ToList();
            Check(eats.All(e => e is { Large: false, Uses: 0, Holds: 0 }), $"rules.json: {name} can only eat things that there are in items.json, and that aren't large, worn out or refilled.");
            Check(line!.Attack is null or { Damage: >= 1 and <= 1000, Reach: >= 0.5f and <= 5f, Ready: >= 0.2f and <= 5f, Rest: >= 0.1f and <= 10f, Chase: >= 5f and <= 150f, AtNight: >= 0.1f and <= 5f,
                Poison: >= 0 and <= 1000, PackLeast: >= 1, PackMost: >= 1 and <= 8, OnlyAtNight: >= 0f and <= 1f, InCaves: >= 0 and <= 20 } && !(line.Attack?.PackLeast > line.Attack?.PackMost),
                $"rules.json: something in the attack of {name} is out of range.");
            Check(line.Attack is not { InCaves: > 0 } || kind == CreatureKind.Crawler, $"rules.json: {name} can't live in caves.");
            Check(line is { Gives: not null, Lives: not null }, $"rules.json: something of {name} is empty.");
            Check(line.Health is >= 1 and <= 1000, $"rules.json: the health of {name} must be 1 to 1000.");
            Check(line.Walk is >= 0.1f and <= 20f && line.Flee is >= 0.1f and <= 20f, $"rules.json: {name} must walk and flee at 0.1 to 20 meters a second.");
            Check(line.Alarm is >= 0f and <= 40f, $"rules.json: the alarm of {name} must be 0 to 40.");
            kinds.Add(new CreatureRules(kind, line.Health, line.Walk, line.Flee, line.Alarm, ReadGives(line.Gives, name), PerRegion(line.Lives, $"{name} must live", 20f), line.Attack, line.Tame is { } tame ? new TameRules([.. eats.Select(e => e!)], tame.Meals, tame.Seconds) : null));
        }
        Check(a.Danger is null or { From: >= 0f and <= 100_000f, More: >= 0f and <= 5f, Stronger: >= 0f and <= DangerRules.MostStronger } && !(a.Danger?.To <= a.Danger?.From),
            $"rules.json: danger needs from to be 0 to 100000, to to be more than that, more to be 0 to 5 and stronger 0 to {DangerRules.MostStronger}.");
        return new AnimalRules(a.ReturnMinutes, kinds, a.Danger);
    }

    private List<(ItemKind, int)> ReadGives(Dictionary<string, int> lines, string name)
    {
        var gives = new List<(ItemKind, int)>();
        foreach (var (id, count) in lines)
        {
            var item = Find(id);
            Check(item is { Large: false }, $"rules.json: there is no item called \"{id}\" that {name} could give.");
            Check(count >= 1 && count <= item.Stack, $"rules.json: {name} must give 1 to {item.Stack} of {id}.");
            gives.Add((item, count));
        }
        return gives;
    }

    private BanditRules ReadBandits(BanditsLine b)
    {
        const string section = "bandits", where = "rules.json: " + section;
        Check(Animals != null, $"{where} need animals.");
        Check(b is { Bandit: not null, Archer: not null, Chief: not null, Camps: { Sizes: not null, Loot: not null }, Ambushes.Crews: not null, Events.Robbers: not null }, $"{where}: something is empty.");
        CreatureRules Who(CreatureKind kind, BanditLine line)
        {
            Check(line is { Attack: not null, Gives: not null }, $"{where}: {kind} needs gives and an attack.");
            Check(line.Health is >= 1 and <= 1000 && line.Walk is >= 0.1f and <= 20f && line.Flee is >= 0.1f and <= 20f && line.Alarm is >= 0f and <= 60f,
                $"{where}: {kind} needs a health of 1 to 1000 and an alarm of 0 to 60, and must walk and flee at 0.1 to 20 meters a second.");
            Check(line.Attack is { Damage: >= 1 and <= 1000, Reach: >= 0.5f and <= 5f, Ready: >= 0.2f and <= 5f, Rest: >= 0.1f and <= 10f, Chase: >= 5f and <= 150f, AtNight: >= 0.1f and <= 5f, Poison: 0, PackLeast: 1, PackMost: 1, InCaves: 0, FearsFire: false },
                $"{where}: something in the attack of {kind} is out of range.");
            Check(kind == CreatureKind.Archer ? line.Attack.Range is >= 5f and <= 100f : line.Attack.Range == 0f, $"{where}: an archer needs a range of 5 to 100, and nobody else can have one.");
            return new CreatureRules(kind, line.Health, line.Walk, line.Flee, line.Alarm, ReadGives(line.Gives, $"{kind}"), new Dictionary<Biome, float>(), line.Attack);
        }
        void Some(Crew? crew, string of) => Check(crew is { Bandits: >= 0, Archers: >= 0, Chiefs: >= 0 } && (long)crew.Bandits + crew.Archers + crew.Chiefs is >= 1 and <= BanditRules.MostTogether,
            $"{where}: {of} must be 1 to {BanditRules.MostTogether} people.");
        var (c, a, e) = (b.Camps, b.Ambushes, b.Events);
        Check(c.ReturnMinutes is >= 0.01f and <= 100_000f && a.ReturnMinutes is >= 0.01f and <= 100_000f, $"{where}: returnMinutes must be 0.01 to 100000.");
        Check(c.Sizes.Length == 3 && c.Loot.Length == 3, $"{where}: camps need 3 sizes and loot for each.");
        foreach (var size in c.Sizes)
            Some(size, "each size of a camp");
        Check(a.Count is >= 0 and <= 200 && a.FromStart is >= 0f and <= 100_000f && a.Notice is >= 1f and <= 60f && a.Crews.Length >= 1, $"{where}: ambushes: count must be 0 to 200, fromStart 0 to 100000 and notice 1 to 60, and there must be crews.");
        foreach (var crew in a.Crews)
            Some(crew, "each ambush");
        Some(e.Robbers, "the robbers");
        Check(e.EveryMinutes is >= 0.01f and <= 100_000f && e.LastsMinutes is >= 0.01f and <= 1000f, $"{where}: events: everyMinutes must be 0.01 to 100000 and lastsMinutes 0.01 to 1000.");
        Check(e.From is >= 60f && e.To >= e.From && e.To <= 5000f && e.Heard >= e.To && e.Heard <= 100_000f, $"{where}: events: from must be at least 60, to at least that and at most 5000, and heard at least to.");
        Check(e.FallSeconds is >= 0f and <= 600f && e.BeastStrength is >= 1f and <= 1f + DangerRules.MostStronger, $"{where}: events: fallSeconds must be 0 to 600 and beastStrength 1 to {1f + DangerRules.MostStronger}.");
        PirateRules? pirates = null;
        if (b.Pirates is { } p)
        {
            Check(p.Each is >= 1 and <= 1000 && p.CalmMinutes is >= 0f and <= 10_000f && p.ReturnMinutes is >= 0f and <= 10_000f && p.Worth is >= 0f and <= 1e6f, $"{where}: pirates: each must be 1 to 1000, calmMinutes and returnMinutes 0 to 10000, and worth 0 to 1000000.");
            Check(p.Sees is >= 50f and <= 700f && p.Range is >= 20f and <= 100f && p.ChaseMinutes is >= 0.1f and <= 100f && p.LoadSeconds is >= 1f and <= 600f, $"{where}: pirates: sees must be 50 to 700, range 20 to 100, chaseMinutes 0.1 to 100 and loadSeconds 1 to 600.");
            Check(p.Miss is >= 0f and <= 20f && p.Strength is >= 1f and <= 1f + DangerRules.MostStronger, $"{where}: pirates: miss must be 0 to 20, and strength 1 to {1f + DangerRules.MostStronger}.");
            Some(p.Crew, "the crew of a pirate ship");
            Check(p.Crew.Bandits + p.Crew.Archers + p.Crew.Chiefs <= PirateRules.MostCrew, $"{where}: pirates: there is only room for {PirateRules.MostCrew} on a ship.");
            Some(p.Hideout, "the pirates in a hideout");
            pirates = new PirateRules(p.Each, p.CalmMinutes, p.ReturnMinutes, p.Worth, p.Sees, p.ChaseMinutes, p.Range, p.LoadSeconds, p.Miss, p.Strength,
                p.Crew, ReadLoot(p.Loot, "pirates: loot", section), p.Hideout, ReadLoot(p.HideoutLoot, "pirates: hideoutLoot", section));
        }
        return new BanditRules(Who(CreatureKind.Bandit, b.Bandit), Who(CreatureKind.Archer, b.Archer), Who(CreatureKind.Chief, b.Chief),
            new CampRules(c.ReturnMinutes, c.Sizes, [.. c.Loot.Select((l, i) => ReadLoot(l, $"camps: loot {i + 1}", section))]),
            new AmbushRules(a.Count, a.ReturnMinutes, a.FromStart, a.Notice, a.Crews),
            new HappeningRules(e.EveryMinutes, e.LastsMinutes, e.From, e.To, e.Heard, e.FallSeconds, e.BeastStrength, e.Robbers, ReadLoot(e.Star, "events: star", section), ReadLoot(e.Beast, "events: beast", section), ReadLoot(e.Robbed, "events: robbed", section)), pirates);
    }

    private TradeRules ReadTrade(TradeLine t)
    {
        const string where = "rules.json: trade";
        Check(t is { Coin: not null, Stock: not null, Trader: not null, Guard: not null, Mule: not null, Jobs: { Bring: not null, Hunt: not null } }, $"{where}: something is empty.");
        Check(t.Parties is >= 0 and <= TradeRules.MostParties, $"{where}: parties must be 0 to {TradeRules.MostParties}.");
        Check(t.ReturnMinutes is >= 0.01f and <= 100_000f && t.HaltMinutes is >= 0.01f and <= 1000f && t.GrudgeMinutes is >= 0f and <= 100_000f, $"{where}: returnMinutes must be 0.01 to 100000, haltMinutes 0.01 to 1000 and grudgeMinutes 0 to 100000.");
        Check(t.Purse is >= 0 and <= 100_000, $"{where}: purse must be 0 to 100000.");
        // Otherwise someone could buy from one and sell to the next for more, over and over.
        Check(t.BuysFor is > 0f and <= 1f && t.WantedFor >= 1f && t.BuysFor * t.WantedFor <= 1f, $"{where}: buysFor must be more than 0, and times wantedFor at most 1.");
        Check(t.RelicFor is >= 1f and <= 100f && t.Wants is >= 0 and <= 20, $"{where}: relicFor must be 1 to 100 and wants 0 to 20.");
        var stock = new List<StockLine>();
        foreach (var line in t.Stock)
        {
            Check(line?.Item != null && Find(line.Item) is { Large: false, Value: > 0f }, $"{where}: stock: \"{line?.Item}\" is not in items.json, or has no value.");
            Check(line!.Least >= 1 && line.Most >= line.Least && line.Most <= MaxStack && line.Chance is > 0f and <= 1f, $"{where}: stock: least and most of {line.Item} must be 1 to {MaxStack}, and its chance more than 0 and at most 1.");
            var by = new List<TradeTheme>();
            foreach (string name in line.By ?? [])
            {
                Check(Enum.TryParse<TradeTheme>(name, ignoreCase: true, out var theme) && Enum.IsDefined(theme), $"{where}: stock: nobody sells \"{name}\".");
                by.Add(theme);
            }
            stock.Add(new StockLine(Find(line.Item)!, line.Least, line.Most, line.Chance, by));
        }
        CreatureRules Who(CreatureKind kind, TravellerLine line)
        {
            Check(line.Health is >= 1 and <= 1000 && line.Walk is >= 0.1f and <= 5f && line.Flee is >= 0.1f and <= 20f, $"{where}: {kind} needs a health of 1 to 1000, and must walk at 0.1 to 5 and flee at 0.1 to 20 meters a second.");
            Check(line.Attack != null == (kind == CreatureKind.Guard), $"{where}: only the guard must have an attack.");
            Check(line.Attack is null or { Damage: >= 1 and <= 1000, Reach: >= 0.5f and <= 5f, Ready: >= 0.2f and <= 5f, Rest: >= 0.1f and <= 10f, Chase: >= 5f and <= 150f, Poison: 0, PackMost: 1, InCaves: 0 }, $"{where}: something in the attack of the guard is out of range.");
            return new CreatureRules(kind, line.Health, line.Walk, line.Flee, 0f, [], new Dictionary<Biome, float>(), line.Attack);
        }
        var j = t.Jobs;
        Check(j.Offers is >= 0 and <= 10 && j.AtOnce is >= 1 and <= 20, $"{where}: jobs: offers must be 0 to 10 and atOnce 1 to 20.");
        Check(j.ScoutPay is >= 1 and <= 10_000 && j.ScoutPerKm is >= 0f and <= 1000f && j.ScoutFrom is >= 100f and <= 100_000f, $"{where}: jobs: scoutPay must be 1 to 10000, scoutPerKm 0 to 1000 and scoutFrom 100 to 100000.");
        var bring = new List<(ItemKind, int, int)>();
        foreach (var line in j.Bring)
        {
            Check(line?.Item != null && Find(line.Item) is { Large: false, Uses: 0, Holds: 0 }, $"{where}: jobs: \"{line?.Item}\" is not in items.json, or is large or wears out.");
            Check(line!.Count is >= 1 and <= MaxStack && line.Pay is >= 1 and <= 10_000, $"{where}: jobs: count of {line.Item} must be 1 to {MaxStack} and pay 1 to 10000.");
            Check(!stock.Exists(s => s.Item.Id == line.Item), $"{where}: jobs: {line.Item} can't be asked for, because traders sell it.");
            // Nobody comes with an empty pack, so there has to be room for more than the goods.
            Check((long)Find(line.Item)!.Grams * line.Count * 3 <= Pack.MaxGrams * 2L, $"{where}: jobs: {line.Count} {line.Item} weigh more than two thirds of what anyone can carry.");
            bring.Add((Find(line.Item)!, line.Count, line.Pay));
        }
        var hunt = new List<(CreatureKind, int, int)>();
        foreach (var line in j.Hunt)
        {
            Check(line?.Animal != null && Enum.TryParse<CreatureKind>(line.Animal, ignoreCase: true, out var kind) && Animals?.Kinds.Any(k => k.Kind == kind) == true, $"{where}: jobs: there is no animal called \"{line?.Animal}\".");
            Check(line!.Count is >= 1 and <= 1000 && line.Pay is >= 1 and <= 10_000, $"{where}: jobs: count of {line.Animal} must be 1 to 1000 and pay 1 to 10000.");
            hunt.Add((Enum.Parse<CreatureKind>(line.Animal, ignoreCase: true), line.Count, line.Pay));
        }
        return new TradeRules(Named(t.Coin, where), t.Parties, t.ReturnMinutes, t.HaltMinutes, t.Purse, t.BuysFor, t.WantedFor, t.RelicFor, t.GrudgeMinutes, t.Wants, stock,
            Who(CreatureKind.Trader, t.Trader), Who(CreatureKind.Guard, t.Guard), Who(CreatureKind.Mule, t.Mule), new JobRules(j.Offers, j.AtOnce, bring, hunt, j.ScoutPay, j.ScoutPerKm, j.ScoutFrom));
    }

    private FishRules ReadFishing(FishLine f)
    {
        Check(f.ShortestWait is >= 0.1f and <= 3600f && f.LongestWait >= f.ShortestWait && f.LongestWait <= 3600f, "rules.json: shortestWait must be 0.1 to 3600, and longestWait no less than that.");
        Check(f.BiteSeconds is >= 0.2f and <= 60f, "rules.json: biteSeconds must be 0.2 to 60.");
        Check(f.Catches != null, "rules.json: catches is empty.");
        var all = new List<Catch>();
        foreach (var line in f.Catches)
        {
            Check(line is { Item: not null, In: not null, At: not null }, "rules.json: something in catches is empty.");
            var item = Find(line.Item);
            Check(item is { Large: false }, $"rules.json: there is no item called \"{line.Item}\" that could be caught.");
            Check(line.In is "" or "river" or "lake", $"rules.json: {line.Item} can be caught in a river or lake, but not in \"{line.In}\".");
            Check(line.At is "" or "night", $"rules.json: {line.Item} can be caught at night or, if left out, always, but not at \"{line.At}\".");
            Check(line.Chance is > 0f and <= 1000f, $"rules.json: the chance of {line.Item} must be more than 0, up to 1000.");
            all.Add(new Catch(item, line.In switch { "river" => Waters.River, "lake" => Waters.Lake, _ => Waters.Any }, line.At != "", line.Chance));
        }
        var rules = new FishRules(f.ShortestWait, f.LongestWait, f.BiteSeconds, all);
        Check(rules.Pick(river: true, night: false, 0f) != null && rules.Pick(river: false, night: false, 0f) != null, "rules.json: something must bite by day, in rivers and in lakes.");
        return rules;
    }

    private FarmRules ReadFarming(FarmLine f)
    {
        Check(f.GrowMinutes is >= 0.05f and <= 100_000f, "rules.json: growMinutes must be 0.05 to 100000.");
        Check(f.KeepHours is >= 0.001f and <= 10_000f, "rules.json: keepHours must be 0.001 to 10000.");
        Check(f.MostEach is >= 1 and <= 10_000, "rules.json: mostEach must be 1 to 10000.");
        Check(f.Crops != null, "rules.json: crops is empty.");
        var all = new List<CropRules>();
        foreach (var (id, line) in f.Crops)
        {
            Check(line is { Soil: not null }, $"rules.json: something of {id} is empty.");
            var item = Find(id);
            Check(item != null && Wild?.Plants.Any(p => p.Item == item) == true, $"rules.json: \"{id}\" can't be planted, because no wild plant gives it.");
            Check(line.Gives >= 1 && line.Gives <= item.Stack, $"rules.json: {id} must give 1 to {item.Stack}.");
            all.Add(new CropRules(item, Wild.Plants.First(p => p.Item == item).Kind, line.Gives,
                PerRegion(line.Soil.Distinct().ToDictionary(region => region ?? "", _ => 1f), "", 1f).Keys.ToHashSet()));
        }
        return new FarmRules(f.GrowMinutes, f.KeepHours, f.MostEach, all);
    }

    private ForestRules ReadForest(ForestLine f)
    {
        foreach (var (name, hours) in new[] { ("growHours", f.GrowHours), ("spreadHours", f.SpreadHours), ("findsHours", f.FindsHours), ("startFindsHours", f.StartFindsHours) })
            Check(hours is >= 0.001f and <= 100_000f, $"rules.json: {name} must be 0.001 to 100000.");
        Check(f.SpreadMeters is >= 1f and <= 60f, "rules.json: spreadMeters must be 1 to 60.");
        Check(f.SeedsPerTree is >= 0 and <= 20, "rules.json: seedsPerTree must be 0 to 20.");
        Check(f.Seeds != null, "rules.json: seeds is empty.");
        var all = new List<SeedRules>();
        foreach (var (id, line) in f.Seeds)
        {
            Check(line is { Soil: not null }, $"rules.json: something of {id} is empty.");
            var item = Find(id);
            Check(item is { Large: false } && f.SeedsPerTree <= item.Stack && Farming?.Of(item) == null, $"rules.json: \"{id}\" can't be a seed. It needs an item that is not large, is not a crop, and stacks.");
            Check(line.Tree is "broadleaf" or "pine", $"rules.json: {id} must grow into a broadleaf or a pine.");
            var tree = Enum.Parse<PropKind>(line.Tree, ignoreCase: true);
            Check(all.TrueForAll(s => s.Tree != tree), $"rules.json: two seeds grow into a {line.Tree}.");
            all.Add(new SeedRules(item, tree, PerRegion(line.Soil.Distinct().ToDictionary(region => region ?? "", _ => 1f), "", 1f).Keys.ToHashSet()));
        }
        return new ForestRules(f.GrowHours, f.SpreadHours, f.SpreadMeters, f.SeedsPerTree, f.FindsHours, f.StartFindsHours, all);
    }

    private WildRules ReadWild(WildLine w)
    {
        Check(w.RegrowMinutes is >= 0.05f and <= 100_000f, "rules.json: regrowMinutes must be 0.05 to 100000.");
        Check(w.Plants != null, "rules.json: plants is empty.");
        var plants = new List<WildPlant>();
        foreach (var (name, line) in w.Plants)
        {
            Check(name is "berries" or "mushroom" or "root" or "herb" or "grain" or "reed" or "lotus" or "fruit", $"rules.json: plants can be berries, mushroom, root, herb, grain, reed, lotus or fruit, but not \"{name}\".");
            Check(line is { Item: not null, Grows: not null }, $"rules.json: something of {name} is empty.");
            var item = Find(line.Item);
            Check(item is { Large: false }, $"rules.json: there is no item called \"{line.Item}\" that {name} could give.");
            Check(line.Count >= 1 && line.Count <= item.Stack, $"rules.json: the count of {name} must be 1 to {item.Stack}.");
            plants.Add(new WildPlant(Enum.Parse<PropKind>(name, ignoreCase: true), item, line.Count, PerRegion(line.Grows, $"{name} must grow with a chance", 1f)));
        }
        return new WildRules(w.RegrowMinutes, plants);
    }

    /// <summary>What someone gets for picking up something that lies or grows somewhere, or null.</summary>
    public ItemStack? YieldOf(PropKind kind) => kind switch
    {
        PropKind.Branch => Gathering is { } g ? new ItemStack(g.Branch.Index, 1) : null,
        PropKind.Stone => Gathering is { } g ? new ItemStack(g.Stone.Index, 1) : null,
        _ => Wild?.Plants.FirstOrDefault(p => p.Kind == kind) is { } plant ? new ItemStack(plant.Item.Index, (ushort)plant.Count) : null,
    };

    private static LivingRules ReadLiving(LivingLine l)
    {
        Check(l.DayMinutes is >= 1 and <= 1440, "rules.json: dayMinutes must be 1 to 1440.");
        foreach (var (name, minutes) in new[]
        {
            ("foodMinutes", l.FoodMinutes), ("waterMinutes", l.WaterMinutes), ("starveMinutes", l.StarveMinutes), ("healMinutes", l.HealMinutes),
            ("exposeMinutes", l.ExposeMinutes), ("recoverMinutes", l.RecoverMinutes), ("exposedMinutes", l.ExposedMinutes),
        })
            Check(minutes is >= 0.05f and <= 100_000f, $"rules.json: {name} must be 0.05 to 100000.");
        Check(l.DrinkGives is >= 1 and <= 100, "rules.json: drinkGives must be 1 to 100.");
        Check(l.WetChill is >= 0f and <= 3f, "rules.json: wetChill must be 0 to 3.");
        Check(l.WetSeconds is >= 0 and <= 3600, "rules.json: wetSeconds must be 0 to 3600.");
        Check(l.Shelter is >= 0f and <= 1f, "rules.json: shelter must be 0 to 1.");
        Check(l.Climate != null, "rules.json: climate is empty.");
        var climate = new Dictionary<Biome, RegionClimate>();
        foreach (var biome in Enum.GetValues<Biome>())
        {
            if (biome == Biome.Void)
                continue;
            string name = biome.ToString().ToLowerInvariant();
            Check(l.Climate.Remove(name, out var region) && region is { Day: >= -3f and <= 3f, Night: >= -3f and <= 3f },
                $"rules.json: climate needs {name}, with day and night from -3 to 3.");
            climate[biome] = region;
        }
        Check(l.Climate.Count == 0, $"rules.json: there is no region called \"{l.Climate.Keys.FirstOrDefault()}\".");
        return new LivingRules(l.DayMinutes, l.FoodMinutes, l.WaterMinutes, l.StarveMinutes, l.HealMinutes, l.ExposeMinutes, l.RecoverMinutes,
            l.ExposedMinutes, l.DrinkGives, climate, l.WetChill, l.WetSeconds, l.Shelter);
    }

    private static WearRules ReadWear(WearLine w)
    {
        foreach (var (name, days) in new[] { ("woodDays", w.WoodDays), ("stoneDays", w.StoneDays), ("bareDays", w.BareDays) })
            Check(days is >= 0.0001f and <= 100_000f, $"rules.json: {name} must be 0.0001 to 100000.");
        Check(w.Roofed is >= 1f and <= 1000f, "rules.json: roofed must be 1 to 1000.");
        Check(w.MendShare is >= 0.01f and <= 1f, "rules.json: mendShare must be 0.01 to 1.");
        Check(w.SmallBase is >= 1 and <= 100_000, "rules.json: smallBase must be 1 to 100000.");
        Check(w.Harsh != null, "rules.json: harsh is empty.");
        var harsh = PerRegion(w.Harsh, "harsh takes numbers", 100f);
        Check(harsh.Values.All(times => times >= 0.01f), "rules.json: harsh takes numbers from 0.01.");
        return new WearRules(w.WoodDays, w.StoneDays, w.Roofed, w.BareDays, w.MendShare, w.SmallBase, harsh);
    }

    private static WeatherRules ReadWeather(WeatherLine w)
    {
        Check(w.ShortestMinutes is >= 0.05f and <= 10_000f, "rules.json: shortestMinutes must be 0.05 to 10000.");
        Check(w.LongestMinutes >= w.ShortestMinutes && w.LongestMinutes <= 10_000f, "rules.json: longestMinutes must be shortestMinutes to 10000.");
        Check(w.WindChill is >= 0f and <= 3f, "rules.json: windChill must be 0 to 3.");
        Check(w.Strong != null, "rules.json: the weather needs \"strong\".");
        var s = w.Strong;
        Check(s.ShortestMinutes is >= 0.05f and <= 10_000f && s.LongestMinutes >= s.ShortestMinutes && s.LongestMinutes <= 10_000f, "rules.json: strong weather must last 0.05 to 10000 minutes.");
        Check(s.FrostChill is >= 0f and <= 5f, "rules.json: frostChill must be 0 to 5.");
        foreach (var (name, harm) in new[] { ("sandHarm", s.SandHarm), ("ashHarm", s.AshHarm), ("boltHarm", s.BoltHarm), ("rockHarm", s.RockHarm) })
            Check(harm is >= 0f and <= 1000f, $"rules.json: {name} must be 0 to 1000.");
        Check(s.BoltSeconds is >= 1f and <= 10_000f && s.RockSeconds is >= 1f and <= 10_000f, "rules.json: boltSeconds and rockSeconds must be 1 to 10000.");
        Check(s.BoltReach is >= 0.5f and <= 10f && s.RockReach is >= 0.5f and <= 10f, "rules.json: boltReach and rockReach must be 0.5 to 10.");
        Check(s.RockGlass is >= 0f and <= 1f, "rules.json: rockGlass must be 0 to 1.");
        Check(w.Regions != null, "rules.json: regions is empty.");
        var regions = new Dictionary<Biome, RegionWeather>();
        foreach (var biome in Enum.GetValues<Biome>())
        {
            if (biome == Biome.Void)
                continue;
            string name = biome.ToString().ToLowerInvariant();
            Check(w.Regions.Remove(name, out var r) && r != null && r.Chances.All(c => c is >= 0f and <= 1000f) && r.Chances.Sum() > 0f, $"rules.json: the weather needs {name}, with chances from 0 to 1000 that aren't all 0.");
            Check(r.Blizzard == 0f || r.Snow, $"rules.json: there can only be a blizzard where there is snow, not in {name}.");
            regions[biome] = r;
        }
        Check(w.Regions.Count == 0, $"rules.json: there is no region called \"{w.Regions.Keys.FirstOrDefault()}\".");
        return new WeatherRules(w.ShortestMinutes, w.LongestMinutes, w.WindChill, w.Strong, regions);
    }

    private MineralRules ReadMinerals(MineralLine m)
    {
        ItemKind Mineral(string id)
        {
            Check(id != null && Find(id) is { Large: false }, $"rules.json: minerals: \"{id}\" must be something in items.json that isn't large.");
            return Find(id!)!;
        }
        static Biome Region(string name)
        {
            Check(Enum.TryParse<Biome>(name, ignoreCase: true, out var region) && Enum.IsDefined(region) && !char.IsAsciiDigit(name[0]), $"rules.json: minerals: there is no region called \"{name}\".");
            return region;
        }
        (ItemKind, float) Vein(CaveLine line)
        {
            Check(line is { Chance: >= 0f and <= 1f }, "rules.json: minerals: the chance must be 0 to 1.");
            return (Mineral(line!.Item), line.Chance);
        }
        Check(m is { Cave: not null, Caves: not null, Boulders: not null }, "rules.json: minerals needs cave, caves and boulders.");
        var boulders = new Dictionary<Biome, IReadOnlyList<(ItemKind, int, int, float)>>();
        foreach (var (name, lines) in m.Boulders)
        {
            Check(lines != null, $"rules.json: minerals: {name} is empty.");
            foreach (var line in lines!)
                Check(line is { Least: >= 1, Chance: >= 0f and <= 1f } && line.Most >= line.Least && line.Most <= MaxStack, $"rules.json: minerals: least and most in {name} must be 1 to {MaxStack}, and the chance 0 to 1.");
            boulders[Region(name)] = [.. lines.Select(l => (Mineral(l.Item), l.Least, l.Most, l.Chance))];
        }
        return new MineralRules(Vein(m.Cave), m.Caves.ToDictionary(c => Region(c.Key), c => Vein(c.Value)), boulders);
    }

    private List<Recipe> ReadRecipes(string text)
    {
        var all = new List<Recipe>();
        foreach (var line in JsonSerializer.Deserialize<RecipeLine[]>(text, Format) ?? throw new InvalidDataException("The recipe list is empty."))
        {
            Check(line is { Makes: not null, Needs: not null, At: not null }, "recipes.json: something is empty.");
            var makes = Find(line.Makes);
            Check(makes != null, $"recipes.json: there is no item called \"{line.Makes}\".");
            Check(line.At is "hand" or "bench" or "fire", $"recipes.json: {line.Makes} must be made at hand, bench or fire.");
            Check(line.Count is >= 1 and <= MaxStack && (!makes.Large || line.Count == 1), $"recipes.json: the count of {line.Makes} must be 1 to {MaxStack}, and 1 if it is large.");
            Check(line.Seconds is > 0 and <= 600, $"recipes.json: {line.Makes} must take up to 600 seconds.");
            Check(line.Needs.Count is >= 1 and <= 8, $"recipes.json: {line.Makes} needs 1 to 8 materials.");
            var needs = new List<(ItemKind, int)>();
            foreach (var (id, count) in line.Needs)
            {
                var need = Find(id);
                Check(need != null, $"recipes.json: there is no item called \"{id}\".");
                Check(need.Uses == 0 && need.Stands == null, $"recipes.json: {id} can't be used up to make something.");
                Check(!need.Large || line.At == "bench", $"recipes.json: {id} is large, so {line.Makes} must be made at a bench.");
                Check(count is >= 1 and <= MaxStack, $"recipes.json: {line.Makes} must need 1 to {MaxStack} of {id}.");
                needs.Add((need, count));
            }
            all.Add(new Recipe((ushort)all.Count, makes, line.Count, needs, Math.Max(1, (int)(line.Seconds * SimConfig.TickRate)), line.At == "bench", line.At == "fire"));
        }
        return all;
    }

    private List<PieceKind> ReadPieces(string text)
    {
        var all = new List<PieceKind>();
        foreach (var line in JsonSerializer.Deserialize<PieceLine[]>(text, Format) ?? throw new InvalidDataException("The piece list is empty."))
        {
            Check(line is { Item: not null, Shape: not null, Material: not null }, "pieces.json: something is empty.");
            var item = Find(line.Item);
            Check(item != null, $"pieces.json: there is no item called \"{line.Item}\".");
            Check(item is { Stands: null } && item != Gathering?.Log, $"pieces.json: {line.Item} must not be a log or something that stands by itself.");
            Check(Enum.TryParse<PieceShape>(line.Shape, ignoreCase: true, out var shape) && Enum.IsDefined(shape) && !char.IsAsciiDigit(line.Shape[0]),
                $"pieces.json: {line.Item} can't have the shape \"{line.Shape}\".");
            Check(line.Material is "wood" or "stone", $"pieces.json: {line.Item} must be of wood or stone.");
            Check(all.Count < 255, "pieces.json: there are too many.");
            Check(line.On is "land" or "ships" or "both", $"pieces.json: {line.Item} must be on land, ships or both.");
            bool land = line.On != "ships", ships = line.On != "land";
            Check(!ships || Ships != null, "rules.json: there are pieces for ships, but no \"ships\".");
            Check(!ships || shape is not (PieceShape.Foundation or PieceShape.Hatch) && line.Material == "wood", $"pieces.json: {line.Item} can't be on ships. Only wood can, and no foundations.");
            Check(shape != PieceShape.Cannon || ShipCannon != null, $"pieces.json: {line.Item} is a cannon on ships, so rules.json needs \"ship\" in \"cannon\".");
            Check(shape != PieceShape.Ballista || Ballista != null, $"pieces.json: {line.Item} needs \"ballista\" in rules.json.");
            Check(!ships || shape != PieceShape.Post, $"pieces.json: {line.Item} is what ships are moored to, so it can't be on one.");
            Check(land == !(shape is PieceShape.Keel or PieceShape.Balloon or PieceShape.Engine or PieceShape.Helm or PieceShape.Cannon or PieceShape.Ballista or PieceShape.Figurehead || PieceForm.IsSail(shape) || Prow.Is(shape)), $"pieces.json: a {line.Shape} must be on {(land ? "ships" : "land")}.");
            Check(shape == PieceShape.Balloon ? line.Lift is >= 1 and <= 10_000 : line.Lift == 0, $"pieces.json: only balloons lift anything, 1 to 10000 kg, not {line.Item}.");
            Check(PieceForm.IsSail(shape) || shape == PieceShape.Engine ? line.Push is >= 0.01f and <= 100f : line.Push == 0f, $"pieces.json: only sails and engines push, 0.01 to 100, not {line.Item}.");
            Check(item.Found == (item.Family >= FindSort.Figurehead) && (!item.Found || shape == item.Family switch { FindSort.Figurehead => PieceShape.Figurehead, FindSort.ShipEngine => PieceShape.Engine, FindSort.ShipCannon => PieceShape.Cannon, FindSort.Helm => PieceShape.Helm, _ => PieceShape.MastSail }),
                $"pieces.json: {line.Item} can't have the shape \"{line.Shape}\", going by what sort of find it is.");
            Check(shape != PieceShape.Figurehead || item.Found, $"pieces.json: {line.Item} is a figurehead, so it must be found.");
            var like = line.Like == "" ? null : all.Find(p => p.Item.Id == line.Like);
            Check(line.Like == "" ? !item.Found || shape == PieceShape.Figurehead : like is { Item.Found: false } && like.Shape == shape && item.Found, $"pieces.json: {line.Item} needs a plain piece of the same shape further up that it is \"like\" if it is found, unless it is a figurehead.");
            ChestLook look = default;
            Check(shape == PieceShape.Chest ? ChestLook.TryParse(line.Look, out look) : line.Look == "", $"pieces.json: {line.Item} needs a \"look\" like \"coffer/common/good/77\" if it is a chest, and none if it isn't.");
            var kind = new PieceKind((byte)all.Count, item, shape, line.Material == "stone" ? PieceMaterial.Stone : PieceMaterial.Wood, land, ships, line.Lift, line.Push, like, look);
            Check(_pieceOf.TryAdd(item, kind), $"pieces.json: {line.Item} is listed twice.");
            all.Add(kind);
        }
        return all;
    }

    /// <summary>What an item can be built as, or null.</summary>
    public PieceKind? PieceOf(ItemKind? item) => item == null ? null : _pieceOf.GetValueOrDefault(item);

    private readonly ConcurrentDictionary<(ushort Item, Find Find), PieceKind> _foundParts = [];

    /// <summary>The same for one that may have been found, with whatever is better about it.</summary>
    public PieceKind? PieceOf(in ItemStack stack)
    {
        if (stack.Empty || PieceOf(Items[stack.Item]) is not { } plain)
            return null;
        if (!stack.Find.Made)
            return plain.Item.Found ? null : plain;
        if (_foundParts.TryGetValue((stack.Item, stack.Find), out var known))
            return known;
        if (_foundParts.Count >= MostFinds)
            _foundParts.Clear();
        var kind = KindOf(stack);
        return _foundParts[(stack.Item, stack.Find)] = plain with { Item = kind, Push = plain.Push * (kind.Part?.Push ?? 1f) };
    }

    /// <summary>The first way to make something, or null.</summary>
    /// <summary>How much something weighs in a pack. What is built or set up weighs less there than where it stands: as much as what it was made of.</summary>
    public int Carried(ItemKind kind) => kind.Find.Made ? kind.Grams : _packed[kind.Index];
    private readonly int[] _packed;
    public Recipe? RecipeFor(ItemKind kind) => Recipes.FirstOrDefault(r => r.Makes.Index == kind.Index);

    private static int Amount(int value, string name)
    {
        Check(value is >= 1 and <= 200, $"rules.json: {name} must be 1 to 200.");
        return value;
    }

    private static (int, int) Pair(int[]? values, string name)
    {
        Check(values is { Length: 2 }, $"rules.json: {name} needs two numbers, for the smallest and the largest.");
        return (Amount(values[0], name), Amount(values[1], name));
    }

    private ItemKind Needed(string id)
    {
        var kind = Find(id);
        Check(kind != null, $"items.json: gathering needs an item called {id}.");
        return kind;
    }

    /// <summary>Weights are whole grams, so adding and removing things can never leave a rounding error behind.</summary>
    private static int Grams(decimal kg)
    {
        Check(kg is >= 0 and <= 1000 && decimal.IsInteger(kg * 1000), "Weights must be 0 to 1000 kg, in whole grams.");
        return (int)(kg * 1000);
    }

    private static void Check([DoesNotReturnIf(false)] bool ok, string problem)
    {
        if (!ok)
            throw new InvalidDataException(problem);
    }

    public ItemKind? Find(string id) => _byId.GetValueOrDefault(id);
}
