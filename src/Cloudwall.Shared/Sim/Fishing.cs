using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

public enum LineState : byte { None, Waiting, Bite }

/// <summary>A fishing line that someone has in the water.</summary>
/// <param name="Float">Where its float is.</param>
public readonly record struct FishingLine(LineState State, Vector3 Float);

public enum Waters : byte { Any, River, Lake }

/// <summary>One thing that can be caught.</summary>
/// <param name="Chance">Compared with that of everything else that bites there and then.</param>
public sealed record Catch(ItemKind Item, Waters In, bool AtNight, float Chance);

/// <param name="ShortestWait">In seconds, from casting until something bites, as is <paramref name="LongestWait"/>.</param>
/// <param name="BiteSeconds">How long there is to pull it out.</param>
public sealed record FishRules(float ShortestWait, float LongestWait, float BiteSeconds, IReadOnlyList<Catch> Catches)
{
    /// <summary>What bites, given a random number from 0 to 1. Null if nothing lives there.</summary>
    public Catch? Pick(bool river, bool night, float random)
    {
        var there = Catches.Where(c => c.In != (river ? Waters.Lake : Waters.River) && (night || !c.AtNight)).ToList();
        float left = random * there.Sum(c => c.Chance);
        foreach (var c in there)
            if ((left -= c.Chance) < 0f)
                return c;
        return there.LastOrDefault();
    }
}

public static class Fishing
{
    /// <summary>How far a line reaches, how deep the water must be, and how far someone may move without losing the line.</summary>
    public const float Reach = 12f, Depth = 0.4f, Slack = 1.5f;

    /// <summary>Whether someone could hold a rod right now.</summary>
    public static bool CanFish(in MoveState who) => who is { Frame: 0, Burden: Burden.None, Swimming: false, Climbing: false };

    /// <summary>Where the float would lie on the water there, or null if someone can't cast that far or there isn't enough water.</summary>
    /// <param name="world">Leave null to ignore walls.</param>
    /// <param name="extra">How much further than usual is fine.</param>
    public static Vector3? FloatAt(TerrainMap map, in MoveState who, float x, float z, ICollisionWorld? world, float extra = 0f)
    {
        // Written this way round so that something that is no number counts as too far.
        if (!CanFish(who) || !(new Vector2(x - who.Position.X, z - who.Position.Z).Length() <= Reach + extra))
            return null;
        // Not through the earth from a cellar.
        if (who.Position.Y < map.StandingHeightAt(who.Position.X, who.Position.Z) - 1f)
            return null;
        float surface = map.Land.WaterAt(x, z, out _);
        if (!(surface > map.HeightAt(x, z) + Depth) || !(MathF.Abs(surface - who.Position.Y) < Reach))
            return null;
        var at = new Vector3(x, surface, z);
        return world?.WallBetween(who.Position + new Vector3(0f, Drinking.EyeHeight, 0f), at) == true ? null : at;
    }

    /// <summary>Rivers flow and lakes don't.</summary>
    public static bool IsRiver(LandMap land, Vector3 at)
    {
        land.WaterAt(at.X, at.Z, out var flow);
        return flow.LengthSquared() > 0.01f;
    }
}
