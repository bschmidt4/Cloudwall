using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The weather over each region. Only the server chooses it. It isn't saved: a restart brings new weather.</summary>
public sealed partial class GameServer
{
    /// <summary>The sky over each region, and the tick at which the next one begins.</summary>
    private readonly SortedDictionary<Biome, (RegionSky Sky, uint Until)> _skies = [];

    private void StartWeather()
    {
        if (_options.Data.Weather is not { } rules)
            return;
        foreach (var (biome, region) in rules.Regions)
        {
            var sky = _options.Sky ?? region.Pick(Random.Shared.NextSingle());
            // As if it had begun some time ago, or all regions would change at about the same time.
            _skies[biome] = (new RegionSky(sky, sky, 0), _options.Sky != null ? uint.MaxValue : CurrentTick + (uint)(SkyTicks(rules, sky) * Random.Shared.NextSingle()));
        }
    }

    private static uint SkyTicks(WeatherRules rules, SkyKind sky)
    {
        var (shortest, longest, warned) = RegionSky.IsStrong(sky) ? (rules.Strong.ShortestMinutes, rules.Strong.LongestMinutes, RegionSky.WarnSeconds) : (rules.ShortestMinutes, rules.LongestMinutes, 0f);
        return Math.Max(1, (uint)(((shortest + Random.Shared.NextSingle() * (longest - shortest)) * 60f + warned) * SimConfig.TickRate));
    }

    /// <summary>Once a second.</summary>
    private void ChangeWeather()
    {
        if (_options.Data.Weather is not { } rules)
            return;
        bool changed = false;
        foreach (var (biome, region) in rules.Regions)
            if (CurrentTick >= _skies[biome].Until)
            {
                // The same strong weather again would go on for longer than was announced.
                var next = region.Pick(Random.Shared.NextSingle(), _skies[biome].Sky.To is var now && RegionSky.IsStrong(now) ? now : null);
                changed |= Turn(biome, next);
                _skies[biome] = (_skies[biome].Sky, CurrentTick + SkyTicks(rules, next));
            }
        if (changed)
            TellSkies();
        AimStrikes();
    }

    /// <summary>Begins to change the sky over a region. False if it is like that already.</summary>
    private bool Turn(Biome biome, SkyKind to)
    {
        var (sky, until) = _skies[biome];
        if (sky.To == to)
            return false;
        _skies[biome] = (new RegionSky(sky.To, to, CurrentTick), until);
        return true;
    }

    private void TellSkies()
    {
        if (!WriteSkies())
            return;
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
    }

    private bool WriteSkies()
    {
        if (_skies.Count == 0)
            return false;
        _writer.Begin(MessageType.Skies).Byte((byte)_skies.Count);
        foreach (var (biome, (sky, _)) in _skies)
        {
            _writer.Byte((byte)biome);
            _writer.Byte((byte)sky.From);
            _writer.Byte((byte)sky.To);
            _writer.UInt32(sky.Since);
        }
        return true;
    }

    /// <summary>For testing: changes the sky over the region where the player is.</summary>
    private bool OnChangeSky(ServerPlayer p, ref PacketReader r)
    {
        var sky = (SkyKind)r.Byte();
        if (!r.Complete || !Enum.IsDefined(sky))
            return false;
        if (RegionOf(p) is { } biome && _skies.ContainsKey(biome) && Turn(biome, sky))
            TellSkies();
        return true;
    }

    private Biome? RegionOf(ServerPlayer p) =>
        p.State.Frame != 0 && !FrameTable.IsShip(p.State.Frame) ? IslandOf(p)?.Biome : _terrain?.Map.Land.BiomeAt((int)MathF.Floor(p.World.X), (int)MathF.Floor(p.World.Z));

    /// <summary>What is strange about the island someone is on.</summary>
    private Wonders StrangeAt(ServerPlayer p) => IslandOf(p)?.Wonders ?? default;

    /// <summary>The sky over someone: that of their region, unless their island has one of its own.</summary>
    private SkyState SkyOver(ServerPlayer p) => StrangeAt(p).Sky is { } own ? SkyState.Of(own) : RegionOf(p) is { } biome ? SkyOver(biome) : default;

    /// <summary>Whether what falls on someone is snow, which wets nobody.</summary>
    private bool SnowsOn(ServerPlayer p) => StrangeAt(p) is { Sky: not null } its ? its.Snows : RegionOf(p) is { } biome && _options.Data.Weather?.Regions.GetValueOrDefault(biome)?.Snow == true;

    private SkyState SkyOver(Biome biome) => _skies.TryGetValue(biome, out var sky) ? sky.Sky.At(CurrentTick) : default;

    /// <summary>Whether rain falls on someone. A roof or being underground keeps it off, and so does a tree, but not in a storm.</summary>
    private bool RainedOn(ServerPlayer p) =>
        SkyOver(p) is { Falling: >= SkyState.Wets } sky && !SnowsOn(p)
        && !p.Pack.Worn.Any(s => !s.Empty && _options.Data.KindOf(s).Dry) && !(sky.Falling <= SkyState.Heavy && CrownOver(p) != null) && !Underground(p.World) && !Roofed(p);

    private bool Roofed(ServerPlayer p) => _collision.WallBetween(Eyes(p), Eyes(p) + new Vector3(0f, SkyState.RoofReach, 0f));
}
