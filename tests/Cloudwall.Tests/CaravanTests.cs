using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using static Cloudwall.Tests.GatherTests;

namespace Cloudwall.Tests;

/// <summary>Who comes along the roads, and what falls out of those who are killed.</summary>
public class CaravanTests
{
    private static GameData Data => LivingTests.Real;
    private static Vector3 Field => BeastTests.Field;
    private static readonly List<Caravan> All = [.. Enumerable.Range(0, 1600).Select(i => new Caravan(Caravan.Any((Biome)(1 + i % 8), new Random(i))))];

    private static IEnumerable<Find> Gear(ILooks who, CreatureKind kind, uint number)
    {
        var (worn, arms) = (who.OutfitOf(kind, number), who.ArmsOf(kind, number));
        return new[] { worn.Hat, worn.Top, worn.Legs, worn.Feet, worn.Hands, worn.Back, arms.Weapon, arms.Guard }.Where(f => f.Made);
    }

    [Fact]
    public void Everything_they_wear_can_be_worn_and_is_nothing_special()
    {
        foreach (var who in All)
            foreach (var (kind, number) in new[] { (CreatureKind.Trader, 0u), (CreatureKind.Guard, 0u), (CreatureKind.Guard, 1u), (CreatureKind.Guard, 2u), (CreatureKind.Guard, 3u) })
                foreach (var find in Gear(who, kind, number))
                {
                    Assert.True(find.Fine, $"{find}");
                    Assert.Equal((FindGrade.Used, false), (find.Grade, find.Rare));
                    var item = Data.KindOf(new ItemStack(Data.Find(find.ItemId)!.Index, 1, Find: find));
                    Assert.True(item.Uses > 0 && item.Name.StartsWith("Used ", StringComparison.Ordinal), item.Name);
                    // Nobody has to kill for what they could make.
                    if (item.Weapon is { } weapon)
                        Assert.True(weapon.Damage / weapon.Seconds < 43f, $"{item.Name} does {weapon.Damage / weapon.Seconds} a second");
                    Assert.True(item.Armor <= Data.Find("iron_vest")!.Armor);
                    Assert.Equal(find, Find.Parse(find.ToText()));
                }
    }

    [Fact]
    public void Rich_traders_have_more_guards_who_are_stronger_and_look_it()
    {
        var usual = Data.Trade!.Guard;
        for (int wealth = 0; wealth <= 3; wealth++)
        {
            var some = All.Where(c => c.Wealth == wealth).ToList();
            Assert.True(some.Count > 60, $"{some.Count} of wealth {wealth}");
            var (least, most) = wealth switch { 0 => (0, 1), 1 => (1, 2), 2 => (2, 3), _ => (3, 4) };
            Assert.All(some, c => Assert.InRange(c.Guards, least, most));
            Assert.All(some.Where(c => c.Guards > 0), c =>
            {
                var worn = Gear(c, CreatureKind.Guard, 0).ToList();
                Assert.Equal(wealth >= 1, worn.Exists(f => f.Hard));
                Assert.Equal(wealth >= 2, c.OutfitOf(CreatureKind.Guard, 0).Top.Hard);
                Assert.True(wealth < 2 || Enumerable.Range(0, c.Guards).Any(i => c.GuardRules(usual, i).Attack!.Range > 0f));
            });
            Assert.True(wealth < 3 || some.All(c => c.GuardRules(usual, 0).Health > usual.Health));
            Assert.True(wealth > 0 || some.All(c => c.GuardRules(usual, 0) is var g && g.Health < usual.Health && g.Attack!.Damage < usual.Attack!.Damage));
        }
        Assert.Contains(All, c => c is { Guards: 0, Mules: 0 });
    }

    [Fact]
    public void Each_region_has_its_own_traders_and_no_two_look_alike()
    {
        foreach (var theme in Enum.GetValues<TradeTheme>())
        {
            Assert.Contains(All, c => c.Theme == theme);
            // Everything that is sold is sold by someone, and everyone has a few things of their own.
            Assert.True(Data.Trade!.Stock.Count(l => l.Themes.Contains(theme)) >= 4, $"{theme}");
        }
        double Share(Biome from, TradeTheme theme) => All.Where(c => c.From == from).Average(c => c.Theme == theme ? 1.0 : 0.0);
        Assert.True(Share(Biome.Mountains, TradeTheme.Metal) > 3 * Share(Biome.Meadow, TradeTheme.Metal));
        Assert.True(Share(Biome.Meadow, TradeTheme.Harvest) > 3 * Share(Biome.Volcanic, TradeTheme.Harvest));
        Assert.True(All.Select(c => c.OutfitOf(CreatureKind.Trader, 0)).Distinct().Count() > All.Count * 0.99);
        var again = new Caravan(All[7].Seed);
        Assert.Equal((All[7].Theme, All[7].Wealth, All[7].OutfitOf(CreatureKind.Trader, 0), All[7].GuiseOf(CreatureKind.Guard, 2)), (again.Theme, again.Wealth, again.OutfitOf(CreatureKind.Trader, 0), again.GuiseOf(CreatureKind.Guard, 2)));
    }

