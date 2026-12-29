using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Where ships can't go, what they are tied to, and how they are lost.</summary>
public sealed partial class GameServer
{
    /// <summary>In how many ticks a ship stops that is about to run into something.</summary>
    private const byte StopsIn = 6;
    /// <summary>How near something has to be to tie up there, in meters, and how slow the ship.</summary>
    private const float TieReach = 4f, TieSpeed = 2f;
    /// <summary>How far out from the cliffs ships get, how high above the highest of them, and how far below them on purpose.</summary>
    private const float Furthest = 3000f, Highest = 300f, Deepest = 250f;
    /// <summary>After this many seconds without anyone awake aboard, a ship that is not tied up begins to sink, this fast.</summary>
    private const double Forsaken = 600;
    private const float ForsakenSinks = 0.05f;
    /// <summary>
    /// After this many seconds without anyone awake aboard, a ship that is not tied up falls apart with all that is on it, or those left on the ground
    /// would use up the room for new ones. Not while someone sleeps aboard, who is gone after a while as well.
    /// </summary>
    internal const double GivenUp = 3 * 24 * 3600;
    /// <summary>An island pushes ships out of its way this much faster than it drifts.</summary>
    private const float Shoves = 1.5f;

    [Flags]
    internal enum Ways { None = 0, Level = 1, Upright = 2, Turning = 4 }

