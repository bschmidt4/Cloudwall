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

/// <summary>What chests look like, and the few that aren't chests. See GameServer.Mimics.cs.</summary>
public sealed class MimicTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-mimic").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static GameData Real => LivingTests.Real;

    /// <summary>A chest that bites on an island, and Ann in front of it, who looks at it.</summary>
    private sealed class Lair
    {
        public readonly Session S;
        public readonly ClientSession Ann;
        public readonly WorldIslands.Island Island;
        public uint Chest;
        public readonly Vector3 Front;
        public readonly ItemStack[] Inside;
        public readonly float Yaw;
        public WorldCreatures Herd => S.Server.HerdOn(Island.Id)!;
        public WorldCreatures.Creature? It => Herd.All.Values.SingleOrDefault(c => WorldCreatures.IsMimic(c.Rules.Kind));

        public Lair(IWorldStore? store = null, string? weapon = null, bool? small = null)
        {
            S = AboardTests.Start(store);
            Ann = S.Join("Ann");
            if (weapon != null)
                Ann.GiveItem(Real.Find(weapon)!.Index, 1);
            var dice = new Dice(3);
            foreach (var island in S.Server.Islands!.All.Values.Where(i => i.Shape.Radius >= 55f).OrderBy(i => i.Id))
                foreach (uint id in S.Objects.Aboard(island.Id).Where(id => S.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache && !S.Objects.IsGuarded(id)).Order().ToList())
                {
                    var pose = S.Objects.LocalOf(id);
                    var front = Vector3.Transform(Vector3.UnitZ, pose.Rotation);
                    if (S.Server.HerdOn(island.Id)!.RoomBefore(new(pose.Position.X, pose.Position.Z), MathF.Atan2(-front.X, -front.Z), pose.Position.Y) is not { } to)
                        continue;
                    Island = island;
                    Chest = S.Server.MakeMimic(island, id, ref dice);
                    while (small is { } s && S.Objects.FormOf(Chest)!.Value.Look.Small != s)
                        Chest = S.Server.MakeMimic(island, Chest, ref dice);
                    Inside = [.. S.Objects.ContentsOf(Chest)!];
                    Front = new Vector3(to.X, island.Shape.GroundAt(to.X, to.Y) + 0.05f, to.Y);
                    var back = Front - pose.Position;
                    Yaw = MathF.Atan2(back.X, back.Z);
                    S.Control = _ => (0f, 0f, Yaw, Buttons.None);
                    S.Server.PutAboard(Ann.LocalId, island.Id, Front);
                    S.Run(30);
                    return;
                }
            throw new InvalidOperationException("No chest here has room in front of it.");
        }

        public uint Bones => S.Objects.Aboard(Island.Id).Single(id => S.Objects.FormOf(id)!.Value.Look.Shape == ChestShape.Remains);
        public List<ItemStack> Around => [.. S.Objects.Ids.Where(id => S.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop).SelectMany(id => S.Objects.ContentsOf(id)!)];
    }

    [Fact]
    public void Every_look_goes_through_the_number_that_says_what_it_is()
    {
        foreach (var shape in Enum.GetValues<ChestShape>())
            foreach (var place in Enum.GetValues<ChestPlace>())
                foreach (var grade in Enum.GetValues<ChestLight>())
                    foreach (ushort seed in new ushort[] { 0, 1, 77, 200 })
                    {
                        var look = new ChestLook(shape, place, grade, seed);
                        Assert.Equal(look, ChestLook.From(look.Details));
                        Assert.True(look.Details < 1u << 24);
                        Assert.Equal(look, ObjectForm.CacheOf(look).Look);
                    }
        Assert.Null(ChestLook.From(uint.MaxValue));
        var dice = new Dice(9);
        var shapes = new HashSet<ChestShape>();
        foreach (var place in Enum.GetValues<ChestPlace>())
            for (int i = 0; i < 300; i++)
            {
                shapes.Add(ChestLook.Any(place, ChestLight.Good, ref dice).Shape);
                Assert.True(ChestLook.Any(place, ChestLight.Good, ref dice, bites: true).Bites);
            }
        // All of them are somewhere, but nobody finds the old one or bones by themselves.
        Assert.Equal(Enum.GetValues<ChestShape>().Except([ChestShape.Old, ChestShape.Remains]).Order(), shapes.Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_is_like_any_other_chest_until_someone_opens_it_and_then_it_bites_but_never_kills_at_once(bool small)
    {
        var a = new Lair(small: small);
        var seen = a.Ann.Objects[a.Chest];
        Assert.Equal(CacheState.Full, seen.State);
        Assert.True(seen.Items.Empty);
        Assert.Null(a.It);
        // Hardly alive any more
        a.S.Server.VitalsOf(a.Ann.LocalId, a.Ann.Vitals!.Value with { Health = 12f });
        int died = 0;
        a.Ann.Died += (_, _) => died++;
        a.Ann.PickUp(a.Chest);
        a.S.Run(3);
        Assert.NotNull(a.It);
        // It looks like the chest that it was, and is where that was.
        var shown = a.Ann.Creatures[a.It.Id];
        Assert.Equal((small ? CreatureKind.Snapper : CreatureKind.Mimic, small), (shown.Kind, shown.Chest.Small));
        Assert.InRange(Vector2.Distance(shown.Trail.At(a.S.Server.CurrentTick), new(a.S.Objects.LocalOf(a.Bones).Position.X, a.S.Objects.LocalOf(a.Bones).Position.Z)), 0f, 0.05f);
        Assert.False(a.Ann.Objects.ContainsKey(a.Chest));
        a.S.Run(15);
        Assert.InRange(a.Ann.Vitals!.Value.Health, 1f, 11.9f);
        Assert.Equal(0, died);
        // Nobody gets what it guards while it lives.
        Assert.Equal(CacheState.Empty, a.Ann.Objects[a.Bones].State);
        a.Ann.PickUp(a.Bones);
        a.S.Run(6);
        Assert.True(a.Ann.Pack.Empty);
        Assert.Equal(a.Inside, a.S.Objects.ContentsOf(a.Bones));
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(true, 1.9f)]
    public void Someone_with_all_their_health_survives_the_first_bite_well(bool small, float away)
    {
        var a = new Lair(small: small);
        var at = a.S.Objects.LocalOf(a.Chest).Position;
        var way = Vector3.Normalize((a.Front - at) with { Y = 0f });
        a.S.Server.PutAboard(a.Ann.LocalId, a.Island.Id, (at + way * away) with { Y = a.Island.Shape.GroundAt(at.X + way.X * away, at.Z + way.Z * away) + 0.05f });
        a.S.Run(10);
        a.Ann.PickUp(a.Chest);
        a.S.Run(18);
        Assert.InRange(a.Ann.Vitals!.Value.Health, small ? 60f : 40f, small ? 90f : 80f);
    }

    [Fact]
    public void Whoever_strikes_first_is_not_bitten()
    {
        var a = new Lair(weapon: "iron_sword");
        int t = 0;
        a.S.Control = _ => (0f, 0f, a.Yaw, t++ == 2 ? Buttons.Attack : Buttons.None);
        for (int i = 0; i < 60 && a.It == null; i++)
            a.S.Run(1);
        Assert.NotNull(a.It);
        Assert.Equal(Stance.Stunned, a.It.Trail.Latest.Stance);
        a.S.Run((int)WorldCreatures.DazedFor - 2);
        Assert.Equal(100f, a.Ann.Vitals!.Value.Health);
        // Then it climbs out and goes after them.
        a.S.Run(30);
        Assert.Equal(WorldCreatures.Mood.Hunting, a.It.Mood);
    }

    [Fact]
    public void Once_it_is_dead_all_that_it_guarded_lies_there()
    {
        var a = new Lair();
        a.Ann.PickUp(a.Chest);
        a.S.Run(40);
        a.S.Server.KillForTests(a.It!, a.Ann.LocalId);
        a.S.Run(60);
        Assert.Null(a.It);
        foreach (var thing in a.Inside)
            Assert.Contains(a.Around, s => s.Item == thing.Item && s.Count == thing.Count && s.Find == thing.Find);
        Assert.Empty(a.S.Objects.ContentsOf(a.Bones)!);
        // And bones stay bones.
        a.S.Server.MoveTo(a.Ann.LocalId, AboardTestsGround);
        a.S.Run(90);
        Assert.Empty(a.S.Objects.ContentsOf(a.Bones)!);
    }

    private static Vector3 AboardTestsGround => BeastTests.Field with { Y = GatherTests.Land.SurfaceAt(BeastTests.Field.X, BeastTests.Field.Z) + 0.05f };

    [Fact]
    public void It_is_a_chest_again_when_nobody_is_near()
    {
        var a = new Lair();
        var look = a.S.Objects.FormOf(a.Chest)!.Value.Look;
        a.Ann.PickUp(a.Chest);
        a.S.Run(40);
        a.S.Server.MoveTo(a.Ann.LocalId, AboardTestsGround);
        a.S.Run(60);
        Assert.Null(a.It);
        uint now = Assert.Single(a.S.Objects.Biters);
        Assert.Equal((look, CacheState.Full), (a.S.Objects.FormOf(now)!.Value.Look, a.S.Objects.ChestOf(now)!.Value));
        Assert.Equal(a.Inside, a.S.Objects.ContentsOf(now));
        // And it still bites.
        a.S.Server.PutAboard(a.Ann.LocalId, a.Island.Id, a.Front);
        a.S.Run(30);
        a.Ann.PickUp(now);
        a.S.Run(5);
        Assert.NotNull(a.It);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_is_lost_when_the_server_stops_whether_it_is_awake_or_not(bool awake)
    {
        string path = Path.Combine(_folder, $"world{awake}.db");
        ItemStack[] inside;
        ChestLook look;
        ushort home;
        using (var store = new SqliteWorldStore(path))
        {
            var a = new Lair(store);
            (inside, look, home) = (a.Inside, a.S.Objects.FormOf(a.Chest)!.Value.Look, a.Island.Id);
            if (awake)
            {
                a.Ann.PickUp(a.Chest);
                a.S.Run(40);
                Assert.NotNull(a.It);
            }
            a.S.Server.SaveNow();
        }
        using var again = new SqliteWorldStore(path);
        var s = AboardTests.Start(again);
        s.Run(5);
        uint now = Assert.Single(s.Objects.Biters);
        Assert.Equal((home, look, GameServer.Biter), (s.Objects.FrameOf(now), s.Objects.FormOf(now)!.Value.Look, s.Objects.OwnerOf(now)));
        Assert.Equal(inside, s.Objects.ContentsOf(now));
    }

    [Fact]
    public void One_in_many_bites_but_none_on_small_islands_or_that_a_guard_watches()
    {
        int all = 0, bites = 0;
        var gate = new Lock();
        Parallel.For(0, 60, seed =>
        {
            var s = AboardTests.Start(tame: false, seed: seed, any: true);
            s.Run(2);
            foreach (var island in s.Server.Islands!.All.Values)
                foreach (uint id in s.Objects.Aboard(island.Id).Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache))
                {
                    var look = s.Objects.FormOf(id)!.Value.Look;
                    Assert.NotEqual(ChestShape.Old, look.Shape);
                    bool bad = s.Objects.OwnerOf(id) == GameServer.Biter;
                    lock (gate)
                        (all, bites) = (all + 1, bites + (bad ? 1 : 0));
                    if (!bad)
                        continue;
                    Assert.True(island.Shape.Radius >= 55f);
                    Assert.False(s.Objects.IsGuarded(id));
                    Assert.True(look.Bites);
                    Assert.Equal(CacheState.Full, s.Objects.ChestOf(id));
                }
        });
        TestContext.Current.TestOutputHelper?.WriteLine($"{bites} of {all}");
        Assert.InRange(bites / (float)all, 0.012f, 0.06f);
    }
}
