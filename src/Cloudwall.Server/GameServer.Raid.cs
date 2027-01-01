using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Breaking what others built. Damage is the same number as wear, so a neglected base is easier to break into. Once all of its
/// owners have been away for a while it is much tougher.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How far the server lets someone set a charge. Players see a little less.</summary>
    private const float ChargeReach = 4.5f;
    private const float ChargeRange = 200f, BlastRange = 400f;
    private const int MostCharges = 300;
    /// <summary>Other charges nearby go off this long after one.</summary>
    private const uint ChainTicks = 4;

    /// <summary>A charge that burns. A crash in these few seconds loses it, which is no reason to save them.</summary>
    private sealed class Charge(uint id, Vector3 at, uint ends, BlastKind kind, ServerPlayer by)
    {
        public readonly uint Id = id;
        public readonly Vector3 At = at;
        public uint Ends = ends;
        public readonly BlastKind Kind = kind;
        public readonly ServerPlayer By = by;
        /// <summary>Everyone who was told about it.</summary>
        public readonly HashSet<uint> Told = [];
    }

    private readonly List<Charge> _charges = [];
    private uint _nextCharge = 1;
    /// <summary>When each player left, and when something of theirs was last damaged. Whoever isn't in here has been away for long.</summary>
    private readonly Dictionary<string, uint> _leftAt = [], _raidedAt = [];

    /// <summary>
    /// Whether everyone who owns something has been away for so long that it is tougher. Damage puts that off, or logging out
    /// would be a way out of a raid, but only until it has begun.
    /// </summary>
    private bool Unattended(string owner, RaidRules rules)
    {
        IEnumerable<string> owners = _book.ClanOf(owner)?.Members ?? [owner];
        foreach (string key in owners)
            if (_byPeer.Values.Any(p => p.Key == key) || Lately(_leftAt, key, rules) || Lately(_raidedAt, key, rules))
                return false;
        return true;
    }

    /// <summary>
    /// Before a clan loses someone: whoever of it is away was looked after until now if any of them is here, or leaving a clan would make a base
    /// tougher in the middle of a raid.
    /// </summary>
    private void PartFrom(IReadOnlyList<string> members)
    {
        bool here = _byPeer.Values.Any(p => members.Contains(p.Key));
        foreach (var when in new[] { _leftAt, _raidedAt })
            if (here && when == _leftAt || members.Any(when.ContainsKey))
            {
                uint latest = here && when == _leftAt ? CurrentTick : CurrentTick - members.Where(when.ContainsKey).Min(m => CurrentTick - when[m]);
                foreach (string member in members)
                    when[member] = latest;
            }
    }

    /// <summary>Who was here or raided so recently that it matters after a restart, and when, in seconds since 1970.</summary>
    private Dictionary<string, long>? Watched()
    {
        if (_options.Data.Raiding is not { } rules)
            return null;
        var all = new Dictionary<string, long>();
        foreach (var when in new[] { _leftAt, _raidedAt })
            foreach (var (key, tick) in when.ToList())
                if (Lately(when, key, rules))
                    all[key] = Math.Max(all.GetValueOrDefault(key), Clock() - (CurrentTick - tick) / SimConfig.TickRate);
                else
                    when.Remove(key);
        foreach (var p in _byPeer.Values)
            all[p.Key] = Clock();
        return all;
    }

    private void WatchAgain(Dictionary<string, long>? saved)
    {
        foreach (var (key, at) in saved ?? [])
            // Never dropped if the clock was set back, or a base would be tougher at once in the middle of a raid.
            if (Math.Max(0, Clock() - at) is < 1_000_000 and var ago)
                // Before the first tick, which is fine as only differences count.
                _leftAt[key] = CurrentTick - (uint)ago * SimConfig.TickRate;
    }

    private bool Lately(Dictionary<string, uint> when, string key, RaidRules rules) => when.TryGetValue(key, out uint tick) && CurrentTick - tick < rules.AwayAfter;

    /// <summary>Whether a piece was damaged so recently that nobody can repair or replace it. A restart forgets that, which matters for a minute at most.</summary>
    private bool JustHit(Piece piece) => _options.Data.Raiding is { } rules && _pieceInfo[piece.Id] is { HitTick: not 0 } info
        && CurrentTick - info.HitTick < (info.OnShip && FindPiece(piece.Id)?.Ship is { Moored: false } ? rules.ShipMendWait : rules.MendWait);

    /// <summary>The same for a whole ship, of which a piece may be gone already.</summary>
    private bool JustHit(Ship ship) => _options.Data.Raiding is { } rules && ship.HitTick != 0 && CurrentTick - ship.HitTick < (ship.Moored ? rules.MendWait : rules.ShipMendWait);

    /// <summary>Where a piece of a house was broken in a raid, and when. Forgotten as soon as others may be built there.</summary>
    private readonly List<(Vector3 At, uint Tick)> _holes = [];
    private const float HoleReach = 2.5f;

    /// <summary>Whether a raid just broke something here.</summary>
    private bool JustBroken(Vector3 at)
    {
        if (_options.Data.Raiding is not { } rules)
            return false;
        _holes.RemoveAll(h => CurrentTick - h.Tick >= rules.MendWait);
        return _holes.Exists(h => Vector3.DistanceSquared(h.At, at) < HoleReach * HoleReach);
    }

    /// <summary>Breaks a piece a little further. Returns whether nothing is left of it.</summary>
    /// <param name="by">Who struck it, or 0 for a blast.</param>
    private bool Damage(Building building, Piece piece, float amount, RaidRules rules, uint by = 0)
    {
        if (amount <= 0f)
            return false;
        var info = _pieceInfo[piece.Id];
        var ship = info.OnShip ? ShipOf(building) : null;
        if (ship != null && Does(ship, ShipDeed.Ward))
            amount *= WardLeaves;
        // A ship that is not moored has nothing to do with the base, or shooting at it somewhere else would make that easier to raid.
        bool based = ship is not { Moored: false }, tough = based && Unattended(info.Owner, rules);
        if (based && !tough)
            _raidedAt[info.Owner] = CurrentTick;
        info.Worn += amount / (rules.Toughness(piece.Kind, onShip: !based) * (tough ? rules.AwayTimes : 1f));
        // The whole ship hangs from its first keel, which holds until nothing else is left, or a few hits would end what should sink slowly.
        if (ship != null && piece is { Shape: PieceShape.Keel, At: { X: 0, Z: 0 } } && building.Pieces.Count > 1)
            info.Worn = Math.Min(info.Worn, 0.99);
        info.HitTick = CurrentTick;
        ship?.Changed();
        ship?.HitTick = CurrentTick;
        // A hair less than all of it would look and feel like nothing is left.
        bool broken = info.Worn >= 0.9999;
        Vector3 middle = Under(ship).ToWorld(building.MiddleOf(piece));
        _writer.Begin(MessageType.PieceStruck).VarUInt(by);
        _writer.VarUInt(piece.Id);
        _writer.Byte((byte)(broken ? 100.0 : Math.Clamp(info.Worn * 100.0, 0.0, 99.0)));
        _writer.Bool(tough);
        foreach (var p in _byPeer.Values)
            if (p.Id == by || Vector3.DistanceSquared(p.World, middle) < StruckRange * StruckRange && (ship != null ? p.Ships.Contains(ship.Id) : p.Buildings.Contains(building.Id)))
                Send(p.Peer, Delivery.Reliable);
        if (broken && ship == null)
            _holes.Add((middle, CurrentTick));
        if (broken)
            Crumble(building, piece);
        else
            _unsavedPieces.Add(piece.Id);
        return broken;
    }

    /// <summary>Swings an axe or a pick at what somebody else built, if that is in front of them and nothing else is nearer.</summary>
    private bool SwingAtPiece(ServerPlayer p, float nearer)
    {
        if (_options.Data.Raiding is not { } rules || Builds == null || p.Pack.KindIn(p.Hand) is not { Breaks: > 0f } tool)
            return false;
        (Building Building, Piece Piece, float Distance)? first = null;
        foreach (var (map, on) in AllBuilt(null))
            if (map.InFront(on.ToLocal(Eyes(p)), on.FacingIn(FacingOf(p)), p.Pitch) is { } met && !(met.Distance >= first?.Distance))
                first = met;
        if (first is not var (building, piece, distance) || distance > nearer || Allowed(p, _pieceInfo[piece.Id].Owner))
            return false;
        // Nobody can be hurt there, so nobody could stop them either.
        if (_options.Data.Combat is { } combat && InPeace(p, combat))
        {
            RefuseNowAndThen(p, BuildProblem.NearArrivals);
            return true;
        }
        float harm = RaidRules.Harm(tool, piece.Kind);
        if (harm > 0f)
        {
            WearTool(p);
            Damage(building, piece, harm, rules, p.Id);
            Provoke(ShipOf(building)?.Id ?? 0, p);
        }
        return true;
    }

    // --- Fire powder ----------------------------------------------------------------------------

    /// <summary>Sets down a charge and lights it.</summary>
    private bool OnSetCharge(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        var at = r.Vector3();
        if (!r.Complete || !(at.Length() < 1e6f))
            return false;
        if (p.State.Burden != Burden.None || p.State.Swimming || p.State.Climbing || !Holds(p, slot, item) || _options.Data.Items[item].Blast is not { } kind || !MayHaul(p))
            return true;
        if (_charges.Count >= MostCharges)
        {
            Refuse(p, BuildProblem.Littered);
            return true;
        }
        if (Vector3.Distance(at, Eyes(p)) > ChargeReach || !Sees(p, at))
        {
            Refuse(p, BuildProblem.TooFar);
            return true;
        }
        // It lies on whatever is below. On an island it would stay behind, and in water it goes out.
        if (p.State.Frame != 0 || !_collision.Ray(at, at - new Vector3(0f, 6f, 0f), out var ground) || _collision.WaterAt(ground, out _) > ground.Y
            || _options.Data.Combat is { } combat && _terrain?.Map.Land.Starts.Any(s => new Vector2(s.X - ground.X, s.Z - ground.Z).Length() < combat.Peace + kind.HurtReach) == true)
        {
            Refuse(p, BuildProblem.NotHere);
            return true;
        }
        if (Objects?.LooseAt(ground) == true)
        {
            // It would hang in the air once that is moved.
            Refuse(p, BuildProblem.NotHere);
            return true;
        }
        p.Pack.UseUp(slot);
        PackChanged(p);
        var charge = new Charge(_nextCharge++, ground, CurrentTick + kind.Ticks, kind, p);
        _charges.Add(charge);
        ShowCharge(charge);
        return true;
    }

    /// <summary>Tells everyone near a burning charge who doesn't know of it yet.</summary>
    private void ShowCharge(Charge charge)
    {
        foreach (var p in _byPeer.Values)
        {
            if (Vector3.DistanceSquared(p.World, charge.At) > ChargeRange * ChargeRange || !charge.Told.Add(p.Id))
                continue;
            _writer.Begin(MessageType.ChargeSet).VarUInt(charge.Id);
            _writer.Vector3(charge.At);
            _writer.VarUInt(charge.Ends > CurrentTick ? charge.Ends - CurrentTick : 0);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    private void SendAround(Vector3 at, float range)
    {
        foreach (var p in _byPeer.Values)
            if (Vector3.DistanceSquared(p.World, at) < range * range)
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Call once per tick. A heap of charges goes off one by one, because each has a lot to tell everyone around.</summary>
    private void BurnCharges()
    {
        // Whoever comes closer or logs in has to see those that already burn.
        if (CurrentTick % 10 == 0)
            foreach (var burning in _charges)
                ShowCharge(burning);
        int next = _charges.FindIndex(c => CurrentTick >= c.Ends);
        if (next < 0)
            return;
        var charge = _charges[next];
        _charges.RemoveAt(next);
        GoOff(charge);
    }

    private void GoOff(Charge charge)
    {
        var kind = charge.Kind;
        Vector3 middle = charge.At + new Vector3(0f, 0.3f, 0f);
        _writer.Begin(MessageType.Blast).VarUInt(charge.Id);
        _writer.Vector3(middle);
        SendAround(middle, BlastRange);
        // People before walls, as those still protect whoever is behind them.
        if (_options.Data.Combat is { } combat)
        {
            _inTheWay.Clear();
            _grid.Query(middle, kind.HurtReach + 2f, _inTheWay);
            foreach (uint id in _inTheWay.ToList())
                if (TryPerson(id, out var p) && !InPeace(p, combat) && (p == charge.By || !SafeNow(p)))
                {
                    Vector3 body = p.World with { Y = Math.Clamp(middle.Y, p.World.Y, p.World.Y + Locomotion.CapsuleHeight) }, chest = p.World + new Vector3(0f, 1f, 0f);
                    float share = BlastKind.ShareAt(Vector3.Distance(body, middle), kind.HurtReach), harm = kind.Hurts * share;
                    if (share <= 0f || _collision.WallBetween(middle, chest))
                        continue;
                    if (Warded(p, ref harm))
                        continue;
                    StrikeSteed(p, harm, charge.By);
                    Absorb(p, ref harm);
                    if (Hurt(p, harm, DeathCause.Blast, middle, charge.By) || share < 0.3f)
                        continue;
                    Vector3 away = (p.World - middle) with { Y = 0f };
                    KnockDown(p, (away.Length() > 0.1f ? Vector3.Normalize(away) : Vector3.UnitX) * (8f * share) + new Vector3(0f, 4f * share, 0f));
                }
        }
        foreach (uint id in Objects?.Flyers.ToList() ?? [])
            if (Objects!.PoseOf(id) is { } pose && pose.Position + new Vector3(0f, 0.7f, 0f) is var body && Vector3.Distance(body, middle) < kind.HurtReach && !_collision.WallBetween(middle, body))
                StrikeWaiting(id, kind.Hurts * BlastKind.ShareAt(Vector3.Distance(body, middle), kind.HurtReach), charge.By);
        // Animals only exist while someone is near enough to know of them. They blame whoever lit it, who may have left and come back,
        // and nobody else, even if that person is gone.
        var felt = new HashSet<uint>();
        var by = _players.Values.FirstOrDefault(p => p.Key == charge.By.Key) ?? charge.By;
        foreach (var near in _players.Values.Where(p => Vector3.DistanceSquared(p.World, middle) < BlastRange * BlastRange).ToList())
            foreach (uint id in near.Creatures.ToList())
                if (felt.Add(id) && CreatureOf(id) is { } c && PlaceOf(c, CurrentTick, CurrentTick) + new Vector3(0f, 0.4f, 0f) is var place && !_collision.WallBetween(middle, place)
                    && kind.Hurts * BlastKind.ShareAt(Vector3.Distance(place, middle), kind.HurtReach) is > 0f and var harm)
                    Wound(by, c, harm, peaceful: false);
        if (_options.Data.Raiding is { } rules && Builds != null)
            foreach (var (map, on) in AllBuilt(null).ToList())
                foreach (var (building, piece, distance) in map.PiecesNear(on.ToLocal(middle), kind.Reach).ToList())
                    // It may have fallen with another one.
                    if (map.Find(piece.Id) != null)
                        Damage(building, piece, kind.Damage * BlastKind.ShareAt(distance, kind.Reach), rules);
        foreach (var other in _charges)
            if (Vector3.Distance(other.At, charge.At) < kind.Reach)
                other.Ends = Math.Min(other.Ends, CurrentTick + ChainTicks);
        Ignite(charge.At, by);
    }
}
