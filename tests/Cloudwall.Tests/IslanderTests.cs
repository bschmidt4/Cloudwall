using Xunit;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Tests;

public class IslanderTests
{
    private static readonly CreatureKind[] Kinds = [CreatureKind.Villager, CreatureKind.Trader, CreatureKind.Guard, CreatureKind.Bandit, CreatureKind.Archer, CreatureKind.Chief];

    /// <summary>Many places with people, small ones and large ones.</summary>
    private static readonly List<IslandShape> Places = [.. Enumerable.Range(1, 420).Select(i => IslandShape.Of((uint)i * 7919u, (i % 3 == 0 ? 120 : 50) + IslandShape.Themed)).Where(s => s.Town is { Folk: not IslandFolk.Nobody })];

    private static IEnumerable<Find> All(Outfit o) => new[] { o.Hat, o.Top, o.Legs, o.Feet, o.Hands, o.Back }.Where(f => f.Made);

    [Fact]
    public void Everyone_wears_what_there_is_and_is_covered()
    {
        foreach (var people in Places.Select(p => p.People))
            foreach (var kind in Kinds)
                for (uint id = 0; id < 5; id++)
                {
                    var outfit = people.OutfitOf(kind, id);
                    Assert.All(All(outfit), f => Assert.True(f.Fine, $"{f}"));
                    Assert.Equal((FindSort.Top, FindSort.Bottom, FindSort.Boots), (outfit.Top.Family, outfit.Legs.Family, outfit.Feet.Family));
                    Assert.True(!outfit.Hat.Made || outfit.Hat.Family == FindSort.Hat);
                    Assert.True(!outfit.Hands.Made || outfit.Hands.Family == FindSort.Gloves);
                }
    }

    [Fact]
    public void Villagers_of_an_island_share_a_few_clothes_and_three_colors()
    {
        foreach (var people in Places.Select(p => p.People))
        {
            var worn = Enumerable.Range(0, 60).Select(i => people.OutfitOf(CreatureKind.Villager, (uint)i)).Distinct().ToList();
            // Those who march all wear the same.
            Assert.InRange(worn.Count, people.Marches ? 1 : 2, people.Marches ? 1 : 3);
            if (people.Marches)
                continue;
            Assert.All(worn.SelectMany(All), f => Assert.Contains(f.Wrap, new[] { people.Main, people.Second, people.Trim }.Select(c => (byte)c)));
        }
        // Other islands have others.
        Assert.True(Places.Select(p => (p.People.Main, p.People.Second, p.People.Trim)).Distinct().Count() > 20);
        Assert.True(Places.Select(p => p.People.Worn[0]).Distinct().Count() > Places.Count * 0.95);
    }

    [Fact]
    public void Nobody_looks_like_anyone_else_and_everybody_works_out_the_same()
    {
        var place = Places[0];
        var again = new IslandShape(7919u * (uint)Enumerable.Range(1, 420).First(i => IslandShape.Of((uint)i * 7919u, (i % 3 == 0 ? 120 : 50) + IslandShape.Themed) == place), place.Radius);
        var all = Enumerable.Range(0, 200).Select(i => place.People.GuiseOf(CreatureKind.Villager, (uint)i)).ToList();
        Assert.Equal(200, all.Distinct().Count());
        Assert.InRange(all.Count(g => g.Figure == Figure.Woman), 60, 140);
        for (uint id = 0; id < 50; id++)
        {
            Assert.Equal(all[(int)id], again.People.GuiseOf(CreatureKind.Villager, id));
            Assert.Equal(place.People.SizeOf(CreatureKind.Villager, id), again.People.SizeOf(CreatureKind.Villager, id));
            Assert.Equal(place.People.OutfitOf(CreatureKind.Villager, id), again.People.OutfitOf(CreatureKind.Villager, id));
        }
    }

    [Fact]
    public void Some_islands_have_dwarfs_and_some_giants()
    {
        foreach (var build in Enum.GetValues<IslandBuild>())
            Assert.InRange(Places.Count(p => p.People.Build == build), Places.Count / 20, Places.Count * 2 / 3);
        foreach (var place in Places)
        {
            var sizes = Enumerable.Range(0, 40).Select(i => place.People.SizeOf(CreatureKind.Villager, (uint)i)).ToList();
            Assert.All(sizes, s => Assert.InRange(s, Islanders.Smallest, Islanders.Largest));
            if (place.People.Build == IslandBuild.Dwarfs)
                Assert.True(sizes.Max() < 0.8f);
            if (place.People.Build == IslandBuild.Giants)
                Assert.True(sizes.Min() > 1.25f);
            if (place.People.Build == IslandBuild.Mixed)
                Assert.True(sizes.Max() > 1.3f && sizes.Min() < 0.8f);
            // Whoever stands in a stall still fits.
            Assert.True(place.People.SizeOf(CreatureKind.Trader, 7) <= 1.3f);
        }
        Assert.Contains(Places, p => p.About.Contains("They are giants"));
        Assert.Contains(Places, p => p.About.Contains("They are dwarfs"));
    }

    [Fact]
    public void Large_islands_have_more_people_but_some_small_ones_are_full()
    {
        var some = Places.Where(p => p.Theme != IslandTheme.Lone).ToList();
        double Many(bool far) => some.Where(p => p.Far == far).Average(p => p.People.Villagers(p.Radius));
        Assert.True(Many(true) > Many(false) * 1.4, $"{Many(true)} and {Many(false)}");
        var small = some.Where(p => !p.Far).Select(p => p.People.Villagers(p.Radius)).ToList();
        Assert.True(small.Min() <= 4 && small.Max() >= 20, $"{small.Min()} to {small.Max()}");
        Assert.All(some, p => Assert.InRange(p.People.Villagers(p.Radius), 1, Islanders.Most));
        Assert.Contains(some, p => !p.Far && p.People.Build == IslandBuild.Giants && p.People.Villagers(p.Radius) >= 20);
    }

    [Fact]
    public void Those_who_mean_harm_can_be_told_by_red_and_black()
    {
        int red = Find.PaintNames.IndexOf("red"), black = Find.PaintNames.IndexOf("black");
        foreach (var people in Places.Select(p => p.People))
            foreach (var kind in new[] { CreatureKind.Bandit, CreatureKind.Archer, CreatureKind.Chief })
                Assert.All(All(people.OutfitOf(kind, 1)), f => Assert.True(f.Trim == red || f.Trim == black && f.Wrap == red));
        // Nobody else wears those two together.
        Assert.All(Places, p => Assert.False(new[] { p.People.Main, p.People.Second, p.People.Trim }.Intersect([red, black]).Count() == 2));
    }
}
