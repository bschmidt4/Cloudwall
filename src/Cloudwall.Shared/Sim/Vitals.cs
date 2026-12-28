using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

/// <summary>How warm or cold a region is. 0 is pleasant, 1 is dangerously hot, -1 dangerously cold.</summary>
public sealed record RegionClimate(float Day, float Night);

/// <summary>How the day, hunger, thirst, cold and heat work. Minutes are for going from full to empty, or back.</summary>
/// <param name="WetChill">How much colder it feels to be wet.</param>
/// <param name="WetSeconds">How long someone stays wet after leaving the water.</param>
/// <param name="Shelter">How much of the cold a house takes away, and of the heat a roof, from 0 to 1.</param>
public sealed record LivingRules(
    int DayMinutes, float FoodMinutes, float WaterMinutes, float StarveMinutes, float HealMinutes,
    float ExposeMinutes, float RecoverMinutes, float ExposedMinutes, int DrinkGives,
    IReadOnlyDictionary<Biome, RegionClimate> Climate, float WetChill, int WetSeconds, float Shelter);

/// <summary>What surrounds someone, as far as keeping warm or cool goes.</summary>
/// <param name="Shade">There is a roof above them.</param>
/// <param name="Indoors">There are walls around them as well.</param>
/// <param name="Fire">How much of the cold a fire takes away here.</param>
/// <param name="Warmer">The same for clothes and food.</param>
/// <param name="Cooler">How much of the heat they take away.</param>
/// <param name="Wind">How much colder the wind makes it. Nothing indoors.</param>
public readonly record struct Surroundings(Biome Biome, float Daylight, bool Wet = false, bool Shade = false, bool Indoors = false, float Fire = 0f, float Warmer = 0f, float Cooler = 0f, float Wind = 0f);

/// <summary>Health and needs. Each goes from 0 to 100, except exposure, which goes from -100 (freezing) to 100 (overheated).</summary>
public record struct Vitals()
{
    public const float Full = 100f;
    /// <summary>Weather this mild does nothing.</summary>
    public const float Pleasant = 0.15f;
    /// <summary>There is no room for more food or water above this.</summary>
    public const float Enough = 99f;
    /// <summary>How long a bite takes.</summary>
    public const uint EatTicks = SimConfig.TickRate / 2;

    /// <summary>How much health they can have. More than others for whoever took in essences. Not saved, but worked out from those.</summary>
    public float Most = Full;
    public float Health = Full, Food = Full, Water = Full, Exposure;
    /// <summary>How long they stay wet, in seconds.</summary>
    public float WetFor;
    /// <summary>What the last good meal does, and for how many more seconds.</summary>
    public Effect Effect;
    public float EffectFor;
    /// <summary>How strong that is, from 1 to 3.</summary>
    public byte Strength;
    /// <summary>For how many more seconds nothing heals.</summary>
    public float HurtFor;
    /// <summary>How much health the poison in them will still take.</summary>
    public float Poison;
    public const float PoisonPerSecond = 2f;
    /// <summary>Ticks lived since the last whole second. Kept across logins, or joining again and again would stop time.</summary>
    public int Ticks;

    public readonly bool Dead => Health <= 0f;
    public readonly bool Wet => WetFor > 0f;

    /// <summary>As good as new.</summary>
    public static Vitals Fresh(float most) => new() { Most = most, Health = most };

    /// <summary>For harm that goes by what kills, such as a deep fall, which must do so however much health someone has.</summary>
    public readonly float Share(float harm) => harm * Most / Full;

    /// <summary>Changes how much health they can have. What is gained is there at once.</summary>
    public void Grow(float most)
    {
        Health = Math.Clamp(Health + MathF.Max(0f, most - Most), 0f, most);
        Most = most;
    }

    /// <summary>What it feels like, on the scale of <see cref="RegionClimate"/>.</summary>
    public static float Feels(in Surroundings at, LivingRules rules)
    {
        var region = rules.Climate.GetValueOrDefault(at.Biome) ?? new RegionClimate(0f, 0f);
        float feels = region.Night + (region.Day - region.Night) * at.Daylight;
        if (feels < 0f ? at.Indoors : at.Shade)
            feels *= 1f - rules.Shelter;
        // Water helps in the heat and is dangerous in the cold.
        if (at.Wet)
            feels -= rules.WetChill;
        feels -= at.Wind;
        // A fire helps against the cold, but nobody has to fear sitting beside it.
        // Nor do food and clothes ever make the weather unpleasant.
        return feels < 0f ? MathF.Min(0f, feels + at.Fire + at.Warmer) : MathF.Max(0f, feels - at.Cooler);
    }

    /// <summary>Takes away health. It doesn't come back for a while.</summary>
    public void Hurt(float amount, float healDelay)
    {
        Health = MathF.Max(0f, Health - amount);
        HurtFor = MathF.Max(HurtFor, healDelay);
    }

