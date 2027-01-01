using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>The first eight are also sent to everyone who can see the character.</summary>
[Flags]
public enum MoveFlags : uint
{
    None = 0,
    Grounded = 1,
    Sprinting = 2,
    /// <summary>Lies on the ground after a heavy blow, and can do nothing until <see cref="MoveState.Down"/> is over.</summary>
    Down = 4,
    AttackHeld = 8,
    /// <summary>Holding on to a wall. Facing points into it.</summary>
    Climbing = 16,
    Swimming = 32,
    Guarding = 64,
    /// <summary>Raises a weapon to strike.</summary>
    Winding = 128,
    JumpHeld = 256,
    /// <summary>Ran out of stamina: no sprinting or climbing until some of it is back.</summary>
    Exhausted = 512,
    /// <summary>Ate something that brings stamina back faster. Set by the server.</summary>
    Tireless = 1024,
    DodgeHeld = 2048,
    /// <summary>Lost their balance for a moment, and can only stumble around.</summary>
    Staggered = 4096,
    /// <summary>In the part of a dodge where nothing hits.</summary>
    Dodging = 8192,
    /// <summary>The last strike was a heavy one.</summary>
    Heavy = 16384,
    /// <summary>Hangs from an open glider.</summary>
    Gliding = 32768,
    /// <summary>Stands on their shield and slides along the ground, or flies off a bump on it.</summary>
    Surfing = 65536,
    /// <summary>Walks low and slowly. Animals and enemies notice them much later.</summary>
    Crouching = 131072,
}

/// <summary>What someone can stop blows with. Set by the server, from what they hold and wear.</summary>
public enum Guard : byte { None, Weapon, Shield }

/// <summary>
/// Everything needed to simulate one character's next tick. Position and velocity are relative to
/// <see cref="Frame"/>: 0 is the mainland, anything else is a moving island or ship.
/// </summary>
public struct MoveState()
{
    public ushort Frame;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Facing;
    public MoveFlags Flags;
    /// <summary>Ticks until the character may attack again.</summary>
    public byte AttackCooldown;
    public ushort Stamina = Locomotion.MaxStamina;
    /// <summary>Percent slower than usual, because of a heavy pack. Set by the server.</summary>
    public byte Slow;
    /// <summary>Percent slower than that, because of what is in the cart they pull. Half as much on a road, and half as much for a horse. Set by the server.</summary>
    public byte Load;
    /// <summary>Ticks since standing on something, or 255 if jumping is no longer allowed.</summary>
    public byte AirTicks;
    /// <summary>For this many more ticks, the character still jumps as soon as it can.</summary>
    public byte JumpWait;
    /// <summary>What they have hold of. The server decides when that starts. It can end by itself, such as in deep water.</summary>
    public Burden Burden;
    /// <summary>What they row, while they do.</summary>
    public BoatKind Boat;
    /// <summary>The cart they pull, and where its wheels are. Meaningless otherwise.</summary>
    public uint Cart;
    public Vector3 Axle;

    /// <summary>What they fly on, see <see cref="FlyerKind"/>. Meaningless otherwise, like the next three.</summary>
    public uint Flyer;
    /// <summary>For how many more ticks it can fly.</summary>
    public ushort FlyerBreath;
    /// <summary>For how many more ticks it tries to throw them off, or 0 if it carries them.</summary>
    public ushort Buck;
    /// <summary>How many percent of its health it has left. Set by the server.</summary>
    public byte FlyerHealth;

    /// <summary>For this many more ticks they lie on the ground.</summary>
    public byte Down;

