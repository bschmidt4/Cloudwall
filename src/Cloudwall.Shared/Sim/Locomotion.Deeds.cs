using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>How strange powers move people: their own, and those of others that are on them. What there is stands in Deeds.cs.</summary>
public static partial class Locomotion
{
    /// <summary>How fast a dash goes. How far depends on how long it lasts.</summary>
    public const float RushSpeed = 18f;
    private const float SoarSpeed = 9f, SlamSpeed = 32f, SlipAcceleration = 5f;
    /// <summary>For how long a stored power waits between two uses.</summary>
    public const ushort BetweenCharges = 12;

    /// <summary>What someone can still do with a hex on them.</summary>
    private static PlayerInput Bewitch(in MoveState s, in PlayerInput input)
    {
        if (s.Under(Spell.Dash) || s.Under(Spell.Ram) || s.Under(Spell.Slam))
            return input with { MoveX = 0, MoveY = 0, Buttons = Buttons.None };
        var allowed = Items.Deed.Handless(s.Now) && Items.Deed.Beast(s.Now) is null or CreatureKind.Rabbit ? input with { Buttons = input.Buttons & ~(Buttons.Attack | Buttons.Thrust | Buttons.Overhead | Buttons.Guard) } : input;
        return s.HexFor == 0 ? allowed : s.Hex switch
        {
            Hex.Confused => allowed with { MoveX = (sbyte)-Math.Max((sbyte)-127, allowed.MoveX), MoveY = (sbyte)-Math.Max((sbyte)-127, allowed.MoveY) },
            Hex.Rooted => allowed with { MoveX = 0, MoveY = 0, Buttons = allowed.Buttons & ~(Buttons.Jump | Buttons.Dodge | Buttons.Sprint) },
            Hex.Heavy => allowed with { Buttons = allowed.Buttons & ~(Buttons.Jump | Buttons.Dodge | Buttons.Sprint) },
            Hex.Slowed => allowed with { Buttons = allowed.Buttons & ~Buttons.Sprint },
            _ => allowed,
        };
    }

    /// <summary>Whether a hex keeps them where they are.</summary>
    private static bool Holds(in MoveState s) => s.Under(Hex.Frozen) || s.Under(Hex.Rooted) && Items.Deed.Of(s.Gift)?.Shape == Items.DeedShape.Move;

    /// <summary>Takes someone off the ground who has lost their weight.</summary>
    private static void Lift(ref MoveState s)
    {
        if (!s.Under(Hex.Adrift) || !s.Grounded)
            return;
        s.Set(MoveFlags.Grounded, false);
        (s.AirTicks, s.JumpWait) = (byte.MaxValue, 0);
        s.Velocity.Y = 5f;
    }

    /// <summary>How many times as fast as usual they are on their feet.</summary>
    private static float Quicker(in MoveState s) => s.Now switch
    {
        Spell.Swift => 1.5f, Spell.Wolf => 1.45f, Spell.Hare => 1.5f, Spell.Skate => 1.8f, Spell.Tiny => 1.2f, Spell.Giant => 0.85f, Spell.Bear => 0.9f, _ => 1f,
    };

    private static bool Slips(in MoveState s) => s.Under(Hex.Slippery) || s.Under(Spell.Skate);

    private static Vector3 Soar(in MoveState s, in PlayerInput input, Vector2 move)
    {
        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        float along = move.Y > 0f ? MathF.Cos(input.PitchRadians) : 1f;
        var way = new Vector3(move.X * cos - move.Y * along * sin, 0f, -move.X * sin - move.Y * along * cos) * (SoarSpeed * s.Pace);
        return Approach(new Vector3(s.Velocity.X, 0f, s.Velocity.Z), way, 30f * SimConfig.TickDelta);
    }

    private static float SoarUp(in MoveState s, in PlayerInput input, Vector2 move, bool rises)
    {
        float wanted = rises ? SoarSpeed * 0.6f : MathF.Max(0f, move.Y) * MathF.Sin(input.PitchRadians) * SoarSpeed;
        return s.Velocity.Y + Math.Clamp(wanted - s.Velocity.Y, -50f * SimConfig.TickDelta, 50f * SimConfig.TickDelta);
    }

