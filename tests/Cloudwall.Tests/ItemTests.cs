using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cloudwall.Tests;

public class PackTests
{
    internal const string Rules = """{ "pack": { "slots": 6, "comfortKg": 10, "maxKg": 20, "slowestPercent": 50 }, "dropMinutes": 2 }""";
    internal const string Items = """
        [
          { "id": "stone", "name": "Stone", "kg": 1.5, "stack": 5 },
          { "id": "leaf", "name": "Leaf", "kg": 0, "stack": 10 },
          { "id": "axe", "name": "Axe", "kg": 2, "uses": 50 },
          { "id": "branch", "name": "Branch", "kg": 0.5, "stack": 20 }
        ]
        """;
    internal static readonly GameData Data = GameData.Parse(Items, Rules);
    internal const ushort Stone = 0, Leaf = 1, Axe = 2, Branch = 3;

    [Fact]
    public void The_real_files_are_valid()
    {
        string At(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name));
        var data = GameData.Parse(At("items.json"), At("rules.json"), At("recipes.json"), At("pieces.json"));
        Assert.NotNull(data.Find("stone"));
        Assert.NotNull(data.Gathering);
        Assert.True(data.HasShovels);
        Assert.Equal(40, data.Pack.Slots);
        Assert.True(data.ItemsText.Length < GameData.MaxText);
    }

    [Theory]
    [InlineData("""[{ "id": "Stone", "name": "x", "kg": 1 }]""", "usable id")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 1 }, { "id": "a", "name": "y", "kg": 1 }]""", "listed twice")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": -1 }]""", "Weights")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 0.0001 }]""", "Weights")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 1, "stak": 5 }]""", "stak")]
    [InlineData("""[{ "id": "a", "name": "x" }]""", "kg")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 1, "stack": 5, "uses": 3 }]""", "stack must be 1")]
    [InlineData("""[null]""", "empty")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 1, "tool": "saw" }]""", "must be axe")]
    [InlineData("""[{ "id": "a", "name": "x", "kg": 1, "power": 0 }]""", "power")]
    [InlineData("""[{ "id": "a" """, "can't be read")]
    public void Mistakes_in_the_files_are_explained(string items, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GameData.Parse(items, Rules)).Message);

    [Fact]
    public void Stacks_fill_before_new_slots_and_weight_is_the_limit()
    {
        var pack = new Pack(Data);
        Assert.Equal(3, pack.Add(new ItemStack(Stone, 3)));
        Assert.Equal(4, pack.Add(new ItemStack(Stone, 4)));
        Assert.Equal([5, 2, 0, 0, 0, 0], pack.Slots.Select(s => (int)s.Count));
        Assert.Equal(10500, pack.Grams);
        Assert.Equal(2, pack.Slow);
        // 20 kg holds 13 stones.
        Assert.Equal(6, pack.Add(new ItemStack(Stone, 50)));
        Assert.Equal(19500, pack.Grams);
        Assert.Equal(0, pack.Add(new ItemStack(Axe, 1)));
        // Things without weight still need space: three slots are left.
        Assert.Equal(30, pack.Add(new ItemStack(Leaf, 99)));
        Assert.Equal(0, pack.Add(new ItemStack(Branch, 1)));
    }

    [Fact]
    public void Worn_things_never_merge()
    {
        var pack = new Pack(Data);
        pack.Add(new ItemStack(Axe, 1, 10));
        pack.Add(new ItemStack(Axe, 1, 20));
        Assert.True(pack.Move(0, 1, 1));
        Assert.Equal([20, 10], pack.Slots.Take(2).Select(s => (int)s.Wear));
        Assert.True(pack.Move(0, 4, 1));
        Assert.Equal(20, pack.Slots[4].Wear);
    }

    [Fact]
    public void Part_of_a_stack_cannot_be_swapped()
    {
        var pack = new Pack(Data);
        pack.Add(new ItemStack(Stone, 4));
        pack.Add(new ItemStack(Leaf, 4));
        Assert.False(pack.Move(0, 1, 2));
        Assert.True(pack.Move(0, 1, 4));
        Assert.Equal(Leaf, pack.Slots[0].Item);
    }

    [Fact]
    public void Random_handling_never_creates_or_destroys_anything()
    {
        var random = new Random(7);
        for (int round = 0; round < 300; round++)
        {
            var pack = new Pack(Data);
            var expected = new int[4];
            for (int i = 0; i < 200; i++)
            {
                switch (random.Next(3))
                {
                    case 0:
                        var add = new ItemStack((ushort)random.Next(4), (ushort)random.Next(1, 12));
                        if (add.Item == Axe) add = add with { Wear = (ushort)random.Next(3) };
                        int room = pack.RoomFor(add), added = pack.Add(add);
                        Assert.Equal(room, added);
                        expected[add.Item] += added;
                        break;
                    case 1:
                        var taken = pack.Take(random.Next(-1, 8), random.Next(-1, 8));
                        if (!taken.Empty) expected[taken.Item] -= taken.Count;
                        break;
                    default:
                        pack.Move(random.Next(-1, 8), random.Next(-1, 8), random.Next(-1, 8));
                        break;
                }
                var actual = new int[4];
                foreach (var s in pack.Slots.Where(s => !s.Empty))
                {
                    actual[s.Item] += s.Count;
                    Assert.True(s.Count <= Data.Items[s.Item].Stack);
                }
                Assert.Equal(expected, actual);
                Assert.Equal(actual.Select((n, k) => n * Data.Items[k].Grams).Sum(), pack.Grams);
                Assert.True(pack.Grams <= Data.Pack.MaxGrams);
            }
        }
    }
}

