using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Server;

/// <summary>How a crew finds its way about a ship: up and down the stairs, and around masts and cannons.</summary>
public sealed partial class WorldCreatures
{
    /// <summary>Places this far apart, and how many there are to each side of the middle of the first keel. Five to a cell, so that one is in the middle of every
    /// doorway and none on the line between stairs and the deck beside them.</summary>
    private const float Tile = PieceForm.Grid / 5f;
    private const int Wide = 30, Long = 50, Row = 2 * Wide + 1, Tiles = Row * (2 * Long + 1);
    private static readonly (int X, int Z)[] Around8 = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>What is known so far: whether someone can stand in a place, and get from there to the next. 0 is not known yet, 1 yes and 2 no.</summary>
    private readonly byte[] _stands = deck == null ? [] : new byte[Tiles], _steps = deck == null ? [] : new byte[Tiles * 4];
    private readonly int[] _from = deck == null ? [] : new int[Tiles];

    /// <summary>How far they go for a better place, and how often they look for one.</summary>
    private const float RailReach = 7f;
    private const uint LookTicks = 40;

    public sealed partial class Creature
    {
        /// <summary>A place to shoot from at someone on another ship, and when it may look for another.</summary>
        internal Vector2? Rail;
        internal uint LooksFrom;
    }

    /// <summary>Something was built or broken, so all of that has to be looked at again.</summary>
    internal void NewPlan()
    {
        Array.Clear(_stands);
        Array.Clear(_steps);
    }

    private static Vector2 At(int tile) => new Vector2(tile % Row - Wide, tile / Row - Long) * Tile;
    private static int TileAt(Vector2 at) => (Math.Clamp((int)MathF.Round(at.Y / Tile), -Long, Long) + Long) * Row + Math.Clamp((int)MathF.Round(at.X / Tile), -Wide, Wide) + Wide;

    private bool Stands(int tile)
    {
        if (_stands[tile] == 0)
            _stands[tile] = CanStand(At(tile), null, out _) ? (byte)1 : (byte)2;
        return _stands[tile] == 1;
    }

    private bool Steps(int from, int side)
    {
        var (x, z) = Around8[side];
        int to = from + z * Row + x;
        if (to < 0 || to >= Tiles || Math.Abs(to % Row - from % Row) > 1 || !Stands(to))
            return false;
        // Not across a corner, where there may be a step or a hole.
        if (x != 0 && z != 0 && !(Steps(from, x > 0 ? 0 : 1) && Steps(from, z > 0 ? 2 : 3)))
            return false;
        // The way back is as good, so each is only looked at once.
        bool back = z < 0 || z == 0 && x < 0;
        int first = back ? to : from, way = (z == 0 ? 0 : x * z > 0 ? 1 : x == 0 ? 2 : 3);
        ref byte known = ref _steps[first * 4 + way];
        if (known == 0)
        {
            Vector2 a = At(from), b = At(to);
            float low = OnGround(a).Y, high = OnGround(b).Y;
            known = MathF.Abs(low - high) <= Step * 1.45f && CanStand((a + b) / 2f, low, out _) && !WallBetween(a, b) ? (byte)1 : (byte)2;
        }
        return known == 1;
    }

