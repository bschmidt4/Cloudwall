using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Everything that hurts people: blows, falls and rolling logs.</summary>
public sealed partial class GameServer
{
    private const uint CrushEveryTicks = SimConfig.TickRate;
    private readonly List<uint> _inTheWay = [];

    /// <summary>Whether someone is where newcomers arrive, and nobody can hurt them.</summary>
    private bool InPeace(ServerPlayer p, CombatRules rules) => _terrain != null && (p.State.Frame == 0 || FrameTable.IsShip(p.State.Frame))
        && _terrain.Map.Land.Starts.Any(s => new Vector2(s.X - p.World.X, s.Z - p.World.Z).LengthSquared() < rules.Peace * rules.Peace);

    /// <summary>For worlds without rules for fighting, where animals can be hunted all the same.</summary>
    private static readonly CombatRules Harmless = new(5, 10, 0f, 4f, 16f, 4f, 14f, 0);

    private static WeaponKind? WeaponOf(ServerPlayer p) => Deed.Handless(p.State.Now) ? null : p.Pack.KindIn(p.Hand)?.Weapon;

    /// <summary>What a blow with whatever is in hand does. Someone out of breath only does half as much.</summary>
    private float DamageOf(ServerPlayer p, CombatRules rules)
    {
        var weapon = WeaponOf(p);
        if (Deed.Beast(p.State.Now) is { } beast)
            return (beast switch { CreatureKind.Bear => 22f, CreatureKind.Wolf => 14f, _ => 1f }) * (p.Tired ? 0.5f : 1f) * Hits(p);
        float damage = weapon?.Damage ?? (p.Pack.KindIn(p.Hand) is { Tool: not ToolKind.None } ? rules.ToolDamage : rules.FistDamage);
        return damage * (weapon != null && p.State.Has(MoveFlags.Heavy) ? 2f : 1f) * (p.Tired ? 0.5f : 1f) * Hits(p) * (_options.Data.Cooking?.Strikes(p.Vitals.Effect, p.Vitals.Strength) ?? 1f);
    }

    /// <summary>Tells the movement code what someone can strike and guard with. A shield needs a hand that isn't busy.</summary>
    private void Arm(ServerPlayer p)
    {
        // An animal has nothing in its hands, and someone who flies nothing to spare.
        var held = Deed.Handless(p.State.Now) ? null : p.Pack.KindIn(p.Hand);
        byte swing = held?.Weapon?.Ticks ?? 0, draw = held?.Bow is not { } bow ? (byte)0 : bow.Gun || ArrowSlot(p, _options.Data.Items) >= 0 ? bow.Ticks : MoveState.NoArrow;
        // Or whoever drew a bow and took a sword instead would strike heavily at once.
        if ((swing, draw) != (p.State.SwingTicks, p.State.DrawTicks))
            p.State.Windup = 0;
        (p.State.SwingTicks, p.State.DrawTicks) = (swing, draw);
        (p.State.Spell, p.State.SpellCost, p.State.SpellReach, p.State.SpellRest) = held?.Spell is { } spell
            ? (spell.Does, (ushort)(spell.Cost * Locomotion.MaxStamina / 100), (byte)MathF.Round(10f * (spell.Does == Spell.Blink ? spell.Reach : spell.Does == Spell.Leap ? spell.Strength : 0f)), spell.RestTicks) : default;
        (p.State.Engine, p.State.EnginePush, p.State.EngineLasts) = held?.Engine is { } engine ? (engine.Does, (ushort)MathF.Round(engine.Push * 10f), (ushort)engine.Lasts) : default;
        p.State.Grapple = (byte)(held?.Grapple ?? 0);
        bool shield = !Deed.Handless(p.State.Now) && !p.Pack.Worn[(int)WornOn.Arm - 1].Empty && held is not ({ Grapple: > 0 } or { Weapon.TwoHanded: true } or { Bow: not null } or { Loads: not null } or { Tool: ToolKind.Shovel or ToolKind.Rod });
        p.State.Guard = shield ? Guard.Shield : held?.Weapon != null ? Guard.Weapon : Guard.None;
    }

    private bool Faces(ServerPlayer p, Vector3 other)
    {
        Vector3 to = (other - p.World) with { Y = 0f };
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        return Vector3.Dot(to, new Vector3(-sin, 0f, -cos)) >= CombatRules.GuardCos * to.Length();
    }

