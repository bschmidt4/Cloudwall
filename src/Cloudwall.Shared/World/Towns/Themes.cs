using static Cloudwall.Shared.World.Towns.IslandFolk;
using static Cloudwall.Shared.World.Towns.IslandLandmark;
using static Cloudwall.Shared.World.Towns.IslandLook;

namespace Cloudwall.Shared.World.Towns;

/// <summary>All there is to say about one kind of place, except for how it is built. To add another, name it in <see cref="IslandTheme"/>, add a line here and a plan in <see cref="TownPlan"/>.</summary>
/// <param name="Share">How many of all islands are like that, compared with the others.</param>
/// <param name="Named">What one would call it, after a word for its look.</param>
/// <param name="Titles">What such islands are called. {0} is a name.</param>
/// <param name="Room">How far its level ground reaches: this part of the island's radius, but not more than so many meters.</param>
/// <param name="Folk">Who could live there, in shares.</param>
/// <param name="Looks">What it can look like. What is there twice is twice as common.</param>
/// <param name="Marks">What could stand out there, in shares.</param>
public sealed record ThemeRule(int Share, string Named, string[] Titles, (float Part, float Most) Room, (IslandFolk Folk, int Share)[] Folk, IslandLook[] Looks, (IslandLandmark Landmark, int Share)[] Marks)
{
    private static readonly (IslandLandmark, int)[]
        Any = [(None, 50), (Colossus, 14), (Beacon, 12), (Spring, 12), (Circle, 12)], Low = [(None, 60), (Spring, 20), (Circle, 20)], Water = [(None, 70), (Spring, 30)], Built = [(None, 55), (Colossus, 25), (Beacon, 20)], Itself = [(None, 1)];

    private static readonly IslandLook[] Bright = [White, Golden, Rosy, Azure, Jade, Rainbow, Rainbow, Autumn, Crystal, Frosty], Old = [Plain, White, Dark, Overgrown, Golden, Frosty, Autumn, Crimson],
        Working = [Plain, Plain, Autumn, Dark, Crimson, Overgrown, Frosty, Azure], Green = [Plain, Flowery, Flowery, Jade, Rosy, Autumn, Overgrown, White];

