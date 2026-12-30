using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Who lives on islands with buildings, and how they treat whoever comes.</summary>
public sealed partial class GameServer
{
    /// <summary>How far around the middle of the place a second band stands on large islands.</summary>
    private const int Outpost = 6;
    /// <summary>What those who were in danger give to each who helped, and from how far away guards see a thief.</summary>
    private const int RewardCoins = 40;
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
        ArmIsland(island, herd, town);
        if (Folks.Settled(town.Folk) && Trade is { } trade)
        {
            herd.Picks = (_, at) => PickPocket(island.Id, at);
            herd.Stocked += Stock;
            herd.PriceOf = PriceOf;
            herd.Finds = at => ChestFor(island, at);
            herd.Touches += (figure, id) => Chill(island.Id, figure, id);
            herd.Tagged += (party, id, won) =>
            {
                if (!_players.TryGetValue(id, out var p))
                    return;
                Tell(p, won ? TradeResult.Caught : TradeResult.Tagged);
                if (won)
                    Present(p, party);
            };
            herd.Tells += (party, id, what, amount) =>
            {
                if (!_players.TryGetValue(id, out var p))
                    return;
                Tell(p, what, amount);
                if (what is TradeResult.FoundAll or TradeResult.RaceWon or TradeResult.CreptUp or TradeResult.Revered or TradeResult.Listened or TradeResult.Overheard or TradeResult.Reconciled
                    or TradeResult.Noticed or TradeResult.DancedAlong or TradeResult.PrayedAlong or TradeResult.Trusted)
                    Present(p, party);
            };
            herd.Feeds = id => _players.TryGetValue(id, out var p) && EatFrom(p);
            if (!_options.Tame && Bandits is { } raiders)
                herd.Traitors = raiders.Of(raiders.Camps.Sizes[Math.Min(island.Shape.Far ? 2 : 0, raiders.Camps.Sizes.Count - 1)]);
            herd.Inhabit(town, trade, CurrentTick);
        }
        if (!_options.Tame && town is { Event: IslandEvent.Overrun, Siege: { } lair })
        {
            _beasts[island.Id] = [.. herd.Beset(lair, CurrentTick).Select(c => c.Id)];
            herd.Left += (c, killed) =>
            {
                if (killed && _beasts.TryGetValue(island.Id, out var left) && left.Remove(c.Id) && left.Count == 0)
                    Reward(island);
            };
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
        void Settle(WorldCreatures.BandKind kind, Vector2 at, float turn, IReadOnlyList<CreatureRules> crew, uint tick, float? strength, int size, bool now) =>
            Suits(herd.Gather(kind, at, turn, crew, tick, strength, size, now), tick);
        void Suits(WorldCreatures.Band band, uint tick)
        {
            (band.Sleeps, band.Cowards, band.Greedy) = (town.Folk == IslandFolk.Drowsy, town.Folk == IslandFolk.Cowardly, town.Folk == IslandFolk.Greedy);
            if (town.Folk == IslandFolk.Lurking)
                herd.Conceal(band, town, tick);
        }
        herd.Demands = id =>
        {
            if (_players.TryGetValue(id, out var p))
                Tell(p, TradeResult.TollAsked, Toll);
        };
        herd.Charges = id => _players.TryGetValue(id, out var p) ? PayToll(p) : 0;
        var people = island.Shape.People;
        Crew Many(Crew crew) => crew with { Bandits = people.Fighters(crew.Bandits), Archers = people.Fighters(crew.Archers) };
        switch (town.Folk)
        {
            case var folk when Folks.Banded(folk):
                Settle(WorldCreatures.BandKind.Garrison, middle, 0f, bandits.Of(Many(sizes[Math.Min(far ? 2 : 1, sizes.Count - 1)])), CurrentTick, strength, size, now: true);
                if (!far)
                    return;
                // And a few where the road from the rising wind comes in, but not where people land
                var wind = island.Shape.Site(SiteKind.Wind).At;
                Settle(WorldCreatures.BandKind.Garrison, Vector2.Lerp(new Vector2(wind.X, wind.Z), middle, 0.5f), 0f, bandits.Of(Many(sizes[0])), CurrentTick, strength, Outpost, now: true);
                return;
            case IslandFolk.Warlike:
                // Nobody who fights with honor shoots from afar.
                List<CreatureRules> warriors = [.. Enumerable.Repeat(bandits.Bandit, people.Fighters(far ? 6 : 3)), bandits.Chief];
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
            if (band == siege)
                Reward(island);
        };
    }

