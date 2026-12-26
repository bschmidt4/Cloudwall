using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.World;

/// <summary>Something that can be planted.</summary>
/// <param name="Item">What is planted, and what is harvested.</param>
/// <param name="Looks">The wild plant that it looks like.</param>
/// <param name="Gives">How many are harvested from one.</param>
public sealed record CropRules(ItemKind Item, PropKind Looks, int Gives, IReadOnlySet<Biome> Soil);

/// <param name="KeepHours">How long a ripe one waits before it withers.</param>
/// <param name="MostEach">How many one person can have in the ground.</param>
public sealed record FarmRules(float GrowMinutes, float KeepHours, int MostEach, IReadOnlyList<CropRules> Crops)
{
    public int GrowSeconds => Math.Max(1, (int)MathF.Round(GrowMinutes * 60f));
    public long KeepSeconds => (long)MathF.Round(KeepHours * 3600f);
    public CropRules? Of(ItemKind? item) => item == null ? null : Crops.FirstOrDefault(c => c.Item == item);
}

/// <summary>Something growing in one square meter.</summary>
/// <param name="Planted">When, in seconds. On the server since 1970, on a client on its own clock.</param>
/// <param name="Owner">The key of whoever planted it. Clients aren't told.</param>
public readonly record struct Crop(CropRules Kind, double Planted, string Owner = "")
{
    /// <summary>From 0 when it was just planted to 1 when it is ripe.</summary>
    public float Growth(double now, FarmRules rules) => (float)Math.Clamp((now - Planted) / rules.GrowSeconds, 0, 1);
    public double SecondsLeft(double now, FarmRules rules) => Math.Max(0, Planted + rules.GrowSeconds - now);
}

/// <summary>What people have planted. Each crop fills the square meter from its corner towards higher numbers.</summary>
public sealed class CropMap
{
    private readonly Dictionary<(int X, int Z), Crop> _all = [];
    private readonly Dictionary<(int X, int Z), HashSet<(int X, int Z)>> _byTile = [];

    public IReadOnlyDictionary<(int X, int Z), Crop> All => _all;
    /// <summary>Raised after something was planted or taken away in a tile.</summary>
    public event Action<(int X, int Z)>? Changed;

    public Crop? At(int x, int z) => _all.TryGetValue((x, z), out var crop) ? crop : null;
    public IReadOnlyCollection<(int X, int Z)> In((int X, int Z) tile) => _byTile.TryGetValue(tile, out var set) ? set : [];

    public void Set((int X, int Z) at, in Crop crop)
    {
        _all[at] = crop;
        var tile = TerrainMap.TileOf(at.X, at.Z);
        if (!_byTile.TryGetValue(tile, out var set))
            _byTile[tile] = set = [];
        set.Add(at);
        Changed?.Invoke(tile);
    }

    public bool Remove((int X, int Z) at)
    {
        if (!_all.Remove(at))
            return false;
        var tile = TerrainMap.TileOf(at.X, at.Z);
        if (_byTile[tile].Remove(at) && _byTile[tile].Count == 0)
            _byTile.Remove(tile);
        Changed?.Invoke(tile);
        return true;
    }

    /// <summary>Forgets everything in a tile.</summary>
    public void Clear((int X, int Z) tile)
    {
        if (!_byTile.Remove(tile, out var set))
            return;
        foreach (var at in set)
            _all.Remove(at);
        Changed?.Invoke(tile);
    }

    /// <summary>Whether something could grow there. Doesn't look at whose land it is.</summary>
    public BuildProblem Check(TerrainMap map, CropRules kind, int x, int z)
    {
        if (!kind.Soil.Contains(map.Land.BiomeAt(x, z)))
            return BuildProblem.Soil;
        if (_all.ContainsKey((x, z)))
            return BuildProblem.Taken;
        if (map.Flora.SeedlingNear(x + 0.5f, z + 0.5f, 2f))
            return BuildProblem.Blocked;
        return GroundProblem(map, x, z);
    }

    /// <summary>Whether something is planted this close, in whole squares.</summary>
    public bool Near(int x, int z, int reach)
    {
        for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
                if (_all.ContainsKey((x + dx, z + dz)))
                    return true;
        return false;
    }

    /// <summary>Whether a square meter is open, dry, even and without a tree or boulder.</summary>
    public static BuildProblem GroundProblem(TerrainMap map, int x, int z)
    {
        if (Covered(map, x, z))
            return BuildProblem.Blocked;
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            int cx = x + (i & 1), cz = z + (i >> 1);
            if (map.Flora.Covers(cx, cz))
                return BuildProblem.Blocked;
            float height = map.HeightAt(cx, cz);
            if (!float.IsFinite(height) || map.Land.WaterAt(cx, cz) > height)
                return BuildProblem.Uneven;
            (low, high) = (MathF.Min(low, height), MathF.Max(high, height));
        }
        return high - low > 0.9f ? BuildProblem.Uneven : BuildProblem.None;
    }

    /// <summary>Whether something was built or dug where a crop would be.</summary>
    public static bool Covered(TerrainMap map, int x, int z)
    {
        for (int i = 0; i < 4; i++)
            if ((x + (i & 1), z + (i >> 1)) is var (cx, cz) && (map.BuiltAbove?.Invoke(cx, cz) == true || map.BuiltOver?.Invoke(cx, cz) == true
                || map.CellarsIn(TerrainMap.TileOf(cx, cz)).Any(c => c.Covers(cx, cz))))
                return true;
        return false;
    }
}