    /// <summary>Ticks between strikes with the weapon in hand, or 0 if it is none. Set by the server.</summary>
    public byte SwingTicks;
    public Guard Guard;
    /// <summary>Ticks until the bow in hand is fully drawn, <see cref="NoArrow"/> without arrows, or 0 without a bow. Set by the server.</summary>
    public byte DrawTicks;
    public const byte NoArrow = byte.MaxValue;
    /// <summary>For how many ticks they have been raising a weapon or drawing a bow, or 0.</summary>
    public byte Windup;
    /// <summary>What they strike with, or did last.</summary>
    public Strike Strike;
    /// <summary>For how many more ticks the weapon is on its way before it lands, or 0. <see cref="Windup"/> goes on until then.</summary>
    public byte Falls;
    /// <summary>For how many more ticks they can do nothing else after a strike.</summary>
    public byte Rests;
    /// <summary>For how many more ticks they keep their face to the other after a strike, a blow or a guard, whichever way they walk.</summary>
    public byte Alert;
    public const byte AlertTicks = 3 * SimConfig.TickRate;
    /// <summary>The strike that follows as soon as they can, plus one, or 0.</summary>
    public byte Next;
    /// <summary>Which of the keys for a thrust and an overhead strike were down in the last tick, whatever they could do with them.</summary>
    public byte KeysHeld;
    /// <summary>For how many ticks they have been guarding, or 0.</summary>
    public byte Guarded;
    /// <summary>For this many more ticks, a new guard comes too soon to parry with.</summary>
    public byte GuardRest;
    /// <summary>Ticks left of a dodge.</summary>
    public byte Dodge;
    /// <summary>For this many more ticks they stumble.</summary>
    public byte Stagger;
    /// <summary>How many tenths of a meter the glider they carry flies for each one it sinks, or 0 without one. Set by the server.</summary>
    public byte Glider;
    /// <summary>How many percent more stamina they have than others, and how much faster they run. Set by the server.</summary>
    public byte Breath, Fleet;
    /// <summary>What the staff in hand does. Set by the server, like the next three.</summary>
    public Spell Spell;
    /// <summary>How much stamina that takes.</summary>
    public ushort SpellCost;
    /// <summary>How far it jumps, in tenths of a meter.</summary>
    public byte SpellReach;
    /// <summary>For how many ticks no staff can be used afterwards.</summary>
    public byte SpellRest;
    /// <summary>For this many more ticks no staff can be used.</summary>
    public byte SpellWait;
    /// <summary>
    /// Whether the attack button was down in the last tick, whatever they could do with it. Staffs need a new press, and unlike
    /// <see cref="MoveFlags.AttackHeld"/> this stays set for someone who holds the button while they lie on the ground or change what they hold.
    /// </summary>
    public bool ClickHeld;
    /// <summary>What someone can do who ate a strange fruit. Set by the server, like the next four.</summary>
    public Spell Gift;
    /// <summary>How much stamina that takes, or <see cref="NoPrice"/> if they lack something else it takes.</summary>
    public ushort GiftCost;
    /// <summary>How far it jumps in tenths of a meter, or how fast it leaps in tenths of a meter per second.</summary>
    public byte GiftReach;
    /// <summary>For how many ticks it can't be done again, and for how many it stays on them.</summary>
    public ushort GiftRest, GiftTicks;
    /// <summary>How many of each are left.</summary>
    public ushort GiftWait, GiftFor;
    /// <summary>Whether its button was down in the last tick. Each time needs a new press.</summary>
    public bool GiftHeld;
    /// <summary>How often it can be done before it has to rest, plus <see cref="Alone"/> if it goes off by itself and no button does it. Set by the server.</summary>
    public byte GiftCharges;
    public const byte Alone = 8;
    public readonly int GiftTimes => Math.Max(1, GiftCharges & 7);
    public readonly bool GiftAlone => (GiftCharges & Alone) != 0;
    /// <summary>How many of those are used up.</summary>
    public byte GiftSpent;
    /// <summary>What someone else's power does to them, and for how many more ticks. Only the server decides when that begins.</summary>
    public Hex Hex;
    public ushort HexFor;
    /// <summary>Whether they did it in the very last step. Not sent.</summary>
    public bool Gifted;
    public const ushort NoPrice = ushort.MaxValue;
    /// <summary>Whether what they did stays on them.</summary>
    public readonly bool Under(Spell deed) => GiftFor > 0 && Gift == deed;
    public readonly bool Under(Hex hex) => HexFor > 0 && Hex == hex;
    /// <summary>The deed that is on them now, or none.</summary>
    public readonly Spell Now => GiftFor > 0 ? Gift : Spell.None;
    /// <summary>Whether they have rested and have what it takes.</summary>
    public readonly bool GiftReady => Gift != Spell.None && GiftWait == 0 && (GiftCost == 0 || !Has(MoveFlags.Exhausted) && Stamina >= GiftCost);
    /// <summary>How the engine in hand moves them. Set by the server, like the next two.</summary>
    public EngineDoes Engine;
    /// <summary>How hard, in tenths, and for how many ticks at most.</summary>
    public ushort EnginePush, EngineLasts;
    /// <summary>How many of those are used up. It comes back on the ground.</summary>
    public ushort EngineSpent;
    /// <summary>Whether it moved them in the very last step. Not sent.</summary>
    public bool Thrusting;
    /// <summary>How long the rope of the grapple in hand is, in meters, or 0 without one. Set by the server.</summary>
    public byte Grapple;
    /// <summary>How far they can be from the hook that holds, or 0 if none does.</summary>
    public float Rope;
    /// <summary>What the hook holds on to moves with this island, or the land.</summary>
    public ushort HookFrame;
    /// <summary>Where the hook is, measured from there.</summary>
    public Vector3 Hook;
    /// <summary>
    /// How fast a rope drags them to <see cref="Hook"/>, in meters per second, as long as its bolt is through them, or 0. Once they are there they hang from
    /// it, <see cref="Rope"/> below. Only the server decides when that begins and ends.
    /// </summary>
    public byte Speared;
    /// <summary>A full bar.</summary>
    public readonly ushort MostStamina => (ushort)(Locomotion.MaxStamina * (100 + Breath) / 100);

