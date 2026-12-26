using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Arrows in the air, and what they hit.</summary>
public sealed partial class GameServer
{
    private sealed class Arrow(uint id, ServerPlayer by, ArrowFlight flight, ItemKind kind, float damage, bool peaceful)
    {
        public readonly uint Id = id;
        public readonly ServerPlayer By = by;
        public readonly ArrowFlight Flight = flight;
        public readonly ItemKind Kind = kind;
        public readonly float Damage = damage;
        /// <summary>Shot from where nobody can hurt anyone.</summary>
        public readonly bool Peaceful = peaceful;
        /// <summary>
        /// How far it has got. This begins when the archer saw themselves let go, which is a little in the past, and is made up
        /// for on the way. So whoever is close is hit where the archer saw them, and whoever is far away where they are.
        /// </summary>
        public double Now = flight.Birth;
        /// <summary>Everyone who dodged it. It never comes back to them.</summary>
        public readonly List<uint> Dodged = [];
        /// <summary>Everyone who was told about it.</summary>
        public readonly List<uint> Told = [];
    }

    private readonly List<Arrow> _arrows = [];
    private uint _nextArrow = 1;
    private const float ArrowRange = 160f;
    /// <summary>Further than anyone can get in the time that hits are checked back. Whoever did has died or was moved.</summary>
    private const float ElsewhereDistance = 12f, FastestStep = 3f;

    public int ArrowsInTheAir => _arrows.Count;

    private static int ArrowSlot(ServerPlayer p, IReadOnlyList<ItemKind> kinds)
    {
        for (int i = 0; i < p.Pack.Slots.Count; i++)
            if (p.Pack.Slots[i] is { Empty: false } stack && kinds[stack.Item].Arrow != null)
                return i;
        return -1;
    }

    /// <summary>The moment that the attacker was looking at when they did something, but never further back than the limit.</summary>
    private double SeenBy(ServerPlayer attacker) => Math.Clamp(attacker.ViewTick - (int)(attacker.ViewSequence - attacker.Acting),
        CurrentTick - (SimConfig.MaxRewindTicks + SimConfig.InterpolationTicks), CurrentTick - 1);

    /// <param name="drawn">For how many ticks they drew the bow.</param>
    private void Shoot(ServerPlayer p, in PlayerInput input, int drawn)
    {
        if (p.Pack.KindIn(p.Hand)?.Bow is not { } bow || ArrowSlot(p, _options.Data.Items) is not (>= 0 and var slot))
            return;
        var kind = p.Pack.KindIn(slot)!;
        p.Pack.Take(slot, 1);
        PackChanged(p);
        WearTool(p);
        double view = SeenBy(p);
        float strength = ArrowFlight.Strength(drawn, bow.Ticks);
        Vector3 feet = Frames.PositionAt(p.State.Frame, view) + p.State.Position, from = ArrowFlight.Shoulder(feet, input.YawRadians);
        // Beside a wall, the shoulder may be on its other side.
        if (_collision.Ray(ArrowFlight.Head(feet), from, out _))
            from = ArrowFlight.Head(feet);
        var arrow = new Arrow(_nextArrow++, p, ArrowFlight.Loose(view, from, input.YawRadians, input.PitchRadians, bow, strength, Frames.VelocityOf(p.State.Frame)),
            kind, (bow.Damage + kind.Arrow!.Damage) * strength, _options.Data.Combat is not { } rules || InPeace(p, rules));
        _arrows.Add(arrow);
        _writer.Begin(MessageType.ArrowFlies).VarUInt(arrow.Id);
        _writer.VarUInt(p.Id);
        _writer.VarUInt(input.Sequence);
        arrow.Flight.Write(_writer);
        foreach (var other in _players.Values)
            if (other == p || other.Visible.ContainsKey(p.Id) && Vector3.DistanceSquared(other.World, p.World) < ArrowRange * ArrowRange)
            {
                arrow.Told.Add(other.Id);
                Send(other.Peer, Delivery.Reliable);
            }
    }

    /// <summary>Moves every arrow on. Call once per tick, after everyone's place was recorded.</summary>
    private void FlyArrows()
    {
        for (int i = _arrows.Count - 1; i >= 0; i--)
        {
            var arrow = _arrows[i];
            bool flies = true;
            // Two steps at a time until it has caught up.
            for (int step = 0; step < 2 && flies && arrow.Now + 1 <= CurrentTick; step++)
                flies = Fly(arrow);
            if (!flies)
                _arrows.RemoveAt(i);
        }
    }

