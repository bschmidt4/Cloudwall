using System.Text.Json.Serialization;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Building;

/// <summary>How much it takes to break what others built.</summary>
/// <param name="Wood">How much damage a wooden piece takes until it falls.</param>
/// <param name="Weak">How much of that doors, chests, beds, helms, balloons and sails take.</param>
/// <param name="Foundation">How many times as much foundations and keels take.</param>
/// <param name="MendWaitSeconds">For how long after the last damage a piece can't be repaired.</param>
/// <param name="AwayMinutes">How long after the last of its owners left a base gets tougher, and how long after it was last damaged.</param>
/// <param name="AwayTimes">How many times tougher it is then.</param>
/// <param name="Ships">How many times tougher the same pieces are on a ship.</param>
/// <param name="ShipMendWaitSeconds">For how long they can't be repaired there, or nobody could save a ship that is under fire.</param>
/// <param name="CannonsOnShips">How many times as much a cannonball does to a ship that flies, so that one hit is one hole.</param>
/// <param name="PiratesOnShips">The same for those of pirates, which should leave time to repair.</param>
/// <param name="Splinters">What part of that whatever is within <paramref name="SplinterReach"/> meters takes as well.</param>
public sealed record RaidRules(float Wood, float Stone, float Weak, float Foundation, float MendWaitSeconds, float AwayMinutes, float AwayTimes, float Ships = 3f, float ShipMendWaitSeconds = 5f,
    float CannonsOnShips = 3f, float PiratesOnShips = 1.8f, float Splinters = 0.25f, float SplinterReach = 2.2f)
{
    [JsonIgnore]
    public string? Problem => Wood is not (>= 1f and <= 1e6f) || Stone is not (>= 1f and <= 1e6f) ? "wood and stone must be 1 to 1000000"
        : Weak is not (>= 0.01f and <= 100f) || Foundation is not (>= 0.01f and <= 100f) ? "weak and foundation must be 0.01 to 100"
        : MendWaitSeconds is not (>= 0f and <= 86400f) || ShipMendWaitSeconds is not (>= 0f and <= 86400f) ? "mendWaitSeconds and shipMendWaitSeconds must be 0 to 86400"
        : Ships is not (>= 0.01f and <= 100f) ? "ships must be 0.01 to 100"
        : CannonsOnShips is not (>= 0f and <= 100f) || PiratesOnShips is not (>= 0f and <= 100f) || Splinters is not (>= 0f and <= 1f) || SplinterReach is not (>= 0f and <= 10f)
            ? "cannonsOnShips and piratesOnShips must be 0 to 100, splinters 0 to 1 and splinterReach 0 to 10"
        : AwayMinutes is not (>= 0f and <= 10_000f) || AwayTimes is not (>= 1f and <= 1000f) ? "awayMinutes must be 0 to 10000 and awayTimes 1 to 1000" : null;

    [JsonIgnore]
    public uint MendWait => (uint)MathF.Round(MendWaitSeconds * SimConfig.TickRate);
    [JsonIgnore]
    public uint ShipMendWait => (uint)MathF.Round(ShipMendWaitSeconds * SimConfig.TickRate);
    [JsonIgnore]
    public uint AwayAfter => (uint)MathF.Round(AwayMinutes * 60f * SimConfig.TickRate);

    /// <summary>How much damage a new piece takes until it falls. One that is worn takes less.</summary>
    public float Toughness(PieceKind kind, bool onShip = false) => (onShip ? Ships : 1f) * (kind.Material == PieceMaterial.Stone ? Stone : Wood)
        * (kind.Shape is PieceShape.Door or PieceShape.Chest or PieceShape.Bed or PieceShape.Helm or PieceShape.Balloon or PieceShape.Sail or PieceShape.MastSail ? Weak
            : kind.Shape is PieceShape.Foundation or PieceShape.Keel ? Foundation : 1f);

    /// <summary>What a swing with a tool does to a piece: an axe cuts wood, and a pick breaks stone.</summary>
    public static float Harm(ItemKind? tool, PieceKind kind) =>
        tool?.Tool == (kind.Material == PieceMaterial.Stone ? ToolKind.Pick : ToolKind.Axe) ? tool.Breaks : 0f;
}

/// <summary>Something that is set down and goes off a little later.</summary>
/// <param name="Damage">What it does to whatever is built right beside it.</param>
/// <param name="Reach">How far away that ends, in meters.</param>
/// <param name="Hurts">What it does to people and animals right beside it.</param>
/// <param name="HurtReach">How far away that ends.</param>
/// <param name="Seconds">How long there is to get away.</param>
public sealed record BlastKind(
    [property: JsonRequired] float Damage, [property: JsonRequired] float Reach, [property: JsonRequired] float Hurts, [property: JsonRequired] float HurtReach,
    [property: JsonRequired] float Seconds)
{
    [JsonIgnore]
    public uint Ticks => (uint)MathF.Round(Seconds * SimConfig.TickRate);

    [JsonIgnore]
    public bool Fine => Damage is >= 0f and <= 1e6f && Hurts is >= 0f and <= 1000f && Reach is >= 0.5f and <= 10f && HurtReach is >= 0.5f and <= 20f && Seconds is >= 1f and <= 120f;

    /// <summary>All of it within a meter, then less and less.</summary>
    public static float ShareAt(float distance, float reach) => distance <= MathF.Min(1f, reach) ? 1f : distance >= reach ? 0f : (reach - distance) / (reach - 1f);
}

/// <summary>What else than stone comes out of rock.</summary>
/// <param name="Cave">What is in the veins of all natural caves, and how often one comes with each stone.</param>
/// <param name="Caves">What else is in those of some regions.</param>
/// <param name="Boulders">What is in the boulders of some regions, how many at least and at most, and how often.</param>
public sealed record MineralRules((ItemKind Item, float Chance) Cave, IReadOnlyDictionary<Biome, (ItemKind Item, float Chance)> Caves,
    IReadOnlyDictionary<Biome, IReadOnlyList<(ItemKind Item, int Least, int Most, float Chance)>> Boulders);
