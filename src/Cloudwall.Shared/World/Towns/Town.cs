using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What kind of place an island is. Each is one only. Lone: a single building and nothing else. Labyrinth: high walls of stone from one edge to the other. Vaults are those with a puzzle and small ruins with treasure.</summary>
public enum IslandTheme : byte { Vault, Wild, Ruins, Castle, Village, City, Farm, Temple, Palace, Camp, Graveyard, Garden, Arena, Academy, Lone, Labyrinth,
    Harbor, Mine, Sawmill, Vineyard, Orchard, Foundry, Monastery, Fair, Menagerie, Prison, Stockade, Baths, Mushrooms, Igloos, Pyramid, Henge, Boneyard, Giants, Chess, Toys, Wreck, Battlefield, Archive, Theatre, Shrine, Nests, Sweets,
    Spiral, Ranch, Alchemy, Clockwork, Petrified, Bazaar, Quarry, Fortress }

/// <summary>What it looks like there: the first half of how one would describe an island in two words, such as a white palace.</summary>
public enum IslandLook : byte { Plain, White, Golden, Crimson, Azure, Rosy, Jade, Dark, Flowery, Overgrown, Rainbow, Autumn, Frosty, Crystal }

/// <summary>How those who live there treat whoever comes: the other half of what an island is about.</summary>
public enum IslandFolk : byte
{
    /// <summary>Everyone left. Animals moved in.</summary>
    Nobody,
    /// <summary>They greet people and trade.</summary>
    Friendly,
    /// <summary>They think they are better than everyone, look past strangers and deal with none, but have their guards take care of thieves.</summary>
    Haughty,
    /// <summary>Warriors who want to fight, one after the other while the rest watches. Whoever beats all of them may open their chests.</summary>
    Warlike,
    /// <summary>Bandits took it over, and attack together.</summary>
    Robbers,
    /// <summary>They are afraid and keep away from strangers.</summary>
    Shy,
    /// <summary>They trade, and everyone who talks to them gets a present, once.</summary>
    Generous,
    /// <summary>They trade as well, but some of them pick pockets. Whoever hits the thief has the coins back.</summary>
    Thievish,
    // --- Newer ways, which people on older islands don't have ---
    /// <summary>They come from all sides and follow whoever arrives, and stop as soon as one looks at them.</summary>
    Curious,
    /// <summary>They walk around their holy place in a line, and kneel. Nothing keeps them from it.</summary>
    Devout,
    /// <summary>They dance, and around whoever joins them.</summary>
    Merry,
    /// <summary>They go from one piece of work to the next, and have no time to talk, but trade.</summary>
    Busy,
    /// <summary>One of them leads whoever comes to a chest, and waits for those who fall behind.</summary>
    Helpful,
    /// <summary>They trade, but a guard follows every stranger. Whoever opens a chest before their eyes is a thief.</summary>
    Suspicious,
    /// <summary>They play catch with each other, and with whoever comes along.</summary>
    Playful,
    /// <summary>They stand as still as stone while anyone looks at them. When nobody does, they come closer.</summary>
    Haunted,
    /// <summary>Friendly people by day. At night they are wolves.</summary>
    Moonstruck,
    /// <summary>Bandits who sleep. Whoever comes quietly doesn't wake them.</summary>
    Drowsy,
    // --- Asked for after those ---
    /// <summary>They take every stranger for something holy, kneel before them and follow them in a line.</summary>
    Adoring,
    /// <summary>They play hide and seek with whoever comes. Whoever finds all of them gets a present.</summary>
    Hiding,
    /// <summary>One of them races whoever stands beside them, to another who waits far away.</summary>
    Racing,
    /// <summary>They creep up to one of them who turns around now and then. Whoever moves then is out.</summary>
    Stalling,
    /// <summary>They do whatever a stranger does.</summary>
    Mimicking,
    /// <summary>They march around their square in rows.</summary>
    Marching,
    /// <summary>They whisper in small groups, and go silent as soon as someone comes near.</summary>
    Gossiping,
    /// <summary>One half of them has a quarrel with the other. Whoever steps between them for a while ends it, for a time.</summary>
    Quarreling,
    /// <summary>They sit around one who tells a story. Whoever listens until its end gets a present.</summary>
    Telling,
    /// <summary>They walk backwards, and turn their back on whoever they greet.</summary>
    Backward,
    /// <summary>They crowd around whoever holds something to eat, eat it and pay well for it.</summary>
    Begging,
    /// <summary>They seem friendly. Once a stranger has been among them for a while, they draw their weapons.</summary>
    Treacherous,
    /// <summary>Bandits who all run as soon as one of them falls.</summary>
    Cowardly,
    /// <summary>Bandits who hide between the houses until someone is right among them.</summary>
    Lurking,
    /// <summary>Bandits who want coins from each who comes, and leave whoever pays alone.</summary>
    Greedy,
}