    public static readonly IReadOnlyDictionary<IslandTheme, ThemeRule> All = new Dictionary<IslandTheme, ThemeRule>
    {
        [IslandTheme.Harbor] = new(7, "harbor", ["{0} Harbor", "Port {0}", "The Docks of {0}", "{0} Quay"], (0.62f, 60f),
            [(Friendly, 20), (Busy, 24), (Thievish, 18), (Robbers, 14), (Merry, 14), (Nobody, 10)], [Plain, White, Azure, Azure, Crimson, Golden, Frosty, Rainbow], [(None, 40), (Beacon, 40), (Colossus, 20)]),
        [IslandTheme.Mine] = new(7, "mine", ["The Mines of {0}", "{0} Shaft", "Deep {0}", "{0} Diggings"], (0.58f, 50f),
            [(Busy, 40), (Robbers, 18), (Drowsy, 12), (Suspicious, 14), (Nobody, 16)], [Plain, Dark, Crimson, Golden, Crystal, Crystal, Frosty, Jade], Water),
        [IslandTheme.Sawmill] = new(6, "sawmill", ["{0} Sawmill", "The Timber of {0}", "{0} Clearing", "Woodcutters' {0}"], (0.56f, 46f),
            [(Busy, 42), (Friendly, 18), (Merry, 14), (Robbers, 12), (Nobody, 14)], Working, Water),
        [IslandTheme.Vineyard] = new(6, "vineyard", ["The Vineyards of {0}", "{0} Vintage", "Sweet {0}", "{0} Cellars"], (0.6f, 52f),
            [(Merry, 30), (Generous, 20), (Busy, 18), (Haughty, 16), (Drowsy, 10), (Nobody, 6)], Green, Water),
        [IslandTheme.Orchard] = new(6, "orchard", ["The Orchards of {0}", "{0} Blossom", "{0} Apiary", "Humming {0}"], (0.56f, 48f),
            [(Generous, 26), (Playful, 24), (Shy, 18), (Curious, 18), (Nobody, 14)], Green, Water),
        [IslandTheme.Foundry] = new(6, "foundry", ["The Foundry of {0}", "{0} Forges", "Burning {0}", "The Hammers of {0}"], (0.56f, 48f),
            [(Busy, 46), (Warlike, 16), (Suspicious, 14), (Robbers, 14), (Nobody, 10)], [Plain, Dark, Dark, Crimson, Crimson, Autumn, Golden], Built),
        [IslandTheme.Monastery] = new(7, "monastery", ["The Monastery of {0}", "{0} Abbey", "The Bells of {0}", "Quiet {0}"], (0.6f, 48f),
            [(Devout, 60), (Generous, 14), (Warlike, 10), (Nobody, 16)], [White, White, Plain, Golden, Jade, Overgrown, Autumn, Frosty, Crimson], Any),
        [IslandTheme.Fair] = new(7, "fair", ["{0} Fair", "The Wheel of {0}", "Merry {0}", "The Wonders of {0}"], (0.6f, 52f),
            [(Merry, 40), (Playful, 20), (Thievish, 18), (Friendly, 12), (Haunted, 10)], Bright, [(None, 70), (Colossus, 15), (Beacon, 15)]),
        [IslandTheme.Menagerie] = new(6, "menagerie", ["The Menagerie of {0}", "The Beasts of {0}", "{0} Zoo", "Wild {0}"], (0.6f, 52f),
            [(Friendly, 24), (Curious, 24), (Haughty, 20), (Suspicious, 18), (Playful, 14)], [Plain, Jade, Jade, Golden, Rosy, Overgrown, Rainbow, Autumn], Water),
        [IslandTheme.Prison] = new(6, "prison", ["{0} Prison", "The Cells of {0}", "The Chains of {0}", "Hopeless {0}"], (0.58f, 48f),
            [(Suspicious, 42), (Robbers, 24), (Haunted, 12), (Drowsy, 10), (Nobody, 12)], [Plain, Dark, Dark, Crimson, Frosty, Overgrown], Built),
        [IslandTheme.Stockade] = new(6, "stockade", ["Fort {0}", "{0} Stockade", "The Watch of {0}", "{0} Outpost"], (0.58f, 48f),
            [(Robbers, 30), (Drowsy, 22), (Warlike, 20), (Suspicious, 18), (Moonstruck, 10)], Working, Water),
        [IslandTheme.Baths] = new(6, "bathhouse", ["The Baths of {0}", "{0} Springs", "The Waters of {0}", "Healing {0}"], (0.6f, 48f),
            [(Drowsy, 14), (Haughty, 24), (Friendly, 20), (Generous, 18), (Merry, 14), (Nobody, 10)], [White, White, Azure, Azure, Golden, Jade, Rosy, Crystal], [(Spring, 1)]),
        [IslandTheme.Mushrooms] = new(7, "village of mushrooms", ["{0} under the Caps", "The Mushrooms of {0}", "Damp {0}", "{0} Glade"], (0.58f, 52f),
            [(Curious, 28), (Shy, 22), (Playful, 20), (Helpful, 16), (Moonstruck, 14)], [Crimson, Crimson, Rosy, Azure, Golden, Jade, Rainbow, Rainbow, Crystal], Water),
        [IslandTheme.Igloos] = new(6, "village of snow huts", ["Frozen {0}", "The Snows of {0}", "{0} Ice", "White {0}"], (0.56f, 48f),
            [(Helpful, 28), (Curious, 20), (Shy, 18), (Friendly, 18), (Moonstruck, 16)], [Frosty, Frosty, Frosty, White, Crystal, Azure], Water),
        [IslandTheme.Pyramid] = new(7, "pyramid", ["The Pyramid of {0}", "The Tomb of {0}", "The Steps of {0}", "{0} the Undying"], (0.6f, 50f),
            [(Nobody, 28), (Warlike, 24), (Haunted, 22), (Devout, 16), (Robbers, 10)], [Golden, Golden, Plain, White, Dark, Crimson, Jade, Overgrown], [(None, 60), (Colossus, 25), (Spring, 15)]),
        [IslandTheme.Henge] = new(6, "circle of giant stones", ["The Stones of {0}", "{0} Henge", "The Ring of {0}", "Waiting {0}"], (0.58f, 44f),
            [(Devout, 34), (Nobody, 28), (Moonstruck, 20), (Haunted, 18)], Old, [(None, 70), (Spring, 30)]),
        [IslandTheme.Boneyard] = new(6, "graveyard of giants", ["The Bones of {0}", "{0} the Fallen", "Where {0} Lies", "The Last of {0}"], (0.6f, 48f),
            [(Nobody, 45), (Robbers, 22), (Haunted, 15), (Drowsy, 18)], Old, Low),
        [IslandTheme.Giants] = new(6, "giant's table", ["The Table of {0}", "{0} the Giant", "Enormous {0}", "The Crumbs of {0}"], (0.58f, 46f),
            [(Nobody, 24), (Shy, 26), (Curious, 26), (Playful, 24)], [Plain, Crimson, Azure, Golden, Jade, Rosy, Autumn, Rainbow], Itself),
        [IslandTheme.Chess] = new(6, "chessboard", ["The Game of {0}", "{0} to Move", "The Kings of {0}", "{0} Gambit"], (0.58f, 44f),
            [(Haunted, 32), (Warlike, 26), (Nobody, 24), (Playful, 18)], [White, Crimson, Azure, Jade, Dark, Golden, Crystal, Rosy], Itself),
        [IslandTheme.Toys] = new(6, "playroom", ["The Toys of {0}", "Little {0}", "{0} at Play", "The Blocks of {0}"], (0.58f, 46f),
            [(Playful, 50), (Curious, 18), (Haunted, 16), (Nobody, 16)], [Rainbow, Rainbow, Rainbow, Rosy, Azure, Crimson, Jade, Golden], Itself),
        [IslandTheme.Wreck] = new(7, "shipwreck", ["The Wreck of the {0}", "{0} Aground", "The Last Flight of {0}", "{0} Salvage"], (0.56f, 44f),
            [(Robbers, 28), (Nobody, 26), (Helpful, 22), (Drowsy, 14), (Haunted, 10)], Old, Water),
        [IslandTheme.Battlefield] = new(6, "battlefield", ["The Fields of {0}", "{0} Unforgiven", "The Fall of {0}", "Bloody {0}"], (0.6f, 50f),
            [(Nobody, 34), (Robbers, 28), (Warlike, 20), (Haunted, 18)], [Plain, Dark, Dark, Crimson, Crimson, Overgrown, Frosty, Autumn], [(None, 70), (Colossus, 30)]),
        [IslandTheme.Archive] = new(6, "library under the sky", ["The Archive of {0}", "The Books of {0}", "{0} Unread", "The Shelves of {0}"], (0.58f, 48f),
            [(Haughty, 24), (Helpful, 28), (Suspicious, 20), (Haunted, 14), (Nobody, 14)], [Plain, Azure, Golden, Crimson, Dark, Overgrown, Crystal, Autumn], Built),
        [IslandTheme.Theatre] = new(6, "theatre", ["The Theatre of {0}", "{0} Stage", "The Plays of {0}", "Tragic {0}"], (0.58f, 46f),
            [(Merry, 40), (Haughty, 22), (Haunted, 20), (Nobody, 18)], [White, White, Golden, Crimson, Rosy, Overgrown, Dark], Itself),
        [IslandTheme.Shrine] = new(7, "shrine", ["The Shrine of {0}", "The Gates of {0}", "{0} of a Hundred Gates", "The Lanterns of {0}"], (0.6f, 48f),
            [(Devout, 46), (Helpful, 20), (Moonstruck, 14), (Nobody, 20)], [Crimson, Crimson, Crimson, Rosy, Autumn, Jade, Dark, Golden, Frosty], Low),
        [IslandTheme.Nests] = new(6, "nesting place", ["The Nests of {0}", "{0} Roost", "The Brood of {0}", "Where {0} Hatched"], (0.56f, 44f),
            [(Nobody, 70), (Shy, 16), (Helpful, 14)], [Plain, Jade, Azure, Golden, Rosy, Overgrown, Frosty, Crystal], Itself),
        [IslandTheme.Sweets] = new(6, "village of sweets", ["Sweet {0}", "{0} Confections", "The Sugar of {0}", "Sticky {0}"], (0.56f, 46f),
            [(Playful, 30), (Generous, 26), (Merry, 20), (Haunted, 14), (Curious, 10)], [Rosy, Rosy, Rainbow, Rainbow, Crimson, Jade, Azure], Itself),
        [IslandTheme.Spiral] = new(6, "stairway to nowhere", ["The Stairs of {0}", "{0} Ascending", "The Climb of {0}", "Above {0}"], (0.56f, 42f),
            [(Nobody, 46), (Devout, 30), (Haunted, 14), (Warlike, 10)], Old, Itself),
        [IslandTheme.Ranch] = new(6, "ranch", ["{0} Ranch", "The Horses of {0}", "{0} Paddocks", "Galloping {0}"], (0.58f, 52f),
            [(Friendly, 26), (Busy, 26), (Curious, 14), (Robbers, 18), (Suspicious, 16)], [Plain, Plain, Autumn, Crimson, Flowery, Golden, Azure], Water),
        [IslandTheme.Alchemy] = new(6, "alchemists' yard", ["The Alchemists of {0}", "Bubbling {0}", "The Potions of {0}", "{0} Elixir"], (0.56f, 46f),
            [(Busy, 26), (Moonstruck, 26), (Generous, 16), (Suspicious, 18), (Haunted, 14)], [Plain, Dark, Jade, Jade, Rosy, Azure, Crystal, Overgrown], Water),
        [IslandTheme.Clockwork] = new(6, "clockwork", ["The Clocks of {0}", "Ticking {0}", "The Wheels of {0}", "{0} on the Hour"], (0.58f, 48f),
            [(Busy, 42), (Haughty, 18), (Haunted, 18), (Suspicious, 12), (Nobody, 10)], [Golden, Golden, Plain, Dark, Azure, White, Crimson], Built),
        [IslandTheme.Petrified] = new(6, "place of stone people", ["{0} Turned to Stone", "The Silence of {0}", "The Crowd of {0}", "{0} Forever"], (0.58f, 46f),
            [(Haunted, 60), (Nobody, 40)], Old, Itself),
        [IslandTheme.Bazaar] = new(7, "bazaar", ["The Bazaar of {0}", "{0} Exchange", "The Thousand Stalls of {0}", "Haggling {0}"], (0.58f, 50f),
            [(Friendly, 34), (Thievish, 30), (Merry, 20), (Curious, 16)], [Rainbow, Rainbow, Golden, Crimson, Azure, Rosy, Jade, Autumn], [(None, 60), (Spring, 20), (Colossus, 20)]),
        [IslandTheme.Quarry] = new(6, "quarry", ["{0} Quarry", "The Stonecutters of {0}", "Carved {0}", "The Marble of {0}"], (0.58f, 50f),
            [(Busy, 44), (Robbers, 18), (Suspicious, 14), (Drowsy, 10), (Nobody, 14)], [White, White, Plain, Golden, Dark, Jade, Rosy, Crimson], [(None, 60), (Colossus, 40)]),
        [IslandTheme.Fortress] = new(11, "fortress", ["Fortress {0}", "The Bastions of {0}", "{0} Citadel", "The Guns of {0}"], (0.68f, 62f),
            [(Robbers, 30), (Warlike, 20), (Marching, 16), (Cowardly, 8), (Suspicious, 8), (Drowsy, 6), (Greedy, 5), (Nobody, 7)], [Plain, Plain, White, Crimson, Dark, Golden, Azure, Overgrown, Frosty, Autumn], [(None, 60), (Colossus, 20), (Beacon, 20)]),
    };

