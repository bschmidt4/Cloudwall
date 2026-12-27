using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Bodies of people who left, and the beds they wake up in.</summary>
public sealed class SleepTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = GatherTests.Land;
    private static Vector3 Field => CombatTests.Field;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-sleep").FullName;
    private long _now = 1_800_000_000;
    public void Dispose() => Directory.Delete(_folder, true);

    private Session World(IWorldStore? store = null, GameData? data = null, Vector3? spawn = null)
    {
        // From the beginning, as bodies are laid down while the world loads.
        return new Session(spawn ?? Field, store, data ?? Data, clock: () => _now);
    }

    private static ClientSession Join(Session s, string name, params (string Item, int Count)[] things)
    {
        var c = s.Join(name);
        foreach (var (item, count) in things)
            c.GiveItem(Data.Find(item)!.Index, count);
        s.Run(10);
        return c;
    }

    private readonly Dictionary<ClientSession, int> _peers = [];
    private int _joined;

    /// <summary>Joins, and remembers which connection is theirs.</summary>
    private ClientSession Enter(Session s, string name, params (string Item, int Count)[] things)
    {
        var c = Join(s, name, things);
        _peers[c] = _joined++;
        return c;
    }

    private void Leave(Session s, ClientSession c, int wait = 40)
    {
        s.Clients.Remove(c);
        s.Net.ServerEnd.Disconnect(_peers[c], "");
        s.Run(wait);
    }

    private static RemoteEntity Body(ClientSession seenBy) => seenBy.Entities.Values.Single(e => e.Slumber != Slumber.Awake);
    private static int Carried(ClientSession c, string item) => c.Pack.CountOf(Data.Find(item)!.Index);

    /// <summary>What lies in bags on the ground.</summary>
    private static int Lying(Session s, string item) => s.Objects.Ids.SelectMany(id => s.Objects.ContentsOf(id) ?? []).Where(i => !i.Empty && i.Item == Data.Find(item)!.Index).Sum(i => i.Count);

    private static void Beat(Session s, ClientSession who, Func<bool> done)
    {
        Vector3 at = who.Entities.Values.Single(e => e.Slumber != Slumber.Awake).Sample(double.MaxValue).Position;
        s.Until(done, who, at, 3000);
    }

    /// <summary>Welcomes someone back, and says what they were told.</summary>
    private (ClientSession Who, Sleep? Told) Return(Session s, string name)
    {
        Sleep? told = null;
        var c = new ClientSession(s.Net.AddClient(), name, null, Land);
        c.Slept += sleep => told = sleep;
        _peers[c] = _joined++;
        s.Clients.Add(c);
        s.Run(20);
        return (c, told);
    }

    [Fact]
    public void Nobody_else_can_wake_up_in_a_sleeping_body()
    {
        var s = World();
        using PlayerKey hers = PlayerKey.Create(), other = PlayerKey.Create();
        ClientSession As(PlayerKey key)
        {
            var c = new ClientSession(s.Net.AddClient(), "Ann", null, Land) { Key = key };
            _peers[c] = _joined++;
            s.Clients.Add(c);
            s.Run(20);
            return c;
        }
        var ann = As(hers);
        Assert.True(ann.Joined);
        s.Run(400);
        Leave(s, ann);
        s.Run(20);
        Assert.Contains("another computer", As(other).DisconnectReason);
        Assert.True(As(hers).Joined);
    }

    [Fact]
    public void Whoever_leaves_stays_behind_asleep_and_wakes_up_there()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 7)), ben = Enter(s, "Ben");
        Assert.All(ben.Entities.Values, e => Assert.Equal(Slumber.Awake, e.Slumber));
        Vector3 at = ann.Predicted.Position;
        Leave(s, ann);
        Assert.Equal((1, 1), (s.Server.PlayerCount, s.Server.SleeperCount));
        var body = Body(ben);
        Assert.Equal((Slumber.Asleep, ""), (body.Slumber, body.Name));
        var pose = body.Sample(double.MaxValue);
        Assert.True((MoveState.FromSeen(pose.Flags) & MoveFlags.Down) != 0);
        Assert.True(Vector3.Distance(at, pose.Position) < 0.2f);

        _now += 3600;
        var (back, told) = Return(s, "Ann");
        Assert.Equal((SleepFate.Safe, 3600L), (told!.Value.Fate, told.Value.Since));
        Assert.Equal(0, s.Server.SleeperCount);
        Assert.Equal(Slumber.Awake, Assert.Single(ben.Entities.Values).Slumber);
        Assert.True(Vector3.Distance(at, back.Predicted.Position) < 0.3f);
        Assert.Equal(7, Carried(back, "stone"));
        Assert.Equal(1f, back.Predicted.Pace);
        Assert.False(back.Predicted.Has(MoveFlags.Down));
    }

    [Fact]
    public void Joining_twice_leaves_no_second_body()
    {
        var s = World();
        Enter(s, "Ann", ("stone", 1));
        Return(s, "ANN");
        Assert.Equal((1, 0), (s.Server.PlayerCount, s.Server.SleeperCount));
    }

    [Fact]
    public void Someone_asleep_can_be_killed_once_and_finds_out()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 7), ("hide_vest", 1)), ben = Enter(s, "Ben", ("club", 1));
        ann.Greet(ben.LocalId);
        s.Run(5);
        ben.Greet(ann.LocalId);
        s.Run(5);
        Leave(s, ann);
        Assert.Equal("Ann", Body(ben).Name);
        bool killed = false;
        ben.HitReceived += (_, _, dead, _) => killed |= dead;
        Beat(s, ben, () => killed);
        s.Run(30);
        Assert.Equal(0, s.Server.SleeperCount);
        Assert.Empty(ben.Entities);
        Assert.Equal((7, 1), (Lying(s, "stone"), Lying(s, "hide_vest")));

        var (back, told) = Return(s, "Ann");
        Assert.Equal((SleepFate.Killed, DeathCause.Slain, "Ben"), (told!.Value.Fate, told.Value.Cause, told.Value.By));
        Assert.True(back.Pack.Empty);
        Assert.Equal(100f, back.Vitals!.Value.Health);
        // Only once
        Leave(s, back);
        Assert.Equal(SleepFate.Safe, Return(s, "Ann").Told!.Value.Fate);
    }

    [Fact]
    public void Nobody_robs_from_where_nobody_can_be_hurt()
    {
        var s = World();
        var start = GatherTests.Land.Starts[0];
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben");
        float edge = start.X + Data.Combat!.Peace;
        ann.Teleport(edge + 1f, start.Z);
        ben.Teleport(edge - 1f, start.Z);
        s.Run(30);
        Leave(s, ann);
        ben.Rob(Body(ben).Id);
        s.Run(10);
        Assert.Equal((Slumber.Asleep, 0), (Body(ben).Slumber, Lying(s, "stone")));
        ben.Teleport(edge + 2f, start.Z);
        s.Run(30);
        ben.Rob(Body(ben).Id);
        s.Run(10);
        Assert.Equal(5, Lying(s, "stone"));
    }

    [Fact]
    public void Wounds_stay_until_they_wake_up()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 1)), ben = Enter(s, "Ben", ("club", 1));
        Leave(s, ann);
        int hits = 0;
        ben.HitReceived += (_, _, _, _) => hits++;
        Beat(s, ben, () => hits == 2);
        s.Run(600);
        // Holding the button down makes heavy strikes.
        float left = 100f - 4 * Data.Find("club")!.Weapon!.Damage;
        Assert.InRange(Return(s, "Ann").Who.Vitals!.Value.Health, left - 1f, left + 1f);
    }

    [Theory]
    [InlineData("1", 10, 1, 3)]
    [InlineData("0.5", 5, 0, 1)]
    [InlineData("0", 0, 0, 0)]
    public void Robbers_get_as_much_as_the_rules_say_and_only_once(string share, int stones, int vests, int singles)
    {
        var s = World(data: LivingTests.With(("sleeperLoses", share)));
        ClientSession ann = Enter(s, "Ann", ("stone", 10), ("stone_axe", 1), ("stone_pick", 1), ("stone_hammer", 1), ("hide_vest", 1)), ben = Enter(s, "Ben", ("club", 1));
        Leave(s, ann);
        uint body = Body(ben).Id;
        ben.Rob(body);
        s.Run(20);
        int Tools() => Lying(s, "stone_axe") + Lying(s, "stone_pick") + Lying(s, "stone_hammer");
        Assert.Equal(stones, Lying(s, "stone"));
        Assert.InRange(Tools(), singles, singles + 1);
        Assert.InRange(Lying(s, "hide_vest"), vests, vests + (share == "0.5" ? 1 : 0));
        Assert.Equal(Slumber.Robbed, Body(ben).Slumber);
        int before = Tools();
        ben.Rob(Body(ben).Id);
        s.Run(10);
        bool killed = false;
        ben.HitReceived += (_, _, dead, _) => killed |= dead;
        Beat(s, ben, () => killed);
        Assert.Equal((stones, before), (Lying(s, "stone"), Tools()));
        Assert.Equal(10 - stones, Carried(Return(s, "Ann").Who, "stone"));
    }

    [Fact]
    public void Robbing_needs_a_sleeper_within_reach_and_in_sight()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben");
        ben.Rob(ann.LocalId);
        s.Run(10);
        Assert.Equal(5, Carried(ann, "stone"));
        Leave(s, ann);
        uint body = Body(ben).Id;
        ben.Teleport(Field.X + 3.5f, Field.Z);
        s.Run(20);
        ben.Rob(body);
        s.Run(10);
        Assert.Equal(0, Lying(s, "stone"));
        ben.Teleport(Field.X + 1.5f, Field.Z);
        s.Run(20);
        s.Wall = (a, b) => (a.X < Field.X + 0.7f) != (b.X < Field.X + 0.7f);
        ben.Rob(body);
        s.Run(10);
        Assert.Equal(0, Lying(s, "stone"));
        s.Wall = (_, _) => false;
        ben.Rob(body);
        s.Run(10);
        Assert.Equal(5, Lying(s, "stone"));
        Assert.Equal((SleepFate.Robbed, ""), Return(s, "Ann").Told is { } told ? (told.Fate, told.By) : default);
    }

    [Fact]
    public void Bodies_survive_restarts_and_crashes()
    {
        string path = Path.Combine(_folder, "sleep.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben", ("grain", 2));
            Leave(s, ann);
            ben.Rob(Body(ben).Id);
            s.Run(10);
            Assert.Equal(5, Lying(s, "stone"));
            // Ben was still playing when it crashed.
            s.Server.SaveNow();
        }
        _joined = 0;
        using (var store = new SqliteWorldStore(path))
        {
            _now += 500;
            var s = World(store);
            Assert.Equal(2, s.Server.SleeperCount);
            var cid = Enter(s, "Cid");
            s.Run(20);
            Assert.Equal([Slumber.Asleep, Slumber.Robbed], cid.Entities.Values.Select(e => e.Slumber).Order());
            var (ann, told) = Return(s, "Ann");
            Assert.Equal((SleepFate.Robbed, 500L), (told!.Value.Fate, told.Value.Since));
            Assert.True(ann.Pack.Empty);
            cid.Rob(cid.Entities.Values.Single(e => e.Slumber == Slumber.Asleep).Id);
            s.Run(10);
            Assert.Equal(2, Lying(s, "grain"));
            s.Server.SaveNow();
        }
        _joined = 0;
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            Assert.Equal(3, s.Server.SleeperCount);
            Assert.Equal((5, 2), (Lying(s, "stone"), Lying(s, "grain")));
            Assert.Equal(SleepFate.Robbed, Return(s, "Ben").Told!.Value.Fate);
        }
    }

    [Fact]
    public void Nobody_leaves_a_body_where_newcomers_arrive()
    {
        var start = new Vector3(Land.Starts[0].X, Land.SurfaceAt(Land.Starts[0].X, Land.Starts[0].Z) + 0.05f, Land.Starts[0].Z);
        var s = World(spawn: start);
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben");
        Leave(s, ann);
        Assert.Equal(0, s.Server.SleeperCount);
        Assert.Empty(ben.Entities);
        Assert.Equal(5, Carried(Return(s, "Ann").Who, "stone"));
    }

    [Fact]
    public void After_a_month_a_body_is_gone_and_safe()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben");
        Leave(s, ann);
        _now += (long)(Data.Sleep!.SleepDays * 86400) - 10;
        s.Run(700);
        Assert.Equal(1, s.Server.SleeperCount);
        _now += 20;
        s.Run(700);
        Assert.Equal(0, s.Server.SleeperCount);
        Assert.Empty(ben.Entities);
        var (back, told) = Return(s, "Ann");
        Assert.Equal((5, SleepFate.Safe), (Carried(back, "stone"), told!.Value.Fate));
    }

    [Theory]
    [InlineData(23f, 0, SleepFate.Killed)]
    [InlineData(13f, 1, SleepFate.Safe)]
    public void Leaving_is_no_way_out_of_a_fall(float height, int bodies, SleepFate fate)
    {
        var s = World(spawn: Field + new Vector3(0f, height, 0f));
        var ann = s.Join("Ann");
        _peers[ann] = _joined++;
        ann.GiveItem(Data.Find("stone")!.Index, 1);
        s.Run(2);
        Assert.False(ann.Predicted.Grounded);
        Leave(s, ann);
        Assert.Equal((bodies, 1 - bodies), (s.Server.SleeperCount, Lying(s, "stone")));
        var (back, told) = Return(s, "Ann");
        Assert.Equal(fate, told!.Value.Fate);
        if (fate == SleepFate.Safe)
            // 13 m are 9 more than are safe, of the 12 that kill.
            Assert.InRange(back.Vitals!.Value.Health, 20f, 32f);
        else
            Assert.Equal(DeathCause.Fell, told.Value.Cause);
    }

    [Fact]
    public void A_body_past_the_edge_falls_into_the_void()
    {
        int x = 0;
        while (Land.IsLand(x, 0))
            x++;
        var s = World(spawn: new Vector3(x + 5, 40f, 0f));
        var ann = Enter(s, "Ann", ("stone", 5));
        Leave(s, ann);
        Assert.Equal((0, 0), (s.Server.SleeperCount, Lying(s, "stone")));
        var (_, told) = Return(s, "Ann");
        Assert.Equal((SleepFate.Killed, DeathCause.Void), (told!.Value.Fate, told.Value.Cause));
    }

    [Fact]
    public void A_body_follows_the_ground()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben", ("stone_shovel", 1));
        Leave(s, ann);
        ben.Hold(ben.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == Data.Find("stone_shovel")!.Index));
        ben.Teleport(Field.X + 2f, Field.Z);
        s.Run(20);
        float before = Body(ben).Sample(double.MaxValue).Position.Y;
        foreach (bool raise in new[] { true, false })
        {
            for (int i = 0; i < 3; i++)
            {
                ben.Dig(Field, raise);
                s.Run(30);
            }
            s.Run(60);
            float now = Body(ben).Sample(double.MaxValue).Position.Y;
            Assert.True(MathF.Abs(now - s.Map.HeightAt(Field.X, Field.Z)) < 0.15f, $"{now} above {s.Map.HeightAt(Field.X, Field.Z)}");
            if (raise)
                Assert.True(now > before + 0.3f);
        }
    }

    [Fact]
    public void Time_asleep_counts_on_from_restart_to_restart()
    {
        string path = Path.Combine(_folder, "time.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            Enter(s, "Ann", ("stone", 5));
            // Still playing when the server stopped.
            s.Server.SaveNow();
        }
        for (int week = 0; week < 5; week++)
        {
            using var store = new SqliteWorldStore(path);
            var s = World(store);
            Assert.Equal(1, s.Server.SleeperCount);
            s.Run(20);
            s.Server.SaveNow();
            _now += 7 * 86400;
        }
        using var last = new SqliteWorldStore(path);
        Assert.Equal(0, World(last).Server.SleeperCount);
    }

    [Theory]
    [InlineData(23f, 0)]
    [InlineData(6f, 1)]
    public void Whoever_was_falling_when_the_server_stopped_still_lands(float height, int bodies)
    {
        string path = Path.Combine(_folder, "fall.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store, spawn: Field + new Vector3(0f, height, 0f));
            var ann = s.Join("Ann");
            ann.GiveItem(Data.Find("stone")!.Index, 1);
            s.Run(2);
            Assert.False(ann.Predicted.Grounded);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            var ben = Enter(s, "Ben");
            s.Run(60);
            Assert.Equal(bodies, s.Server.SleeperCount);
            if (bodies > 0)
                Assert.InRange(Body(ben).Sample(double.MaxValue).Position.Y - s.Map.HeightAt(Field.X, Field.Z), -0.05f, 0.15f);
        }
    }

    [Fact]
    public void A_body_falls_when_what_it_lies_on_is_taken()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben");
        Leave(s, ann);
        float ground = s.Map.HeightAt(Field.X, Field.Z);
        // Nothing holds it up any more, but nobody has noticed yet.
        uint log = s.Objects.Add(new ObjectPose(new Vector3(Field.X, ground + 0.3f, Field.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f)), resting: true);
        s.Server.LiftSleeper(Body(ben).Id, 0.6f);
        s.Run(40);
        Assert.InRange(Body(ben).Sample(double.MaxValue).Position.Y - ground, 0.5f, 0.7f);
        s.Objects.Remove(log);
        s.Run(40);
        Assert.InRange(Body(ben).Sample(double.MaxValue).Position.Y - ground, -0.05f, 0.15f);
    }

    [Fact]
    public void A_blow_aimed_at_a_sleeper_spares_the_friend_beside_them()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 1)), ben = Enter(s, "Ben", ("club", 1)), cid = Enter(s, "Cid");
        Leave(s, ann);
        ben.Teleport(Field.X, Field.Z + 1.5f);
        cid.Teleport(Field.X + 1f, Field.Z + 0.5f);
        s.Run(20);
        uint body = Body(ben).Id;
        var struck = new List<uint>();
        s.Server.HitLanded += (_, target) => struck.Add(target);
        Beat(s, ben, () => struck.Count >= 2);
        Assert.All(struck, id => Assert.Equal(body, id));
    }

    // --- Beds -----------------------------------------------------------------------------------

    /// <summary>A floor with beds against some of its sides, a little away from the field.</summary>
    private static (Vector3 Middle, List<uint> Beds) House(Session s, string owner, params int[] sides)
    {
        var at = Field + new Vector3(1.5f, 0f, -1.5f);
        PieceKind Kind(string item) => Data.PieceOf(Data.Find(item))!;
        s.Server.AddBuilding(at with { Y = s.Map.HeightAt(at.X, at.Z) + 0.15f }, 0f, [(Kind("wood_foundation"), default), .. sides.Select(side => (Kind("bed"), new Place(0, 0, 0, side)))], owner);
        var house = s.Server.Builds!.Buildings.Values.Last();
        return (house.MiddleOf(PieceShape.Foundation, default), [.. house.Pieces.Where(p => p.Shape == PieceShape.Bed).Select(p => p.Id)]);
    }

    private void Die(Session s, ClientSession c) => s.Server.VitalsOf(c.LocalId, new Vitals { Health = 0.01f, Food = 0f, Water = 0f });

    [Fact]
    public void Two_beds_fit_across_from_each_other_but_not_into_one_corner()
    {
        var house = new Building(1, Vector3.Zero, 0f, Data.Building);
        PieceKind bed = Data.PieceOf(Data.Find("bed"))!, chest = Data.PieceOf(Data.Find("chest"))!, stairs = Data.PieceOf(Data.Find("wood_stairs"))!;
        Assert.Equal(BuildProblem.NeedsFloor, house.Fits(bed, default));
        house.Add(new Piece(1, Data.PieceOf(Data.Find("wood_foundation"))!, default));
        Assert.Equal(BuildProblem.None, house.Fits(bed, default));
        house.Add(new Piece(2, bed, default));
        Assert.Equal(BuildProblem.Taken, house.Fits(bed, default));
        Assert.Equal(BuildProblem.Taken, house.Fits(bed, new Place(0, 0, 0, 1)));
        Assert.Equal(BuildProblem.Taken, house.Fits(chest, new Place(0, 0, 0, 3)));
        Assert.Equal(BuildProblem.Taken, house.Fits(stairs, default));
        Assert.Equal(BuildProblem.None, house.Fits(bed, new Place(0, 0, 0, 2)));
        // Whoever wakes up in the middle needs room to stand.
        house.Add(new Piece(3, bed, new Place(0, 0, 0, 2)));
        Assert.False(BuildingMap.Touches([.. house.Pieces.Where(p => p.Shape == PieceShape.Bed).SelectMany(house.BoxesOf)], house.MiddleOf(PieceShape.Floor, default) + new Vector3(0f, 0.05f, 0f)));
    }

    [Fact]
    public void The_dead_wake_up_in_their_bed_but_not_twice_in_a_row()
    {
        var s = World();
        var ann = Enter(s, "Ann", ("stone", 5));
        var (middle, beds) = House(s, "ann", 0);
        s.Run(40);
        Assert.Equal(0u, ann.Bed.Piece);
        ann.UsePiece(beds[0]);
        s.Run(10);
        Assert.Equal((beds[0], 0.0), ann.Bed);
        int deaths = 0;
        ann.Died += (_, _) => deaths++;
        Die(s, ann);
        s.Run(40);
        Assert.Equal((1, Waking.Bed), (deaths, ann.Woke));
        Assert.True(Vector3.Distance(middle, ann.Predicted.Position) < 0.6f, $"{ann.Predicted.Position} is not {middle}");
        Assert.InRange(ann.Bed.In, 290, 300);
        Die(s, ann);
        s.Run(40);
        Assert.Equal((2, Waking.BedNotReady), (deaths, ann.Woke));
        Assert.True(Vector3.Distance(Field, ann.Predicted.Position) < 1f);
        _now += 301;
        Die(s, ann);
        s.Run(40);
        Assert.Equal((3, Waking.Bed), (deaths, ann.Woke));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_wakes_up_inside_a_roof(bool roomNextDoor)
    {
        var s = World();
        var ann = Enter(s, "Ann", ("stone", 5));
        PieceKind Kind(string item) => Data.PieceOf(Data.Find(item))!;
        var at = Field + new Vector3(1.5f, 0f, -1.5f);
        List<(PieceKind, Place)> pieces = [(Kind("wood_foundation"), default), (Kind("bed"), new Place(0, 0, 0, 0)), (Kind("wood_roof"), new Place(0, 0, 0, 0))];
        if (roomNextDoor)
            pieces.Add((Kind("wood_foundation"), new Place(1, 0, 0)));
        s.Server.AddBuilding(at with { Y = s.Map.HeightAt(at.X, at.Z) + 0.15f }, 0f, [.. pieces], "ann");
        var house = s.Server.Builds!.Buildings.Values.Last();
        Assert.True(BuildingMap.Touches(house.Pieces.Where(p => p.Shape == PieceShape.Roof).SelectMany(house.BoxesOf), house.MiddleOf(PieceShape.Floor, default) + new Vector3(0f, 0.05f, 0f)));
        s.Run(40);
        ann.UsePiece(house.Pieces.Single(p => p.Shape == PieceShape.Bed).Id);
        s.Run(10);
        Die(s, ann);
        s.Run(40);
        if (ann.Woke == Waking.Bed)
            Assert.False(BuildingMap.Touches(house.Pieces.SelectMany(house.BoxesOf), s.Server.StateOf(ann.LocalId)!.Value.Position + new Vector3(0f, 0.02f, 0f)));
        else
            Assert.Equal(Waking.NoRoom, ann.Woke);
        if (roomNextDoor)
            Assert.Equal(Waking.Bed, ann.Woke);
    }

    [Fact]
    public void Killed_asleep_they_wake_up_in_their_bed_after_a_restart()
    {
        string path = Path.Combine(_folder, "bed.db");
        uint bed;
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            ClientSession ann = Enter(s, "Ann", ("stone", 5)), ben = Enter(s, "Ben", ("club", 1));
            bed = House(s, "ann", 0).Beds[0];
            s.Run(40);
            ann.UsePiece(bed);
            s.Run(10);
            Leave(s, ann);
            bool killed = false;
            ben.HitReceived += (_, _, dead, _) => killed |= dead;
            Beat(s, ben, () => killed);
            s.Server.SaveNow();
        }
        _joined = 0;
        using (var store = new SqliteWorldStore(path))
        {
            var s = World(store);
            var (ann, told) = Return(s, "Ann");
            Assert.Equal((SleepFate.Killed, Waking.Bed, bed), (told!.Value.Fate, ann.Woke, ann.Bed.Piece));
            Assert.True(ann.Pack.Empty);
            Assert.True(Vector3.Distance(Field, ann.Predicted.Position) > 2.5f);
            s.Server.SaveNow();
        }
        _joined = 0;
        using (var store = new SqliteWorldStore(path))
            Assert.InRange(Return(World(store), "Ann").Who.Bed.In, 290, 300);
    }

    [Fact]
    public void Everyone_has_one_bed_and_nobody_takes_that_of_another()
    {
        var s = World();
        ClientSession ann = Enter(s, "Ann", ("stone", 1)), ben = Enter(s, "Ben", ("stone", 1));
        var (_, beds) = House(s, "ann", 0, 2);
        s.Run(40);
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        ben.UsePiece(beds[0]);
        s.Run(10);
        Assert.Equal([BuildProblem.Private], refused);
        ann.Greet(ben.LocalId);
        s.Run(5);
        ben.Greet(ann.LocalId);
        s.Run(5);
        ann.Allow("Ben", true);
        s.Run(5);
        ben.UsePiece(beds[0]);
        s.Run(10);
        Assert.Equal(beds[0], ben.Bed.Piece);
        ann.BuildRefused += refused.Add;
        ann.UsePiece(beds[0]);
        s.Run(10);
        Assert.Equal([BuildProblem.Private, BuildProblem.TakenBed], refused);
        ben.UsePiece(beds[1]);
        s.Run(10);
        ann.UsePiece(beds[0]);
        s.Run(10);
        Assert.Equal((beds[0], beds[1]), (ann.Bed.Piece, ben.Bed.Piece));
        // No longer welcome
        ann.Allow("Ben", false);
        s.Run(5);
        Assert.Equal(0u, ben.Bed.Piece);
        Die(s, ben);
        s.Run(40);
        Assert.Equal(Waking.Start, ben.Woke);
        ann.UsePiece(beds[1]);
        s.Run(10);
        Assert.Equal((beds[1], 0u), (ann.Bed.Piece, ben.Bed.Piece));
        // Taken down, it is nobody's.
        ann.GiveItem(Data.Find("stone_hammer")!.Index, 1);
        s.Run(5);
        ann.Hold(ann.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == Data.Find("stone_hammer")!.Index));
        s.Run(5);
        ann.TakeDown(beds[1]);
        s.Run(10);
        Assert.Equal(0u, ann.Bed.Piece);
    }
}
