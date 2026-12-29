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

/// <summary>The two legendary powers: raising the land, and holding an island in its place.</summary>
public sealed class LegendTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static GiftRules Rules => Data.Gifts!;
    private static Vector3 Field => CombatTests.Field;
    private static Gift Legend(Spell deed) => Gift.Legends.First(g => g.Deed == deed);

    private long _clock = 1_000_000;

    /// <summary>Ann can do it, and Ben stands some way ahead of her.</summary>
    private (Session S, ClientSession Ann, ClientSession Ben) Two(Spell deed, float away, int delay = 2, IWorldStore? store = null, bool islands = false)
    {
        var s = new Session(Field, store, Data, delay: delay, clock: () => _clock, islands: islands, islandSeed: islands ? 5 : null) { Predicts = true, OwnGround = true };
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        s.Server.Teach(ann.LocalId, Legend(deed));
        ben.Teleport(Field.X, Field.Z - away);
        s.Run(30);
        return (s, ann, ben);
    }

    /// <summary>Holds the button for a while.</summary>
    private static void Hold(Session s, ClientSession who, float seconds, float pitch, Func<float, float>? yaw = null, float after = 5f)
    {
        int t = 0, held = (int)(seconds * SimConfig.TickRate);
        s.Pitch = c => c == who ? pitch : 0f;
        s.Control = c => c != who ? (0f, 0f, 0f, Buttons.None) : (0f, 0f, yaw?.Invoke(Math.Clamp((float)t / held, 0f, 1f)) ?? 0f, t++ is > 1 && t <= held + 2 ? Buttons.Gift : Buttons.None);
        s.Run(held + 2 + (int)(after * SimConfig.TickRate));
        s.Control = null;
        s.Pitch = null;
    }

    private static float Rise(TerrainMap map, float x, float z) => map.RiseAt((int)MathF.Round(x), (int)MathF.Round(z));

    /// <summary>How far down to look to see the ground this far ahead on level ground.</summary>
    private static float LookAt(float away) => -MathF.Atan2(Drinking.EyeHeight, away);

    // --- What there is --------------------------------------------------------------------------

    [Fact]
    public void Only_one_in_the_world_has_each_and_few_fruits_teach_them()
    {
        var random = new Random(9);
        var got = Enumerable.Range(0, 5000).Select(_ => Gift.Roll([], Rules, random.Next)).Where(g => Deed.Legendary(g.Deed)).ToList();
        Assert.InRange(got.Count, 120, 290);
        Assert.Equal([Spell.Landrise, Spell.Anchor], got.Select(g => g.Deed).Distinct().Order());
        Assert.All(got, g => Assert.True(g.Fine && g == Gift.Parse(g.ToText())));
        // Whatever its weakness and name, somebody else's is the same one.
        var left = Enumerable.Range(0, 5000).Select(_ => Gift.Roll([got.First(g => g.Deed == Spell.Anchor)], Rules, random.Next).Deed).Where(Deed.Legendary).Distinct();
        Assert.Equal([Spell.Landrise], left);
        Assert.DoesNotContain(Enumerable.Range(0, 5000).Select(_ => Gift.Roll(Gift.Legends, Rules, random.Next).Deed), Deed.Legendary);
        Assert.All(Gift.Legends, g => Assert.True(g.Does(Rules).Length > 20 && g.Costs(Rules).Contains("hours")));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", Gift.Legends.Select(g => g.Tells(Rules))));
    }

    [Fact]
    public void How_long_one_rests_is_saved()
    {
        var powers = new Powers(2, 0, 0, 1, 0, Legend(Spell.Anchor), 1_234_567_890_123);
        Assert.Equal(powers, Powers.Parse(powers.ToString()));
    }

    // --- Raising the land -----------------------------------------------------------------------

    [Fact]
    public void Ground_rises_the_same_way_for_everyone_however_late_they_hear_of_it()
    {
        var maps = Enumerable.Range(0, 3).Select(_ => new TerrainMap(GatherTests.Land)).ToList();
        var rises = maps.Select(m => new Landrise(m, 1)).ToList();
        for (uint t = 100; t < 400; t++)
        {
            if (t % 3 == 0)
                rises.ForEach(r => r.Add(new LandStamp(t, new Vector2(Field.X + (t - 100) * 0.1f, Field.Z), 7f + (t - 100) * 0.05f, (t - 100) * 0.05f)));
            rises[0].Play(t);
            if (t % 7 == 0)
                rises[1].Play(t);
        }
        rises.ForEach(r => r.End(400));
        rises.ForEach(r => r.Play(1000));
        Assert.All(rises, r => Assert.True(r.Over && !r.Touched.Empty));
        Assert.Single(maps.Select(m => m.Fingerprint()).Distinct());
        Assert.InRange(Rise(maps[0], Field.X + 29.7f, Field.Z), 14.5f, 15.1f);
    }

    [Fact]
    public void Holding_still_raises_a_hill_that_lifts_everyone_on_it_and_then_rests_for_two_hours()
    {
        var (s, ann, ben) = Two(Spell.Landrise, 28f);
        int told = 0;
        float before = ben.Predicted.Position.Y;
        ulong was = s.Map.Fingerprint();
        ann.LargestCorrection = ben.LargestCorrection = 0f;
        Hold(s, ann, 10.5f, LookAt(28f));
        var middle = new Vector2(Field.X, Field.Z - 28f);
        float top = 0f, wide = 0f;
        for (int x = -40; x <= 40; x++)
            for (int z = -40; z <= 40; z++)
                if (Rise(s.Map, middle.X + x, middle.Y + z) is var up and > 0.1f)
                    (top, wide) = (MathF.Max(top, up), MathF.Max(wide, new Vector2(x, z).Length()));
        TestContext.Current.TestOutputHelper?.WriteLine($"{top} m high, {wide} m around, corrections {ann.LargestCorrection} and {ben.LargestCorrection}, {ann.PowerRests} s of rest");
        Assert.InRange(top, 14f, 15.1f);
        Assert.InRange(wide, 20f, 30f);
        Assert.InRange(ben.Predicted.Position.Y - before, 10f, 16f);
        Assert.True(MathF.Abs(ben.Predicted.Position.Y - s.Server.StateOf(ben.LocalId)!.Value.Position.Y) < 0.05f);
        Assert.InRange(MathF.Max(ann.LargestCorrection, ben.LargestCorrection), 0f, 0.25f);
        Assert.NotEqual(was, s.Map.Fingerprint());
        Assert.All(s.Clients, c => Assert.Equal(s.Map.Fingerprint(), c.Terrain!.Fingerprint()));
        Assert.InRange(ann.PowerRests, 7100, 7200);
        // It does nothing more until then, and does again after that.
        ann.LegendSaid += _ => told++;
        was = s.Map.Fingerprint();
        Hold(s, ann, 2f, LookAt(28f));
        Assert.Equal(was, s.Map.Fingerprint());
        _clock += 7300;
        Hold(s, ann, 1f, LookAt(12f));
        Assert.NotEqual(was, s.Map.Fingerprint());
        Assert.Equal(0, told);
    }

    [Fact]
    public void Holding_it_for_a_moment_raises_little_and_rests_for_less_long()
    {
        var (s, ann, _) = Two(Spell.Landrise, 60f);
        Hold(s, ann, 2f, LookAt(20f));
        Assert.InRange(Rise(s.Map, Field.X, Field.Z - 20f), 1.5f, 3.2f);
        Assert.InRange(ann.PowerRests, 1300, 1500);
    }

    [Fact]
    public void Sweeping_along_raises_a_wall()
    {
        var (s, ann, _) = Two(Spell.Landrise, 5f);
        // From far left to far right, some way ahead
        Hold(s, ann, 10f, LookAt(24f), t => 0.95f - 1.9f * t);
        int high = 0;
        var ridge = new List<float>();
        for (float yaw = 0.7f; yaw >= -0.7f; yaw -= 0.1f)
        {
            float best = 0f;
            for (float far = 14f; far < 45f; far += 1f)
                best = MathF.Max(best, Rise(s.Map, Field.X - MathF.Sin(yaw) * far, Field.Z - MathF.Cos(yaw) * far));
            ridge.Add(best);
            high += best > 8f ? 1 : 0;
        }
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(" ", ridge.Select(r => $"{r:0.0}")));
        Assert.True(high >= ridge.Count - 2);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(" ", Enumerable.Range(1, 40).Select(z => $"{Rise(s.Map, Field.X, Field.Z - z):0.0}/{s.Map.Land.HeightAt((int)Field.X, (int)Field.Z - z) - Field.Y:0.0}")));
        // Whoever stands between her and it is not on it.
        Assert.Equal(0f, Rise(s.Map, Field.X, Field.Z));
    }

    [Fact]
    public void Sweeping_across_a_gap_builds_a_level_bridge()
    {
        var map = new TerrainMap(GatherTests.Land);
        float level = map.HeightAt(Field.X, Field.Z) + 4f;
        var rise = new Landrise(map, 1, level);
        for (uint t = 0; t < 90; t += 3)
            rise.Add(new LandStamp(10 + t, new Vector2(Field.X, Field.Z - t * 0.2f), Landrise.Narrow, 1f));
        rise.End(100);
        rise.Play(1000);
        Assert.True(rise.Over);
        for (float z = 0f; z < 17f; z += 1f)
            Assert.InRange(map.HeightAt(Field.X, Field.Z - z) - level, -0.1f, 0.6f);
    }

    [Fact]
    public void Trees_rise_along_and_come_back_like_that()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "world.db");
        // A field with a tree not far away
        var flora = new Flora(GatherTests.Land);
        var tree = flora.StandingNear(Field.X, Field.Z, 60f).MinBy(p => Vector3.Distance(p.Prop.Position, Field));
        ulong print;
        float high;
        using (var store = new SqliteWorldStore(path))
        {
            var (s, ann, _) = Two(Spell.Landrise, 5f, store: store);
            ann.Teleport(tree.Prop.Position.X, tree.Prop.Position.Z + 12f);
            s.Run(20);
            Hold(s, ann, 6f, LookAt(12f));
            high = s.Map.Flora.At(tree.Id)!.Value.Position.Y;
            Assert.True(high > tree.Prop.Position.Y + 5f, $"it only rose from {tree.Prop.Position.Y} to {high}");
            Assert.All(s.Clients, c => Assert.Equal(high, c.Terrain!.Flora.At(tree.Id)!.Value.Position.Y, 0.02f));
            Assert.Equal(s.Map.HeightAt(tree.Prop.Position.X, tree.Prop.Position.Z), high, 0.05f);
            print = s.Map.Fingerprint();
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var later = new Session(Field, again, Data, clock: () => _clock + 60) { Predicts = true };
        Assert.Equal(print, later.Map.Fingerprint());
        Assert.Equal(high, later.Map.Flora.At(tree.Id)!.Value.Position.Y, 0.02f);
        // She can't get around its rest by leaving.
        Assert.InRange(later.Join("Ann").PowerRests, 3000, 5000);
    }

    [Fact]
    public void Someone_asleep_in_a_cellar_that_was_raised_wakes_up_in_it()
    {
        var (s, ann, ben) = Two(Spell.Landrise, 30f);
        var dug = (from x in Enumerable.Range(6, 10) from z in Enumerable.Range(24, 16) select new Vector3(Field.X + x, s.Map.HeightAt(Field.X + x, Field.Z - z), Field.Z - z)).First(s.Map.CanPlaceCellar);
        ben.Teleport(dug.X, dug.Z + 4f);
        s.Run(20);
        ben.PlaceCellar(dug);
        s.Run(20);
        var cellar = Assert.Single(s.Map.Cellars);
        ben.GiveItem(Data.Find("sky_iron")!.Index, 5);
        s.Server.MoveTo(ben.LocalId, new Vector3(cellar.X + 1f, cellar.Height - Cellar.FloorDepth + 0.05f, cellar.Z + Cellar.OpeningLength + 3f));
        s.Run(30);
        float below = ben.Predicted.Position.Y - cellar.Height;
        Assert.InRange(below, -Cellar.FloorDepth - 0.1f, -Cellar.FloorDepth + 0.3f);
        s.Clients.Remove(ben);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(40);
        Hold(s, ann, 10f, LookAt(28f));
        float now = s.Map.CellarOf(cellar.Id)!.Value.Height;
        Assert.True(now > cellar.Height + 4f);
        var again = s.Join("Ben");
        s.Run(60);
        Assert.Equal(now + below, again.Predicted.Position.Y, 0.2f);
        Assert.Equal(5, again.Pack.CountOf(Data.Find("sky_iron")!.Index));
    }

    [Fact]
    public void Houses_with_cellars_and_everyone_in_them_ride_up_level_wherever_they_are()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "world.db");
        float floor, vault;
        uint id;
        Cellar cellar = default;
        using (var store = new SqliteWorldStore(path))
        {
            var (s, ann, ben) = Two(Spell.Landrise, 30f, store: store);
            var origin = Field + new Vector3(-1.5f, 0.2f, -31.5f);
            var kind = Data.PieceOf(Data.Find("wood_foundation"))!;
            // Wherever the ground is level enough, a little beside the house
            var dug = (from x in Enumerable.Range(6, 10) from z in Enumerable.Range(24, 16) select new Vector3(Field.X + x, s.Map.HeightAt(Field.X + x, Field.Z - z), Field.Z - z)).First(s.Map.CanPlaceCellar);
            ben.Teleport(dug.X, dug.Z + 4f);
            s.Run(20);
            ben.PlaceCellar(dug);
            s.Run(20);
            cellar = Assert.Single(s.Map.Cellars);
            s.Server.AddBuilding(origin, 0f, [(kind, new Place(0, 0, 0)), (kind, new Place(1, 0, 0))], "Ben");
            id = s.Server.Builds!.Buildings.Keys.Max();
            s.Run(20);
            ben.Teleport(Field.X, Field.Z - 30f);
            s.Run(30);
            float was = ben.Predicted.Position.Y, ground = s.Map.HeightAt(Field.X, Field.Z - 30f);
            ben.LargestCorrection = 0f;
            Hold(s, ann, 10f, LookAt(28f));
            var house = s.Server.Builds!.Buildings[id];
            floor = house.Origin.Y;
            vault = s.Map.CellarOf(cellar.Id)!.Value.Height;
            TestContext.Current.TestOutputHelper?.WriteLine($"house {floor - origin.Y}, cellar {vault - cellar.Height}, ground {s.Map.HeightAt(Field.X, Field.Z - 30f) - ground}, Ben {ben.Predicted.Position.Y - was}, corrected {ben.LargestCorrection}");
            Assert.InRange(floor - origin.Y, 8f, 15.1f);
            Assert.InRange(vault - cellar.Height, 5f, 15.1f);
            // It stands on the ground as it did before, and Ben on it.
            Assert.Equal(floor - origin.Y, s.Map.HeightAt(Field.X, Field.Z - 30f) - ground, 0.02f);
            Assert.Equal(floor - origin.Y, ben.Predicted.Position.Y - was, 0.1f);
            Assert.InRange(ben.LargestCorrection, 0f, 0.25f);
            Assert.All(s.Clients, c =>
            {
                Assert.Equal(floor, c.Builds!.Buildings[id].Origin.Y, 0.001f);
                Assert.Equal(vault, c.Terrain!.CellarOf(cellar.Id)!.Value.Height, 0.001f);
                Assert.Equal(s.Map.Fingerprint(), c.Terrain!.Fingerprint());
            });
            s.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var later = new Session(Field, again, Data, clock: () => _clock + 60) { Predicts = true };
        Assert.Equal(floor, later.Server.Builds!.Buildings[id].Origin.Y, 0.001f);
        Assert.Equal(vault, later.Map.CellarOf(cellar.Id)!.Value.Height, 0.001f);
    }

    [Fact]
    public void Camps_and_lost_things_ride_up_and_ships_are_pushed_out_of_the_way()
    {
        var (s, ann, ben) = Two(Spell.Landrise, 5f);
        var middle = Field - new Vector3(0f, 0f, 28f);
        middle.Y = s.Map.StandingHeightAt(middle.X, middle.Z);
        uint tent = s.Objects.AddProp(new ObjectPose(middle, Quaternion.Identity), ObjectForm.CampOf(default));
        uint lost = s.Objects.Drop(middle + new Vector3(3f, 0.1f, 0f), [new ItemStack(Data.Find("stone")!.Index, 3)], default);
        var plank = Data.PieceOf(Data.Find("wood_foundation"))!;
        var ship = s.Server.Launch([(plank, default), (plank, new Place(0, 0, 1))], middle + new Vector3(6f, 7f, 0f), 0.4f, "nobody");
        s.Run(60);
        float lay = s.Objects.PoseOf(lost)!.Value.Position.Y;
        Hold(s, ann, 10f, LookAt(28f));
        s.Run(60);
        float up = s.Map.StandingHeightAt(middle.X, middle.Z) - middle.Y;
        Assert.InRange(up, 10f, 15.1f);
        Assert.Equal(up, s.Objects.PoseOf(tent)!.Value.Position.Y - middle.Y, 0.1f);
        Assert.InRange(s.Objects.PoseOf(lost)!.Value.Position.Y - lay, 9f, 15.1f);
        Assert.Equal(s.Objects.PoseOf(tent)!.Value.Position.Y, ann.Objects[tent].Latest.Position.Y, 0.01f);
        var on = s.Server.Frames.At(ship.Id, s.Server.CurrentTick);
        float bottom = on.Middle.Y + ship.Frame.Box.Least.Y;
        TestContext.Current.TestOutputHelper?.WriteLine($"ship {bottom} over {s.Map.StandingHeightAt(on.Middle.X, on.Middle.Z)}");
        Assert.True(bottom > s.Map.StandingHeightAt(on.Middle.X, on.Middle.Z) - 0.1f);
        Assert.Equal(default, on.Speed);
        Assert.Equal(on.Middle.Y, ann.Frames.At(ship.Id, s.Server.CurrentTick).Middle.Y, 0.01f);
    }

    [Fact]
    public void It_works_at_the_start_as_well_but_not_in_the_sky()
    {
        var (s, ann, _) = Two(Spell.Landrise, 30f);
        var said = new List<LegendNote>();
        ann.LegendSaid += said.Add;
        // Looking at the sky means nothing.
        Hold(s, ann, 1f, 1.3f);
        Assert.Equal([LegendNote.TooFar], said);
        Assert.Equal(0, ann.PowerRests);
        var start = GatherTests.Land.Starts[0];
        ann.Teleport(start.X, start.Z);
        s.Run(60);
        said.Clear();
        Hold(s, ann, 3f, LookAt(12f));
        Assert.Empty(said);
        Assert.NotEmpty(s.Map.RaisedTiles);
    }

    [Fact]
    public void Someone_far_away_hears_of_a_new_hill_but_not_of_a_hidden_room()
    {
        var (s, ann, ben) = Two(Spell.Landrise, 5f);
        ben.Teleport(Field.X + 480f, Field.Z);
        s.Run(30);
        Hold(s, ann, 6f, LookAt(20f));
        s.Run(30);
        Assert.InRange(Rise(ben.Terrain!, Field.X, Field.Z - 20f), 7f, 10f);
        Assert.NotEmpty(ben.Terrain!.RaisedTiles);
    }

    // --- Holding an island ----------------------------------------------------------------------

    [Fact]
    public void An_island_comes_to_a_halt_stays_and_goes_on_as_if_nothing_had_happened()
    {
        var free = new MovingFrame(3, new Vector3(100f, 20f, 0f), new Vector3(2f, 0f, 1f), 10, 40f, 30f, 60f, LeavesAt: 9000, FallsAt: 9000);
        var held = free with { Held = (1000, 4000), LeavesAt = 12_000, FallsAt = 12_000 };
        Assert.Equal(free.PositionAt(900), held.PositionAt(900));
        Assert.Equal(held.PositionAt(1000 + MovingFrame.Easing), held.PositionAt(4000));
        Assert.Equal(default, held.VelocityAt(3000));
        foreach (int later in new[] { 4000 + MovingFrame.Easing, 8000, 12_000, 12_300 })
            Assert.True(Vector3.Distance(free.PositionAt(later - 3000), held.PositionAt(later)) < 0.01f);
        // No jolt anywhere
        for (int t = 900; t < 4300; t++)
        {
            var step = (held.PositionAt(t + 1) - held.PositionAt(t)) * SimConfig.TickRate;
            Assert.True(Vector3.Distance(step, held.VelocityAt(t + 0.5)) < 0.03f, $"{t}: {step}, but {held.VelocityAt(t + 0.5)}");
        }
        var w = new PacketWriter(256);
        held.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(held.Held, MovingFrame.Read(ref r).Held);
    }

    [Fact]
    public void Held_islands_never_meet_others_and_stay_held_after_a_restart()
    {
        int along = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var islands = IslandTests.Islands(seed);
            var before = islands.All.ToDictionary();
            ushort id = before.Values.Where(i => i.Frame.FallsAt == 0 && i.LeavesAt > 3000).First().Id;
            uint from = 500, ticks = 3600 * 30;
            var held = islands.Hold(id, from, ticks)!;
            Assert.Contains(id, held);
            along += held.Count - 1;
            Assert.Null(islands.Hold(id, from + 900, ticks));
            var now = islands.All[id];
            Assert.Equal((before[id].LeavesAt + ticks, before[id].LostAt + ticks, before[id].GoneAt + ticks), (now.LeavesAt, now.LostAt, now.GoneAt));
            for (uint t = from; t < from + ticks * 3; t += 900)
                foreach (var a in islands.All.Values)
                    foreach (var b in islands.All.Values.Where(b => b.Id > a.Id && t < Math.Min(a.Frame.FallsAt != 0 ? a.Frame.FallsAt : a.GoneAt, b.Frame.FallsAt != 0 ? b.Frame.FallsAt : b.GoneAt)))
                        Assert.True(Vector3.Distance(a.Frame.PositionAt(t), b.Frame.PositionAt(t)) > a.Frame.Radius + b.Frame.Radius + 50f, $"{seed}: {a.Id} and {b.Id} at {t}");
            string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "world.db");
            using (var store = new SqliteWorldStore(path))
            {
                var changes = new WorldChanges();
                islands.Collect(changes, 5000);
                store.Save(changes);
            }
            using var again = new SqliteWorldStore(path);
            var after = IslandTests.Islands(seed, again.Load(), 40).All[id];
            foreach (uint later in new[] { 0u, 3000u, ticks, ticks + 3000 })
                Assert.True(Vector3.Distance(now.Frame.PositionAt(5000 + later), after.Frame.PositionAt(40 + later)) < 0.2f, $"{seed} after {later}");
            Assert.InRange((long)(now.LeavesAt - 5000) - (after.LeavesAt - 40), -900, 900);
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{along} others held along with them");
    }

    [Fact]
    public void Someone_holds_the_island_they_stand_on_and_then_rests()
    {
        var (s, ann, ben) = Two(Spell.Anchor, 5f, islands: true);
        var said = new List<LegendNote>();
        ann.LegendSaid += said.Add;
        Hold(s, ann, 0.2f, -1f, after: 1f);
        Assert.Equal([LegendNote.NoIsland], said);
        var island = s.Server.Islands!.All.Values.First(i => i.Frame.FallsAt == 0 && i.LeavesAt > 6000);
        s.Server.PutAboard(ann.LocalId, island.Id, island.Shape.Doorstep);
        s.Run(60);
        said.Clear();
        ann.LargestCorrection = 0f;
        Hold(s, ann, 0.2f, 0f, after: 8f);
        Assert.Equal([LegendNote.Holds], said);
        Assert.Equal(island.Id, ann.Predicted.Frame);
        Assert.InRange(ann.LargestCorrection, 0f, 0.05f);
        Assert.InRange(ann.PowerRests, 4 * 3600 - 20, 4 * 3600);
        Assert.All(s.Clients, c => Assert.Equal(default, c.Frames.Get(island.Id)!.VelocityAt(s.Server.CurrentTick)));
        Assert.True(ben.Frames.Get(island.Id)!.IsHeld(s.Server.CurrentTick));
    }
}
