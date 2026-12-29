using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Snowballs, which hurt nobody.</summary>
public sealed class SnowballTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly ItemKind Kind = Data.Snowball!;

    private static (Session S, ClientSession Ann, ClientSession Ben) Two(float apart = 6f)
    {
        var s = new Session(CombatTests.Field, data: Data) { Snow = _ => true };
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        ben.Teleport(CombatTests.Field.X, CombatTests.Field.Z - apart);
        s.Run(20);
        ann.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => ann.Pack.Slots[i].Empty));
        s.Run(5);
        return (s, ann, ben);
    }

    private static Biome Region(ClientSession c) => GatherTests.Land.BiomeAt((int)MathF.Floor(c.Predicted.Position.X), (int)MathF.Floor(c.Predicted.Position.Z));

    /// <summary>Which way to look to throw at someone.</summary>
    private static float YawTo(Vector3 from, Vector3 to)
    {
        float yaw = 0f;
        for (int i = 0; i < 3; i++)
            yaw = to - ArrowFlight.Shoulder(from, yaw) is var way ? MathF.Atan2(-way.X, -way.Z) : 0f;
        return yaw;
    }

    [Fact]
    public void Two_at_a_time_until_the_hand_is_full()
    {
        var (s, ann, ben) = Two();
        int seen = 0;
        ben.SnowFormed += id => seen += id == ann.LocalId ? 1 : 0;
        for (int i = 1; i <= 5; i++)
        {
            // Twice as often as anyone can
            ann.FormSnow();
            s.Run(3);
            ann.FormSnow();
            s.Run(Snowball.Ticks);
            Assert.Equal(Math.Min(Kind.Stack, i * Snowball.Handful), ann.Pack.CountOf(Kind.Index));
        }
        Assert.Equal(Kind.Index, ann.Pack.Slots[ann.Hand].Item);
        Assert.Equal(3, seen);
    }

    [Fact]
    public void Only_out_of_snow_and_with_free_hands()
    {
        var (s, ann, _) = Two();
        s.Snow = _ => false;
        ann.FormSnow();
        s.Run(Snowball.Ticks);
        Assert.Equal(0, ann.Pack.CountOf(Kind.Index));
        s.Snow = _ => true;
        int hand = ann.Hand;
        ann.GiveItem(Data.Find("club")!.Index, 1);
        s.Run(5);
        ann.Hold(ann.Pack.Slots.ToList().FindIndex(i => i.Item == Data.Find("club")!.Index));
        s.Run(5);
        ann.FormSnow();
        s.Run(Snowball.Ticks);
        Assert.Equal(0, ann.Pack.CountOf(Kind.Index));
        ann.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => ann.Pack.Slots[i].Empty));
        s.Run(5);
        ann.FormSnow();
        s.Run(5);
        Assert.Equal(Snowball.Handful, ann.Pack.CountOf(Kind.Index));
    }

    [Fact]
    public void An_animal_has_no_hands_for_it()
    {
        var s = new MoveState { Position = Vector3.Zero };
        s.Set(MoveFlags.Grounded, true);
        var snow = new GatherTests.Ground(new TerrainMap(GatherTests.Land)) { Snow = _ => true };
        Assert.True(Snowball.CanForm(s, snow, null));
        (s.Gift, s.GiftFor) = (Spell.Wolf, 100);
        Assert.False(Snowball.CanForm(s, snow, null));
    }

    [Fact]
    public void One_that_hits_hurts_nobody_and_is_gone()
    {
        var (s, ann, ben) = Two();
        ann.FormSnow();
        s.Run(Snowball.Ticks);
        var ends = new List<(ShotLook Look, ArrowEnd End)>();
        int hits = 0;
        int lying = s.Objects.Count;
        ben.ArrowEnded += a => ends.Add((a.Look, a.End));
        s.Server.HitLanded += (_, _) => hits++;
        float yaw = YawTo(ann.Predicted.Position, ben.Predicted.Position);
        s.Control = c => (0f, 0f, c == ann ? yaw : 0f, c == ann ? Buttons.Attack : Buttons.None);
        s.Pitch = _ => 0.03f;
        s.Run(3);
        s.Control = c => (0f, 0f, c == ann ? yaw : 0f, Buttons.None);
        s.Run(40);
        Assert.Equal([(ShotLook.Snow, ArrowEnd.Person)], ends);
        Assert.Equal(1, ann.Pack.CountOf(Kind.Index));
        Assert.Equal((100f, 0), (ben.Vitals!.Value.Health, hits));
        Assert.Equal(lying, s.Objects.Count);
    }

    [Fact]
    public void They_melt_one_after_the_other_away_from_the_mountains()
    {
        var (s, ann, _) = Two();
        Assert.Equal(Biome.Mountains, Region(ann));
        ann.GiveItem(Kind.Index, 3);
        s.Run(Snowball.MeltTicks * 2);
        Assert.Equal(3, ann.Pack.CountOf(Kind.Index));
        var warm = GatherTests.Land.Starts.First(p => GatherTests.Land.BiomeAt((int)p.X, (int)p.Z) != Biome.Mountains);
        ann.Teleport(warm.X, warm.Z);
        s.Run(3);
        int before = ann.Pack.CountOf(Kind.Index);
        s.Run(Snowball.MeltTicks + 5);
        Assert.InRange(ann.Pack.CountOf(Kind.Index), before - 2, before - 1);
        s.Run(Snowball.MeltTicks * 3);
        Assert.Equal(0, ann.Pack.CountOf(Kind.Index));
    }

    [Fact]
    public void People_who_live_in_the_snow_throw_one_back()
    {
        for (int seed = 0; seed < 400; seed++)
        {
            var start = GatherTests.Land.Starts[0];
            var s = new Session(new Vector3(start.X, GatherTests.Land.HeightAt((int)start.X, (int)start.Z) + 0.1f, start.Z), null, Data, islands: true, tame: false, islandSeed: seed, themes: [IslandTheme.Village]);
            if (s.Server.Islands!.All.Values.FirstOrDefault(i => i.Shape is { Biome: Biome.Mountains, Far: false, Town: { Folk: IslandFolk.Friendly, Event: IslandEvent.None } }) is not { } island)
                continue;
            var ann = s.Join("Ann");
            var herd = s.Server.HerdOn(island.Id)!;
            var shape = island.Shape;
            // Beside someone with nothing in between
            foreach (var c in herd.Parties[0].Villagers.OrderBy(v => v.Id).ToList())
            {
                var there = c.Trail.At(s.Server.CurrentTick);
                var here = Enumerable.Range(0, 16).Select(i => there + new Vector2(MathF.Sin(i * MathF.Tau / 16f), MathF.Cos(i * MathF.Tau / 16f)) * 4f)
                    .Where(p => float.IsFinite(shape.GroundAt(p.X, p.Y)) && MathF.Abs(shape.GroundAt(p.X, p.Y) - shape.GroundAt(there.X, there.Y)) < 0.4f && Enumerable.Range(0, 9).All(k => !shape.WallsNear(Vector2.Lerp(p, there, k / 8f), 0.6f).Any())).FirstOrDefault();
                if (here == default)
                    continue;
                s.Server.PutAboard(ann.LocalId, island.Id, new Vector3(here.X, shape.GroundAt(here.X, here.Y) + 0.05f, here.Y));
                s.Run(20);
                ann.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => ann.Pack.Slots[i].Empty || ann.Pack.Slots[i].Item == Kind.Index));
                s.Run(3);
                ann.FormSnow();
                s.Run(Snowball.Ticks);
                Assert.True(ann.Pack.CountOf(Kind.Index) > 0, "there is snow on an island in the mountains");
                var balls = new HashSet<uint>();
                var hit = new List<ArrowEnd>();
                ann.ArrowEnded += a => hit.Add(a.End);
                for (int i = 0; i < 90; i++)
                {
                    var feet = ann.Predicted.Position;
                    var at = herd.PositionOf(c, s.Server.CurrentTick);
                    float yaw = YawTo(feet, new Vector3(at.X, feet.Y, at.Z));
                    // The island may be turned.
                    yaw += ann.Frames.At(island.Id, s.Server.CurrentTick) is var on && on.Out(Vector3.UnitZ) is var z ? MathF.Atan2(z.X, z.Z) : 0f;
                    int tick = i;
                    s.Control = p => (0f, 0f, yaw, tick < 3 ? Buttons.Attack : Buttons.None);
                    s.Pitch = _ => 0f;
                    s.Run(1);
                    balls.UnionWith(ann.Arrows.Where(a => a is { Look: ShotLook.Snow, Owner: 0 }).Select(a => a.Id));
                }
                if (!hit.Contains(ArrowEnd.Animal))
                    continue;
                Assert.Single(balls);
                // The island moves, and it still comes down on whoever began.
                Assert.True(hit.Contains(ArrowEnd.Person), "it went past, and ended as " + string.Join(", ", hit));
                Assert.Equal(100f, ann.Vitals!.Value.Health);
                Assert.True(s.Server.CurrentTick >= herd.Parties[0].ScaredUntil, "nobody is afraid of it");
                return;
            }
        }
        Assert.Fail("Nobody was ever hit.");
    }

    [Theory]
    [InlineData(4f, 0f)]
    [InlineData(15f, 3f)]
    [InlineData(26f, -6f)]
    public void Those_who_throw_back_know_how_far_it_is(float far, float up)
    {
        var flight = ArrowFlight.Launch(0, Vector3.Zero, Snowball.Lob(Vector3.Zero, new Vector3(far, up, 0f)), Snowball.Flies.Weight);
        Assert.Contains(Enumerable.Range(0, 200), t => Vector3.Distance(flight.At(t), new Vector3(far, up, 0f)) < 0.7f);
    }
}