    /// <summary>Whether nothing hits them. Their time goes on however few inputs arrive from them, or holding some back would stretch this.</summary>
    private bool DodgesNow(ServerPlayer p) => p.State.Has(MoveFlags.Dodging) && CurrentTick - p.DodgeTick < CombatRules.DodgeTicks - CombatRules.DodgeEndTicks;

    /// <summary>
    /// Works out what the other can do against a blow. That goes by what they do now and not by what the attacker saw, or lag
    /// would let blows through that were stopped in time.
    /// </summary>
    /// <param name="from">Where it comes from.</param>
    /// <param name="heavy">Whether it goes through a guard.</param>
    /// <param name="crush">How much more stamina than usual it costs to stop.</param>
    /// <param name="damage">What is left of it afterwards.</param>
    private BlowResult Defend(Vector3 from, bool heavy, float crush, ServerPlayer target, ref float damage)
    {
        ref var state = ref target.State;
        if (DodgesNow(target))
        {
            damage = 0f;
            return BlowResult.Dodged;
        }
        if (state.Guarded == 0 || !Faces(target, from))
        {
            if (!Evades(target, from))
                return BlowResult.Hit;
            damage = 0f;
            return BlowResult.Dodged;
        }
        if (state.Guarded <= CombatRules.ParryTicks && CurrentTick - target.GuardTick < CombatRules.ParryTicks)
        {
            damage = 0f;
            return BlowResult.Parried;
        }
        bool shield = state.Guard == Guard.Shield;
        WearOut(target, shield ? target.Pack.SlotFor(WornOn.Arm) : target.Hand);
        state.Spend((int)((shield ? CombatRules.ShieldGuardCost * SteadyOf(target) : CombatRules.WeaponGuardCost) * crush));
        damage *= heavy ? 0.5f : shield ? 0f : CombatRules.WeaponGuardLeak;
        if (!heavy && !state.Has(MoveFlags.Exhausted))
            return BlowResult.Blocked;
        state.Daze(CombatRules.BrokenTicks);
        return BlowResult.Broken;
    }

    /// <summary>How much of the usual breath it takes to stop something with the shield that they wear.</summary>
    private float SteadyOf(ServerPlayer p) => p.Pack.Worn[(int)WornOn.Arm - 1] is { Empty: false } shield ? _options.Data.KindOf(shield).Steady : 1f;

    /// <summary>Takes away what the armor someone wears stops, and wears it out.</summary>
    private void Absorb(ServerPlayer p, ref float damage)
    {
        float armor = 0f;
        for (int i = 0; i < Pack.WornSlots && damage > 0f; i++)
            if (p.Pack.Worn[i] is { Empty: false } worn && _options.Data.KindOf(worn).Armor is > 0f and var some)
            {
                armor += some;
                WearOut(p, p.Pack.SlotFor((WornOn)(i + 1)));
            }
        damage *= 1f - MathF.Min(armor, 0.8f);
    }

    private void Strike(ServerPlayer attacker, ServerPlayer target)
    {
        bool killed = false;
        var result = _options.Data.Combat == null ? BlowResult.Hit : BlowResult.Peaceful;
        // Neither may stand in peace, or one could strike from there without ever being struck.
        if (_options.Data.Combat is { } rules && !InPeace(target, rules) && !InPeace(attacker, rules))
        {
            float damage = DamageOf(attacker, rules);
            result = Defend(attacker.World, WeaponOf(attacker) != null && attacker.State.Has(MoveFlags.Heavy), WeaponOf(attacker)?.Crush ?? 1f, target, ref damage);
            if (result == BlowResult.Parried)
                attacker.State.Daze(CombatRules.ParriedTicks);
            if (Warded(target, ref damage))
                result = BlowResult.Warded;
            Absorb(target, ref damage);
            killed = Hurt(target, damage, DeathCause.Slain, attacker.World, attacker);
            if (result == BlowResult.Hit && !killed)
            {
                target.State.Flinch();
                if (WeaponOf(attacker) != null && attacker.State.Has(MoveFlags.Heavy))
                    target.State.Daze(CombatRules.HeavyHitTicks);
            }
            WearTool(attacker);
            Tire(attacker);
            Stopped(target, result, attacker, null);
            if (killed)
                Stir(attacker, Moment.Kill, at: target.World);
            else if (result is BlowResult.Hit or BlowResult.Broken)
                Landed(attacker, WeaponOf(attacker) != null && attacker.State.Has(MoveFlags.Heavy), target, null);
        }
        _writer.Begin(MessageType.Hit).UInt32(attacker.Id);
        _writer.UInt32(target.Id);
        _writer.Bool(killed);
        _writer.Byte((byte)result);
        Send(attacker.Peer, Delivery.Reliable);
        Send(target.Peer, Delivery.Reliable);
    }

