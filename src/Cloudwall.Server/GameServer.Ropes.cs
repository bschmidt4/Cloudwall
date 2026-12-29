using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Ropes from ballistas. A bolt that sticks in another ship ties both together, and the rope pulls them beside each other, the lighter one further
/// than the heavier. Neither can fly away from the other any more, until someone cuts the rope or what holds it breaks.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How much room is left between two hulls that were pulled together. Anyone can jump that far.</summary>
    internal const float RopeGap = 1.1f;
    /// <summary>A rope that is this many times as long as it should be tears.</summary>
    private const float RopeTears = 1.5f;
    /// <summary>How fast two ships turn and rise to lie side by side, at most.</summary>
    private const float RopeTurns = 0.12f, RopeLifts = 1.2f;

    /// <summary>With more bolts than this in one ship the oldest falls out, unless a rope is still on it.</summary>
    private const int MostBolts = 12;

    private sealed class Rope(uint id, Ship from, Piece gun, uint arrow)
    {
        public readonly uint Id = id;
        public readonly Ship From = from;
        public readonly Piece Gun = gun;
        public uint Arrow = arrow;
        public Ship? To;
        /// <summary>What the bolt sticks in, and where, along the axes of that ship.</summary>
        public Piece? In;
        public Vector3 At, Way;
        public bool Cut;
        /// <summary>The player it went through, or what is left of someone's crew.</summary>
        public ServerPlayer? Who;
        public Captive? Caught;
        public uint Since;
        /// <summary>Since when it ties two ships together.</summary>
        public uint HeldSince;
        public ShipRope Shown => new(Id, Cut ? 0 : Gun.Id, Cut ? (ushort)0 : From.Id, Arrow, To?.Id ?? 0, At, Way, Who?.Id ?? 0, (byte)(Caught == null ? 0 : (int)Caught.Kind.Kind + 1), Since);
        public Vector3 Tail => Shown.Tail;
        public Ship? Other(Ship ship) => ship == From ? To : ship == To ? From : null;
    }

    /// <summary>One of a crew who is pulled over to another ship, and is on none until then.</summary>
    private sealed record Captive(CreatureRules Kind, float Strength, int Health, ushort Of, uint Look, byte Number);

    /// <summary>All of them, by the ballista that each comes from.</summary>
    private readonly SortedDictionary<uint, Rope> _ropes = [];
    /// <summary>Bolts that still stick somewhere without one, the oldest first.</summary>
    private readonly List<Rope> _bolts = [];
    private uint _nextBolt = 1;

    /// <summary>For tests: every rope that holds two ships together.</summary>
    internal IEnumerable<ShipRope> Ropes => _ropes.Values.Where(r => r.To != null).Select(r => r.Shown);

    internal int BoltsIn(ushort ship) => _bolts.Count(b => b.To!.Id == ship);

    private IEnumerable<Rope> RopesOn(Ship ship) => _ropes.Values.Where(r => r.To != null && r.Other(ship) != null);

    /// <summary>What someone sees while they cut one: the bolt that it belongs to.</summary>
    private uint RopeOf => _options.Data.Ballista?.Aims.Ball.Index ?? 0u;

    /// <summary>A bolt is in the air with a rope behind it.</summary>
    private void Trail(Ship from, Piece gun, uint arrow) => Show(_ropes[gun.Id] = new Rope(_nextBolt++, from, gun, arrow));

    /// <summary>The way of a bolt is over. Its rope is gone if it doesn't stick in anything.</summary>
    private void Trailed(uint ballista, uint arrow)
    {
        if (ballista != 0 && _ropes.TryGetValue(ballista, out var rope) && rope.Arrow == arrow)
            Cut(ballista);
    }

    /// <summary>A bolt hit a ship. It holds in everything but balloons, which it goes through.</summary>
    private void Stick(Arrow arrow, ushort struck, Vector3 local, Vector3 way)
    {
        if (!_ropes.TryGetValue(arrow.Shot.Rope, out var rope) || rope.Arrow != arrow.Id || !_ships.TryGetValue(struck, out var ship) || ship == rope.From)
            return;
        (Piece Piece, float Far)? hit = null;
        foreach (var (_, piece, far) in ship.Hull.PiecesNear(local, 0.4f))
            if (hit == null || far < hit.Value.Far)
                hit = (piece, far);
        if (hit is not var (its, _) || its.Shape == PieceShape.Balloon)
            return;
        (rope.Arrow, rope.To, rope.In, rope.At, rope.Way, rope.HeldSince) = (0, ship, its, local, Vector3.Normalize(way), CurrentTick);
        Show(rope);
    }

    /// <summary>A bolt goes through someone, and drags them to the ship that it came from.</summary>
    private void Spear(Arrow arrow, ServerPlayer target, Vector3 flying)
    {
        if (target.Asleep || !_ropes.TryGetValue(arrow.Shot.Rope, out var rope) || rope.Arrow != arrow.Id || target.State.Frame == rope.From.Id || _ropes.Values.Any(r => r.Who == target))
            return;
        // Off whatever they rode or carried
        LetGo(target);
        LetGoOfRope(target, target.Roped, target.Roped);
        StopMaking(target);
        Vector3 goal = ShipRope.Goal(rope.From.Home, rope.Gun);
        target.State.Spear(rope.From.Id, goal, (byte)_options.Data.Ballista!.Drag, Vector3.Distance(Under(rope.From).ToWorld(goal), target.World + new Vector3(0f, Locomotion.ChestHeight, 0f)));
        (rope.Arrow, rope.Who, rope.Since, rope.Way) = (0, target, CurrentTick, Vector3.Normalize(flying));
        Show(rope);
    }

    /// <summary>The same for one of a crew, who disappears from there and turns up again on the other ship.</summary>
    private void Spear(Arrow arrow, WorldCreatures.Creature target, Vector3 flying)
    {
        if (target.Health <= 0 || target.Band is not { Kind: WorldCreatures.BandKind.Crew } || !_ropes.TryGetValue(arrow.Shot.Rope, out var rope) || rope.Arrow != arrow.Id || target.Frame == rope.From.Id
            || !_herds.TryGetValue(target.Frame, out var herd) || CreatureOf(target.Id) != target)
            return;
        ushort of = _boarders.Find(b => b.Band == target.Band)?.Of?.Ship.Id ?? target.Frame;
        rope.At = Under(rope.From).ToLocal(PlaceOf(target, CurrentTick, CurrentTick));
        (rope.Arrow, rope.Caught, rope.Since, rope.Way) = (0, new Captive(target.Rules, target.Strength, target.Health, of, target.Look, target.Number), CurrentTick, Vector3.Normalize(flying));
        herd.Dispatch(target, CurrentTick);
        Show(rope);
    }

    /// <summary>For how long one of a crew hangs there before they have climbed up the rope, and how long pirates look at someone who hangs there before they cut it.</summary>
    private const uint ClimbsUp = 12 * SimConfig.TickRate, LetsHang = 14 * SimConfig.TickRate;

    /// <summary>Minds whoever hangs from a rope. Those of a crew climb up in the end. Returns whether a rope is done with.</summary>
    private bool Delivers(Rope rope)
    {
        if (rope.Who is { } who)
            return who.State.Speared == 0 || who.State.HookFrame != rope.From.Id || !_players.ContainsKey(who.Id)
                || _pirates.ContainsKey(rope.From.Id) && CurrentTick - rope.Since > LetsHang;
        if (rope.Caught is not { } caught)
            return false;
        Vector3 goal = ShipRope.Goal(rope.From.Home, rope.Gun);
        float drag = _options.Data.Ballista!.Drag;
        if (rope.Shown.CaughtAt(goal, CurrentTick - (double)ClimbsUp, drag) != rope.Shown.CaughtAt(goal, double.MaxValue, drag))
            return false;
        rope.Caught = null;
        if (LandingsOn(rope.From, Under(rope.From).ToWorld(goal), 1) is not [var place, ..])
            return true;
        if (!_herds.TryGetValue(rope.From.Id, out var herd))
            herd = OpenHerd(rope.From);
        herd.NewPlan();
        var raider = _pirates.GetValueOrDefault(caught.Of);
        var some = _boarders.Find(b => b.On == rope.From && b.Of == raider);
        if (some == null)
        {
            some = new Boarders(raider, rope.From, herd.Man([], CurrentTick, caught.Strength));
            _boarders.Add(some);
        }
        herd.Recruit(some.Band, caught.Kind, place, 0f, CurrentTick, caught.Strength, caught.Health, Stance.Drops, caught.Look, caught.Number);
        return true;
    }

    /// <summary>A rope holds nothing any more. The bolt stays where it is, for as long as that is there.</summary>
    private void Cut(uint ballista)
    {
        if (!_ropes.Remove(ballista, out var rope))
            return;
        if (rope.Who is { State.Speared: > 0 } who && who.State.HookFrame == rope.From.Id)
            // From there they fall, unless they have wings.
            who.State.Unhook();
        // Nobody holds on to whoever is out there any more.
        (rope.Cut, rope.Arrow, rope.Who, rope.Caught) = (true, 0, null, null);
        if (Sticks(rope))
        {
            _bolts.Add(rope);
            if (BoltsIn(rope.To!.Id) > MostBolts)
                Fall(_bolts.First(b => b.To == rope.To));
        }
        else
            rope.To = null;
        Show(rope);
    }

    private bool Sticks(Rope rope) => rope.To is { } ship && _ships.GetValueOrDefault(ship.Id) == ship && ship.Hull.Find(rope.In!.Id) != null;

    private void Fall(Rope bolt)
    {
        _bolts.Remove(bolt);
        ushort from = bolt.To!.Id;
        bolt.To = null;
        Show(bolt, from);
    }

    /// <param name="also">A ship that it was in until now.</param>
    private void Show(Rope rope, ushort also = 0)
    {
        foreach (var p in _byPeer.Values)
            if (p.Ships.Contains(rope.From.Id) || p.Ships.Contains(also) || rope.To != null && p.Ships.Contains(rope.To.Id))
            {
                WriteRope(rope.Shown);
                Send(p.Peer, Delivery.Reliable);
            }
    }

    private void WriteRope(in ShipRope rope)
    {
        _writer.Begin(MessageType.ShipRope).VarUInt(rope.Id);
        _writer.VarUInt(rope.Ballista);
        _writer.UInt16(rope.From);
        _writer.VarUInt(rope.Arrow);
        _writer.UInt16(rope.To);
        _writer.Vector3(rope.At);
        _writer.Vector3(rope.Way);
        _writer.VarUInt(rope.Who);
        _writer.Byte(rope.Catch);
        _writer.VarUInt(rope.Since);
    }

    /// <summary>Where it begins and ends in the world.</summary>
    private (Vector3 From, Vector3 To) EndsOf(Rope rope) => (Under(rope.From).ToWorld(ShipCannon.Middle(rope.From.Home, rope.Gun)),
        rope.Who is { } who ? who.World + new Vector3(0f, Locomotion.ChestHeight, 0f) : rope.To is { } to ? Under(to).ToWorld(rope.Tail) : Under(rope.From).ToWorld(rope.Shown.CaughtAt(ShipRope.Goal(rope.From.Home, rope.Gun), CurrentTick, _options.Data.Ballista!.Drag, 0f)));

    private bool NearRope(ServerPlayer p, Rope rope, float slack) =>
        EndsOf(rope) is var (from, to) && ShipRope.ReachTo(p.World, from, to) < ShipRope.Reach + slack;

    /// <summary>Lets go of everything that nothing holds any more.</summary>
    private void UpdateRopes()
    {
        List<uint>? gone = null;
        foreach (var (id, rope) in _ropes)
            if (_ships.GetValueOrDefault(rope.From.Id) != rope.From || rope.From.Hull.Find(id) == null || Delivers(rope)
                || rope.To != null && (!Sticks(rope) || EndsOf(rope) is var (a, b) && Vector3.Distance(a, b) > _options.Data.Ballista!.Length * RopeTears))
                (gone ??= []).Add(id);
        foreach (uint id in gone ?? [])
            Cut(id);
        for (int i = _bolts.Count - 1; i >= 0; i--)
            if (!Sticks(_bolts[i]))
                Fall(_bolts[i]);
    }

    private float GapBetween(Ship ship, Ship other) => ShipRope.Between(ship.Columns, Under(ship), other.Columns, Under(other)).Gap;

    /// <summary>
    /// What a ship does that is tied to others. All of them go where they pull together, those with more weight more than the others, and on top of
    /// that they come closer until they lie side by side.
    /// </summary>
    private void Tow(Ship ship, ref ShipWish goes, uint head)
    {
        if (_ropes.Count == 0 || _options.Data.Ballista is not { } rules)
            return;
        var at = ship.Frame.Last.PlacedAt(head, Frames);
        Vector3 speed = at.Out(goes.Speed);
        float spin = goes.Spin;
        bool tied = false;
        foreach (var rope in RopesOn(ship))
        {
            tied = true;
            var other = rope.Other(ship)!;
            var there = other.Frame.Last.PlacedAt(head, Frames);
            float mine = ship.Shape.Grams + ship.Cargo, theirs = other.Shape.Grams + other.Cargo, share = other.Tied >= 0 ? 1f : theirs / MathF.Max(1f, mine + theirs);
            var (gap, way) = ShipRope.Between(ship.Columns, at, other.Columns, there);
            speed += ((other.Tied >= 0 ? there.Speed : there.Out(other.Alone.Speed)) - speed) * share;
            speed += (way * Math.Clamp((gap - RopeGap) * 0.6f, -0.5f, rules.Reel) + new Vector3(0f, Math.Clamp((there.Middle.Y - at.Middle.Y) * 0.4f, -RopeLifts, RopeLifts), 0f)) * share;
            // Whichever end is ahead
            spin += (Math.Clamp(MathF.IEEERemainder(there.Yaw - at.Yaw, MathF.PI) * 0.4f, -RopeTurns, RopeTurns) - spin) * share;
        }
        if (!tied)
            return;
        // In steps, or its way would change in every tick.
        speed = at.In(speed) * 20f;
        goes = new ShipWish(new Vector3(MathF.Round(speed.X), MathF.Round(speed.Y), MathF.Round(speed.Z)) / 20f, MathF.Round(spin * 100f) / 100f);
    }
}