    /// <summary>The next place to go to on the way to someone or something, in a straight line from here. Whoever is on another deck is waited for as near to them as there is a way.</summary>
    private Vector2 Next(Creature c, Vector2 here, Vector2 goal, float height)
    {
        int start = TileAt(here);
        if (!Stands(start))
        {
            // Beside something, so the nearest free place will do.
            float near = float.MaxValue;
            int beside = start;
            foreach (var (x, z) in Around8)
                if (start + z * Row + x is var tile && tile >= 0 && tile < Tiles && Stands(tile) && Vector2.Distance(At(tile), here) is var far && far < near)
                    (near, beside) = (far, tile);
            if (near == float.MaxValue)
                return goal;
            start = beside;
        }
        Array.Fill(_from, -1);
        _from[start] = start;
        var queue = new Queue<int>([start]);
        var (best, nearest) = (start, float.MaxValue);
        while (queue.TryDequeue(out int tile))
        {
            Vector3 there = OnGround(At(tile));
            float far = Vector2.Distance(At(tile), goal) + (MathF.Abs(there.Y - height) < Tall ? 0f : 100f);
            if (far < nearest - 0.01f)
                (best, nearest) = (tile, far);
            for (int side = 0; side < Around8.Length; side++)
                if (Steps(tile, side) && tile + Around8[side].Z * Row + Around8[side].X is var next && _from[next] < 0)
                {
                    _from[next] = tile;
                    queue.Enqueue(next);
                }
        }
        var way = new List<int>();
        for (int tile = best; tile != start; tile = _from[tile])
            way.Add(tile);
        // As far along it as nothing is between here and there.
        for (int i = Math.Max(0, way.Count - 12); i < way.Count; i += i < way.Count - 3 ? 2 : 1)
            if (Vector2.Distance(At(way[i]), here) is > 0.2f and var length && Clear(c, here, (At(way[i]) - here) / length, length) >= length - 0.05f)
                return At(way[i]);
        return way.Count > 0 ? At(way[^1]) : nearest < 1.5f ? goal : At(start);
    }

    /// <summary>Someone with a bow looks for a place from which nothing on their own ship is in the way of a shot at another one.</summary>
    private void ToTheRail(Creature c, uint tick, Vector2 here, in Person prey, bool sees)
    {
        if (!sees && tick >= c.LooksFrom)
        {
            c.LooksFrom = tick + LookTicks;
            float height = OnGround(here).Y;
            c.Rail = null;
            var near = new List<Vector2>();
            for (int tile = 0; tile < Tiles; tile++)
                if (Vector2.Distance(At(tile), here) < RailReach && Stands(tile) && MathF.Abs(OnGround(At(tile)).Y - height) < 0.3f)
                    near.Add(At(tile));
            foreach (var place in near.OrderBy(n => Vector2.Distance(n, here)))
                if (SeesPerson(c, place, prey))
                {
                    c.Rail = place;
                    break;
                }
        }
        if (!sees && c.Rail is { } rail && Vector2.Distance(rail, here) > 0.3f)
        {
            if (!GoAround(c, tick, here, rail, OnGround(rail).Y, Sidles, prey.Flat) && c.Trail.Latest.Over(tick))
                Sidle(c, tick, here, rail, Sidles, prey.Flat);
        }
        else
            Eye(c, tick, here, prey.Flat, slack: 0.3f);
    }

    /// <summary>Whether they can walk to someone in a straight line, on the same deck.</summary>
    private bool Straight(Creature c, Vector2 here, Vector2 goal, float height) => MathF.Abs(OnGround(here).Y - height) < Tall
        && (Vector2.Distance(here, goal) is < 1f || Clears(c, here, goal, Vector2.Distance(here, goal), 0.9f));

    /// <summary>On a ship it goes around whatever is in the way. Returns false if it can simply go straight.</summary>
    private bool GoAround(Creature c, uint tick, Vector2 here, Vector2 goal, float height, float speed, Vector2 eyes)
    {
        if (deck == null)
            return false;
        if (Straight(c, here, goal, height))
            return false;
        var latest = c.Trail.Latest;
        if (!latest.Over(tick) && latest.Speed > 0f && tick - latest.Start < 12)
            return true;
        var next = Next(c, here, goal, height);
        if (Vector2.Distance(next, here) < 0.35f)
            Eye(c, tick, here, eyes);
        else if (Vector2.Distance(latest.To, next) > 0.2f || latest.Over(tick))
            Head(c, tick, here, MathF.Atan2(next.Y - here.Y, next.X - here.X), speed, Vector2.Distance(next, here));
        return true;
    }
}
