using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Gambrel: each side is steep below and flat above, as on barns. Stepped: the walls at both ends rise above the roof like stairs.</summary>
public enum Top : byte { Gable, Gambrel, Stepped, Hip, Flat, Battlements }

/// <summary>What the people of one island build with. Every house varies it a little.</summary>
/// <param name="Framed">Whether timber shows between the plaster.</param>
/// <param name="Smooth">Whether castles and halls are plastered, instead of showing their stones.</param>
/// <param name="Strict">Whether all houses keep to the same colors, so that the whole place has one look.</param>
/// <param name="Accent">Shutters, doors, awnings and banners.</param>
/// <param name="Motley">Whether every house has a bright color of its own.</param>
/// <param name="Blooms">How often there are flowers below a window.</param>
/// <param name="Vines">How often something climbs up a wall.</param>
/// <param name="Crown">What is on top of towers.</param>
/// <param name="Other">A second color for walls, which every third house or so has.</param>
public sealed record Style(Stuff Wall, Vector3 WallTint, Stuff Roof, Vector3 RoofTint, bool Framed, Vector3 Wood, Vector3 Rock, Vector3 Accent, float Pitch, bool FlatRoofs, bool Smooth = false, bool Strict = false, bool Motley = false, float Blooms = 0.12f, float Vines = 0.08f, Kit Crown = Kit.Spire, Vector3? Other = null)
{
    private static readonly Vector3[] Plasters = [new(1f, 0.96f, 0.86f), new(1f, 0.84f, 0.48f), new(1f, 0.64f, 0.46f), new(0.6f, 0.84f, 1f), new(0.66f, 0.94f, 0.64f), new(1f, 0.66f, 0.74f), new(0.8f, 0.72f, 1f)];

    /// <summary>A bright color from its place on the color wheel.</summary>
    public static Vector3 Hue(float hue, float strong, float bright)
    {
        float Part(float off) => bright * (1f - strong + strong * Math.Clamp(MathF.Abs((hue + off - MathF.Floor(hue + off)) * 6f - 3f) - 1f, 0f, 1f));
        return new Vector3(Part(1f), Part(2f / 3f), Part(1f / 3f));
    }

    private static Vector3 Vary(ref Dice dice, Vector3 color, float by) => color * dice.Between(1f - by, 1f + by * 0.6f) + new Vector3(dice.Between(-by, by), dice.Between(-by, by), dice.Between(-by, by)) * 0.25f;

    /// <summary>How they build in a region.</summary>
    public static Style Of(Biome biome, ref Dice dice)
    {
        int way = biome switch
        {
            Biome.Canyon => dice.Next(4) == 0 ? 1 : 3, Biome.Mountains => dice.Next(3) == 0 ? 0 : 1, Biome.Volcanic => dice.Next(2) == 0 ? 1 : 4,
            Biome.Forest => dice.Next(2) == 0 ? 2 : 0, Biome.Highlands => dice.Next(3), _ => dice.Next(3) == 0 ? 4 : 0,
        };
        var accent = Hue(dice.Between(0f, 1f), 0.75f, 0.95f);
        float gray = dice.Between(0.95f, 1.25f), warm = dice.Between(-0.08f, 0.12f);
        Vector3 rock = biome switch { Biome.Canyon => new(1.45f, 1.05f, 0.72f), Biome.Volcanic => new(0.72f, 0.7f, 0.78f), _ => new(gray + warm, gray, gray - warm) };
        Vector3 wood = Vector3.One * dice.Between(0.95f, 1.6f), roofing = Hue(dice.Between(0f, 1f), 0.6f, 1.15f), clay = new(1.05f, dice.Between(0.6f, 0.95f), dice.Between(0.5f, 0.8f));
        var plaster = Plasters[dice.Next(Plasters.Length)];
        return way switch
        {
            0 => dice.Next(3) switch
            {
                0 => new Style(Stuff.Plaster, plaster, Stuff.Thatch, Vector3.One, true, wood, rock, accent, 0.9f, false),
                1 => new Style(Stuff.Plaster, plaster, Stuff.Tiles, clay, true, wood, rock, accent, 0.85f, false),
                _ => new Style(Stuff.Plaster, plaster, Stuff.Slate, roofing, true, wood, rock, accent, 0.95f, false),
            },
            1 => new Style(Stuff.Stone, rock, dice.Next(2) == 0 ? Stuff.Slate : Stuff.Shingles, roofing, false, wood, rock, accent, 0.8f, false),
            2 => new Style(Stuff.Planks, Hue(dice.Between(0f, 1f), 0.25f, 1.15f), dice.Next(2) == 0 ? Stuff.Shingles : Stuff.Thatch, Vector3.One, false, wood, rock, accent, 0.85f, false),
            3 => new Style(Stuff.Adobe, new(1.1f, dice.Between(0.92f, 1.05f), dice.Between(0.75f, 0.95f)), Stuff.Tiles, clay, false, wood, rock, accent, 0.45f, true),
            // Stone blocks that look like bricks from a little further away
            _ => new Style(Stuff.Stone, new(1.35f, 0.82f, 0.65f), Stuff.Tiles, clay, false, wood, new(1.35f, 0.82f, 0.65f), accent, 0.75f, false),
        };
    }

