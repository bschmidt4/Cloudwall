using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Rockets that burst into stars.</summary>
public sealed class RocketTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly ItemKind Red = Data.Find("rocket_red")!;

    private static List<(ushort Item, Vector3 At, float Seconds, Rocket How)> Seen(ClientSession c)
    {
        var seen = new List<(ushort, Vector3, float, Rocket)>();
        c.RocketLit += (item, _, at, seconds, how) => seen.Add((item, at, seconds, how));
        return seen;
    }

    [Fact]
    public void Everyone_far_and_wide_sees_the_same_one_and_it_is_used_up()
    {
        var s = new Session(CombatTests.Field, data: Data);
        var ann = s.Join("Ann");
        var ben = s.Join("Ben");
        ann.GiveItem(Red.Index, 3);
        s.Run(5);
        ben.Teleport(CombatTests.Field.X + 300f, CombatTests.Field.Z);
        s.Run(30);
        var (hers, his) = (Seen(ann), Seen(ben));
        ann.LightRocket(ann.Hand);
        s.Run(5);
        Assert.Equal(2, ann.Pack.CountOf(Red.Index));
        Assert.Equal(Assert.Single(hers), Assert.Single(his));
        Assert.Equal(Red.Index, his[0].Item);
        Assert.InRange(Vector3.Distance(his[0].At, ann.Predicted.Position), 0.3f, 1f);
        Assert.Equal(100f, ann.Vitals!.Value.Health);
    }

    [Fact]
    public void Nobody_lights_too_many_at_once_or_under_a_roof()
    {
        var s = new Session(CombatTests.Field, data: Data);
        var ann = s.Join("Ann");
        ann.GiveItem(Red.Index, 20);
        s.Run(5);
        var problems = new List<BuildProblem>();
        ann.BuildRefused += problems.Add;
        var seen = Seen(ann);
        for (int i = 0; i < 9; i++)
        {
            ann.LightRocket(ann.Hand);
            s.Run(2);
        }
        Assert.Equal(Rocket.Most, seen.Count);
        Assert.Equal(20 - Rocket.Most, ann.Pack.CountOf(Red.Index));
        Assert.All(problems, p => Assert.Equal(BuildProblem.Littered, p));
        s.Run(Rocket.FuseTicks + Rocket.FlightTicks + 5);
        // Only upward
        s.Wall = (a, b) => b.Y - a.Y > 10f;
        problems.Clear();
        ann.LightRocket(ann.Hand);
        s.Run(5);
        Assert.Equal([BuildProblem.NeedsSky], problems);
        Assert.Equal(Rocket.Most, seen.Count);
        s.Wall = null;
        ann.LightRocket(ann.Hand);
        s.Run(5);
        Assert.Equal(Rocket.Most + 1, seen.Count);
    }

    [Fact]
    public void It_goes_up_steadily_and_all_kinds_of_bursts_happen()
    {
        Assert.Equal((0f, 1f), (Rocket.Way(0f), Rocket.Way(1f)));
        for (float t = 0f; t < 0.99f; t += 0.01f)
            Assert.True(Rocket.Way(t + 0.01f) > Rocket.Way(t));
        var all = Enumerable.Range(0, 2000).Select(i => new Rocket((uint)(i * 7919))).ToList();
        foreach (var burst in Enum.GetValues<RocketBurst>())
            Assert.InRange(all.Count(r => r.Burst == burst), 250, 550);
        Assert.All(all, r => Assert.InRange(r.Top.Y, 58f, 82f));
        Assert.All(all, r => Assert.InRange(new Vector2(r.Top.X, r.Top.Z).Length(), 1.9f, 9.1f));
    }

    [Theory]
    [InlineData(IslandFolk.Friendly, true)]
    [InlineData(IslandFolk.Shy, false)]
    public void People_on_islands_cheer(IslandFolk folk, bool cheer)
    {
        var all = new Colony(Shapes(IslandTheme.Village, 400, Near, folk).First(s => s.Town!.Event == IslandEvent.None));
        all.Put(1, all.Middle);
        all.Run(60);
        all.Herd.Delight(all.Middle, all.Tick);
        var cheering = new HashSet<uint>();
        all.Run(120, () => cheering.UnionWith(all.Villagers.Where(v => v.Trail.Latest.Stance == Stance.Cheers).Select(v => v.Id)));
        Assert.Equal(cheer, cheering.Count >= all.Villagers.Count / 2);
        if (!cheer)
            Assert.Empty(cheering);
        all.Run(300);
        Assert.DoesNotContain(all.Villagers, v => v.Trail.Latest.Stance == Stance.Cheers);
    }
}
