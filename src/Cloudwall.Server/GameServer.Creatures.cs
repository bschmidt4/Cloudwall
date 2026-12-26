using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Animals: telling players about the ones nearby, and hunting them.</summary>
public sealed partial class GameServer
{
    private const float SeeCreatures = 110f, LoseCreatures = 130f;
    private const int CreaturesEvery = 15;

    /// <summary>Null where no animals live.</summary>
    public WorldCreatures? Creatures { get; private set; }
    private readonly List<Vector3> _people = [], _scary = [];

    private void StartCreatures()
    {
        if (_terrain == null || _options.Data.Animals is not { } rules)
            return;
        Creatures = new WorldCreatures(_terrain.Map, rules, _collision.WallBetween);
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
        foreach (var p in _players.Values)
        {
            if (p.State.Frame != 0)
                continue;
            _people.Add(p.World);
            // Nobody in a cellar scares anything, but the animals above are still there when they come up.
            if (!Underground(p.World))
                _scary.Add(p.World);
        }
        Creatures.Update(CurrentTick, _people, _scary);
        foreach (var p in _players.Values)
            if ((p.Id + CurrentTick) % CreaturesEvery == 0)
                ShowCreatures(p);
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
            c.Trail.Latest.Write(_writer);
        }
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>The health of animals is counted in hits, and this is one.</summary>
    private const float DamagePerHit = 5f;

    /// <summary>Hits the nearest animal in front, where the attacker saw it. Returns false if there was none.</summary>
    private bool HitCreature(ServerPlayer p, double view, Vector3 forward, float reach)
    {
        if (Creatures == null || p.State.Frame != 0)
            return false;
        WorldCreatures.Creature? target = null;
        float nearest = reach;
        foreach (uint id in p.Creatures)
        {
            if (!Creatures.All.TryGetValue(id, out var c))
                continue;
            var at = Creatures.PositionOf(c, view);
            Vector3 to = at - p.World;
            if (MathF.Abs(to.Y) > Locomotion.CapsuleHeight)
                continue;
            to.Y = 0f;
            float distance = to.Length();
            if (distance > nearest || (distance > 0.3f && Vector3.Dot(to / distance, forward) < AttackHalfAngleCos) || !Sees(p, at + new Vector3(0f, 0.3f, 0f)))
                continue;
            (target, nearest) = (c, distance);
        }
        if (target == null)
            return false;
        if (WeaponOf(p) != null)
            WearTool(p);
        Wound(p, target, DamageOf(p, _options.Data.Combat ?? Harmless));
        return true;
    }

    /// <summary>Hurts an animal, and leaves behind what it gives if that kills it.</summary>
    private void Wound(ServerPlayer p, WorldCreatures.Creature target, float damage)
    {
        var where = Creatures!.PositionOf(target, CurrentTick);
        _writer.Begin(MessageType.CreatureHurt).VarUInt(target.Id);
        SendToWatchers(target.Id);
        int hits = Math.Max(1, (int)MathF.Round(damage / DamagePerHit));
        if (!Creatures.Hurt(target, hits, CurrentTick))
            return;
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
