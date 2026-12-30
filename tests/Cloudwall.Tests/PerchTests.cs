using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What tame flying animals do without a rider: they stay near their owner, high up, and come when called.</summary>
public sealed class PerchTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly FlyerKind Kind = new(3);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-perches").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly Flora Flora = new TerrainMap(GatherTests.Land).Flora;

    /// <summary>Beside a tree with none that is higher around it.</summary>
    private static (PropId Id, Prop Tree, Vector3 Beside) Lonely()
    {
        var land = GatherTests.Land;
        foreach (var start in land.Starts)
            for (float away = 40f; away < 400f; away += 9f)
                for (int i = 0; i < 24; i++)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.Tau / 24f);
                    float x = start.X + sin * away, z = start.Z + cos * away;
                    var near = Flora.StandingNear(x, z, 60f).Where(p => p.Prop.IsTree).ToList();
                    if (near.Count != 1 || Vector2.Distance(new(near[0].Prop.Position.X, near[0].Prop.Position.Z), new(x, z)) is not (> 5f and < 12f))
                        continue;
                    var at = new Vector3(x, land.SurfaceAt(x, z), z);
                    // On ground that is about even
                    if (float.IsNaN(at.Y) || Enumerable.Range(0, 48).Any(k => MathF.SinCos(k * 0.785f) is var (s, c) && !(MathF.Abs(land.SurfaceAt(x + s * (4 + k / 2), z + c * (4 + k / 2)) - at.Y) < 3f)))
                        continue;
                    return (near[0].Id, near[0].Prop, at);
                }
        throw new InvalidOperationException("no lonely tree");
    }

    private static Vector3 Top(Prop tree) => tree.Perch(GatherTests.Land.BiomeAt((int)tree.Position.X, (int)tree.Position.Z));

    private static Vector3 Bird(Session s) => s.Objects.PoseOf(Assert.Single(s.Objects.Flyers))!.Value.Position;

    private static uint Tame(Session s, Vector3 at, string owner = "ann", FlyerKind? kind = null) =>
        s.Objects.AddFlyer(0, new ObjectPose(at, Quaternion.Identity), kind ?? Kind, owner, 50f, holds: true);

    /// <summary>Goes on until nothing is in the air.</summary>
    private static void Settle(Session s, int most = 900)
    {
        for (int i = 0; i < most && (i < 5 || s.Server.TameFlights.Any()); i++)
            s.Run(1);
        Assert.Empty(s.Server.TameFlights);
    }

    [Fact]
    public void One_that_waits_on_a_ship_flies_off_when_that_is_gone()
    {
        var s = new Session(CombatTests.Field, data: Data, tame: false);
        s.Join("Ben");
        var ship = s.Server.AddPirates(new Vector3(s.Map.Land.EdgeRadius(1f, 0f) + 300f, 60f, 0f), 0f, "sloop")!;
        s.Run(5);
        s.Objects.AddFlyer(ship.Id, new ObjectPose(new Vector3(0f, 12f, 0f), Quaternion.Identity), Kind, "ann", 50f, holds: true);
        // Nobody is anywhere near, so the ship is taken out of the world after a minute.
        for (int i = 0; i < 80 && s.Server.PirateShips.Any(); i++)
            s.Run(30);
        Assert.Empty(s.Server.PirateShips);
        Settle(s, 3600);
        uint bird = Assert.Single(s.Objects.Flyers);
        Assert.Equal((0, "ann"), (s.Objects.FrameOf(bird), s.Objects.FlyerOf(bird).Owner));
    }

    [Fact]
    public void It_sits_on_the_highest_tree_nearby_and_stays_there()
    {
        var (_, tree, beside) = Lonely();
        var s = new Session(beside, data: Data);
        var ann = s.Join("Ann");
        Tame(s, beside + new Vector3(2f, 0f, 0f));
        s.Run(90);
        Assert.Empty(s.Server.TameFlights);
        s.Run(300);
        Settle(s);
        Assert.InRange(Vector3.Distance(Bird(s), Top(tree)), 0f, 0.1f);
        uint id = s.Objects.Flyers.Single();
        s.Run(1500);
        Assert.Equal(id, Assert.Single(s.Objects.Flyers));
        Assert.Equal(("ann", true), (s.Objects.FlyerOf(id).Owner, s.Objects.FlyerOf(id).Health >= 50f));
        // Whoever draws it knew of the flight.
        Assert.Equal(Kind.Seed, Assert.Single(ann.Flights.Values).Seed);
    }

    [Fact]
    public void It_comes_down_when_called_waits_and_goes_back_up()
    {
        var (_, tree, beside) = Lonely();
        var s = new Session(beside, data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        var news = new List<FlyerNews>();
        ann.FlyerTold += (what, _, _) => news.Add(what);
        ben.FlyerTold += (what, _, _) => news.Add(what);
        Tame(s, Top(tree));
        s.Run(20);
        ben.CallBird();
        s.Run(5);
        Assert.Equal([FlyerNews.Unheard], news);
        Assert.Empty(s.Server.TameFlights);
        ann.CallBird();
        s.Run(5);
        Assert.Equal([FlyerNews.Unheard, FlyerNews.Comes], news);
        // Once more on its way changes nothing.
        var flight = Assert.Single(s.Server.TameFlights);
        s.Run(20);
        ann.CallBird();
        s.Run(5);
        Assert.Equal(flight, Assert.Single(s.Server.TameFlights));
        Settle(s);
        Vector3 me = s.Server.StateOf(ann.LocalId)!.Value.Position;
        Assert.InRange(Vector3.Distance(Bird(s), me), 1f, 4.5f);
        s.Run(30 * 30);
        Assert.InRange(Vector3.Distance(Bird(s), me), 1f, 4.5f);
        // Nobody got on.
        s.Run(20 * 30);
        Settle(s);
        Assert.InRange(Vector3.Distance(Bird(s), Top(tree)), 0f, 0.1f);
    }

    [Fact]
    public void It_can_be_ridden_after_it_came()
    {
        var (_, tree, beside) = Lonely();
        var s = new Session(beside, data: Data) { Predicts = true };
        var ann = s.Join("Ann");
        Tame(s, Top(tree));
        ann.CallBird();
        s.Run(5);
        Settle(s);
        s.Run(20);
        ann.Mount(s.Objects.Flyers.Single());
        s.Run(10);
        // Up to 2.6 m to the side is within reach, or else a step nearer.
        if (ann.Predicted.Burden != Burden.Flyer)
        {
            s.Server.MoveTo(ann.LocalId, Bird(s) + new Vector3(1f, 0.1f, 0f));
            s.Run(10);
            ann.Mount(s.Objects.Flyers.Single());
            s.Run(10);
        }
        Assert.Equal((Burden.Flyer, Kind.Seed), (ann.Predicted.Burden, ann.Predicted.Flyer));
        Assert.Empty(s.Objects.Flyers);
        s.Run(300);
        Assert.Empty(s.Server.TameFlights);
    }

    [Fact]
    public void It_follows_its_owner_and_nobody_else()
    {
        var (_, tree, beside) = Lonely();
        var s = new Session(beside, data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        Tame(s, Top(tree));
        s.Run(400);
        Vector3 there = beside + Vector3.Normalize(new Vector3(-beside.X, 0f, -beside.Z)) * 120f;
        there.Y = GatherTests.Land.SurfaceAt(there.X, there.Z);
        s.Server.MoveTo(ben.LocalId, there);
        s.Run(300);
        Assert.InRange(Vector3.Distance(Bird(s), Top(tree)), 0f, 0.1f);
        s.Server.MoveTo(ann.LocalId, there);
        s.Run(100);
        Settle(s);
        Assert.InRange(Vector2.Distance(new(Bird(s).X, Bird(s).Z), new(there.X, there.Z)), 0f, 20f);
        Assert.True(Bird(s).Y >= there.Y - 0.5f);
    }

    [Fact]
    public void It_finds_something_else_when_its_tree_is_felled()
    {
        var (id, tree, beside) = Lonely();
        var s = new Session(beside, data: Data);
        s.Join("Ann");
        Tame(s, Top(tree));
        s.Run(100);
        s.Map.Flora.Remove(id);
        s.Run(30);
        for (int i = 0; i < 900 && s.Objects.Flyers.Select(f => s.Objects.PoseOf(f)!.Value.Position).Append(new(0f, 1e6f, 0f)).First().Y > tree.Position.Y + 4f; i++)
            s.Run(1);
        Assert.True(Bird(s).Y < tree.Position.Y + 4f, $"{Bird(s)}, tree at {tree.Position}");
    }

    [Fact]
    public void The_server_may_stop_while_it_flies()
    {
        var (_, tree, beside) = Lonely();
        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(beside, store, Data);
            s.Join("Ann");
            Tame(s, beside + new Vector3(2f, 0f, 0f));
            for (int i = 0; i < 600 && !s.Server.TameFlights.Any(); i++)
                s.Run(1);
            s.Run(20);
            Assert.Single(s.Server.TameFlights);
            Assert.Empty(s.Objects.Flyers);
            s.Server.SaveNow();
            store.Flush();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(beside, store, Data);
            Assert.InRange(Vector3.Distance(Bird(s), Top(tree)), 0f, 0.1f);
            Assert.False(s.Objects.IsMoving(s.Objects.Flyers.Single()));
            Assert.Equal("ann", s.Objects.FlyerOf(s.Objects.Flyers.Single()).Owner);
        }
    }

    [Fact]
    public void The_one_ridden_last_goes_along_and_the_others_wait()
    {
        var (_, tree, beside) = Lonely();
        var s = new Session(beside, data: Data) { Predicts = true };
        var ann = s.Join("Ann");
        uint first = Tame(s, beside + new Vector3(1.2f, 0f, 0f));
        Tame(s, beside + new Vector3(-6f, 0f, 0f), kind: new FlyerKind(99));
        ann.Mount(first);
        s.Run(10);
        Assert.Equal(Burden.Flyer, ann.Predicted.Burden);
        ann.PutDown();
        s.Run(60);
        Assert.Equal(2, s.Objects.Flyers.Count());
        s.Run(50 * 30);
        Settle(s);
        var top = s.Objects.Flyers.MaxBy(f => s.Objects.PoseOf(f)!.Value.Position.Y);
        Assert.Equal(Kind.Seed, s.Objects.FormOf(top)!.Value.Flyer.Seed);
        Assert.InRange(Vector3.Distance(s.Objects.PoseOf(top)!.Value.Position, Top(tree)), 0f, 0.1f);
        Assert.Equal(2, s.Objects.Flyers.Count());
    }

    [Fact]
    public void Its_flight_is_smooth_even_onto_a_ship_that_moves()
    {
        var frames = new FrameTable();
        frames.Set(new MovingFrame(3, new Vector3(60f, 20f, 0f), new Vector3(2f, 0f, 0f), 0, 60f, 30f, 60f));
        var flight = new TameFlight(1, 5, 0, new(0f, 5f, 0f), 3, new(4f, 1f, 2f), 1f, 1000, TameFlight.TicksFor(130f), 8f);
        Assert.InRange(Vector3.Distance(flight.PositionAt(frames, 1000), new(0f, 5f, 0f)), 0f, 0.01f);
        Assert.InRange(Vector3.Distance(flight.PositionAt(frames, flight.Ends), frames.At(3, flight.Ends).ToWorld(flight.End)), 0f, 0.01f);
        for (uint t = 1000; t < flight.Ends; t++)
            Assert.InRange(Vector3.Distance(flight.PositionAt(frames, t), flight.PositionAt(frames, t + 1)) * 30f, 0f, 32f);
    }
}