    /// <summary>Those who were in danger thank everyone who is there.</summary>
    private void Reward(WorldIslands.Island island)
    {
        int coins = island.Shape.Far ? RewardCoins * 2 : RewardCoins;
        foreach (var p in _players.Values)
            if (Trade is { } trade && p.State.Frame == island.Id && !p.Asleep)
            {
                GiveOrDrop(p, new ItemStack(trade.Coin.Index, (ushort)coins));
                PackChanged(p);
                Tell(p, TradeResult.Thanks, coins);
            }
    }

    /// <summary>The chest nearest to a place that one can walk to and that has something in it, measured from the island.</summary>
    private Vector2? ChestFor(WorldIslands.Island island, Vector2 at)
    {
        Vector2? best = null;
        float nearest = float.MaxValue;
        if (Objects == null)
            return null;
        foreach (uint id in ChestsOn(island.Id))
            if (Objects.PoseOf(id) is { } pose && MathF.Abs(pose.Position.Y - island.Shape.GroundAt(pose.Position.X, pose.Position.Z)) < 1f && new Vector2(pose.Position.X, pose.Position.Z) is var there && Vector2.Distance(there, at) is var away && away < nearest)
                (best, nearest) = (there, away);
        return best;
    }

    /// <summary>How many coins greedy bandits want from each who comes.</summary>
    private const int Toll = 15;

    /// <summary>Takes what bandits want, or nothing from whoever has less than that.</summary>
    private int PayToll(ServerPlayer p)
    {
        if (Trade is not { } trade || p.Pack.CountOf(trade.Coin.Index) < Toll)
            return 0;
        p.Pack.Spend(trade.Coin.Index, Toll);
        PackChanged(p);
        Tell(p, TradeResult.TollPaid, Toll);
        return Toll;
    }

    /// <summary>Someone hungry eats what a person holds in their hand, and pays more than a trader would.</summary>
    private bool EatFrom(ServerPlayer p)
    {
        if (Trade is not { } trade || OfferedBy(p) is not { Food: > 0, Value: > 0f } food || p.Pack.Slots[p.Hand] is not { Traits: Trait.None, Find.Made: false })
            return false;
        int coins = 1 + (int)MathF.Ceiling(food.Value * 1.5f);
        p.Pack.UseUp(p.Hand);
        GiveOrDrop(p, new ItemStack(trade.Coin.Index, (ushort)coins));
        PackChanged(p);
        Tell(p, TradeResult.Ate, coins);
        return true;
    }

    private const float ChillHurts = 14f;

    /// <summary>The cold hand of a stone figure on someone's shoulder.</summary>
    private void Chill(ushort island, WorldCreatures.Creature figure, uint id)
    {
        if (_options.Data.Combat is not { } rules || !_players.TryGetValue(id, out var p) || p.State.Frame != island || InPeace(p, rules) || SafeNow(p))
            return;
        float damage = ChillHurts;
        if (!Warded(p, ref damage))
            Absorb(p, ref damage);
        if (damage > 0f && !Hurt(p, damage, DeathCause.Stone, PlaceOf(figure, CurrentTick, CurrentTick)))
            p.State.Flinch();
    }

    // --- Presents and thieves -------------------------------------------------------------------

    /// <summary>Who already has a present from which island.</summary>
    private readonly HashSet<(string Player, ushort Island)> _presents = [];

    private void Present(ServerPlayer p, WorldCreatures.Party party)
    {
        if (_presents.Contains((p.Key, party.Frame)))
            return;
        // Something good to eat, or something small that is worth a little
        var all = _options.Data.Items.Where(i => i.Food > 0 && i.Value > 0f || i.Value is >= 2f and <= 13f && i.Uses == 0 && i.Holds == 0 && i.Stack > 1).ToList();
        if (all.Count == 0 || all[Random.Shared.Next(all.Count)] is var item && p.Pack.RoomFor(GameData.New(item, 1)) < 1)
            return;
        p.Pack.Add(GameData.New(item, Math.Clamp((int)(12f / item.Value), 1, Math.Min(5, p.Pack.RoomFor(GameData.New(item, 1))))));
        _presents.Add((p.Key, party.Frame));
        PackChanged(p);
        Tell(p, TradeResult.Gift, item.Index);
    }

