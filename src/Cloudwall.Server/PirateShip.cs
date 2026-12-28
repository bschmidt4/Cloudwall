using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>A plain warship for testing: an open deck of 9 by 15 m with a cannon on each side. Pirates fly those of <see cref="PirateFleet"/>.</summary>
public static class PirateShip
{
    /// <summary>Where someone stands to steer it, along its own axes, where ahead is -Z.</summary>
    public static readonly Vector2 AtHelm = new(0f, 10f);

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

/// <summary>What creatures can walk on aboard: all decks and stairs, as far as they are still there.</summary>
internal sealed class Deck(Building hull) : IFooting
{
    public float GroundAt(float x, float z) => Decks.TopAt(hull, x, z);
    public bool Covers(Vector2 at, float reach) => Decks.Covers(hull, at, GroundAt(at.X, at.Y), reach);
    public float GroundNear(float x, float z, float near) => Decks.NearAt(hull, x, z, near);
    public float GroundOn(float x, float z, int level) => Decks.OnLevel(hull, x, z, level);
    public float Follow(in Leg leg, double tick) => Decks.Follow(hull, leg, tick);
    public bool CoversAt(Vector2 at, float height, float reach) => Decks.Covers(hull, at, height, reach);
}

/// <summary>Where a crew works on a ship, whatever it is built like. All along its own axes.</summary>
internal sealed class Stations
{
    /// <summary>Behind the wheel, or null without one.</summary>
    public readonly (Vector2 At, float Faces)? Helm;
    /// <summary>Behind each cannon that can be reached, and on which side of the ship that fires: 1 for the right and -1 for the left.</summary>
    public readonly IReadOnlyList<(uint Gun, Vector2 At, float Faces, int Side)> Guns;
    /// <summary>Where the others stand and look out, those with the best view first.</summary>
    public readonly IReadOnlyList<(Vector2 At, float Faces)> Lookouts;

    private const float BehindWheel = -0.1f, BehindGun = 0.55f, Spread = 2.2f;

    public Stations(Building hull)
    {
        var deck = new Deck(hull);
        Vector2 InCell(Piece p, float back)
        {
            // The way it is turned to is the side of the cell that it stands against.
            Vector2 way = Captain.Ahead(p.At.Turn * MathF.PI / 2f);
            return new Vector2(p.At.X, p.At.Z) * PieceForm.Grid - way * back;
        }
        bool Fits(Vector2 at, int level) => deck.GroundAt(at.X, at.Y) == level * PieceForm.Grid && !deck.Covers(at, 0.4f);

        if (hull.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Helm) is { } wheel && InCell(wheel, BehindWheel) is var steers && Fits(steers, wheel.At.Level))
            Helm = (steers, 0f);
        var guns = new List<(uint, Vector2, float, int)>();
        foreach (var gun in hull.Pieces.Where(p => PieceForm.IsGun(p.Shape)).OrderBy(p => p.At.Z).ThenBy(p => p.At.X))
        {
            float faces = ShipCannon.Straight(gun);
            if (InCell(gun, BehindGun) is var at && Fits(at, gun.At.Level))
                guns.Add((gun.Id, at, faces, Captain.Ahead(faces).X is > 0.5f ? 1 : Captain.Ahead(faces).X < -0.5f ? -1 : 0));
        }
        Guns = guns;

        // Always the place that is furthest from all others, and rather one that is high up or at an end of the ship.
        var free = new List<(Vector2 At, float Good)>();
        foreach (var (x, z) in hull.Pieces.Where(p => p.Shape is PieceShape.Keel or PieceShape.Floor).Select(p => (p.At.X, p.At.Z)).Distinct())
        {
            var at = new Vector2(x, z) * PieceForm.Grid;
            float ground = deck.GroundAt(at.X, at.Y);
            if (ground % PieceForm.Grid == 0f && Fits(at, (int)(ground / PieceForm.Grid)) && hull.At(new Slot(SlotKind.Volume, x, (int)(ground / PieceForm.Grid), z))?.Shape != PieceShape.Stairs)
                free.Add((at, ground * 0.3f + MathF.Abs(at.Y) * 0.1f));
        }
        var taken = guns.Select(g => g.Item2).ToList();
        if (Helm is { } helm)
            taken.Add(helm.At);
        var lookouts = new List<(Vector2, float)>();
        while (free.Count > 0 && lookouts.Count < BanditRules.MostTogether)
        {
            var best = free.MaxBy(f => MathF.Min(6f, taken.Count == 0 ? 6f : taken.Min(t => Vector2.Distance(t, f.At))) + f.Good);
            free.Remove(best);
            if (taken.Exists(t => Vector2.Distance(t, best.At) < Spread))
                continue;
            taken.Add(best.At);
            // Those at the bow look ahead and those at the stern back. Everyone between them looks over the nearer side.
            lookouts.Add((best.At, best.At.Y < -4f ? 0f : best.At.Y > 7f ? MathF.PI : best.At.X > 1.5f ? -MathF.PI / 2f : MathF.PI / 2f));
        }
        Lookouts = lookouts;
    }
}