/// <summary>Telling a whistle from everything else that a microphone picks up.</summary>
public sealed class WhistleTests
{
    private const int Rate = 16000, Piece = 320;

    /// <summary>How often it hears a whistle in some seconds of sound.</summary>
    private static int Heard(float seconds, Func<double, double> sound)
    {
        var ear = new WhistleEar(Rate);
        var piece = new float[Piece];
        int heard = 0;
        for (int i = 0; i < seconds * Rate / Piece; i++)
        {
            for (int k = 0; k < Piece; k++)
                piece[k] = (float)sound((i * Piece + k) / (double)Rate);
            heard += ear.Hears(piece) ? 1 : 0;
        }
        return heard;
    }

    [Theory]
    [InlineData(1000, 0)]
    [InlineData(1600, 900)]
    [InlineData(3500, -2000)]
    public void Hears_whistles_of_any_height_once_each(double from, double rises)
    {
        var random = new Random(1);
        double Noise() => (random.NextDouble() - 0.5) * 0.02;
        double Whistle(double t) => t is > 0 and < 0.5 ? 0.15 * Math.Sin(Math.Tau * (from * t + rises * t * t)) : 0;
        Assert.Equal(1, Heard(3f, t => Whistle(t - 0.3) + Noise()));
        Assert.Equal(2, Heard(4f, t => Whistle(t - 0.3) + Whistle(t - 2) + Noise()));
        Assert.Equal(0, Heard(3f, t => 0.02 * Whistle(t - 0.3)));
    }

    [Fact]
    public void Hears_none_in_voices_hisses_and_silence()
    {
        var random = new Random(2);
        Assert.Equal(0, Heard(5f, _ => 0));
        Assert.Equal(0, Heard(5f, _ => (random.NextDouble() - 0.5) * 0.4));
        // Vowels: many tones at once, loudest where the mouth resonates
        foreach (double pitch in new[] { 100.0, 160, 230, 320 })
            foreach (var (first, second) in new[] { (300.0, 2300.0), (700.0, 1200.0), (350.0, 800.0), (500.0, 1700.0) })
                Assert.True(0 == Heard(2f, t => Enumerable.Range(1, 14).Sum(n => 0.12 / (1 + Math.Pow((n * pitch - first) / 120, 2)) * Math.Sin(Math.Tau * n * pitch * t) + 0.05 / (1 + Math.Pow((n * pitch - second) / 160, 2)) * Math.Sin(Math.Tau * n * pitch * t + n))), $"{pitch} {first} {second}");
        // A click or a beep that is too short
        Assert.Equal(0, Heard(2f, t => t is > 0.5 and < 0.6 ? 0.2 * Math.Sin(Math.Tau * 2000 * t) : 0));
    }
}
