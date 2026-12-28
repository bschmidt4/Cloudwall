using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>How something in hand moves whoever holds it.</summary>
public enum EngineDoes : byte
{
    None,
    /// <summary>Pushes them to where they look, for as long as they hold the button.</summary>
    Jet,
    /// <summary>Throws them to where they look, once for each press.</summary>
    Kick,
    /// <summary>Carries them up slowly, or holds them there.</summary>
    Lift,
}

/// <param name="Push">How hard a jet pushes in meters per second each second, how fast a kick throws, or how fast one that lifts rises.</param>
/// <param name="Lasts">For how many ticks it works. It fills up again on the ground.</param>
public sealed record EngineKind(EngineDoes Does, float Push, int Lasts)
{
    /// <summary>What each kick takes of that.</summary>
    public const int KickTakes = 25;
    /// <summary>How much of their speed it takes from someone who lands with it in hand, or flying as high as it can would kill them.</summary>
    public const float Catches = 17f;
}

public static partial class Locomotion
{
    /// <summary>What an engine never makes someone faster than. Hits are checked against where people were, and nobody may get too far from there.</summary>
    private const float JetFastest = 15f, JetClimb = 9f;
    /// <summary>How many ticks' worth come back in each tick on the ground.</summary>
    private const int Refills = 2;
    private const byte BetweenKicks = 9;

    /// <summary>Whether someone's engine runs in this step. Call before they are moved, as it lifts them off the ground.</summary>
    private static bool StartEngine(ref MoveState s, in PlayerInput input, bool clicked, bool free)
    {
        if (s.Grounded || s.Swimming)
            s.EngineSpent = (ushort)Math.Max(0, s.EngineSpent - Refills);
        if (s.Engine == EngineDoes.None || !free || (input.Buttons & Buttons.Attack) == 0)
            return false;
        if (s.Engine == EngineDoes.Kick ? !clicked || s.AttackCooldown > 0 || s.EngineSpent + EngineKind.KickTakes > s.EngineLasts : s.EngineSpent >= s.EngineLasts)
            return false;
        // Refilling while it runs would make hopping along free.
        s.EngineSpent = (ushort)(s.EngineSpent + (s.Engine == EngineDoes.Kick ? EngineKind.KickTakes : 1));
        s.Disarm();
        return s.Thrusting = true;
    }

    /// <summary>A kick is over in one step, which others would not be told of every time. So it shows for a few more.</summary>
    internal static bool JustKicked(in MoveState s) => s.Engine == EngineDoes.Kick && s.EngineSpent > 0 && !s.Grounded && s.AttackCooldown is > BetweenKicks - 4 and <= BetweenKicks;

    /// <summary>Changes how fast someone moves by their engine.</summary>
    private static void Push(ref MoveState s, in PlayerInput input, ref Vector3 horizontal, ref float vertical)
    {
        const float dt = SimConfig.TickDelta;
        float power = s.EnginePush / 10f;
        s.Facing = input.YawRadians;
        if (s.Engine == EngineDoes.Lift)
        {
            vertical = vertical < power ? MathF.Min(power, vertical + (Gravity + 30f) * dt) : vertical;
            return;
        }
        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        (float up, float along) = MathF.SinCos(input.PitchRadians);
        // A little up from where they look, or looking straight ahead would only drive them into the ground.
        Vector3 way = Vector3.Normalize(new Vector3(-sin * along, up + 0.45f, -cos * along));
        if (s.Engine == EngineDoes.Kick)
        {
            s.AttackCooldown = BetweenKicks;
            horizontal = Shorten(horizontal * 0.4f + new Vector3(way.X, 0f, way.Z) * power, JetFastest);
            vertical = Math.Clamp(MathF.Max(vertical * 0.3f, 0f) + way.Y * power, -MaxFallSpeed, JetClimb * 1.3f);
            return;
        }
        // Whoever is faster already stays as fast, but gets no faster.
        horizontal = Shorten(horizontal + new Vector3(way.X, 0f, way.Z) * (power * dt), MathF.Max(JetFastest, horizontal.Length()));
        if (vertical < JetClimb)
            vertical = MathF.Min(JetClimb, vertical + (way.Y * power + 0.5f * Gravity) * dt);
    }

    private static Vector3 Shorten(Vector3 v, float most) => v.Length() is var length && length > most ? v * (most / length) : v;
}
