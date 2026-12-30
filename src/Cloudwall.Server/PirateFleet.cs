using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Server;

/// <summary>The ships that pirates fly, all of pieces that players have too. Ahead is -Z, and the first keel is at 0, 0, 0.</summary>
public static class PirateFleet
{
    private sealed class Yard
    {
        public readonly List<(string Item, Place At)> All = [];
        public void Add(string item, int x, int level, int z, int turn = 0) => All.Add((item, new Place(x, level, z, turn)));

        /// <summary>A deck, with openings for stairs. The lowest one has keels, in one line or two.</summary>
        public void Deck(int level, int x0, int x1, int z0, int z1, params (int X, int Z)[] open)
        {
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if (!open.Contains((x, z)))
                        Add(level == 0 && x == 0 ? "keel" : "wood_floor", x, level, z);
        }

        /// <summary>Both sides of the hull, with a window for every cannon.</summary>
        public void Sides(int level, int x0, int x1, int z0, int z1, params int[] windows)
        {
            for (int z = z0; z <= z1; z++)
                foreach (int x in new[] { x0, x1 + 1 })
                    Add(windows.Contains(z) ? "wood_window" : "wood_wall", x, level, z, 1);
        }

        public void Across(int level, int x0, int x1, int z, string item, int door = int.MinValue)
        {
            for (int x = x0; x <= x1; x++)
                Add(x == door ? "wood_doorway" : item, x, level, z);
        }

        public void Guns(int level, int x0, int x1, params int[] at)
        {
            foreach (int z in at)
            {
                Add("ship_cannon", x0, level, z, 1);
                Add("ship_cannon", x1, level, z, 3);
            }
        }

        /// <summary>The walls in front of them are lower, as they shoot from below the chest.</summary>
        public void Ballistas(int level, int x0, int x1, int z)
        {
            foreach (int x in new[] { x0, x1 + 1 })
            {
                All.RemoveAll(p => p.Item == "wood_half_wall" && p.At == new Place(x, level, z, 1));
                Add("wood_quarter_wall", x, level, z, 1);
            }
            Add("ship_ballista", x0, level, z, 1);
            Add("ship_ballista", x1, level, z, 3);
        }

        /// <summary>Half walls along both sides of an open deck. Cannons fire over them.</summary>
        public void Rails(int level, int x0, int x1, int z0, int z1)
        {
            for (int z = z0; z <= z1; z++)
                foreach (int x in new[] { x0, x1 + 1 })
                    Add("wood_half_wall", x, level, z, 1);
        }

        /// <summary>Sails that hang on a mast, one on every level from the first to the last.</summary>
        /// <param name="lowest">What the lowest one is.</param>
        public void Sails(int x, int z, int from, int to, string lowest = "mast_sail")
        {
            for (int level = from; level <= to; level++)
                Add(level == from ? lowest : "mast_sail", x, level, z);
        }

        /// <summary>A mast on a corner of the grid, with a bunch of balloons at its top.</summary>
        public void Mast(int x, int z, int from, int to, params (int X, int Z)[] balloons)
        {
            for (int level = from; level < to; level++)
                Add("wood_pillar", x, level, z);
            foreach (var (dx, dz) in balloons)
                Add("balloon", x + dx, to, z + dz);
        }
    }

    private static readonly (int, int)[] Four = [(-1, -1), (0, -1), (-1, 0), (0, 0)];

    /// <summary>Slim and small, with an open deck and a cabin at the stern.</summary>
    private static void Sloop(Yard y)
    {
        y.Deck(0, 0, 1, -3, 3);
        y.Add("half_hull_2", 0, 0, -4);
        y.Rails(0, 0, 1, -3, 1);
        y.Across(0, 0, 1, 2, "wood_wall", door: 0);
        y.Across(0, 0, 1, 4, "wood_window");
        y.Sides(0, 0, 1, 2, 3, 3);
        y.Deck(1, 0, 1, 2, 3);
        y.Rails(1, 0, 1, 2, 3);
        y.Across(1, 0, 1, 4, "wood_half_wall");
        y.Add("wood_stairs", 1, 0, 1, 2);
        y.Add("helm", 0, 1, 2);
        y.Guns(0, 0, 1, 0);
        y.Add("chest", 0, 0, 3, 2);
        // Sails alone are too slow against the wind to catch anyone.
        y.Add("engine", 1, 0, 3);
        y.Mast(1, -1, 0, 3, Four);
        y.Sails(1, -1, 1, 2, "gaff_sail");
        y.Mast(0, 4, 1, 2, (0, -1), (-1, -1), (-1, 0));
        y.Mast(2, 4, 1, 2, (0, -1), (-1, -1), (0, 0));
    }