    /// <summary>What others see. Five things that need no bit of their own are pairs that never happen otherwise.</summary>
    public readonly byte Seen => (byte)((byte)Flags | (byte)(Has(MoveFlags.Staggered) ? MoveFlags.Guarding | MoveFlags.Winding : 0)
        | (byte)(Has(MoveFlags.Dodging) ? MoveFlags.Down | MoveFlags.Sprinting : 0)
        | (byte)(Has(MoveFlags.Gliding) ? MoveFlags.Climbing | MoveFlags.Swimming : 0)
        | (byte)(Has(MoveFlags.Surfing) ? MoveFlags.Swimming | MoveFlags.Guarding : 0)
        | (byte)(Has(MoveFlags.Crouching) ? MoveFlags.Climbing | MoveFlags.Down : 0));

    /// <summary>Whether they are in the middle of a strike with a weapon, and have to go through with it.</summary>
    public readonly bool Committed => Rests > 0 || Windup > 0 && DrawTicks == 0;
    public readonly StrikePhase Phase => Rests > 0 ? StrikePhase.Follows : Windup == 0 || DrawTicks > 0 ? StrikePhase.None : Falls > 0 ? StrikePhase.Falls : StrikePhase.Raises;
    /// <summary>Whether they strike with bare hands. Set by the server.</summary>
    public bool Fists;
    /// <summary>What others see of a strike.</summary>
    public readonly byte SeenStrike => Phase == StrikePhase.None ? (byte)0 : Strikes.Pack(Strike, Phase, SwingTicks);

    public static MoveFlags FromSeen(byte seen)
    {
        const MoveFlags dazed = MoveFlags.Guarding | MoveFlags.Winding, dodging = MoveFlags.Down | MoveFlags.Sprinting, gliding = MoveFlags.Climbing | MoveFlags.Swimming, surfing = MoveFlags.Swimming | MoveFlags.Guarding, crouching = MoveFlags.Climbing | MoveFlags.Down;
        var flags = (MoveFlags)seen;
        if ((flags & crouching) == crouching)
            flags = flags & ~crouching | MoveFlags.Crouching;
        if ((flags & dazed) == dazed)
            flags = flags & ~dazed | MoveFlags.Staggered;
        if ((flags & dodging) == dodging)
            flags = flags & ~dodging | MoveFlags.Dodging;
        if ((flags & gliding) == gliding)
            flags = flags & ~gliding | MoveFlags.Gliding;
        if ((flags & surfing) == surfing)
            flags = flags & ~surfing | MoveFlags.Surfing;
        return flags;
    }

