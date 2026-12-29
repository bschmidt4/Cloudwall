using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>How a crew finds its way about a ship: up and down the stairs, and around masts and cannons.</summary>
public sealed partial class WorldCreatures
{
    /// <summary>Places this far apart, and how many there are to each side of the middle of the first keel. Five to a cell, so that one is in the middle of every
    /// doorway and none on the line between stairs and the deck beside them.</summary>
    private const float Tile = PieceForm.Grid / 5f;
    private const int Wide = 30, Long = 50, Row = 2 * Wide + 1, Tiles = Row * (2 * Long + 1);
    private static readonly (int X, int Z)[] Around8 = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>All of them on every deck. Each has a number: first come those of the lowest deck.</summary>
    private const int Spots = Tiles * Decks.Levels;

    /// <summary>What is known so far: whether someone can stand in a place, and where they get from there in each direction. For the first, 0 is not known yet,
    /// 1 yes and 2 no. For the second, 0 is not known yet and 1 nowhere. Otherwise it is on which deck that is, from 2 on.</summary>
    private readonly byte[] _stands = deck == null ? [] : new byte[Spots], _steps = deck == null ? [] : new byte[Spots * 8];
    private readonly int[] _from = deck == null ? [] : new int[Spots];
    private const uint LooksAgain = 20 * SimConfig.TickRate;

    /// <summary>How far they go for a better place, and how often they look for one.</summary>
    private const float RailReach = 7f;
    private const uint LookTicks = 40;

    public sealed partial class Creature
    {
        /// <summary>A place to shoot from at someone on another ship, and when it may look for another.</summary>
        internal Vector2? Rail;
        internal uint LooksFrom;
        /// <summary>How many places it has already tried this time.</summary>
        internal int Tried;
        /// <summary>There is no way to where it wants to go, so it doesn't look for one again until then.</summary>
        internal uint NoWayUntil;
        /// <summary>Where it has been since when, while it wants to be somewhere else.</summary>
        internal Vector2 StuckAt;
        internal uint StuckSince;
    }

    /// <summary>Something was built or broken, so all of that has to be looked at again.</summary>
    internal void NewPlan()
    {
        Array.Clear(_stands);
        Array.Clear(_steps);
    }

    private static Vector2 At(int spot) => new Vector2(spot % Tiles % Row - Wide, spot % Tiles / Row - Long) * Tile;
    private static int TileAt(Vector2 at) => (Math.Clamp((int)MathF.Round(at.Y / Tile), -Long, Long) + Long) * Row + Math.Clamp((int)MathF.Round(at.X / Tile), -Wide, Wide) + Wide;
    private float HeightAt(int spot) => At(spot) is var at ? deck!.GroundOn(at.X, at.Y, spot / Tiles) : 0f;

    /// <summary>The spot in a tile on the deck that is closest to a height, or -1.</summary>
    private int SpotAt(int tile, float height)
    {
        var (best, least) = (-1, float.MaxValue);
        for (int spot = tile; spot < Spots; spot += Tiles)
            if (MathF.Abs(HeightAt(spot) - height) is var off && off < least)
                (best, least) = (spot, off);
        return best;
    }

    private bool Stands(int spot)
    {
        if (_stands[spot] == 0)
            _stands[spot] = HeightAt(spot) is var height && !float.IsNaN(height) && CanStand(At(spot), height, out _) ? (byte)1 : (byte)2;
        return _stands[spot] == 1;
    }

    /// <summary>Where someone gets who goes to the next tile on a side, or -1.</summary>
    private int StepsTo(int from, int side)
    {
        ref byte known = ref _steps[from * 8 + side];
        var (x, z) = Around8[side];
        int tile = from % Tiles, to = tile + z * Row + x;
        if (known == 0)
        {
            known = 1;
            if (to >= 0 && to < Tiles && Math.Abs(to % Row - tile % Row) <= 1
                // Not across a corner, where there may be a step or a hole.
                && (x == 0 || z == 0 || StepsTo(from, x > 0 ? 0 : 1) >= 0 && StepsTo(from, z > 0 ? 2 : 3) >= 0)
                && HeightAt(from) is var low && SpotAt(to, low) is >= 0 and var spot && Stands(spot) && HeightAt(spot) is var high
                && MathF.Abs(low - high) <= Step * 1.1f && At(from) is var a && At(spot) is var b && CanStand((a + b) / 2f, low, out _)
                && !wall(new Vector3(a.X, low + Knee, a.Y), new Vector3(b.X, high + Knee, b.Y)))
                known = (byte)(2 + spot / Tiles);
        }
        return known == 1 ? -1 : (known - 2) * Tiles + to;
    }