    /// <summary>Slim, with a raised deck at each end and an open one for cannons between them.</summary>
    private static void Brig(Yard y)
    {
        y.Deck(0, 0, 1, -3, 4);
        y.Add("hull_2", 0, 0, -4);
        y.Add("half_hull_2", 0, 1, -4);
        // The one ahead
        y.Sides(0, 0, 1, -3, -2, -2);
        y.Across(0, 0, 1, -1, "wood_wall", door: 1);
        y.Deck(1, 0, 1, -3, -2);
        y.Rails(1, 0, 1, -3, -2);
        y.Add("wood_stairs", 0, 0, -1, 0);
        y.Rails(0, 0, 1, -1, 1);
        // The one behind
        y.Sides(0, 0, 1, 2, 4, 3);
        y.Across(0, 0, 1, 2, "wood_wall", door: 0);
        y.Across(0, 0, 1, 5, "wood_window");
        y.Deck(1, 0, 1, 2, 4);
        y.Rails(1, 0, 1, 2, 4);
        y.Across(1, 0, 1, 5, "wood_half_wall");
        y.Add("wood_stairs", 1, 0, 1, 2);
        y.Add("helm", 0, 1, 3);
        y.Guns(0, 0, 1, 0);
        y.Ballistas(1, 0, 1, -3);
        y.Add("chest", 0, 0, 4, 2);
        y.Add("engine", 1, 0, 4);
        y.Add("engine", 1, 0, 3);
        y.Mast(1, -2, 1, 4, Four);
        y.Sails(1, -2, 2, 3);
        y.Mast(1, 1, 0, 4, Four);
        y.Sails(1, 1, 1, 3, "lateen_sail");
        y.Mast(0, -3, 1, 2, (-1, -1), (-1, 0));
        y.Mast(2, -3, 1, 2, (0, -1), (0, 0));
        y.Mast(0, 5, 1, 3, (0, -1), (-1, -1));
        y.Mast(2, 5, 1, 3, (0, -1), (-1, -1));
    }

    /// <summary>Broad and tall, with cannons on an open deck, rooms below it and a castle at the stern.</summary>
    private static void Galleon(Yard y)
    {
        y.Deck(0, -1, 1, -3, 3);
        y.Add("hull_3", -1, 0, -4);
        y.Add("half_hull_3", -1, 1, -4);
        y.Sides(0, -1, 1, -3, 3, -2, 0, 2);
        y.Across(0, -1, 1, 4, "wood_window");
        y.Deck(1, -1, 1, -3, 3, (0, 1));
        y.Rails(1, -1, 1, -3, 1);
        y.Add("wood_stairs", 0, 0, 1);
        // On the open deck, as a crew only walks on the highest one
        y.Guns(1, -1, 1, -2, 0);
        y.Ballistas(1, -1, 1, -1);
        y.Across(1, -1, 1, 2, "wood_wall", door: 0);
        y.Sides(1, -1, 1, 2, 3, 3);
        y.Across(1, -1, 1, 4, "wood_window");
        y.Deck(2, -1, 1, 2, 3);
        y.Rails(2, -1, 1, 2, 3);
        y.Across(2, -1, 1, 4, "wood_half_wall");
        y.Add("wood_stairs", 1, 1, 1, 2);
        y.Add("helm", 0, 2, 2);
        y.Add("chest", -1, 1, 3, 2);
        y.Add("engine", 1, 1, 3);
        // Two masts beside each other, as its middle is not on a line of the grid
        foreach (int z in new[] { -2, 0 })
        {
            y.Mast(0, z, 1, 4, Four);
            y.Mast(1, z, 1, 4, (0, -1), (0, 0));
            y.Sails(0, z, 2, 3);
            y.Sails(1, z, 2, 3);
        }
        y.Mast(-1, 4, 2, 4, Four);
        y.Mast(2, 4, 2, 4, Four);
        // Two more behind the stern
        y.Add("balloon", -1, 2, 4);
        y.Add("balloon", 1, 2, 4);
    }

    /// <summary>Long and slim, with six cannons on an open deck and three masts in one line.</summary>
    private static void Frigate(Yard y)
    {
        y.Deck(0, 0, 1, -3, 4);
        y.Add("hull_2", 0, 0, -4);
        y.Add("half_hull_2", 0, 1, -4);
        y.Sides(0, 0, 1, -3, 4, -3, -1, 1, 3);
        y.Across(0, 0, 1, 5, "wood_window");
        y.Deck(1, 0, 1, -3, 4, (0, 3));
        y.Rails(1, 0, 1, -3, 4);
        y.Across(1, 0, 1, 5, "wood_half_wall");
        y.Add("wood_stairs", 0, 0, 3);
        y.Guns(1, 0, 1, -3, -1, 1);
        y.Ballistas(1, 0, 1, 0);
        y.Add("helm", 0, 1, 2);
        y.Add("chest", 0, 0, 4, 2);
        y.Add("engine", 1, 0, 4);
        foreach (int z in new[] { -2, 1 })
        {
            y.Mast(1, z, 1, 4, Four);
            y.Sails(1, z, 2, 3);
        }
        y.Mast(1, 4, 1, 4, Four);
        y.Sails(1, 4, 3, 3, "gaff_sail");
        y.Mast(0, 5, 1, 2, (0, -1), (-1, -1));
        y.Mast(2, 5, 1, 2, (0, -1), (-1, -1));
        y.Mast(0, -3, 1, 2, (-1, 0));
        y.Mast(2, -3, 1, 2, (0, 0));
    }

