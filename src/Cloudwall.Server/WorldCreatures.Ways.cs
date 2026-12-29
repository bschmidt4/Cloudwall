using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>How people on land get around a tent, a wall or a row of trees to someone. Animals only try to one side and the other.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>The way around something, the next place first, where it was meant to lead, and until when it is good.</summary>
        internal readonly Queue<Vector2> Path = [];
        internal Vector2 PathTo;
        internal uint PathUntil, NextPath;
    }

    private const float Pace = 0.8f;
    /// <summary>How many places are looked at for one way. That is about 10 m in every direction.</summary>
    private const int MostPlaces = 220;
    private const uint WayLasts = 2 * SimConfig.TickRate, WayAgain = SimConfig.TickRate;
    /// <summary>When someone last looked for a way. Never two at once, as each takes a while.</summary>
    private uint _lookedForWay;

    /// <summary>Goes around what is between it and someone. Returns false if there is nothing, or no way.</summary>
    private bool GoRound(Creature c, uint tick, Vector2 here, Vector2 goal, float stop, float speed, Stance stance)
    {
        if (!IsPerson(c) && c.Party == null || deck != null)
            return false;
        if (c.Path.Count > 0 && (tick >= c.PathUntil || Vector2.Distance(goal, c.PathTo) > 3f))
            c.Path.Clear();
        while (c.Path.TryPeek(out var next))
        {
            if (Vector2.Distance(next, here) > 0.5f)
            {
                // Never far at once, as nobody changes their mind on the way.
                if (c.Trail.Latest.Over(tick) || tick - c.Trail.Latest.Start >= 30)
                    Head(c, tick, here, AngleFrom(here, next), speed, MathF.Min(8f, Vector2.Distance(next, here)), stance);
                return true;
            }
            c.Path.Dequeue();
        }
        float distance = Vector2.Distance(here, goal), length = MathF.Min(distance - stop, 8f);
        if (tick < c.NextPath || tick == _lookedForWay || length < 0.4f || Clear(c, here, (goal - here) / distance, length) >= length - 0.05f)
            return false;
        (_lookedForWay, c.NextPath) = (tick, tick + WayAgain);
        FindWay(c, here, goal, stop);
        if (c.Path.Count == 0)
            return false;
        (c.PathTo, c.PathUntil) = (goal, tick + WayLasts);
        return GoRound(c, tick, here, goal, stop, speed, stance);
    }

    private void FindWay(Creature c, Vector2 here, Vector2 goal, float stop)
    {
        Vector2 At((int X, int Z) tile) => here + new Vector2(tile.X, tile.Z) * Pace;
        var from = new Dictionary<(int, int), (int, int)> { [(0, 0)] = (0, 0) };
        var costs = new Dictionary<(int, int), float> { [(0, 0)] = 0f };
        var open = new PriorityQueue<(int X, int Z), float>();
        open.Enqueue((0, 0), 0f);
        var done = new HashSet<(int, int)>();
        ((int, int) best, float nearest) = ((0, 0), Vector2.Distance(here, goal) - 1f);
        while (done.Count < MostPlaces && open.TryDequeue(out var tile, out _))
        {
            if (!done.Add(tile))
                continue;
            Vector2 at = At(tile);
            float left = Vector2.Distance(at, goal);
            if (left < nearest)
                (best, nearest) = (tile, left);
            if (left < stop + Pace)
                break;
            foreach (var (x, z) in Around8)
            {
                (int X, int Z) next = (tile.X + x, tile.Z + z);
                float far = Pace * (x != 0 && z != 0 ? 1.4142f : 1f), cost = costs[tile] + far;
                if (done.Contains(next) || costs.TryGetValue(next, out float known) && known <= cost || Clear(c, at, (At(next) - at) / far, far) < far - 0.05f)
                    continue;
                (costs[next], from[next]) = (cost, tile);
                open.Enqueue(next, cost + Vector2.Distance(At(next), goal));
            }
        }
        var way = new List<Vector2>();
        for (var tile = best; tile != (0, 0); tile = from[tile])
            way.Add(At(tile));
        way.Reverse();
        // Only the corners, so that they don't walk in steps.
        Vector2 last = here;
        for (int i = 0; i < way.Count;)
        {
            int to = i;
            while (to + 1 < way.Count && Vector2.Distance(last, way[to + 1]) is var length && Clear(c, last, (way[to + 1] - last) / length, length) >= length - 0.05f)
                to++;
            c.Path.Enqueue(last = way[to]);
            i = to + 1;
        }
    }
}
