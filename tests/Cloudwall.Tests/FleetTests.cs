using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Ships that people built: what is on them, and what is left of them after a restart.</summary>
public sealed partial class FleetTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-fleet").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static GameData Data => LivingTests.Real;
    private static ushort Item(string id) => Data.Find(id)!.Index;
    private static readonly Vector3 Start = new(0f, 10f, 0f);
    private static readonly Vector3 High = Start + new Vector3(0f, 80f, 0f);

    /// <summary>A small ship that flies: two keels, floors beside them, and four balloons on pillars.</summary>
    private static readonly (string Item, Place At)[] Small =
    [
        ("keel", default), ("keel", new(0, 0, 1)), ("keel", new(0, 0, 2)), ("wood_floor", new(-1, 0, 0)), ("wood_floor", new(1, 0, 0)), ("wood_floor", new(-1, 0, 1)), ("wood_floor", new(1, 0, 1)),
        ("wood_pillar", new(-1, 0, 0)), ("wood_pillar", new(2, 0, 0)), ("wood_pillar", new(-1, 0, 2)), ("wood_pillar", new(2, 0, 2)),
        ("balloon", new(-1, 1, 0)), ("balloon", new(1, 1, 0)), ("balloon", new(-1, 1, 1)), ("balloon", new(1, 1, 1)),
        ("sail", default), ("helm", new(0, 0, 1)), ("engine", new(0, 0, 2)), ("chest", new(-1, 0, 1, 1)),
    ];

    internal static IEnumerable<(PieceKind, Place)> SmallShip => Small.Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At));

    private static Ship Launch(Session s, Vector3 at, string owner = "ann", float yaw = 0.4f)
    {
        var ship = s.Server.Launch(Small.Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), at, yaw, owner);
        Assert.All(ship.Home.Pieces, p => Assert.True(p.Strength > 0));
        return ship;
    }

    private static uint Part(Ship ship, PieceShape shape) => ship.Home.Pieces.First(p => p.Shape == shape).Id;
    private static uint PartAt(Ship ship, SlotKind slot, int x, int level, int z) => ship.Home.At(new Slot(slot, x, level, z))!.Id;

    private readonly Dictionary<ClientSession, int> _peers = [];
    private int _joined;

    private ClientSession Enter(Session s, string name, params string[] tools)
    {
        var c = s.Join(name, tools);
        _peers[c] = _joined++;
        return c;
    }

    private void Leave(Session s, ClientSession c, int wait = 40)
    {
        s.Clients.Remove(c);
        s.Net.ServerEnd.Disconnect(_peers[c], "");
        s.Run(wait);
    }

    /// <summary>All there is of something, in whatever lies about, in packs and in chests on ships.</summary>
    private static int All(Session s, string item) => s.Objects.Ids.SelectMany(id => s.Objects.ContentsOf(id) ?? []).Concat(s.Server.Ships.Values.SelectMany(ship => ship.Home.Pieces).SelectMany(p => s.Server.InsideOf(p.Id)))
        .Where(i => !i.Empty && i.Item == Item(item)).Sum(i => i.Count);

    [Fact]
    public void People_stand_on_a_ship_that_flies_and_see_it_where_the_server_does()
    {
        var s = new Session(Start, data: Data) { Predicts = true, Control = _ => (0f, 0f, 0f, Buttons.None) };
        var ann = Enter(s, "ann");
        var ship = Launch(s, High);
        ship.Steered = _ => new ShipWish(new(0f, 0.5f, -8f), 0.3f);
        s.Run(10);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Run(300);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
        Assert.InRange(Vector3.Distance(ann.Predicted.Position, new(3f, 0f, 2f)), 0f, 0.02f);
        int corrected = ann.Corrections;
        s.Run(300);
        Assert.Equal(corrected, ann.Corrections);
        Assert.Equal((ship.Id, ann.Predicted.Position), (s.Server.StateOf(ann.LocalId)!.Value.Frame, s.Server.StateOf(ann.LocalId)!.Value.Position));
    }

    [Fact]
    public void Everything_aboard_is_still_there_after_the_server_was_killed()
    {
        string path = Path.Combine(_folder, "fleet.db");
        Vector3 where;
        float yaw;
        ushort id;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data, clock: () => 1_000_000);
            ClientSession ann = Enter(s, "Ann"), ben = Enter(s, "Ben");
            var ship = Launch(s, High);
            ship.Steered = _ => new ShipWish(new(0f, 0f, -6f), 0.2f);
            id = ship.Id;
            s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("iron"), 7));
            s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 30));
            s.Objects.DropAboard(id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("stone"), 9)]);
            s.Objects.AddFlyer(id, new ObjectPose(new(-3f, 0f, 0f), Quaternion.Identity), new FlyerKind(3), "ann", 41f);
            s.Server.PutAboard(ann.LocalId, id, new(0f, 0.05f, 4f));
            s.Server.PutAboard(ben.LocalId, id, new(3f, 0.05f, 2f));
            s.Run(320);
            Leave(s, ben);
            // The server saves by itself every two seconds.
            while (s.Server.CurrentTick % 60 != 5)
                s.Run(1);
            s.Server.SaveNow();
            // What it does from here on is lost, but nothing else.
            var at = ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames);
            (where, yaw) = (at.Middle, at.Yaw);
            s.Run(45);
            Assert.True(Vector3.Distance(where, ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames).Middle) > 1f);
            store.Flush();
        }
        for (int round = 0; round < 2; round++)
        {
            using var store = new SqliteWorldStore(path);
            var s = new Session(Start, store, Data, clock: () => 1_000_000);
            var ship = Assert.Single(s.Server.Ships.Values);
            var at = ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames);
            Assert.Equal((id, "ann", where, yaw), (ship.Id, ship.Owner, at.Middle, at.Yaw));
            Assert.Equal((default, 0f), (at.Speed, at.Spin));
            Assert.Equal(Small.OrderBy(p => p.ToString()), ship.Home.Pieces.Select(p => (p.Kind.Item.Id, p.At)).OrderBy(p => p.ToString()));
            Assert.Empty(s.Server.Builds!.Buildings);
            Assert.Equal((7, 30, 9), (All(s, "iron"), All(s, "charcoal"), All(s, "stone")));
            // It rested in the meantime.
            var (owner, life) = s.Objects.FlyerOf(Assert.Single(s.Objects.Flyers));
            Assert.True(owner == "ann" && life >= 41f);
            Assert.Equal(id, s.Objects.FrameOf(s.Objects.Flyers.Single()));
            s.Run(60);
            // Both sleep aboard, as Ann was there when the server died.
            Assert.Equal(2, s.Server.SleeperCount);
            var ben = s.Join("Ben");
            Assert.Equal(id, ben.Predicted.Frame);
            Assert.InRange(Vector3.Distance(ben.Predicted.Position, new(3f, 0f, 2f)), 0f, 0.1f);
            // Other things that are built get numbers of their own.
            Assert.DoesNotContain(Launch(s, High + new Vector3(60f, 0f, 0f)).Home.Pieces, p => ship.Home.Pieces.Any(o => o.Id == p.Id));
            store.Flush();
        }
    }

    [Fact]
    public void A_ship_tied_to_an_island_is_still_beside_it_after_a_restart()
    {
        string path = Path.Combine(_folder, "tied.db");
        Vector3 beside;
        using (var store = new SqliteWorldStore(path))
        {
            var s = AboardTests.Start(store, seed: 4);
            var island = s.Server.Islands!.All.Values.MinBy(i => i.Id)!;
            beside = new Vector3(island.Shape.Radius + 10f, 5f, 0f);
            var ship = Launch(s, island.Frame.PositionAt(s.Server.CurrentTick) + beside);
            ship.Frame.Add(ship.Frame.Last with { Start = s.Server.CurrentTick + 1, Parent = island.Id, At = beside });
            ship.Tied = island.Id;
            s.Run(200);
            s.Server.SaveNow();
            store.Flush();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = AboardTests.Start(store, seed: 4);
            var ship = Assert.Single(s.Server.Ships.Values, o => o.Owner == "ann");
            s.Run(100);
            Assert.True(ship.Tied > 0);
            var island = s.Server.Islands!.All[(ushort)ship.Tied];
            Assert.True(Vector3.Distance(ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames).Middle - island.Frame.PositionAt(s.Server.CurrentTick), beside) < 0.01f);
        }
    }

    [Fact]
    public void Nothing_is_lost_when_the_floor_under_a_full_chest_is_taken_away()
    {
        var s = new Session(Start, data: Data);
        ClientSession ann = Enter(s, "Ann"), ben = Enter(s, "Ben");
        var ship = Launch(s, High);
        s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("iron"), 7));
        s.Objects.DropAboard(ship.Id, new ObjectPose(new(-3f, 0.1f, 3f), Quaternion.Identity), [new ItemStack(Item("stone"), 9)]);
        s.Objects.DropAboard(ship.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("hide"), 3)]);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(0f, 0.05f, 4f));
        s.Server.PutAboard(ben.LocalId, ship.Id, new(-3f, 0.05f, 3.5f));
        s.Run(320);
        Leave(s, ben);
        Assert.Equal(1, s.Server.SleeperCount);
        s.Server.BreakPiece(PartAt(ship, SlotKind.Cell, -1, 0, 1));
        s.Run(60);
        Assert.Equal((7, 9, 3), (All(s, "iron"), All(s, "stone"), All(s, "hide")));
        // The chest too, and half of the floor: everything lies on what is left of the deck.
        foreach (uint id in s.Objects.Ids)
        {
            Assert.Equal(ship.Id, s.Objects.FrameOf(id));
            Vector3 local = ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames).ToLocal(s.Objects.PoseOf(id)!.Value.Position);
            Assert.InRange(local.Y, 0f, 0.5f);
            Assert.True(ship.Home.At(new Slot(SlotKind.Cell, Building.CellOf(local.X + 1.5f), 0, Building.CellOf(local.Z + 1.5f))) != null, $"nothing is under {local}");
        }
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [var one] && one.Item == Item("chest"));
        Assert.Equal(ship.Home.Pieces.Count, ann.Frames.Ship(ship.Id)!.Hull!.Count);
        // There is nothing below Ben any more but the ground, 80 m further down.
        s.Run(60);
        Assert.Equal(0, s.Server.SleeperCount);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_a_ship_is_no_more_nobody_is_left_on_it_and_no_trace_stays_in_the_world(bool takenApart)
    {
        string path = Path.Combine(_folder, $"gone-{takenApart}.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data) { Predicts = true, Control = _ => (0f, 0f, 0f, Buttons.None) };
            var ann = Enter(s, "Ann");
            var ground = s.Map.HeightAt(0f, 0f);
            var ship = Launch(s, new Vector3(0f, ground + 1f, 0f));
            s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("iron"), 7));
            s.Objects.AddFlyer(ship.Id, new ObjectPose(new(3f, 0f, 0f), Quaternion.Identity), new FlyerKind(3), "ann", 41f);
            s.Server.PutAboard(ann.LocalId, ship.Id, new(0f, 0.05f, 4f));
            s.Run(30);
            s.Server.SaveNow();
            Vector3 before = s.Server.Frames.At(ship.Id, s.Server.CurrentTick).ToWorld(ann.Predicted.Position);
            if (takenApart)
            {
                // Everything hangs from the first keel.
                s.Server.BreakPiece(PartAt(ship, SlotKind.Cell, 0, 0, 0));
                s.Run(40);
                Assert.True(Vector3.Distance(ann.Predicted.Position, before) < 2f, $"{ann.Predicted.Position} instead of {before}");
                Assert.Equal(7, All(s, "iron"));
                Assert.Single(s.Objects.Flyers);
                Assert.All(s.Objects.Ids, id => Assert.Equal(0, s.Objects.FrameOf(id)));
            }
            else
            {
                bool died = false;
                ann.Died += (cause, _) => died |= cause == DeathCause.Void;
                s.Server.Lose(ship);
                s.Run(40);
                Assert.True(died);
                Assert.Empty(s.Objects.Flyers);
                Assert.Equal(0, All(s, "iron"));
            }
            Assert.Equal(0, ann.Predicted.Frame);
            Assert.True(s.Server.Ships.Count == 0 && ann.Frames.Ships.Count == 0);
            s.Server.SaveNow();
            store.Flush();
        }
        using var again = new SqliteWorldStore(path);
        var world = again.Load();
        Assert.True(world.Ships is null or { Count: 0 });
        Assert.Empty(world.Pieces);
        Assert.DoesNotContain(world.Objects, o => o.Island != 0);
    }

    [Fact]
    public void A_new_ship_never_gets_the_number_of_one_that_someone_left_aboard()
    {
        string path = Path.Combine(_folder, "numbers.db");
        ushort first;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data);
            var ann = Enter(s, "Ann");
            s.Run(320);
            var changes = new WorldChanges { LandId = GatherTests.Land.Id };
            first = ShipFrame.FirstId;
            changes.Players.Add(new PlayerRecord("Cat", 0, new MoveState { Frame = first, Position = new(1f, 0f, 1f) }, float.NaN, []));
            store.Save(changes);
            store.Flush();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data);
            Assert.NotEqual(first, Launch(s, High).Id);
            Assert.Equal(0, s.Join("Cat").Predicted.Frame);
        }
    }
}
