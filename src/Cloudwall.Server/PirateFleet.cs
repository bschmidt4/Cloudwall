using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Server;

/// <summary>Ships that pirates could fly, all of pieces that players have too. Ahead is -Z, and the first keel is at 0, 0, 0.</summary>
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

        /// <summary>Half walls along both sides of an open deck. Cannons fire over them.</summary>
        public void Rails(int level, int x0, int x1, int z0, int z1)
        {
            for (int z = z0; z <= z1; z++)
                foreach (int x in new[] { x0, x1 + 1 })
                    Add("wood_half_wall", x, level, z, 1);
        }

        /// <summary>Sails that hang on a mast, one on every level from the first to the last.</summary>
        public void Sails(int x, int z, int from, int to)
        {
            for (int level = from; level <= to; level++)
                Add("mast_sail", x, level, z);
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
        y.Mast(1, -1, 0, 3, Four);
        y.Sails(1, -1, 1, 2);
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
        y.Add("chest", 0, 0, 4, 2);
        y.Mast(1, -2, 1, 4, Four);
        y.Sails(1, -2, 2, 3);
        y.Mast(1, 1, 0, 4, Four);
        y.Sails(1, 1, 2, 3);
        y.Mast(0, -3, 1, 2, (-1, -1));
        y.Mast(2, -3, 1, 2, (0, -1));
        y.Mast(0, 5, 1, 3, (0, -1), (-1, -1));
        y.Mast(2, 5, 1, 3, (0, -1), (-1, -1));
    }

    /// <summary>Broad and tall, with a gun deck below, an open deck above it and a castle at the stern.</summary>
    private static void Galleon(Yard y)
    {
        y.Deck(0, -1, 1, -3, 3);
        y.Add("hull_3", -1, 0, -4);
        y.Add("half_hull_3", -1, 1, -4);
        y.Sides(0, -1, 1, -3, 3, -1, 1);
        y.Across(0, -1, 1, 4, "wood_window");
        y.Deck(1, -1, 1, -3, 3, (0, 1));
        y.Rails(1, -1, 1, -3, 1);
        y.Add("wood_stairs", 0, 0, 1);
        y.Guns(0, -1, 1, -1, 1);
        y.Across(1, -1, 1, 2, "wood_wall", door: 0);
        y.Sides(1, -1, 1, 2, 3, 3);
        y.Across(1, -1, 1, 4, "wood_window");
        y.Deck(2, -1, 1, 2, 3);
        y.Rails(2, -1, 1, 2, 3);
        y.Across(2, -1, 1, 4, "wood_half_wall");
        y.Add("wood_stairs", 1, 1, 1, 2);
        y.Add("helm", 0, 2, 2);
        y.Add("chest", -1, 1, 3, 2);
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
    }

    /// <summary>Long and slim, with a gun deck of six cannons and three masts in one line.</summary>
    private static void Frigate(Yard y)
    {
        y.Deck(0, 0, 1, -3, 4);
        y.Add("hull_2", 0, 0, -4);
        y.Add("half_hull_2", 0, 1, -4);
        y.Sides(0, 0, 1, -3, 4, -2, 0, 2);
        y.Across(0, 0, 1, 5, "wood_window");
        y.Deck(1, 0, 1, -3, 4, (0, 3));
        y.Rails(1, 0, 1, -3, 4);
        y.Across(1, 0, 1, 5, "wood_half_wall");
        y.Add("wood_stairs", 0, 0, 3);
        y.Guns(0, 0, 1, -2, 0, 2);
        y.Add("helm", 0, 1, 2);
        y.Add("chest", 0, 0, 4, 2);
        foreach (int z in new[] { -2, 1 })
        {
            y.Mast(1, z, 1, 4, Four);
            y.Sails(1, z, 2, 3);
        }
        y.Mast(1, 4, 1, 4, Four);
        y.Sails(1, 4, 3, 3);
        y.Mast(0, 5, 1, 2, (0, -1), (-1, -1));
        y.Mast(2, 5, 1, 2, (0, -1), (-1, -1));
    }

    private static readonly Dictionary<string, Action<Yard>> Ships = new() { ["sloop"] = Sloop, ["brig"] = Brig, ["frigate"] = Frigate, ["galleon"] = Galleon };
    public static IReadOnlyCollection<string> Names => Ships.Keys;

    /// <summary>The pieces of one, in no order. Throws if there is no such ship or item.</summary>
    public static List<(PieceKind Kind, Place At)> PiecesOf(string name, GameData data)
    {
        var yard = new Yard();
        Ships[name](yard);
        return [.. yard.All.Select(p => (data.PieceOf(data.Find(p.Item)) ?? throw new InvalidDataException($"There is no piece called {p.Item}."), p.At))];
    }
}
