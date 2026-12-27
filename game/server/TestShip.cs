using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>For checks: a ship of 60 pieces that nobody built, which flies in curves, climbs, sinks, stops and turns on the spot.</summary>
public static class TestShip
{
    /// <summary>How high its upper deck is. Below it is a cabin, whose door looks ahead.</summary>
    public const float Upper = PieceForm.Grid;

    public static IEnumerable<(string Item, Place At)> Pieces()
    {
        for (int z = -4; z <= 4; z++)
            for (int x = -1; x <= 1; x++)
                yield return (x == 0 ? "keel" : "wood_floor", new Place(x, 0, z));
        for (int x = -1; x <= 1; x++)
        {
            yield return (x == 0 ? "wood_doorway" : "wood_wall", new Place(x, 0, 2));
            yield return ("wood_window", new Place(x, 0, 5));
            yield return ("wood_window", new Place(x, 0, -4));
            for (int z = 2; z <= 4; z++)
                yield return ("wood_floor", new Place(x, 1, z));
        }
        for (int z = 2; z <= 4; z++)
        {
            yield return ("wood_wall", new Place(-1, 0, z, 1));
            yield return ("wood_wall", new Place(2, 0, z, 1));
        }
        for (int z = -4; z <= 0; z++)
            yield return ("wood_window", new Place(-1, 0, z, 1));
        yield return ("wood_stairs", new Place(1, 0, 1, 2));
        yield return ("chest", new Place(-1, 0, 0, 1));
        yield return ("wood_pillar", new Place(0, 0, -2));
        yield return ("wood_pillar", new Place(1, 0, -2));
    }

    public static List<(PieceKind Kind, Place At)> Plan(GameData data) => [.. Pieces().OrderBy(p => p.At.Z != 0 ? Math.Abs(p.At.Z) : -1).ThenBy(p => p.Item != "keel").Select(p => (data.PieceOf(data.Find(p.Item))!, p.At))];

    /// <summary>The smallest one that people would build to travel, with an engine as well.</summary>
    public static List<(PieceKind Kind, Place At)> Small(GameData data) => [.. new (string, Place)[]
    {
        ("keel", default), ("keel", new(0, 0, 1)), ("keel", new(0, 0, 2)), ("wood_floor", new(-1, 0, 0)), ("wood_floor", new(1, 0, 0)), ("wood_floor", new(-1, 0, 1)), ("wood_floor", new(1, 0, 1)),
        ("wood_pillar", new(-1, 0, 0)), ("wood_pillar", new(2, 0, 0)), ("wood_pillar", new(-1, 0, 2)), ("wood_pillar", new(2, 0, 2)),
        ("balloon", new(-1, 1, 0)), ("balloon", new(1, 1, 0)), ("balloon", new(-1, 1, 1)), ("balloon", new(1, 1, 1)),
        ("sail", default), ("helm", new(0, 0, 1)), ("engine", new(0, 0, 2)), ("chest", new(-1, 0, 1, 1)),
    }.Select(p => (data.PieceOf(data.Find(p.Item1))!, p.Item2))];

    /// <summary>What it does at a tick, over and over.</summary>
    public static ShipWish Fly(uint tick) => (tick / SimConfig.TickRate % 40) switch
    {
        < 12 => new(new NVector3(0f, 1.5f, -8f), 0.3f),
        < 17 => new(new NVector3(0f, 0f, -12f), 0f),
        < 29 => new(new NVector3(0f, -1.5f, -8f), -0.3f),
        < 33 => default,
        _ => new(default, 0.35f),
    };

    // --- Without a network ----------------------------------------------------------------------