    /// <summary>The next place to go to on the way to someone or something, in a straight line from here. If there is no way, it leads as near to them as there is one.</summary>
    /// <param name="found">Whether it leads there.</param>
    private Vector2 Next(Creature c, Vector2 here, Vector2 goal, float height, out bool found)
    {
        found = false;
        int start = SpotAt(TileAt(here), c.High);
        if (start < 0 || !Stands(start))
        {
            // Beside something, so the nearest free place will do.
            float near = float.MaxValue;
            int beside = -1, tile = TileAt(here);
            foreach (var (x, z) in Around8)
                if (tile + z * Row + x is var next && next >= 0 && next < Tiles && SpotAt(next, c.High) is >= 0 and var spot && Stands(spot) && Vector2.Distance(At(spot), here) is var far && far < near)
                    (near, beside) = (far, spot);
            if (beside < 0)
                return goal;
            start = beside;
        }
        Array.Fill(_from, -1);
        _from[start] = start;
        var queue = new Queue<int>([start]);
        var (best, nearest) = (start, float.MaxValue);
        while (nearest > Tile * 0.75f && queue.TryDequeue(out int spot))
        {
            float far = Vector2.Distance(At(spot), goal) + (MathF.Abs(HeightAt(spot) - height) < Tall ? 0f : 100f);
            if (far < nearest - 0.01f)
                (best, nearest) = (spot, far);
            for (int side = 0; side < Around8.Length; side++)
                if (StepsTo(spot, side) is >= 0 and var next && _from[next] < 0)
                {
                    _from[next] = spot;
                    queue.Enqueue(next);
                }
        }
        // Being on the other side of a wall doesn't count.
        Vector2 end = At(best);
        found = nearest < 1.5f && (nearest < Tile || !wall(new Vector3(end.X, HeightAt(best) + Knee, end.Y), new Vector3(goal.X, height + Knee, goal.Y)));
        var way = new List<int>();
        for (int spot = best; spot != start; spot = _from[spot])
            way.Add(spot);
        // As far along it as nothing is between here and there.
        for (int i = Math.Max(0, way.Count - 12); i < way.Count; i += i < way.Count - 3 ? 2 : 1)
            if (Vector2.Distance(At(way[i]), here) is > 0.2f and var length && Clear(c, here, (At(way[i]) - here) / length, length) >= length - 0.05f && MathF.Abs(_ends - HeightAt(way[i])) < 0.6f)
                return At(way[i]);
        // From a little too close to something nothing is. Then it first goes to the middle of its own place.
        return way.Count == 0 ? found ? goal : At(start) : Vector2.Distance(At(start), here) > 0.12f ? At(start) : At(way[^1]);
    }

    /// <summary>How many places are tried for a shot at once.</summary>
    private const int TriesAtOnce = 24;

    /// <summary>Someone with a bow looks for a place from which nothing on their own ship is in the way of a shot at another one.</summary>
    private void ToTheRail(Creature c, uint tick, Vector2 here, in Person prey, bool sees)
    {
        if (!sees && tick >= c.LooksFrom)
        {
            c.Rail = null;
            var near = new List<Vector2>();
            for (int tile = 0; tile < Tiles; tile++)
                if (Vector2.Distance(At(tile), here) < RailReach && SpotAt(tile, c.High) is >= 0 and var spot && MathF.Abs(HeightAt(spot) - c.High) < 0.3f && Stands(spot))
                    near.Add(At(tile));
            var tries = near.OrderBy(n => Vector2.Distance(n, here)).Skip(c.Tried).Take(TriesAtOnce).ToList();
            c.Tried += TriesAtOnce;
            foreach (var place in tries)
                if (SeesPerson(c, place, prey))
                {
                    c.Rail = place;
                    break;
                }
            if (c.Rail != null || tries.Count < TriesAtOnce)
                (c.Tried, c.LooksFrom) = (0, tick + LookTicks);
        }
        if (!sees && c.Rail is { } rail && Vector2.Distance(rail, here) > 0.3f)
        {
            if (!GoAround(c, tick, here, rail, c.High, Sidles, prey.Flat) && c.Trail.Latest.Over(tick))
                Sidle(c, tick, here, rail, Sidles, prey.Flat);
        }
        else
            Eye(c, tick, here, prey.Flat, slack: 0.3f);
    }

