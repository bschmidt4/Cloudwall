using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

/// <summary>Snowballs: formed wherever snow lies, thrown like any other ball, and gone when they hit something. They hurt nobody.</summary>
public static class Snowball
{
    /// <summary>How many someone forms at once, and how long that takes.</summary>
    public const int Handful = 2, Ticks = SimConfig.TickRate;
    /// <summary>Away from the snow, one after the other melts.</summary>
    public const int MeltTicks = 8 * SimConfig.TickRate;
    /// <summary>How far down someone looks who wants one. Otherwise nobody could walk through snow without being asked.</summary>
    public const float LooksDown = -0.5f;
    /// <summary>From how near others see it.</summary>
    public const float Seen = 60f;

    public static readonly OrbKind Flies = new(0f, 21f, 1.5f, 0, 0f, null);
    public static readonly SpellKind Throw = new(Spell.Toss, 3, 0.45f, Strength: 1f, Speed: Flies.Speed);

    /// <summary>Whether someone stands in snow and has their hands free for it.</summary>
    /// <param name="island">The island they are on, if any.</param>
    public static bool CanForm(in MoveState s, ICollisionWorld? world, IslandShape? island) =>
        s.Grounded && s.Burden == Burden.None && s.Down == 0 && s.Dodge == 0 && s.Stagger == 0 && s.Rope == 0f && s.Hex == Hex.None && !Deed.Handless(s.Now)
        && (s.Flags & (MoveFlags.Climbing | MoveFlags.Swimming | MoveFlags.Guarding | MoveFlags.Winding | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Dodging)) == 0
        && s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z < 9f
        && (s.Frame == 0 ? world?.OnSnow(s.Position) == true
            : island is { Biome: Biome.Mountains } && MathF.Abs(island.GroundAt(s.Position.X, s.Position.Z) - s.Position.Y) < 0.5f && !(island.WaterAt(s.Position.X, s.Position.Z, out _) > s.Position.Y) && !island.Sheltered(s.Position));

    /// <summary>Whether what someone holds leaves room for one: nothing, or others.</summary>
    public static bool Fits(Pack pack, int hand) => pack.KindIn(hand) is not { } held || held.Snow && pack.Slots[hand].Count < held.Stack;

    /// <summary>How fast to throw one so that it comes down at a place.</summary>
    public static Vector3 Lob(Vector3 from, Vector3 to)
    {
        float seconds = MathF.Max(0.25f, Vector3.Distance(from, to) / 13f);
        return (to - from) / seconds + new Vector3(0f, 0.5f * ArrowFlight.Gravity * Flies.Weight * seconds, 0f);
    }
}
