using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Who lives on islands with buildings, and how they treat whoever comes.</summary>
public sealed partial class GameServer
{
    /// <summary>How far around the middle of the place a second band stands on large islands.</summary>
    private const int Outpost = 6;
    /// <summary>What those who were besieged give to each who helped, and from how far away guards see a thief.</summary>
    private const int Reward = 40;
    private const float SeesThief = 28f;
    /// <summary>How many times as strong those are who guard riches.</summary>
    private const float RichStrength = 1.35f;

    /// <summary>The warriors on islands, and whether their chests are locked by now.</summary>
    private readonly Dictionary<ushort, (WorldCreatures.Band Band, bool Locked)> _orders = [];

    internal WorldCreatures.Band? OrderOn(ushort island) => _orders.TryGetValue(island, out var order) ? order.Band : null;

    private void SettleTown(WorldIslands.Island island, WorldCreatures herd)
    {
        if (island.Shape.Town is not { } town)
            return;
        if (town.Folk is IslandFolk.Friendly or IslandFolk.Haughty or IslandFolk.Shy && Trade is { } trade)
        {
            herd.Stocked += Stock;
            herd.Inhabit(town, trade, CurrentTick);
        }
        if (Bandits is not { } bandits || _options.Tame)
            return;
        herd.Shields = (a, b) => Frames.At(island.Id, CurrentTick).Middle is var at && InTheWay(a + at, b + at);
        bool far = island.Shape.Far;
        var sizes = bandits.Camps.Sizes;
        float? strength = town.Event == IslandEvent.Rich ? (far ? PirateRules?.Strength ?? 1f : 1f) * RichStrength : far ? PirateRules?.Strength : null;
        // Everyone gathers at the square, with a chief on large islands.
        var (middle, radius) = town.Squares.Count > 0 ? town.Squares[0] : (new Vector2(island.Shape.Heart.X, island.Shape.Heart.Z), 8f);
        int size = (int)Math.Clamp(radius, 6f, 14f);
        switch (town.Folk)
        {
            case IslandFolk.Robbers:
                herd.Gather(WorldCreatures.BandKind.Garrison, middle, 0f, bandits.Of(sizes[Math.Min(far ? 2 : 1, sizes.Count - 1)]), CurrentTick, strength, size, now: true);
                if (!far)
                    return;
                // And a few where the road from the rising wind comes in, but not where people land
                var wind = island.Shape.Site(SiteKind.Wind).At;
                herd.Gather(WorldCreatures.BandKind.Garrison, Vector2.Lerp(new Vector2(wind.X, wind.Z), middle, 0.5f), 0f, bandits.Of(sizes[0]), CurrentTick, strength, Outpost, now: true);
                return;
            case IslandFolk.Warlike:
                // Nobody who fights with honor shoots from afar.
                List<CreatureRules> warriors = [.. Enumerable.Repeat(bandits.Bandit, far ? 6 : 3), bandits.Chief];
                herd.Beaten += band =>
                {
                    if (OrderOn(island.Id) == band)
                        OpenChests(island.Id);
                };
                _orders[island.Id] = (herd.Gather(WorldCreatures.BandKind.Order, middle, 0f, warriors, CurrentTick, strength, size, now: true), false);
                return;
        }
        if (town.Event != IslandEvent.Besieged || town.Siege is not { } camp)
            return;
        var siege = herd.Gather(WorldCreatures.BandKind.Garrison, camp, 0f, bandits.Of(sizes[Math.Min(far ? 1 : 0, sizes.Count - 1)]), CurrentTick, strength, Outpost, now: true);
        herd.Beaten += band =>
        {
            if (band != siege || Trade is not { } its)
                return;
            foreach (var p in _players.Values)
                if (p.State.Frame == island.Id && !p.Asleep)
                {
                    p.Pack.Add(new ItemStack(its.Coin.Index, (ushort)(far ? Reward * 2 : Reward)));
                    PackChanged(p);
                    Tell(p, TradeResult.Thanks, far ? Reward * 2 : Reward);
                }
        };
    }

    /// <summary>What warriors have is only for those who beat them.</summary>
    private void LockChests(WorldIslands.Island island)
    {
        if (Objects == null || !_orders.TryGetValue(island.Id, out var order) || order.Locked)
            return;
        _orders[island.Id] = (order.Band, true);
        if (order.Band.Beaten)
            return;
        foreach (uint id in ChestsOn(island.Id))
            Objects.Lock(id, true);
    }

    private void OpenChests(ushort island)
    {
        if (Objects == null)
            return;
        foreach (uint id in ChestsOn(island).Where(Objects.IsGuarded))
            Objects.Lock(id, false);
    }

    private List<uint> ChestsOn(ushort island) => [.. Objects!.Ids.Where(id => Objects.FrameOf(id) == island && Objects.FormOf(id)?.Kind == ObjectKind.Cache && Objects.ContentsOf(id) is { Count: > 0 })];

    /// <summary>People who look down on everyone don't mind strangers, until one of them helps themselves to a chest. Then all guards who see it come.</summary>
    private void CatchThief(ServerPlayer p, ushort island)
    {
        if (!_herds.TryGetValue(island, out var herd))
            return;
        foreach (var party in herd.Parties)
            if (party is { Folk: IslandFolk.Haughty, Guard: { } guard } && Vector3.Distance(herd.PositionOf(guard, CurrentTick), p.State.Position) < SeesThief)
                herd.Alarm(party, SeenFrom(guard, p), CurrentTick);
    }
}
