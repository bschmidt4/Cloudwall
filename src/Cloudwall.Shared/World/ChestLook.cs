using Cloudwall.Shared.Items;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>How a chest is built. Those from Clam on are not really chests, and rarer. Used in saves, so only ever add at the end.</summary>
public enum ChestShape : byte
{
    /// <summary>The one that all of them were at first.</summary>
    Old,
    Coffer, Trunk, Strongbox, Ark, Dome, Wings, Hutch, Drawers, Casket, Hamper, Crate, Barrel, Steamer, Tomb,
    Clam, Urn, Coffin, Log, Egg, Pod, Cauldron, Nut, Geode, Shrine, Drum, Hive, Gourd, Ice, Skull,
    /// <summary>What a mimic sat on: what is left of those who came before.</summary>
    Remains,
}

/// <summary>What sort of place a chest was made for. It decides its wood, metal and colors, and which shapes are found there. Used in saves.</summary>
public enum ChestPlace : byte { Common, Town, Noble, Holy, Pirate, Camp, Forest, Jungle, Swamp, Snow, Desert, Crypt, Ash, Farm, Strange, Toy }

/// <summary>What one chest looks like. All of it fits into 24 bits, and everyone draws the same from that.</summary>
/// <param name="Grade">How good what is in it is, which anyone can guess from how grand it looks.</param>
/// <param name="Seed">For everything else about it: sizes, colors, fittings and ornaments.</param>
public readonly record struct ChestLook(ChestShape Shape, ChestPlace Place, ChestLight Grade, ushort Seed)
{
    private const int Seeds = 1 << 13;
    /// <summary>One in this many is something stranger than a chest.</summary>
    private const float Strange = 0.2f;

    public uint Details => (uint)Shape | (uint)Place << 5 | (uint)Grade << 9 | (uint)Seed << 11;

    /// <summary>Returns null if there can be no such chest.</summary>
    public static ChestLook? From(uint details) => details >> 24 == 0 && (ChestShape)(details & 31) is <= ChestShape.Remains and var shape
        ? new ChestLook(shape, (ChestPlace)(details >> 5 & 15), (ChestLight)(details >> 9 & 3), (ushort)(details >> 11)) : null;

    /// <summary>Where its lid goes up like a mouth. Only these can be something else than they seem.</summary>
    public bool Bites => Shape is ChestShape.Coffer or ChestShape.Trunk or ChestShape.Strongbox or ChestShape.Ark or ChestShape.Dome or ChestShape.Hamper or ChestShape.Casket or ChestShape.Clam or ChestShape.Skull;

    /// <summary>Reads one like "coffer/common/good/77", as in pieces.json.</summary>
    public static bool TryParse(string text, out ChestLook look)
    {
        look = default;
        if (text.Split('/') is not [var a, var b, var c, var d] || !Enum.TryParse<ChestShape>(a, true, out var shape) || !Enum.TryParse<ChestPlace>(b, true, out var place) || !Enum.TryParse<ChestLight>(c, true, out var grade) || !ushort.TryParse(d, out ushort seed))
            return false;
        look = new(shape, place, grade, seed);
        return shape != ChestShape.Old && From(look.Details) == look;
    }

    /// <summary>Whether what it could be stays small, and hops.</summary>
    public bool Small => Shape is ChestShape.Casket or ChestShape.Hamper or ChestShape.Clam || Shape is ChestShape.Trunk or ChestShape.Coffer && Seed % 3 == 0;

    private static readonly (ChestShape Shape, float Often)[][] Usual =
    [
        [(ChestShape.Coffer, 3), (ChestShape.Trunk, 3), (ChestShape.Strongbox, 1.5f), (ChestShape.Crate, 1), (ChestShape.Hamper, 1), (ChestShape.Dome, 1), (ChestShape.Wings, 1), (ChestShape.Drawers, 0.7f)],
        [(ChestShape.Coffer, 2), (ChestShape.Trunk, 2), (ChestShape.Hutch, 2), (ChestShape.Drawers, 2), (ChestShape.Steamer, 1.5f), (ChestShape.Hamper, 1), (ChestShape.Strongbox, 1), (ChestShape.Wings, 1)],
        [(ChestShape.Dome, 2.5f), (ChestShape.Casket, 3), (ChestShape.Hutch, 2), (ChestShape.Drawers, 1.5f), (ChestShape.Wings, 1.5f), (ChestShape.Ark, 1), (ChestShape.Strongbox, 1)],
        [(ChestShape.Ark, 4), (ChestShape.Tomb, 1.5f), (ChestShape.Casket, 2), (ChestShape.Wings, 1.5f), (ChestShape.Shrine, 2.5f), (ChestShape.Dome, 1)],
        [(ChestShape.Coffer, 4), (ChestShape.Strongbox, 2), (ChestShape.Barrel, 2), (ChestShape.Crate, 1.5f), (ChestShape.Steamer, 1), (ChestShape.Dome, 1)],
        [(ChestShape.Crate, 2.5f), (ChestShape.Strongbox, 2.5f), (ChestShape.Barrel, 1.5f), (ChestShape.Trunk, 2), (ChestShape.Coffer, 1.5f), (ChestShape.Hamper, 1)],
        [(ChestShape.Coffer, 2), (ChestShape.Trunk, 2), (ChestShape.Hamper, 2), (ChestShape.Log, 1.5f), (ChestShape.Ark, 1), (ChestShape.Dome, 1)],
        [(ChestShape.Hamper, 2.5f), (ChestShape.Trunk, 1.5f), (ChestShape.Dome, 1.5f), (ChestShape.Tomb, 1.5f), (ChestShape.Wings, 1), (ChestShape.Drum, 1)],
        [(ChestShape.Trunk, 2), (ChestShape.Coffer, 2), (ChestShape.Barrel, 2), (ChestShape.Hamper, 1.5f), (ChestShape.Crate, 1)],
        [(ChestShape.Trunk, 2), (ChestShape.Coffer, 2), (ChestShape.Ice, 2), (ChestShape.Strongbox, 1), (ChestShape.Ark, 1), (ChestShape.Hamper, 1)],
        [(ChestShape.Dome, 2), (ChestShape.Tomb, 2), (ChestShape.Hamper, 1.5f), (ChestShape.Trunk, 2), (ChestShape.Wings, 1), (ChestShape.Urn, 1.5f)],
        [(ChestShape.Tomb, 2.5f), (ChestShape.Coffin, 2.5f), (ChestShape.Strongbox, 1.5f), (ChestShape.Ark, 1), (ChestShape.Coffer, 1.5f), (ChestShape.Urn, 1)],
        [(ChestShape.Strongbox, 3), (ChestShape.Tomb, 1.5f), (ChestShape.Coffer, 1.5f), (ChestShape.Dome, 1), (ChestShape.Cauldron, 1)],
        [(ChestShape.Crate, 2.5f), (ChestShape.Hamper, 2.5f), (ChestShape.Barrel, 2), (ChestShape.Trunk, 2), (ChestShape.Hutch, 1), (ChestShape.Gourd, 0.7f)],
        [(ChestShape.Dome, 2), (ChestShape.Wings, 1.5f), (ChestShape.Casket, 1.5f), (ChestShape.Coffer, 1.5f), (ChestShape.Ark, 1), (ChestShape.Steamer, 1)],
        [(ChestShape.Drum, 2), (ChestShape.Trunk, 2), (ChestShape.Dome, 1.5f), (ChestShape.Drawers, 1.5f), (ChestShape.Coffer, 2), (ChestShape.Steamer, 1)],
    ];

    private static readonly ChestShape[][] Odd =
    [
        [ChestShape.Urn, ChestShape.Cauldron, ChestShape.Drum, ChestShape.Log],
        [ChestShape.Urn, ChestShape.Drum, ChestShape.Hive, ChestShape.Cauldron],
        [ChestShape.Urn, ChestShape.Egg, ChestShape.Shrine, ChestShape.Clam],
        [ChestShape.Urn, ChestShape.Egg, ChestShape.Coffin, ChestShape.Geode],
        [ChestShape.Clam, ChestShape.Skull, ChestShape.Drum, ChestShape.Urn],
        [ChestShape.Skull, ChestShape.Drum, ChestShape.Cauldron, ChestShape.Log],
        [ChestShape.Log, ChestShape.Nut, ChestShape.Hive, ChestShape.Pod, ChestShape.Egg],
        [ChestShape.Pod, ChestShape.Nut, ChestShape.Egg, ChestShape.Skull, ChestShape.Urn],
        [ChestShape.Cauldron, ChestShape.Log, ChestShape.Skull, ChestShape.Pod, ChestShape.Clam],
        [ChestShape.Ice, ChestShape.Skull, ChestShape.Egg, ChestShape.Geode],
        [ChestShape.Urn, ChestShape.Skull, ChestShape.Geode, ChestShape.Egg],
        [ChestShape.Skull, ChestShape.Urn, ChestShape.Coffin],
        [ChestShape.Geode, ChestShape.Cauldron, ChestShape.Skull, ChestShape.Egg],
        [ChestShape.Gourd, ChestShape.Hive, ChestShape.Nut, ChestShape.Cauldron],
        [ChestShape.Geode, ChestShape.Egg, ChestShape.Pod, ChestShape.Clam, ChestShape.Nut],
        [ChestShape.Egg, ChestShape.Gourd, ChestShape.Nut, ChestShape.Pod, ChestShape.Hive],
    ];

    /// <summary>One of those that are found in such a place.</summary>
    /// <param name="bites">Only one that could be a mimic.</param>
    public static ChestLook Any(ChestPlace place, ChestLight grade, ref Dice dice, bool bites = false)
    {
        ushort seed = (ushort)dice.Next(Seeds);
        if (dice.Between(0f, 1f) < Strange && !bites)
            return new(Odd[(int)place][dice.Next(Odd[(int)place].Length)], place, grade, seed);
        var from = Usual[(int)place].Where(s => !bites || new ChestLook(s.Shape, place, grade, seed).Bites).ToArray();
        float left = dice.Between(0f, 1f) * from.Sum(s => s.Often);
        foreach (var (shape, often) in from)
            if ((left -= often) < 0f)
                return new(shape, place, grade, seed);
        return new(from[^1].Shape, place, grade, seed);
    }

    /// <summary>What fits an island.</summary>
    public static ChestPlace PlaceOf(IslandShape island) => island.Theme switch
    {
        IslandTheme.Wild => Of(island.Biome, island.Nature),
        IslandTheme.Village or IslandTheme.City or IslandTheme.Fair or IslandTheme.Baths or IslandTheme.Theatre or IslandTheme.Academy or IslandTheme.Archive or IslandTheme.Bazaar or IslandTheme.Lone => ChestPlace.Town,
        IslandTheme.Castle or IslandTheme.Palace or IslandTheme.Garden => ChestPlace.Noble,
        IslandTheme.Temple or IslandTheme.Monastery or IslandTheme.Shrine or IslandTheme.Vault or IslandTheme.Henge => ChestPlace.Holy,
        IslandTheme.Harbor or IslandTheme.Wreck => ChestPlace.Pirate,
        IslandTheme.Camp or IslandTheme.Stockade or IslandTheme.Fortress or IslandTheme.Battlefield or IslandTheme.Prison or IslandTheme.Arena => ChestPlace.Camp,
        IslandTheme.Graveyard or IslandTheme.Boneyard or IslandTheme.Ruins or IslandTheme.Labyrinth or IslandTheme.Petrified => ChestPlace.Crypt,
        IslandTheme.Farm or IslandTheme.Vineyard or IslandTheme.Orchard or IslandTheme.Ranch or IslandTheme.Menagerie => ChestPlace.Farm,
        IslandTheme.Foundry or IslandTheme.Mine or IslandTheme.Quarry or IslandTheme.Clockwork => ChestPlace.Ash,
        IslandTheme.Mushrooms or IslandTheme.Alchemy or IslandTheme.Spiral or IslandTheme.Giants => ChestPlace.Strange,
        IslandTheme.Toys or IslandTheme.Sweets or IslandTheme.Chess => ChestPlace.Toy,
        IslandTheme.Igloos => ChestPlace.Snow, IslandTheme.Pyramid => ChestPlace.Desert, IslandTheme.Sawmill => ChestPlace.Forest, IslandTheme.Nests => ChestPlace.Jungle,
        _ => ChestPlace.Common,
    };

    private static ChestPlace Of(Biome ground, Nature? nature) => nature is { Strange: true } ? ChestPlace.Strange : ground switch
    {
        Biome.Forest => ChestPlace.Forest, Biome.Mountains => ChestPlace.Snow, Biome.Canyon => ChestPlace.Desert, Biome.Swamp => ChestPlace.Swamp, Biome.Jungle => ChestPlace.Jungle, Biome.Volcanic => ChestPlace.Ash, _ => ChestPlace.Common,
    };
}