/// <summary>What is going on there right now: the third thing one would mention. To add another, give it a line in each of the tables of <see cref="Town"/>, something to see in <see cref="TownPlan"/> and something to do on the server.</summary>
public enum IslandEvent : byte
{
    None,
    /// <summary>Lanterns and strings of flags. Everyone is at the square, and traders have all their goods and many coins.</summary>
    Feast,
    /// <summary>Gold lies about and there are twice as many chests. Whoever guards them is stronger.</summary>
    Rich,
    /// <summary>Bandits camp outside. Whoever beats them is thanked with coins.</summary>
    Besieged,
    /// <summary>Nothing grew. Traders want everything that can be eaten.</summary>
    Hungry,
    /// <summary>Wild animals lie before it. Whoever kills them is thanked with coins.</summary>
    Overrun,
    /// <summary>Scaffolds stand at the houses. Whoever brings wood and stone is paid well.</summary>
    Building,
    /// <summary>Many more stalls and traders than usual.</summary>
    Market,
}

/// <summary>What one sees from afar and remembers: the fourth thing to say about an island. Not each has one.</summary>
public enum IslandLandmark : byte
{
    None,
    /// <summary>A statue as tall as a house, with a chest at its feet.</summary>
    Colossus,
    /// <summary>A high tower with a fire on top, and a chest below it.</summary>
    Beacon,
    /// <summary>Water that heals whoever stands beside it.</summary>
    Spring,
    /// <summary>Old stones in a circle around a chest.</summary>
    Circle,
}

/// <summary>All that was built on one island, worked out from its seed. Places are measured from the middle of the island.</summary>
public sealed class Town
{
    public required IslandTheme Theme { get; init; }
    public required IslandLook Look { get; init; }
    public required IslandFolk Folk { get; init; }
    public required IslandEvent Event { get; init; }
    public required IslandLandmark Landmark { get; init; }
    /// <summary>The middle of water that heals, if there is any.</summary>
    public Vector2? Spring { get; init; }
    /// <summary>Fires that light up what is around them, and how far that reaches.</summary>
    public required IReadOnlyList<(Vector3 At, float Reach)> Fires { get; init; }
    /// <summary>Fenced places for animals: their middle, and how far around it they can be.</summary>
    public required IReadOnlyList<(Vector2 At, float Reach)> Pens { get; init; }
    /// <summary>Where people work, and which way they look there.</summary>
    public required IReadOnlyList<(Vector2 At, float Yaw)> Works { get; init; }
    /// <summary>Where bandits or beasts lie outside of a place.</summary>
    public Vector2? Siege { get; init; }
    public required IReadOnlyList<Part> Parts { get; init; }
    public required IReadOnlyList<SolidBox> Solids { get; init; }
    public required IReadOnlyList<ChestSpot> Chests { get; init; }
    /// <summary>The guns of the place, if it has any. The client draws and turns them.</summary>
    public IReadOnlyList<GunSpot> Guns { get; init; } = [];
    /// <summary>What those guns are for. None if nobody fires them.</summary>
    public Defense Defense { get; init; }
    public Armament Armament { get; init; }
    /// <summary>The sails of mills. The client turns them.</summary>
    public required IReadOnlyList<(Vector3 At, float Yaw, float Reach, Vector3 Tint)> Sails { get; init; }
    /// <summary>How high the ground is at a place, for whatever lies on it.</summary>
    public required Func<float, float, float> Ground { get; init; }
    /// <summary>Floors above the ground that stairs lead to: their middle, and how far around it someone is surely still on them.</summary>
    public required IReadOnlyList<(Vector3 At, float Reach)> Levels { get; init; }
    /// <summary>Where someone could sell things.</summary>
    public required IReadOnlyList<Stand> Stands { get; init; }
    /// <summary>Open places where people gather.</summary>
    public required IReadOnlyList<(Vector2 At, float Radius)> Squares { get; init; }
    /// <summary>Where trees grow between the houses.</summary>
    public required IReadOnlyList<Vector2> Trees { get; init; }
    /// <summary>The first plots are those of houses.</summary>
    /// <summary>Gardens and small scenes. Nothing else grows or stands there, but grass does.</summary>
    public IReadOnlyList<Plot> Meadows { get; init; } = [];
    public required IReadOnlyList<Plot> Plots { get; init; }
    public required int Houses { get; init; }
    /// <summary>Rock that stands on the ground or beside it. Only where nobody ever built.</summary>
    public IReadOnlyList<Crag> Crags { get; init; } = [];
    /// <summary>Which of the <see cref="Solids"/> only roughly fill those. Enough to know what is in the way, but people and things touch the rock itself.</summary>
    public IReadOnlyList<SolidBox> Cores { get; init; } = [];
    /// <summary>Vines and thin falls of water that hang from those.</summary>
    public IReadOnlyList<Hang> Hangs { get; init; } = [];
    /// <summary>Where the air is poison. Ask <see cref="IslandShape.Foul"/>.</summary>
    public IReadOnlyList<BadAir.Hollow> Airs { get; init; } = [];

