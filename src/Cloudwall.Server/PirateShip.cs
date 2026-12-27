using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The ship that sky pirates fly: an open deck of 9 by 15 m with a cannon on each side. Players could build the same.</summary>
public static class PirateShip
{
    /// <summary>For testing whether they hold it, and for what they do with it. All along its own axes, where ahead is -Z.</summary>
    public static readonly Vector2 AtHelm = new(0f, 10f);
    public static readonly (Vector2 At, float Faces) RightGun = (new(1.8f, 6f), -MathF.PI / 2f), LeftGun = (new(-1.8f, 6f), MathF.PI / 2f);
    /// <summary>Who stands where, the most important first.</summary>
    public static readonly IReadOnlyList<(Vector2 At, float Faces)> Posts =
        [(AtHelm, 0f), RightGun, LeftGun, (new(3f, 0.3f), 0f), (new(-3f, 0.3f), 0f), (new(3f, 9f), -MathF.PI / 2f), (new(-3f, 9f), MathF.PI / 2f), (new(0f, 0.3f), 0f)];

    private static IEnumerable<(string Item, Place At)> Pieces()
    {
        // The first keel first, and always from there on, or nothing would hold up the next one.
        for (int z = 0; z < 5; z++)
            yield return ("keel", new Place(0, 0, z));
        for (int z = 0; z < 5; z++)
            foreach (int x in new[] { -1, 1 })
                yield return ("wood_floor", new Place(x, 0, z));
        foreach (int z in new[] { 0, 1, 4, 5 })
            foreach (int x in new[] { -1, 2 })
                yield return ("wood_pillar", new Place(x, 0, z));
        foreach (int z in new[] { 0, 1, 3, 4 })
            foreach (int x in new[] { -1, 1 })
                yield return ("balloon", new Place(x, 1, z));
        yield return ("sail", new Place(0, 0, 1));
        yield return ("sail", new Place(0, 0, 2));
        yield return ("helm", new Place(0, 0, 3));
        yield return ("engine", new Place(-1, 0, 4));
        yield return ("chest", new Place(1, 0, 4, 2));
        yield return ("ship_cannon", new Place(1, 0, 2, 3));
        yield return ("ship_cannon", new Place(-1, 0, 2, 1));
    }

    public static List<(PieceKind Kind, Place At)>? Plan(GameData data)
    {
        var all = Pieces().Select(p => (Kind: data.Find(p.Item) is { } item ? data.PieceOf(item) : null, p.At)).ToList();
        return all.Exists(p => p.Kind == null) ? null : [.. all.Select(p => (p.Kind!, p.At))];
    }
}

/// <summary>What creatures can walk on aboard: the lowest deck, as far as it is still there.</summary>
internal sealed class Deck(Ship ship) : IFooting
{
    private Piece? Below(float x, float z) => ship.Home.At(new Slot(SlotKind.Cell, (int)MathF.Floor(x / PieceForm.Grid + 0.5f), 0, (int)MathF.Floor(z / PieceForm.Grid + 0.5f)));

    public float GroundAt(float x, float z) => Below(x, z) is { Shape: PieceShape.Keel or PieceShape.Floor } ? 0f : float.NaN;

    public bool Covers(Vector2 at, float reach)
    {
        var here = new Vector3(at.X, 0.9f, at.Y);
        foreach (var piece in ship.Home.Pieces)
            if (piece.At.Level == 0 && piece.Shape is not (PieceShape.Keel or PieceShape.Floor))
                foreach (var box in ship.Home.BoxesOf(piece))
                    if (box.DistanceTo(here) < reach)
                        return true;
        return false;
    }
}