    /// <summary>People stand on it for an hour, others walk, jump and climb all over it, and moving ten of them must not take long.</summary>
    public static bool Try(GodotCollision collision, GameData data)
    {
        var plan = Plan(data);
        ShipFrame Ship(ushort number, NVector3 at)
        {
            var hull = new BuildingMap(data.Hulls);
            var home = hull.Open(number, ShipFrame.Corner, 0f);
            uint id = 1;
            foreach (var (kind, place) in plan)
                hull.Add(home, new Piece(id++, kind, place));
            var ship = new ShipFrame((ushort)(ShipFrame.FirstId + number)) { Hull = hull };
            ship.Add(new ShipLeg(1, 0, at, 0.4f, default, 0f, default, 0f, 0));
            return ship;
        }
        static void Steer(ShipFrame ship, uint tick, FrameTable frames)
        {
            uint head = tick + ShipHelm.Lead;
            if (ShipHelm.Next(ship.Last, head, Fly(head), Fly(head) != Fly(head - 1), new ShipLimits(), frames) is { } leg)
                ship.Add(leg);
        }
        var frames = new FrameTable();
        var one = Ship(0, new NVector3(1800f, 300f, -900f));
        frames.SetShip(one);
        PlayerInput Input(uint tick, float yaw, int ahead, Buttons buttons) => new(tick, 0, (sbyte)ahead, (ushort)(int)MathF.Round(MathF.IEEERemainder(yaw, MathF.Tau) / PlayerInput.YawToRadians), buttons);

        // Standing: on the deck, on the stairs, against a wall, in a corner of the cabin and upstairs.
        NVector3[] spots = [new(0f, 0.02f, -6f), new(3f, 1.4f, 2.9f), new(-4.0f, 0.02f, -9f), new(-4.0f, 0.02f, 13f), new(2f, Upper + 0.02f, 9f), new(3f, 0.02f, -3f)];
        var standing = spots.Select(at => new MoveState { Frame = one.Id, Position = at }).ToArray();
        var settled = new NVector3[spots.Length];
        const uint hour = 3600 * SimConfig.TickRate, soon = 60;
        float crept = 0f;
        var clock = Stopwatch.StartNew();
        for (uint tick = 1; tick <= hour; tick++)
        {
            Steer(one, tick, frames);
            collision.PlaceFrames(frames, tick);
            for (int i = 0; i < standing.Length; i++)
            {
                Locomotion.Step(ref standing[i], Input(tick, 0f, 0, Buttons.None), collision, frames, tick);
                if (tick == soon)
                    settled[i] = standing[i].Position;
            }
        }
        for (int i = 0; i < standing.Length; i++)
        {
            float moved = standing[i].Frame == one.Id ? NVector3.Distance(standing[i].Position, settled[i]) : float.PositiveInfinity;
            crept = MathF.Max(crept, moved);
            GD.Print($"[ship] stood at {settled[i]} and moved {moved * 1000f:0.0} mm in an hour");
        }
        GD.Print($"[ship] an hour of {standing.Length} people took {clock.Elapsed.TotalSeconds:0.0} s");

        // Moving about, never told to stay aboard.
        var random = new Random(3);
        int through = 0, climbs = 0, jumps = 0, overboard = 0, upstairs = 0;
        const int people = 40;
        var walking = new MoveState[people];
        var yaws = new float[people];
        void Board(int i) => (walking[i], yaws[i]) = (new MoveState { Frame = one.Id, Position = new NVector3(random.NextSingle() * 6f - 3f, 0.05f, random.NextSingle() * 10f - 10f), Stamina = Locomotion.MaxStamina }, random.NextSingle() * MathF.Tau);
        for (int i = 0; i < people; i++)
            Board(i);
        for (uint tick = hour + 1; tick <= hour + 600 * SimConfig.TickRate; tick++)
        {
            Steer(one, tick, frames);
            collision.PlaceFrames(frames, tick);
            for (int i = 0; i < people; i++)
            {
                ref var s = ref walking[i];
                if (random.Next(45) == 0)
                    yaws[i] = random.NextSingle() * MathF.Tau;
                var before = s;
                Locomotion.Step(ref s, Input(tick, yaws[i], 127, random.Next(25) == 0 ? Buttons.Jump : random.Next(3) == 0 ? Buttons.Sprint : Buttons.None), collision, frames, tick);
                climbs += s.Climbing && !before.Climbing ? 1 : 0;
                jumps += !s.Grounded && before.Grounded ? 1 : 0;
                upstairs += s.Position.Y > Upper - 0.1f && before.Position.Y <= Upper - 0.1f ? 1 : 0;
                bool Over(NVector3 at) => at.X is > -4.2f and < 4.2f && at.Z is > -13.2f and < 13.2f;
                bool Under(NVector3 at) => at.X is > -4.2f and < 4.2f && at.Z is > 4.8f and < 13.2f;
                if (s.Frame == one.Id && Over(before.Position) && Over(s.Position) && (before.Position.Y > -0.15f && s.Position.Y < -0.3f
                    || Under(before.Position) && Under(s.Position) && before.Position.Y > Upper - 0.15f && s.Position.Y < Upper - 0.3f))
                {
                    through++;
                    GD.Print($"[ship] THROUGH the deck: {before.Position} {before.Flags} {before.Velocity} -> {s.Position} {s.Flags}");
                }
                if (s.Frame != one.Id || s.Position.Y < -3f)
                {
                    overboard++;
                    Board(i);
                }
            }
        }
        GD.Print($"[ship] {people} people moved about for ten minutes: through={through} jumps={jumps} climbs={climbs} upstairs={upstairs} overboard={overboard}");

        // Players' computers go back up to this many steps when the server disagrees.
        const int replayed = 8;
        var many = new FrameTable();
        for (ushort i = 0; i < 10; i++)
            many.SetShip(Ship(i, new NVector3(1800f + i * 40f, 300f, -900f)));
        for (uint tick = 1; tick < 300; tick++)
            foreach (var ship in many.Ships)
                Steer(ship, tick, many);
        var me = new MoveState { Frame = ShipFrame.FirstId, Position = spots[0] };
        collision.PlaceFrames(many, 200);
        var took = new List<double>();
        for (int round = 0; round < 200; round++)
        {
            clock.Restart();
            for (uint k = 0; k < replayed; k++)
            {
                collision.PlaceFrames(many, 250 + k);
                Locomotion.Step(ref me, Input(k, 0.5f, 60, Buttons.None), collision, many, 250 + k);
            }
            took.Add(clock.Elapsed.TotalMilliseconds);
        }
        took.Sort();
        double most = took[took.Count * 95 / 100];
        GD.Print($"[ship] {replayed} steps with 10 ships: {took[took.Count / 2]:0.00} ms, 95% within {most:0.00} ms");
        collision.PlaceFrames(new FrameTable(), 0);
        bool good = crept < 0.01f && through == 0 && climbs > 20 && upstairs > 20 && most < 2.0;
        GD.Print($"[ship] RESULT {(good ? "good" : "BAD")} crept={crept * 1000f:0.0}mm through={through} replay={most:0.00}ms");
        return good;
    }
}