    /// <summary>Whether nothing was built this close to a place.</summary>
    public bool Clear(Vector2 at, float away)
    {
        foreach (var plot in Plots)
            if (plot.DistanceTo(at) < away)
                return false;
        return true;
    }

    /// <summary>What islands were about before there were so many kinds, and how many of all. Some of those may still be in saved worlds, so this stays as it is.</summary>
    private static readonly (IslandTheme Theme, int Share)[] EarlyShares =
        [(IslandTheme.Wild, 30), (IslandTheme.Vault, 16), (IslandTheme.Ruins, 8), (IslandTheme.Village, 10), (IslandTheme.Farm, 7), (IslandTheme.Castle, 8), (IslandTheme.City, 7), (IslandTheme.Temple, 6), (IslandTheme.Palace, 6),
            (IslandTheme.Camp, 7), (IslandTheme.Graveyard, 6), (IslandTheme.Garden, 6), (IslandTheme.Arena, 6), (IslandTheme.Academy, 6), (IslandTheme.Lone, 9), (IslandTheme.Labyrinth, 8)];

    /// <summary>What islands are about, and how many of all. About one in four has no buildings at all.</summary>
    private static readonly (IslandTheme Theme, int Share)[] Shares =
        [.. EarlyShares.Select(s => (s.Theme, s.Theme switch { IslandTheme.Wild => 105, IslandTheme.Vault => 26, _ => s.Share })), .. ThemeRule.All.Select(t => (t.Key, t.Value.Share))];

    /// <summary>What an island with this seed is about, whatever its size.</summary>
    /// <param name="early">Whether it is one from before there were so many kinds.</param>
    public static IslandTheme ThemeOf(uint seed, bool early = false)
    {
        var all = early ? EarlyShares : Shares;
        var dice = new Dice(seed ^ 0x5EED70E5u);
        int roll = dice.Next(all.Sum(s => s.Share));
        foreach (var (theme, share) in all)
            if ((roll -= share) < 0)
                return theme;
        return IslandTheme.Wild;
    }

    /// <summary>How people treat strangers in each kind of place, in shares.</summary>
    public static (IslandFolk Folk, int Share)[] FolkIn(IslandTheme theme, bool early = false) => ThemeRule.All.TryGetValue(theme, out var rule) ? [.. rule.Folk, .. ThemeRule.Lately(theme)] : early ? EarlyFolk(theme) : [.. EarlyFolk(theme), .. ThemeRule.Also(theme), .. ThemeRule.Lately(theme)];

