using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Animals: telling players about the ones nearby, and hunting them.</summary>
public sealed partial class GameServer
{
    private const float SeeCreatures = 110f, LoseCreatures = 130f;
    private const int CreaturesEvery = 15;

    /// <summary>Null where no animals live.</summary>
    public WorldCreatures? Creatures { get; private set; }
    private readonly List<Vector3> _people = [], _scary = [];
    private readonly List<WorldCreatures.Person> _prey = [];
    /// <summary>What a guard costs that stops an animal, compared with a blow of a person.</summary>
    private const float AnimalCrush = 1.5f;
    private const uint ParriedAnimalTicks = 60;

    private void StartCreatures()
    {
        if (_terrain == null || _options.Data.Animals is not { } rules)
            return;
        Creatures = new WorldCreatures(_terrain.Map, rules, _collision.WallBetween, (at, reach) => Objects?.NearestFire(at, reach, _ => true) != null, _options.Tame);
        Creatures.Strikes += Maul;
        Creatures.Turned += c =>
        {
            _writer.Begin(MessageType.CreatureGo).VarUInt(c.Id);
            c.Trail.Latest.Write(_writer);
            SendToWatchers(c.Id);
        };
        Creatures.Left += (c, killed) =>
        {
            _writer.Begin(MessageType.CreaturesLeave).Bool(killed);
            _writer.VarUInt(1);
            _writer.VarUInt(c.Id);
            SendToWatchers(c.Id);
            foreach (var p in _players.Values)
                p.Creatures.Remove(c.Id);
        };
    }

    private void SendToWatchers(uint id)
    {
        foreach (var p in _players.Values)
            if (p.Creatures.Contains(id))
                Send(p.Peer, Delivery.Reliable);
    }

    private void UpdateCreatures()
    {
        if (Creatures == null)
            return;
        _people.Clear();
        _scary.Clear();
        _prey.Clear();
        foreach (var p in _players.Values)
        {
            if (p.State.Frame != 0)
                continue;
            _people.Add(p.World);
            // Nobody in a cellar scares anything, but the animals above are still there when they come up.
            bool below = Underground(p.World);
            if (!below)
                _scary.Add(p.World);
            _prey.Add(PreyOf(p, below));
        }
        bool night = _options.Data.Living is { } living && DayTime.Daylight(DayTime.At(DaySeconds, living.DayMinutes)) < 0.3f;
        Creatures.Update(CurrentTick, _people, _scary, _prey, night);
        foreach (var p in _players.Values)
            if ((p.Id + CurrentTick) % CreaturesEvery == 0)
                ShowCreatures(p);
    }

    private WorldCreatures.Person PreyOf(ServerPlayer p, bool below) => new(p.Id, p.World,
        p.State.Swimming || p.State.Frame != 0 || _options.Data.Combat is not { } rules || InPeace(p, rules), below ? _terrain!.Map.Inside(p.World)?.Cellar.Id ?? uint.MaxValue : 0);

    /// <summary>An animal strikes at everyone in front of it. Sleepers are left alone.</summary>
    private void Maul(WorldCreatures.Creature c)
    {
        if (_options.Data.Combat is not { } rules || c.Rules.Attack is not { } attack)
            return;
        var leg = c.Trail.LegAt(CurrentTick);
        Vector3 at = Creatures!.PositionOf(c, CurrentTick);
        (float sin, float cos) = MathF.SinCos(leg.Facing);
        var forward = new Vector3(-sin, 0f, -cos);
        foreach (var p in _players.Values.ToList())
        {
            if (p.State.Frame != 0 || c.Struck.Contains(p.Id) || InPeace(p, rules))
                continue;
            Vector3 to = p.World - at;
            if (MathF.Abs(to.Y) > WorldCreatures.Tall)
                continue;
            to.Y = 0f;
            float distance = to.Length();
            if (distance > attack.Reach || distance > 0.5f && !c.Lands && Vector3.Dot(to, forward) < AttackHalfAngleCos * distance
                || _collision.WallBetween(at + new Vector3(0f, 0.6f, 0f), p.World + new Vector3(0f, 1f, 0f)))
                continue;
            c.Struck.Add(p.Id);
            float damage = attack.Damage;
            var result = Defend(at, attack.Breaks, AnimalCrush, p, ref damage);
            if (result == BlowResult.Parried)
                Creatures.Stun(c, CurrentTick, ParriedAnimalTicks);
            Absorb(p, ref damage);
            _writer.Begin(MessageType.Hit).UInt32(0);
            _writer.UInt32(p.Id);
            _writer.Bool(false);
            _writer.Byte((byte)result);
            Send(p.Peer, Delivery.Reliable);
            // What a guard lets through is a scratch, and no sting.
            if (damage > 0f && attack.Poison > p.Vitals.Poison && result is BlowResult.Hit or BlowResult.Broken)
                (p.Vitals.Poison, p.PoisonedBy) = (attack.Poison, null);
            if (Hurt(p, damage, CauseOf(c.Rules.Kind), at) || result != BlowResult.Hit)
                continue;
            p.State.Flinch();
            if (c.Rules.Kind == CreatureKind.Boar)
                KnockDown(p, forward * 5f + new Vector3(0f, 3f, 0f));
        }
    }

