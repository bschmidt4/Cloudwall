namespace Cloudwall.Shared.Sim;

/// <summary>What hurts people, and how much. Health goes from 0 to 100.</summary>
/// <param name="FistDamage">What a blow with bare hands does, or with anything that is no tool.</param>
/// <param name="HealDelay">For how many seconds after being hurt nothing heals.</param>
/// <param name="SafeFall">Up to this many meters a fall does nothing, and from <paramref name="DeadlyFall"/> it kills.</param>
/// <param name="SafeLog">Up to this speed, in meters a second, a log that hits someone does nothing, and from <paramref name="DeadlyLog"/> it kills.</param>
/// <param name="Peace">This close to where new players arrive, people and logs hurt nobody.</param>
public sealed record CombatRules(int FistDamage, int ToolDamage, float HealDelay, float SafeFall, float DeadlyFall, float SafeLog, float DeadlyLog, int Peace)
{
    /// <summary>Being hurt more than this at once by a fall or a log knocks people down.</summary>
    public const float Heavy = 25f;
    /// <summary>Water this deep takes away all harm from a fall, and half as much takes away half.</summary>
    public const float SoftWater = 1f;
    /// <summary>For how long.</summary>
    public const byte DownTicks = SimConfig.TickRate;

    /// <summary>Beyond this height nobody falls any faster, so a longer fall can't be told apart.</summary>
    public const float HighestFall = Locomotion.MaxFallSpeed * Locomotion.MaxFallSpeed / (2f * Locomotion.Gravity);

    /// <param name="speed">How fast someone was falling when they hit the ground.</param>
    public float FallHarm(float speed) => Harm(speed * speed / (2f * Locomotion.Gravity), SafeFall, DeadlyFall);
    public float LogHarm(float speed) => Harm(speed, SafeLog, DeadlyLog);

    private static float Harm(float value, float safe, float deadly) => Vitals.Full * Math.Clamp((value - safe) / (deadly - safe), 0f, 1f);
}