    private static (IslandFolk Folk, int Share)[] EarlyFolk(IslandTheme theme) => theme switch
    {
        IslandTheme.Palace => [(IslandFolk.Haughty, 58), (IslandFolk.Friendly, 6), (IslandFolk.Generous, 6), (IslandFolk.Warlike, 10), (IslandFolk.Robbers, 10), (IslandFolk.Nobody, 10)],
        IslandTheme.Temple => [(IslandFolk.Warlike, 60), (IslandFolk.Generous, 10), (IslandFolk.Shy, 12), (IslandFolk.Nobody, 18)],
        IslandTheme.Castle => [(IslandFolk.Warlike, 28), (IslandFolk.Haughty, 22), (IslandFolk.Robbers, 22), (IslandFolk.Friendly, 15), (IslandFolk.Nobody, 13)],
        IslandTheme.Village => [(IslandFolk.Friendly, 34), (IslandFolk.Generous, 14), (IslandFolk.Thievish, 10), (IslandFolk.Shy, 16), (IslandFolk.Robbers, 16), (IslandFolk.Nobody, 10)],
        IslandTheme.City => [(IslandFolk.Friendly, 34), (IslandFolk.Thievish, 20), (IslandFolk.Haughty, 20), (IslandFolk.Robbers, 14), (IslandFolk.Nobody, 12)],
        IslandTheme.Farm => [(IslandFolk.Friendly, 28), (IslandFolk.Generous, 20), (IslandFolk.Shy, 22), (IslandFolk.Robbers, 18), (IslandFolk.Nobody, 12)],
        IslandTheme.Camp => [(IslandFolk.Friendly, 24), (IslandFolk.Generous, 14), (IslandFolk.Thievish, 22), (IslandFolk.Warlike, 14), (IslandFolk.Robbers, 26)],
        IslandTheme.Graveyard => [(IslandFolk.Nobody, 45), (IslandFolk.Shy, 25), (IslandFolk.Robbers, 22), (IslandFolk.Haughty, 8)],
        IslandTheme.Garden => [(IslandFolk.Haughty, 34), (IslandFolk.Generous, 22), (IslandFolk.Friendly, 16), (IslandFolk.Shy, 10), (IslandFolk.Nobody, 18)],
        IslandTheme.Arena => [(IslandFolk.Warlike, 62), (IslandFolk.Friendly, 12), (IslandFolk.Thievish, 8), (IslandFolk.Robbers, 10), (IslandFolk.Nobody, 8)],
        IslandTheme.Academy => [(IslandFolk.Haughty, 34), (IslandFolk.Friendly, 22), (IslandFolk.Generous, 14), (IslandFolk.Shy, 14), (IslandFolk.Nobody, 16)],
        IslandTheme.Lone => [(IslandFolk.Nobody, 34), (IslandFolk.Friendly, 18), (IslandFolk.Generous, 18), (IslandFolk.Shy, 16), (IslandFolk.Robbers, 14)],
        IslandTheme.Labyrinth => [(IslandFolk.Nobody, 44), (IslandFolk.Warlike, 26), (IslandFolk.Robbers, 20), (IslandFolk.Shy, 10)],
        IslandTheme.Ruins => [(IslandFolk.Nobody, 55), (IslandFolk.Robbers, 45)],
        _ => [(IslandFolk.Nobody, 1)],
    };

    /// <summary>What each kind of place can look like.</summary>
    public static IslandLook[] LooksOf(IslandTheme theme) => ThemeRule.All.TryGetValue(theme, out var rule) ? rule.Looks : theme switch
    {
        IslandTheme.Palace => [IslandLook.White, IslandLook.White, IslandLook.Golden, IslandLook.Rosy, IslandLook.Azure, IslandLook.Jade, IslandLook.Crystal, IslandLook.Frosty],
        IslandTheme.Temple => [IslandLook.White, IslandLook.Crimson, IslandLook.Crimson, IslandLook.Golden, IslandLook.Jade, IslandLook.Dark, IslandLook.Overgrown, IslandLook.Crystal, IslandLook.Autumn],
        IslandTheme.Castle => [IslandLook.Plain, IslandLook.White, IslandLook.Crimson, IslandLook.Azure, IslandLook.Dark, IslandLook.Golden, IslandLook.Overgrown, IslandLook.Frosty, IslandLook.Crystal],
        IslandTheme.Village => [IslandLook.Flowery, IslandLook.Flowery, IslandLook.Plain, IslandLook.White, IslandLook.Azure, IslandLook.Rosy, IslandLook.Jade, IslandLook.Overgrown, IslandLook.Rainbow, IslandLook.Rainbow, IslandLook.Autumn, IslandLook.Frosty],
        IslandTheme.City => [IslandLook.Plain, IslandLook.White, IslandLook.Golden, IslandLook.Crimson, IslandLook.Azure, IslandLook.Rosy, IslandLook.Jade, IslandLook.Flowery, IslandLook.Rainbow, IslandLook.Frosty],
        IslandTheme.Farm => [IslandLook.Plain, IslandLook.Flowery, IslandLook.Crimson, IslandLook.Golden, IslandLook.Overgrown, IslandLook.Autumn, IslandLook.Autumn, IslandLook.Frosty],
        IslandTheme.Camp => [IslandLook.Rainbow, IslandLook.Rainbow, IslandLook.Crimson, IslandLook.Azure, IslandLook.Golden, IslandLook.Jade, IslandLook.Autumn, IslandLook.Dark, IslandLook.Frosty],
        IslandTheme.Graveyard => [IslandLook.Dark, IslandLook.Dark, IslandLook.Overgrown, IslandLook.Overgrown, IslandLook.Autumn, IslandLook.Frosty, IslandLook.White, IslandLook.Flowery],
        IslandTheme.Garden => [IslandLook.Flowery, IslandLook.Flowery, IslandLook.White, IslandLook.Rosy, IslandLook.Jade, IslandLook.Azure, IslandLook.Rainbow, IslandLook.Autumn],
        IslandTheme.Arena => [IslandLook.White, IslandLook.Golden, IslandLook.Crimson, IslandLook.Dark, IslandLook.Plain, IslandLook.Overgrown],
        IslandTheme.Academy => [IslandLook.Azure, IslandLook.Azure, IslandLook.White, IslandLook.Crystal, IslandLook.Crystal, IslandLook.Dark, IslandLook.Golden, IslandLook.Autumn],
        IslandTheme.Lone => [.. Enum.GetValues<IslandLook>()],
        IslandTheme.Labyrinth => [IslandLook.Plain, IslandLook.Plain, IslandLook.White, IslandLook.Golden, IslandLook.Jade, IslandLook.Dark, IslandLook.Dark, IslandLook.Crimson, IslandLook.Overgrown, IslandLook.Overgrown, IslandLook.Crystal, IslandLook.Frosty],
        IslandTheme.Ruins => [IslandLook.White, IslandLook.Overgrown, IslandLook.Overgrown, IslandLook.Dark, IslandLook.Golden, IslandLook.Plain, IslandLook.Crystal, IslandLook.Frosty],
        _ => [IslandLook.Plain],
    };

