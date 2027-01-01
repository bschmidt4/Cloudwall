using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>What became of an arrow.</summary>
public enum ArrowEnd : byte
{
    /// <summary>Hit the ground, a tree or anything built.</summary>
    Stuck,
    Person,
    Animal,
    /// <summary>Fell into water or the void, or flew too long.</summary>
    Lost,
}

/// <summary>What it is that flies.</summary>
public enum ShotLook : byte { Arrow, Ball, Cannonball, Fire, FireArrow, Harpoon,
    /// <summary>A thing that was found and thrown. What it looks like is sent with it.</summary>
    Orb,
    /// <summary>A snowball. It hurts nobody.</summary>
    Snow }

/// <summary>The way of one arrow. It is a formula, so the server tells everyone once and they work out the rest.</summary>
/// <param name="Birth">The moment it was let go, as the archer saw the world then.</param>
/// <param name="Weight">How hard the ground pulls it, compared with an arrow.</param>
public readonly record struct ArrowFlight(double Birth, Vector3 From, Vector3 Velocity, float Weight = 1f)
{
    /// <summary>Less than what people fall with, or arrows would have to be aimed far above everything.</summary>
    public const float Gravity = 9.8f;
    public const int MostTicks = 6 * SimConfig.TickRate;
    /// <summary>How far past the edge of someone still hits them.</summary>
    public const float Slack = 0.08f;
    /// <summary>Arrows start beside the head, exactly where the camera looks past it. So they fly along the middle of the screen.</summary>
    public const float EyeHeight = 1.6f, Side = 0.45f;
    /// <summary>What a bow that is hardly drawn still gives an arrow of its speed.</summary>
    private const float LeastSpeed = 0.4f;
    private const float SpeedStep = 100f, BirthStep = 256f, WeightStep = 64f;

    public Vector3 At(double tick)
    {
        float t = Age(tick);
        return From + Velocity * t - new Vector3(0f, Weight * Gravity / 2f * t * t, 0f);
    }

    public Vector3 VelocityAt(double tick) => Velocity - new Vector3(0f, Weight * Gravity * Age(tick), 0f);

    private float Age(double tick) => (float)Math.Max(0.0, tick - Birth) * SimConfig.TickDelta;

    /// <summary>How much lower the eyes of someone are who crouches, and how high they are as a whole.</summary>
    public const float Crouched = 0.5f, CrouchedHeight = 1.3f;

    public static Vector3 Head(Vector3 feet, bool low = false) => feet + new Vector3(0f, low ? EyeHeight - Crouched : EyeHeight, 0f);
    public static Vector3 Shoulder(Vector3 feet, float yaw, bool low = false) => Head(feet, low) + new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw)) * Side;

    /// <summary>How far a bow is drawn: 1 at most.</summary>
    public static float Strength(int windup, int drawTicks) => drawTicks <= 0 ? 0f : Math.Clamp(windup / (float)drawTicks, 0f, 1f);

    /// <param name="carried">How fast the archer's island moves.</param>
    public static ArrowFlight Loose(double birth, Vector3 from, float yaw, float pitch, BowKind bow, float strength, Vector3 carried = default)
    {
        (float sin, float cos) = MathF.SinCos(yaw);
        (float up, float along) = MathF.SinCos(pitch);
        Vector3 velocity = new Vector3(-sin * along, up, -cos * along) * (bow.Speed * (LeastSpeed + (1f - LeastSpeed) * strength)) + carried;
        // Rounded as it travels over the network, so that everyone works out the same way.
        return new ArrowFlight(Math.Floor(birth * BirthStep) / BirthStep, from, new Vector3(Rounded(velocity.X), Rounded(velocity.Y), Rounded(velocity.Z)));
    }

    /// <summary>One that nobody draws or throws.</summary>
    public static ArrowFlight Launch(double birth, Vector3 from, Vector3 velocity, float weight = 1f) => new(birth, from, new Vector3(Rounded(velocity.X), Rounded(velocity.Y), Rounded(velocity.Z)), MathF.Round(weight * WeightStep) / WeightStep);

    private static float Rounded(float speed) => Packed(speed) / SpeedStep;
    private static short Packed(float speed) => (short)Math.Clamp(MathF.Round(speed * SpeedStep), short.MinValue, short.MaxValue);

    public void Write(PacketWriter w)
    {
        uint whole = (uint)Birth;
        w.UInt32(whole);
        w.Byte((byte)((Birth - whole) * BirthStep));
        w.Vector3(From);
        w.Int16(Packed(Velocity.X));
        w.Int16(Packed(Velocity.Y));
        w.Int16(Packed(Velocity.Z));
        w.Byte((byte)MathF.Round(Weight * WeightStep));
    }

    public static ArrowFlight Read(ref PacketReader r) => new(r.UInt32() + r.Byte() / (double)BirthStep, r.Vector3(),
        new Vector3(r.Int16() / SpeedStep, r.Int16() / SpeedStep, r.Int16() / SpeedStep), r.Byte() / WeightStep);

    /// <summary>Where on a short piece of its way an arrow touches someone, from 0 to 1, or null if it doesn't.</summary>
    /// <param name="from">Seen from their feet, at the moment when the arrow is there. The same goes for <paramref name="to"/>.</param>
    public static float? Meets(Vector3 from, Vector3 to, float radius, float height)
    {
        radius += Slack;
        Vector3 way = to - from;
        var flat = new Vector2(way.X, way.Z);
        float length = flat.LengthSquared();
        // Most are nowhere near.
        float nearest = length > 1e-6f ? Math.Clamp(-Vector2.Dot(new Vector2(from.X, from.Z), flat) / length, 0f, 1f) : 0f;
        if ((new Vector2(from.X, from.Z) + flat * nearest).LengthSquared() > radius * radius)
            return null;
        int steps = (int)MathF.Ceiling(way.Length() / 0.05f) + 1;
        for (int i = 0; i <= steps; i++)
        {
            Vector3 at = from + way * i / steps;
            at.Y -= Math.Clamp(at.Y, MathF.Min(radius, height / 2f), MathF.Max(height - radius, height / 2f));
            if (at.LengthSquared() <= radius * radius)
                return i / (float)steps;
        }
        return null;
    }

    /// <summary>Whoever sits on a horse can be hit together with it.</summary>
    public static (float Radius, float Height) SizeOf(in MoveState s) => s.Burden is Burden.Horse or Burden.Team ? (0.5f, Locomotion.RiderHeight) : s.Burden.Rides() ? (0.5f, 1.4f) : s.Burden == Burden.Flyer ? (0.45f, Locomotion.CapsuleHeight) : (Locomotion.CapsuleRadius * Wide(s), s.Down > 0 ? 0.7f : (s.Crouching ? CrouchedHeight : Locomotion.CapsuleHeight) * Wide(s));
    private static float Wide(in MoveState s) => s.Now switch { Spell.Tiny or Spell.Hare => 0.5f, Spell.Wolf => 0.7f, Spell.Giant => 1.4f, _ => 1f };
    /// <summary>How many times as large a strong animal is as others of its kind.</summary>
    public static float Grown(float strength) => 1f + 0.3f * (strength - 1f);
    public static (float Radius, float Height) SizeOf(CreatureKind kind, float grown) => SizeOf(kind) is var (radius, height) ? (radius * grown, height * grown) : default;
    /// <summary>For small ones a little more than what can be seen of them.</summary>
    private static (float Radius, float Height) SizeOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Rabbit => (0.3f, 0.6f), CreatureKind.Fowl => (0.32f, 0.65f), CreatureKind.Boar => (0.55f, 1f), CreatureKind.Wolf => (0.45f, 1f),
        CreatureKind.Bear => (0.8f, 1.6f), CreatureKind.Scorpion => (0.7f, 0.9f), CreatureKind.Cat => (0.5f, 0.95f), CreatureKind.Toad => (0.7f, 0.9f), CreatureKind.Lizard => (0.9f, 0.95f), CreatureKind.Trader or CreatureKind.Villager or CreatureKind.Guard or CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief => (0.4f, 1.8f), CreatureKind.Mule => (0.6f, 1.5f), CreatureKind.Mimic => (0.6f, 1.7f), CreatureKind.Snapper => (0.5f, 0.8f), CreatureKind.Horse => (0.6f, 1.7f), _ => (0.6f, 0.7f),
    };
}