    /// <summary>How they build in a region, in the colors that the place is known for.</summary>
    public static Style Of(IslandLook look, Biome biome, ref Dice dice)
    {
        var local = Of(biome, ref dice) with { Crown = dice.Next(3) switch { 0 => Kit.Dome, 1 => Kit.Onion, _ => Kit.Spire } };
        float other = dice.Between(0f, 1f);
        Vector3 gold = new(1.45f, 1.05f, 0.3f), light = new(1.3f);
        Style In(Stuff wall, Vector3 tint, Stuff roof, Vector3 top, Vector3 rock, Vector3 accent, bool smooth = false) =>
            local with { Wall = wall, WallTint = tint, Roof = roof, RoofTint = top, Rock = rock, Accent = accent, FlatRoofs = false, Pitch = MathF.Max(local.Pitch, 0.75f), Smooth = smooth, Strict = true, Framed = wall == Stuff.Plaster && local.Framed };
        return look switch
        {
            IslandLook.White => In(Stuff.Plaster, new(1.18f, 1.17f, 1.14f), other is >= 0.4f and < 0.7f ? Stuff.Tiles : Stuff.Slate, other < 0.4f ? new(0.45f, 0.8f, 1.6f) : other < 0.7f ? new(1.9f, 1.3f, 0.25f) : new(1.6f, 1.6f, 1.65f), new(1.6f), gold, true) with { Framed = false, Wood = light },
            IslandLook.Golden => In(Stuff.Plaster, new(1.12f, 0.82f, 0.34f), Stuff.Tiles, new(1.9f, 1.3f, 0.25f), new(1.6f, 1.3f, 0.75f), new(0.85f, 0.12f, 0.15f), true),
            IslandLook.Crimson => In(Stuff.Stone, new(1.3f, 0.85f, 0.75f), Stuff.Slate, new(1.6f, 0.25f, 0.22f), new(1.3f, 0.85f, 0.75f), new(0.95f, 0.1f, 0.12f)),
            IslandLook.Azure => In(Stuff.Plaster, new(0.46f, 0.76f, 1.16f), Stuff.Slate, new(0.25f, 0.65f, 1.7f), new(1.05f, 1.2f, 1.4f), new(0.1f, 0.45f, 0.95f), true),
            IslandLook.Rosy => In(Stuff.Plaster, new(1.12f, 0.56f, 0.7f), Stuff.Slate, other < 0.5f ? new(1.5f, 0.45f, 0.95f) : new(1f, 0.55f, 1.6f), new(1.5f, 1.15f, 1.25f), new(1f, 0.35f, 0.65f), true),
            IslandLook.Jade => In(Stuff.Plaster, new(0.62f, 1.06f, 0.74f), Stuff.Slate, new(0.2f, 1.3f, 0.75f), new(1.05f, 1.4f, 1.15f), gold * 0.75f, true),
            IslandLook.Dark => In(Stuff.Stone, new(0.62f, 0.58f, 0.8f), Stuff.Slate, new(0.8f, 0.35f, 1.5f), new(0.62f, 0.58f, 0.8f), new(0.65f, 0.2f, 1f)),
            IslandLook.Rainbow => In(Stuff.Plaster, new(1.12f, 1.05f, 0.9f), Stuff.Tiles, new(1.7f, 0.6f, 0.4f), new(1.35f), Hue(other, 0.8f, 1f), true) with { Motley = true, Strict = false, Blooms = 0.3f, Framed = local.Framed },
            IslandLook.Autumn => In(Stuff.Plaster, new(1.12f, 0.88f, 0.6f), Stuff.Shingles, other < 0.5f ? new(1.7f, 0.62f, 0.2f) : new(1.6f, 0.9f, 0.25f), new(1.2f, 1f, 0.82f), new(0.9f, 0.32f, 0.05f)) with { Framed = true, Vines = 0.3f },
            IslandLook.Frosty => In(Stuff.Plaster, new(0.68f, 0.9f, 1.15f), Stuff.Slate, new(1.9f, 1.95f, 2f), new(1.15f, 1.32f, 1.5f), new(0.15f, 0.55f, 1f), true) with { Blooms = 0f, Vines = 0f },
            IslandLook.Crystal => In(Stuff.Plaster, new(0.92f, 0.8f, 1.18f), Stuff.Slate, other < 0.5f ? new(0.8f, 0.45f, 1.8f) : new(0.3f, 1.2f, 1.5f), new(1.12f, 1.05f, 1.45f), other < 0.5f ? new(0.4f, 0.95f, 1.3f) : new(1.1f, 0.4f, 1.2f), true),
            IslandLook.Flowery => local with { Blooms = 0.75f, Vines = 0.35f },
            IslandLook.Overgrown => local with { Vines = 0.85f, RoofTint = local.Roof == Stuff.Tiles ? new(0.75f, 1.05f, 0.45f) : new(0.6f, 1.15f, 0.4f), Rock = local.Rock * new Vector3(0.85f, 1.12f, 0.75f), WallTint = local.WallTint * new Vector3(0.9f, 1.05f, 0.8f), Strict = true },
            _ => local,
        };
    }

