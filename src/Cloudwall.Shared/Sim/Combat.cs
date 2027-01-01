namespace Cloudwall.Shared.Sim;

/// <summary>What became of a blow.</summary>
public enum BlowResult : byte
{
    Hit,
    /// <summary>Stopped by a guard.</summary>
    Blocked,
    /// <summary>Stopped in the last moment, so that the attacker lost their balance.</summary>
    Parried,
    /// <summary>A heavy blow went through a guard, or the guard gave way.</summary>
    Broken,
    Dodged,
    /// <summary>One of them stood where new players arrive, so nothing happened.</summary>
    Peaceful,
    /// <summary>A ward took all of it.</summary>
    Warded,
    /// <summary>They had just parried someone, and nobody can hurt them right after that.</summary>
    Untouched,
    /// <summary>It came out of nowhere, and did far more than usual. Only happens to animals and the like.</summary>
    Surprised,
}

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

    // Timing, which client and server must agree on. The strength of things is in the rules and items.

    /// <summary>Stamina for a blow with fists or a tool that lands on someone, and for a dodge. What strikes cost is in <see cref="Strikes"/>.</summary>
    public const int FistCost = 200, DodgeCost = 600;
    /// <summary>A guard raised at most this long before a blow lands turns it back on the attacker.</summary>
    public const byte ParryTicks = 8;
    /// <summary>After lowering a guard it takes this long until the next can do that, or raising it over and over would always work.</summary>
    public const byte GuardRestTicks = 20;
    /// <summary>Stamina for each blow stopped with a weapon, or with a shield.</summary>
    public const int WeaponGuardCost = 500, ShieldGuardCost = 250;
    /// <summary>How much of a blow comes through a weapon held against it. A shield stops all of it.</summary>
    public const float WeaponGuardLeak = 0.3f;
    /// <summary>A guard stops what comes from in front, up to 70 degrees to either side.</summary>
    public const float GuardCos = 0.342f;
    /// <summary>How long someone stumbles whose blow was parried.</summary>
    public const byte ParriedTicks = 54, BrokenTicks = 32, HeavyHitTicks = 10, FlinchTicks = 10;
    /// <summary>The same for an animal, a bandit or a guard.</summary>
    public const byte ParriedCreatureTicks = 75;
    /// <summary>For this long nobody can hurt whoever just parried, so that one has a chance against many. Enough for what is already on its way, and for a quick strike back.</summary>
    public const byte SafeTicks = 24;
    /// <summary>How fast whoever parried throws the other back, in meters a second, and how fast a blow pushes someone who stops it.</summary>
    public const float ParryShove = 3f, GuardShove = 1.6f;
    /// <summary>How long a strike that was spoiled can be seen.</summary>
    public const byte SpoiledTicks = 5;
    /// <summary>A whole dodge, and its last part, in which blows hit again.</summary>
    public const byte DodgeTicks = 13, DodgeEndTicks = 5;

    /// <summary>A bow drawn for less than this is only lowered again. After a shot it takes a moment to reach for the next arrow.</summary>
    public const byte ShortestDraw = 8, BowRestTicks = 12;
    /// <summary>Stamina for a shot, and for every tick of holding a bow fully drawn.</summary>
    public const int ShotCost = 150, HoldCost = 10;

    /// <param name="speed">How fast someone was falling when they hit the ground.</param>
    public float FallHarm(float speed) => Harm(speed * speed / (2f * Locomotion.Gravity), SafeFall, DeadlyFall);
    public float LogHarm(float speed) => Harm(speed, SafeLog, DeadlyLog);

    private static float Harm(float value, float safe, float deadly) => Vitals.Full * Math.Clamp((value - safe) / (deadly - safe), 0f, 1f);
}
