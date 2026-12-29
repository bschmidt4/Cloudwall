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

/// <summary>Animals that fly: wild ones, winning them over, and riding them.</summary>
public sealed class FlyerTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly FlatCollision Floor = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-flyers").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private const float Below = Locomotion.FlyerBelow;

    // --- What they are ---------------------------------------------------------------------------

    [Fact]
    public void Each_one_is_different()
    {
        var all = Enumerable.Range(0, 2000).Select(i => new FlyerKind((uint)(i * 7919) % FlyerKind.Seeds)).ToList();
        Assert.All(all, k =>
        {
            Assert.InRange(k.Speed, FlyerKind.LeastSpeed, FlyerKind.MostSpeed);
            Assert.InRange(k.Climb, 3f, 7f);
            Assert.InRange(k.Breath, 60 * 30, 180 * 30);
            Assert.InRange(k.Health, 80, 200);
            Assert.Equal(k, k.Form.Flyer);
            Assert.Equal(k.Form, ObjectForm.From((byte)ObjectKind.Flyer, k.Form.Details));
        });
        Assert.True(all.Select(k => (k.Speed, k.Climb, k.Breath, k.Health)).Distinct().Count() > 1990);
        Assert.InRange(all.Average(k => k.Speed), 17.5f, 18.5f);
        Assert.True(all.Select(k => k.Name).Distinct().Count() > 300);
        // Neighboring numbers have nothing in common.
        Assert.True(Enumerable.Range(0, 100).Average(i => MathF.Abs(new FlyerKind((uint)i).Hue - new FlyerKind((uint)i + 1).Hue)) > 0.25f);
    }

    [Fact]
    public void It_never_throws_itself_the_same_way_twice()
    {
        for (uint seed = 0; seed < 200; seed++)
        {
            var ways = Enumerable.Range(0, Locomotion.BuckTurns).Select(new FlyerKind(seed).LeanAt).ToList();
            Assert.All(ways.Zip(ways.Skip(1)), w => Assert.NotEqual(w.First, w.Second));
            Assert.All(ways, w => Assert.Equal(1f, w.Length()));
        }
    }

    [Fact]
    public void A_wild_one_flies_smoothly_and_finds_back_to_its_circle()
    {
        var frames = new FrameTable();
        frames.Set(new MovingFrame(3, new Vector3(500f, 20f, 0f), new Vector3(1f, 0f, 0f), 0, 60f, 30f, 60f));
        foreach (float radius in new[] { 74f, -16f })
        {
            var one = new WildFlyer(1, 5, 3, new Vector3(0f, 5f, 0f), radius, 0.3f);
            for (uint t = 1_000_000; t < 1_002_000; t++)
                Assert.InRange(Vector3.Distance(one.PositionAt(frames, t), one.PositionAt(frames, t + 1)) * 30f, 7f, 13f);
            Vector3 thrown = one.PositionAt(frames, 1_000_000) + new Vector3(40f, 10f, -20f);
            var back = one.ReturnsFrom(thrown, frames, 1_000_000);
            Assert.InRange(Vector3.Distance(back.PositionAt(frames, 1_000_000), thrown), 0f, 0.1f);
            Assert.InRange(Vector3.Distance(back.PositionAt(frames, 1_000_300), one.PositionAt(frames, 1_000_300)), 0f, 0.1f);
            for (uint t = 1_000_000; t < 1_000_300; t++)
                Assert.InRange(Vector3.Distance(back.PositionAt(frames, t), back.PositionAt(frames, t + 1)) * 30f, 0f, 24f);
        }
    }

    // --- Flying ----------------------------------------------------------------------------------

    private static MoveState On(FlyerKind kind, float height, ushort buck = 0) => new()
    {
        Burden = Burden.Flyer, Flyer = kind.Seed, FlyerBreath = kind.Breath, FlyerHealth = 100, Buck = buck, Position = new(0f, height, 0f), AirTicks = byte.MaxValue,
    };

    private static readonly FlyerKind Kind = new(12345);

    private static void Fly(ref MoveState s, int ticks, float x = 0f, float y = 0f, Buttons buttons = Buttons.None, float yaw = 0f)
    {
        for (int i = 0; i < ticks; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, x, y, yaw, buttons), Floor, new FrameTable(), i);
    }

    [Fact]
    public void It_goes_where_its_rider_looks()
    {
        var s = On(Kind, 100f);
        Fly(ref s, 120, y: 1f, buttons: Buttons.Sprint, yaw: MathF.PI / 2f);
        Assert.Equal(-Kind.Speed, s.Velocity.X, 0.1f);
        Assert.Equal(100f, s.Position.Y, 0.01f);
        Fly(ref s, 120, y: -1f, yaw: MathF.PI / 2f);
        Assert.Equal(0f, s.Velocity.Length(), 0.01f);
        float from = s.Position.Y;
        Fly(ref s, 90, buttons: Buttons.Jump);
        Assert.Equal(Kind.Climb, s.Velocity.Y, 0.01f);
        Assert.InRange(s.Position.Y - from, Kind.Climb * 2.5f, Kind.Climb * 3f);
        Fly(ref s, 900, buttons: Buttons.Drop);
        Assert.True(s.Grounded);
        Assert.Equal(Below, s.Position.Y, 0.05f);
        // And up again
        Fly(ref s, 60, buttons: Buttons.Jump);
        Assert.True(!s.Grounded && s.Position.Y > 4f);
    }

    [Fact]
    public void It_gets_out_of_breath_and_rests_on_the_ground()
    {
        var s = On(Kind, 80f);
        Fly(ref s, Kind.Breath / 2, y: 1f, buttons: Buttons.Sprint);
        Assert.InRange(s.FlyerBreath, 0, 2);
        Fly(ref s, 90, y: 1f, buttons: Buttons.Sprint | Buttons.Jump);
        Assert.Equal(-3f, s.Velocity.Y, 0.01f);
        Assert.InRange(new Vector2(s.Velocity.X, s.Velocity.Z).Length(), 0f, Kind.Speed * 0.5f);
        s.Position = new(0f, 60f, 0f); // Back over the ground, which ends somewhere.
        // However hard they pull, it goes down, and takes off again only once it has rested a little.
        for (int i = 0; i < 1500 && !s.Grounded; i++)
            Fly(ref s, 1, buttons: Buttons.Jump);
        Assert.True(s.Grounded);
        Fly(ref s, 5, buttons: Buttons.Jump);
        Assert.True(s.Grounded && s.FlyerBreath > 0);
        Fly(ref s, 150, buttons: Buttons.Jump);
        Assert.False(s.Grounded);
        Fly(ref s, 2000, buttons: Buttons.Drop);
        Fly(ref s, 13 * 30);
        Assert.Equal(Kind.Breath, s.FlyerBreath);
        Assert.Equal(new Vector3(0f, 0f, 0f), s.Velocity);
    }

    [Fact]
    public void Riders_can_strike_and_shoot()
    {
        var s = On(Kind, 50f) with { SwingTicks = 20 };
        int strikes = 0;
        for (int i = 0; i < 90; i++)
            strikes += Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 1f, 1f, i % 30 < 10 ? Buttons.Attack : Buttons.None), Floor, new FrameTable(), i) ? 1 : 0;
        Assert.Equal(3, strikes);
        // But a grapple and a staff that carries people off do nothing.
        s = On(Kind, 50f) with { Grapple = 25, Spell = Spell.Blink, SpellReach = 80 };
        Vector3 at = s.Position;
        Fly(ref s, 1, buttons: Buttons.Attack);
        Assert.True(s.Rope == 0f && Vector3.Distance(at, s.Position) < 1f);
    }

    [Fact]
    public void Whoever_leans_with_it_holds_on_and_whoever_does_not_is_thrown_off()
    {
        for (uint seed = 0; seed < 50; seed++)
        {
            var kind = new FlyerKind(seed * 4099);
            var s = On(kind, 100f, Locomotion.BuckTicks);
            for (int i = 0; i < Locomotion.BuckTicks; i++)
            {
                // Someone needs a third of a second to see which way it goes.
                var lean = kind.LeanAt(Math.Max(0, i - 10) / Locomotion.BuckTurnTicks);
                Locomotion.Step(ref s, PlayerInput.Create((uint)i, lean.X, lean.Y, 0f, Buttons.None), Floor, new FrameTable(), i);
                Assert.Equal(Burden.Flyer, s.Burden);
            }
            Assert.True(s.Buck == 0 && s.Stamina == Locomotion.MaxStamina);
            Assert.True(new Vector2(s.Position.X, s.Position.Z).Length() < 60f);

            s = On(kind, 100f, Locomotion.BuckTicks);
            int held = 0;
            while (s.Burden == Burden.Flyer && held++ < 1000)
                Fly(ref s, 1);
            Assert.InRange(held, 60, Locomotion.BuckTicks - 60);
            // With enough breath left for a glider
            Assert.True(s.Stamina >= Locomotion.ThrownAt && !s.Has(MoveFlags.Exhausted) && !s.Grounded);
        }
    }

    [Fact]
    public void It_rests_on_water()
    {
        var lake = new BoxCollision { Water = 5f };
        var s = On(Kind, 30f);
        for (int i = 0; i < 300; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, Buttons.Drop), lake, new FrameTable(), i);
        Assert.True(s.Grounded && !s.Swimming);
        Assert.Equal(5f - Locomotion.FlyerDraft + Below, s.Position.Y, 0.1f);
        for (int i = 0; i < 60; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 0f, 0f, Buttons.Jump), lake, new FrameTable(), i);
        Assert.True(s.Position.Y > 8f);
    }

    // --- Winning one over ------------------------------------------------------------------------

    private static Vector3 Start()
    {
        var at = GatherTests.Land.Starts[0];
        return new Vector3(at.X, GatherTests.Land.HeightAt((int)at.X, (int)at.Z), at.Z);
    }

    private static Session World(IWorldStore? store = null) => new(Start(), store: store, data: Data, islands: true, islandSeed: 3) { Predicts = true };

    private static WildFlyer AtCliffs(Session s) => s.Server.WildFlyers.Values.First(w => w.Frame == 0);

    /// <summary>Lets someone fall past a wild one and get hold of it.</summary>
    private static WildFlyer Catch(Session s, ClientSession who, WildFlyer? which = null)
    {
        var wild = which ?? AtCliffs(s);
        s.Server.MoveTo(who.LocalId, wild.PositionAt(s.Server.Frames, s.Server.CurrentTick) + new Vector3(0f, 2f, 0f));
        s.Run(4);
        who.Grab(wild.Id);
        s.Run(6);
        return wild;
    }

    /// <summary>Leans whichever way it needs.</summary>
    private static (float, float, float, Buttons) Hold(ClientSession c)
    {
        if (c.Predicted.Buck == 0)
            return (0f, -1f, 0f, Buttons.None);
        var lean = new FlyerKind(c.Predicted.Flyer).LeanAt((Locomotion.BuckTicks - c.Predicted.Buck) / Locomotion.BuckTurnTicks);
        return (lean.X, lean.Y, 0f, Buttons.None);
    }

    private static ObjectPose? Waiting(Session s) => s.Objects.Flyers.ToList() is [var id] ? s.Objects.PoseOf(id) : null;

    [Fact]
    public void Everyone_knows_where_the_wild_ones_are()
    {
        var s = World();
        var ann = s.Join("Ann");
        Assert.True(s.Server.WildFlyers.Values.Count(w => w.Frame == 0) >= 3);
        Assert.Contains(s.Server.WildFlyers.Values, w => w.Frame != 0);
        Assert.Equal(s.Server.WildFlyers.OrderBy(w => w.Key), ann.Flyers.OrderBy(w => w.Key));
        // Never inside the cliffs, nor where only the void is below it and nobody could get to it
        foreach (var wild in s.Server.WildFlyers.Values.Where(w => w.Frame == 0))
            for (uint t = 0; t < 2000; t += 10)
                Assert.True(wild.PositionAt(s.Server.Frames, t) is var at && GatherTests.Land.EdgeRadius(at.X / new Vector2(at.X, at.Z).Length(), at.Z / new Vector2(at.X, at.Z).Length()) < new Vector2(at.X, at.Z).Length() - 5f);
    }

    [Fact]
    public void Someone_wins_one_over_flies_home_and_finds_it_again_after_a_restart()
    {
        string path = Path.Combine(_folder, "world.db");
        uint seed;
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
            var news = new List<FlyerNews>();
            ann.FlyerTold += (what, _, _) => news.Add(what);
            s.Control = c => c == ann ? Hold(c) : (0f, 0f, 0f, Buttons.None);
            var wild = Catch(s, ann);
            seed = wild.Seed;
            Assert.Equal((Burden.Flyer, seed), (ann.Predicted.Burden, ann.Predicted.Flyer));
            Assert.DoesNotContain(wild.Id, ben.Flyers.Keys);
            int corrections = ann.Corrections;
            s.Run(Locomotion.BuckTicks + 10);
            Assert.Equal(FlyerNews.Tamed, news[^1]);
            Assert.InRange(ann.Corrections - corrections, 0, 2);
            Assert.Equal(Burden.Flyer, s.Server.StateOf(ann.LocalId)!.Value.Burden);
            Assert.Equal("ann", s.Server.SteedOf(ann.LocalId)!.Owner);

            // Home over the cliffs and down
            corrections = ann.Corrections;
            s.Control = c =>
            {
                Vector3 to = Start() + new Vector3(0f, 0f, 60f) - c.Predicted.Position;
                float far = new Vector2(to.X, to.Z).Length();
                return c != ann ? (0f, 0f, 0f, Buttons.None) : (0f, far > 3f ? 1f : -1f, MathF.Atan2(-to.X, -to.Z), far > 40f ? c.Predicted.Position.Y < 90f ? Buttons.Jump : Buttons.None : far > 3f ? Buttons.None : Buttons.Drop);
            };
            for (int i = 0; i < 6000 && !ann.Predicted.Grounded; i++)
                s.Run(1);
            Assert.True(ann.Predicted.Grounded, $"{ann.Predicted.Position}");
            Assert.InRange(ann.Corrections - corrections, 0, 1);
            s.Run(30);
            Assert.Equal(seed, ben.Entities[ann.LocalId].Rides?.Form.Flyer.Seed);
            ann.PutDown();
            s.Control = null;
            s.Run(30);
            Assert.Equal(Burden.None, ann.Predicted.Burden);
            Assert.True(ann.Predicted.Grounded);
            var pose = Waiting(s)!.Value;
            Assert.InRange(Vector3.Distance(pose.Position, ann.Predicted.Position), 0.8f, 2f);

            // It lets nobody else on.
            uint id = Assert.Single(s.Objects.Flyers);
            var told = new List<FlyerNews>();
            ben.FlyerTold += (what, _, _) => told.Add(what);
            s.Server.MoveTo(ben.LocalId, pose.Position + new Vector3(1f, 0.1f, 0f));
            s.Run(20);
            ben.Mount(id);
            s.Run(10);
            Assert.Equal([FlyerNews.NotYours], told);
            Assert.Equal(Burden.None, ben.Predicted.Burden);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            var ann = s.Join("Ann");
            s.Run(30);
            uint id = Assert.Single(s.Objects.Flyers);
            Assert.Equal(seed, s.Objects.FormOf(id)!.Value.Flyer.Seed);
            ann.Mount(id);
            s.Run(10);
            Assert.Equal((Burden.Flyer, seed), (ann.Predicted.Burden, ann.Predicted.Flyer));
            Assert.Empty(s.Objects.Flyers);
            s.Server.SaveNow();
        }
        // The server may stop while they ride it.
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            Assert.Equal(seed, s.Objects.FormOf(Assert.Single(s.Objects.Flyers))!.Value.Flyer.Seed);
        }
    }

    [Fact]
    public void One_that_throws_someone_off_goes_back_to_its_circle()
    {
        var s = World();
        var ann = s.Join("Ann");
        var news = new List<FlyerNews>();
        ann.FlyerTold += (what, _, _) => news.Add(what);
        s.Control = _ => (0f, 0f, 0f, Buttons.None);
        var wild = Catch(s, ann);
        s.Run(Locomotion.BuckTicks - 60);
        Assert.Contains(FlyerNews.Thrown, news);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        s.Run(300);
        Assert.Equal(wild.PositionAt(s.Server.Frames, s.Server.CurrentTick), ann.Flyers[wild.Id].PositionAt(ann.Frames, s.Server.CurrentTick), (a, b) => Vector3.Distance(a, b) < 0.1f);
        Assert.Empty(s.Objects.Flyers);
    }

    private static ClientSession With(GatherTests.Session s, string name, string item)
    {
        var c = s.Join(name);
        c.GiveItem(LivingTests.Real.Find(item)!.Index, 1);
        s.Run(10);
        return c;
    }

    [Fact]
    public void A_glider_can_win_a_race_and_then_get_on_without_a_fight()
    {
        var s = World();
        var ann = With(s, "Ann", "glider");
        var news = new List<FlyerNews>();
        ann.FlyerTold += (what, _, _) => news.Add(what);
        var wild = AtCliffs(s);
        // Wait until it begins to sink.
        while (wild.VelocityAt(s.Server.CurrentTick).Y > -0.3f || wild.VelocityAt(s.Server.CurrentTick - 30).Y < -0.3f)
            s.Run(1);
        s.Control = c =>
        {
            uint now = s.Server.CurrentTick;
            Vector3 to = wild.PositionAt(c.Frames, now + 20) - c.Predicted.Position;
            bool behind = new Vector2(to.X, to.Z).Length() > 9f;
            return (0f, behind ? 0.8f : 0f, MathF.Atan2(-to.X, -to.Z), !c.Predicted.Gliding && now % 6 < 3 ? Buttons.Jump : Buttons.None);
        };
        s.Server.MoveTo(ann.LocalId, wild.PositionAt(s.Server.Frames, s.Server.CurrentTick) + new Vector3(0f, 9f, 0f));
        for (int i = 0; i < 900 && !news.Contains(FlyerNews.RaceWon); i++)
            s.Run(1);
        Assert.Equal(FlyerNews.RaceWon, news[^1]);
        Assert.Contains(FlyerNews.Race, news);
        s.Server.MoveTo(ann.LocalId, wild.PositionAt(s.Server.Frames, s.Server.CurrentTick));
        s.Run(3);
        ann.Grab(wild.Id);
        s.Run(5);
        Assert.Equal(FlyerNews.Tamed, news[^1]);
        Assert.Equal((Burden.Flyer, (ushort)0), (ann.Predicted.Burden, ann.Predicted.Buck));
    }

    // --- Without a rider, and hurting them -------------------------------------------------------

    /// <summary>Someone on a tame one in the air above the land.</summary>
    private static (Session S, ClientSession Ann) Rider(string? weapon = null)
    {
        var s = World();
        var ann = s.Join("Ann", weapon == null ? [] : [weapon]);
        s.Control = _ => (0f, -1f, 0f, Buttons.None);
        s.Server.MoveTo(ann.LocalId, Out);
        s.Run(20);
        ann.MakeCart(ObjectKind.Flyer);
        s.Run(20);
        ann.Mount(Assert.Single(s.Objects.Flyers));
        s.Run(10);
        Assert.Equal(Burden.Flyer, ann.Predicted.Burden);
        return (s, ann);
    }

    /// <summary>Where nobody is safe.</summary>
    private static Vector3 Out => Start() + new Vector3(100f, 0f, 60f) is var at ? at with { Y = GatherTests.Land.HeightAt((int)at.X, (int)at.Z) + 0.1f } : default;

    [Fact]
    public void Whoever_jumps_off_over_the_void_finds_it_where_it_last_stood()
    {
        var (s, ann) = Rider();
        Vector3 stood = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Control = _ => (0f, -1f, 0f, Buttons.Jump);
        s.Run(10);
        s.Control = _ => (0f, -1f, 0f, Buttons.None);
        s.Server.MoveTo(ann.LocalId, new Vector3(1300f, 60f, 0f));
        s.Run(5);
        ann.PutDown();
        s.Run(10);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        Assert.InRange(Vector3.Distance(Waiting(s)!.Value.Position, stood), 0f, 1.5f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_does_not_go_back_to_an_island_that_is_leaving(bool leaving)
    {
        var (s, ann) = Rider();
        var island = s.Server.Islands!.All.Values.First(i => s.Server.CurrentTick + 9000 < i.LeavesAt);
        s.Server.SteedOf(ann.LocalId)!.Perch = (island.Id, new Vector3(0f, island.Shape.GroundAt(0f, 0f), 0f), 0f);
        s.Server.MoveTo(ann.LocalId, new Vector3(1300f, 60f, 0f));
        s.Run(3);
        s.Server.SteedOf(ann.LocalId)!.Perch = (island.Id, new Vector3(0f, island.Shape.GroundAt(0f, 0f), 0f), 0f);
        if (leaving)
            s.Server.Islands!.Drop(island.Id, s.Server.CurrentTick + 900);
        s.Run(1);
        ann.PutDown();
        s.Run(10);
        ushort on = s.Objects.FrameOf(Assert.Single(s.Objects.Flyers));
        Assert.Equal(!leaving, on == island.Id);
    }

    [Fact]
    public void Whoever_leaves_high_above_the_land_is_set_down_below_and_not_at_the_cliffs()
    {
        var (s, ann) = Rider();
        s.Control = _ => (0f, -1f, 0f, Buttons.Jump);
        s.Run(10);
        s.Control = _ => (0f, -1f, 0f, Buttons.None);
        Vector3 high = Start() + new Vector3(0f, 250f, 0f);
        s.Server.MoveTo(ann.LocalId, high);
        s.Run(5);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(60);
        var pose = Waiting(s)!.Value;
        Assert.InRange(Vector2.Distance(new(pose.Position.X, pose.Position.Z), new(high.X, high.Z)), 0f, 25f);
        Assert.InRange(pose.Position.Y, high.Y - 300f, high.Y - 150f);
    }

    [Fact]
    public void One_without_a_place_to_go_back_to_waits_on_the_ground_of_the_nearest_island()
    {
        var (s, ann) = Rider();
        var island = s.Server.Islands!.All.Values.Where(i => s.Server.CurrentTick + 9000 < i.LeavesAt).MaxBy(i => i.Frame.PositionAt(s.Server.CurrentTick).Length())!;
        Vector3 middle = island.Frame.PositionAt(s.Server.CurrentTick);
        s.Server.MoveTo(ann.LocalId, middle + Vector3.Normalize(middle with { Y = 0f }) * (island.Frame.Radius + 30f));
        s.Run(3);
        s.Server.SteedOf(ann.LocalId)!.Perch = null;
        ann.PutDown();
        s.Run(5);
        uint id = Assert.Single(s.Objects.Flyers);
        Assert.Equal(island.Id, s.Objects.FrameOf(id));
        Vector3 local = s.Objects.PoseOf(id)!.Value.Position - island.Frame.PositionAt(s.Server.CurrentTick);
        Assert.InRange(local.Y - island.Shape.GroundAt(local.X, local.Z), -0.3f, 0.3f);
    }

    [Fact]
    public void Nobody_leaves_one_on_an_island_that_is_about_to_go()
    {
        var (s, ann) = Rider();
        var island = s.Server.Islands!.All.Values.First(i => s.Server.CurrentTick + 9000 < i.LeavesAt);
        s.Server.SteedOf(ann.LocalId)!.Perch = null;
        // It has half a minute left.
        s.Server.CurrentTick = island.LeavesAt - 900;
        var top = island.Shape.GroundAt(0f, 0f);
        s.Server.MoveTo(ann.LocalId, island.Frame.PositionAt(s.Server.CurrentTick) + new Vector3(0f, top + 6f, 0f));
        s.Run(3);
        ann.PutDown();
        s.Run(5);
        Assert.NotEqual(island.Id, s.Objects.FrameOf(Assert.Single(s.Objects.Flyers)));
    }

    [Fact]
    public void Getting_off_for_a_moment_is_no_rest()
    {
        var (s, ann) = Rider();
        s.Control = _ => (0f, -1f, 0f, Buttons.Jump);
        s.Run(300);
        s.Control = _ => (0f, -1f, 0f, Buttons.Drop);
        for (int i = 0; i < 600 && !ann.Predicted.Grounded; i++)
            s.Run(1);
        s.Control = _ => (0f, 0f, 0f, Buttons.None);
        s.Run(5);
        int breath = ann.Predicted.FlyerBreath, full = new FlyerKind(ann.Predicted.Flyer).Breath;
        Assert.InRange(breath, 1, full - 400);
        ann.PutDown();
        s.Run(30);
        ann.Mount(Assert.Single(s.Objects.Flyers));
        s.Run(10);
        Assert.Equal(Burden.Flyer, ann.Predicted.Burden);
        Assert.InRange(ann.Predicted.FlyerBreath, breath, Math.Min(full, breath + 45 * Locomotion.RestOf(new FlyerKind(ann.Predicted.Flyer))));
    }

    [Fact]
    public void Whoever_leaves_in_the_air_is_set_down_on_the_nearest_land()
    {
        var (s, ann) = Rider();
        s.Control = _ => (0f, -1f, 0f, Buttons.Jump);
        s.Run(10);
        s.Control = _ => (0f, -1f, 0f, Buttons.None);
        s.Server.MoveTo(ann.LocalId, new Vector3(1200f, 60f, 0f));
        s.Run(5);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(60);
        var pose = Waiting(s)!.Value;
        Assert.True(new Vector2(pose.Position.X, pose.Position.Z).Length() is > 700f and < 1300f);
        s.Control = _ => default;
        var back = s.Join("Ann");
        // That may also be an island, which goes on meanwhile.
        pose = Waiting(s)!.Value;
        Assert.InRange(Vector3.Distance(s.Server.Frames.At(back.Predicted.Frame, s.Server.CurrentTick).ToWorld(back.Predicted.Position), pose.Position), 0f, 3f);
    }

    [Fact]
    public void A_blow_from_below_hurts_it_and_in_the_end_its_rider_falls()
    {
        var (s, ann) = Rider();
        var ben = With(s, "Ben", "iron_sword");
        var news = new List<(FlyerNews What, int Much)>();
        ben.FlyerTold += (what, _, much) => news.Add((what, much));
        Vector3 up = Out + new Vector3(0f, 1.8f, 0f);
        s.Control = c => c == ann ? (0f, -1f, 0f, s.Server.StateOf(c.LocalId)!.Value.Position.Y < up.Y ? Buttons.Jump : Buttons.None) : (0f, 0f, 0f, s.Server.CurrentTick % 30 < 8 ? Buttons.Attack : Buttons.None);
        s.Run(20);
        s.Server.MoveTo(ben.LocalId, Out + new Vector3(0f, 0f, 1f));
        float health = ann.Vitals!.Value.Health;
        for (int i = 0; i < 1500 && ann.Predicted.Burden == Burden.Flyer; i++)
        {
            if (i % 30 == 0)
                s.Server.MoveTo(ann.LocalId, up);
            s.Run(1);
        }
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        Assert.Equal((FlyerNews.Struck, 0), news[^1]);
        Assert.True(news.Count >= 3 && news.Select(n => n.Much).SequenceEqual(news.Select(n => n.Much).OrderDescending()));
        Assert.Empty(s.Objects.Flyers);
        s.Run(60);
        Assert.True(ann.Vitals!.Value.Health >= health - 5f);
    }

    [Fact]
    public void One_that_waits_can_be_killed_but_not_by_its_owner_and_gets_well_again()
    {
        var (s, ann) = Rider();
        ann.PutDown();
        s.Run(30);
        uint id = Assert.Single(s.Objects.Flyers);
        var pose = s.Objects.PoseOf(id)!.Value;
        var ben = With(s, "Ben", "iron_sword");
        s.Server.MoveTo(ann.LocalId, pose.Position + new Vector3(0f, 0.1f, 1.6f));
        s.Control = c => (0f, 0f, 0f, c == ann && s.Server.CurrentTick % 30 < 8 ? Buttons.Attack : Buttons.None);
        s.Run(120);
        float whole = s.Objects.FlyerOf(id).Health;
        Assert.Equal(s.Objects.FormOf(id)!.Value.Flyer.Health, whole);
        s.Server.MoveTo(ann.LocalId, pose.Position + new Vector3(20f, 3f, 0f));
        s.Server.MoveTo(ben.LocalId, pose.Position + new Vector3(0f, 0.1f, 1.6f));
        s.Control = c => (0f, 0f, 0f, c == ben && s.Server.CurrentTick % 30 < 8 ? Buttons.Attack : Buttons.None);
        s.Run(70);
        float hurt = s.Objects.FlyerOf(id).Health;
        Assert.InRange(hurt, 1f, whole - 10f);
        s.Control = _ => (0f, 0f, 0f, Buttons.None);
        s.Run(11 * 30);
        Assert.True(s.Objects.FlyerOf(id).Health > hurt);
        bool dead = false;
        ann.FlyerTold += (what, _, _) => dead |= what == FlyerNews.Killed;
        s.Control = c => (0f, 0f, 0f, c == ben && s.Server.CurrentTick % 30 < 8 ? Buttons.Attack : Buttons.None);
        for (int i = 0; i < 2000 && !dead; i++)
            s.Run(1);
        Assert.True(dead);
        Assert.Empty(s.Objects.Flyers);
    }
}
