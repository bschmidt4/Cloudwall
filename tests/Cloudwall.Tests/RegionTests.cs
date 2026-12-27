using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What there is to find and to fear in the swamp, the jungle and the volcanic land, and how it gets worse toward the edge.</summary>
public sealed class RegionTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = MainlandTests.Land;
    private static readonly BadAir Air = new(Land);
    private static readonly BadAir.Hollow Hollow = Hollows().First(h => MathF.Abs(Land.SurfaceAt(h.At.X + 4f, h.At.Z) - h.At.Y) < 1.5f);

    private static IEnumerable<BadAir.Hollow> Hollows() => Air.Near(0f, 0f, 4100f).Select(h => h.Hollow);
    private static CreatureRules Rules(CreatureKind kind) => Data.Animals!.Kinds.Single(k => k.Kind == kind);

    /// <summary>Every plant in some tiles of a region.</summary>
    private static List<Prop> Plants(Flora flora, Biome region)
    {
        flora.Wild = Data.Wild;
        return [.. from x in Enumerable.Range(-60, 120) from z in Enumerable.Range(-60, 120)
            where Land.RoughlyAt((x + 0.5f) * 64f, (z + 0.5f) * 64f).Biome == region && (x + z) % 3 == 0 from p in flora.PlantsIn((x, z))
            where Land.BiomeAt((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z)) == region select p];
    }

    [Fact]
    public void Poison_air_lies_in_the_swamp_and_never_on_a_road()
    {
        var all = Hollows().ToList();
        Assert.InRange(all.Count, 30, 2000);
        foreach (var h in all)
        {
            Assert.Equal(Biome.Swamp, Land.BiomeAt((int)h.At.X, (int)h.At.Z));
            for (int i = 0; i < 40; i++)
                Assert.False(Land.IsRoad((int)(h.At.X + MathF.Cos(i * 2.4f) * h.Radius * i / 40f), (int)(h.At.Z + MathF.Sin(i * 2.4f) * h.Radius * i / 40f)));
            Assert.True(Air.Holds(h.At));
            Assert.False(h.Holds(h.At + new Vector3(0f, BadAir.Depth + 0.1f, 0f)));
        }
        Assert.All(Land.Starts, s => Assert.Empty(Air.Near(s.X, s.Z, 230f)));
        // The same on every computer, whatever was looked at first
        var again = new BadAir(Land);
        foreach (var h in all.AsEnumerable().Reverse())
            Assert.Contains(again.Near(h.At.X, h.At.Z, 1f), o => o.Hollow == h);
        Assert.Empty(new BadAir(GatherTests.Land).Near(0f, 0f, 1100f));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("reed_mask", false)]
    [InlineData("lotus", false)]
    public void Poison_air_harms_whoever_breathes_it_without_help(string? help, bool harm)
    {
        var s = new Session(Hollow.At, data: Data, land: Land);
        var ann = s.Join("Ann");
        if (help == "reed_mask")
        {
            ann.GiveItem(Data.Find(help)!.Index, 1);
            s.Run(5);
            ann.Wear(ann.Pack.Slots.ToList().FindIndex(x => !x.Empty && x.Item == Data.Find(help)!.Index));
        }
        else if (help == "lotus")
        {
            // In any world where the two don't taste terrible together
            var meal = Enumerable.Range(1, 9).Select(i => CookTests.Cook(new Kitchen((ulong)i, Data.Cooking!), Data.Find("pan")!.Vessel!, "lotus herb").Meal).First(m => m.Grade >= Grade.Plain);
            Assert.Equal((Effect.Breathing, true), (meal.Effect, meal.Minutes > 4));
            s.Server.VitalsOf(ann.LocalId, new Vitals { Effect = meal.Effect, EffectFor = meal.Minutes * 60f });
        }
        s.Run(30 * 5);
        float before = ann.Vitals!.Value.Health;
        s.Run(30 * 10);
        float lost = before - ann.Vitals!.Value.Health;
        if (harm)
            Assert.InRange(lost, 16f, 24f);
        else
            Assert.True(lost <= 0f, $"{lost}");
        if (!harm)
            return;
        // It ends soon after they are out of it.
        s.Server.MoveTo(ann.LocalId, Hollow.At + new Vector3(0f, 200f, 0f));
        s.Run(30 * 4);
        Assert.Equal(0f, ann.Vitals!.Value.Poison);
    }

    [Fact]
    public void Poison_air_kills_in_the_end()
    {
        var s = new Session(Hollow.At, data: Data, land: Land);
        var ann = s.Join("Ann");
        DeathCause? cause = null;
        ann.Died += (why, _) => cause ??= why;
        s.Run(30 * 60);
        Assert.Equal(DeathCause.Poison, cause);
    }

    [Fact]
    public void Each_new_region_has_plants_of_its_own()
    {
        var flora = new TerrainMap(Land).Flora;
        var swamp = Plants(flora, Biome.Swamp);
        Assert.True(swamp.Count(p => p.Kind == PropKind.Reed) > 100);
        var lotus = swamp.Where(p => p.Kind == PropKind.Lotus).ToList();
        Assert.True(lotus.Count > 20, $"{lotus.Count}");
        Assert.All(lotus, p => Assert.True(Air.Holds(p.Position)));
        Assert.True(Plants(flora, Biome.Jungle).Count(p => p.Kind == PropKind.Fruit) > 100);
        Assert.Empty(Plants(flora, Biome.Volcanic));
        Assert.DoesNotContain(Plants(flora, Biome.Forest), p => p.Kind > PropKind.Grain);
    }

    [Fact]
    public void A_boulder_in_the_volcanic_land_holds_glass_and_iron_and_iron_tools_are_faster()
    {
        var flora = new TerrainMap(Land).Flora;
        var place = Land.Places.First(p => p.Name.StartsWith("Volcanic"));
        var (tx, tz) = TerrainMap.TileOf((int)place.X, (int)place.Z);
        var found = new HashSet<string>();
        var hits = new List<int>();
        // What is in it is up to chance, so there are as many tries as it takes.
        for (int i = 0; i < 40 && (i < 2 || !found.Contains("black_glass") || !found.Contains("iron_ore")); i++)
        {
            string tool = i == 0 ? "stone_pick" : "iron_pick";
            var (tile, rock) = (from x in Enumerable.Range(tx - 6, 12) from z in Enumerable.Range(tz - 6, 12) from p in flora.InTile((x, z))
                where p.Kind == PropKind.Rock && p.Scale is > 0.9f and < 1.6f && Land.BiomeAt((int)p.Position.X, (int)p.Position.Z) == Biome.Volcanic
                orderby p.Scale select ((x, z), p)).First();
            Vector3 beside = rock.Position + new Vector3(rock.Radius + 0.8f, 0f, 0f);
            var s = new Session(beside with { Y = Land.SurfaceAt(beside.X, beside.Z) }, data: Data, land: Land);
            var ann = s.Join("Ann");
            ann.GiveItem(Data.Find(tool)!.Index, 1);
            s.Run(5);
            ann.Hold(ann.Pack.Slots.ToList().FindIndex(x => !x.Empty && x.Item == Data.Find(tool)!.Index));
            hits.Add(s.Until(() => !s.Map.Flora.Stands(tile, rock), ann, rock.Position));
            s.Run(10);
            foreach (var o in ann.Objects.Values.Where(o => !o.Items.Empty))
                found.Add(Data.KindOf(o.Items).Id);
        }
        Assert.Contains("black_glass", found);
        Assert.Contains("iron_ore", found);
        Assert.True(hits[1] < hits[0] * 0.7f, string.Join(" ", hits));
    }

    [Fact]
    public void Caves_keep_off_the_roads_and_some_are_in_the_volcanic_land()
    {
        var map = new Session(new Vector3(Land.Starts[0].X, 100f, Land.Starts[0].Z), data: Data, caves: true, land: Land).Map;
        var caves = map.Cellars.Where(c => c.Natural).ToList();
        Assert.True(caves.Count > 120, $"{caves.Count}");
        Assert.DoesNotContain(caves, c => GameServer.OnRoad(Land, c));
        Assert.True(caves.Count(c => Land.BiomeAt(c.MinX, c.MinZ) == Biome.Volcanic) >= 3);
    }

    [Fact]
    public void Animals_are_stronger_and_more_near_the_edge()
    {
        var creatures = new WorldCreatures(new TerrainMap(Land), Data.Animals!, (_, _) => false);
        var bear = Rules(CreatureKind.Bear);
        var inland = creatures.Add(bear, new(300f, 0f), 1);
        var far = creatures.Add(bear, new(3500f, 0f), 1);
        Assert.Equal((1f, 240), (inland.Strength, inland.Health));
        Assert.Equal((1.5f, 360), (far.Strength, far.Health));
        Assert.Equal(1f, creatures.Add(Rules(CreatureKind.Rabbit), new(3500f, 0f), 1).Strength);
        var danger = Data.Animals!.Danger!;
        Assert.Equal((0f, 0.5f, 1f), (danger.At(0f, 1200f), danger.At(2300f, 0f), danger.At(0f, -3900f)));
        // The land that old worlds are on stays as it was.
        Assert.True(GatherTests.Land.Radius < danger.From);
    }

    [Fact]
    public void A_strong_animal_looks_strong_to_players_and_gives_more()
    {
        var at = Land.Places.First(p => p.Name == "Mountains 1" || new Vector2(p.X, p.Z).Length() > 3000f);
        var s = new Session(new Vector3(at.X, Land.SurfaceAt(at.X, at.Z), at.Z), data: Data, land: Land);
        var ann = s.Join("Ann");
        var bear = s.Server.Creatures!.Add(Rules(CreatureKind.Bear), new(at.X + 15f, at.Z), s.Server.CurrentTick);
        s.Run(30);
        Assert.Equal(bear.Strength, ann.Creatures[bear.Id].Strength, 0.001f);
        Assert.Equal(Data.Animals!.Danger!.Stronger * Data.Animals.Danger.At(at.X + 15f, at.Z) + 1f, bear.Strength, 0.01f);
    }

    /// <summary>What a cat does in a while about someone who only stands there.</summary>
    private static (HashSet<Stance> Seen, float Lost) Meet(Func<Vector2, float> looks, string? wears = null, float away = 9f)
    {
        var field = CombatTests.Field;
        var s = new Session(field, data: Data);
        var ann = s.Join("Ann");
        if (wears != null)
        {
            ann.GiveItem(Data.Find(wears)!.Index, 1);
            s.Run(5);
            ann.Wear(0);
            s.Run(5);
        }
        var cat = s.Server.Creatures!.Add(Rules(CreatureKind.Cat), new(field.X, field.Z - away), s.Server.CurrentTick);
        var seen = new HashSet<Stance>();
        float least = 100f;
        s.Control = _ => (0f, 0f, looks(cat.Trail.At(s.Server.CurrentTick) - new Vector2(ann.Predicted.Position.X, ann.Predicted.Position.Z)), Buttons.None);
        s.Run(2);
        for (int i = 0; i < 30 * 6; i++)
        {
            s.Run(1);
            seen.Add(cat.Trail.Latest.Stance);
            least = MathF.Min(least, ann.Vitals?.Health ?? 100f);
        }
        return (seen, 100f - least);
    }

    [Fact]
    public void Someone_behind_a_wall_does_not_hide_others_from_a_cat()
    {
        var ground = new TerrainMap(MainlandTests.Land);
        var jungle = MainlandTests.Land.Places.First(p => p.Name == "Jungle 1");
        Vector2 at = new(jungle.X, jungle.Z);
        // The nearer one doesn't look, but is behind a wall.
        var cats = new WorldCreatures(ground, Data.Animals!, (_, to) => to.X > at.X + 1f);
        var cat = cats.Add(Rules(CreatureKind.Cat), at, 1);
        Vector3 Stand(float x, float z) => new(at.X + x, ground.StandingHeightAt(at.X + x, at.Y + z), at.Y + z);
        List<WorldCreatures.Person> people = [new(1, Stand(4f, 0f), Facing: -MathF.PI / 2f), new(2, Stand(-6f, 0f), Facing: MathF.PI / 2f)];
        bool struck = false;
        for (uint t = 2; t < 30 * 8 && !struck; t++)
        {
            cats.Update(t, [.. people.Select(p => p.At)], people, people);
            struck = cat.Trail.Latest.Stance is Stance.Readies or Stance.Strikes or Stance.Lurks;
        }
        Assert.True(struck);
    }

    [Fact]
    public void A_cat_only_growls_at_whoever_watches_it_and_leaps_at_everyone_else()
    {
        var (seen, lost) = Meet(to => MathF.Atan2(-to.X, -to.Y));
        Assert.Contains(Stance.Warns, seen);
        Assert.DoesNotContain(Stance.Strikes, seen);
        Assert.Equal(0f, lost);
        (seen, lost) = Meet(to => MathF.Atan2(to.X, to.Y));
        Assert.DoesNotContain(Stance.Warns, seen);
        Assert.Contains(Stance.Readies, seen);
        Assert.InRange(lost, 25f, 40f);
    }

    [Fact]
    public void Animals_notice_someone_in_a_spotted_cloak_later()
    {
        Assert.True(Meet(to => MathF.Atan2(to.X, to.Y), "straw_hat", 10f).Lost > 0f);
        Assert.Equal(0f, Meet(to => MathF.Atan2(to.X, to.Y), "spotted_cloak", 10f).Lost);
    }

    [Theory]
    [InlineData("hide_vest", true)]
    [InlineData("toad_cloak", false)]
    public void A_toad_cloak_keeps_the_rain_off(string cloak, bool wet)
    {
        var w = new LivingTests.World(LivingTests.In("Meadow"), Data, sky: SkyKind.Rain);
        var ann = w.Join("Ann");
        ann.GiveItem(Data.Find(cloak)!.Index, 1);
        w.Run(5);
        ann.Wear(0);
        w.Run(30 * 65);
        Assert.Equal(wet, ann.Weather.Wet);
    }

    [Fact]
    public void Looking_at_the_whole_land_does_not_keep_all_of_it_in_memory()
    {
        var land = LandMap.Load(Path.Combine(AppContext.BaseDirectory, "mainland.cwmap"));
        var before = new Dictionary<(int, int), float>();
        for (int round = 0; round < 2; round++)
            for (int z = -3900; z < 3900; z += 64)
                for (int x = -3900; x < 3900; x += 64)
                {
                    float here = land.HeightAt(x, z);
                    if (round == 0)
                        before[(x, z)] = here;
                    else
                        Assert.Equal(before[(x, z)], here);
                    Assert.True(((x + z) & 1023) != 0 || land.Unpacked <= LandMap.Plenty);
                }
    }
}