    /// <summary>A blow with fists or a tool costs breath once it lands on someone. Weapons cost it with every strike.</summary>
    private static void Tire(ServerPlayer attacker)
    {
        if (WeaponOf(attacker) == null)
            attacker.State.Spend(CombatRules.LightCost);
    }

    /// <summary>Takes away health, and tells the player. Returns whether that killed them.</summary>
    /// <param name="from">Where it came from, if it did come from somewhere.</param>
    private bool Hurt(ServerPlayer p, float amount, DeathCause cause, Vector3? from = null, ServerPlayer? by = null)
    {
        if (amount <= 0f || p.God || _options.Data.Combat is not { } rules)
            return false;
        // Nothing saves anyone from a deep fall or what else kills at once.
        if (amount < p.Vitals.Most && _options.Data.Cooking is { } cooking)
            amount *= cooking.Suffers(p.Vitals.Effect, p.Vitals.Strength);
        if (cause == DeathCause.Burnt)
            amount *= Weakly(p, Flaw.Fire);
        if (p.State.Under(Spell.Stone) && !GetsThroughStone(cause))
            amount *= Gift.StoneFeels;
        if (!GetsThroughStone(cause))
            amount *= Feels(p);
        if (amount <= 0f)
            return false;
        Reveal(p);
        // The next blow breaks the ice.
        if (by != null && p.State.Under(Hex.Frozen))
            (p.State.Hex, p.State.HexFor) = (Hex.None, 0);
        bool well = p.Vitals.Health >= p.Vitals.Most / 4f;
        p.Vitals.Hurt(amount, rules.HealDelay);
        if (by != null && by != p)
        {
            p.HurtBy = (by.Key, CurrentTick);
            if (!p.Vitals.Dead)
                Happened(by, p, "hurt");
        }
        // Both take calm.
        StopMaking(p);
        EndLine(p);
        EndGesture(p, tell: true);
        _writer.Begin(MessageType.Hurt).Byte((byte)cause);
        _writer.Byte((byte)Math.Clamp(MathF.Ceiling(amount), 1f, 255f));
        _writer.Bool(from != null);
        if (from is { } source)
            _writer.Single(MathF.Atan2(p.World.X - source.X, p.World.Z - source.Z));
        Send(p.Peer, Delivery.Reliable);
        if (p.Vitals.Dead)
        {
            Die(p, cause, by);
            return true;
        }
        SendVitals(p);
        if (well && p.Vitals.Health < p.Vitals.Most / 4f)
            Stir(p, Moment.Low, by);
        if (p.Asleep)
            Remember(p);
        return false;
    }

