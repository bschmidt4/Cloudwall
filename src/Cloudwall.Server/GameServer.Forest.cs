using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Trees that spread and grow back, planted or not. Growing goes by the real clock, spreading only while the server runs.</summary>
public sealed partial class GameServer
{
    private const int SpreadEveryTicks = 60 * SimConfig.TickRate;
    /// <summary>A tree doesn't come up under someone's feet.</summary>
    private const float GrowRoom = 1.5f;

    /// <summary>When each new tree was planted, in seconds since 1970.</summary>
    private readonly Dictionary<PropId, long> _planted = [];
    private readonly HashSet<PropId> _unsavedTrees = [];

    private void LoadForest(WorldChanges? saved)
    {
        if (_terrain == null)
            return;
        foreach (var group in (saved?.Trees ?? []).Where(t => t.Tree != null).GroupBy(t => t.Id.Tile))
        {
            _terrain.Map.Flora.Set(group.Key, _terrain.Map.Flora.GoneIn(group.Key), [.. group.Select(t => t.Tree!.Value)]);
            foreach (var t in group)
                _planted[t.Id] = t.Planted;
        }
        if (_options.Data.Forest is not null)
            _terrain.FindsReturn(id => Clock() + BackAfter(id));
    }

    private void SaveForest(WorldChanges changes)
    {
        foreach (var id in _unsavedTrees)
            changes.Trees.Add(new SavedTree(id, _terrain!.Map.Flora.NewAt(id), _planted.GetValueOrDefault(id)));
        _unsavedTrees.Clear();
    }

    /// <summary>How long after it was picked up something is back, in seconds.</summary>
    private long BackAfter(PropId id)
    {
        if (id.Index >= Prop.FirstPlant)
            return _options.Data.Wild?.RegrowSeconds ?? 0;
        if (_options.Data.Forest is not { } rules || _terrain!.Map.Flora.At(id) is not { } find)
            return long.MaxValue / 4;
        return (long)(3600f * (_terrain.Map.Flora.IsBeginning(find.Position.X, find.Position.Z) ? rules.StartFindsHours : rules.FindsHours));
    }

    /// <summary>Changes what grows in a spot, and shows and saves it.</summary>
    private void SetTree(PropId id, NewTree? tree)
    {
        _terrain!.Map.Flora.SetNew(id.Tile, id.Index, tree);
        TreeChanged(id);
        SendGone(id.Tile);
    }

    private void TreeChanged(PropId id)
    {
        if (_terrain!.Map.Flora.NewAt(id) == null)
            _planted.Remove(id);
        _unsavedTrees.Add(id);
    }

    private void GrowTrees()
    {
        if (_terrain == null || _options.Data.Forest is not { } rules)
            return;
        long now = Clock();
        foreach (var (id, planted) in _planted.ToList())
        {
            // The clock was wrong when it came up. It must not wait until then.
            if (planted > now + 60)
            {
                _planted[id] = now;
                _unsavedTrees.Add(id);
                continue;
            }
            if (now - planted < rules.GrowSeconds || _terrain.Map.Flora.NewAt(id) is not { Grown: false } seedling)
                continue;
            var (x, z) = seedling.At(id.Tile);
            var at = new Vector3(x, _terrain.Map.HeightAt(x, z), z);
            // Whoever or whatever is in the way only delays it, unless it is in a cellar or tunnel below.
            float above = at.Y - GrowRoom;
            if (ForestRules.Check(_terrain.Map, Builds, Crops, x, z, id) == BuildProblem.None && Objects?.IsClear(at, GrowRoom, above) != false
                && !_players.Values.Any(p => p.World.Y > above && new Vector2(p.World.X - x, p.World.Z - z).LengthSquared() < GrowRoom * GrowRoom))
                SetTree(id, seedling with { Grown = true, Y = at.Y });
        }
    }