    /// <summary>One tick of an arrow's way. Returns false once it has ended.</summary>
    private bool Fly(Arrow arrow)
    {
        double before = arrow.Now, after = before + 1;
        Vector3 from = arrow.Flight.At(before), to = arrow.Flight.At(after);
        float met = 1f, length = Vector3.Distance(from, to);
        ArrowEnd? end = null;
        if (_collision.Ray(from, to, out var at))
            (met, end) = (Math.Clamp(Vector3.Distance(from, at) / MathF.Max(length, 1e-3f), 0f, 1f), ArrowEnd.Stuck);
        if (_collision.WaterAt(to, out _) is var surface && to.Y < surface
            && (from.Y > surface ? (from.Y - surface) / (from.Y - to.Y) : 0f) is var wet && (end == null || wet < met))
            (met, end) = (wet, ArrowEnd.Lost);

        ServerPlayer? person = null;
        _inTheWay.Clear();
        _grid.Query(to, length + ElsewhereDistance, _inTheWay);
        foreach (uint id in _inTheWay)
        {
            if (id == arrow.By.Id || arrow.Dodged.Contains(id) || !TryPerson(id, out var target)
                || Vector3.DistanceSquared(target.World, to) > (length + ElsewhereDistance) * (length + ElsewhereDistance)
                || !target.TryRewind(before, out ushort frame, out var then) || !target.TryRewind(after, out ushort nextFrame, out var next))
                continue;
            then += Frames.PositionAt(frame, before);
            next += Frames.PositionAt(nextFrame, after);
            if (Vector3.DistanceSquared(next, target.World) > ElsewhereDistance * ElsewhereDistance)
                continue;
            if (Vector3.DistanceSquared(then, next) > FastestStep * FastestStep)
                then = next;
            var (radius, height) = ArrowFlight.SizeOf(target.State);
            if (ArrowFlight.Meets(from - then, to - next, radius, height) is not { } where || (end != null && where >= met))
                continue;
            (met, end, person) = (where, ArrowEnd.Person, target);
        }
        WorldCreatures.Creature? animal = null;
        if (Creatures != null)
            foreach (uint id in arrow.By.Creatures)
            {
                if (!Creatures.All.TryGetValue(id, out var c))
                    continue;
                var here = c.Trail.At(after);
                if (Vector2.DistanceSquared(here, new Vector2(to.X, to.Z)) > (length + 1f) * (length + 1f))
                    continue;
                var (radius, height) = ArrowFlight.SizeOf(c.Rules.Kind);
                if (ArrowFlight.Meets(from - Creatures.PositionOf(c, before), to - Creatures.PositionOf(c, after), radius, height) is not { } where || (end != null && where >= met))
                    continue;
                (met, end, person, animal) = (where, ArrowEnd.Animal, null, c);
            }

        arrow.Now = after;
        if (end == null)
        {
            if (after - arrow.Flight.Birth < ArrowFlight.MostTicks && to.Y > _options.VoidHeight)
                return true;
            End(arrow, after, ArrowEnd.Lost);
            return false;
        }
        double when = before + met;
        Vector3 place = arrow.Flight.At(when), flying = arrow.Flight.VelocityAt(when);
        if (person != null && !Pierce(arrow, person, flying))
        {
            // Past them, but whatever is behind them in the same moment still counts.
            arrow.Dodged.Add(person.Id);
            arrow.Now = before;
            return Fly(arrow);
        }
        End(arrow, when, end.Value);
        if (animal != null)
            Wound(arrow.By, animal, arrow.Damage + arrow.Kind.Arrow!.Poison);
        if (end != ArrowEnd.Lost && Random.Shared.NextSingle() < arrow.Kind.Arrow!.Keeps && RoomFor(1) && Frames.FrameFor(place, 0, CurrentTick) == 0)
            // Back out of whatever it hit, or it would fall inside a wall.
            Objects!.Drop(place - Vector3.Normalize(flying) * 0.3f, [new ItemStack(arrow.Kind.Index, 1)], default);
        return false;
    }

    private void End(Arrow arrow, double when, ArrowEnd how)
    {
        _writer.Begin(MessageType.ArrowEnds).VarUInt(arrow.Id);
        _writer.VarUInt((uint)Math.Max(0, (when - arrow.Flight.Birth) * RemoteArrow.EndSteps));
        _writer.Byte((byte)how);
        foreach (uint id in arrow.Told)
            if (_players.TryGetValue(id, out var p))
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>An arrow reaches someone. Returns false if they dodged it.</summary>
    private bool Pierce(Arrow arrow, ServerPlayer target, Vector3 flying)
    {
        bool killed = false;
        var result = _options.Data.Combat == null ? BlowResult.Hit : BlowResult.Peaceful;
        if (!arrow.Peaceful && _options.Data.Combat is { } rules && !InPeace(target, rules))
        {
            float damage = arrow.Damage;
            Vector3 source = target.World - flying;
            result = DefendShot(target, source, ref damage);
            Absorb(target, ref damage);
            if (damage > 0f && !target.Asleep && arrow.Kind.Arrow!.Poison > target.Vitals.Poison)
                (target.Vitals.Poison, target.PoisonedBy) = (arrow.Kind.Arrow.Poison, arrow.By);
            HitLanded?.Invoke(arrow.By.Id, target.Id);
            killed = Hurt(target, damage, DeathCause.Slain, source, arrow.By);
            if (result == BlowResult.Hit && !killed)
                target.State.Flinch();
        }
        _writer.Begin(MessageType.Hit).UInt32(arrow.By.Id);
        _writer.UInt32(target.Id);
        _writer.Bool(killed);
        _writer.Byte((byte)result);
        if (_players.ContainsKey(arrow.By.Id))
            Send(arrow.By.Peer, Delivery.Reliable);
        Send(target.Peer, Delivery.Reliable);
        return result != BlowResult.Dodged;
    }

    /// <summary>What someone can do against an arrow: dodge it, or stop it with a shield. A weapon is too thin for that.</summary>
    private BlowResult DefendShot(ServerPlayer target, Vector3 source, ref float damage)
    {
        ref var state = ref target.State;
        if (DodgesNow(target))
        {
            damage = 0f;
            return BlowResult.Dodged;
        }
        if (state.Guarded == 0 || state.Guard != Guard.Shield || !Faces(target, source))
            return BlowResult.Hit;
        damage = 0f;
        WearOut(target, target.Pack.SlotFor(WornOn.Arm));
        state.Spend(CombatRules.ShieldGuardCost);
        if (!state.Has(MoveFlags.Exhausted))
            return BlowResult.Blocked;
        state.Daze(CombatRules.BrokenTicks);
        return BlowResult.Broken;
    }
}