    /// <summary>Hurts whoever just fell too far. Call after every step. Returns whether that killed them.</summary>
    /// <param name="before">How they were before the step.</param>
    private bool Landed(ServerPlayer p, in MoveState before)
    {
        if (_options.Data.Combat is not { } rules || before.Grounded || before.Climbing || before.Swimming || !p.State.Grounded || !(before.Velocity.Y < 0f))
            return false;
        p.World = PlaceOf(p);
        float speed = MathF.Min(Locomotion.MaxFallSpeed, Locomotion.Gravity * SimConfig.TickDelta - before.Velocity.Y);
        // Legs that leap that high can take as much when they come down.
        if (Math.Max(p.State.Gift == Spell.Leap ? p.State.GiftReach : 0, p.State.Spell == Spell.Leap ? p.State.SpellReach : 0) is > 0 and var leap)
            speed = MathF.Sqrt(MathF.Max(0f, speed * speed - leap * leap / 100f));
        // Whoever moves through the air like that comes down on their feet, and rubber bounces off anything.
        if (Deed.Softens(p.State.Gift) is > 0f and var soft && (soft < 20f || before.GiftFor > 0))
            speed = MathF.Sqrt(MathF.Max(0f, speed * speed - soft * soft));
        // Along a slope a shield slides on. Only what goes straight into the ground hurts.
        if (before.Surfing)
            speed = MathF.Max(0f, MathF.Min(speed, (before.Velocity - p.State.Velocity).Length() + Locomotion.Gravity * SimConfig.TickDelta) - 2f);
        if (p.State.Engine != EngineDoes.None)
            speed = MathF.Sqrt(MathF.Max(0f, speed * speed - EngineKind.Catches * EngineKind.Catches));
        float harm = rules.FallHarm(speed) * Weakly(p, Flaw.Falls);
        // Someone fast can reach the bottom of a river within one step, before they count as swimming.
        if (_collision.WaterAt(p.World, out _) - p.World.Y is > 0f and var depth)
            harm *= MathF.Max(0f, 1f - depth / CombatRules.SoftWater);
        // Whoever sits in the same boat falls just as far.
        if (p.State.Burden == Burden.Boat)
            foreach (var passenger in PassengersOf(p))
                if (!Hurt(passenger, passenger.Vitals.Share(harm), DeathCause.Fell) && harm >= CombatRules.Heavy)
                    KnockDown(passenger, default);
        if (Hurt(p, p.Vitals.Share(harm), DeathCause.Fell))
            return true;
        // However much health they have, the same falls throw everyone down.
        if (harm >= CombatRules.Heavy)
            KnockDown(p, default);
        if (harm > 0f)
            Stir(p, Moment.Fall);
        return false;
    }

    /// <param name="velocity">What throws them, along the axes of the world.</param>
    private void KnockDown(ServerPlayer p, Vector3 velocity)
    {
        // Nothing moves stone.
        if (p.Asleep || p.State.Under(Spell.Stone))
            return;
        LetGo(p);
        p.State.Knock(Frames.At(p.State.Frame, CurrentTick).In(velocity), CombatRules.DownTicks);
    }

    /// <summary>Logs that roll and trees that fall hurt whoever they hit, by how fast they come at them. Call once per tick.</summary>
    private void CrushPeople()
    {
        if (_options.Data.Combat is not { } rules || Objects == null)
            return;
        foreach (var (form, pose, velocity, turning) in _rolling)
        {
            // No part of it can be faster than this.
            if (velocity.Length() + turning.Length() * form.HalfAxis <= rules.SafeLog)
                continue;
            _inTheWay.Clear();
            _grid.Query(pose.Position, form.Reach + 2f, _inTheWay);
            // Whoever is hurt may have a power that looks for others around them.
            foreach (uint id in _inTheWay.ToList())
                if (TryPerson(id, out var p) && p.State.Frame == 0 && CurrentTick >= p.NextCrushTick && !DodgesNow(p) && !InPeace(p, rules)
                    && Blow(form, pose, velocity, turning, p.World) is var blow && rules.LogHarm(blow.Length()) is > 0f and var harm)
                {
                    p.NextCrushTick = CurrentTick + CrushEveryTicks;
                    if (Hurt(p, p.Vitals.Share(harm), DeathCause.Crushed, pose.Position) || harm < CombatRules.Heavy)
                        continue;
                    float speed = blow.Length();
                    KnockDown(p, (blow with { Y = 0f }) * 0.6f + new Vector3(0f, MathF.Min(4f, speed * 0.4f), 0f));
                }
        }
    }

    /// <summary>How a log hits someone: the part of its movement that goes straight at them, or zero if it doesn't touch them.</summary>
    internal static Vector3 Blow(ObjectForm form, in ObjectPose now, Vector3 velocity, Vector3 turning, Vector3 feet)
    {
        const float slack = 0.15f;
        Vector3 to = RollingLog.Apart(form, now, feet, out var arm);
        float distance = to.Length();
        if (distance > form.Radius + Locomotion.CapsuleRadius + slack)
            return default;
        // Without how it spins around itself, which only rubs.
        velocity += Vector3.Cross(turning, arm);
        // Someone right inside it is hit whichever way it goes.
        Vector3 toward = distance > 0.05f ? to / distance : Vector3.Normalize(velocity + new Vector3(0f, 1e-3f, 0f));
        return toward * MathF.Max(0f, Vector3.Dot(velocity, toward));
    }
}