    /// <summary>Makes someone lose their balance, and whatever they were about to do.</summary>
    public void Daze(byte ticks)
    {
        Stagger = Math.Max(Stagger, ticks);
        Set(MoveFlags.Staggered, true);
        Set(MoveFlags.Surfing, false);
        Disarm();
    }

    /// <summary>Ends a strike, guard or dodge that is under way.</summary>
    internal void Disarm()
    {
        if (Guarded > 0)
            GuardRest = CombatRules.GuardRestTicks;
        (Windup, Guarded, Dodge, Falls, Rests, Next) = (0, 0, 0, 0, 0, 0);
        Set(MoveFlags.Winding | MoveFlags.Guarding | MoveFlags.Dodging, false);
    }

    /// <summary>A blow spoils a strike that is still being prepared.</summary>
    public void Flinch()
    {
        if (Windup == 0)
            return;
        // Or whoever keeps the button down would have it up again at once.
        AttackCooldown = Math.Max(AttackCooldown, CombatRules.FlinchTicks);
        Daze(CombatRules.SpoiledTicks);
    }

    /// <summary>Drags someone along, who stays on their feet.</summary>
    public void Tug(Vector3 velocity)
    {
        Velocity = velocity;
        Set(MoveFlags.Climbing | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Grounded, false);
        AirTicks = byte.MaxValue;
    }

    /// <summary>A blow pushes someone, who stays on their feet and on the ground.</summary>
    public void Shove(Vector3 velocity)
    {
        if (Burden == Burden.None && !Climbing && !Swimming && !Gliding && Down == 0)
            Velocity += velocity with { Y = 0f };
    }

    /// <summary>Throws someone off their feet.</summary>
    public void Knock(Vector3 velocity, byte ticks)
    {
        Velocity += velocity;
        Down = Math.Max(Down, ticks);
        Set(MoveFlags.Down, true);
        Set(MoveFlags.Climbing | MoveFlags.Sprinting | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Crouching, false);
        Disarm();
        if (velocity.Y > 0f)
        {
            Set(MoveFlags.Grounded, false);
            AirTicks = byte.MaxValue;
        }
    }

    /// <summary>Forgets what someone was doing, such as when they log in again.</summary>
    public void Calm()
    {
        Flags &= MoveFlags.Grounded | MoveFlags.Climbing | MoveFlags.Swimming;
        Set(MoveFlags.Exhausted, Stamina < MostStamina / 3);
        (Down, Stagger, Windup, Guarded, GuardRest, Dodge, GiftFor, HexFor, Hex) = (0, 0, 0, 0, 0, 0, 0, 0, Hex.None);
        (Falls, Rests, Next, Alert) = (0, 0, 0, 0);
        Unhook();
    }

    /// <summary>Lets go of the rope.</summary>
    public void Unhook() => (Rope, HookFrame, Hook, Speared) = (0f, 0, default, 0);

    /// <summary>A bolt goes through them, and its rope drags them somewhere.</summary>
    /// <param name="far">How much rope there is.</param>
    public void Spear(ushort frame, Vector3 to, byte speed, float far)
    {
        Unhook();
        Disarm();
        (HookFrame, Hook, Speared, Rope) = (frame, to, speed, far);
        Set(MoveFlags.Climbing | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Sprinting | MoveFlags.Swimming, false);
    }

    public void LetGo() => (Burden, Cart, Axle, Flyer, FlyerBreath, Buck, FlyerHealth) = (Burden.None, 0, default, 0, 0, 0, 0);

    /// <summary>Lets go of a cart, but stays on the horse that pulled it.</summary>
    public void Unhitch() => (Burden, Cart, Axle) = (Burden == Burden.Team ? Burden.Horse : Burden.None, 0, default);

