using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Arrows in the air, and what they hit.</summary>
public sealed partial class GameServer
{
    /// <summary>What is shot, and what it does.</summary>
    /// <param name="Breaks">What it does to whatever is built.</param>
    /// <param name="OnlyShips">Whether it breaks ships, but nothing that is built on land. Nobody can bomb a base from the air.</param>
    /// <param name="Rope">The ballista that the rope behind it comes from, or 0.</param>
    /// <param name="Gun">Where it came from, if it gets weaker with distance.</param>
    /// <param name="Orb">How it flies, if it is a ball that someone threw.</param>
    /// <param name="Ball">Which one, so that it lies there afterwards.</param>
    /// <param name="Left">How often it still bounces.</param>
    private readonly record struct Shot(ItemKind Kind, float Damage, ShotLook Look, float Breaks = 0f, BowKind? Gun = null, bool OnlyShips = false, uint Rope = 0,
        OrbKind? Orb = null, ItemStack Ball = default, int Left = 0);

    /// <param name="by">Who shot it, or null if that wasn't a player.</param>
    /// <param name="lead">How much later than <see cref="Now"/> it is for islands: people are seen a little in the past, but the ground they stand on isn't.</param>
    private sealed class Arrow(uint id, ServerPlayer? by, ArrowFlight flight, Shot shot, bool peaceful, double lead)
    {
        public readonly double Lead = lead;
        public readonly uint Id = id;
        public readonly ServerPlayer? By = by;
        public readonly ArrowFlight Flight = flight;
        /// <summary>It changes when the arrow catches fire on the way.</summary>
        public Shot Shot = shot;
        /// <summary>Whether hardly anyone would hit with it.</summary>
        public bool Hard;
        /// <summary>Whether it came from someone who crouched. It does more to whoever had no idea of them.</summary>
        public bool Sneaks;
        public int Poison => Shot.Kind.Arrow?.Poison ?? 0;
        public float DamageAt(Vector3 at) => Shot.Damage * (Shot.Gun?.ShareAt(Vector3.Distance(Flight.From, at)) ?? 1f) * (Shot.Orb is { } orb ? MathF.Min(1.2f, Flight.VelocityAt(Now).Length() / orb.Speed) : 1f);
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
        if (p.Pack.KindIn(p.Hand) is not { Bow: { } bow } held)
            return;
        ItemKind kind;
        if (_options.Data.Emptied(held) is { Loads: { } load } empty)
        {
            kind = load.Ball;
            p.Pack.Change(p.Hand, empty);
        }
        else if (ArrowSlot(p, _options.Data.Items) is >= 0 and var slot && !bow.Gun)
        {
            kind = p.Pack.KindIn(slot)!;
            p.Pack.UseUp(slot);
        }
        else
            return;
        PackChanged(p);
        WearTool(p);
        float strength = bow.Gun ? 1f : ArrowFlight.Strength(drawn, bow.Ticks);
        var shot = new Shot(kind, (bow.Damage + (kind.Arrow?.Damage ?? 0)) * strength, bow.Gun ? ShotLook.Ball : ShotLook.Arrow, Gun: bow);
        Vector3 from = Loose(p, input, bow, strength, !bow.Gun && LightsArrow(p) ? Lit(shot) : shot);
        _arrows[^1].Hard = IsHardShot(p, input);
        _arrows[^1].Sneaks = p.State.Crouching && !bow.Gun;
        if (bow.Gun)
            TellShot(from, GunHeard, cannon: false, except: p);
    }

    /// <summary>Lets something fly from beside someone's head to where they look. The client does exactly the same. Returns where it began.</summary>
    private Vector3 Loose(ServerPlayer p, in PlayerInput input, BowKind bow, float strength, Shot shot)
    {
        double view = SeenBy(p);
        Placed on = Frames.At(p.State.Frame, CurrentTick);
        Vector3 feet = on.ToWorld(p.State.Position), from = ArrowFlight.Shoulder(feet, input.YawRadians, p.State.Crouching);
        // Beside a wall, the shoulder may be on its other side.
        if (_collision.Ray(ArrowFlight.Head(feet, p.State.Crouching), from, out _))
            from = ArrowFlight.Head(feet, p.State.Crouching);
        Launch(p, input.Sequence, ArrowFlight.Loose(view, from, input.YawRadians, input.PitchRadians, bow, strength, on.VelocityAt(feet)), shot, CurrentTick - view);
        return from;
    }