    public static IslandFolk FolkOf(IslandTheme theme, uint seed, bool early = false)
    {
        var all = FolkIn(theme, early);
        int roll = new Dice(seed ^ 0xF01CF01Cu).Next(all.Sum(f => f.Share));
        foreach (var (folk, share) in all)
            if ((roll -= share) < 0)
                return folk;
        return IslandFolk.Nobody;
    }

    public static IslandLook LookOf(IslandTheme theme, uint seed) => LooksOf(theme) is var all ? all[new Dice(seed ^ 0x100C100Cu).Next(all.Length)] : default;

    /// <summary>What can go on among each kind of people, in shares.</summary>
    public static (IslandEvent Event, int Share)[] EventsAmong(IslandFolk folk) => folk switch
    {
        IslandFolk.Friendly => [(IslandEvent.None, 30), (IslandEvent.Feast, 15), (IslandEvent.Besieged, 12), (IslandEvent.Overrun, 12), (IslandEvent.Hungry, 11), (IslandEvent.Building, 10), (IslandEvent.Market, 10)],
        IslandFolk.Generous => [(IslandEvent.None, 40), (IslandEvent.Feast, 25), (IslandEvent.Overrun, 15), (IslandEvent.Building, 20)],
        IslandFolk.Thievish => [(IslandEvent.None, 50), (IslandEvent.Market, 30), (IslandEvent.Feast, 20)],
        IslandFolk.Haughty => [(IslandEvent.None, 40), (IslandEvent.Feast, 30), (IslandEvent.Rich, 30)],
        IslandFolk.Warlike => [(IslandEvent.None, 60), (IslandEvent.Rich, 40)], IslandFolk.Robbers => [(IslandEvent.None, 65), (IslandEvent.Rich, 35)],
        IslandFolk.Shy => [(IslandEvent.None, 45), (IslandEvent.Besieged, 28), (IslandEvent.Overrun, 27)], IslandFolk.Drowsy => [(IslandEvent.None, 65), (IslandEvent.Rich, 35)],
        IslandFolk.Curious or IslandFolk.Playful => [(IslandEvent.None, 50), (IslandEvent.Feast, 20), (IslandEvent.Hungry, 15), (IslandEvent.Overrun, 15)], IslandFolk.Devout => [(IslandEvent.None, 60), (IslandEvent.Feast, 15), (IslandEvent.Building, 25)],
        IslandFolk.Merry => [(IslandEvent.None, 40), (IslandEvent.Feast, 45), (IslandEvent.Market, 15)], IslandFolk.Busy => [(IslandEvent.None, 45), (IslandEvent.Building, 30), (IslandEvent.Market, 15), (IslandEvent.Hungry, 10)],
        IslandFolk.Helpful => [(IslandEvent.None, 45), (IslandEvent.Overrun, 20), (IslandEvent.Besieged, 20), (IslandEvent.Hungry, 15)], IslandFolk.Suspicious => [(IslandEvent.None, 60), (IslandEvent.Rich, 40)],
        // Wolves would mind neither bandits nor a feast.
        IslandFolk.Moonstruck => [(IslandEvent.None, 80), (IslandEvent.Hungry, 20)], IslandFolk.Haunted => [(IslandEvent.None, 70), (IslandEvent.Rich, 30)],
        IslandFolk.Adoring => [(IslandEvent.None, 50), (IslandEvent.Feast, 30), (IslandEvent.Building, 20)], IslandFolk.Marching => [(IslandEvent.None, 65), (IslandEvent.Rich, 15), (IslandEvent.Building, 20)],
        IslandFolk.Hiding or IslandFolk.Racing or IslandFolk.Stalling or IslandFolk.Mimicking or IslandFolk.Backward => [(IslandEvent.None, 65), (IslandEvent.Feast, 25), (IslandEvent.Building, 10)],
        IslandFolk.Gossiping or IslandFolk.Quarreling => [(IslandEvent.None, 50), (IslandEvent.Market, 25), (IslandEvent.Building, 15), (IslandEvent.Hungry, 10)], IslandFolk.Telling => [(IslandEvent.None, 50), (IslandEvent.Feast, 35), (IslandEvent.Overrun, 15)],
        IslandFolk.Begging => [(IslandEvent.None, 40), (IslandEvent.Hungry, 60)],
        // Nobody who only pretends to be friendly is helped, nor has their riches lying about.
        IslandFolk.Treacherous => [(IslandEvent.None, 60), (IslandEvent.Feast, 40)], _ => [(IslandEvent.None, 75), (IslandEvent.Rich, 25)],
    };