    private static DeathCause CauseOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Boar => DeathCause.Boar, CreatureKind.Wolf => DeathCause.Wolf, CreatureKind.Bear => DeathCause.Bear,
        CreatureKind.Scorpion => DeathCause.Scorpion, _ => DeathCause.Crawler,
    };

    private bool OnSummon(ServerPlayer p, ref PacketReader r)
    {
        var kind = (CreatureKind)r.Byte();
        if (!r.Complete)
            return false;
        if (Creatures == null || p.State.Frame != 0 || _options.Data.Animals!.Kinds.FirstOrDefault(k => k.Kind == kind) is not { } rules)
            return true;
        (float sin, float cos) = MathF.SinCos(p.State.Facing);
        var there = new Vector2(p.World.X - sin * 12f, p.World.Z - cos * 12f);
        uint cave = Underground(p.World) ? _terrain!.Map.Inside(p.World)?.Cellar.Id ?? 0 : 0;
        // Close by in a tunnel, or it would be inside the rock.
        if (cave != 0)
            there = new Vector2(p.World.X - sin * 4f, p.World.Z - cos * 4f);
        for (int i = rules.Attack?.PackLeast ?? 1; i > 0; i--)
            Creatures.Add(rules, there + new Vector2(i - 1, 0f), CurrentTick, cave: cave);
        return true;
    }

    private readonly List<WorldCreatures.Creature> _appeared = [];
    private readonly List<uint> _vanished = [];

    private void ShowCreatures(ServerPlayer p)
    {
        _appeared.Clear();
        _vanished.Clear();
        var here = new Vector2(p.World.X, p.World.Z);
        foreach (var c in Creatures!.All.Values)
        {
            bool known = p.Creatures.Contains(c.Id);
            float limit = known ? LoseCreatures : SeeCreatures;
            bool near = p.State.Frame == 0 && Vector2.DistanceSquared(c.Trail.At(CurrentTick), here) < limit * limit;
            if (near && !known)
                _appeared.Add(c);
            else if (!near && known)
                _vanished.Add(c.Id);
        }
        if (_vanished.Count > 0)
        {
            _writer.Begin(MessageType.CreaturesLeave).Bool(false);
            _writer.VarUInt((uint)_vanished.Count);
            foreach (uint id in _vanished)
            {
                p.Creatures.Remove(id);
                _writer.VarUInt(id);
            }
            Send(p.Peer, Delivery.Reliable);
        }
        if (_appeared.Count == 0)
            return;
        _writer.Begin(MessageType.CreaturesEnter).VarUInt((uint)_appeared.Count);
        foreach (var c in _appeared)
        {
            p.Creatures.Add(c.Id);
            _writer.VarUInt(c.Id);
            _writer.Byte((byte)c.Rules.Kind);
            _writer.VarUInt(c.Cave);
            c.Trail.Latest.Write(_writer);
        }
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>How much of a blow gets past the claws of a scorpion.</summary>
    private const float PastClaws = 0.2f;

    /// <summary>The animal in front that a blow reaches, where the attacker saw it: whichever they aim at, or else the nearest.</summary>
    private (WorldCreatures.Creature Animal, float Distance, bool Aimed)? CreatureInFront(ServerPlayer p, double view, Vector3 forward, float reach)
    {
        if (Creatures == null || p.State.Frame != 0)
            return null;
        (WorldCreatures.Creature Animal, float Distance, bool Aimed)? best = null;
        foreach (uint id in p.Creatures)
        {
            if (!Creatures.All.TryGetValue(id, out var c))
                continue;
            var at = Creatures.PositionOf(c, view);
            Vector3 to = at - p.World;
            // Someone can reach up to the ceiling of a cave.
            if (MathF.Abs(to.Y) > MathF.Max(Locomotion.CapsuleHeight, Leg.Ceiling + 0.3f))
                continue;
            to.Y = 0f;
            var (radius, height) = ArrowFlight.SizeOf(c.Rules.Kind);
            // Large ones are reached where they begin, and not in their middle.
            float middle = to.Length(), distance = MathF.Max(0f, middle - radius + 0.3f), ahead = middle > 0.3f ? Vector3.Dot(to / middle, forward) : 1f;
            bool aimed = ahead >= AimedCos;
            if (distance > reach || ahead < AttackHalfAngleCos || best is { } other && (aimed != other.Aimed ? other.Aimed : distance >= other.Distance)
                || !Sees(p, at + new Vector3(0f, height / 2f, 0f)))
                continue;
            best = (c, distance, aimed);
        }
        return best;
    }

    private void HitCreature(ServerPlayer p, WorldCreatures.Creature target)
    {
        if (WeaponOf(p) != null)
            WearTool(p);
        Tire(p);
        Wound(p, target, DamageOf(p, _options.Data.Combat ?? Harmless), WeaponOf(p) != null && p.State.Has(MoveFlags.Heavy));
    }

    /// <summary>Hurts an animal, and leaves behind what it gives if that kills it.</summary>
    /// <param name="heavy">Whether it was a heavy strike.</param>
    private void Wound(ServerPlayer p, WorldCreatures.Creature target, float damage, bool heavy = false)
    {
        var where = Creatures!.PositionOf(target, CurrentTick);
        bool guarded = WorldCreatures.Guards(target, new Vector2(p.World.X, p.World.Z), CurrentTick);
        if (guarded)
            damage *= PastClaws;
        _writer.Begin(MessageType.CreatureHurt).VarUInt(target.Id);
        _writer.Bool(guarded);
        SendToWatchers(target.Id);
        if (!Creatures.Hurt(target, Math.Max(1, (int)MathF.Round(damage)), CurrentTick))
        {
            Creatures.Provoke(target, PreyOf(p, Underground(p.World)), heavy && !guarded, CurrentTick);
            return;
        }
        p.LeftAMark = true;
        int i = 0;
        foreach (var (item, count) in target.Rules.Gives)
            if (RoomFor(1))
            {
                (float sin, float cos) = MathF.SinCos(i++ * 2.4f);
                Objects!.Drop(where + new Vector3(0f, 0.3f, 0f), [new ItemStack(item.Index, (ushort)count)], new Vector3(sin * 1.2f, 2f, cos * 1.2f));
            }
    }
}