    /// <summary>Takes what a power costs, and lets it rest if that was the last time in a row.</summary>
    public static void PayGift(ref MoveState s)
    {
        s.Disarm();
        if (s.GiftCost is > 0 and < MoveState.NoPrice)
            s.Spend(s.GiftCost);
        s.GiftFor = s.GiftTicks;
        s.GiftSpent++;
        if (s.GiftSpent < s.GiftTimes)
            s.GiftWait = (ushort)(BetweenCharges + s.GiftTicks);
        else
            (s.GiftWait, s.GiftSpent) = (s.GiftRest, 0);
    }

    /// <summary>Lets a power go off by itself. Only the server knows when. Along the axes of the world, as with a step.</summary>
    public static void GoOff(ref MoveState s, in PlayerInput input, ICollisionWorld world, FrameTable frames, double tick)
    {
        PayGift(ref s);
        Placed on = frames.At(s.Frame, tick);
        (s.Position, s.Velocity, s.Facing) = (on.Out(s.Position), on.Out(s.Velocity), on.FacingOut(s.Facing));
        if (s.Gift == Spell.Blink)
        {
            Blink(ref s, input, s.GiftReach / 10f, world, frames, tick);
            s.SpellWait = Math.Max(s.SpellWait, BetweenBlinks);
        }
        else
            MoveBy(ref s, input, world, frames, tick);
        Placed now = frames.At(s.Frame, tick);
        (s.Position, s.Velocity, s.Facing) = (now.In(s.Position), now.In(s.Velocity), now.FacingIn(s.Facing));
    }

    /// <summary>Moves someone the way their power does.</summary>
    /// <param name="input">Which way they look and go. Going sideways chooses the side.</param>
    private static void MoveBy(ref MoveState s, in PlayerInput input, ICollisionWorld world, FrameTable frames, double tick)
    {
        float yaw = input.YawRadians, reach = s.GiftReach / 10f;
        switch (s.Gift)
        {
            case Spell.Dash or Spell.Ram:
                // The way they go, or else look
                if (s.Gift == Spell.Dash && (input.MoveX != 0 || input.MoveY != 0))
                    yaw += MathF.Atan2(-input.MoveX, input.MoveY);
                s.Facing = yaw;
                s.Velocity = Forward(yaw) * RushSpeed;
                break;
            case Spell.Sidestep:
            {
                // To the side they go, or to the one with more room
                float side = input.MoveX != 0 ? -MathF.Sign(input.MoveX) : 0f;
                var best = s;
                float most = -1f;
                foreach (float way in side != 0f ? (ReadOnlySpan<float>)[side] : [-1f, 1f])
                {
                    var there = s;
                    Blink(ref there, new PlayerInput(0, 0, 0, (ushort)(int)MathF.Round((yaw + way * MathF.PI / 2f) / PlayerInput.YawToRadians), Buttons.None), reach, world, frames, tick);
                    float far = Vector3.Distance(frames.At(there.Frame, tick).ToWorld(there.Position), frames.At(s.Frame, tick).ToWorld(s.Position));
                    if (far > most + 0.1f)
                        (best, most) = (there, far);
                }
                s = best;
                break;
            }
            case Spell.Backflip:
                Off(ref s, Forward(yaw) * -reach + new Vector3(0f, 6.5f, 0f));
                break;
            case Spell.Airstep:
                Off(ref s, new Vector3(s.Velocity.X, 0f, s.Velocity.Z) + new Vector3(0f, reach, 0f));
                break;
            case Spell.Slam:
                Off(ref s, new Vector3(0f, -SlamSpeed, 0f));
                break;
            case Spell.Zip:
            {
                Vector3 eyes = frames.At(s.Frame, tick).ToWorld(s.Position) + new Vector3(0f, 1.6f, 0f);
                (float up, float along) = MathF.SinCos(input.PitchRadians);
                // A little over it, so that they land there
                Vector3 way = Forward(yaw) * along + new Vector3(0f, up, 0f);
                float far = world.Ray(eyes, eyes + way * reach, out var hit) ? Vector3.Distance(eyes, hit) : 0f;
                if (far > 0f)
                    Off(ref s, way * MathF.Min(20f, 5f + far) + new Vector3(0f, MathF.Min(6f, 2f + far * 0.3f), 0f));
                break;
            }
            case Spell.Soar:
                Off(ref s, s.Velocity with { Y = 4f });
                break;
            case Spell.Hare when s.Grounded:
                Off(ref s, s.Velocity with { Y = 5f });
                break;
        }
    }

    private static void Off(ref MoveState s, Vector3 velocity)
    {
        s.Velocity = velocity;
        s.Set(MoveFlags.Grounded, false);
        (s.AirTicks, s.JumpWait) = (byte.MaxValue, 0);
    }
}