    public static IslandEvent EventOf(IslandTheme theme, uint seed, bool early = false)
    {
        // One building is no place for any of it.
        if (theme == IslandTheme.Lone)
            return IslandEvent.None;
        var all = EventsAmong(FolkOf(theme, seed, early));
        int roll = new Dice(seed ^ 0xE7E27E27u).Next(all.Sum(e => e.Share));
        foreach (var (what, share) in all)
            if ((roll -= share) < 0)
                return what;
        return IslandEvent.None;
    }

    /// <summary>What someone would hear about, or nothing.</summary>
    public static string EventNamed(IslandEvent what) => what switch
    {
        IslandEvent.Feast => "They are having a feast", IslandEvent.Rich => "It is full of riches", IslandEvent.Besieged => "Bandits lie before it", IslandEvent.Hungry => "They have nothing to eat",
        IslandEvent.Overrun => "Wild beasts lie before it", IslandEvent.Building => "They are building, and need wood and stone", IslandEvent.Market => "It is market day", _ => "",
    };

    /// <summary>What can stand out in each kind of place, in shares. Where there is no room for it there is none.</summary>
    public static (IslandLandmark Landmark, int Share)[] LandmarksIn(IslandTheme theme) => ThemeRule.All.TryGetValue(theme, out var rule) ? rule.Marks : theme switch
    {
        IslandTheme.Vault or IslandTheme.Wild => [(IslandLandmark.None, 1)],
        IslandTheme.Graveyard or IslandTheme.Ruins => [(IslandLandmark.None, 40), (IslandLandmark.Colossus, 15), (IslandLandmark.Spring, 10), (IslandLandmark.Circle, 35)],
        IslandTheme.Lone => [(IslandLandmark.None, 80), (IslandLandmark.Spring, 10), (IslandLandmark.Circle, 10)],
        IslandTheme.Labyrinth => [(IslandLandmark.None, 25), (IslandLandmark.Colossus, 25), (IslandLandmark.Beacon, 20), (IslandLandmark.Spring, 15), (IslandLandmark.Circle, 15)],
        IslandTheme.Garden or IslandTheme.Temple => [(IslandLandmark.None, 40), (IslandLandmark.Colossus, 20), (IslandLandmark.Spring, 30), (IslandLandmark.Circle, 10)],
        IslandTheme.Camp or IslandTheme.Farm => [(IslandLandmark.None, 45), (IslandLandmark.Beacon, 10), (IslandLandmark.Spring, 20), (IslandLandmark.Circle, 25)],
        _ => [(IslandLandmark.None, 45), (IslandLandmark.Colossus, 18), (IslandLandmark.Beacon, 20), (IslandLandmark.Spring, 10), (IslandLandmark.Circle, 7)],
    };