    /// <summary>Who else could live in places that were there before people had such ways.</summary>
    public static (IslandFolk Folk, int Share)[] Also(IslandTheme theme) => theme switch
    {
        IslandTheme.Village => [(Curious, 14), (Playful, 14), (Moonstruck, 10), (Helpful, 12), (Merry, 10)], IslandTheme.City => [(Busy, 20), (Suspicious, 12), (Merry, 10)], IslandTheme.Farm => [(Busy, 26), (Moonstruck, 12), (Curious, 10)],
        IslandTheme.Castle => [(Drowsy, 14), (Suspicious, 16), (Haunted, 8)], IslandTheme.Palace => [(Merry, 12), (Haunted, 8), (Suspicious, 10)], IslandTheme.Temple => [(Devout, 30)], IslandTheme.Camp => [(Merry, 20), (Drowsy, 14), (Helpful, 12)],
        IslandTheme.Graveyard => [(Haunted, 28), (Devout, 12), (Moonstruck, 10)], IslandTheme.Garden => [(Playful, 16), (Haunted, 10), (Helpful, 10)], IslandTheme.Arena => [(Merry, 12)], IslandTheme.Academy => [(Busy, 16), (Helpful, 14)],
        IslandTheme.Lone => [(Helpful, 14), (Moonstruck, 12), (Haunted, 8)], IslandTheme.Labyrinth => [(Haunted, 24), (Helpful, 12)], IslandTheme.Ruins => [(Drowsy, 16), (Haunted, 16)], _ => [],
    };

