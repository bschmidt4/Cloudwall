using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What is strange about some islands: rivers of water or lava that fall off the edge, fires that never go out, weather that never ends, and little weight.</summary>
public sealed class WonderTests
{
    private static readonly IslandTheme[] Built = [.. Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild))];

    /// <summary>Islands of every kind on which something is as it is asked for.</summary>
    private static List<IslandShape> With(Func<Wonders, bool> wanted, int count, IslandTheme[]? themes = null) =>
        [.. new[] { ThemeTests.Near, ThemeTests.Large }.SelectMany(radius => Enumerable.Range(1, 20_000).Select(i => (uint)i)
            .Where(s => (themes == null || themes.Contains(IslandShape.ThemeOf(s, radius))) && wanted(Wonders.On(s, radius))).Take(count).Select(s => new IslandShape(s, radius)))];

    private static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    private static readonly List<IslandShape> Rivers = [.. With(w => w.Stream != StreamKind.None, 25, [IslandTheme.Wild]), .. With(w => w.Stream != StreamKind.None, 12, Built)];

    private static (Session S, ClientSession Ann, WorldIslands.Island Island) Visit(Func<IslandShape, bool> wanted)
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var s = new Session(new Vector3(0f, 200f, 0f), null, LivingTests.Real, islands: true, tame: true, islandSeed: seed, themes: [IslandTheme.Wild]);
            if (s.Server.Islands!.All.Values.FirstOrDefault(i => wanted(i.Shape)) is { } island)
                return (s, s.Join("Ann"), island);
        }
        throw new InvalidOperationException("There is no such island.");
    }

    private static void Put(Session s, ClientSession who, WorldIslands.Island island, Vector2 at)
    {
        s.Server.PutAboard(who.LocalId, island.Id, new Vector3(at.X, island.Shape.GroundAt(at.X, at.Y) + 0.05f, at.Y));
        s.Run(5);
    }

    /// <summary>Open ground, away from everything that is strange.</summary>
    private static Vector2 Plain(IslandShape shape) =>
        (from r in Enumerable.Range(2, 22) from i in Enumerable.Range(0, 16) let at = new Vector2(MathF.Cos(i * 0.39f), MathF.Sin(i * 0.39f)) * r * 4f
            where shape.Fertile(at, 1f) && !shape.ByStream(at, 8f) && shape.Embers?.Squares.Keys.Any(s => Vector2.Distance(Wildfire.MiddleOf(s), at) < 14f) != true && !shape.CoversAt(at, shape.GroundAt(at.X, at.Y), 1f)
                && MathF.Abs(shape.GroundAt(at.X + 1f, at.Y) - shape.GroundAt(at.X, at.Y)) < 0.2f && MathF.Abs(shape.GroundAt(at.X, at.Y + 1f) - shape.GroundAt(at.X, at.Y)) < 0.2f
            select at).First();

    // --- What there is ----------------------------------------------------------------------------

    [Fact]
    public void Some_islands_are_strange_most_are_not_and_nobody_lives_in_lava()
    {
        var all = Enumerable.Range(1, 20_000).Select(s => (Theme: IslandShape.ThemeOf((uint)s, ThemeTests.Near), Own: Wonders.On((uint)s, ThemeTests.Near))).ToList();
        Assert.InRange(all.Where(i => i.Theme == IslandTheme.Wild).Average(i => i.Own.Any ? 1.0 : 0.0), 0.25, 0.5);
        Assert.InRange(all.Where(i => i.Theme == IslandTheme.Village).Average(i => i.Own.Any ? 1.0 : 0.0), 0.1, 0.3);
        foreach (var sky in new[] { SkyKind.Rain, SkyKind.Storm, SkyKind.Fog, SkyKind.Blizzard, SkyKind.Sandstorm, SkyKind.Eruption })
            Assert.Contains(all, i => i.Own.Sky == sky);
        Assert.Contains(all, i => i.Own is { Sky: SkyKind.Storm, Stream: StreamKind.Lava });
        Assert.All(all.Where(i => i.Theme == IslandTheme.Vault), i => Assert.False(i.Own.Any));
        Assert.All(all.Where(i => i.Theme is not (IslandTheme.Wild or IslandTheme.Ruins or IslandTheme.Graveyard)),
            i => Assert.True(!i.Own.Burns && i.Own.Stream != StreamKind.Lava && i.Own.Sky is null or SkyKind.Rain or SkyKind.Storm or SkyKind.Fog));
        Assert.DoesNotContain(all, i => i.Own is { Burns: true, Sky: SkyKind.Rain or SkyKind.Storm or SkyKind.Blizzard });
        // Whoever arrives is told.
        Assert.All(all.Where(i => i.Own.Any), i => Assert.StartsWith(" ", i.Own.About));
        Assert.Equal("", default(Wonders).About);
    }

    [Fact]
    public void Rivers_run_downhill_and_over_the_edge()
    {
        var deep = new List<float>();
        foreach (var shape in Rivers)
        {
            if (shape.Stream.Count == 0)
                continue;
            var steps = shape.Stream;
            Assert.True(steps.Count > 10);
            for (int i = 1; i < steps.Count; i++)
                Assert.True(steps[i].Level < steps[i - 1].Level);
            // The last step is where there is no ground any more, and all others are in a bed that holds them.
            Assert.True(float.IsNaN(shape.GroundAt(steps[^1].At.X, steps[^1].At.Y)), $"{shape.Name}");
            foreach (var step in steps.Take(steps.Count - 3))
            {
                deep.Add(step.Level - shape.GroundAt(step.At.X, step.At.Y));
                Assert.False(float.IsNaN(shape.StreamAt(step.At.X, step.At.Y, out _)), $"{shape.Name}: {shape.Style}, step {steps.ToList().IndexOf(step)} of {steps.Count}, {step.Level} over {shape.GroundAt(step.At.X, step.At.Y)}, {step.At.Length()} m out");
            }
        }
        // They can be waded through, except for a pool here and there below a cliff.
        Assert.True(deep.TrueForAll(d => d is > 0.1f and < 4f) && deep.Count(d => d is > 0.3f and < 1.3f) > deep.Count * 0.96, $"from {deep.Min()} to {deep.Max()}, {deep.Count(d => d is > 0.3f and < 1.3f)} of {deep.Count} are usual");
        // Hardly any island is too crowded for one.
        Assert.True(Rivers.Count(s => s.Stream.Count > 0) > Rivers.Count * 0.8, $"{Rivers.Count(s => s.Stream.Count > 0)} of {Rivers.Count}");
        Assert.All(Rivers.Where(s => s.Stream.Count == 0), s => Assert.DoesNotContain("river", s.About));
    }

    [Fact]
    public void Nothing_stands_in_a_river_or_in_a_fire_that_never_goes_out()
    {
        var burning = With(w => w.Burns, 15);
        Assert.All(burning, s => Assert.True(s.Embers!.Squares.Count > 20, $"only {s.Embers.Squares.Count}"));
        foreach (var shape in Rivers.Concat(burning))
        {
            bool Taken(Vector2 at) => !float.IsNaN(shape.StreamAt(at.X, at.Y, out _)) || shape.Scorches(at);
            Assert.All(shape.Rooted, p => Assert.False(Taken(Flat(p.Position)), $"{shape.Name}: a tree"));
            Assert.All(shape.Small(LivingTests.Real.Wild), p => Assert.False(Taken(Flat(p.Position)), $"{shape.Name}: a plant"));
            Assert.All(shape.Chests, c => Assert.False(Taken(Flat(c.At)), $"{shape.Name}: a chest"));
            Assert.False(Taken(Flat(shape.Site(SiteKind.Wind).At)));
            foreach (var plot in shape.Town?.Plots ?? [])
                Assert.False(Taken(plot.At), $"{shape.Name}: a building");
        }
    }

    [Fact]
    public void The_same_seed_is_strange_in_the_same_way()
    {
        foreach (var shape in Rivers.Take(6).Concat(With(w => w.Burns, 3)))
        {
            var again = new IslandShape(shape.Seed, shape.Radius);
            Assert.Equal(shape.Stream, again.Stream);
            Assert.Equal(shape.Vertices, again.Vertices);
            Assert.Equal(shape.Embers?.Squares.OrderBy(s => s.Key), again.Embers?.Squares.OrderBy(s => s.Key));
        }
    }

    [Fact]
    public void Snow_lies_where_a_blizzard_never_ends()
    {
        Assert.All(With(w => w.Snows, 10, [IslandTheme.Wild]), s => Assert.Equal(Biome.Mountains, s.Biome));
        Assert.All(With(w => w.Snows, 3, [IslandTheme.Ruins, IslandTheme.Graveyard]), s => Assert.Equal(IslandLook.Frosty, s.Town!.Look));
    }

    // --- What it does -----------------------------------------------------------------------------

    [Fact]
    public void A_river_wets_whoever_wades_through_it_and_can_be_drunk()
    {
        var (s, ann, island) = Visit(i => i.Wonders is { Stream: StreamKind.Water, Sky: null } && i.Stream.Count > 0);
        Put(s, ann, island, Plain(island.Shape));
        s.Run(40);
        Assert.False(ann.Weather.Wet);
        float thirsty = ann.Vitals!.Value.Water;
        ann.Drink();
        s.Run(10);
        Assert.True(ann.Vitals!.Value.Water <= thirsty);
        Put(s, ann, island, island.Shape.Stream[island.Shape.Stream.Count / 3].At);
        s.Run(40);
        Assert.True(ann.Weather.Wet);
        for (int i = 0; i < 40 && ann.Vitals!.Value.Water >= Vitals.Enough; i++)
            s.Run(300);
        Put(s, ann, island, island.Shape.Stream[island.Shape.Stream.Count / 3].At);
        thirsty = ann.Vitals!.Value.Water;
        ann.Drink();
        s.Run(30);
        Assert.True(ann.Vitals!.Value.Water > thirsty, $"{thirsty} and then {ann.Vitals.Value.Water}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lava_and_lasting_fires_burn_whoever_stands_in_them_and_no_one_beside_them(bool lava)
    {
        var (s, ann, island) = Visit(i => i.Wonders.Sky == null && (lava ? i.Wonders.Stream == StreamKind.Lava && i.Stream.Count > 0 : i.Wonders.Burns));
        var causes = new List<DeathCause>();
        ann.Hurt += (cause, _, _) => causes.Add(cause);
        Put(s, ann, island, Plain(island.Shape));
        s.Run(90);
        Assert.Empty(causes);
        Put(s, ann, island, lava ? island.Shape.Stream[island.Shape.Stream.Count / 2].At : Wildfire.MiddleOf(island.Shape.Embers!.Squares.Keys.First()));
        s.Run(60);
        Assert.Contains(DeathCause.Burnt, causes);
        // Hours later it still burns.
        if (!lava)
            Assert.All(island.Shape.Embers!.Squares.Values, b => Assert.Equal(1f, Wildfire.Burning(b, 30.0 * 3600 * 24 * 300)));
    }

    [Fact]
    public void Animals_keep_out_of_fire_and_lava()
    {
        int seen = 0;
        for (int seed = 0; seed < 60 && seen < 4; seed++)
        {
            var s = new Session(new Vector3(0f, 200f, 0f), null, LivingTests.Real, islands: true, tame: false, islandSeed: seed, themes: [IslandTheme.Wild]);
            var hot = s.Server.Islands!.All.Values.Where(i => i.Shape.Wonders is { Burns: true } or { Stream: StreamKind.Lava } && s.Server.HerdOn(i.Id)!.All.Count > 2).ToList();
            if (hot.Count == 0)
                continue;
            seen += hot.Count;
            // Somebody has to be there, or they don't move.
            var ann = s.Join("Ann");
            Put(s, ann, hot[0], Plain(hot[0].Shape));
            for (int i = 0; i < 20; i++)
            {
                s.Run(30);
                foreach (var island in hot)
                    Assert.All(s.Server.HerdOn(island.Id)!.All.Values, c => Assert.False(island.Shape.Scorches(c.Trail.At(s.Server.CurrentTick)), $"a {c.Rules.Kind} burns on {island.Shape.Name}"));
            }
        }
        Assert.True(seen >= 4);
    }

    [Fact]
    public void Air_full_of_spores_poisons_whoever_breathes_it_and_nobody_beside_it()
    {
        var (s, ann, island) = Visit(i => i.Relic is { Airs.Count: > 0 });
        var air = island.Shape.Relic!.Airs[0];
        Put(s, ann, island, new Vector2(island.Shape.Site(SiteKind.Wind).At.X + 3f, island.Shape.Site(SiteKind.Wind).At.Z));
        s.Run(60);
        Assert.Equal(0f, s.Server.VitalsOf(ann.LocalId).Poison);
        // Not inside of the stem
        Put(s, ann, island, Flat(air.At) + new Vector2(4.5f, 0f));
        s.Run(60);
        Assert.True(s.Server.VitalsOf(ann.LocalId).Poison > 0f);
    }

    [Fact]
    public void Everyone_jumps_higher_where_everything_weighs_less()
    {
        float Leap(bool light)
        {
            var (s, ann, island) = Visit(i => i.Wonders is { Sky: null, Burns: false, Stream: StreamKind.None } && i.Wonders.Light == light);
            Put(s, ann, island, Plain(island.Shape));
            s.Run(20);
            float from = s.Server.StateOf(ann.LocalId)!.Value.Position.Y, top = from;
            int t = 0;
            s.Control = _ => (0f, 0f, 0f, t++ < 3 ? Buttons.Jump : Buttons.None);
            for (int i = 0; i < 90; i++)
            {
                s.Run(1);
                top = MathF.Max(top, s.Server.StateOf(ann.LocalId)!.Value.Position.Y);
            }
            return top - from;
        }
        var (usual, high) = (Leap(false), Leap(true));
        Assert.InRange(high / usual, 2f, 3.2f);
    }

    [Fact]
    public void Hot_air_rises_above_lasting_fires_wherever_the_island_is()
    {
        var (s, _, island) = Visit(i => i.Wonders.Burns);
        var all = island.Shape.Embers!.Squares;
        var (square, blaze) = all.MaxBy(b => all.Keys.Count(o => Math.Abs(o.X - b.Key.X) < 2 && Math.Abs(o.Z - b.Key.Z) < 2));
        var middle = Wildfire.MiddleOf(square);
        for (int i = 0; i < 3; i++)
        {
            Vector3 above = island.Frame.PositionAt(s.Server.CurrentTick) + new Vector3(middle.X, blaze.Ground + 3f, middle.Y);
            Assert.True(s.Server.Frames.HotAirAt(above, s.Server.CurrentTick) > 0f);
            Assert.Equal(0f, s.Server.Frames.HotAirAt(above + new Vector3(0f, 400f, 0f), s.Server.CurrentTick));
            s.Run(300);
        }
    }

    [Fact]
    public void Rain_that_never_ends_only_falls_on_its_own_island()
    {
        var (s, ann, island) = Visit(i => i.Wonders is { Sky: SkyKind.Rain, Stream: StreamKind.None, Burns: false });
        Put(s, ann, island, Plain(island.Shape));
        s.Run(60);
        Assert.True(ann.Weather.Wet);
        // The sky over the land is clear all along.
        (s, ann, island) = Visit(i => i.Wonders == default);
        Put(s, ann, island, Plain(island.Shape));
        s.Run(60);
        Assert.False(ann.Weather.Wet);
    }

    [Theory]
    [InlineData(SkyKind.Storm, StrikeKind.Lightning)]
    [InlineData(SkyKind.Eruption, StrikeKind.Rock)]
    public void The_sky_strikes_on_islands_with_a_storm_of_their_own_and_nowhere_else(SkyKind sky, StrikeKind kind)
    {
        var (s, ann, island) = Visit(i => i.Wonders.Sky == sky && i.Wonders.Stream == StreamKind.None);
        var seen = new List<(StrikeKind Kind, ushort Island, Vector3 At)>();
        ann.Strike += (k, on, at, _) => seen.Add((k, on, at));
        Put(s, ann, island, Plain(island.Shape));
        for (int i = 0; i < 120 && seen.Count < 3; i++)
            s.Run(30);
        Assert.True(seen.Count >= 3, $"only {seen.Count}");
        Assert.All(seen, strike =>
        {
            Assert.Equal((kind, island.Id), (strike.Kind, strike.Island));
            Assert.Equal(island.Shape.GroundAt(strike.At.X, strike.At.Z), strike.At.Y, 0.1f);
        });
        // On an island without one it stays calm.
        (s, ann, island) = Visit(i => i.Wonders == default);
        ann.Strike += (_, _, _, _) => Assert.Fail("struck under a clear sky");
        Put(s, ann, island, Plain(island.Shape));
        s.Run(30 * 60);
    }

    [Fact]
    public void Lightning_lights_the_ground_of_an_island_and_everyone_near_knows_of_it()
    {
        var (s, ann, island) = Visit(i => i.Wonders == default && i.Biome is Biome.Meadow or Biome.Forest);
        var at = Plain(island.Shape);
        Put(s, ann, island, at);
        s.Run(30 * 20);
        s.Server.AimAboard(StrikeKind.Lightning, island.Id, at.X + 6f, at.Y);
        var place = Assert.Single(s.Server.Strikes).At;
        s.Run(100);
        var fire = s.Server.Frames.StruckOn(island.Id)!;
        Assert.InRange(fire.Squares.Count, 1, 9);
        Assert.Equal(fire.Squares.OrderBy(q => q.Key), ann.Frames.StruckOn(island.Id)!.Squares.OrderBy(q => q.Key));
        Assert.Equal(0, s.Server.BurningSquares);
        foreach (var side in new[] { s.Server.Frames, ann.Frames })
            Assert.True(side.HotAirAt(island.Frame.PositionAt(s.Server.CurrentTick) + place + new Vector3(0f, 3f, 0f), s.Server.CurrentTick) > 0f);
        // Whoever stands in it burns, until it is out.
        var causes = new List<DeathCause>();
        ann.Hurt += (cause, _, _) => causes.Add(cause);
        Put(s, ann, island, new Vector2(place.X, place.Z));
        s.Run(60);
        Assert.Contains(DeathCause.Burnt, causes);
        s.Run(15 * 30);
        Assert.All(fire.Squares.Values, b => Assert.Equal(0f, Wildfire.Burning(b, s.Server.CurrentTick)));
    }

    [Fact]
    public void Whoever_is_struck_on_a_moving_island_is_hurt_where_they_stand()
    {
        var (s, ann, island) = Visit(i => i.Wonders == default);
        var at = Plain(island.Shape);
        Put(s, ann, island, at);
        // New arrivals are left in peace for a while.
        s.Run(30 * 20);
        var causes = new List<DeathCause>();
        ann.Hurt += (cause, _, _) => causes.Add(cause);
        var here = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Server.AimAboard(StrikeKind.Rock, island.Id, here.X + 1f, here.Z);
        s.Run(100);
        Assert.Equal([DeathCause.Rock], causes);
        s.Server.AimAboard(StrikeKind.Rock, island.Id, here.X + 14f, here.Z);
        s.Run(100);
        Assert.Single(causes);
    }
}