public sealed class ItemServerTests : IDisposable
{
    private const ushort Stone = PackTests.Stone, Leaf = PackTests.Leaf, Axe = PackTests.Axe, Branch = PackTests.Branch;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class Session
    {
        public readonly FakeNetwork Net;
        public readonly GameServer Server;
        public readonly FakeObjectPhysics Physics = new();
        public readonly List<ClientSession> Clients = [];
        private readonly ICollisionWorld _collision;
        private int _tick;
        public double Now => _tick * (double)SimConfig.TickDelta;

        public Session(IWorldStore? store = null, GameData? data = null, int delay = 0, bool shortcuts = true,
            float voidHeight = -150f, ICollisionWorld? collision = null, Func<uint, int, Vector3>? spawn = null)
        {
            _collision = collision ?? new FlatCollision();
            Net = new FakeNetwork(delay);
            Server = new GameServer(Net.ServerEnd, _collision, new ServerOptions
            {
                Store = store, Data = data ?? PackTests.Data, ObjectPhysics = Physics, AllowShortcuts = shortcuts, VoidHeight = voidHeight,
                SpawnPoint = spawn ?? ((_, _) => Vector3.Zero),
            });
        }

        public ClientSession Join(string name)
        {
            var c = new ClientSession(Net.AddClient(), name, _collision);
            Clients.Add(c);
            Run(8);
            return c;
        }

        public void Run(int ticks, Action? drive = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in Clients) c.Poll(Now);
                if (drive != null) drive();
                else foreach (var c in Clients) c.Tick(0, 0, 0, Buttons.None, Now);
            }
        }
    }

    private static int Carried(ClientSession c, ushort item) => c.Pack.Slots.Where(s => !s.Empty && s.Item == item).Sum(s => s.Count);

    [Fact]
    public void Dropped_things_can_be_picked_up_by_someone_else_exactly_once()
    {
        var s = new Session(delay: 3);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben"), cat = s.Join("Cat");
        ann.GiveItem(Stone, 5);
        s.Run(20);
        Assert.Equal(5, Carried(ann, Stone));
        ann.DropItem(0, 3);
        s.Run(60);
        Assert.Equal(2, Carried(ann, Stone));
        var pile = Assert.Single(ben.Objects).Value;
        Assert.Equal(new ItemStack(Stone, 3), pile.Items);
        ben.PickUp(pile.Id);
        cat.PickUp(pile.Id);
        ben.PickUp(pile.Id);
        s.Run(30);
        Assert.Equal(3, Carried(ben, Stone) + Carried(cat, Stone));
        Assert.Empty(ann.Objects);
        Assert.Equal(0, s.Server.Objects!.Count);
    }

    [Fact]
    public void What_does_not_fit_stays_on_the_ground()
    {
        var s = new Session();
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        ann.GiveItem(Stone, 5);
        ben.GiveItem(Stone, 11);
        s.Run(20);
        ann.DropItem(0, 5);
        s.Run(60);
        ben.PickUp(Assert.Single(ben.Objects).Key);
        s.Run(20);
        Assert.Equal(13, Carried(ben, Stone));
        Assert.Equal(3, Assert.Single(ben.Objects).Value.Items.Count);
    }

    [Fact]
    public void The_same_things_dropped_together_make_one_pile()
    {
        var s = new Session();
        var ann = s.Join("Ann");
        ann.GiveItem(Branch, 9);
        ann.GiveItem(Axe, 2);
        s.Run(5);
        for (int i = 0; i < 3; i++) ann.DropItem(0, 3);
        ann.DropItem(1, 1);
        ann.DropItem(2, 1);
        s.Run(60);
        Assert.Equal([1, 1, 9], ann.Objects.Values.Select(o => (int)o.Items.Count).Order());
    }

    [Fact]
    public void Throwing_something_onto_a_pile_does_not_move_the_pile()
    {
        var s = new Session();
        var ann = s.Join("Ann");
        var objects = s.Server.Objects!;
        objects.Drop(new Vector3(5, 0, 0), [new ItemStack(Branch, 40)], default);
        s.Run(60);
        var there = objects.PoseOf(objects.Ids.Single())!.Value;
        objects.Drop(new Vector3(3, 0, 0), [new ItemStack(Branch, 1)], new Vector3(6, 0, 0));
        s.Run(100);
        var pile = Assert.Single(ann.Objects).Value;
        Assert.Equal((41, there), (pile.Items.Count, pile.Latest));
    }

    [Fact]
    public void Things_may_come_to_rest_and_disappear_in_the_same_tick()
    {
        var s = new Session();
        s.Join("Ann");
        var objects = s.Server.Objects!;
        for (int i = 0; i < 60; i++)
            objects.Drop(new Vector3(i - 30, 0, i % 2 * 5), [new ItemStack(i % 2 == 0 ? Stone : Axe, 1)], default);
        var ids = objects.Ids.ToList();
        s.Run(60);
        // Push each a little later than the last, so that some settle in exactly the tick in which their time is up.
        for (int i = 0; objects.Count > 0 && i < 200 * SimConfig.TickRate; i++)
        {
            uint left = 3900 - s.Server.CurrentTick;
            if (left < ids.Count + 10 && left >= 10 && objects.PoseOf(ids[(int)left - 10]) != null)
                objects.Push(ids[(int)left - 10], new Vector3(0, 0, 1), default);
            s.Run(1);
        }
        Assert.Equal(3900u, s.Server.CurrentTick);
    }

    [Fact]
    public void Requests_about_something_else_than_what_is_there_do_nothing()
    {
        var s = new Session();
        var ann = s.Join("Ann");
        ann.GiveItem(Stone, 2);
        ann.GiveItem(Leaf, 2);
        s.Run(5);
        // Both are sent before the answer to the first arrives, so the second still means the stones.
        ann.MoveItem(0, 1, 2);
        ann.DropItem(0, 2);
        s.Run(20);
        Assert.Empty(ann.Objects);
        Assert.Equal((2, 2), (Carried(ann, Stone), Carried(ann, Leaf)));
    }

    [Fact]
    public void Distance_and_permission_are_checked()
    {
        var s = new Session(shortcuts: false);
        var ann = s.Join("Ann");
        ann.GiveItem(Stone, 5);
        s.Run(5);
        Assert.Equal(0, Carried(ann, Stone));
        s.Server.Objects!.Drop(new Vector3(6, 0, 0), [new ItemStack(Stone, 1)], default);
        uint log = s.Server.Objects.Add(new ObjectPose(new Vector3(1, 0, 0), Quaternion.Identity), true);
        s.Run(20);
        foreach (uint id in ann.Objects.Keys.ToArray()) ann.PickUp(id);
        s.Run(5);
        Assert.True(ann.Pack.Empty);
        Assert.NotNull(s.Server.Objects.PoseOf(log));
        Assert.Equal(2, s.Server.Objects.Count);
    }

    [Fact]
    public void Damaged_requests_are_harmless()
    {
        var s = new Session();
        var ann = s.Join("Ann");
        ann.GiveItem(Stone, 5);
        s.Run(5);
        var raw = new FakeSender(s.Net);
        s.Run(3);
        raw.End.Send(0, [(byte)MessageType.Hello, .. BitConverter.GetBytes(SimConfig.ProtocolVersion), 3, (byte)'E', (byte)'v', (byte)'e', 0, 0], Delivery.Reliable);
        s.Run(5);
        raw.End.Send(0, [(byte)MessageType.MoveItem, 255, 255, 0, 0, 255, 255], Delivery.Reliable);
        raw.End.Send(0, [(byte)MessageType.DropItem, 255, 0, 0, 255, 255], Delivery.Reliable);
        raw.End.Send(0, [(byte)MessageType.GiveItem, 255, 255, 255, 255], Delivery.Reliable);
        raw.End.Send(0, [(byte)MessageType.PickUp, 1], Delivery.Reliable);
        s.Run(10);
        Assert.Equal(2, s.Server.PlayerCount);
        Assert.Equal(5, Carried(ann, Stone));
    }

    private sealed class FakeSender(FakeNetwork net) { public readonly FakeNetwork.End End = net.AddClient(); }

    [Fact]
    public void Carrying_too_much_slows_down_and_is_predicted()
    {
        float Walk(int stones)
        {
            var s = new Session(delay: 3);
            var ann = s.Join("Ann");
            ann.GiveItem(Stone, stones);
            s.Run(30);
            int before = ann.Corrections;
            s.Run(90, () => ann.Tick(0, 1, 0, Buttons.None, s.Now));
            Assert.Equal(before, ann.Corrections);
            return ann.Predicted.Position.Length();
        }
        float light = Walk(6), heavy = Walk(13);
        // 19.5 of 20 kg: 47% slower
        Assert.InRange(heavy / light, 0.5f, 0.56f);
    }

    [Fact]
    public void The_void_destroys_what_you_carry()
    {
        var s = new Session(voidHeight: -20f, collision: new FlatCollision(-1000f), spawn: (_, _) => new Vector3(0, 60, 0));
        var ann = s.Join("Ann");
        ann.GiveItem(Stone, 5);
        bool died = false;
        ann.Died += (_, _) => died = true;
        s.Run(20);
        Assert.Equal(5, Carried(ann, Stone));
        for (int i = 0; i < 300 && !died; i++) s.Run(1);
        s.Run(3);
        Assert.True(died && ann.Pack.Empty);
        Assert.Equal(0, s.Server.Objects!.Count);
    }

    [Fact]
    public void The_drowned_leave_each_thing_behind_on_its_own()
    {
        var water = new BoxCollision((new(-500, -1, -500), new(500, 0, 500))) { Water = 5f };
        var s = new Session(collision: water, spawn: (_, _) => new Vector3(0, 3.6f, 0));
        var ann = s.Join("Ann");
        ann.GiveItem(Stone, 3);
        ann.GiveItem(Axe, 1);
        bool died = false;
        ann.Died += (_, _) => died = true;
        for (int i = 0; i < 1200 && !died; i++) s.Run(1, () => ann.Tick(0, 0.01f, 0, Buttons.Sprint, s.Now));
        s.Run(40);
        Assert.True(died && ann.Pack.Empty);
        Assert.Equal(2, ann.Objects.Count);
        Assert.All(ann.Objects.Values, o => Assert.False(o.Items.Empty));
        foreach (uint id in ann.Objects.Keys.ToList())
        {
            ann.PickUp(id);
            s.Run(10);
        }
        Assert.Equal((3, 1), (Carried(ann, Stone), Carried(ann, Axe)));
        Assert.Empty(ann.Objects);
    }

    [Fact]
    public void Dropped_things_disappear_in_time_but_logs_do_not()
    {
        var s = new Session();
        var ann = s.Join("Ann");
        s.Server.Objects!.Add(new ObjectPose(new Vector3(3, 0, 0), Quaternion.Identity), true);
        ann.GiveItem(Stone, 3);
        s.Run(5);
        ann.DropItem(0, 3);
        s.Run(110 * SimConfig.TickRate);
        Assert.Equal(2, ann.Objects.Count);
        s.Run(25 * SimConfig.TickRate);
        Assert.Equal(ObjectKind.Log, Assert.Single(ann.Objects).Value.Kind);
    }

    // --- Saving ----------------------------------------------------------------------------------

    [Fact]
    public void Packs_piles_and_logs_survive_a_restart()
    {
        string path = Path.Combine(_folder, "items.db");
        ObjectPose log;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(store);
            var ann = s.Join("Ann");
            ann.GiveItem(Stone, 7);
            ann.GiveItem(Axe, 1);
            s.Run(5);
            ann.MoveItem(1, 5, 1);
            ann.DropItem(0, 4);
            uint id = s.Server.Objects!.Add(new ObjectPose(new Vector3(9, 0, 0), Quaternion.CreateFromYawPitchRoll(1, 2, 3)), true);
            s.Run(80);
            log = s.Server.Objects.PoseOf(id)!.Value;
            s.Server.SaveNow();
        }
        // The items are listed in another order now, and there is a new one.
        string shuffled = """
            [
              { "id": "new", "name": "New", "kg": 1 },
              { "id": "axe", "name": "Axe", "kg": 2, "uses": 50 },
              { "id": "stone", "name": "Stone", "kg": 1.5, "stack": 5 }
            ]
            """;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(store, GameData.Parse(shuffled, PackTests.Rules));
            var ann = s.Join("Ann");
            s.Run(20);
            string At(int slot) => ann.Pack.Slots[slot] is { Empty: false } i ? $"{i.Count} {ann.Data.Items[i.Item].Id}" : "";
            Assert.Equal(("1 stone", "1 axe", "1 stone"), (At(0), At(2), At(5)));
            Assert.Equal(2, ann.Objects.Count);
            var pile = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Drop);
            Assert.Equal(("stone", 4), (ann.Data.Items[pile.Items.Item].Id, (int)pile.Items.Count));
            var back = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Log).Latest;
            Assert.Equal(log.Position, back.Position);
            Assert.True(MathF.Abs(Quaternion.Dot(log.Rotation, back.Rotation)) > 0.9999f);
            // New things must not take the ids of saved ones.
            ann.DropItem(2, 1);
            s.Run(30);
            Assert.Equal(3, ann.Objects.Count);
        }
    }

    [Fact]
    public void A_world_with_unknown_items_refuses_to_open()
    {
        string path = Path.Combine(_folder, "unknown.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(store);
            s.Server.Objects!.Drop(Vector3.Zero, [new ItemStack(Stone, 1)], default);
            s.Run(40);
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        Assert.Contains("stone", Assert.Throws<InvalidDataException>(() => new Session(again, GameData.Empty)).Message);
    }

    [Fact]
    public void A_world_with_unknown_items_in_a_pack_refuses_to_open()
    {
        string path = Path.Combine(_folder, "unknown-pack.db");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(store);
            s.Join("Ann").GiveItem(Stone, 1);
            s.Run(10);
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        Assert.Contains("stone", Assert.Throws<InvalidDataException>(() => new Session(again, GameData.Empty)).Message);
    }

    [Fact]
    public void Worlds_from_before_items_are_upgraded_and_newer_ones_refused()
    {
        string path = Path.Combine(_folder, "old.db");
        void Sql(string text)
        {
            using var db = new SqliteConnection($"Data Source={path};Pooling=False");
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = text;
            command.ExecuteNonQuery();
        }
        // Exactly what Milestone 1 made.
        Sql("""
            CREATE TABLE facts (name TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE players (key TEXT PRIMARY KEY, name TEXT NOT NULL, start INTEGER NOT NULL,
                frame INTEGER NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL,
                facing REAL NOT NULL, flags INTEGER NOT NULL, stamina INTEGER NOT NULL, ground REAL);
            INSERT INTO players VALUES ('ann', 'Ann', 0, 0, 12, 0, 5, 0, 0, 0, 0, 1, 3000, NULL);
            """);
        for (int i = 0; i < 2; i++)
        {
            using var store = new SqliteWorldStore(path);
            var s = new Session(store);
            var ann = s.Join("Ann");
            Assert.Equal(12f, ann.Predicted.Position.X, 2);
            Assert.Equal(i * 2, Carried(ann, Stone));
            ann.GiveItem(Stone, 2);
            s.Run(5);
            s.Server.SaveNow();
        }
        Sql("UPDATE facts SET value = '999' WHERE name = 'version'");
        Assert.Contains("newer", Assert.Throws<InvalidDataException>(() => new SqliteWorldStore(path)).Message);
        // The refusal must not leave the file locked.
        Sql("DROP TABLE bans; DROP TABLE deeds; DROP TABLE reports; DROP TABLE losses; ALTER TABLE players DROP COLUMN look; ALTER TABLE players DROP COLUMN effect_strength; UPDATE facts SET value = '27' WHERE name = 'version'");
        new SqliteWorldStore(path).Dispose();
    }

    /// <summary>Applies every save to a pretend disk and counts what a server started from it would find.</summary>
    private sealed class CountingStore : IWorldStore
    {
        private readonly Dictionary<string, PlayerRecord> _players = [];
        private readonly Dictionary<uint, SavedObject> _objects = [];
        public int Saves;
        public Action<Dictionary<string, int>>? Check;

        public WorldChanges Load() => new();
        public void Flush() { }
        public void Dispose() { }

        public void Save(WorldChanges changes)
        {
            foreach (uint id in changes.GoneObjects) _objects.Remove(id);
            foreach (var o in changes.Objects) _objects[o.Id] = o;
            foreach (var p in changes.Players) _players[p.Name] = p;
            Saves++;
            Check?.Invoke(_players.Values.SelectMany(p => p.Pack).Concat(_objects.Values.SelectMany(o => o.Contents))
                .GroupBy(s => s.Item).ToDictionary(g => g.Key, g => g.Sum(s => s.Count)));
        }
    }

    [Fact]
    public void Every_single_save_contains_every_item_exactly_once()
    {
        var store = new CountingStore();
        var s = new Session(store, delay: 1);
        var random = new Random(11);
        var players = Enumerable.Range(0, 6).Select(i => s.Join($"P{i}")).ToList();
        foreach (var p in players)
        {
            p.GiveItem(Stone, 6);
            p.GiveItem(Branch, 12);
            p.GiveItem(Axe, 1);
        }
        s.Run(5);
        s.Server.SaveNow();
        int checks = 0, picks = 0, joins = 0;
        store.Check = found =>
        {
            Assert.Equal((36, 72, 6), (found["stone"], found["branch"], found["axe"]));
            checks++;
        };
        for (int i = 0; i < 2500; i++)
        {
            var p = players[random.Next(players.Count)];
            var full = p.Pack.Slots.Select((x, k) => (x, k)).Where(x => !x.x.Empty).Select(x => x.k).ToList();
            switch (random.Next(6))
            {
                case 0 or 1 when full.Count > 0:
                    p.DropItem(full[random.Next(full.Count)], random.Next(1, 6));
                    break;
                case 2 or 3 when p.Objects.Count > 0:
                    p.PickUp(p.Objects.Keys.ElementAt(random.Next(p.Objects.Count)));
                    picks++;
                    break;
                case 4 when full.Count > 0:
                    p.MoveItem(full[random.Next(full.Count)], random.Next(6), random.Next(1, 6));
                    break;
                case 5 when random.Next(40) == 0:
                    // Leave in the middle of everything and come straight back.
                    int at = players.IndexOf(p);
                    s.Clients.Remove(p);
                    players[at] = s.Join($"P{at}");
                    joins++;
                    break;
            }
            s.Run(1);
            s.Server.SaveNow();
        }
        Assert.True(checks > 1000 && picks > 100 && joins > 3, $"{checks} {picks} {joins}");
    }
}
