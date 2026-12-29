using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Whom the guns of an island are for, and when they fire. Only where someone stands behind them.</summary>
public enum Defense : byte
{
    /// <summary>There are none.</summary>
    None,
    /// <summary>They fire at whoever comes near, in the air or on the ground.</summary>
    Approach,
    /// <summary>They keep silent until someone sets foot on the island.</summary>
    Landing,
    /// <summary>They fire at whoever comes flying. Who gets through has earned their respect, and may land.</summary>
    Gauntlet,
    /// <summary>The first shot only warns. Who then stays near is their enemy.</summary>
    Warning,
    /// <summary>They only fire at ships. Someone who comes alone is not worth a ball.</summary>
    Ships,
    /// <summary>All fire at once, and then all of them have to load.</summary>
    Volley,
    /// <summary>Peaceful people have them, against pirates.</summary>
    Watch,
}

/// <summary>What guns an island has.</summary>
public enum Armament : byte { Cannons, Ballistas, Both }

/// <summary>What a gun stands on.</summary>
public enum Emplacement : byte { Bastion, Platform, Earthwork }

/// <summary>A gun that belongs to an island.</summary>
/// <param name="At">The middle of what it stands on, on top. It turns around this.</param>
/// <param name="Yaw">Which way it looks while nobody aims it, away from the middle of the island.</param>
/// <param name="Bolts">Whether it is a ballista and no cannon.</param>
/// <param name="Room">How far from the middle someone is still on top of it.</param>
public readonly record struct GunSpot(Vector3 At, float Yaw, bool Bolts, float Room)
{
    /// <summary>What the barrel turns around, above the ground, and how far its end is from there.</summary>
    public const float Pivot = 1.35f, Muzzle = 1.9f;
    /// <summary>How far it turns to each side, and how far down and up it aims, in radians. Whoever is close below it is safe from it.</summary>
    public const float Turn = 2.1f, Lowest = -0.32f, Highest = 0.62f;
    /// <summary>How far they shoot. Everyone this close sees the ball.</summary>
    public const float Reach = 130f;

    public Vector3 Middle => At + new Vector3(0f, Pivot, 0f);
    /// <summary>Where whoever fires it stands, looking the same way.</summary>
    public Vector2 Post => new Vector2(At.X, At.Z) - new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw)) * 1.5f;

    /// <summary>Which way a barrel points, measured like <see cref="Yaw"/>.</summary>
    public static Vector3 Way(float yaw, float pitch) => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>How to aim to hit something that moves, or null if the gun can't be turned that way.</summary>
    /// <param name="speed">Of what it shoots.</param>
    /// <param name="at">Where the other is, measured from the island like the gun.</param>
    /// <param name="moving">How they move, as seen from the island.</param>
    /// <param name="later">In how many seconds it fires.</param>
    public (float Yaw, float Pitch)? Towards(float speed, Vector3 at, Vector3 moving, float later = 0f)
    {
        var middle = Middle;
        float pitch = 0f, seconds = 0f;
        Vector3 to = at - middle;
        for (int i = 0; i < 5; i++)
        {
            to = at + moving * (later + seconds) - middle;
            float far = MathF.Max(0.1f, new Vector2(to.X, to.Z).Length());
            seconds = far / (speed * MathF.Cos(pitch));
            pitch = Math.Clamp(MathF.Atan2(to.Y + ArrowFlight.Gravity / 2f * seconds * seconds, far), -1.4f, 1.4f);
        }
        float yaw = MathF.Atan2(to.X, to.Z);
        return pitch is >= Lowest and <= Highest && MathF.Abs(MathF.IEEERemainder(yaw - Yaw, MathF.Tau)) <= Turn ? (yaw, pitch) : null;
    }
}

/// <summary>Which islands have guns, and what for.</summary>
public static class Arms
{
    /// <summary>How many of a hundred places of each kind have guns, if those who live there would fire them.</summary>
    public static int ShareOf(IslandTheme theme, bool hostile) => theme switch
    {
        IslandTheme.Fortress => 100,
        // Nothing to defend, or no room for it
        IslandTheme.Vault or IslandTheme.Wild or IslandTheme.Lone or IslandTheme.Labyrinth => 0,
        IslandTheme.Stockade => 80, IslandTheme.Castle => hostile ? 70 : 45, IslandTheme.Prison => 60, IslandTheme.Harbor => hostile ? 55 : 45, IslandTheme.Palace or IslandTheme.City => hostile ? 45 : 30,
        IslandTheme.Foundry or IslandTheme.Battlefield or IslandTheme.Wreck or IslandTheme.Mine => hostile ? 45 : 20, _ => hostile ? 25 : 7,
    };

    /// <summary>What people with guns do with them, in shares.</summary>
    public static (Defense Defense, int Share)[] Among(IslandFolk folk) => folk switch
    {
        // Stone needs none, and wolves have no use for them.
        IslandFolk.Nobody or IslandFolk.Haunted or IslandFolk.Moonstruck => [],
        // Nobody who fights with honor shoots at someone who stands before them.
        IslandFolk.Warlike => [(Defense.Gauntlet, 60), (Defense.Ships, 40)],
        // They want coins from whoever comes, so the way to them has to be free.
        IslandFolk.Greedy => [(Defense.Ships, 100)],
        _ when Folks.Banded(folk) => [(Defense.Approach, 28), (Defense.Landing, 26), (Defense.Volley, 18), (Defense.Warning, 16), (Defense.Ships, 12)],
        _ => [(Defense.Watch, 100)],
    };

    public static Defense DefenseOf(IslandTheme theme, IslandFolk folk, uint seed)
    {
        var all = Among(folk);
        var dice = new Dice(seed ^ 0xCA220E5u);
        if (all.Length == 0 || dice.Next(100) >= ShareOf(theme, !Folks.Settled(folk)))
            return Defense.None;
        int roll = dice.Next(all.Sum(a => a.Share));
        foreach (var (what, share) in all)
            if ((roll -= share) < 0)
                return what;
        return Defense.None;
    }

    public static Armament ArmamentOf(uint seed) => new Dice(seed ^ 0xBA115u).Next(5) switch { 0 or 1 => Armament.Cannons, 2 => Armament.Ballistas, _ => Armament.Both };

    /// <summary>What someone who comes near would want to know, or nothing.</summary>
    public static string Named(Defense defense, Armament armament)
    {
        string guns = armament switch { Armament.Cannons => "cannons", Armament.Ballistas => "ballistas", _ => "cannons and ballistas" };
        return defense switch
        {
            Defense.Approach => $"Its {guns} fire at whoever comes near", Defense.Landing => $"Its {guns} are silent until someone sets foot on it", Defense.Gauntlet => $"Its {guns} fire at whoever flies there, but not at whoever has landed",
            Defense.Warning => $"Its {guns} fire one shot as a warning", Defense.Ships => $"Its {guns} are for ships only", Defense.Volley => $"Its {guns} all fire at once", Defense.Watch => $"Its {guns} keep pirates away", _ => "",
        };
    }
}