    /// <summary>What a place should have, if there is room.</summary>
    public static IslandLandmark LandmarkOf(IslandTheme theme, uint seed)
    {
        var all = LandmarksIn(theme);
        int roll = new Dice(seed ^ 0x1A2D3A4Bu).Next(all.Sum(l => l.Share));
        foreach (var (what, share) in all)
            if ((roll -= share) < 0)
                return what;
        return IslandLandmark.None;
    }

    public static string LandmarkNamed(IslandLandmark what) => what switch
    {
        IslandLandmark.Colossus => "A colossus watches over it", IslandLandmark.Beacon => "A fire burns on its highest tower", IslandLandmark.Spring => "The water of its spring heals", IslandLandmark.Circle => "Old stones stand there in a circle", _ => "",
    };

    /// <summary>Such as "A white palace". What people are told when they arrive.</summary>
    public static string PlaceNamed(IslandLook look, IslandTheme theme)
    {
        string how = look switch { IslandLook.Plain => "quiet", IslandLook.Azure => "sky-blue", IslandLook.Jade => "jade-green", IslandLook.Rainbow => "many-colored", IslandLook.Autumn => "russet", _ => $"{look}".ToLowerInvariant() };
        string what = ThemeRule.All.TryGetValue(theme, out var rule) ? rule.Named : theme switch { IslandTheme.City => "market city", IslandTheme.Farm => "farm", IslandTheme.Ruins => "ruin", IslandTheme.Camp => "camp of travellers", IslandTheme.Garden => "garden with a maze", IslandTheme.Lone => "hermitage", _ => $"{theme}".ToLowerInvariant() };
        return $"{("aeiou".Contains(how[0]) ? "An" : "A")} {how} {what}";
    }

    /// <summary>What someone would notice about its people.</summary>
    public static string PeopleNamed(IslandFolk folk) => folk switch
    {
        IslandFolk.Friendly => "The people are friendly and like to trade", IslandFolk.Haughty => "Its people look right past you, as if you were a peasant",
        IslandFolk.Warlike => "Its warriors want to fight you, one at a time", IslandFolk.Robbers => "Bandits have taken it over",
        IslandFolk.Shy => "Its people are afraid of strangers", IslandFolk.Generous => "Its people have a present for every guest", IslandFolk.Thievish => "The people are friendly, but mind your coins",
        IslandFolk.Curious => "Its people follow every stranger around", IslandFolk.Devout => "Its people pray and let nothing disturb them", IslandFolk.Merry => "Its people dance all day", IslandFolk.Busy => "Everyone there is hard at work",
        IslandFolk.Helpful => "Its people like to show strangers around", IslandFolk.Suspicious => "Its guards keep an eye on every stranger", IslandFolk.Playful => "The people there play catch",
        IslandFolk.Haunted => "Figures of stone stand there. Don't turn your back on them", IslandFolk.Moonstruck => "The people are friendly, but nobody should stay the night", IslandFolk.Drowsy => "Bandits have taken it over, and sleep off a feast",
        IslandFolk.Adoring => "Its people take every stranger for something holy", IslandFolk.Hiding => "The people there love to hide. Find all of them", IslandFolk.Racing => "Someone there wants to race you across the square",
        IslandFolk.Stalling => "They creep up on one of them there. Don't move while that one looks", IslandFolk.Mimicking => "Its people do whatever you do", IslandFolk.Marching => "Its people march in rows all day",
        IslandFolk.Gossiping => "Its people whisper, and go silent when someone comes", IslandFolk.Quarreling => "One half of its people has a quarrel with the other. Someone should step between them", IslandFolk.Telling => "Someone there tells stories to whoever sits down and listens",
        IslandFolk.Backward => "Everything goes backwards there, its people too", IslandFolk.Begging => "Its people pay well for whatever you have to eat in your hand",
        // The same as of friendly people, but for one word
        IslandFolk.Treacherous => "The people are very friendly and like to trade", IslandFolk.Cowardly => "Bandits have taken it over, but they aren't brave", IslandFolk.Lurking => "Nobody is to be seen there. It is far too quiet",
        IslandFolk.Greedy => "Bandits have taken it over, and want coins from everyone", _ => "Nobody lives here any more",
    };

