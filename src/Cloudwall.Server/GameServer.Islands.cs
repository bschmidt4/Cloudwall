using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Cloud islands that come, drift past, and take along whoever stays too long.</summary>
public sealed partial class GameServer
{
    /// <summary>Null where none come.</summary>
    public WorldIslands? Islands { get; private set; }

    private void StartIslands(WorldChanges? saved)
    {
        if (!_options.Islands || _terrain == null || _options.Data.Islands is not { } rules)
            return;
        Islands = new WorldIslands(_terrain.Map.Land, rules, saved, CurrentTick, _options.Data.PoorestGlide, _options.IslandSeed is { } seed ? new Random(seed) : null, _options.Puzzles, _options.Themes);
        foreach (var island in Islands.All.Values)
            Frames.Set(island.Frame);
        // Whoever left on an island before there were vaults may be behind the door of one now, or in a stone. And a ball that was
        // still rolling when the server stopped lies where it was going to.
        static bool InBall(Vector3 at, WorldIslands.Island island) => island.Frame.Balls.Any(b => at - b.At is var to
            && to.Y < IslandShape.BallRadius && to.Y > -Locomotion.CapsuleHeight - IslandShape.BallRadius && new Vector2(to.X, to.Z).Length() < IslandShape.BallRadius + Locomotion.CapsuleRadius);
        foreach (var (key, record) in _book.All.ToList())
            if (record.State.Frame != 0 && Islands.All.GetValueOrDefault(record.State.Frame) is { } island && (island.Shape.Blocked(record.State.Position, island.Frame.Open) || InBall(record.State.Position, island)))
                _book.Update(key, record with { State = record.State with { Position = island.Shape.Doorstep, Velocity = default }, Ground = float.NaN });
    }

    /// <summary>For checks: all islands near the cliffs break loose at some tick.</summary>
    public void DropIslands(uint tick)
    {
        foreach (ushort id in Islands?.All.Values.Where(i => !i.Shape.Far).Select(i => i.Id).ToList() ?? [])
            Frames.Set(Islands!.Drop(id, tick).Frame);
    }

    private void UpdateIslands()
    {
        if (Islands == null || CurrentTick % SimConfig.TickRate != 0)
            return;
        foreach (var island in Islands.All.Values)
            if (CurrentTick >= island.LostAt)
                LoseAboard(island.Id);
        var before = Islands.All.Keys.ToList();
        if (!Islands.Update(CurrentTick))
            return;
        foreach (ushort gone in before.Where(id => !Islands.All.ContainsKey(id)))
            LoseThings(gone);
        Frames.Replace(Islands.All.Values.Select(i => i.Frame));
        WriteFrames();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
        Settle();
        SettleFlyers();
    }

    /// <summary>Someone this far from the edge of an island hears what was done there, and someone a little further still does.</summary>
    private const float IslandNear = SimConfig.InterestLeave, IslandFar = IslandNear + 40f;
    private const uint ShowIslandsEvery = 6;

    /// <summary>
    /// Tells someone how things stand on islands that they came close to. Those further away can't see it,
    /// so their game must not know either, or it would give away where others are.
    /// </summary>
    private void ShowIslands(ServerPlayer p)
    {
        if (Islands == null)
            return;
        p.Islands.RemoveWhere(id => !Islands.All.ContainsKey(id));
        foreach (var island in Islands.All.Values)
        {
            Vector3 to = p.World - island.Frame.PositionAt(CurrentTick);
            float far = new Vector2(to.X, to.Z).Length() - island.Frame.Radius;
            if (far > IslandFar)
                p.Islands.Remove(island.Id);
            else if (far <= IslandNear && p.Islands.Add(island.Id))
            {
                WritePicked(island);
                Send(p.Peer, Delivery.Reliable);
                WritePuzzle(island);
                Send(p.Peer, Delivery.Reliable);
            }
        }
    }

    /// <summary>Sends what was just written to everyone near an island.</summary>
    private void SendNear(ushort island)
    {
        foreach (var p in _byPeer.Values)
            if (p.Islands.Contains(island))
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>For tests: puts a player on an island.</summary>
    internal void PutAboard(uint id, ushort island, Vector3 local, bool gliding = false)
    {
        var p = _players[id];
        p.State = p.State with { Frame = island, Position = local, Velocity = default };
        p.State.Set(MoveFlags.Gliding, gliding);
        if (gliding)
            p.State.Set(MoveFlags.Grounded, false);
        p.World = PlaceOf(p);
    }

    internal Vector3 WorldOf(uint id) => _players[id].World;

    /// <summary>The clouds close around an island, and nobody aboard is ever seen again.</summary>
    private void LoseAboard(ushort island)
    {
        foreach (var p in _players.Values)
            if (p.State.Frame == island)
                Die(p, DeathCause.Lost);
        if (_sleepers.Count > 0)
            foreach (var body in _sleepers.Values.Where(s => s.State.Frame == island).ToList())
                Die(body, DeathCause.Lost);
        LoseThings(island);
    }

    private void LoseThings(ushort island)
    {
        // Tame animals only sit there, and fly off in time.
        var flown = TakeOff(island);
        Objects?.LoseAboard(island);
        LoseHerd(island);
        flown.ForEach(GoElsewhere);
    }
}