    /// <param name="sequence">The input with which they shot it, or 0 if they can't know of it yet.</param>
    /// <param name="p">Who shot it, or null if that wasn't a player. Then everyone near sees it.</param>
    private void Launch(ServerPlayer? p, uint sequence, ArrowFlight flight, Shot shot, double lead = 0)
    {
        var arrow = new Arrow(_nextArrow++, p, flight, shot, _options.Data.Combat is not { } rules || p != null && InPeace(p, rules), lead);
        _arrows.Add(arrow);
        _writer.Begin(MessageType.ArrowFlies).VarUInt(arrow.Id);
        _writer.VarUInt(p?.Id ?? 0);
        _writer.VarUInt(sequence);
        arrow.Flight.Write(_writer);
        _writer.Byte((byte)shot.Look);
        if (shot.Look == ShotLook.Orb)
            shot.Kind.Find.Write(_writer);
        _writer.Single((float)lead);
        foreach (var other in _byPeer.Values)
            if (other == p || (p == null || other.Visible.ContainsKey(p.Id)) && Vector3.DistanceSquared(other.World, p?.World ?? flight.From) < ArrowRange * ArrowRange)
            {
                arrow.Told.Add(other.Id);
                Send(other.Peer, Delivery.Reliable);
            }
    }

    /// <summary>Moves every arrow on. Call once per tick, after everyone's place was recorded.</summary>
    private void FlyArrows()
    {
        // What one of them hits may take others out of the air, or send new ones up.
        for (int i = _arrows.Count - 1; i >= 0; i--)
        {
            if (i >= _arrows.Count)
                continue;
            var arrow = _arrows[i];
            bool flies = true;
            // Two steps at a time until it has caught up.
            for (int step = 0; step < 2 && flies && arrow.Now + 1 <= CurrentTick; step++)
                flies = Fly(arrow);
            if (!flies)
                _arrows.Remove(arrow);
        }
    }

