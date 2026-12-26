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
        Islands = new WorldIslands(_terrain.Map.Land, rules, saved, CurrentTick, _options.IslandSeed is { } seed ? new Random(seed) : null);
        foreach (var island in Islands.All.Values)
            Frames.Set(island.Frame);
        // Whoever left on an island before there were vaults may be behind the door of one now, or in a stone.
        foreach (var (key, record) in _book.All.ToList())
            if (record.State.Frame != 0 && Islands.All.GetValueOrDefault(record.State.Frame) is { } island && island.Shape.Blocked(record.State.Position, island.Frame.Open))
                _book.Update(key, record with { State = record.State with { Position = island.Shape.Doorstep, Velocity = default }, Ground = float.NaN });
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
        foreach (var island in Islands.All.Values.Where(i => !before.Contains(i.Id)))
            TellPuzzle(island);
        Settle();
    }

    /// <summary>For tests: puts a player on an island.</summary>
    internal void PutAboard(uint id, ushort island, System.Numerics.Vector3 local)
    {
        var p = _players[id];
        p.State = p.State with { Frame = island, Position = local, Velocity = default };
        p.World = Frames.PositionAt(island, CurrentTick) + local;
    }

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
        Objects?.LoseAboard(island);
        LoseHerd(island);
    }
}