    private (float Low, float High)? _cliffs;
    /// <summary>The lowest and the highest place on top of the cliffs.</summary>
    private (float Low, float High) Cliffs
    {
        get
        {
            if (_cliffs is { } known)
                return known;
            (float low, float high) = (float.MaxValue, float.MinValue);
            var land = _terrain!.Map.Land;
            for (int i = 0; i < 360; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 360f);
                float far = land.EdgeRadius(cos, sin) - 12f, top = land.SurfaceAt(cos * far, sin * far);
                if (float.IsFinite(top))
                    (low, high) = (MathF.Min(low, top), MathF.Max(high, top));
            }
            return (_cliffs = low > high ? (0f, 0f) : (low, high)).Value;
        }
    }

    // --- Running into things --------------------------------------------------------------------

    /// <summary>
    /// In how many places a ship would touch something if it were there, and how far it would be inside of where no ship may be. More of either is
    /// worse, so that one that already does can get away.
    /// </summary>
    /// <param name="island">An island that it touches, or something that is tied to one, or 0.</param>
    private (int Hits, int Closed) Touches(Ship ship, in Placed at, uint head, out ushort island)
    {
        island = 0;
        var on = at;
        var (least, most) = ship.Frame.Box;
        var around = on.ToWorld(new SolidBox((least + most) / 2f, most - least + new Vector3(0f, 4f, 0f), Quaternion.Identity));
        float size = (most - least).Length() / 2f + 2f;
        int touches = 0, closed = 0;

        var beside = IslandBeside(around.Center, size, head);
        // Solid things are where they are now, but this is about where they will be by then.
        Vector3 lies = beside?.Frame.PositionAt(head) ?? default, shift = beside == null ? default : beside.Frame.PositionAt(CurrentTick) - lies;
        bool solid = _collision.Blocks(around with { Center = around.Center + shift }, out _);
        foreach (var column in ship.Columns)
        {
            var box = on.ToWorld(column);
            bool touched = false;
            // The engine often misses the ground of an island, because that is only a surface.
            if (beside != null && beside.Shape.Meets(box with { Center = box.Center - lies }))
                (touched, island) = (true, beside.Id);
            else if (solid && _collision.Blocks(box with { Center = box.Center + shift }, out ushort it))
                (touched, island) = (true, it != 0 ? it : island);
            float bottom = box.Center.Y - box.Size.Y / 2f, reach = box.Size.X / 2f;
            for (int i = 0; i < 9 && !touched; i++)
            {
                var point = on.ToWorld(column.Center + new Vector3((i % 3 - 1) * reach, 0f, (i / 3 - 1) * reach));
                float ground = _terrain!.Map.HeightAt(point.X, point.Z), water = _terrain.Map.Land.WaterAt(point.X, point.Z, out _);
                // Not from below: who flies under the edge of the cliffs has no ground there at all.
                touched = MathF.Max(float.IsFinite(ground) ? ground : float.MinValue, float.IsFinite(water) ? water : float.MinValue) is var top && top > bottom;
            }
            touches += touched ? 1 : 0;
        }
        foreach (var other in _ships.Values)
        {
            if (other == ship)
                continue;
            var there = other.Frame.PlacedAt(head, Frames);
            var (otherLeast, otherMost) = other.Frame.Box;
            if (Vector3.Distance(there.Middle, on.Middle) > size * 2f + (otherMost - otherLeast).Length() + 6f)
                continue;
            var theirs = other.Columns.Select(c => there.ToWorld(c)).ToList();
            int met = ship.Columns.Select(c => on.ToWorld(c)).Count(c => theirs.Exists(t => t.Overlaps(c, 0.02f)));
            touches += met;
            // An island doesn't stop for whoever is in the way of a ship that is tied to it.
            if (met > 0 && other.Tied > 0 && island == 0)
                island = (ushort)other.Tied;
        }
        // Nobody can threaten new players from above. Further in counts for more, so there is always a way out.
        if (_options.Data.Combat is { } rules)
            foreach (var start in _terrain!.Map.Land.Starts)
                if (rules.Peace + size - new Vector2(start.X - around.Center.X, start.Z - around.Center.Z).Length() is > 0f and var inside)
                    closed += 1 + (int)(inside * 10f);
        float far = new Vector2(around.Center.X, around.Center.Z).Length();
        if (far > _terrain!.Map.Land.Radius && far - _terrain.Map.Land.EdgeRadius(around.Center.X / far, around.Center.Z / far) - Furthest is > 0f and var outside)
            closed += 1 + (int)(outside * 10f);
        return (touches, closed);
    }

    private WorldIslands.Island? IslandBeside(Vector3 at, float size, uint tick) =>
        Islands?.All.Values.FirstOrDefault(i => i.Frame.PositionAt(tick) is var there && new Vector2(there.X - at.X, there.Z - at.Z).Length() < i.Frame.Radius + size);

    /// <summary>Which of the ways that a ship goes, or is meant to go, would run it into something.</summary>
    private Ways BlockedWays(Ship ship, in Placed at, Vector3 want, float turn, uint head, out ushort island)
    {
        island = 0;
        if (ship.Columns.Length == 0)
            return Ways.None;
        const float reacts = StopsIn / 2f / SimConfig.TickRate + 2f / SimConfig.TickRate, near = 0.3f;
        Vector3 Ahead(Vector3 speed, Vector3 wish) => speed * reacts + (wish.Length() > 0.01f ? Vector3.Normalize(wish) * near : default);
        Vector3 level = Ahead(at.Speed with { Y = 0f }, want with { Y = 0f }), upright = Ahead(new(0f, at.Speed.Y, 0f), new(0f, want.Y, 0f));
        float turned = at.Spin * reacts + MathF.Sign(turn) * 0.02f;
        var here = Touches(ship, at, head, out island);
        var place = at;
        bool Any(Vector3 by, float yaw) => Touches(ship, new Placed(place.Middle + by, place.Yaw + yaw, place.Speed, place.Spin), head, out _) is var there && (there.Hits > here.Hits || there.Closed > here.Closed);
        if (level == default && upright == default && turned == 0f || !Any(level + upright, turned))
            return Ways.None;
        var blocked = Ways.None;
        if (level != default && Any(level, 0f))
            blocked |= Ways.Level;
        if (upright != default && Any(upright, 0f))
            blocked |= Ways.Upright;
        if (turned != 0f && Any(default, turned))
            blocked |= Ways.Turning;
        // Only all of it together is too much.
        return blocked == Ways.None ? Ways.Level | Ways.Turning : blocked;
    }

    /// <summary>Changes what a ship is meant to do to what it can do here. Returns a last stretch before it stops, if it is about to run into something.</summary>
    private ShipLeg? KeepClear(Ship ship, ref ShipWish wish, ref bool news, uint head)
    {
        if (head < ship.StopsAt)
            return null;
        var at = ship.Frame.Last.PlacedAt(head, Frames);
        Vector3 want = at.Out(wish.Speed);
        bool still = at.Speed == default && at.Spin == 0f && want == default && wish.Spin == 0f;
        // One that nobody steers and that can't sink any further lies still as well, but goes on trying.
        bool lies = at.Speed == default && at.Spin == 0f && ship.Empty > GoesOn && (ship.Blocked & Ways.Upright) != 0;
        // Something may come its way even then.
        if ((still || lies) && (CurrentTick + ship.Id) % 6 != 0)
        {
            wish = default;
            return null;
        }
        var (low, high) = Cliffs;
        if (at.Middle.Y > high + Highest && want.Y > 0f)
            want.Y = 0f;
        if (at.Middle.Y < low - Deepest && want.Y < 0f && ship.Steers.Height < 0 && !ship.Sinks)
            want.Y = 0f;
        var blocked = BlockedWays(ship, at, want, wish.Spin, head, out ushort island);
        if (island != 0 && ship.Tied < 0 && Islands?.All.GetValueOrDefault(island) is { } comes)
        {
            var on = new ShipWish(at.In(comes.Frame.VelocityAt(head) with { Y = 0f } + WayOut(ship, at, want, head, comes)), 0f);
            news |= ship.Blocked != Ways.Level || Vector3.Distance(on.Speed, ship.Wish.Speed) > 0.5f;
            (wish, ship.Blocked) = (on, Ways.Level);
            return null;
        }
        news |= blocked != ship.Blocked;
        ship.Blocked = blocked;
        if ((blocked & Ways.Level) != 0)
            want = want with { X = 0f, Z = 0f };
        if ((blocked & Ways.Upright) != 0)
            want.Y = 0f;
        wish = new ShipWish(at.In(want), (blocked & Ways.Turning) != 0 ? 0f : wish.Spin);
        Vector3 keeps = at.Speed;
        if ((blocked & Ways.Level) != 0)
            keeps = keeps with { X = 0f, Z = 0f };
        if ((blocked & Ways.Upright) != 0)
            keeps.Y = 0f;
        float spins = (blocked & Ways.Turning) != 0 ? 0f : at.Spin;
        // What little is left goes the usual way.
        if (Vector3.Distance(keeps, at.Speed) < 0.05f && MathF.Abs(spins - at.Spin) < 0.01f)
            return null;
        ship.StopsAt = head + StopsIn;
        return Change(ship, at, head, ship.Frame.Last.Parent, keeps, spins, StopsIn);
    }

    /// <summary>How a ship gets away from an island that it touches: the way it is steered, or else out to the side, or else up, whichever helps.</summary>
    private Vector3 WayOut(Ship ship, Placed at, Vector3 want, uint head, WorldIslands.Island from)
    {
        var away = (at.Middle - from.Frame.PositionAt(head)) with { Y = 0f };
        Vector3 aside = (away.Length() > 0.1f ? Vector3.Normalize(away) : Vector3.UnitX) * Shoves, up = Vector3.UnitY * Shoves;
        int here = Touches(ship, at, head, out _).Hits;
        int After(Vector3 way) => Touches(ship, new Placed(at.Middle + Vector3.Normalize(way) * MathF.Max(1f, way.Length() * 0.2f), at.Yaw, at.Speed, at.Spin), head, out _).Hits;
        if (want.Length() > 0.1f && After(want) < here)
            return want;
        int beside = After(aside);
        return beside < here || beside == here && After(up) >= here ? aside : up;
    }

    /// <summary>A stretch at whose end a ship is this fast in the world, whatever it can do otherwise.</summary>
    private ShipLeg Change(Ship ship, in Placed at, uint head, ushort parent, Vector3 speed, float spin, byte lasts)
    {
        var on = Frames.At(parent, head);
        float over = lasts / (float)SimConfig.TickRate;
        return new ShipLeg(head, parent, at.Middle - on.Middle, at.Yaw, at.Speed - on.Speed, at.Spin, (speed - at.Speed) / over, (spin - at.Spin) / over, lasts);
    }

    private static void Decide(Ship ship, in ShipLeg leg, uint now)
    {
        ship.Frame.Add(leg);
        ship.Told.Add((leg, now));
    }

    // --- Tying up -------------------------------------------------------------------------------

    /// <summary>What a ship could be tied to where it is: an island, 0 for the land, or null.</summary>
    private int? Shore(Ship ship, uint head)
    {
        var at = ship.Frame.Last.PlacedAt(head, Frames);
        var (least, most) = ship.Frame.Box;
        var beside = IslandBeside(at.Middle, (most - least).Length() + TieReach, head);
        int? found = null;
        foreach (var way in new[] { new Vector3(0f, -1f, 0f), Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
            // Every cell is 3 m wide, so that nothing is missed in between.
            foreach (float far in new[] { TieReach / 2f, TieReach })
                if (Meets(at.Out(way) * far) is { } it && (found == null || it > 0))
                    found = it;
        return found is { } to && (at.Speed - Frames.At((ushort)to, head).Speed).Length() < TieSpeed && !(to > 0 && Leaves((ushort)to, head)) ? found : null;

        int? Meets(Vector3 by)
        {
            foreach (var column in ship.Columns)
            {
                var box = at.ToWorld(column);
                box = box with { Center = box.Center + by };
                if (beside != null && beside.Shape.Meets(box with { Center = box.Center - beside.Frame.PositionAt(head) }))
                    return beside.Id;
                if (_collision.Blocks(box, out ushort island))
                    return island;
                if (_terrain!.Map.HeightAt(box.Center.X, box.Center.Z) > box.Center.Y - box.Size.Y / 2f)
                    return 0;
            }
            return null;
        }
    }

    /// <summary>Whether an island will soon be gone, and with it whatever is tied to it.</summary>
    private bool Leaves(ushort id, uint head) => Islands?.All.GetValueOrDefault(id) is not { } island || island.Frame.FallsAt != 0 && head >= island.Frame.FallsAt || head + SimConfig.TickRate >= island.LostAt;

    private bool OnTie(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        if (p.State.Burden != Burden.Helm || !_ships.TryGetValue(p.State.Frame, out var ship) || !MayHaul(p))
            return true;
        uint head = CurrentTick + ShipHelm.Lead;
        if (ship.Tied >= 0)
        {
            Untie(ship, head);
            return true;
        }
        if (Shore(ship, head) is not { } to)
        {
            Refuse(p, BuildProblem.NoShore);
            return true;
        }
        if (head <= ship.Frame.Last.Start)
            head = ship.Frame.Last.Start + 1;
        var at = ship.Frame.Last.PlacedAt(head, Frames);
        // Whoever still holds the throttle has to let go of it first, or it would fly off again at once.
        (ship.Tied, ship.Throttle, ship.Notched) = (to, 0f, true);
        ship.Wheel.Straighten();
        // As short as before anything that is in the way, because nothing looks out for that from here on.
        Decide(ship, Change(ship, at, head, (ushort)to, Frames.At((ushort)to, head).Speed, 0f, StopsIn), CurrentTick);
        ship.StopsAt = head + SimConfig.TickRate;
        ship.Moored = AtPost(ship);
        return true;
    }

    private void Untie(Ship ship, uint head)
    {
        ship.Tied = -1;
        if (ship.Frame.Last.Parent == 0)
            return;
        head = Math.Max(head, ship.Frame.Last.Start + 1);
        var at = ship.Frame.Last.PlacedAt(head, Frames);
        Decide(ship, new ShipLeg(head, 0, at.Middle, at.Yaw, at.Speed, at.Spin, default, 0f, 0), CurrentTick);
    }

    // --- Lost -----------------------------------------------------------------------------------

    /// <summary>Unties ships from islands that end, and loses those that are too far down.</summary>
    private void LoseShips()
    {
        uint head = CurrentTick + ShipHelm.Lead;
        List<Ship>? lost = null, left = null;
        foreach (var ship in _ships.Values)
        {
            if (ship.Tied > 0 && Leaves((ushort)ship.Tied, head))
                Untie(ship, head);
            if (ship.Frame.PlacedAt(CurrentTick, Frames).Middle.Y < _options.VoidHeight)
                (lost ??= []).Add(ship);
            else if (ship.Tied < 0 && ship.Empty > GivenUp && !People.Any(p => p.State.Frame == ship.Id))
                (left ??= []).Add(ship);
        }
        foreach (var ship in left ?? [])
            Scrap(ship);
        foreach (var ship in lost ?? [])
            LoseShip(ship, DeathCause.Void);
    }
}
