namespace Cloudwall.Shared.Sim;

/// <summary>How a weapon comes at someone.</summary>
public enum Strike : byte
{
    /// <summary>From their right to their left, at everyone in front.</summary>
    Slash,
    /// <summary>The same way back. It follows a slash, and is the only one that nobody can ask for.</summary>
    Backslash,
    /// <summary>Straight ahead with a step, far but narrow. Half of it gets past a weapon that is held against it.</summary>
    Thrust,
    /// <summary>From high above, slow and hard. No guard stops it.</summary>
    Overhead,
}

/// <summary>What part of a strike someone is in.</summary>
public enum StrikePhase : byte { None,
    /// <summary>The weapon goes up or back.</summary>
    Raises,
    /// <summary>It is on its way, and lands when this is over.</summary>
    Falls,
    /// <summary>It has landed or missed, and they have to get hold of it again.</summary>
    Follows }

/// <param name="Raise">How long it takes to land, as a part of what the weapon needs from one strike to the next.</param>
/// <param name="Rest">How long they can do nothing afterwards, measured the same way.</param>
/// <param name="Cost">Stamina.</param>
/// <param name="Damage">What it does, as a part of what the weapon does.</param>
/// <param name="Reach">How much further than usual it gets, in meters.</param>
/// <param name="Cos">How far to the side it still hits: the cosine of the angle.</param>
/// <param name="Step">How fast they step into it, in meters a second.</param>
/// <param name="Shove">How fast it pushes whoever it hits.</param>
/// <param name="Reels">For how many ticks they can do nothing after that.</param>
/// <param name="Crush">How much more stamina than usual it costs to stop.</param>
/// <param name="Leak">How much of it gets past a weapon that is held against it.</param>
public readonly record struct StrikeWay(float Raise, float Rest, int Cost, float Damage, float Reach, float Cos, float Step, float Shove, byte Reels, float Crush, float Leak);

/// <summary>What the strikes do. Whoever begins one has to go through with it, so all of them can be answered.</summary>
public static class Strikes
{
    private static readonly StrikeWay[] Kinds =
    [
        new(0.48f, 0.8f, 300, 1f, 0f, 0.26f, 3.5f, 2.8f, 9, 1f, CombatRules.WeaponGuardLeak),
        new(0.42f, 0.9f, 300, 1f, 0f, 0.26f, 3.5f, 2.8f, 9, 1f, CombatRules.WeaponGuardLeak),
        new(0.56f, 0.85f, 380, 1.15f, 0.5f, 0.94f, 6f, 2f, 7, 0.7f, 0.5f),
        new(1.15f, 1.3f, 650, 2f, 0f, 0.8f, 4f, 5.5f, 20, 1f, CombatRules.WeaponGuardLeak),
    ];

    /// <summary>How long the weapon is on its way before it lands, whichever it is.</summary>
    public const byte FallTicks = 4;
    /// <summary>For how much longer an overhead strike can be held back while the key stays down.</summary>
    public const byte HeldTicks = 20;
    /// <summary>What a weapon does that is used the way it was made for.</summary>
    public const float BestDamage = 1.2f;

    /// <summary>What fists need from one punch to the next, in ticks.</summary>
    public const byte FistTicks = 13;
    /// <summary>What a strike costs. What is heavy and slow takes more.</summary>
    public static int CostWith(this Strike strike, int swing) => (int)(strike.Kind().Cost * Math.Clamp(swing / 21f, 0.5f, 2f));

    public static StrikeWay Kind(this Strike strike) => Kinds[(int)strike];
    public static bool IsSlash(this Strike strike) => strike is Strike.Slash or Strike.Backslash;
    /// <summary>How long the weapon goes up before it falls.</summary>
    /// <param name="swing">What the weapon needs from one strike to the next.</param>
    public static byte RaiseTicks(this Strike strike, int swing) => (byte)Math.Clamp(MathF.Round(strike.Kind().Raise * swing) - FallTicks, 2f, 90f);
    /// <summary>From the press of the key until it lands.</summary>
    public static byte LandTicks(this Strike strike, int swing) => (byte)(strike.RaiseTicks(swing) + FallTicks);
    public static byte RestTicks(this Strike strike, int swing) => (byte)Math.Clamp(MathF.Round(strike.Kind().Rest * swing), 3f, 120f);

    /// <summary>What others need to know to show it, in one byte.</summary>
    public static byte Pack(Strike strike, StrikePhase phase, byte swing) => (byte)((byte)strike | (byte)phase << 2 | Math.Min(15, swing / 3) << 4);
    public static (Strike Strike, StrikePhase Phase, byte Swing) Unpack(byte packed) => ((Strike)(packed & 3), (StrikePhase)(packed >> 2 & 3), (byte)((packed >> 4) * 3));
}