    /// <summary>The same for one house.</summary>
    public Style Next(ref Dice dice) => Motley ? this with
    {
        WallTint = Hue(dice.Between(0f, 1f), 0.5f, 1.15f), RoofTint = Hue(dice.Between(0f, 1f), 0.75f, 1.6f), Wood = Vary(ref dice, Wood, 0.1f), Accent = Hue(dice.Between(0f, 1f), 0.8f, 1f), Pitch = Pitch * dice.Between(0.85f, 1.12f), Framed = Framed && dice.Next(3) != 0,
    } : Strict ? this with
    {
        WallTint = Vary(ref dice, Other is { } other && dice.Next(3) == 0 ? other : WallTint, 0.05f), RoofTint = Vary(ref dice, RoofTint, 0.12f), Wood = Vary(ref dice, Wood, 0.1f), Accent = Vary(ref dice, Accent, 0.1f), Pitch = Pitch * dice.Between(0.85f, 1.12f), Framed = Framed && dice.Next(4) != 0,
    } : this with
    {
        WallTint = Wall == Stuff.Plaster && dice.Next(2) == 0 ? Plasters[dice.Next(Plasters.Length)] : Vary(ref dice, WallTint, 0.1f),
        RoofTint = Vary(ref dice, Roof is Stuff.Thatch || dice.Next(4) != 0 ? RoofTint : Vector3.Lerp(RoofTint, Hue(dice.Between(0f, 1f), 0.6f, 1.1f), 0.7f), 0.14f), Wood = Vary(ref dice, Wood, 0.15f), Rock = Vary(ref dice, Rock, 0.06f),
        Accent = dice.Next(3) == 0 ? Hue(dice.Between(0f, 1f), 0.7f, 0.95f) : Vary(ref dice, Accent, 0.12f), Pitch = Pitch * dice.Between(0.85f, 1.12f), Framed = Framed && dice.Next(6) != 0,
    };

    /// <summary>The same with one roof, one accent and two colors for walls that go together, so that all houses of a place belong to each other. Where everyone paints as they like they still do.</summary>
    public Style Settled(Dice dice) => Motley || Strict ? this : this with
    {
        Strict = true, Other = Wall == Stuff.Plaster ? Vector3.Lerp(WallTint, Plasters[dice.Next(Plasters.Length)], 0.5f) : null,
    };