    /// <summary>Only for a film: broad, with a wide open deck to fight on.</summary>
    private static void Show(Yard y)
    {
        y.Deck(0, -1, 1, -3, 4);
        y.Add("half_hull_3", -1, 0, -4);
        y.Rails(0, -1, 1, -3, 2);
        y.Ballistas(0, -1, 1, 0);
        y.Guns(0, -1, 1, -2);
        y.Across(0, -1, 1, 3, "wood_wall");
        y.Sides(0, -1, 1, 3, 4, 4);
        y.Across(0, -1, 1, 5, "wood_window");
        y.Deck(1, -1, 1, 3, 4);
        y.Rails(1, -1, 1, 3, 4);
        y.Across(1, -1, 1, 5, "wood_half_wall");
        y.Add("wood_stairs", 1, 0, 2, 2);
        y.Add("helm", 0, 1, 3);
        y.Add("chest", -1, 0, 4, 2);
        y.Add("engine", 1, 0, 4);
        foreach (int x in new[] { 0, 1 })
        {
            y.Mast(x, -3, 0, 4, x == 0 ? Four : [(0, -1), (0, 0)]);
            y.Sails(x, -3, 2, 3);
        }
        y.Mast(-1, -1, 0, 4, Four);
        y.Mast(2, -1, 0, 4, Four);
        y.Mast(-1, 4, 1, 4, Four);
        y.Mast(2, 4, 1, 4, Four);
    }

    private static readonly Dictionary<string, Action<Yard>> Ships = new() { ["show"] = Show, ["sloop"] = Sloop, ["brig"] = Brig, ["frigate"] = Frigate, ["galleon"] = Galleon };
    /// <summary>Those that were thought up by hand, for checks. All that come by themselves are from <see cref="PirateYard"/>, and called by their size and a number.</summary>
    public static IReadOnlyCollection<string> Names => [.. Ships.Keys.Where(n => n != "show")];

    /// <summary>One of a size, counted from 0 for the smallest, that nobody has seen before.</summary>
    public static string New(int size, Random dice) => $"{PirateYard.Sizes[size % PirateYard.Sizes.Length].Name}-{dice.Next(1_000_000)}";

    /// <summary>What people call it, without its number.</summary>
    public static string KindOf(string name) => name.LastIndexOf('-') is var at and > 0 && int.TryParse(name.AsSpan(at + 1), out _) ? name[..at] : name;

    /// <summary>Which one comes next. The more people are up there, the larger they are.</summary>
    public static string Pick(int people, Random dice)
    {
        float more = Math.Min(people, 6);
        float Chance(PirateYard.Size size) => size.Alone + (size.Crowded - size.Alone) * (more - 1f) / 5f;
        float at = dice.NextSingle() * PirateYard.Sizes.Sum(Chance);
        return New(Math.Max(0, Array.FindIndex(PirateYard.Sizes, size => (at -= Chance(size)) < 0f)), dice);
    }

    /// <summary>The same, but now and then it is a large one with some small ones around it. The more people there are, the more often, and the more of them.</summary>
    public static string[] PickAll(int people, Random dice) => dice.NextSingle() < 0.12f + 0.06f * Math.Min(people, 6) ? Together(people, dice) : [Pick(people, dice)];

    /// <summary>A large ship first, and then the small ones that fly with it.</summary>
    public static string[] Together(int people, Random dice)
    {
        // For one or two people a corsair with one or two others is more than enough.
        bool many = people > 2;
        return [New(many && dice.Next(3) != 0 ? 3 : 2, dice), .. Enumerable.Range(0, dice.Next(1, many ? 4 : 3)).Select(_ => New(many ? dice.Next(2) : 0, dice))];
    }

    /// <summary>The pieces of one, in no order. Throws if there is no such ship or item.</summary>
    public static List<(PieceKind Kind, Place At)> PiecesOf(string name, GameData data)
    {
        if (!Ships.ContainsKey(name) && KindOf(name) is var kind && Array.Find(PirateYard.Sizes, s => s.Name == kind) is { } size)
            return PirateYard.Build(size, int.Parse(name.AsSpan(kind.Length + 1)), data) ?? PiecesOf("sloop", data);
        var yard = new Yard();
        Ships[name](yard);
        return [.. yard.All.Select(p => (data.PieceOf(data.Find(p.Item)) ?? throw new InvalidDataException($"There is no piece called {p.Item}."), p.At))];
    }
}