    /// <summary>1 is full speed.</summary>
    public readonly float Pace => PaceOn(road: false);
    public readonly float PaceOn(bool road) => 1f - Math.Min(90f, Slow / (Burden.Rides() ? 2f : 1f) + Load / ((road ? 2f : 1f) * (Burden == Burden.Team ? 2f : 1f))) / 100f;
    /// <summary>What weight leaves of a glider's reach. It counts half as much as on foot, or the wind that carries the heaviest home would carry others too high to get down in time.</summary>
    public readonly float GlidePace => GlidePaceAt(Slow);
    public static float GlidePaceAt(int slow) => 1f - slow / 200f;
    public readonly bool Grounded => Has(MoveFlags.Grounded);
    public readonly bool Climbing => Has(MoveFlags.Climbing);
    public readonly bool Gliding => Has(MoveFlags.Gliding);
    public readonly bool Surfing => Has(MoveFlags.Surfing);
    public readonly bool Crouching => Has(MoveFlags.Crouching);
    public readonly bool Swimming => Has(MoveFlags.Swimming);

    public readonly bool Has(MoveFlags flag) => (Flags & flag) != 0;
    public void Set(MoveFlags flag, bool on) => Flags = on ? Flags | flag : Flags & ~flag;

    /// <summary>Uses stamina. At zero the character is exhausted.</summary>
    public void Spend(int amount)
    {
        Stamina = (ushort)Math.Max(0, Stamina - amount);
        if (Stamina == 0)
            Set(MoveFlags.Exhausted, true);
    }

    /// <summary>For testing: all of the breath there can be.</summary>
    public void Refresh()
    {
        Stamina = MostStamina;
        Set(MoveFlags.Exhausted, false);
    }

    internal void Recover(int amount)
    {
        Stamina = (ushort)Math.Min(MostStamina, Stamina + (Has(MoveFlags.Tireless) ? 2 * amount : amount));
        if (Stamina >= MostStamina / 3)
            Set(MoveFlags.Exhausted, false);
    }

    public readonly void Write(PacketWriter w)
    {
        w.UInt16(Frame);
        w.Vector3(Position);
        w.Vector3(Velocity);
        w.Single(Facing);
        w.UInt32((uint)Flags);
        w.Byte(AttackCooldown);
        w.UInt16(Stamina);
        w.Byte(Slow);
        w.Byte(Load);
        w.Byte(AirTicks);
        w.Byte(JumpWait);
        w.Byte(Down);
        w.Byte(SwingTicks);
        w.Byte((byte)Guard);
        w.Byte(DrawTicks);
        w.Byte(Windup);
        w.Byte((byte)((byte)Strike | Next << 3 | KeysHeld << 6));
        w.Bool(Fists);
        w.Byte(Falls);
        w.Byte(Rests);
        w.Byte(Alert);
        w.Byte(Guarded);
        w.Byte(GuardRest);
        w.Byte(Dodge);
        w.Byte(Stagger);
        w.Byte(Glider);
        w.Byte(Breath);
        w.Byte(Fleet);
        w.Byte(SpellWait);
        w.Byte((byte)((byte)Spell | (ClickHeld ? 128 : 0)));
        if (Spell != Spell.None)
        {
            w.UInt16(SpellCost);
            w.Byte(SpellReach);
            w.Byte(SpellRest);
        }
        w.Byte((byte)((byte)Gift | (GiftHeld ? 128 : 0)));
        w.UInt16(GiftWait);
        if (Gift != Spell.None)
        {
            w.UInt16(GiftCost);
            w.Byte(GiftReach);
            w.UInt16(GiftRest);
            w.UInt16(GiftTicks);
            w.UInt16(GiftFor);
            w.Byte((byte)(GiftCharges | GiftSpent << 4));
        }
        w.UInt16(HexFor);
        if (HexFor > 0)
            w.Byte((byte)Hex);
        w.Byte((byte)Engine);
        w.UInt16(EngineSpent);
        if (Engine != EngineDoes.None)
        {
            w.UInt16(EnginePush);
            w.UInt16(EngineLasts);
        }
        w.Byte(Speared);
        if (Speared > 0)
        {
            w.Single(Rope);
            w.UInt16(HookFrame);
            w.Vector3(Hook);
        }
        w.Byte(Grapple);
        if (Grapple > 0 && Speared == 0)
        {
            w.Single(Rope);
            if (Rope > 0f)
            {
                w.UInt16(HookFrame);
                w.Vector3(Hook);
            }
        }
        w.Byte((byte)Burden);
        if (Burden == Burden.Boat)
            w.Byte((byte)Boat);
        if (Burden == Burden.Flyer)
        {
            w.VarUInt(Flyer);
            w.UInt16(FlyerBreath);
            w.UInt16(Buck);
            w.Byte(FlyerHealth);
        }
        if (!Burden.Pulls())
            return;
        w.VarUInt(Cart);
        w.Vector3(Axle);
    }