    /// <summary>Whether something to eat would do them any good.</summary>
    /// <param name="cures">Whether it cures poison.</param>
    public readonly bool Wants(in Meal food, bool cures = false) => (cures && Poison > 0f) || (food.Food > 0 && Food < Enough) || (food.Water > 0 && Water < Enough) || (food.Edible && Helps(food));

    /// <summary>Whether its effect is another one than they have, or a stronger one, or lasts at least a minute longer.</summary>
    private readonly bool Helps(in Meal food) => food.Effect is not (Effect.None or Effect.Queasy) && (food.Effect != Effect || food.Strength > Strength || food.Strength == Strength && EffectFor < (food.Minutes - 1) * 60f);

    public void Eat(in Meal food)
    {
        Food = MathF.Min(Full, Food + food.Food);
        Water = MathF.Min(Full, Water + food.Water);
        // Only one at a time. A plain meal leaves the last one be.
        if (food.Effect != Effect.None)
            (Effect, EffectFor, Strength) = food.Effect == Effect && food.Strength < Strength ? (Effect, EffectFor, Strength)
                : (food.Effect, food.Effect == Effect && food.Strength == Strength ? MathF.Max(EffectFor, food.Minutes * 60f) : food.Minutes * 60f, food.Strength);
    }

    /// <summary>What a stretch of time does to someone.</summary>
    /// <param name="healing">How many times faster than usual health comes back.</param>
    /// <param name="hunger">How many times faster hunger comes.</param>
    /// <param name="thirst">The same for thirst.</param>
    public void Pass(float seconds, float feels, LivingRules rules, float healing = 1f, float hunger = 1f, float thirst = 1f)
    {
        float minutes = seconds / 60f;
        WetFor = MathF.Max(0f, WetFor - seconds);
        EffectFor = MathF.Max(0f, EffectFor - seconds);
        if (EffectFor == 0f)
            (Effect, Strength) = (Effect.None, 0);
        Food = MathF.Max(0f, Food - Full * minutes * hunger / rules.FoodMinutes);
        Water = MathF.Max(0f, Water - Full * minutes * thirst / rules.WaterMinutes);
        // Someone too cold recovers anywhere that isn't cold, and faster than they got cold. So does someone too hot.
        float recovery = Full * minutes / rules.RecoverMinutes;
        if (feels < -Pleasant && Exposure > 0f || feels > Pleasant && Exposure < 0f || MathF.Abs(feels) <= Pleasant)
            Exposure = Exposure > 0f ? MathF.Max(0f, Exposure - recovery) : MathF.Min(0f, Exposure + recovery);
        else
            Exposure = Math.Clamp(Exposure + feels * Full * minutes / rules.ExposeMinutes, -Full, Full);

        float harm = 0f;
        if (Food <= 0f) harm += 1f / rules.StarveMinutes;
        if (Water <= 0f) harm += 1f / rules.StarveMinutes;
        if (MathF.Abs(Exposure) >= Full) harm += 1f / rules.ExposedMinutes;
        float poison = MathF.Min(Poison, PoisonPerSecond * seconds);
        if (poison > 0f)
        {
            Poison -= poison;
            Health = MathF.Max(0f, Health - poison);
        }
        if (harm > 0f)
            Health = MathF.Max(0f, Health - Full * harm * minutes);
        else if (HurtFor <= 0f && poison <= 0f)
            Health = MathF.Min(Most, Health + Most * healing * minutes / rules.HealMinutes);
        HurtFor = MathF.Max(0f, HurtFor - seconds);
    }
}

public static class Drinking
{
    public const float Reach = 2f;
    /// <summary>Above the feet. What can be reached is seen from here.</summary>
    public const float EyeHeight = 1.5f;
    public const uint EveryTicks = SimConfig.TickRate / 2;

    /// <summary>The surface of the nearest water someone could drink from, or null. Water behind a wall or below a floor doesn't count.</summary>
    /// <param name="world">Leave null to ignore walls.</param>
    /// <param name="island">The island they are on, if any. What comes back is then measured from its middle.</param>
    public static Vector3? WaterNear(TerrainMap map, in MoveState who, ICollisionWorld? world, IslandShape? island = null)
    {
        if (who.Frame != 0 && island == null || who.Burden != Burden.None || who.Climbing)
            return null;
        for (float reach = 0f; reach <= Reach; reach += 0.5f)
            for (int i = 0; i < (reach == 0f ? 1 : 8); i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 8f);
                float x = who.Position.X + cos * reach, z = who.Position.Z + sin * reach;
                float surface = island?.WaterAt(x, z, out _) ?? map.Land.WaterAt(x, z, out _);
                // Water is also noted where raised ground or the bank covers it.
                if (surface > (island?.GroundAt(x, z) ?? map.HeightAt(x, z)) + 0.05f && surface - who.Position.Y is > -1.5f and < 2f && new Vector3(x, surface, z) is var water
                    && (island != null ? null : world)?.WallBetween(who.Position + new Vector3(0f, EyeHeight, 0f), water) != true)
                    return water;
            }
        return null;
    }
}
