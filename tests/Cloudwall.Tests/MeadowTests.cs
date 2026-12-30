using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>The meadow where everything can be tried out.</summary>
public class MeadowTests
{
    private static readonly GameData Data = LivingTests.Real;

    private static uint At(Session s, TestMeadow.Spot spot) => s.Objects.Ids.Single(id => s.Objects.FormOf(id)?.Kind == ObjectKind.Cache && s.Objects.PoseOf(id) is { } pose && Vector2.Distance(new(pose.Position.X, pose.Position.Z), spot.At) < 0.3f);

    [Fact]
    public void Every_chest_gives_what_it_says_and_fills_up_again()
    {
        var (rows, arrive) = TestMeadow.Plan(GatherTests.Land, Data);
        var s = new Session(new Vector3(arrive.X, GatherTests.Land.SurfaceAt(arrive.X, arrive.Y) + 1f, arrive.Y), data: Data, meadow: true);
        var ann = s.Join("Ann");
        s.Run(60);
        var spots = rows.SelectMany(r => r.Spots).ToList();
        Assert.Equal(Deed.All.Count, spots.Count(x => x.Item == "strange_fruit"));
        var chests = spots.Select(spot => (Spot: spot, Id: At(s, spot))).ToList();
        Assert.All(chests, c => Assert.Equal(c.Spot.Item, Data.Items[Assert.Single(s.Objects.ContentsOf(c.Id)!).Item].Id));
        var before = chests.Select(c => s.Objects.ContentsOf(c.Id)![0].Find).ToList();
        foreach (var (_, id) in chests)
            s.Objects.SetContents(id, []);
        s.Run(100);
        // Something new each time, but of the same sort.
        for (int i = 0; i < chests.Count; i++)
        {
            var now = Assert.Single(s.Objects.ContentsOf(At(s, chests[i].Spot))!);
            Assert.Equal(chests[i].Spot.Item, Data.Items[now.Item].Id);
            Assert.True(!Data.Items[now.Item].Found || now.Find != before[i]);
        }
    }

    [Fact]
    public void Each_fruit_teaches_what_is_written_above_it()
    {
        var (rows, arrive) = TestMeadow.Plan(GatherTests.Land, Data);
        var s = new Session(new Vector3(arrive.X, GatherTests.Land.SurfaceAt(arrive.X, arrive.Y) + 1f, arrive.Y), data: Data, meadow: true);
        var ann = s.Join("Ann");
        s.Run(30);
        foreach (var spot in rows.SelectMany(r => r.Spots).Where(x => x.Item == "strange_fruit"))
        {
            var fruit = s.Objects.ContentsOf(At(s, spot))![0];
            ann.GiveItem(fruit.Item, 1, find: fruit.Find);
            s.Run(6);
            int slot = ann.Pack.Slots.ToList().FindIndex(x => x.Find == fruit.Find && !x.Empty);
            Assert.True(slot >= 0, spot.Label);
            ann.Absorb(slot);
            s.Run((int)Vitals.EatTicks + 6);
            Assert.Equal((Spell)spot.Kind, ann.Powers.Gift.Deed);
            Assert.True(ann.Powers.Gift.Fine, spot.Label);
        }
    }
}