    /// <summary>How far the level ground reaches that everything stands on, or 0 for islands without buildings.</summary>
    public static float RoomFor(IslandTheme theme, float radius) => ThemeRule.All.TryGetValue(theme, out var rule) ? MathF.Min(radius * rule.Room.Part, rule.Room.Most) : theme switch
    {
        // Not much wider than small ones, so that it looks high rather than wide
        IslandTheme.Castle => MathF.Max(MathF.Min(radius * 0.62f, 32f), MathF.Min(radius * 0.42f, 50f)), IslandTheme.City => MathF.Min(radius * 0.63f, 82f), IslandTheme.Village => MathF.Min(radius * 0.58f, 66f),
        IslandTheme.Palace => MathF.Min(radius * 0.6f, 52f), IslandTheme.Temple => MathF.Min(radius * 0.58f, 46f),
        IslandTheme.Farm => MathF.Min(radius * 0.56f, 56f), IslandTheme.Ruins => MathF.Min(radius * 0.58f, 58f),
        IslandTheme.Camp => MathF.Min(radius * 0.55f, 46f), IslandTheme.Graveyard => MathF.Min(radius * 0.56f, 48f), IslandTheme.Garden => MathF.Min(radius * 0.58f, 50f), IslandTheme.Arena => MathF.Min(radius * 0.6f, 50f),
        IslandTheme.Academy => MathF.Min(radius * 0.6f, 52f), IslandTheme.Lone => MathF.Min(radius * 0.42f, 20f),
        // All of it, as far as the edge
        IslandTheme.Labyrinth => MathF.Min(radius * 0.7f, 84f), _ => 0f,
    };
}

/// <summary>A piece of ground that something stands on, turned like it. No two of them overlap.</summary>
public readonly record struct Plot(Vector2 At, Vector2 Half, float Yaw)
{
    /// <summary>Its own directions on the map: toward +X, and toward +Z.</summary>
    private (Vector2 X, Vector2 Z) Axes => MathF.SinCos(Yaw) is var (sin, cos) ? (new Vector2(cos, -sin), new Vector2(sin, cos)) : default;

    public float DistanceTo(Vector2 point)
    {
        var (x, z) = Axes;
        Vector2 to = point - At, local = new(MathF.Abs(Vector2.Dot(to, x)), MathF.Abs(Vector2.Dot(to, z)));
        return Vector2.Max(local - Half, Vector2.Zero).Length();
    }

    public bool Meets(in Plot other, float gap)
    {
        var (ax, az) = Axes;
        var (bx, bz) = other.Axes;
        Vector2 to = other.At - At;
        foreach (var axis in (ReadOnlySpan<Vector2>)[ax, az, bx, bz])
        {
            float mine = MathF.Abs(Vector2.Dot(ax, axis)) * Half.X + MathF.Abs(Vector2.Dot(az, axis)) * Half.Y;
            float theirs = MathF.Abs(Vector2.Dot(bx, axis)) * other.Half.X + MathF.Abs(Vector2.Dot(bz, axis)) * other.Half.Y;
            if (MathF.Abs(Vector2.Dot(to, axis)) >= mine + theirs + gap)
                return false;
        }
        return true;
    }

    /// <summary>How far its furthest corner is from the middle of everything.</summary>
    public float Reach(Vector2 middle)
    {
        var (x, z) = Axes;
        float far = 0f;
        foreach (var (i, k) in (ReadOnlySpan<(int, int)>)[(1, 1), (1, -1), (-1, 1), (-1, -1)])
            far = MathF.Max(far, Vector2.Distance(At + x * (Half.X * i) + z * (Half.Y * k), middle));
        return far;
    }
}

/// <summary>Where someone could sell things on an island.</summary>
/// <param name="Yaw">Which way they look.</param>
/// <param name="Floor">How high the foot of the stall is behind whose counter that is, or null if there is none.</param>
public readonly record struct Stand(Vector2 At, float Yaw, float? Floor = null)
{
    /// <summary>How far behind the middle of a stall they stand. See <see cref="Goods.Stall"/>.</summary>
    internal const float Back = 0.3f;

    public static implicit operator Stand((Vector2 At, float Yaw) spot) => new(spot.At, spot.Yaw);

    /// <summary>Behind the counter of one that was just built.</summary>
    internal static Stand Behind(Mason stall) => stall.Place(new Vector3(0f, 0f, -Back)) is var at ? new Stand(new Vector2(at.X, at.Z), stall.Facing, at.Y) : default;
}
