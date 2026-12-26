using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Natural caves, which are there from the beginning of a world.</summary>
public sealed partial class GameServer
{
    /// <summary>How far around a cave nobody may be asleep, and nothing may lie or grow that people left there, because the ground is leveled.</summary>
    private const float CaveSpace = 25f;

    /// <summary>Whether its mouth, or a boulder beside it, would be in the way of whoever follows a road.</summary>
    internal static bool OnRoad(LandMap land, in Cellar cave)
    {
        const int margin = 6;
        for (int z = cave.MinZ - margin; z <= cave.MaxZ + margin; z++)
            for (int x = cave.MinX - margin; x <= cave.MaxX + margin; x++)
                if (land.IsRoad(x, z))
                    return true;
        return false;
    }

    /// <summary>Gives the caves their places the first time a world is opened, away from everything people did there already.</summary>
    private void PlaceCaves(WorldChanges? saved)
    {
        if (!_options.Caves || _terrain is not { CavesPlaced: false } || Builds == null || _options.Data.Tunnels is not { } rules)
            return;
        _terrain.CavesArePlaced();
        var map = _terrain.Map;
        var land = map.Land;
        // The same map always gets the same caves, unless something is in the way.
        var random = new Random((int)(land.Id ^ land.Id >> 32));
        int wanted = (int)MathF.Round(MathF.PI * land.Radius * land.Radius / 1e6f * rules.CavesPerKm), placed = 0;
        var taken = (saved?.Players ?? []).Where(p => p.State.Frame == 0).Select(p => new Vector2(p.State.Position.X, p.State.Position.Z)).ToList();
        if (Crops != null)
            taken.AddRange(Crops.All.Keys.Select(at => new Vector2(at.X, at.Z)));
        // Nobody knows which seedlings came up by themselves.
        foreach (var id in _planted.Keys)
            if (map.Flora.NewAt(id) is { Grown: false } seedling && seedling.At(id.Tile) is var (sx, sz))
                taken.Add(new Vector2(sx, sz));
        for (int tries = wanted * 500; tries > 0 && placed < wanted; tries--)
        {
            int x = (int)((random.NextSingle() * 2f - 1f) * land.Radius), z = (int)((random.NextSingle() * 2f - 1f) * land.Radius);
            uint shape = (uint)random.Next(1, int.MaxValue);
            bool Near(float ox, float oz, float distance) => new Vector2(ox - x, oz - z).LengthSquared() < distance * distance;
            if (land.Starts.Any(s => Near(s.X, s.Z, rules.CaveFromStart)) || map.NearCave(x, z, rules.CaveApart) || taken.Any(p => Near(p.X, p.Y, CaveSpace)))
                continue;
            float keep = rules.CaveClear + _options.Data.Building.ClaimReach + 10f;
            var at = new Vector3(x, map.HeightAt(x, z), z);
            // Going into a hill rather than out of one.
            if (!(map.HeightAt(x, z + 25) > at.Y - 1f) || map.Cellars.Any(c => c.DistanceTo(x, z) < keep) || Builds.PiecesNear(at, keep, flat: true).Any()
                || map.SketchCave(_terrain.NextCellar, at, shape) is not { } sketch || OnRoad(land, sketch)
                || Objects?.IsClear(at, CaveSpace) == false
                || CavePlan.Lay(map, sketch, rules.RichChance) is not var (open, veins)
                || !_terrain.TryPlaceCellar(at, null, out var cave, out var rect, shape))
                continue;
            foreach (var cell in open)
                _terrain.Dig(cave.Id, cell);
            foreach (var cell in veins)
                _terrain.SetVein(cave.Id, cell, rules.RichStones, Clock(), rules.VeinsIn(cave));
            ClearPlants(rect);
            placed++;
        }
    }
}