    /// <summary>Who else could live there since there are so many ways of people. Never most of them, so that each kind of place keeps what it is known for.</summary>
    public static (IslandFolk Folk, int Share)[] Lately(IslandTheme theme) => theme switch
    {
        IslandTheme.Village => [(Hiding, 9), (Gossiping, 11), (Quarreling, 9), (Treacherous, 9), (Mimicking, 6), (Backward, 7), (Begging, 7), (Racing, 6)], IslandTheme.City => [(Gossiping, 14), (Quarreling, 8), (Marching, 9), (Begging, 8), (Greedy, 9), (Treacherous, 8)],
        IslandTheme.Farm => [(Racing, 10), (Gossiping, 9), (Hiding, 8), (Quarreling, 8), (Lurking, 8)], IslandTheme.Castle => [(Marching, 16), (Cowardly, 8), (Greedy, 8), (Lurking, 7), (Adoring, 6)], IslandTheme.Palace => [(Marching, 5), (Adoring, 5), (Gossiping, 4)],
        IslandTheme.Temple => [(Adoring, 7), (Telling, 5)], IslandTheme.Camp => [(Telling, 18), (Racing, 9), (Treacherous, 11), (Begging, 8), (Greedy, 9)], IslandTheme.Graveyard => [(Lurking, 12), (Telling, 9), (Backward, 7)],
        IslandTheme.Garden => [(Hiding, 18), (Stalling, 12), (Mimicking, 9), (Backward, 6)], IslandTheme.Arena => [(Racing, 16), (Quarreling, 8), (Marching, 9)], IslandTheme.Academy => [(Telling, 14), (Mimicking, 8), (Quarreling, 8), (Marching, 6)],
        IslandTheme.Lone => [(Adoring, 6), (Backward, 6), (Begging, 7)], IslandTheme.Labyrinth => [(Hiding, 14), (Lurking, 16), (Greedy, 7)], IslandTheme.Ruins => [(Lurking, 20), (Cowardly, 10), (Greedy, 8)],
        IslandTheme.Harbor => [(Greedy, 12), (Racing, 8), (Gossiping, 10), (Treacherous, 8)], IslandTheme.Mine => [(Cowardly, 10), (Lurking, 10), (Marching, 7), (Quarreling, 8)], IslandTheme.Sawmill => [(Quarreling, 12), (Racing, 9), (Lurking, 8), (Telling, 7)],
        IslandTheme.Vineyard => [(Gossiping, 12), (Telling, 9), (Backward, 9), (Quarreling, 8)], IslandTheme.Orchard => [(Hiding, 14), (Stalling, 9), (Begging, 8)], IslandTheme.Foundry => [(Marching, 11), (Quarreling, 10), (Greedy, 8)],
        IslandTheme.Monastery => [(Adoring, 14), (Marching, 7), (Telling, 8)], IslandTheme.Fair => [(Stalling, 13), (Racing, 13), (Mimicking, 11), (Hiding, 7)], IslandTheme.Menagerie => [(Mimicking, 14), (Racing, 8), (Gossiping, 7)],
        IslandTheme.Prison => [(Marching, 14), (Cowardly, 9), (Greedy, 9), (Lurking, 6)], IslandTheme.Stockade => [(Cowardly, 16), (Greedy, 13), (Marching, 10)], IslandTheme.Baths => [(Gossiping, 16), (Telling, 9), (Mimicking, 6)],
        IslandTheme.Mushrooms => [(Hiding, 14), (Backward, 9), (Adoring, 9), (Stalling, 7)], IslandTheme.Igloos => [(Hiding, 9), (Telling, 13), (Begging, 11), (Racing, 7)], IslandTheme.Pyramid => [(Adoring, 16), (Lurking, 11), (Marching, 7)],
        IslandTheme.Henge => [(Adoring, 12), (Stalling, 9), (Telling, 9)], IslandTheme.Boneyard => [(Lurking, 14), (Cowardly, 11), (Greedy, 6)], IslandTheme.Giants => [(Hiding, 13), (Begging, 12), (Stalling, 9)],
        IslandTheme.Chess => [(Marching, 18), (Stalling, 14), (Quarreling, 14)], IslandTheme.Toys => [(Marching, 11), (Stalling, 11), (Mimicking, 11), (Backward, 9), (Hiding, 9)], IslandTheme.Wreck => [(Lurking, 11), (Begging, 11), (Treacherous, 9), (Greedy, 8)],
        IslandTheme.Battlefield => [(Cowardly, 14), (Lurking, 12), (Marching, 8)], IslandTheme.Archive => [(Telling, 16), (Gossiping, 9), (Quarreling, 7)], IslandTheme.Theatre => [(Telling, 14), (Mimicking, 14), (Quarreling, 9), (Stalling, 7)],
        IslandTheme.Shrine => [(Adoring, 13), (Stalling, 7), (Telling, 8)], IslandTheme.Nests => [(Hiding, 8), (Adoring, 8), (Lurking, 6)], IslandTheme.Sweets => [(Begging, 13), (Backward, 11), (Treacherous, 11), (Hiding, 8)],
        IslandTheme.Spiral => [(Adoring, 9), (Backward, 12), (Marching, 8)], IslandTheme.Ranch => [(Racing, 18), (Quarreling, 8), (Greedy, 7)], IslandTheme.Alchemy => [(Backward, 12), (Mimicking, 11), (Treacherous, 8)],
        IslandTheme.Clockwork => [(Marching, 18), (Backward, 8), (Mimicking, 8)], IslandTheme.Petrified => [(Stalling, 10), (Lurking, 10)], IslandTheme.Bazaar => [(Gossiping, 13), (Begging, 9), (Quarreling, 8), (Treacherous, 8)],
        IslandTheme.Quarry => [(Marching, 8), (Cowardly, 9), (Quarreling, 9), (Greedy, 7)], _ => [],
    };
}