    /// <summary>Gives cleared spots near grown trees a chance of a seedling. What has been cleared entirely stays bare.</summary>
    private void SpreadTrees()
    {
        if (_terrain == null || _options.Data.Forest is not { } rules)
            return;
        var flora = _terrain.Map.Flora;
        float chance = SpreadEveryTicks * SimConfig.TickDelta / (3600f * rules.SpreadHours);
        foreach (var (tile, gone) in flora.Gone.ToList())
            for (ulong left = gone.Rooted; left != 0; left &= left - 1)
            {
                var id = new PropId((short)tile.X, (short)tile.Z, (byte)BitOperations.TrailingZeroCount(left));
                if (Random.Shared.NextSingle() < chance && flora.NewAt(id) == null && flora.NaturalAt(id) is { IsTree: true } tree && MaySpread(tree, rules))
                {
                    _planted[id] = Clock();
                    var (_, dx, dz) = NewTree.SpotOf((int)tree.Position.X, (int)tree.Position.Z);
                    SetTree(id, new NewTree(id.Index, tree.Kind, dx, dz, Grown: false, 0f));
                }
            }
    }

    private bool MaySpread(in Prop tree, ForestRules rules)
    {
        int x = (int)tree.Position.X, z = (int)tree.Position.Z;
        var at = new Vector3(x, _terrain!.Map.StandingHeightAt(x, z), z);
        return ForestRules.Check(_terrain.Map, Builds, Crops, x, z) == BuildProblem.None && !Claimed(at)
            // Kinds without seeds come back by themselves, because nobody could plant them. In the canyon they stand too far apart to spread.
            && (rules.Of(tree.Kind) == null || GrownNear(at, tree.Kind, rules.SpreadMeters));
    }

    private bool Claimed(Vector3 at) => Builds?.PiecesNear(at, _options.Data.Building.ClaimReach, flat: true).Any() == true
        || _terrain!.Map.Cellars.Any(c => c.DistanceTo(at.X, at.Z) <= _options.Data.Building.ClaimReach);

    private bool GrownNear(Vector3 at, PropKind kind, float reach)
    {
        var flora = _terrain!.Map.Flora;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(at.X - reach), (int)MathF.Floor(at.Z - reach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(at.X + reach), (int)MathF.Floor(at.Z + reach));
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                foreach (var p in flora.InTile((x, z)))
                    if (p.Kind == kind && new Vector2(p.Position.X - at.X, p.Position.Z - at.Z).Length() is > 0.1f and var distance && distance <= reach && flora.Stands((x, z), p))
                        return true;
        return false;
    }

    private void PlantTree(ServerPlayer p, int slot, SeedRules seed, (int X, int Z) at, Vector3 middle)
    {
        var problem = MayChange(p, middle, out _, ground: true);
        if (problem == BuildProblem.None && !seed.Soil.Contains(_terrain!.Map.Land.BiomeAt(at.X, at.Z)))
            problem = BuildProblem.Soil;
        if (problem == BuildProblem.None)
            problem = ForestRules.Check(_terrain!.Map, Builds, Crops, at.X, at.Z);
        if (problem != BuildProblem.None)
        {
            RefuseToPlant(p, problem);
            return;
        }
        p.Pack.Take(slot, 1);
        PackChanged(p);
        p.LeftAMark = true;
        var (id, dx, dz) = NewTree.SpotOf(at.X, at.Z);
        _planted[id] = Clock();
        SetTree(id, new NewTree(id.Index, seed.Tree, dx, dz, Grown: false, 0f));
    }

    /// <summary>Pulls up a seedling, which gives its seed back if there is one.</summary>
    private void PullUp(ServerPlayer p, PropId id, PropKind kind, Vector3 middle)
    {
        if (MayChange(p, middle, out _, ground: true) == BuildProblem.Claimed)
        {
            Refuse(p, BuildProblem.Private);
            return;
        }
        if (_options.Data.Forest?.Of(kind) is { } seed)
        {
            if (p.Pack.RoomFor(new ItemStack(seed.Item.Index, 1)) < 1)
                return;
            p.Pack.Add(new ItemStack(seed.Item.Index, 1));
            PackChanged(p);
        }
        SetTree(id, null);
    }

    /// <summary>Takes away seedlings under something that was just built or dug.</summary>
    private void ClearSeedlings(in GroundRect r)
    {
        var (x0, z0) = TerrainMap.TileOf(r.MinX, r.MinZ);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                foreach (var t in _terrain!.Map.Flora.NewIn((x, z)))
                    if (!t.Grown && t.At((x, z)) is var at && at.X >= r.MinX && at.X <= r.MaxX && at.Z >= r.MinZ && at.Z <= r.MaxZ
                        && CropMap.Covered(_terrain.Map, at.X, at.Z))
                        SetTree(new PropId((short)x, (short)z, t.Index), null);
    }
}
