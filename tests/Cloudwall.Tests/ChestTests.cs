using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What happens when someone opens a chest that was left somewhere. See GameServer.Chests.cs.</summary>
public sealed class ChestTests
{
    private static readonly GameData Real = LivingTests.Real;
    private static ushort Item(string id) => Real.Find(id)!.Index;

    private static ItemStack Fruit()
    {
        var dice = new Dice(5);
        var kind = Real.Items.First(k => k.Fruit);
        return new ItemStack(kind.Index, 1, Find: Find.RollFruit(ref dice));
    }

    /// <summary>A chest in a field with these things in it, and two people in front of it.</summary>
    private static (Session S, ClientSession Ann, ClientSession Ben, uint Chest) Before(params ItemStack[] things)
    {
        var s = new Session(BeastTests.Field, data: Real);
        var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
        var at = BeastTests.Field with { Y = GatherTests.Land.SurfaceAt(BeastTests.Field.X, BeastTests.Field.Z) };
        uint chest = s.Objects.AddProp(new ObjectPose(at, Quaternion.Identity), ObjectForm.Cache, things);
        s.Server.MoveTo(ann.LocalId, at + new Vector3(-0.4f, 0.05f, 1.3f));
        s.Server.MoveTo(ben.LocalId, at + new Vector3(0.4f, 0.05f, 1.3f));
        s.Run(30);
        return (s, ann, ben, chest);
    }

    private static uint Chest(Session s) => s.Objects.Ids.Single(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Cache);
    private static List<ItemStack> Around(Session s) => [.. s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop).SelectMany(id => s.Objects.ContentsOf(id)!)];

    [Fact]
    public void Things_hang_above_it_with_the_best_in_the_middle_until_all_fall_and_a_strange_fruit_stays()
    {
        var fruit = Fruit();
        var sword = new ItemStack(Item("iron_sword"), 1);
        var (s, ann, ben, chest) = Before(fruit, sword, new ItemStack(Item("coin"), 12), new ItemStack(Item("feather"), 5));
        Assert.Equal(CacheState.Full, ben.Objects[chest].State);
        Assert.True(ben.Objects[chest].Items.Empty, "the client knows what is in a shut chest");
        ann.PickUp(chest);
        ben.PickUp(chest);
        s.Run(6);
        chest = Chest(s);
        // Everyone sees who opens it, how it shines, and what comes out.
        foreach (var who in new[] { ann, ben })
        {
            Assert.Equal((CacheState.Opening, fruit), (who.Objects[chest].State, who.Objects[chest].Items));
            var opening = who.Objects[chest].Opening!;
            Assert.Equal((ann.LocalId, ChestLight.Wonder, 1f), (opening.By, opening.Light, opening.Wide));
            Assert.Equal((3, sword), (opening.Flies.Length, opening.Flies[^1]));
        }
        // For two seconds after the last of them came out, nobody can take anything.
        s.Run(ChestShow.Last + ChestShow.Rises + ChestShow.Hangs - 10);
        ben.PickUp(chest);
        Assert.Empty(Around(s));
        s.Run(10);
        Assert.Equal(3, Around(s).Count);
        Assert.True(ann.Pack.Empty && ben.Pack.Empty);
        Assert.Equal((CacheState.Offers, fruit), (ben.Objects[Chest(s)].State, ben.Objects[Chest(s)].Items));
        // It all lies in front of it, within reach of a few steps.
        s.Run(120);
        foreach (uint id in s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop))
            Assert.InRange(Vector3.Distance(s.Objects.PoseOf(id)!.Value.Position, s.Objects.PoseOf(Chest(s))!.Value.Position), 0.2f, 5f);
        // The fruit goes to whoever takes it, once.
        ben.PickUp(Chest(s));
        ann.PickUp(Chest(s));
        s.Run(6);
        Assert.Equal((0, 1), (ann.Pack.Slots.Count(x => x == fruit), ben.Pack.Slots.Count(x => x == fruit)));
        Assert.Equal(CacheState.Empty, ann.Objects[Chest(s)].State);
    }

    [Fact]
    public void Nothing_is_lost_if_the_chest_is_put_away_while_it_opens()
    {
        var (s, ann, _, chest) = Before(new ItemStack(Item("coin"), 12), new ItemStack(Item("feather"), 5), new ItemStack(Item("iron_sword"), 1));
        ann.PickUp(chest);
        s.Run(ChestShow.Last + 20);
        chest = Chest(s);
        // Until it falls, all of it still is in there.
        Assert.Equal((3, 0), (s.Objects.ContentsOf(chest)!.Count, Around(s).Count));
        s.Objects.Remove(chest);
        s.Run(90);
        Assert.Empty(Around(s));
    }

    [Fact]
    public void Things_stay_closer_together_between_walls()
    {
        var (s, ann, _, _) = Before(new ItemStack(Item("coin"), 12), new ItemStack(Item("feather"), 5), new ItemStack(Item("iron_sword"), 1));
        s.Control = _ => (0f, 0f, 0f, Buttons.None);
        s.Run(3);
        s.Wall = (a, b) => MathF.Abs(b.X - BeastTests.Field.X) > 0.45f;
        ann.PickUp(Chest(s));
        s.Run(6);
        Assert.InRange(ann.Objects[Chest(s)].Opening!.Wide, 0.2f, 0.6f);
        s.Run(ChestShow.Takes(3) + 5);
        Assert.Equal(3, Around(s).Count);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(12, false)]
    public void They_come_out_on_the_beat_and_hang_in_half_a_circle(int many, bool fruit)
    {
        Assert.Equal(ChestShow.Last, ChestShow.FliesAt(many - 1, many));
        Assert.All(Enumerable.Range(0, many), i => Assert.InRange(ChestShow.FliesAt(i, many), ChestShow.First, ChestShow.Last));
        var places = Enumerable.Range(0, many).Select(i => ChestShow.PlaceOf(i, many, fruit, 1f)).ToList();
        Assert.All(places, p => Assert.InRange(p.Y, ChestShow.Middle, ChestShow.Middle + 2f));
        // The best is the highest, and right in the middle if no fruit is there.
        Assert.Equal(places.Max(p => p.Y), places[^1].Y, 3);
        Assert.Equal(!fruit, MathF.Abs(places[^1].X) < 0.001f);
        for (int a = 0; a < many; a++)
            for (int b = 0; b < a; b++)
                Assert.True(Vector3.Distance(places[a], places[b]) > 0.38f, $"{a} and {b} of {many} are in each other");
    }
}