    private const int LeastStolen = 4, MostStolen = 15;
    /// <summary>Nobody is robbed again before this.</summary>
    private const uint RobbedTicks = 90 * SimConfig.TickRate;
    private readonly Dictionary<string, uint> _robbed = [];

    /// <summary>Takes coins from whoever is at a place on an island.</summary>
    private int PickPocket(ushort island, Vector2 at)
    {
        if (Trade is not { } trade || _players.Values.Where(p => p.State.Frame == island && !p.Asleep).MinBy(p => Vector2.Distance(new Vector2(p.State.Position.X, p.State.Position.Z), at)) is not { } victim
            || _robbed.GetValueOrDefault(victim.Key) > CurrentTick)
            return 0;
        int coins = Math.Min(victim.Pack.CountOf(trade.Coin.Index), Random.Shared.Next(LeastStolen, MostStolen + 1));
        if (coins == 0)
            return 0;
        _robbed[victim.Key] = CurrentTick + RobbedTicks;
        victim.Pack.Spend(trade.Coin.Index, coins);
        PackChanged(victim);
        Tell(victim, TradeResult.Robbed, coins);
        return coins;
    }

    /// <summary>Whoever hits a thief gets what they took.</summary>
    private bool TakeBack(ServerPlayer p, WorldCreatures.Creature thief)
    {
        if (thief.Loot == 0 || Trade is not { } trade)
            return false;
        GiveOrDrop(p, new ItemStack(trade.Coin.Index, (ushort)thief.Loot));
        PackChanged(p);
        Tell(p, TradeResult.GotBack, thief.Loot);
        thief.Loot = 0;
        return true;
    }

    // --- Springs --------------------------------------------------------------------------------

    private const float SpringReach = 4.5f, SpringHeals = 4f;

    /// <summary>The water of some islands heals whoever stands beside it, and quenches their thirst.</summary>
    private void Soothe(ServerPlayer p)
    {
        if ((CurrentTick + p.Id) % SimConfig.TickRate != 0 || p.State.Frame == 0 || p.Vitals.Dead || ShapeOf(p.State.Frame)?.Town?.Spring is not { } spring
            || Vector2.Distance(new Vector2(p.State.Position.X, p.State.Position.Z), spring) > SpringReach)
            return;
        (p.Vitals.Health, p.Vitals.Water, p.Vitals.Poison) = (MathF.Min(p.Vitals.Most, p.Vitals.Health + SpringHeals), MathF.Min(Vitals.Full, p.Vitals.Water + SpringHeals), 0f);
    }

    /// <summary>What those who build pay for: an item, how many, and how many coins they give.</summary>
    private static readonly (string Item, int Count, int Pay)[] Needed = [("plank", 10, 22), ("stone", 40, 30)];
    /// <summary>The animals before each place that is beset by them, as long as they live.</summary>
    private readonly Dictionary<ushort, HashSet<uint>> _beasts = [];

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

    private List<uint> ChestsOn(ushort island) => [.. Objects!.Ids.Where(id => Objects.FrameOf(id) == island && Objects.FormOf(id) is { Kind: ObjectKind.Cache, Look.Shape: not ChestShape.Remains } && Objects.ContentsOf(id) is { Count: > 0 })];

    /// <summary>People who look down on everyone don't mind strangers, until one of them helps themselves to a chest. Then all guards who see it come.</summary>
    private void CatchThief(ServerPlayer p, ushort island)
    {
        if (!_herds.TryGetValue(island, out var herd))
            return;
        foreach (var party in herd.Parties)
            if (party is { Folk: IslandFolk.Haughty or IslandFolk.Suspicious, Guard: { } guard } && Vector3.Distance(herd.PositionOf(guard, CurrentTick), p.State.Position) < SeesThief)
                herd.Alarm(party, SeenFrom(guard, p), CurrentTick);
    }
}
