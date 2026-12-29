using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Animals, what is made of them, and what people wear.</summary>
public sealed class HuntTests : IDisposable
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = GatherTests.Land;
    private static readonly CreatureRules Rabbit = Data.Animals!.Kinds.Single(k => k.Kind == CreatureKind.Rabbit);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-hunt").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;
    private static readonly Vector3 Meadow = LivingTests.In("Meadow") is var m && m != default ? m : new(Land.Starts[0].X, Land.SurfaceAt(Land.Starts[0].X, Land.Starts[0].Z), Land.Starts[0].Z);

    private static void Give(LivingTests.World w, ClientSession c, string item, int count = 1)
    {
        c.GiveItem(Item(item).Index, count);
        w.Run(4);
    }

    private static int Slot(ClientSession c, string item) => c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(item).Index);
    private static string? Wears(ClientSession c, WornOn place) => c.Pack.Worn[(int)place - 1] is { Empty: false } s ? Data.Items[s.Item].Id : null;

    // --- Ways -----------------------------------------------------------------------------------

    [Fact]
    public void Everyone_works_out_the_same_way_from_one_message()
    {
        var random = new Random(3);
        for (int i = 0; i < 500; i++)
        {
            var from = new Vector2(random.NextSingle() * 2000f - 1000f, random.NextSingle() * 2000f - 1000f);
            var leg = Leg.Between((uint)random.Next(100_000), from, from + new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 14f, 0.5f + random.NextSingle() * 7f);
            var w = new PacketWriter();
            leg.Write(w);
            Assert.InRange(w.Length, 1, 20);
            var r = new PacketReader(w.Span);
            var same = Leg.Read(ref r);
            Assert.True(r.Complete);
            for (int t = -10; t < 120; t += 7)
                Assert.Equal(leg.At(leg.Start + t), same.At(leg.Start + t));
            Assert.InRange(MathF.Abs(MathF.IEEERemainder(leg.Facing - same.Facing, MathF.Tau)), 0f, 0.02f);
            Assert.Equal(leg.To, leg.At(leg.Start + leg.Ticks + 1));
        }
    }

    [Fact]
    public void A_trail_shows_where_something_was_before_its_latest_turn()
    {
        var trail = new Trail(Leg.Standing(100, new(1, 1), 0f));
        trail.Add(Leg.Between(130, new(1, 1), new(4, 1), 3f));
        trail.Add(Leg.Between(145, new(2.5f, 1), new(2.5f, 4), 3f));
        Assert.Equal(new Vector2(1, 1), trail.At(50));
        Assert.Equal(new Vector2(1, 1), trail.At(129));
        Assert.InRange(trail.At(140).X, 1.9f, 2.1f);
        Assert.InRange(trail.At(155).Y, 1.9f, 2.1f);
    }

    // --- Living ---------------------------------------------------------------------------------

    private static bool Dry(Vector2 at) => float.IsFinite(Land.SurfaceAt(at.X, at.Y)) && !(Land.WaterAt(at.X, at.Y, out _) > Land.SurfaceAt(at.X, at.Y));

    [Fact]
    public void Animals_appear_around_people_but_never_where_anyone_could_notice()
    {
        var w = new LivingTests.World(Meadow, Data);
        var ann = w.Join("Ann");
        w.Run(60);
        var here = new Vector2(Meadow.X, Meadow.Z);
        var all = w.Server.Creatures!.All.Values.ToList();
        Assert.InRange(all.Count, 8, 60);
        foreach (var c in all)
        {
            Assert.True(Vector2.Distance(c.Trail.At(w.Server.CurrentTick), here) > 40f);
            Assert.True(Dry(c.Trail.At(w.Server.CurrentTick)));
        }
        // Nobody hears about any far away.
        Assert.NotEmpty(ann.Creatures);
        Assert.All(ann.Creatures.Values, c => Assert.True(Vector2.Distance(c.Trail.Latest.From, here) < 135f));
        // They don't pile up over time, nor when someone comes and goes.
        w.Run(30 * 60);
        Assert.InRange(w.Server.Creatures.All.Count, 1, all.Count + 25);
    }

    [Fact]
    public void Everyone_sees_an_animal_in_the_same_place()
    {
        var w = new LivingTests.World(Meadow, Data);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        w.Run(30);
        w.Server.Creatures!.Scatter(new(Meadow.X, Meadow.Z), 30f, 12, w.Server.CurrentTick);
        for (int i = 0; i < 60; i++)
        {
            w.Run(15);
            uint then = w.Server.CurrentTick - 4;
            foreach (var c in new[] { ann, bob })
                foreach (var (id, seen) in c.Creatures)
                    if (w.Server.Creatures.All.TryGetValue(id, out var real))
                        Assert.InRange(Vector2.Distance(real.Trail.At(then), seen.Trail.At(then)), 0f, 0.02f);
        }
        Assert.True(ann.Creatures.Count > 3);
        Assert.Equal(ann.Creatures.Keys.Order(), bob.Creatures.Keys.Order());
    }

    [Fact]
    public void They_run_from_people_and_never_through_walls_water_or_off_the_edge()
    {
        var map = new TerrainMap(Land);
        // A wall along a line that they must not cross
        float wall = Meadow.X + 15f;
        var creatures = new WorldCreatures(map, Data.Animals!, (a, b) => (a.X < wall) != (b.X < wall));
        var places = Land.Starts.Concat(Land.Places).Select(p => new Vector2(p.X, p.Z)).ToList();
        foreach (var place in places)
            creatures.Scatter(place, 25f, 12, 1);
        var side = creatures.All.Values.ToDictionary(c => c.Id, c => c.Trail.Latest.From.X < wall);
        float fastest = 0f;
        var before = creatures.All.Values.ToDictionary(c => c.Id, c => c.Trail.At(1));
        for (uint t = 2; t < 30 * 90; t++)
        {
            // Someone chases through each group
            var people = places.Select((p, i) => new Vector3(p.X + MathF.Cos(t * 0.01f + i) * 15f, 0f, p.Y + MathF.Sin(t * 0.013f) * 15f)).ToList();
            creatures.Update(t, people);
            foreach (var c in creatures.All.Values)
            {
                var at = c.Trail.At(t);
                Assert.True(Dry(at), $"{c.Rules.Kind} in water or the void at {at}");
                if (side.TryGetValue(c.Id, out bool left))
                    Assert.Equal(left, at.X < wall);
                if (before.TryGetValue(c.Id, out var last))
                    fastest = MathF.Max(fastest, Vector2.Distance(at, last) * SimConfig.TickRate);
                before[c.Id] = at;
            }
        }
        // They ran, but nobody jumped.
        Assert.InRange(fastest, 5f, Data.Animals!.Kinds.Where(k => k.Attack == null).Max(k => k.Flee) + 0.2f);
    }

    [Fact]
    public void Someone_in_a_cellar_scares_nothing_but_keeps_the_animals_above()
    {
        var creatures = new WorldCreatures(new TerrainMap(Land), Data.Animals!, (_, _) => false);
        var below = new Vector3(Meadow.X, Meadow.Y - 3f, Meadow.Z);
        var elsewhere = Land.Starts.Concat(Land.Places).MaxBy(p => Vector2.Distance(new(p.X, p.Z), new(Meadow.X, Meadow.Z)));
        var other = new Vector3(elsewhere.X, 0f, elsewhere.Z);
        var rabbit = creatures.Add(Rabbit, new(Meadow.X + 3f, Meadow.Z), 1);
        for (uint t = 2; t < 30 * 60; t++)
        {
            creatures.Update(t, [below, other], [new(1, other)]);
            Assert.Equal(0u, rabbit.RunsSince);
        }
        Assert.Contains(rabbit.Id, creatures.All.Keys);
    }

    [Fact]
    public void One_that_is_chased_runs_and_gets_out_of_breath()
    {
        var map = new TerrainMap(Land);
        var creatures = new WorldCreatures(map, Data.Animals!, (_, _) => false);
        int caught = 0;
        for (int round = 0; round < 10; round++)
        {
            var c = creatures.Add(Rabbit, new(Meadow.X, Meadow.Z), 1);
            var hunter = new Vector2(Meadow.X + 9f, Meadow.Z);
            for (uint t = 1; t < 30 * 20; t++)
            {
                creatures.Update(t, [new Vector3(hunter.X, 0f, hunter.Y)]);
                var to = c.Trail.At(t) - hunter;
                // Sprinting straight after it
                hunter += Vector2.Normalize(to) * MathF.Min(to.Length(), Locomotion.SprintSpeed / SimConfig.TickRate);
                if (t < 60)
                    Assert.True(to.Length() > 1.5f, "it must not be caught at once");
                if (to.Length() < 1f)
                {
                    caught++;
                    break;
                }
            }
            creatures.Hurt(c, 10, 1);
        }
        Assert.InRange(caught, 8, 10);
    }

    // --- Hunting --------------------------------------------------------------------------------

    /// <summary>A world where only what a test adds is alive.</summary>
    private static GameData Tame(string alarm = "0") => LivingTests.With(("walk", "0.1"), ("alarm", alarm), ("meadow", "0"), ("forest", "0"), ("highlands", "0"));

    private static (LivingTests.World World, ClientSession Ann, WorldCreatures.Creature Rabbit) Meet(GameData data)
    {
        var w = new LivingTests.World(Meadow + new Vector3(0, 0.05f, 0), data);
        var ann = w.Join("Ann");
        var rabbit = w.Server.Creatures!.Add(data.Animals!.Kinds[0], new(Meadow.X, Meadow.Z - 1.5f), w.Server.CurrentTick);
        w.Run(20);
        Assert.True(ann.Creatures.ContainsKey(rabbit.Id));
        return (w, ann, rabbit);
    }

    [Fact]
    public void Two_blows_with_bare_hands_kill_and_leave_meat_and_a_hide()
    {
        var (w, ann, rabbit) = Meet(Tame());
        int hurt = 0;
        var gone = new List<bool>();
        ann.CreatureHurt += (_, _) => hurt++;
        ann.CreatureGone += (_, killed) => gone.Add(killed);
        w.Play = _ => (0, 0, 0, Buttons.Attack);
        w.Run(12);
        Assert.Equal((1, rabbit.Rules.Health / 2), (hurt, rabbit.Health));
        w.Run(30);
        w.Play = null;
        w.Run(30);
        Assert.Equal([true], gone);
        Assert.False(w.Server.Creatures!.All.ContainsKey(rabbit.Id));
        var left = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).Select(o => (Data.Items[o.Items.Item].Id, (int)o.Items.Count)).Order().ToList();
        Assert.Equal([("hide", 1), ("raw_meat", 1)], left);
    }

    [Fact]
    public void One_blow_with_a_tool_is_enough()
    {
        var (w, ann, rabbit) = Meet(Tame());
        Give(w, ann, "stone_axe");
        w.Play = _ => (0, 0, 0, Buttons.Attack);
        w.Run(12);
        Assert.False(w.Server.Creatures!.All.ContainsKey(rabbit.Id));
    }

    [Theory]
    [InlineData(MathF.PI, false)]
    [InlineData(0f, true)]
    public void Nobody_hits_behind_themselves_or_through_a_wall(float yaw, bool wall)
    {
        var (w, _, rabbit) = Meet(Tame());
        if (wall)
            w.Ground.Wall = (_, _) => true;
        w.Play = _ => (0, 0, yaw, Buttons.Attack);
        w.Run(90);
        Assert.Equal(rabbit.Rules.Health, rabbit.Health);
    }

    [Fact]
    public void Another_one_comes_once_it_has_been_gone_for_a_while()
    {
        var data = LivingTests.With(("returnMinutes", "0.5"));
        var map = new TerrainMap(Land);
        var creatures = new WorldCreatures(map, data.Animals!, (_, _) => false);
        var here = new List<Vector3> { Meadow };
        for (uint t = 1; t < 300; t++)
            creatures.Update(t, here);
        int before = creatures.All.Count;
        Assert.True(before > 5);
        foreach (var c in creatures.All.Values.ToList())
            creatures.Hurt(c, 1000, 300);
        for (uint t = 301; t < 300 + 890; t++)
            creatures.Update(t, here);
        Assert.Empty(creatures.All);
        for (uint t = 1190; t < 1600; t++)
            creatures.Update(t, here);
        Assert.InRange(creatures.All.Count, before - 3, before);
        // Out of sight of everyone they are forgotten, and are there again for the next visitor.
        var far = new List<Vector3> { Meadow + new Vector3(500f, 0f, 0f) };
        for (uint t = 1600; t < 1700; t++)
            creatures.Update(t, far);
        Assert.DoesNotContain(creatures.All.Values, c => Vector2.Distance(c.Trail.At(1700), new(Meadow.X, Meadow.Z)) < 150f);
        for (uint t = 1700; t < 1900; t++)
            creatures.Update(t, here);
        Assert.InRange(creatures.All.Values.Count(c => Vector2.Distance(c.Trail.At(1900), new(Meadow.X, Meadow.Z)) < 200f), before - 3, before + 3);
    }

    // --- Clothes --------------------------------------------------------------------------------

    [Fact]
    public void Clothes_go_on_and_off_and_nothing_else_does()
    {
        var w = new LivingTests.World(Meadow, Data);
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "stone", 3);
        Give(w, ann, "fur_cloak");
        Give(w, ann, "straw_hat");
        ann.Wear(Slot(ann, "fur_cloak"));
        ann.Wear(Slot(ann, "straw_hat"));
        w.Run(10);
        Assert.Equal(("straw_hat", "fur_cloak"), (Wears(ann, WornOn.Head), Wears(ann, WornOn.Back)));
        Assert.Equal((Item("straw_hat").Index, Item("fur_cloak").Index), (bob.Entities[ann.LocalId].Head, bob.Entities[ann.LocalId].Dress.Back.Item));
        // It still has a weight, but can't be used up.
        Assert.Equal(3 * 1500 + 2300, ann.Pack.Grams);
        Assert.Equal(0, ann.Pack.CountOf(Item("fur_cloak").Index));
        // Neither a stone nor a hat fits where a cloak goes, also not in exchange.
        ann.MoveItem(0, ann.Pack.SlotFor(WornOn.Back), 1);
        ann.MoveItem(ann.Pack.SlotFor(WornOn.Head), ann.Pack.SlotFor(WornOn.Back), 1);
        ann.MoveItem(ann.Pack.SlotFor(WornOn.Back), 0, 1);
        w.Run(10);
        Assert.Equal(("straw_hat", "fur_cloak"), (Wears(ann, WornOn.Head), Wears(ann, WornOn.Back)));
        Assert.Equal(3, ann.Pack.Slots[0].Count);
        // One cloak takes the place of another.
        Give(w, ann, "fur_cloak");
        ann.Wear(Slot(ann, "fur_cloak"));
        w.Run(10);
        Assert.Equal("fur_cloak", Wears(ann, WornOn.Back));
        Assert.Equal(1, ann.Pack.CountOf(Item("fur_cloak").Index));
        Assert.True(ann.TakeOff(WornOn.Back));
        w.Run(10);
        Assert.Null(Wears(ann, WornOn.Back));
        Assert.Null(bob.Entities[ann.LocalId].Dress.Back.Item);
        Assert.Equal(2, ann.Pack.CountOf(Item("fur_cloak").Index));
        // Dropping it straight from the body
        ann.DropItem(ann.Pack.SlotFor(WornOn.Head), 1);
        w.Run(10);
        Assert.Null(Wears(ann, WornOn.Head));
        Assert.Contains(bob.Objects.Values, o => o.Items.Item == Item("straw_hat").Index);
        // Someone who joins later sees it too.
        ann.Wear(Slot(ann, "fur_cloak"));
        w.Run(10);
        var cid = w.Join("Cid");
        w.Run(20);
        Assert.Equal(Item("fur_cloak").Index, cid.Entities[ann.LocalId].Dress.Back.Item);
    }

    [Fact]
    public void A_full_pack_can_wear_but_not_take_off()
    {
        var pack = new Pack(Data);
        for (int i = 0; i < pack.Slots.Count; i++)
            pack.Restore(i, new ItemStack(Item(i == 5 ? "fur_cloak" : "berries").Index, 1));
        Assert.True(pack.Move(5, pack.SlotFor(WornOn.Back), 1));
        Assert.True(pack.Slots[5].Empty);
        // Nothing that is picked up ends up on the body.
        Assert.Equal(1, pack.Add(new ItemStack(Item("fur_cloak").Index, 2)));
        Assert.Equal(0, pack.RoomFor(new ItemStack(Item("straw_hat").Index, 1)));
        Assert.True(pack.Worn[0].Empty);
        Assert.False(pack.Empty);
        Assert.Equal(pack.Slots.Count + 1, pack.Clear().Length);
        Assert.True(pack.Empty);
    }

    [Fact]
    public void Clothes_stay_on_through_a_restart_and_fall_with_whoever_dies()
    {
        string path = Path.Combine(_folder, "world.db");
        using (var store = new SqliteWorldStore(path))
        {
            var w = new LivingTests.World(Meadow, Data, store);
            var ann = w.Join("Ann");
            Give(w, ann, "fur_cloak");
            Give(w, ann, "water_flask");
            ann.Wear(Slot(ann, "fur_cloak"));
            w.Server.VitalsOf(ann.LocalId, new Vitals { Water = 20f });
            w.Run(5);
            ann.Eat(Slot(ann, "water_flask"));
            w.Run(10);
            w.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var w = new LivingTests.World(Meadow, Data, store);
            var ann = w.Join("Ann");
            Assert.Equal("fur_cloak", Wears(ann, WornOn.Back));
            Assert.Equal(1, ann.Pack.Slots[Slot(ann, "water_flask")].Wear);
            w.Server.VitalsOf(ann.LocalId, new Vitals { Health = 0.001f, Food = 0f, Water = 0f });
            w.Run(40);
            Assert.Null(Wears(ann, WornOn.Back));
            Assert.True(ann.Pack.Empty);
            // Each thing lies there for itself.
            var cloak = Assert.Single(ann.Objects.Values, o => o.Kind == ObjectKind.Drop && o.Items is { Item: var item } && item == Item("fur_cloak").Index);
            ann.PickUp(cloak.Id);
            w.Run(10);
            // It goes into the pack, not back on.
            Assert.Equal(1, ann.Pack.CountOf(Item("fur_cloak").Index));
        }
    }

    [Fact]
    public void Clothes_are_saved_apart_from_the_size_of_the_pack()
    {
        var pack = new Pack(Data);
        pack.Add(new ItemStack(Item("fur_cloak").Index, 1));
        pack.Move(0, pack.SlotFor(WornOn.Back), 1);
        var saved = SavedStack.From(pack, Data);
        Assert.Equal(SavedStack.FirstWorn + (int)WornOn.Back - 1, Assert.Single(saved).Slot);
        // Cloaks were worn on the body before there was a place for them on the back.
        Assert.False(SavedStack.ToPack([saved[0] with { Slot = SavedStack.FirstWorn + (int)WornOn.Body - 1 }], Data).Worn[(int)WornOn.Back - 1].Empty);
        // The rules may give more slots the next time.
        var larger = SavedStack.ToPack(saved, LivingTests.With(("slots", "40")));
        Assert.Equal(40, larger.Slots.Count);
        Assert.False(larger.Worn[(int)WornOn.Back - 1].Empty);
        Assert.Throws<InvalidDataException>(() => new SavedStack(SavedStack.FirstWorn + Pack.WornSlots, "stone", 1, 0).ToStack(Data));
    }

    [Fact]
    public void Someone_can_put_what_they_wear_straight_into_a_chest_and_never_a_stone_on_their_head()
    {
        Pack pack = new(Data), chest = new(Data, 16, chest: true);
        pack.Add(new ItemStack(Item("fur_cloak").Index, 1));
        int body = pack.SlotFor(WornOn.Back);
        pack.Move(0, body, 1);
        chest.Add(new ItemStack(Item("stone").Index, 1));
        Assert.False(Pack.Transfer(pack, body, chest, 0, 1));
        Assert.True(Pack.Transfer(pack, body, chest, 3, 1));
        Assert.False(Pack.Transfer(chest, 0, pack, body, 1));
        Assert.True(Pack.Transfer(chest, 3, pack, body, 1));
        Assert.Equal((16, 16, 0), (chest.Slots.Count, chest.All.Count, chest.Worn.Count));
        Assert.False(pack.Worn[(int)WornOn.Back - 1].Empty);
    }

    [Fact]
    public void Requests_for_slots_that_do_not_exist_or_do_not_suit_change_nothing()
    {
        var w = new LivingTests.World(Meadow, Data);
        var net = w.Net.AddClient();
        var ann = new ClientSession(net, "Ann", null, Land);
        w.Clients.Add(ann);
        w.Run(10);
        Give(w, ann, "fur_cloak");
        ann.Wear(0);
        w.Run(5);
        int body = ann.Pack.SlotFor(WornOn.Back);
        ushort cloak = Item("fur_cloak").Index;
        // Straight to the network, because an honest client would never ask for these.
        void Ask(MessageType type, int slot, params ushort[] more)
        {
            var p = new PacketWriter();
            p.Begin(type).Byte((byte)slot);
            foreach (ushort value in more)
                p.UInt16(value);
            net.Send(0, p.Span, Delivery.Reliable);
            w.Run(4);
        }
        foreach (int slot in new[] { body - 1, body, body + 1, 200, 201, 255 })
        {
            Ask(MessageType.Repair, slot, cloak);
            Ask(MessageType.Eat, slot, cloak);
            foreach (int to in new[] { body - 1, body, body + 1, 200, 255 })
            {
                var p = new PacketWriter();
                p.Begin(MessageType.MoveItem).Byte((byte)slot);
                p.Byte((byte)to);
                p.UInt16(cloak);
                p.UInt16(1);
                net.Send(0, p.Span, Delivery.Reliable);
                w.Run(2);
            }
        }
        Assert.True(ann.Joined);
        Assert.Equal("fur_cloak", Wears(ann, WornOn.Back));
    }

    // --- Weather --------------------------------------------------------------------------------

    [Fact]
    public void A_cloak_makes_the_mountains_safe_by_day_but_not_by_night_or_wet()
    {
        var rules = Data.Living!;
        float cloak = Item("fur_cloak").Warmth, hat = Item("straw_hat").Shade;
        float Feels(Biome biome, float light, bool wet = false, float warmer = 0f, float cooler = 0f) =>
            Vitals.Feels(new Surroundings(biome, light, wet, Warmer: warmer, Cooler: cooler), rules);
        Assert.True(Feels(Biome.Mountains, 1f) < -0.5f);
        Assert.InRange(Feels(Biome.Mountains, 1f, warmer: cloak), -Vitals.Pleasant, 0f);
        Assert.True(Feels(Biome.Mountains, 0f, warmer: cloak) < -0.4f);
        Assert.True(Feels(Biome.Mountains, 1f, wet: true, warmer: cloak) < -0.4f);
        Assert.InRange(Feels(Biome.Highlands, 0f, warmer: cloak), -Vitals.Pleasant, 0f);
        Assert.InRange(Feels(Biome.Canyon, 1f, cooler: hat), 0.3f, Feels(Biome.Canyon, 1f) - 0.3f);
        // A cloak never makes anyone hot, nor a hat cold.
        Assert.Equal(Feels(Biome.Canyon, 1f), Feels(Biome.Canyon, 1f, warmer: cloak));
        Assert.Equal(Feels(Biome.Mountains, 1f), Feels(Biome.Mountains, 1f, cooler: hat));
    }

    [Fact]
    public void Someone_with_a_cloak_lives_on_the_mountain_where_another_freezes()
    {
        var w = new LivingTests.World(LivingTests.In("Mountains"), LivingTests.With(("exposeMinutes", "0.3"), ("exposedMinutes", "0.2")));
        var (ann, bob) = (w.Join("Ann"), w.Join("Bob"));
        Give(w, ann, "fur_cloak");
        ann.Wear(0);
        var died = new List<string>();
        ann.Died += (_, _) => died.Add("Ann");
        bob.Died += (_, _) => died.Add("Bob");
        w.Run(30 * 60);
        Assert.Contains("Bob", died);
        Assert.DoesNotContain("Ann", died);
        Assert.Equal(100f, ann.Vitals!.Value.Health);
    }

    // --- Water to take along --------------------------------------------------------------------

    [Fact]
    public void A_flask_is_made_empty_filled_at_a_lake_and_drunk_four_times()
    {
        var w = new LivingTests.World(LivingTests.Shore() + new Vector3(0, 0.05f, 0), Data);
        var ann = w.Join("Ann");
        Give(w, ann, "hide", 2);
        w.Run(5);
        ann.Craft(Data.RecipeFor(Item("water_flask"))!, 1);
        w.Run(30 * 6);
        int slot = Slot(ann, "water_flask");
        Assert.Equal(4, ann.Pack.Slots[slot].Wear);
        Assert.Equal(0, ann.Pack.CountOf(Item("hide").Index));
        w.Server.VitalsOf(ann.LocalId, new Vitals { Water = 10f });
        ann.Eat(slot);
        w.Run(40);
        Assert.InRange(ann.Vitals!.Value.Water, 9f, 10f);
        // Someone who isn't thirsty can still fill it.
        w.Server.VitalsOf(ann.LocalId, new Vitals());
        ann.Drink();
        w.Run(20);
        Assert.Equal(0, ann.Pack.Slots[slot].Wear);
        // Full up, so it stays full.
        ann.Eat(slot);
        w.Run(20);
        Assert.Equal(0, ann.Pack.Slots[slot].Wear);
        w.Server.VitalsOf(ann.LocalId, new Vitals { Water = 0.5f });
        for (int i = 0; i < 5; i++)
        {
            ann.Eat(slot);
            w.Run(20);
            w.Server.VitalsOf(ann.LocalId, new Vitals { Water = 20f });
        }
        Assert.Equal(4, ann.Pack.Slots[slot].Wear);
        Assert.Equal(Item("water_flask"), Data.Items[ann.Pack.Slots[slot].Item]);
        // It is neither an ingredient nor something to repair.
        Assert.False(Item("water_flask").Edible);
        Assert.Empty(Crafting.RepairCost(Data, ann.Pack.Slots[slot]));
    }

    // --- Files ----------------------------------------------------------------------------------

    [Fact]
    public void Wrong_rules_are_refused_with_a_reason()
    {
        const string pack = """ "pack": { "slots": 24, "comfortKg": 40, "maxKg": 60, "slowestPercent": 50 }, "dropMinutes": 60 """;
        string Animal(string name, string gives = "", string lives = "", string health = "2") =>
            "{" + pack + $$""", "animals": { "returnMinutes": 1, "kinds": { "{{name}}": { "health": {{health}}, "walk": 1, "flee": 5, "alarm": 8, "gives": { {{gives}} }, "lives": { {{lives}} } } } } }""";
        const string stone = """{ "id": "stone", "name": "Stone", "kg": 1 }""";
        Assert.Single(GameData.Parse($"[{stone}]", Animal("rabbit", "\"stone\": 1", "\"meadow\": 1")).Animals!.Kinds);
        foreach (string rules in new[] { Animal("dragon"), Animal("rabbit", "\"gold\": 1"), Animal("rabbit", "\"stone\": 2"), Animal("rabbit", "", "\"moon\": 1"), Animal("rabbit", "", "\"meadow\": -1"), Animal("rabbit", health: "0") })
            Assert.Throws<InvalidDataException>(() => GameData.Parse($"[{stone}]", rules));
        foreach (string item in new[] { "\"worn\": \"nose\"", "\"warmth\": 1", "\"worn\": \"head\", \"stack\": 5", "\"holds\": 4, \"food\": 3", "\"holds\": 4, \"stack\": 2", "\"holds\": -1" })
            Assert.Throws<InvalidDataException>(() => GameData.Parse($$"""[{ "id": "thing", "name": "Thing", "kg": 1, {{item}} }]""", "{" + pack + "}"));
        Assert.Equal(WornOn.Head, GameData.Parse("""[{ "id": "cap", "name": "Cap", "kg": 1, "worn": "head", "warmth": 0.2, "shade": 0.1 }]""", "{" + pack + "}").Items[0].Worn);
    }
}
