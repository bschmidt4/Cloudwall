using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// The two legendary powers. One raises the land for good for as long as its owner holds the button, the other holds an island in its place. Only
/// one of each is in the world, and they rest for hours, by the real clock, also while their owner is away.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Everybody hears this many ticks before that the ground moves, so that it rises under everyone at the same moment.</summary>
    private const uint RiseLead = 24;
    private const uint StampEvery = 3;
    /// <summary>How fast the place where it rises can follow someone's look, in meters per second, and how much slower and closer than this they hold still.</summary>
    private const float RiseFollows = 7f, HoldsStill = 1.5f;
    /// <summary>Hardly any time still makes it rest for this many seconds.</summary>
    private const int LeastRest = 600;
    /// <summary>How long an island is held, in seconds.</summary>
    private const int HoldSeconds = 3600;
    /// <summary>Hills and walls that this many tiles away are still drawn.</summary>
    private const int FarRange = 16;

    /// <summary>Someone who raises the land right now, or ground that is still on its way up after that.</summary>
    private sealed class Raising(ServerPlayer by, Landrise land, HashSet<int> peers)
    {
        public readonly ServerPlayer By = by;
        public readonly Landrise Land = land;
        /// <summary>Those who were told of its beginning. Everyone else gets the ground once it is done.</summary>
        public readonly HashSet<int> Peers = peers;
        public Vector2 At;
        public float Radius = Landrise.Narrow, Broadest = Landrise.Narrow;
        /// <summary>Where they looked last, and how fast that moves along the ground, evened out over a moment.</summary>
        public Vector2 Aim;
        public float Pace;
        public uint Held;
        public bool Ended;
    }

    private readonly List<Raising> _raisings = [];
    private uint _nextRaising = 1;

    private bool Rests(ServerPlayer p) => !p.God && Clock() < p.Powers.ReadyAt;

    private void LetRest(ServerPlayer p, float seconds)
    {
        p.Powers = p.Powers with { ReadyAt = Clock() + (long)MathF.Ceiling(seconds) };
        p.LeftAMark = true;
        SendPowers(p);
    }

    private void Tell(ServerPlayer p, LegendNote note)
    {
        if (CurrentTick < p.NextRefusal)
            return;
        p.NextRefusal = CurrentTick + 2 * SimConfig.TickRate;
        _writer.Begin(MessageType.LegendSays).Byte((byte)note);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Raising the land -----------------------------------------------------------------------

    private void RaiseLand(ServerPlayer p, in PlayerInput input, SpellKind kind)
    {
        if (_terrain == null || Rests(p) || _raisings.Exists(r => r.By == p && !r.Ended))
            return;
        var map = _terrain.Map;
        Vector3 eyes = Eyes(p), way = CannonRules.Way(input.YawRadians, input.PitchRadians);
        if (GroundSeen(map.StandingHeightAt, eyes, way, kind.Far) is not { } seen)
        {
            Tell(p, LegendNote.TooFar);
            return;
        }
        bool bridges = Gapes(p.World, seen, way, kind.Far);
        var at = new Vector2(seen.X, seen.Z);
        if (bridges)
            at = OnLevel(eyes, way, p.World.Y, kind.Far);
        // Two at once would each put the ground back to what it was for them.
        if (_raisings.Exists(r => Vector2.Distance(r.At, at) < 2f * (kind.Far + Landrise.Broad)))
        {
            Tell(p, LegendNote.Busy);
            return;
        }
        var land = new Landrise(map, _nextRaising++, bridges ? p.World.Y : float.NaN);
        var tile = TerrainMap.TileOf((int)at.X, (int)at.Y);
        _raisings.Add(new Raising(p, land, [.. _byPeer.Values.Where(o => o.KnownTiles.Contains(tile)).Select(o => o.Peer)]) { At = at, Aim = at });
        // As if they held it to the end, in case they leave before that. It becomes less when they let go.
        LetRest(p, p.God ? 0f : kind.Hours * 3600f);
        p.LeftAMark = true;
    }

    /// <summary>Where someone looks at the ground, as far away as they can reach at most, or null if they look at the sky.</summary>
    private static Vector3? GroundSeen(Func<float, float, float> height, Vector3 eyes, Vector3 way, float far)
    {
        for (float d = 0.5f; d <= far; d += 0.25f)
            if (eyes + way * d is var at && height(at.X, at.Z) is var ground && ground >= at.Y)
                return at with { Y = ground };
        // Whoever looks around like anyone does sees the ground a hundred meters away.
        const float sky = 0.2f;
        var flat = new Vector2(way.X, way.Z);
        if (way.Y > sky || flat.Length() < 1e-3f)
            return null;
        flat = Vector2.Normalize(flat) * far;
        return height(eyes.X + flat.X, eyes.Z + flat.Y) is var there && float.IsFinite(there) ? new Vector3(eyes.X + flat.X, there, eyes.Z + flat.Y) : null;
    }

    /// <summary>Whether they look into a gap that has another side: down a cliff or into water, with ground about as high as theirs beyond.</summary>
    private bool Gapes(Vector3 feet, Vector3 seen, Vector3 way, float far)
    {
        const float deep = 2.5f;
        var map = _terrain!.Map;
        if (seen.Y > feet.Y - deep && !(map.Land.WaterAt(seen.X, seen.Z, out _) > seen.Y + 0.5f))
            return false;
        var flat = Vector2.Normalize(new Vector2(way.X, way.Z) + new Vector2(1e-6f, 0f));
        for (float d = Vector2.Distance(new(seen.X, seen.Z), new(feet.X, feet.Z)); d <= far; d += 1f)
            if (new Vector2(feet.X, feet.Z) + flat * d is var at && map.StandingHeightAt(at.X, at.Y) > feet.Y - deep)
                return true;
        return false;
    }

    /// <summary>Where someone looks at a level as high as their feet were.</summary>
    private static Vector2 OnLevel(Vector3 eyes, Vector3 way, float level, float far)
    {
        float down = eyes.Y - level, along = way.Y < -0.01f ? down / -way.Y : float.MaxValue, flat = new Vector2(way.X, way.Z).Length();
        return new Vector2(eyes.X, eyes.Z) + new Vector2(way.X, way.Z) / MathF.Max(flat, 1e-4f) * MathF.Min(far, along * flat);
    }

    /// <summary>Call once per tick, before anyone moves.</summary>
    private void RaiseGround()
    {
        for (int i = _raisings.Count - 1; i >= 0; i--)
        {
            var r = _raisings[i];
            if (!r.Ended)
                Steer(r);
            Rise(r.Land);
            if (!r.Land.Over)
                continue;
            _raisings.RemoveAt(i);
            _blocked.Remove(r.Land.Id);
            Settled(r.Land);
        }
        PushShips();
    }

    /// <summary>Lets the ground rise, with everyone and everything on it and in the houses there.</summary>
    private void Rise(Landrise land)
    {
        var map = _terrain!.Map;
        _lifting.Clear();
        foreach (var p in _players.Values.Concat(_sleepers.Values))
            if (p.State.Frame == 0)
                _lifting.Add((p, map.StandingHeightAt(p.State.Position.X, p.State.Position.Z)));
        var rect = land.Play(CurrentTick, Builds);
        if (rect.Empty)
            return;
        foreach (var (p, was) in _lifting)
            if (land.Carry(p.State.Position, was, Builds) is var y && y != p.State.Position.Y)
            {
                p.State.Position.Y = p.World.Y = y;
                if (p.Asleep)
                {
                    p.Ground = StandingAt(p);
                    _grid.Set(p.Id, p.World);
                    // They wake up where they lie now.
                    Remember(p);
                }
            }
        foreach (var block in land.Blocks)
            if (block.Delta > 0f)
            {
                _unsavedBuildings.UnionWith(block.Buildings);
                foreach (uint cellar in block.Cellars)
                    _terrain.Lifted(cellar);
            }
        Objects?.Lift(rect, at => land.CarryThing(at, map.StandingHeightAt(at.X, at.Z), Builds));
        Objects?.WakeOn(rect);
    }

    private readonly List<(ServerPlayer Who, float Ground)> _lifting = [];

    /// <summary>Tells everyone how things are now, also those who came while the ground still rose.</summary>
    private void Settled(Landrise land)
    {
        const int most = 128;
        var all = land.Touched;
        for (int x = all.MinX; x <= all.MaxX; x += most)
            for (int z = all.MinZ; z <= all.MaxZ; z += most)
                SendGround(new GroundRect(x, z, Math.Min(all.MaxX, x + most - 1), Math.Min(all.MaxZ, z + most - 1)));
        foreach (var block in land.Blocks)
        {
            foreach (uint id in block.Cellars)
                if (_terrain!.Map.CellarOf(id) is { } cellar)
                {
                    WriteCellars([cellar]);
                    SendToNear(new GroundRect(cellar.MinX, cellar.MinZ, cellar.MaxX, cellar.MaxZ));
                }
            foreach (uint id in block.Buildings)
                if (Builds?.Buildings.GetValueOrDefault(id) is { } building)
                {
                    _writer.Begin(MessageType.BuildingEnter).VarUInt(id);
                    _writer.Vector3(building.Origin);
                    _writer.Single(building.Yaw);
                    _writer.VarUInt(0);
                    SendToViewers(building);
                }
        }
    }

    /// <summary>How much further than the ground rises something is found that has to rise in one piece, as it must be known before that.</summary>
    private const float AheadOf = 6f;

    /// <summary>What houses, cellars and caves are near that nobody told this ground of yet. Those that touch each other rise together.</summary>
    private List<LandBlock> BlocksNear(Landrise land, Vector2 at, float reach)
    {
        // The next ones are only on their way there, and count as well.
        var known = _blocked.TryGetValue(land.Id, out var set) ? set : _blocked[land.Id] = [];
        var here = new GroundRect((int)(at.X - reach), (int)(at.Y - reach), (int)(at.X + reach) + 1, (int)(at.Y + reach) + 1);
        var map = _terrain!.Map;
        var left = new List<(bool House, uint Id, GroundRect[] Ground)>();
        foreach (var building in Builds?.Buildings.Values ?? Enumerable.Empty<Building>())
            if (!known.Contains((true, building.Id)) && Vector2.Distance(new(building.Middle.X, building.Middle.Z), at) < reach + building.Reach + FarthestHouse)
                left.Add((true, building.Id, [GroundUnder(building)]));
        foreach (var cellar in map.Cellars)
            if (!known.Contains((false, cellar.Id)) && cellar.DistanceTo(at.X, at.Y) < reach + FarthestHouse)
                left.Add((false, cellar.Id, map.GroundOver(cellar)));
        var blocks = new List<LandBlock>();
        while (left.FindIndex(l => l.Ground.Any(g => g.Touches(here))) is >= 0 and var first)
        {
            var together = new List<(bool House, uint Id, GroundRect[] Ground)> { left[first] };
            left.RemoveAt(first);
            for (int i = 0; i < together.Count; i++)
                foreach (var other in left.Where(l => l.Ground.Any(g => together[i].Ground.Any(t => t.Touches(g)))).ToList())
                {
                    together.Add(other);
                    left.Remove(other);
                }
            known.UnionWith(together.Select(t => (t.House, t.Id)));
            blocks.Add(new LandBlock([.. together.SelectMany(t => t.Ground)], [.. together.Where(t => t.House).Select(t => t.Id)], [.. together.Where(t => !t.House).Select(t => t.Id)]));
        }
        return blocks;
    }

    /// <summary>Which houses, or else cellars, each rise knows of already.</summary>
    private readonly Dictionary<uint, HashSet<(bool House, uint Id)>> _blocked = [];
    /// <summary>Houses this far beyond may still touch one that is near.</summary>
    private const float FarthestHouse = 60f;

    private static GroundRect GroundUnder(Building building)
    {
        const float around = 1.2f;
        var (x0, x1, z0, z1) = building.Span();
        Vector3 least = new(float.MaxValue), most = new(float.MinValue);
        foreach (var (x, z) in ((int, int)[])[(x0, z0), (x0, z1), (x1, z0), (x1, z1)])
        {
            var corner = building.ToWorld(new Vector3(x, 0f, z) * PieceForm.Grid);
            (least, most) = (Vector3.Min(least, corner), Vector3.Max(most, corner));
        }
        return new GroundRect((int)MathF.Floor(least.X - around), (int)MathF.Floor(least.Z - around), (int)MathF.Ceiling(most.X + around), (int)MathF.Ceiling(most.Z + around));
    }

    /// <summary>Ships that ground rises into are pushed up, and stay above it.</summary>
    private void PushShips()
    {
        const float fast = 5f, room = 0.6f;
        if (_raisings.Count == 0 && _pushed.Count == 0)
            return;
        uint head = CurrentTick + ShipHelm.Lead;
        foreach (var ship in _ships.Values)
        {
            var on = ship.Frame.Last.PlacedAt(head, Frames);
            var (least, most) = ship.Frame.Box;
            float reach = new Vector2(most.X - least.X, most.Z - least.Z).Length();
            bool pushed = _pushed.Contains(ship.Id);
            if (!pushed && !_raisings.Exists(r => new Vector3(r.At.X, 0f, r.At.Y) is var at && Vector2.Distance(new(on.Middle.X, on.Middle.Z), r.At) < reach + 2f * Landrise.Broad))
                continue;
            float highest = float.MinValue;
            for (float x = least.X; x <= most.X; x += 1f)
                for (float z = least.Z; z <= most.Z; z += 1f)
                    if (on.ToWorld(new Vector3(x, 0f, z)) is var at && _raisings.Any(r => r.Land.RisenAt(at.X, at.Z) > 0f) | pushed && _terrain!.Map.StandingHeightAt(at.X, at.Z) is var ground && ground > highest)
                        highest = ground;
            float needs = highest + room - (on.Middle.Y + least.Y);
            if (needs > 0f == pushed)
                continue;
            if (!pushed)
                _pushed.Add(ship.Id);
            else
                _pushed.Remove(ship.Id);
            var world = on.Middle;
            Vector3 speed = pushed ? default : new Vector3(0f, fast, 0f);
            Decide(ship, new ShipLeg(head, 0, world, on.Yaw, speed, 0f, default, 0f, 0), CurrentTick);
        }
        _pushed.RemoveWhere(id => !_ships.ContainsKey(id));
    }

    private readonly HashSet<ushort> _pushed = [];

    private void Steer(Raising r)
    {
        var (p, land) = (r.By, r.Land);
        if (GiftKindOf(p) is not { Does: Spell.Landrise } kind || !_players.ContainsKey(p.Id) || !p.State.GiftHeld || p.Vitals.Dead || p.Asleep || p.State.Down > 0 || p.State.Stagger > 0
            || p.State.Under(Hex.Silenced) || r.Held >= kind.Seconds * SimConfig.TickRate)
        {
            r.Ended = true;
            land.End(CurrentTick + RiseLead);
            WriteRise(land, CurrentTick + RiseLead, LandNews.Ends);
            SendTo(r.Peers);
            if (_players.ContainsKey(p.Id) && kind_(p) is { } own && !p.God)
                LetRest(p, MathF.Max(LeastRest, own.Hours * 3600f * r.Held / (own.Seconds * SimConfig.TickRate)));
            return;
        }
        if (r.Held++ % StampEvery != 0)
            return;
        // As if they had never risen along with it, or looking at one place would take them further and further away from it.
        bool onIt = !land.Bridges && p.State.Frame == 0 && p.World.Y < _terrain!.Map.StandingHeightAt(p.World.X, p.World.Z) + 1f;
        Vector3 eyes = Eyes(p) - new Vector3(0f, onIt ? land.RisenAt(p.World.X, p.World.Z) : 0f, 0f), way = CannonRules.Way(p.LooksAt, p.Pitch);
        const float each = StampEvery * SimConfig.TickDelta;
        var aim = land.Bridges ? OnLevel(eyes, way, land.Level, kind.Far) : GroundSeen(land.GroundBefore, eyes, way, kind.Far) is { } seen ? new Vector2(seen.X, seen.Z) : r.At;
        float away = Vector2.Distance(aim, r.At);
        (r.Pace, r.Aim) = (r.Pace + (Vector2.Distance(aim, r.Aim) / each - r.Pace) * 0.25f, aim);
        // It grows broad where they hold still, and stays narrow where they sweep along.
        r.Radius = Math.Clamp(r.Radius + (away < HoldsStill && r.Pace < HoldsStill && !land.Bridges ? 1.9f : -6f) * each, Landrise.Narrow, Landrise.Broad);
        if (away > 0.01f)
            r.At += (aim - r.At) * MathF.Min(1f, RiseFollows * each / away);
        r.Broadest = MathF.Max(r.Broadest, r.Radius);
        float most = Landrise.WallHeight + (Landrise.HillHeight - Landrise.WallHeight) * (r.Broadest - Landrise.Narrow) / (Landrise.Broad - Landrise.Narrow);
        var stamp = new LandStamp(CurrentTick + RiseLead, r.At, r.Radius, MathF.Min(most, Landrise.HillHeight * r.Held / (kind.Seconds * SimConfig.TickRate)));
        foreach (var block in BlocksNear(land, stamp.At, stamp.Radius + AheadOf))
        {
            land.Add(stamp.Tick, block);
            WriteRise(land, stamp.Tick, LandNews.Block);
            block.Write(_writer);
            SendTo(r.Peers);
        }
        land.Add(stamp);
        WriteRise(land, stamp.Tick, LandNews.Rises);
        foreach (float part in (ReadOnlySpan<float>)[stamp.At.X, stamp.At.Y, stamp.Radius, stamp.Height])
            _writer.Single(part);
        SendTo(r.Peers);

        SpellKind? kind_(ServerPlayer who) => GiftKindOf(who) is { Does: Spell.Landrise } k ? k : null;
    }

    private void WriteRise(Landrise land, uint tick, LandNews news)
    {
        _writer.Begin(MessageType.LandRises).VarUInt(land.Id);
        _writer.UInt32(tick);
        _writer.Bool(land.Bridges);
        if (land.Bridges)
            _writer.Single(land.Level);
        _writer.Byte((byte)news);
    }

    private void SendTo(HashSet<int> peers)
    {
        foreach (int peer in peers)
            if (_byPeer.ContainsKey(peer))
                Send(peer, Delivery.Reliable);
    }

    /// <summary>Shows someone hills and walls that people raised far away.</summary>
    private void ShowRaised(ServerPlayer p)
    {
        var map = _terrain!.Map;
        if (map.RaisedTiles.Count == 0)
            return;
        var (cx, cz) = TerrainMap.TileOf((int)MathF.Floor(p.World.X), (int)MathF.Floor(p.World.Z));
        bool Far((int X, int Z) t) => Math.Max(Math.Abs(t.X - cx), Math.Abs(t.Z - cz)) > FarRange;
        p.FarTiles.RemoveWhere(Far);
        foreach (var tile in map.RaisedTiles)
        {
            // Nobody may learn of a hidden room from afar. And what still moves is shown once it is done.
            if (Far(tile) || p.KnownTiles.Contains(tile) || p.FarTiles.Contains(tile) || map.CellarsIn(tile).Count > 0 || _raisings.Exists(r => r.Land.Touched.Touches(TerrainMap.RectOf(tile))))
                continue;
            p.FarTiles.Add(tile);
            _writer.Begin(MessageType.Ground);
            map.WritePatch(_writer, TerrainMap.RectOf(tile));
            Send(p.Peer, Delivery.Reliable);
        }
    }

    // --- Holding an island ----------------------------------------------------------------------

    private void HoldIsland(ServerPlayer p, in PlayerInput input, SpellKind kind)
    {
        if (Rests(p))
            return;
        if (IslandMeant(p, input, kind.Far) is not { } id)
        {
            Tell(p, LegendNote.NoIsland);
            return;
        }
        if (Islands!.Hold(id, CurrentTick + RiseLead, HoldSeconds * SimConfig.TickRate) is not { } held)
        {
            Tell(p, Islands.All[id].Frame.FallsAt is > 0 and var falls && CurrentTick + RiseLead >= falls ? LegendNote.Falling : LegendNote.HeldAlready);
            return;
        }
        foreach (ushort one in held)
            Frames.Set(Islands.All[one].Frame);
        WriteFrames();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
        LetRest(p, p.God ? 0f : HoldSeconds + kind.Hours * 3600f);
        Tell(p, LegendNote.Holds);
    }

    /// <summary>The island someone stands on, or else the one that they look at.</summary>
    private ushort? IslandMeant(ServerPlayer p, in PlayerInput input, float far)
    {
        if (Islands == null)
            return null;
        if (Islands.All.ContainsKey(p.State.Frame))
            return p.State.Frame;
        // On a ship they mean one that they look at.
        Vector3 eyes = Eyes(p), way = CannonRules.Way(input.YawRadians, input.PitchRadians);
        (ushort Id, float Off)? best = null;
        foreach (var island in Islands.All.Values.Where(i => CurrentTick < i.LostAt))
        {
            Vector3 to = island.Frame.PositionAt(CurrentTick) - eyes;
            float distance = to.Length(), radius = island.Frame.Radius;
            if (distance - radius > far)
                continue;
            float along = Vector3.Dot(to, way), off = (to - way * along).Length();
            // Generous, as there is no crosshair
            if (along > 0f && off < radius + distance * 0.06f && !(off / radius >= best?.Off))
                best = (island.Id, off / radius);
        }
        return best?.Id;
    }
}
