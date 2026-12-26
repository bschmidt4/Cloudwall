using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Decides which way the passages and halls of a natural cave go, and where its stone is.</summary>
internal static class CavePlan
{
    private const int Fewest = 25, Most = 60;
    /// <summary>How many blocks they go from the first room, so that whoever is inside always knows the whole cave.</summary>
    private const int Reach = 14;
    private const int FewestVeins = 4;

    /// <summary>The blocks that are open and those that hold stone. Null if there is not enough room for a cave.</summary>
    public static (IReadOnlyList<RockCell> Open, IReadOnlyList<RockCell> Veins)? Lay(TerrainMap map, Cellar cave, float richChance)
    {
        var random = new Random((int)cave.Cave);
        var order = new List<RockCell>();
        var open = new HashSet<RockCell>();
        int goal = random.Next(Fewest + 5, Most + 1);
        bool IsOpen(RockCell c) => c.InRoom || open.Contains(c);
        bool Fits(RockCell c) => Math.Abs((int)c.X) <= Reach && Math.Abs((int)c.Z) <= Reach && !c.InRoom && !c.Stays && map.CanDig(cave, c) == RockProblem.None;
        bool Add(RockCell c)
        {
            if (open.Contains(c))
                return true;
            if (c.IsStairs || open.Count >= goal || !Enumerable.Range(0, 4).Any(side => Tunnels.Joined(c, side, o => o == c || IsOpen(o))) || !Fits(c))
                return false;
            open.Add(c);
            order.Add(c);
            return true;
        }

        // One or two wide ways down from the first room
        var ends = new List<(RockCell At, int Side)>();
        int ways = random.Next(1, 3);
        foreach (int side in new[] { 0, 1, 3 }.OrderBy(_ => random.Next()))
        {
            RockCell a = side switch { 0 => new(-1, 0), 1 => new(2, 0), _ => new(0, 2) }, b = side == 3 ? new(1, 2) : a.Next(3);
            RockCell[] all = [a, b, a.Next(side), b.Next(side)];
            if (ends.Count >= ways || !all.All(Fits))
                continue;
            open.UnionWith(all);
            order.AddRange(all);
            ends.Add((all[2], side));
        }
        if (ends.Count == 0)
            return null;

        for (int tries = 0; tries < 300 && open.Count < goal; tries++)
        {
            var (at, side) = ends[random.Next(ends.Count)];
            if (random.Next(5) >= 3)
                side = side < 2 ? random.Next(2, 4) : random.Next(0, 2);
            var from = at;
            for (int left = random.Next(2, 5); left > 0 && Add(at.Next(side)); left--)
                at = at.Next(side);
            if (at == from)
                continue;
            if (random.Next(2) == 0)
            {
                // A hall around the end, from the middle outward so that all of it is joined
                int size = random.Next(2, 4), dx = random.Next(size), dz = random.Next(size);
                for (int again = 0; again < size; again++)
                    for (int x = 0; x < size; x++)
                        for (int z = 0; z < size; z++)
                            Add(new RockCell((sbyte)(at.X + x - dx), (sbyte)(at.Z + z - dz)));
            }
            ends.Add((at, side));
        }
        if (open.Count < Fewest)
            return null;
        var walls = order.Where(c => !c.IsStairs).SelectMany(c => Enumerable.Range(0, 4).Select(c.Next)).Distinct()
            .Where(c => !IsOpen(c) && !c.IsStairs && !c.Stays && c.InRange).OrderBy(c => c.X).ThenBy(c => c.Z).ToList();
        int veins = Math.Clamp((int)MathF.Round(walls.Count * richChance), Math.Min(FewestVeins, walls.Count), walls.Count);
        return (order, [.. walls.OrderBy(_ => random.Next()).Take(veins)]);
    }
}