    /// <summary>One tick of an arrow's way. Returns false once it has ended.</summary>
    private bool Fly(Arrow arrow)
    {
        double before = arrow.Now, after = before + 1, placedBefore = before + arrow.Lead, placedAfter = after + arrow.Lead;
        Vector3 from = arrow.Flight.At(before), to = arrow.Flight.At(after);
        float met = 1f, length = Vector3.Distance(from, to);
        ArrowEnd? end = null;
        if (_collision.Meets(from, to, Frames, placedBefore, placedAfter, out ushort struck) is { } solid)
            (met, end) = (solid, ArrowEnd.Stuck);
        if (_collision.WaterAt(to, out _) is var surface && to.Y < surface
            && (from.Y > surface ? (from.Y - surface) / (from.Y - to.Y) : 0f) is var wet && (end == null || wet < met))
            (met, end) = (wet, ArrowEnd.Lost);

        ServerPlayer? person = null;
        bool steed = false;
        uint waiting = 0;
        _inTheWay.Clear();
        _grid.Query(to, length + ElsewhereDistance, _inTheWay);
        foreach (uint id in _inTheWay)
        {
            if (id == arrow.By?.Id || arrow.Dodged.Contains(id) || !TryPerson(id, out var target)
                || Vector3.DistanceSquared(target.World, to) > (length + ElsewhereDistance) * (length + ElsewhereDistance)
                || !target.TryRewind(before, out ushort frame, out var then) || !target.TryRewind(after, out ushort nextFrame, out var next))
                continue;
            then = Frames.At(frame, placedBefore).ToWorld(then);
            next = Frames.At(nextFrame, placedAfter).ToWorld(next);
            if (Vector3.DistanceSquared(next, target.World) > ElsewhereDistance * ElsewhereDistance)
                continue;
            if (Vector3.DistanceSquared(then, next) > FastestStep * FastestStep)
                then = next;
            var (radius, height) = ArrowFlight.SizeOf(target.State);
            if (ArrowFlight.Meets(from - then, to - next, radius, height) is { } where && !(end != null && where >= met))
                (met, end, person, steed) = (where, ArrowEnd.Person, target, false);
            // What they fly on is below them, and wider.
            if (target.Steed is { Wild: null } && new Vector3(0f, Locomotion.FlyerBelow, 0f) is var lower && ArrowFlight.Meets(from - then + lower, to - next + lower, 0.75f, 1.2f) is { } body && !(end != null && body >= met))
                (met, end, person, steed) = (body, ArrowEnd.Person, target, true);
        }
        foreach (uint id in Objects?.Flyers ?? [])
            if (Objects!.PoseOf(id) is { } pose && Vector3.DistanceSquared(pose.Position, to) < (length + 3f) * (length + 3f) && ArrowFlight.Meets(from - pose.Position, to - pose.Position, 0.75f, 1.3f) is { } there && !(end != null && there >= met))
                (met, end, person, waiting) = (there, ArrowEnd.Animal, null, id);
        WorldCreatures.Creature? animal = null;
        // People don't shoot their mates or animals by mistake unless they are players.
        foreach (uint id in arrow.By?.Creatures ?? [])
            {
                if (CreatureOf(id) is not { } c)
                    continue;
                Vector3 there = Frames.At(c.Frame, placedAfter).ToLocal(to);
                if (Vector2.DistanceSquared(c.Trail.At(after), new Vector2(there.X, there.Z)) > (length + 1f) * (length + 1f))
                    continue;
                var (radius, height) = ArrowFlight.SizeOf(c.Rules.Kind, c.Grown);
                if (ArrowFlight.Meets(from - PlaceOf(c, before, placedBefore), to - PlaceOf(c, after, placedAfter), radius, height) is not { } where || (end != null && where >= met))
                    continue;
                (met, end, person, animal, waiting) = (where, ArrowEnd.Animal, null, c, 0);
            }

        arrow.Now = after;
        PassFlames(arrow, from, end == null ? to : Vector3.Lerp(from, to, met));
        if (end == null)
        {
            if (arrow.Shot.Rope != 0 && Vector3.Distance(arrow.Flight.From, to) > _options.Data.Ballista!.Length)
            {
                Trailed(arrow.Shot.Rope, arrow.Id);
                End(arrow, after, ArrowEnd.Lost);
                return false;
            }
            if (after - arrow.Flight.Birth < ArrowFlight.MostTicks && to.Y > _options.VoidHeight)
                return true;
            Trailed(arrow.Shot.Rope, arrow.Id);
            End(arrow, after, ArrowEnd.Lost);
            if (arrow.Shot.Orb != null)
                Bounce(arrow, ArrowEnd.Lost, 0, to, arrow.Flight.VelocityAt(after), after, soft: true);
            return false;
        }
        double when = before + met;
        Vector3 place = arrow.Flight.At(when), flying = arrow.Flight.VelocityAt(when);
        if (end == ArrowEnd.Stuck && Pops(arrow, struck, place, when))
        {
            // On through what is left of the balloon
            arrow.Now = before;
            return Fly(arrow);
        }
        bool snow = arrow.Shot.Look == ShotLook.Snow;
        if (person != null && steed)
        {
            if (!arrow.Peaceful && !snow)
                StrikeSteed(person, arrow.DamageAt(place), arrow.By);
        }
        else if (person != null && (snow ? DodgesNow(person) : !Pierce(arrow, person, place, flying)))
        {
            // Past them, but whatever is behind them in the same moment still counts.
            arrow.Dodged.Add(person.Id);
            arrow.Now = before;
            return Fly(arrow);
        }
        else if (person != null && !snow && _pierced && arrow.Shot.Rope != 0)
            Spear(arrow, person, flying);
        if (person != null && arrow.By == null && arrow.Shot.OnlyShips)
            HitPrey(person.State.Frame, person.Id);
        End(arrow, when, end.Value, person);
        // Before the animal is hurt, which may be gone then
        ushort? stood = person?.State.Frame ?? (waiting != 0 ? Objects?.FrameOf(waiting) : null);
        if (arrow.Shot.Look is ShotLook.Fire or ShotLook.FireArrow && end != ArrowEnd.Lost)
        {
            Kindle(place, when + arrow.Lead);
            if (!arrow.Peaceful)
                Ignite(place, arrow.By);
        }
        if (waiting != 0 && !arrow.Peaceful && !snow)
            StrikeWaiting(waiting, arrow.DamageAt(place), arrow.By);
        if (animal != null && snow)
        {
            Pelt(arrow.By!, animal);
        }
        else if (animal != null)
        {
            Wound(arrow.By!, animal, arrow.DamageAt(place) + arrow.Poison, peaceful: arrow.Peaceful, surprise: arrow.Sneaks ? FarSurprise : 0f);
            if (!arrow.Peaceful && arrow.Shot.Look != ShotLook.Fire && CreatureOf(animal.Id) != null)
                Stir(arrow.By!, Moment.Shot, null, animal);
            if (arrow.Shot.Rope != 0 && !arrow.Peaceful)
                Spear(arrow, animal, flying);
        }
        // Nobody can be hurt where a peaceful one came from, so nobody could stop whoever burns a house down from there.
        if (end == ArrowEnd.Stuck && arrow.Shot.Breaks > 0f && !(arrow.Peaceful && _options.Data.Combat != null))
        {
            if (arrow.Shot.Rope != 0)
                Stick(arrow, struck, Frames.At(struck, when + arrow.Lead).ToLocal(place), Frames.At(struck, when + arrow.Lead).In(flying));
            Smash(place, arrow.Shot.Breaks, onlyWood: arrow.Shot.Look == ShotLook.Fire, struck, when + arrow.Lead, arrow.Shot.OnlyShips, ball: arrow.Shot.Look == ShotLook.Cannonball, pirates: arrow.By == null);
            if (arrow.By != null)
                Provoke(struck, arrow.By);
            else
                HitPrey(struck);
        }
        if (end == ArrowEnd.Stuck)
            WakeAt(arrow.By, place);
        Trailed(arrow.Shot.Rope, arrow.Id);
        if (arrow.Shot.Orb != null)
            Bounce(arrow, end.Value, struck, place, flying, when, soft: end != ArrowEnd.Stuck);
        // Burning ones are gone. Those of bandits break, or hiding from an archer would be a way to get as many as one wants.
        if (end != ArrowEnd.Lost && arrow.By != null && arrow.Shot.Look != ShotLook.FireArrow && Random.Shared.NextSingle() < arrow.Shot.Kind.Arrow?.Keeps && RoomFor(1))
            // Back out of whatever it hit, or it would fall inside a wall.
        {
            ushort on = end == ArrowEnd.Stuck ? Frames.FrameOf(place, struck, 0, when + arrow.Lead) : stood ?? Frames.IslandFor(place, 0, when + arrow.Lead);
            Leave(on, Frames.Carry(on, place - Vector3.Normalize(flying) * 0.3f, when + arrow.Lead, CurrentTick), [new ItemStack(arrow.Shot.Kind.Index, 1)], default);
        }
        return false;
    }