    public static MoveState Read(ref PacketReader r)
    {
        var s = ReadBasics(ref r);
        (s.Strike, s.Next, s.KeysHeld) = ((Strike)(s.KeysHeld & 7), (byte)(s.KeysHeld >> 3 & 7), (byte)(s.KeysHeld >> 6 & 3));
        byte spell = r.Byte();
        (s.Spell, s.ClickHeld) = ((Spell)(spell & 127), spell >= 128);
        if (s.Spell != Spell.None)
            (s.SpellCost, s.SpellReach, s.SpellRest) = (r.UInt16(), r.Byte(), r.Byte());
        byte gift = r.Byte();
        (s.Gift, s.GiftHeld, s.GiftWait) = ((Spell)(gift & 127), gift >= 128, r.UInt16());
        if (s.Gift != Spell.None)
        {
            (s.GiftCost, s.GiftReach, s.GiftRest, s.GiftTicks, s.GiftFor) = (r.UInt16(), r.Byte(), r.UInt16(), r.UInt16(), r.UInt16());
            byte charges = r.Byte();
            (s.GiftCharges, s.GiftSpent) = ((byte)(charges & 15), (byte)(charges >> 4));
        }
        s.HexFor = r.UInt16();
        if (s.HexFor > 0)
            s.Hex = (Hex)r.Byte();
        (s.Engine, s.EngineSpent) = ((EngineDoes)r.Byte(), r.UInt16());
        if (s.Engine != EngineDoes.None)
            (s.EnginePush, s.EngineLasts) = (r.UInt16(), r.UInt16());
        s.Speared = r.Byte();
        if (s.Speared > 0)
            (s.Rope, s.HookFrame, s.Hook) = (r.Single(), r.UInt16(), r.Vector3());
        s.Grapple = r.Byte();
        if (s.Grapple > 0 && s.Speared == 0)
        {
            s.Rope = r.Single();
            if (s.Rope > 0f)
                (s.HookFrame, s.Hook) = (r.UInt16(), r.Vector3());
        }
        s.Burden = (Burden)r.Byte();
        if (s.Burden == Burden.Boat)
            s.Boat = (BoatKind)r.Byte();
        if (s.Burden == Burden.Flyer)
            (s.Flyer, s.FlyerBreath, s.Buck, s.FlyerHealth) = (r.VarUInt(), r.UInt16(), r.UInt16(), r.Byte());
        if (s.Burden.Pulls())
            (s.Cart, s.Axle) = (r.VarUInt(), r.Vector3());
        return s;
    }

    private static MoveState ReadBasics(ref PacketReader r) => new()
    {
        Frame = r.UInt16(),
        Position = r.Vector3(),
        Velocity = r.Vector3(),
        Facing = r.Single(),
        Flags = (MoveFlags)r.UInt32(),
        AttackCooldown = r.Byte(),
        Stamina = r.UInt16(),
        Slow = r.Byte(),
        Load = r.Byte(),
        AirTicks = r.Byte(),
        JumpWait = r.Byte(),
        Down = r.Byte(),
        SwingTicks = r.Byte(),
        Guard = (Guard)r.Byte(),
        DrawTicks = r.Byte(),
        Windup = r.Byte(),
        // Three things in one, which are taken apart afterwards
        KeysHeld = r.Byte(),
        Fists = r.Bool(),
        Falls = r.Byte(),
        Rests = r.Byte(),
        Alert = r.Byte(),
        Guarded = r.Byte(),
        GuardRest = r.Byte(),
        Dodge = r.Byte(),
        Stagger = r.Byte(),
        Glider = r.Byte(),
        Breath = r.Byte(),
        Fleet = r.Byte(),
        SpellWait = r.Byte(),
    };
}
