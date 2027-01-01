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
    /// <summary>A slash from a run: wide, and right through everyone in front.</summary>
    Sweep,
    /// <summary>A thrust from a run, with all their weight behind it. With bare hands they fly at the other, fist first.</summary>
    Lunge,
    /// <summary>From a run they jump, and come down with the weapon. No guard stops it.</summary>
    Leap,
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
/// <param name="Runs">How fast they go on while the weapon goes up, in meters a second. Only what begins in a run does that.</param>
public readonly record struct StrikeWay(float Raise, float Rest, int Cost, float Damage, float Reach, float Cos, float Step, float Shove, byte Reels, float Crush, float Leak, float Runs = 0f);

/// <summary>What the strikes do. Whoever begins one has to go through with it, so all of them can be answered.</summary>
public static class Strikes
{
    private static readonly StrikeWay[] Kinds =
    [
        new(0.48f, 0.8f, 300, 1f, 0f, 0.26f, 3.5f, 2.8f, 9, 1f, CombatRules.WeaponGuardLeak),
        new(0.42f, 0.9f, 300, 1f, 0f, 0.26f, 3.5f, 2.8f, 9, 1f, CombatRules.WeaponGuardLeak),
        new(0.56f, 0.85f, 380, 1.15f, 0.5f, 0.94f, 6f, 2f, 7, 0.7f, 0.5f),
        new(1.15f, 1.3f, 650, 2f, 0f, 0.8f, 4f, 5.5f, 20, 1f, CombatRules.WeaponGuardLeak),
        new(0.55f, 1.3f, 430, 1.4f, 0.3f, 0.05f, 6.5f, 4.5f, 14, 1.5f, CombatRules.WeaponGuardLeak, 6.5f),
        new(0.55f, 1.4f, 480, 1.5f, 0.8f, 0.94f, 9f, 4.5f, 13, 1.2f, 0.5f, 6.5f),
        new(1.05f, 1.6f, 800, 2.5f, 0.3f, 0.75f, 6.5f, 7f, 26, 1.3f, CombatRules.WeaponGuardLeak, 6.5f),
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
    public static bool IsSlash(this Strike strike) => strike is Strike.Slash or Strike.Backslash or Strike.Sweep;
    /// <summary>Whether it begins in a run. It is strong and goes far, but leaves them open for longer.</summary>
    public static bool Runs(this Strike strike) => strike >= Strike.Sweep;
    /// <summary>What it is like, apart from the run before it.</summary>
    public static Strike Base(this Strike strike) => strike switch { Strike.Sweep => Strike.Slash, Strike.Lunge => Strike.Thrust, Strike.Leap => Strike.Overhead, _ => strike };
    /// <summary>What becomes of one that someone asks for while they run.</summary>
    public static Strike FromRun(this Strike strike, bool fists) => fists ? Strike.Lunge : strike switch { Strike.Thrust => Strike.Lunge, Strike.Overhead => Strike.Leap, _ => Strike.Sweep };

    /// <summary>Whoever runs needs this much time for a strike, however light the weapon is.</summary>
    private const int LeastRun = 20;
    /// <summary>How long they are off the ground at most.</summary>
    private const int MostAir = 17;
    /// <summary>How much of a long strike is over for whoever hit something with it.</summary>
    public const float HitRest = 0.6f;

    private static int Takes(Strike strike, int swing) => strike.Runs() ? Math.Max(swing, LeastRun) : swing;
    /// <summary>For how many ticks they are in the air before it lands, or 0 if they stay on the ground.</summary>
    public static int AirTicks(this Strike strike, int swing, bool fists) => strike == Strike.Leap || fists && strike == Strike.Lunge ? Math.Min(MostAir, (int)strike.LandTicks(swing)) : 0;
    /// <summary>How long the weapon goes up before it falls.</summary>
    /// <param name="swing">What the weapon needs from one strike to the next.</param>
    public static byte RaiseTicks(this Strike strike, int swing) => (byte)Math.Clamp(MathF.Round(strike.Kind().Raise * Takes(strike, swing)) - FallTicks, 2f, 90f);
    /// <summary>From the press of the key until it lands.</summary>
    public static byte LandTicks(this Strike strike, int swing) => (byte)(strike.RaiseTicks(swing) + FallTicks);
    public static byte RestTicks(this Strike strike, int swing) => (byte)Math.Clamp(MathF.Round(strike.Kind().Rest * Takes(strike, swing)), 3f, 120f);

    /// <summary>How long weapons take, as far as others need to know it.</summary>
    private static readonly byte[] Swings = [9, 12, 15, 18, 21, 24, 27, 30, 34, 38, 43, 50];

    /// <summary>What others need to know to show it, in one byte. 0 is none.</summary>
    public static byte Pack(Strike strike, StrikePhase phase, byte swing)
    {
        if (phase == StrikePhase.None)
            return 0;
        int nearest = 0;
        for (int i = 1; i < Swings.Length; i++)
            if (Math.Abs(Swings[i] - swing) < Math.Abs(Swings[nearest] - swing))
                nearest = i;
        return (byte)(1 + ((byte)strike * 3 + (byte)phase - 1) * Swings.Length + nearest);
    }

    public static (Strike Strike, StrikePhase Phase, byte Swing) Unpack(byte packed)
    {
        int all = (packed - 1) / Swings.Length;
        return packed == 0 || all / 3 > (int)Strike.Leap ? default : ((Strike)(all / 3), (StrikePhase)(all % 3 + 1), Swings[(packed - 1) % Swings.Length]);
    }
}
