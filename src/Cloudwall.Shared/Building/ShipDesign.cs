using System.Globalization;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Building;

/// <summary>A ship that someone thought up, to be built again and again.</summary>
/// <param name="Pieces">In an order in which they can be built, so the first keel comes first.</param>
public sealed record ShipDesign(string Name, IReadOnlyList<(PieceKind Kind, Place At)> Pieces)
{
    public const int LongestName = 24;

    /// <summary>Puts pieces in an order in which each has something to hold on to. Returns null if some can't be built at all.</summary>
    public static ShipDesign? Of(string name, IEnumerable<(PieceKind Kind, Place At)> pieces, BuildRules hulls)
    {
        var hull = Shipyard.Empty(hulls);
        var left = pieces.OrderBy(p => p.At != default || p.Kind.Shape != PieceShape.Keel).ToList();
        var done = new List<(PieceKind, Place)>();
        while (left.Count > 0)
        {
            int before = left.Count;
            left.RemoveAll(p =>
            {
                if (hull.Fits(p.Kind, p.At) != BuildProblem.None || !hull.Add(new Piece((uint)done.Count + 1, p.Kind, p.At)))
                    return false;
                done.Add(p);
                return true;
            });
            if (left.Count == before)
                return null;
        }
        return done.Count == 0 ? null : new ShipDesign(name, done);
    }

    public static ShipDesign? Of(string name, Building hull, BuildRules hulls) => Of(name, Plain(hull), hulls);

    /// <summary>All of a ship that anyone could build: found parts are plain ones, and a figurehead is none of it.</summary>
    private static IEnumerable<(PieceKind Kind, Place At)> Plain(Building hull) => hull.Pieces.Where(p => p.Kind.Plain != null).Select(p => (p.Kind.Plain!, p.At));

    /// <summary>For a file.</summary>
    public string Write() => string.Join("; ", Pieces.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Kind.Item.Id} {p.At.X} {p.At.Level} {p.At.Z} {p.At.Turn}")));

    /// <summary>Returns null for anything that makes no sense, or that can't be built any more since the rules changed.</summary>
    public static ShipDesign? Read(string name, string text, GameData data)
    {
        var pieces = new List<(PieceKind, Place)>();
        foreach (string line in text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int[] numbers = [.. words.Skip(1).Select(w => int.TryParse(w, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue)];
            if (numbers.Length != 4 || numbers.Contains(int.MaxValue) || data.PieceOf(data.Find(words[0])) is not { } kind || pieces.Count >= Building.MaxPieces)
                return null;
            var at = new Place(numbers[0], numbers[1], numbers[2], numbers[3]);
            if (!at.InRange)
                return null;
            pieces.Add((kind, at));
        }
        return Of(name, pieces, data.Hulls);
    }

    /// <summary>What is not there yet on a ship that is being built by this.</summary>
    public IEnumerable<(PieceKind Kind, Place At)> Missing(Building hull) => Pieces.Where(p => hull.At(PieceForm.SlotOf(p.Kind.Shape, p.At)) == null);

    /// <summary>Whether a ship could be the beginning of this one: nothing on it is anywhere else in the design.</summary>
    public bool Begins(Building hull) => Plain(hull).ToList() is var there && there.Count < Pieces.Count && there.All(Pieces.Contains);

    /// <summary>What it takes to make some pieces, the most of it first.</summary>
    public static List<(ItemKind Kind, int Count)> Needs(IEnumerable<PieceKind> pieces, GameData data)
    {
        var all = new Dictionary<ItemKind, int>();
        foreach (var piece in pieces)
            foreach (var (kind, count) in data.RecipeFor(piece.Item)?.Needs ?? [])
                all[kind] = all.GetValueOrDefault(kind) + count;
        return [.. all.OrderByDescending(n => n.Value).Select(n => (n.Key, n.Value))];
    }

    /// <summary>What it would be like, once it is built.</summary>
    public ShipShape Shape(BuildRules hulls)
    {
        var hull = Shipyard.Empty(hulls);
        uint id = 0;
        foreach (var (kind, at) in Pieces)
            hull.Add(new Piece(++id, kind, at));
        return ShipShape.Of(hull);
    }
}