    /// <summary>For castles and halls: the same in stone.</summary>
    public Style InStone => Smooth ? this with { Framed = false } : this with { Wall = Stuff.Stone, WallTint = Rock, Framed = false, Roof = Roof is Stuff.Thatch or Stuff.Shingles ? Stuff.Slate : Roof };
}

/// <summary>What a building is for, which decides what is inside.</summary>
public enum Use : byte { Home, Tavern, Store, Barracks, Hall, Stable, Chapel, Smithy, Library, Bakery, Study }

/// <summary>The rules for one type of building. Everything between two numbers is up to the seed. To add a type, add a line and name it in a <see cref="TownPlan"/>.</summary>
/// <param name="Wide">Along the street, in meters.</param>
/// <param name="Wing">How often a lower part is added to its side. The others say how often there is one, too.</param>
/// <param name="Jetty">Upper floors that reach out over the street.</param>
/// <param name="Windows">Which part of the free places in its walls have a window.</param>
/// <param name="Across">How often the gable, rather than the long side, faces the street.</param>
public sealed record HouseRule(Use Use, (float Least, float Most) Wide, (float Least, float Most) Deep, (int Least, int Most) Floors, float Wing = 0f, float Chimney = 0f, float Jetty = 0f, float Porch = 0f, float Windows = 0.7f, float Across = 0f, bool Stone = false, Top[]? Tops = null)
{
    public static readonly HouseRule
        Cottage = new(Use.Home, (5f, 7f), (4.6f, 5.6f), (1, 1), Wing: 0.3f, Chimney: 0.7f, Porch: 0.4f),
        House = new(Use.Home, (6.2f, 9f), (5.2f, 7f), (1, 2), Wing: 0.35f, Chimney: 0.8f, Jetty: 0.35f, Porch: 0.25f, Across: 0.2f),
        Townhouse = new(Use.Home, (6f, 7.5f), (6f, 8f), (2, 3), Chimney: 0.6f, Jetty: 0.6f, Windows: 0.85f, Across: 0.6f),
        Tenement = new(Use.Home, (7f, 10f), (6.5f, 8f), (3, 4), Chimney: 0.7f, Jetty: 0.3f, Windows: 0.9f, Across: 0.3f),
        Tavern = new(Use.Tavern, (9f, 12f), (6.5f, 8.5f), (2, 2), Wing: 0.6f, Chimney: 1f, Jetty: 0.5f, Porch: 0.6f, Windows: 0.9f),
        Storehouse = new(Use.Store, (7f, 10f), (6f, 7.5f), (1, 2), Windows: 0.3f, Across: 0.6f),
        Bakery = new(Use.Bakery, (6.5f, 8.5f), (5.6f, 7f), (1, 2), Porch: 0.6f, Windows: 0.8f, Across: 0.2f),
        Library = new(Use.Library, (10f, 14f), (7.5f, 9f), (2, 3), Windows: 0.8f, Stone: true, Tops: [Top.Hip, Top.Stepped, Top.Gable]),
        Study = new(Use.Study, (6.2f, 8.5f), (5.6f, 7f), (2, 3), Chimney: 0.6f, Windows: 0.8f, Stone: true),
        Smithy = new(Use.Smithy, (6f, 8f), (5f, 6f), (1, 1), Chimney: 1f, Porch: 1f, Windows: 0.4f, Stone: true),
        Barn = new(Use.Stable, (8f, 12f), (6f, 8f), (1, 1), Windows: 0.15f, Across: 0.7f),
        Barracks = new(Use.Barracks, (9f, 13f), (5.4f, 6.4f), (1, 2), Chimney: 0.5f, Windows: 0.6f, Stone: true),
        Chapel = new(Use.Chapel, (9f, 14f), (6f, 7.5f), (1, 1), Windows: 1f, Across: 1f, Stone: true),
        Manor = new(Use.Hall, (11f, 15f), (7.5f, 9f), (2, 3), Wing: 0.8f, Chimney: 1f, Windows: 0.95f, Stone: true),
        Keep = new(Use.Hall, (10f, 15f), (9f, 12f), (3, 4), Windows: 0.45f, Stone: true, Tops: [Top.Battlements, Top.Battlements, Top.Hip]),
        Palace = new(Use.Hall, (14f, 18f), (9f, 11f), (2, 3), Windows: 0.95f, Stone: true, Tops: [Top.Hip]);
}