    private void End(Arrow arrow, double when, ArrowEnd how, ServerPlayer? hit = null)
    {
        // Whoever got someone near instead was not aiming at those far away.
        if (arrow is { Hard: true, By: { } by } && (hit == null || IsHard(hit, arrow.Flight.From)) && by.Suspicion.Shot(hit != null) is { } odd)
            Suspect(by, "shots", odd);
        _writer.Begin(MessageType.ArrowEnds).VarUInt(arrow.Id);
        _writer.VarUInt((uint)Math.Max(0, (when - arrow.Flight.Birth) * RemoteArrow.EndSteps));
        _writer.Byte((byte)how);
        foreach (uint id in arrow.Told)
            if (TryViewer(id, out var p))
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Whether the last arrow that reached someone went into them, and they live.</summary>
    private bool _pierced;

    /// <summary>A bolt with a rope bursts every balloon in its way, whatever holds that up. Returns false if it hit something else, or a balloon that it can't harm.</summary>
    private bool Pops(Arrow arrow, ushort struck, Vector3 place, double when)
    {
        if (arrow.Shot.Rope == 0 || arrow.Peaceful && _options.Data.Combat != null || _options.Data.Raiding is not { } rules || !_ships.TryGetValue(struck, out var ship))
            return false;
        (Building Building, Piece Piece, float Distance)? hit = null;
        foreach (var near in ship.Hull.PiecesNear(Frames.At(struck, when + arrow.Lead).ToLocal(place), 0.4f))
            if (hit == null || near.Distance < hit.Value.Distance)
                hit = near;
        if (hit is not var (building, piece, _) || piece.Shape != PieceShape.Balloon)
            return false;
        bool gone = Damage(building, piece, rules.Toughness(piece.Kind, onShip: true) * 1.01f, rules);
        if (arrow.By != null)
            Provoke(struck, arrow.By);
        else
            HitPrey(struck);
        return gone;
    }

    /// <summary>An arrow reaches someone. Returns false if they dodged it.</summary>
    private bool Pierce(Arrow arrow, ServerPlayer target, Vector3 place, Vector3 flying)
    {
        bool killed = false;
        var result = _options.Data.Combat == null ? BlowResult.Hit : BlowResult.Peaceful;
        if (!arrow.Peaceful && _options.Data.Combat is { } rules && !InPeace(target, rules))
        {
            float damage = arrow.DamageAt(place);
            if (arrow.Shot.Look is ShotLook.Fire or ShotLook.FireArrow)
                damage *= Weakly(target, Flaw.Fire);
            Vector3 source = target.World - flying;
            result = DefendShot(target, source, ref damage, arrow.Shot.Look is ShotLook.Arrow or ShotLook.FireArrow ? 0f : 0.5f);
            if (Warded(target, ref damage))
                result = BlowResult.Warded;
            Absorb(target, ref damage);
            if (damage > 0f && !target.Asleep && arrow.Poison > target.Vitals.Poison)
                (target.Vitals.Poison, target.PoisonedBy) = (arrow.Poison, arrow.By);
            HitLanded?.Invoke(arrow.By?.Id ?? 0, target.Id);
            killed = Hurt(target, damage, arrow.By == null ? DeathCause.Bandit : DeathCause.Slain, source, arrow.By);
            if (result == BlowResult.Hit && !killed)
                target.State.Flinch();
            Stopped(target, result, arrow.By, null);
            if (arrow.By != null && killed)
                Stir(arrow.By, Moment.Kill, at: target.World);
            else if (arrow.By != null && result == BlowResult.Hit && arrow.Shot.Look != ShotLook.Fire)
                Stir(arrow.By, Moment.Shot, target);
        }
        _writer.Begin(MessageType.Hit).UInt32(arrow.By?.Id ?? 0);
        _writer.UInt32(target.Id);
        _writer.Bool(killed);
        _writer.Byte((byte)result);
        if (arrow.By != null && _players.ContainsKey(arrow.By.Id))
            Send(arrow.By.Peer, Delivery.Reliable);
        Send(target.Peer, Delivery.Reliable);
        _pierced = result == BlowResult.Hit && !killed;
        return result != BlowResult.Dodged;
    }

    /// <summary>What someone can do against an arrow: dodge it, or stop it with a shield. A weapon is too thin for that.</summary>
    /// <param name="through">Which part of it goes through a shield. An arrow stops there, but not a ball.</param>
    private BlowResult DefendShot(ServerPlayer target, Vector3 source, ref float damage, float through)
    {
        ref var state = ref target.State;
        if (DodgesNow(target))
        {
            damage = 0f;
            return BlowResult.Dodged;
        }
        if (SafeNow(target))
        {
            damage = 0f;
            return BlowResult.Untouched;
        }
        if (state.Guarded == 0 || state.Guard != Guard.Shield || !Faces(target, source))
        {
            if (!Evades(target, source))
                return BlowResult.Hit;
            damage = 0f;
            return BlowResult.Dodged;
        }
        damage *= through;
        WearOut(target, target.Pack.SlotFor(WornOn.Arm));
        state.Spend((int)(CombatRules.ShieldGuardCost * SteadyOf(target)));
        if (!state.Has(MoveFlags.Exhausted))
            return BlowResult.Blocked;
        state.Daze(CombatRules.BrokenTicks);
        return BlowResult.Broken;
    }
}
