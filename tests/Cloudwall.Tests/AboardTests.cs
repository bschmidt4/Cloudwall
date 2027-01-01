using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Life on cloud islands: what lies, grows and lives there, and what is in the ruins.</summary>
public sealed class AboardTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-aboard").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static GameData Real => LivingTests.Real;
    private static ushort Item(string id) => Real.Find(id)!.Index;

    /// <param name="any">Whether there are islands of all themes. Otherwise each has a vault.</param>
    internal static GatherTests.Session Start(IWorldStore? store = null, bool tame = true, int? seed = null, bool any = false)
    {
        var land = GatherTests.Land.Starts[0];
        return new GatherTests.Session(new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z), store, Real, islands: true, tame: tame, islandSeed: seed, themes: any ? null : [IslandTheme.Vault]);
    }

    private static WorldIslands.Island First(GatherTests.Session s) => s.Server.Islands!.All.Values.MinBy(i => i.Id)!;

    /// <summary>An open place on an island, away from everything that stands there.</summary>
    private static Vector3 Open(IslandShape shape, float room = 3f)
    {
        for (int i = 0; i < 2000; i++)
        {
            var at = new Dice((uint)i).InDisc(shape.Radius * 0.7f);
            if (!shape.Covers(at, room) && shape.GroundAt(at.X, at.Y) is var y && MathF.Abs(shape.GroundAt(at.X + 2f, at.Y) - y) < 0.4f && MathF.Abs(shape.GroundAt(at.X, at.Y + 2f) - y) < 0.4f)
                return new Vector3(at.X, y + 0.05f, at.Y);
        }
        throw new InvalidOperationException("There is no room on this island.");
    }

    [Fact]
    public void No_guard_stands_and_stares_at_someone_beside_it()
    {
        // Where people stand, there may be a tree, a wall or the edge right beside them, so that an animal can't get as close as it would like.
        var stared = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 80, seed =>
        {
            var s = Start(tame: false, seed: seed, any: seed % 2 == 0);
            var ann = s.Join("Ann");
            foreach (var (island, herd) in s.Server.Islands!.All.Values.Select(i => (i, s.Server.HerdOn(i.Id)!)).ToList())
                if (island.Shape.Town?.Folk != Cloudwall.Shared.World.Towns.IslandFolk.Drowsy && island.Shape.Temper is not (Temper.Peaceful or Temper.Skittish or Temper.Nocturnal or Temper.Vengeful or Temper.Lunar)
                    && herd.All.Values.FirstOrDefault(c => c.Band?.Kind != Server.WorldCreatures.BandKind.Gunners && c is { Party: null, Penned: 0f, Rules.Attack.PackMost: 1 }) is { } beast)
                {
                    int hurt = 0;
                    ann.Died += (_, _) => hurt++;
                    s.Server.PutAboard(ann.LocalId, island.Id, Beside(island.Shape, herd.PositionOf(beast, s.Server.CurrentTick), 2f));
                    // Some keep giving up for a while and coming back.
                    for (int i = 0; i < 100 && hurt == 0; i++)
                        s.Run(30);
                    if (hurt == 0)
                        stared.Add($"seed {seed}: the {beast.Rules.Kind} on {island.Shape.Name} is {beast.Mood} at {herd.PositionOf(beast, s.Server.CurrentTick)}, and Ann stands at {s.Server.StateOf(ann.LocalId)!.Value.Position}");
                    return;
                }
        });
        // Now and then someone really is out of reach.
        Assert.True(stared.Count <= 3, string.Join("\n", stared));
    }

    private static Vector3 Beside(IslandShape shape, Vector3 thing, float far = 1.5f)
    {
        for (int i = 0; i < 16; i++)
            if (new Vector2(thing.X + MathF.Cos(i * MathF.Tau / 16f) * far, thing.Z + MathF.Sin(i * MathF.Tau / 16f) * far) is var at && shape.GroundAt(at.X, at.Y) is var y && MathF.Abs(y - thing.Y) < 1f)
                return new Vector3(at.X, y + 0.05f, at.Y);
        throw new InvalidOperationException("There is no room beside it.");
    }

    [Fact]
    public void Everything_on_an_island_comes_from_its_seed_and_has_room()
    {
        var kinds = new HashSet<PropKind>();
        for (uint seed = 0; seed < 60; seed++)
        {
            float radius = 55 + seed % 31;
            IslandShape a = new(seed, radius), b = new(seed, radius);
            Assert.Equal(a.Rooted, b.Rooted);
            Assert.Equal(a.Walls, b.Walls);
            Assert.Equal(a.Small(Real.Wild), b.Small(Real.Wild));
            Assert.InRange(a.Chests.Count, 2, 3);
            Assert.InRange(a.Rooted.Count, 10, 64);
            var all = a.Rooted.Concat(a.Small(Real.Wild)).ToList();
            Assert.Equal(all.Count, all.Select(p => p.Index).Distinct().Count());
            Assert.All(a.Rooted, p => Assert.True(p.Index < Prop.FirstFind));
            Assert.All(a.Small(Real.Wild), p => Assert.True(p.IsPlant ? p.Index is >= Prop.FirstPlant and < Prop.Spots : p.Index is >= Prop.FirstFind and < Prop.FirstPlant));
            kinds.UnionWith(all.Select(p => p.Kind));
            var wind = a.Site(SiteKind.Wind).At;
            foreach (var p in all)
            {
                Assert.InRange(p.Position.Y - a.GroundAt(p.Position.X, p.Position.Z), -0.01f, 0.01f);
                Assert.True(p.IsPlant || p.Index >= Prop.FirstFind || new Vector2(p.Position.X - wind.X, p.Position.Z - wind.Z).Length() > Locomotion.WindRadius);
            }
            // Each chest stands on something and can be reached from somewhere.
            foreach (var chest in a.Chests)
                Assert.InRange(chest.At.Y - a.GroundAt(chest.At.X, chest.At.Z), -0.2f, 0.7f);
        }
        Assert.Equal(11, kinds.Count);
    }

    [Fact]
    public void Things_lie_still_on_an_island_that_moves_and_are_still_there_after_a_restart()
    {
        string path = Path.Combine(_folder, "world.db");
        Vector3 place = default;
        ushort home = 0;
        int full = 0;
        using (var store = new SqliteWorldStore(path))
        {
            var s = Start(store);
            var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
            var island = First(s);
            home = island.Id;
            var spot = Open(island.Shape);
            s.Server.PutAboard(ann.LocalId, home, spot);
            s.Server.PutAboard(ben.LocalId, home, spot + new Vector3(1f, 0f, 0f));
            ann.GiveItem(Item("stone"), 7);
            s.Run(40);
            ann.DropItem(Enumerable.Range(0, 24).First(i => ann.Pack.Slots[i].Item == Item("stone") && !ann.Pack.Slots[i].Empty), 7);
            s.Run(80);
            var bag = ben.Objects.Values.Single(o => o.Kind == ObjectKind.Drop);
            Assert.Equal((home, 7), (bag.Frame, bag.Items.Count));
            place = bag.Placed.Position;
            // On a slope it leans on the ground beside it.
            Assert.InRange(place.Y - island.Shape.GroundAt(place.X, place.Z), 0f, 0.5f);
            var before = s.Objects.PoseOf(bag.Id)!.Value.Position;
            s.Run(300);
            // It went along, and everyone knows where it is without being told.
            var now = s.Objects.PoseOf(bag.Id)!.Value.Position;
            Assert.InRange(Vector3.Distance(before, now) - island.Frame.Velocity.Length() * 10f, -0.5f, 0.5f);
            Assert.InRange(Vector3.Distance(ben.Objects[bag.Id].Latest.Position, now), 0f, 0.2f);
            Assert.Equal(place, ben.Objects[bag.Id].Placed.Position);
            full = s.Objects.Ids.Count(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache);
            Assert.Equal(s.Server.Islands!.All.Values.Sum(i => i.Shape.Chests.Count + 1), full);
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var t = Start(again);
        var cat = t.Join("Cat");
        t.Server.PutAboard(cat.LocalId, home, place + new Vector3(0f, 0.1f, 0.8f));
        t.Run(40);
        var there = cat.Objects.Values.Single(o => o.Kind == ObjectKind.Drop);
        Assert.Equal((home, place, 7), (there.Frame, there.Placed.Position, there.Items.Count));
        // The chests were not filled a second time.
        Assert.Equal(full, t.Objects.Ids.Count(id => t.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache));
        cat.PickUp(there.Id);
        t.Run(10);
        Assert.Equal(7, cat.Pack.CountOf(Item("stone")));
        Assert.Null(t.Objects.PoseOf(there.Id));
    }

    [Fact]
    public void Chests_from_before_a_town_changed_go_to_where_they_belong_now()
    {
        string path = Path.Combine(_folder, "moved.db");
        List<uint> Chests(GatherTests.Session s, ushort on) => [.. s.Objects.Aboard(on).Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache)];
        List<string> Inside(GatherTests.Session s, ushort on) => [.. Chests(s, on).Select(id => string.Join(",", s.Objects.ContentsOf(id)!)).Order()];
        GatherTests.Session Towns(IWorldStore store) => new(Vector3.Zero, store, Real, islands: true, islandSeed: 5, themes: [IslandTheme.Village]);
        ushort home = 0;
        List<string> had = [];
        using (var store = new SqliteWorldStore(path))
        {
            var s = Towns(store);
            s.Run(5);
            var island = s.Server.Islands!.All.Values.Where(i => i.Shape.Chests.Count > 1).MinBy(i => i.Id)!;
            home = island.Id;
            // As if they had been elsewhere in an earlier version. One of them stays.
            foreach (uint id in Chests(s, home).Skip(1))
                s.Objects.Move(id, home, new ObjectPose(s.Objects.PlaceAboard(id) + new Vector3(1.5f, 0.3f, -0.8f), Quaternion.Identity));
            had = Inside(s, home);
            s.Run(2);
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var t = Towns(again);
        t.Run(5);
        var spots = t.Server.Islands!.All[home].Shape.Chests;
        Assert.Equal(spots.Count, Chests(t, home).Count);
        Assert.All(spots, spot => Assert.Single(Chests(t, home), id => Vector3.Distance(t.Objects.PlaceAboard(id), spot.At) < 0.01f));
        Assert.Equal(had, Inside(t, home));
    }

    [Fact]
    public void Whatever_falls_beside_an_island_is_gone()
    {
        var s = Start();
        var ann = s.Join("Ann");
        var island = First(s);
        s.Server.PutAboard(ann.LocalId, island.Id, new Vector3(island.Frame.Radius - 1f, 5f, 0f));
        ann.GiveItem(Item("stone"), 3);
        s.Run(4);
        ann.DropItem(0, 3);
        s.Run(6);
        Assert.Equal(0, ann.Pack.CountOf(Item("stone")));
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Any(i => i.Item == Item("stone")) == true);
    }

    [Fact]
    public void A_chest_in_a_ruin_gives_what_fits_once_and_stays_empty()
    {
        var s = Start();
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var island = First(s);
        var chest = island.Shape.Chests[0].At;
        s.Server.PutAboard(ann.LocalId, island.Id, Beside(island.Shape, chest));
        s.Run(40);
        var it = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Cache).MinBy(o => Vector3.Distance(o.Placed.Position, chest))!;
        Assert.Equal((chest, true), (it.Placed.Position, it.Full));
        // Ben is too far away.
        ben.PickUp(it.Id);
        s.Run(5);
        Assert.True(ben.Pack.Empty);
        var inside = s.Objects.ContentsOf(it.Id)!.ToList();
        Assert.Equal(Real.Treasure!.Ruins.Picks, inside.Count);
        ann.PickUp(it.Id);
        s.Run(ChestShow.Takes(4) + 60);
        // It lies around the chest now, but for a strange fruit, which stays there until someone takes it.
        var open = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Cache && o.Placed.Position == chest);
        var around = ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop && Vector3.Distance(o.Placed.Position, chest) < 5f).ToList();
        Assert.NotEmpty(around);
        foreach (uint id in around.Select(o => o.Id).Concat(open.State == CacheState.Offers ? [open.Id] : []))
        {
            s.Server.PutAboard(ann.LocalId, island.Id, (ann.Objects.TryGetValue(id, out var lies) ? lies.Placed.Position : chest) + new Vector3(0f, 0.1f, 0f));
            s.Run(3);
            ann.PickUp(id);
            s.Run(5);
        }
        Assert.Equal(inside.OrderBy(i => i.ToString()), ann.Pack.Slots.Where(i => !i.Empty).OrderBy(i => i.ToString()));
        var empty = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Cache && o.Placed.Position == chest);
        Assert.False(empty.Full);
        Assert.Empty(s.Objects.ContentsOf(empty.Id)!);
        ann.PickUp(empty.Id);
        s.Run(10);
        Assert.Contains(empty.Id, s.Objects.Ids);
    }

    [Fact]
    public void Plants_of_an_island_can_be_picked_once_and_everyone_hears_of_it()
    {
        string path = Path.Combine(_folder, "world.db");
        ushort home = 0;
        byte index = 0;
        using (var store = new SqliteWorldStore(path))
        {
            var s = Start(store);
            var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
            var island = First(s);
            var find = island.Shape.Small(Real.Wild)[0];
            (home, index) = (island.Id, find.Index);
            // Not from the land
            ann.Gather(PropId.OnIsland(home, index));
            s.Run(5);
            Assert.True(ann.Pack.Empty);
            s.Server.PutAboard(ann.LocalId, home, Beside(island.Shape, find.Position, 1f));
            s.Run(5);
            for (int i = 0; i < 2; i++)
            {
                ann.Gather(PropId.OnIsland(home, index));
                s.Run(5);
                var gives = Real.YieldOf(find.Kind)!.Value;
                Assert.Equal(gives.Count, ann.Pack.CountOf(gives.Item));
            }
            // Ben only hears of it once near.
            Assert.False(ben.PickedOn(home).Has(index));
            s.Server.PutAboard(ben.LocalId, home, Beside(island.Shape, find.Position, 1.5f));
            s.Run(10);
            Assert.True(ben.PickedOn(home).Has(index));
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var t = Start(again);
        var cat = t.Join("Cat");
        t.Server.PutAboard(cat.LocalId, home, Beside(First(t).Shape, First(t).Shape.Small(Real.Wild)[0].Position, 1f));
        t.Run(10);
        Assert.True(cat.PickedOn(home).Has(index));
        Assert.True(t.Server.Islands!.All[home].Gone.Has(index));
    }

    [Fact]
    public void A_campfire_can_be_made_fed_and_cooked_on_aboard_but_no_bench()
    {
        var s = Start();
        var ann = s.Join("Ann");
        var island = First(s);
        s.Server.PutAboard(ann.LocalId, island.Id, Open(island.Shape));
        foreach (var (id, count) in new[] { ("branch", 20), ("stone", 8), ("berries", 5), ("plank", 8) })
            ann.GiveItem(Item(id), (ushort)count);
        s.Run(20);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        foreach (string made in new[] { "campfire", "workbench" })
        {
            ann.StandUp(0f, make: Real.Find(made));
            s.Run(40);
        }
        Assert.Equal([BuildProblem.NotAboard], refused);
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Bench);
        var fire = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Campfire);
        Assert.Equal(island.Id, fire.Frame);
        Assert.InRange(fire.Placed.Position.Y - island.Shape.GroundAt(fire.Placed.Position.X, fire.Placed.Position.Z), -0.7f, 0.7f);
        int left = s.Objects.BurnsFor(fire.Id)!.Value;
        ann.AddFuel(fire.Id, Enumerable.Range(0, 24).First(i => !ann.Pack.Slots[i].Empty && ann.Pack.Slots[i].Item == Item("branch")));
        s.Run(10);
        Assert.InRange(s.Objects.BurnsFor(fire.Id)!.Value, left + 100, left + 200);
        ann.GiveItem(Item("pan"), 1);
        s.Run(10);
        foreach (string put in new[] { "pan", "berries", "berries" })
        {
            ann.PutOn(fire.Id, ann.Pack.Slots.ToList().FindIndex(x => !x.Empty && x.Item == Item(put)));
            s.Run(10);
        }
        s.Run(300);
        ann.TakeOff(fire.Id);
        s.Run(10);
        // Nothing falls on an island, but what is dropped over a pan still lands in it, as far as it fits.
        s.Server.Leave(fire.Frame, fire.Latest.Position + new Vector3(0.1f, 1f, 0f), [new ItemStack(Item("berries"), 6)], default);
        s.Run(10);
        Assert.Equal((4, 2), (fire.Pot!.In.Count, ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop && o.Items.Item == Item("berries")).Sum(o => o.Items.Count)));
        Assert.Equal(1, ann.Pack.CountOf(Item("meal")));
    }

    [Fact]
    public void Animals_live_near_the_ruins_move_with_the_island_and_fight_back()
    {
        var s = Start(tame: false);
        var ann = s.Join("Ann");
        var (island, herd) = s.Server.Islands!.All.Values.Select(i => (i, s.Server.HerdOn(i.Id)!)).First(h => h.Item2.All.Values.Any(c => c.Party == null && c.Rules.Attack is { PackMost: 1 }));
        foreach (var (id, of) in s.Server.Islands.All.Keys.Select(i => (i, s.Server.HerdOn(i)!)))
            foreach (var c in of.All.Values)
            {
                Assert.Equal(id, c.Frame);
                Assert.False(float.IsNaN(of.PositionOf(c, 1).Y));
            }
        Assert.Equal(s.Server.Islands.All.Keys.Sum(i => s.Server.HerdOn(i)!.All.Count), s.Server.Islands.All.Keys.SelectMany(i => s.Server.HerdOn(i)!.All.Keys).Distinct().Count());
        var beast = herd.All.Values.First(c => c.Party == null && c.Rules.Attack is { PackMost: 1 });
        Vector3 at = herd.PositionOf(beast, s.Server.CurrentTick);
        s.Server.PutAboard(ann.LocalId, island.Id, Beside(island.Shape, at, 2f));
        s.Run(30);
        var seen = ann.Creatures[beast.Id];
        Assert.Equal(island.Id, seen.Frame);
        double view = ann.ViewTick(s.Now);
        Assert.InRange(Vector3.Distance(seen.PositionAt(view, s.Map), herd.PositionOf(beast, view)), 0f, 0.05f);
        // Whoever stays gets hurt.
        var causes = new List<DeathCause>();
        ann.Died += (cause, _) => causes.Add(cause);
        for (int i = 0; i < 60 && causes.Count == 0; i++)
        {
            s.Run(30);
            // Pushed over the edge, which some of them live close to, or lost sight of
            if (causes.Remove(DeathCause.Void) || i % 10 == 9)
                s.Server.PutAboard(ann.LocalId, island.Id, Beside(island.Shape, herd.PositionOf(beast, s.Server.CurrentTick), 2f));
        }
        Assert.Contains(causes, c => c is DeathCause.Boar or DeathCause.Bear or DeathCause.Scorpion or DeathCause.Poison or DeathCause.Wolf);
        // Until someone kills it, and it leaves something behind right there.
        s.Server.VitalsOf(ann.LocalId, new Vitals());
        var last = herd.PositionOf(beast, s.Server.CurrentTick);
        for (int i = 0; i < 40 && herd.All.ContainsKey(beast.Id); i++)
        {
            last = herd.PositionOf(beast, s.Server.CurrentTick);
            s.Server.PutAboard(ann.LocalId, island.Id, Beside(island.Shape, last, 1f));
            s.Server.VitalsOf(ann.LocalId, new Vitals());
            beast.Health = 1;
            Vector3 me = s.Server.StateOf(ann.LocalId)!.Value.Position;
            s.Control = _ => (0f, 0f, MathF.Atan2(me.X - last.X, me.Z - last.Z), s.Server.CurrentTick % 20 < 3 ? Buttons.Attack : Buttons.None);
            s.Run(20);
        }
        Assert.DoesNotContain(beast.Id, herd.All.Keys);
        var gave = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop && s.Objects.FrameOf(id) == island.Id).ToList();
        Assert.Equal(beast.Rules.Gives.Count, gave.Count(id => beast.Rules.Gives.Any(g => g.Item.Index == s.Objects.ContentsOf(id)![0].Item)));
    }

    [Fact]
    public void Animals_aboard_can_be_shot_and_what_they_give_lies_side_by_side()
    {
        var s = Start(tame: false);
        var ann = s.Join("Ann");
        var island = First(s);
        var herd = s.Server.HerdOn(island.Id)!;
        foreach (uint other in herd.All.Keys.ToList())
            herd.Hurt(herd.All[other], 10000, s.Server.CurrentTick);
        Vector3 here = default, there = default;
        for (int i = 0; here == default; i++)
            // A level field between them
            if (new Dice((uint)i).InDisc(island.Shape.Radius * 0.6f) is var a && a + new Vector2(0f, -12f) is var b
                && Enumerable.Range(0, 15).All(k => a - new Vector2(0f, k) is var p && !island.Shape.Covers(p, 1.5f) && MathF.Abs(island.Shape.GroundAt(p.X, p.Y) - island.Shape.GroundAt(a.X, a.Y)) < 0.6f))
                (here, there) = (new Vector3(a.X, island.Shape.GroundAt(a.X, a.Y) + 0.05f, a.Y), new Vector3(b.X, island.Shape.GroundAt(b.X, b.Y), b.Y));
        s.Server.PutAboard(ann.LocalId, island.Id, here);
        ann.GiveItem(Item("bow"), 1);
        ann.GiveItem(Item("arrow"), 10);
        s.Run(20);
        var boar = Real.Animals!.Kinds.First(k => k.Kind == CreatureKind.Rabbit);
        var c = herd.Add(boar, new Vector2(there.X, there.Z), s.Server.CurrentTick);
        c.Health = 1;
        s.Run(10);
        float pitch = 0f;
        int t = 0;
        s.Pitch = _ => pitch;
        s.Control = _ =>
        {
            var at = ann.Creatures.TryGetValue(c.Id, out var seen) ? seen.PositionAt(ann.ViewTick(s.Now), s.Map) + new Vector3(0f, 0.3f, 0f) : there;
            (float yaw, pitch) = BowTests.Aim(ann.Predicted.Position, at, default);
            return (0f, 0f, yaw, t++ % 60 is >= 2 and < 36 ? Buttons.Attack : Buttons.None);
        };
        for (int i = 0; i < 600 && herd.All.ContainsKey(c.Id); i++)
            s.Run(1);
        Assert.DoesNotContain(c.Id, herd.All.Keys);
        s.Run(5);
        var gave = s.Objects.Ids.Where(id => s.Objects.FrameOf(id) == island.Id && s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop && boar.Gives.Any(g => g.Item.Index == s.Objects.ContentsOf(id)![0].Item))
            .Select(id => s.Objects.PoseOf(id)!.Value.Position).ToList();
        Assert.True(gave.Count >= 2);
        Assert.All(gave, a => Assert.All(gave, b => Assert.True(a == b || Vector3.Distance(a, b) > 0.35f)));
        Assert.Equal(gave.Count, gave.Distinct().Count());
    }

    [Fact]
    public void Someone_asleep_aboard_can_be_robbed_there_and_not_from_the_land()
    {
        var s = Start();
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var island = First(s);
        var spot = Open(island.Shape);
        s.Server.PutAboard(ann.LocalId, island.Id, spot);
        ann.GiveItem(Item("stone"), 10);
        s.Run(30);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(0, "");
        s.Run(10);
        // Wherever the island is, the same numbers mean another place on land.
        s.Server.PutAboard(ben.LocalId, island.Id, spot + new Vector3(1f, 0f, 0f));
        s.Run(30);
        uint body = ben.Entities.Values.Single(e => e.Slumber == Slumber.Asleep).Id;
        s.Server.MoveTo(ben.LocalId, spot);
        ben.Rob(body);
        s.Run(5);
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Any(i => i.Item == Item("stone")) == true);
        s.Server.PutAboard(ben.LocalId, island.Id, spot + new Vector3(1f, 0f, 0f));
        s.Run(30);
        ben.Rob(ben.Entities.Values.Single(e => e.Slumber == Slumber.Asleep).Id);
        s.Run(10);
        var bag = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop && s.Objects.ContentsOf(id)?.Any(i => i.Item == Item("stone")) == true).ToList();
        Assert.NotEmpty(bag);
        Assert.All(bag, id => Assert.Equal(island.Id, s.Objects.FrameOf(id)));
    }

    [Fact]
    public void A_server_that_runs_once_without_islands_forgets_nothing_on_them()
    {
        string path = Path.Combine(_folder, "world.db");
        int things = 0;
        foreach (bool islands in new[] { true, false, true })
        {
            using var store = new SqliteWorldStore(path);
            var land = GatherTests.Land.Starts[0];
            var s = new GatherTests.Session(new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z), store, Real, islands: islands, themes: [IslandTheme.Vault]);
            s.Run(5);
            if (things == 0)
                things = s.Objects.Count;
            Assert.Equal(islands ? things : 0, s.Objects.Count);
            s.Server.SaveNow();
        }
        Assert.True(things >= 12);
    }

    [Fact]
    public void Animals_on_the_shore_stay_while_someone_on_an_island_sees_them()
    {
        var s = Start(tame: false);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var shore = Enumerable.Range(0, 720).Select(a => new Vector2(MathF.Cos(a * MathF.Tau / 720f), MathF.Sin(a * MathF.Tau / 720f)))
            .Select(d => d * (GatherTests.Land.EdgeRadius(d.X, d.Y) - 25f)).Where(p => Vector2.Distance(p, new(ben.Here.X, ben.Here.Z)) > 260f && !float.IsNaN(s.Map.HeightAt(p.X, p.Y))).ToList();
        float From(WorldIslands.Island i, Vector2 p) => s.Server.Frames.At(i.Frame.Id, s.Server.CurrentTick).Middle is var at ? Vector2.Distance(p, new(at.X, at.Z)) : 0f;
        var (island, place) = s.Server.Islands!.All.Values.Select(i => (i, shore.MinBy(p => From(i, p)))).MinBy(x => From(x.i, x.Item2));
        Assert.InRange(From(island, place), 0f, 200f);
        s.Server.PutAboard(ann.LocalId, island.Frame.Id, new Vector3(0f, island.Shape.GroundAt(0f, 0f) + 0.1f, 0f));
        s.Run(2);
        var rabbit = s.Server.Creatures!.Add(Real.Animals!.Kinds.First(k => k.Kind == CreatureKind.Rabbit), place, s.Server.CurrentTick);
        s.Run(90);
        Assert.Contains(rabbit.Id, s.Server.Creatures.All.Keys);
    }

    [Fact]
    public void Whoever_dies_aboard_leaves_everything_there_and_the_weather_is_that_of_the_island()
    {
        var s = Start();
        var ann = s.Join("Ann");
        var island = First(s);
        s.Server.PutAboard(ann.LocalId, island.Id, Open(island.Shape));
        ann.GiveItem(Item("stone"), 5);
        ann.GiveItem(Item("plank"), 5);
        s.Run(60);
        var climate = Real.Living!.Climate[island.Shape.Biome];
        Assert.Equal(climate.Day, ann.Weather.Feels, 0.15f);
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 0.0001f, Food = 0f, Water = 0f });
        s.Run(60);
        var lies = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop && s.Objects.FrameOf(id) == island.Id).ToList();
        Assert.Equal(["plank", "stone"], lies.Select(id => Real.Items[Assert.Single(s.Objects.ContentsOf(id)!).Item].Id).Order());
    }
}