    private static (Session S, ClientSession Ann, WorldCreatures.Party Party) Meet(Func<Caravan, bool> wanted)
    {
        uint look = All.First(wanted).Seed;
        GatherTests.Session.Caravans = _ => look;
        try
        {
            Vector2 middle = new(Field.X, Field.Z), a = middle - new Vector2(60f, 0f), b = middle + new Vector2(60f, 0f);
            var roads = RoadMap.Create(Land.Id, [new("A", a.X, a.Y), new("B", b.X, b.Y)], 0, [new RoadWay(0, 1, [a, middle, b])]);
            var s = new Session(Field + new Vector3(0f, 0.05f, 25f), null, LivingTests.With(("parties", "1")), roads: roads);
            var party = Assert.Single(s.Server.Creatures!.Parties);
            (party.Along, party.Back, party.RestsUntil, party.Rested) = (60f, false, 0, false);
            var ann = s.Join("Ann");
            s.Run(20);
            return (s, ann, party);
        }
        finally
        {
            GatherTests.Session.Caravans = null;
        }
    }

    [Fact]
    public void A_rich_one_comes_with_everyone_and_players_see_the_same()
    {
        var (s, ann, party) = Meet(c => c is { Guards: 4, Mules: 3 });
        Assert.Equal((4, 3, 8), (party.Guards.Count, party.Mules.Count, ann.Creatures.Count));
        foreach (var c in party.Members)
        {
            var seen = ann.Creatures[c.Id];
            Assert.Equal((c.Look, (uint)c.Number), (((Caravan)seen.Looks!).Seed, seen.Who));
            Assert.Equal(party.Caravan!.OutfitOf(c.Rules.Kind, c.Number), seen.Looks!.OutfitOf(c.Rules.Kind, seen.Who));
        }
        // They keep together on the road.
        float before = party.Along;
        s.Run(20 * 30);
        Assert.True(party.Along > before + 25f, $"{before} {party.Along}");
        Assert.All(party.Members, c => Assert.InRange(Vector2.Distance(c.Trail.At(s.Server.CurrentTick), party.At), 0f, 14f));
    }

    [Fact]
    public void All_guards_come_after_whoever_attacks_and_those_with_bows_shoot()
    {
        var (s, ann, party) = Meet(c => c.Guards == 4);
        var causes = new List<DeathCause>();
        ann.Hurt += (cause, _, _) => causes.Add(cause);
        ann.Died += (cause, _) => causes.Add(cause);
        s.Server.Creatures!.Alarm(party, new WorldCreatures.Person(ann.LocalId, Field + new Vector3(0f, 0f, 25f)), s.Server.CurrentTick);
        Assert.All(party.Guards, g => Assert.Equal(WorldCreatures.Mood.Hunting, g.Mood));
        for (int i = 0; i < 30 * 12 && causes.Count == 0; i++)
            s.Run(1);
        Assert.NotEmpty(causes);
        Assert.Contains(party.Guards, g => g.Rules.Attack!.Range > 0f && g.NextStrike > 0);
    }

    [Fact]
    public void Whoever_is_killed_drops_all_they_wore_each_thing_for_itself()
    {
        var (s, ann, party) = Meet(c => c is { Guards: 1, Mules: 1, Wealth: 1 } && c.ArmsOf(CreatureKind.Guard, 0).Guard.Made);
        var guard = party.Guard!;
        guard.Health = 1;
        ann.GiveItem(Data.Find("iron_sword")!.Index, 1);
        s.Run(5);
        for (int i = 0; i < 900 && s.Server.Creatures!.All.ContainsKey(guard.Id); i++)
        {
            var at = guard.Trail.At(s.Server.CurrentTick);
            if (i % 10 == 0)
                s.Server.MoveTo(ann.LocalId, new Vector3(at.X, Field.Y + 0.05f, at.Y + 1.3f));
            s.Run(1, ann, new Vector3(at.X, 0f, at.Y));
        }
        s.Run(3);
        var lies = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop).Select(id => s.Objects.ContentsOf(id)!).ToList();
        var worn = Gear(party.Caravan!, CreatureKind.Guard, 0).ToList();
        Assert.Equal(worn.Select(f => f.ToText()).Order(), lies.SelectMany(c => c).Where(i => i.Find.Made).Select(i => i.Find.ToText()).Order());
        Assert.All(lies, c => Assert.Single(c));
        Assert.All(lies.SelectMany(c => c).Where(i => i.Find.Made), i => Assert.InRange(i.Wear, 30, Data.KindOf(i).Uses - 1));
    }

    [Fact]
    public void All_that_players_carried_bursts_out_of_them()
    {
        var s = new Session(Field + new Vector3(0f, 0.05f, 0f), data: Data);
        var ann = s.Join("Ann");
        foreach (string item in new[] { "stone", "hide_cap", "berries", "stone_axe", "bow" })
            ann.GiveItem(Data.Find(item)!.Index, 1);
        s.Run(5);
        ann.Teleport(Field.X, Field.Z);
        s.Run(5);
        s.Server.KillForTests(ann.LocalId);
        s.Run(40);
        var lies = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop).ToList();
        Assert.Equal(5, lies.Count);
        Assert.All(lies, id => Assert.Single(s.Objects.ContentsOf(id)!));
        // Not in a heap, but not far away either.
        var places = lies.Select(id => s.Objects.PoseOf(id)!.Value.Position).ToList();
        Assert.True(places.Distinct().Count() == 5);
        Assert.All(places, p => Assert.InRange(new Vector2(p.X - Field.X, p.Z - Field.Z).Length(), 0f, 8f));
        Assert.True(ann.Pack.Empty);
    }
}
