using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Shared.World;

/// <summary>A tree that wasn't there when the world was made. It takes one of the spots for rooted things, one in each 8 m square.</summary>
/// <param name="Index">Its spot in the tile, 0-63.</param>
/// <param name="Dx">Where it stands in its square, 0-7, as is <paramref name="Dz"/>.</param>
/// <param name="Grown">Until then it is a seedling that is in nobody's way.</param>
/// <param name="Y">The height of the ground it grew up on. Means nothing for seedlings.</param>
public readonly record struct NewTree(byte Index, PropKind Kind, byte Dx, byte Dz, bool Grown, float Y)
{
    public (int X, int Z) At((int X, int Z) tile) =>
        (tile.X * TerrainMap.TileSize + Index % 8 * 8 + Dx, tile.Z * TerrainMap.TileSize + Index / 8 * 8 + Dz);

    /// <summary>The spot that a place belongs to, and where in it.</summary>
    public static (PropId Id, byte Dx, byte Dz) SpotOf(int x, int z)
    {
        var (tx, tz) = TerrainMap.TileOf(x, z);
        int ox = x - tx * TerrainMap.TileSize, oz = z - tz * TerrainMap.TileSize;
        return (new PropId((short)tx, (short)tz, (byte)(oz / 8 * 8 + ox / 8)), (byte)(ox % 8), (byte)(oz % 8));
    }

    public bool Valid => Index < Prop.FirstFind && Kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree && Dx < 8 && Dz < 8 && float.IsFinite(Y);
}

/// <summary>Something that a tree grows from.</summary>
/// <param name="Soil">The regions it can be planted in.</param>
public sealed record SeedRules(ItemKind Item, PropKind Tree, IReadOnlySet<Biome> Soil);

/// <param name="GrowHours">From a seedling to a full tree.</param>
/// <param name="SpreadHours">How long it takes on average until a cleared spot has a seedling again.</param>
/// <param name="SpreadMeters">How close a grown tree must be for that.</param>
/// <param name="SeedsPerTree">How many are in each trunk.</param>
/// <param name="FindsHours">When branches and stones picked up from the ground are back.</param>
/// <param name="StartFindsHours">The same near where new players arrive.</param>
public sealed record ForestRules(float GrowHours, float SpreadHours, float SpreadMeters, int SeedsPerTree, float FindsHours, float StartFindsHours, IReadOnlyList<SeedRules> Seeds)
{
    /// <summary>Trees stand at least this far from each other when someone plants them, and from anything built.</summary>
    public const float Apart = 3.5f;

    public long GrowSeconds => Math.Max(1L, (long)MathF.Round(GrowHours * 3600f));
    public SeedRules? Of(ItemKind? item) => item == null ? null : Seeds.FirstOrDefault(s => s.Item == item);
    public SeedRules? Of(PropKind tree) => Seeds.FirstOrDefault(s => s.Tree == tree);

    /// <summary>Whether a tree could stand there. Doesn't look at whose land it is.</summary>
    /// <param name="self">A seedling that is already there and doesn't count.</param>
    public static BuildProblem Check(TerrainMap map, BuildingMap? builds, CropMap? crops, int x, int z, PropId? self = null)
    {
        if (CropMap.GroundProblem(map, x, z) is not BuildProblem.None and var problem)
            return problem;
        var (id, _, _) = NewTree.SpotOf(x, z);
        // Wild ones may stand as close together as they did when the world was made, and come up beside planted ones.
        float apart = self != null || map.Flora.NaturalAt(id) is { IsTree: true } wild && (int)wild.Position.X == x && (int)wild.Position.Z == z ? 1f : Apart;
        for (int dz = -8; dz <= 8; dz += 8)
            for (int dx = -8; dx <= 8; dx += 8)
            {
                var tile = TerrainMap.TileOf(x + dx, z + dz);
                foreach (var p in map.Flora.InTile(tile).Where(p => map.Flora.Stands(tile, p)).Concat(map.Flora.SeedlingsIn(tile)))
                {
                    var other = new PropId((short)tile.X, (short)tile.Z, p.Index);
                    if (other != self && (other == id || Vector2.Distance(new(p.Position.X, p.Position.Z), new(x, z)) < apart + (p.Kind == PropKind.Rock ? p.Radius : 0f)))
                        return BuildProblem.TreesTooClose;
                }
            }
        // The crown needs some room as well.
        if (builds?.PiecesNear(new Vector3(x, map.HeightAt(x, z), z), Apart, flat: true).Any() == true || crops?.Near(x, z, 2) == true)
            return BuildProblem.Blocked;
        return BuildProblem.None;
    }
}