    /// <summary>Whether they can walk to someone in a straight line, on the same deck.</summary>
    private bool Straight(Creature c, Vector2 here, Vector2 goal, float height) => MathF.Abs(c.High - height) < Tall
        && (Vector2.Distance(here, goal) is < 1f || Clears(c, here, goal, Vector2.Distance(here, goal), 0.9f) && MathF.Abs(_ends - height) < Tall);

    private const uint StuckTicks = 3 * SimConfig.TickRate;

    /// <summary>Someone who fell off the stairs, or was thrown over, may end up inside a wall or a door frame. From there no way leads anywhere, so they squeeze out
    /// of it to the nearest place from which they get to where they want to go.</summary>
    private bool GetsFree(Creature c, uint tick, Vector2 here, Vector2 goal, float height)
    {
        c.StuckSince = tick;
        // On the very edge of a deck or of the stairs nothing leads on either, but nobody gets through a wall from there.
        bool inside = deck!.CoversAt(here, c.High, 0.3f);
        var places = new List<int>();
        for (int x = -2; x <= 2; x++)
            for (int z = -2; z <= 2; z++)
                if (TileAt(here) + z * Row + x is >= 0 and < Tiles and var tile && SpotAt(tile, c.High) is >= 0 and var spot && MathF.Abs(HeightAt(spot) - c.High) < 0.7f && Stands(spot)
                    && (inside || At(spot) is var there && Vector2.Distance(there, here) < 1.5f * Tile && !wall(new Vector3(here.X, c.High + Knee, here.Y), new Vector3(there.X, HeightAt(spot) + Knee, there.Y))))
                    places.Add(spot);
        foreach (int spot in places.OrderBy(s => Vector2.Distance(At(s), here)).Take(8))
        {
            Next(c, At(spot), goal, height, out bool found);
            if (!found)
                continue;
            Go(c, Leg.Between(tick, here, At(spot), Sidles, Stance.Free));
            c.NoWayUntil = 0;
            return true;
        }
        return false;
    }

    /// <summary>On a ship it goes around whatever is in the way. Returns false if it can simply go straight.</summary>
    private bool GoAround(Creature c, uint tick, Vector2 here, Vector2 goal, float height, float speed, Vector2 eyes)
    {
        if (deck == null || Straight(c, here, goal, height))
            return false;
        var latest = c.Trail.Latest;
        if (!latest.Over(tick) && latest.Speed > 0f && tick - latest.Start < 12)
            return true;
        if (Vector2.Distance(here, c.StuckAt) > 0.15f)
            (c.StuckAt, c.StuckSince) = (here, tick);
        else if (tick - c.StuckSince > StuckTicks && latest.Over(tick) && GetsFree(c, tick, here, goal, height))
            return true;
        if (tick < c.NoWayUntil)
        {
            if (latest.Over(tick))
                Eye(c, tick, here, eyes);
            return true;
        }
        var next = Next(c, here, goal, height, out bool found);
        if (found)
            c.Reached = tick;
        else
            c.NoWayUntil = tick + SimConfig.TickRate;
        if (Vector2.Distance(next, here) < (found && Vector2.Distance(next, goal) > Tile ? 0.05f : 0.35f))
            Eye(c, tick, here, eyes);
        else if (Vector2.Distance(latest.To, next) > 0.2f || latest.Over(tick))
            Head(c, tick, here, MathF.Atan2(next.Y - here.Y, next.X - here.X), speed, Vector2.Distance(next, here));
        return true;
    }
}
