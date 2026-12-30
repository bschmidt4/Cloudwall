using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Mood = Cloudwall.Server.WorldCreatures.Mood;
using Person = Cloudwall.Server.WorldCreatures.Person;

namespace Cloudwall.Tests;

/// <summary>Those ways of people that came last: games, crowds and bandits who aren't like all others.</summary>
public sealed class CrowdTests
{
    private static Colony Among(IslandFolk folk, Func<Colony, bool>? fits = null)
    {
        foreach (var theme in Enum.GetValues<IslandTheme>().Where(t => t != IslandTheme.Lone && Town.FolkIn(t).Any(f => f.Folk == folk)))
            foreach (var shape in Shapes(theme, 60, Near, folk).Where(s => s.Town!.Event == IslandEvent.None && s.Customs.Odd.Count == 0).Take(3))
                if (new Colony(shape) is var all && all.Villagers.Count >= 4 && (fits == null || fits(all)))
                    return all;
        throw new InvalidOperationException($"no island of {folk} people");
    }

    private static List<(uint Id, TradeResult What, int Amount)> Heard(Colony all)
    {
        var told = new List<(uint, TradeResult, int)>();
        all.Herd.Tells += (_, id, what, amount) => told.Add((id, what, amount));
        return told;
    }

    private static WorldCreatures.Party First(Colony all) => all.Herd.Parties[0];

    [Fact]
    public void They_kneel_before_a_stranger_and_walk_behind_them()
    {
        var all = Among(IslandFolk.Adoring);
        var told = Heard(all);
        var at = First(all).Open;
        all.Put(1, at);
        Assert.True(all.Until(() => all.Villagers.Count(v => v.Trail.Latest.Stance == Stance.Kneels) >= all.Villagers.Count * 0.6f, 1800), "too few kneel");
        Assert.Equal([(1u, TradeResult.Revered, 0)], told);
        // They are never far behind, wherever someone goes.
        var goal = at + new Vector2(0f, 14f);
        for (int i = 1; i <= 24 && !float.IsNaN(all.Shape.GroundAt(goal.X, goal.Y)); i++)
            all.Run(15, () => all.Put(1, at + (goal - at) * MathF.Min(1f, i / 24f), pace: 1.2f));
        all.Run(300, () => all.Put(1, goal));
        Assert.True(all.Villagers.Count(v => Vector2.Distance(all.At(v), goal) < 13f) >= all.Villagers.Count * 0.6f, "they stayed behind");
        Assert.Single(told);
    }

    [Fact]
    public void Those_who_hide_are_found_one_by_one()
    {
        var all = Among(IslandFolk.Hiding);
        var told = Heard(all);
        all.Put(1, all.Middle);
        all.Run(30);
        var (_, what, many) = Assert.Single(told);
        Assert.Equal(TradeResult.HideBegins, what);
        Assert.InRange(many, 3, 6);
        all.Run(20 * SimConfig.TickRate + 30);
        var hidden = all.Villagers.Where(v => v.Trail.Latest.Stance == Stance.Sits).ToList();
        Assert.Equal(many, hidden.Count);
        Assert.True(hidden.Average(h => Vector2.Distance(all.At(h), all.Middle)) > 6f, "they hide too close");
        foreach (var one in hidden)
        {
            all.Put(1, all.At(one) + new Vector2(1f, 0f));
            all.Run(10);
        }
        Assert.Equal(many - 1, told.Count(t => t.What == TradeResult.Found));
        Assert.Equal(TradeResult.FoundAll, told[^1].What);
        // Not again at once
        all.Put(1, all.Middle);
        all.Run(300);
        Assert.Equal(many + 1, told.Count);
    }

    [Theory]
    [InlineData(7.4f, TradeResult.RaceWon)]
    [InlineData(4.5f, TradeResult.RaceLost)]
    public void Whoever_is_faster_wins_the_race(float pace, TradeResult result)
    {
        var all = Among(IslandFolk.Racing, a => Vector2.Distance(First(a).Track.From, First(a).Track.To) > 18f);
        var told = Heard(all);
        var (from, to) = First(all).Track;
        var at = from + Vector2.Normalize(to - from) * 1.5f;
        all.Put(1, at);
        Assert.True(all.Until(() => told.Count == 1, 1800), "nobody wants to race");
        Assert.Equal(TradeResult.RaceBegins, told[0].What);
        all.Run((int)(First(all).RaceAt - all.Tick));
        all.Until(() => told.Count == 2, 900, () =>
        {
            at += Vector2.Normalize(to - at) * MathF.Min(Vector2.Distance(at, to), pace * SimConfig.TickDelta);
            all.Put(1, at, pace: pace);
        });
        Assert.Equal(result, told[1].What);
        // Leaving early doesn't count.
        all.Put(1, from);
        Assert.True(all.Until(() => told.Count == 3, 3600));
        all.Put(1, from + Vector2.Normalize(to - from) * 7f);
        all.Run(10);
        Assert.Equal(TradeResult.TooEarly, told[3].What);
    }

    [Fact]
    public void Whoever_creeps_must_not_move_while_one_looks()
    {
        foreach (bool careful in new[] { false, true })
        {
            var all = Among(IslandFolk.Stalling);
            var told = Heard(all);
            var party = First(all);
            var caller = all.Villagers[0];
            all.Run(900);
            var at = party.Open + Enumerable.Range(0, 24).Select(i => new Vector2(MathF.Cos(i * 0.26f), MathF.Sin(i * 0.26f)) * 13f).First(p => !float.IsNaN(all.Shape.GroundAt(party.Open.X + p.X, party.Open.Y + p.Y)));
            all.Put(1, at);
            all.Run(10);
            Assert.True(all.Until(() => told.Count > 0, 5400, () =>
            {
                bool goes = !careful || !party.Looks;
                // Whoever is quick and lucky could be there before anyone turns around. At this pace nobody is.
                float pace = careful ? 1.3f : 0.4f;
                if (goes)
                    at += Vector2.Normalize(all.At(caller) - at) * pace * SimConfig.TickDelta;
                // How fast it looks is what counts, so that slow steps are still seen.
                all.Put(1, at, pace: goes ? 1.3f : 0f);
            }));
            Assert.Equal(careful ? TradeResult.CreptUp : TradeResult.SeenMoving, told[0].What);
        }
    }

    [Fact]
    public void They_do_what_a_stranger_does()
    {
        var all = Among(IslandFolk.Mimicking);
        var at = First(all).Open;
        all.Put(1, at, at + new Vector2(5f, 0f));
        all.Run(300);
        var near = all.Villagers.Where(v => Vector2.Distance(all.At(v), at) is > 2f and < 12f).ToDictionary(v => v, v => all.At(v));
        Assert.NotEmpty(near);
        for (int i = 0; i < 60; i++)
            all.Run(1, () => all.Put(1, at += new Vector2(0f, 2f * SimConfig.TickDelta), at + new Vector2(0f, 9f), pace: 2f));
        all.Run(60, () => all.Put(1, at, at + new Vector2(0f, 9f)));
        Assert.Contains(near, n => Vector2.Distance(all.At(n.Key) - n.Value, new Vector2(0f, 4f)) < 1.2f);
        Assert.Contains(near, n => MathF.Abs(MathF.IEEERemainder(n.Key.Trail.Latest.Facing - Leg.FacingTo(default, new Vector2(0f, 1f)), MathF.Tau)) < 0.3f);
    }

    [Fact]
    public void They_march_in_rows_and_halt_together()
    {
        var all = Among(IslandFolk.Marching);
        all.Run(900);
        int halted = 0, walked = 0;
        all.Run(1500, () =>
        {
            if (all.Tick % 15 != 0)
                return;
            int still = all.Villagers.Count(v => v.Trail.Latest.Over(all.Tick));
            if (still >= all.Villagers.Count - 1)
                halted++;
            else if (still <= all.Villagers.Count / 2)
                walked++;
        });
        Assert.True(halted > 5 && walked > 30, $"halted {halted}, walked {walked}");
    }

    [Fact]
    public void Those_who_whisper_stop_until_they_forget_that_someone_is_there()
    {
        var all = Among(IslandFolk.Gossiping);
        var told = Heard(all);
        all.Run(600);
        var one = all.Villagers[1];
        var at = all.At(one) + new Vector2(3f, 0f);
        all.Run(60, () => all.Put(1, at, pace: 1f));
        Assert.InRange(MathF.Abs(MathF.IEEERemainder(one.Trail.Latest.Facing - Leg.FacingTo(all.At(one), at), MathF.Tau)), 0f, 0.4f);
        Assert.Empty(told);
        Assert.True(all.Until(() => told.Count == 1, 2400, () => all.Put(1, at)), "they never forget");
        Assert.Equal(TradeResult.Overheard, told[0].What);
    }

    [Fact]
    public void Someone_between_them_ends_a_quarrel()
    {
        var all = Among(IslandFolk.Quarreling);
        var told = Heard(all);
        all.Run(1200);
        var open = First(all).Open;
        // Each half keeps to its side.
        Assert.True(all.Villagers.Where((v, i) => (all.At(v).X - open.X) * (i % 2 == 0 ? 1f : -1f) > -0.5f).Count() >= all.Villagers.Count - 1);
        all.Put(1, open);
        all.Run(60);
        all.Put(1, open + new Vector2(6f, 0f));
        all.Run(10);
        all.Put(1, open);
        all.Run(200);
        Assert.Empty(told);
        all.Run(120);
        Assert.Equal([(1u, TradeResult.Reconciled, 0)], told);
        all.Run(600);
        Assert.Contains(all.Villagers, v => v.Trail.Latest.Stance == Stance.Dances);
    }

    [Fact]
    public void They_sit_around_whoever_tells_a_story()
    {
        var all = Among(IslandFolk.Telling);
        var told = Heard(all);
        all.Run(900);
        Assert.True(all.Villagers.Count(v => v.Trail.Latest.Stance == Stance.Sits) >= all.Villagers.Count - 2);
        var at = First(all).Open + new Vector2(3f, 1f);
        all.Put(1, at);
        all.Run(600);
        // Whoever walks about hears nothing.
        all.Run(10, () => all.Put(1, at, pace: 2f));
        all.Put(1, at);
        all.Run(600);
        Assert.Empty(told);
        all.Run(200);
        Assert.Equal([(1u, TradeResult.Listened, 0)], told);
    }

    [Fact]
    public void Some_walk_backwards()
    {
        var all = Among(IslandFolk.Backward);
        int back = 0, ahead = 0;
        all.Run(900, () =>
        {
            foreach (var leg in all.Villagers.Select(v => v.Trail.Latest).Where(l => l.Speed > 0f))
                if (MathF.Abs(MathF.IEEERemainder(leg.Facing - Leg.FacingTo(leg.From, leg.To), MathF.Tau)) > 3f)
                    back++;
                else
                    ahead++;
        });
        Assert.True(back > 0);
        Assert.Equal(0, ahead);
    }

    [Fact]
    public void The_hungry_crowd_around_whoever_has_something_to_eat()
    {
        var all = Among(IslandFolk.Begging);
        int eaten = 0;
        all.Herd.Feeds = _ => ++eaten > 0;
        var at = First(all).Open;
        all.Put(1, at);
        all.Run(600);
        Assert.Equal(0, eaten);
        all.People[1] = all.People[1] with { Offers = LivingTests.Real.Items.First(i => i.Food > 0) };
        all.Run(1200);
        Assert.True(eaten >= 2, $"{eaten} eaten");
        Assert.True(all.Villagers.Count(v => Vector2.Distance(all.At(v), at) < 5f) >= 3);
        // They are full at some point.
        all.Run(6000);
        Assert.Equal(12, eaten);
    }

    [Fact]
    public void Some_only_pretend_to_be_friendly()
    {
        var all = Among(IslandFolk.Treacherous);
        var told = Heard(all);
        all.Put(1, First(all).Open);
        all.Run(1500);
        Assert.Empty(told);
        Assert.Empty(all.Herd.Bands);
        all.Herd.Traitors = [.. Enumerable.Repeat(LivingTests.Real.Bandits!.Bandit, 3)];
        int before = all.Villagers.Count;
        all.Run(600);
        // They wait until someone feels safe.
        Assert.Empty(told);
        all.Run(330);
        Assert.Equal([(1u, TradeResult.Betrayed, 0)], told);
        var band = Assert.Single(all.Herd.Bands);
        Assert.Equal((3, before - 3), (band.Members.Count, all.Villagers.Count));
        Assert.All(band.Members, m => Assert.Equal(Mood.Hunting, m.Mood));
        all.Run(300);
        Assert.Contains(band.Members, m => Vector2.Distance(all.At(m), First(all).Open) < 5f);
    }

    // --- Bandits --------------------------------------------------------------------------------

    private static (Colony All, WorldCreatures.Band Band) Gang(IslandFolk folk)
    {
        var theme = Enum.GetValues<IslandTheme>().First(t => t != IslandTheme.Lone && Town.FolkIn(t).Any(f => f.Folk == folk));
        var all = new Colony(Shapes(theme, 1, Near, folk).First(), inhabited: false);
        var (middle, radius) = all.Shape.Town!.Squares[0];
        var band = all.Herd.Gather(WorldCreatures.BandKind.Garrison, middle, 0f, [.. Enumerable.Repeat(LivingTests.Real.Bandits!.Bandit, 4)], all.Tick, size: (int)Math.Clamp(radius, 6f, 14f), now: true);
        (band.Cowards, band.Greedy) = (folk == IslandFolk.Cowardly, folk == IslandFolk.Greedy);
        if (folk == IslandFolk.Lurking)
            all.Herd.Conceal(band, all.Shape.Town, all.Tick);
        return (all, band);
    }

    [Fact]
    public void Cowards_run_when_one_of_them_falls()
    {
        var (all, band) = Gang(IslandFolk.Cowardly);
        all.Put(1, all.At(band.Members[0]) + new Vector2(2f, 0f));
        all.Run(90);
        Assert.Contains(band.Members, m => m.Mood == Mood.Hunting);
        all.Herd.Hurt(band.Members[0], 1000, all.Tick);
        Assert.Equal(3, band.Members.Count);
        Assert.All(band.Members, m => Assert.Equal(Mood.Fleeing, m.Mood));
    }

    [Fact]
    public void Those_who_hide_jump_out_all_at_once()
    {
        var (all, band) = Gang(IslandFolk.Lurking);
        var one = band.Members[0];
        var far = one.Home + Enumerable.Range(0, 48).Select(i => new Vector2(MathF.Cos(i * 0.26f), MathF.Sin(i * 0.26f)) * 9.5f).First(o => band.Members.All(m => Vector2.Distance(m.Home, one.Home + o) > 7.5f));
        all.Put(1, far);
        all.Run(300);
        Assert.All(band.Members, m => Assert.Equal((Mood.Calm, Stance.Sits), (m.Mood, m.Trail.Latest.Stance)));
        all.Put(1, one.Home + new Vector2(3f, 0f));
        all.Run(10);
        Assert.All(band.Members, m => Assert.Equal(Mood.Hunting, m.Mood));
    }

    [Theory]
    [InlineData(15)]
    [InlineData(0)]
    public void Whoever_pays_is_left_alone(int coins)
    {
        var (all, band) = Gang(IslandFolk.Greedy);
        int asked = 0;
        all.Herd.Demands = _ => asked++;
        all.Herd.Charges = _ => coins;
        var at = band.Members[0].Home + new Vector2(3f, 0f);
        all.Put(1, at);
        Assert.True(all.Until(() => asked == 1, 900), "nobody wants anything");
        Assert.All(band.Members, m => Assert.Equal(Mood.Calm, m.Mood));
        all.Run(400);
        Assert.Equal(coins == 0, band.Members.Any(m => m.Mood == Mood.Hunting));
        Assert.Equal(1, asked);
        if (coins == 0)
            return;
        // Until they are attacked
        all.Herd.Provoke(band.Members[0], all.People[1], false, all.Tick);
        all.Run(10);
        Assert.Contains(band.Members, m => m.Mood == Mood.Hunting);
    }
}

/// <summary>What people do at night and in their breaks, and those who aren't like the others.</summary>
public sealed class CustomTests
{
    private static Colony With(Func<Customs, bool> fits) =>
        Shapes(IslandTheme.Village, 3000, Near, IslandFolk.Friendly).Where(s => fits(s.Customs) && s.Town!.Event == IslandEvent.None).Select(s => new Colony(s)).First(a => a.Villagers.Count >= 4);

    [Fact]
    public void All_customs_come_up_but_not_on_islands_from_before_nor_where_nobody_has_any()
    {
        var all = Enumerable.Range(1, 3000).Select(s => Customs.Of((uint)s)).ToList();
        Assert.Equal(36, all.Select(c => (c.Night, c.Break)).Distinct().Count());
        Assert.Equal(Enum.GetValues<Oddity>().Length, all.SelectMany(c => c.Odd).Distinct().Count());
        Assert.All(all, c => Assert.Equal(c.Odd.Count, c.Odd.Distinct().Count()));
        // Every choice of up to three out of ten
        Assert.Equal(176, all.Select(c => string.Join(' ', c.Odd.Order())).Distinct().Count());
        for (uint seed = 1; seed < 60; seed++)
        {
            Assert.Same(Customs.Usual, new IslandShape(seed, 90.25f).Customs);
            var shape = new IslandShape(seed, Near);
            Assert.Equal(shape.Town is { } town && Folks.HasCustoms(town.Folk), !ReferenceEquals(shape.Customs, Customs.Usual));
        }
    }

    [Theory]
    [InlineData(NightCustom.Asleep, Stance.Sleeps)]
    [InlineData(NightCustom.Fireside, Stance.Sits)]
    [InlineData(NightCustom.Vigil, Stance.Kneels)]
    [InlineData(NightCustom.Dancing, Stance.Dances)]
    public void At_night_all_do_what_is_usual_there(NightCustom night, Stance stance)
    {
        var all = With(c => c.Night == night);
        all.Put(1, all.Middle);
        all.Run(300);
        int Do() => all.Villagers.Count(v => v.Trail.Latest.Stance == stance);
        Assert.True(Do() <= all.Villagers.Count / 3);
        all.Night = true;
        int most = 0;
        all.Run(1200, () => most = Math.Max(most, Do()));
        Assert.True(most >= all.Villagers.Count * 0.6f, $"{most} of {all.Villagers.Count}");
        all.Night = false;
        all.Run(300);
        Assert.True(Do() <= all.Villagers.Count / 3);
    }

    [Fact]
    public void Someone_who_runs_past_wakes_those_who_sleep()
    {
        var all = With(c => c.Night == NightCustom.Asleep);
        all.Night = true;
        all.Run(900);
        var one = all.Villagers.First(v => v.Trail.Latest.Stance == Stance.Sleeps);
        var at = all.At(one) + new Vector2(2f, 0f);
        all.Run(60, () => all.Put(1, at, pace: 3f));
        Assert.Equal(Stance.Sleeps, one.Trail.Latest.Stance);
        all.Run(10, () => all.Put(1, at, pace: 7f));
        Assert.Equal(Stance.Free, one.Trail.Latest.Stance);
        all.Run(300, () => all.Put(1, at));
        Assert.Equal(Stance.Sleeps, one.Trail.Latest.Stance);
    }

    [Theory]
    [InlineData(BreakCustom.Meal, Stance.Sits)]
    [InlineData(BreakCustom.Nap, Stance.Sleeps)]
    [InlineData(BreakCustom.Prayer, Stance.Kneels)]
    [InlineData(BreakCustom.Dance, Stance.Dances)]
    public void They_have_a_break_now_and_then(BreakCustom pause, Stance stance)
    {
        var all = With(c => c.Break == pause);
        while (!WorldCreatures.Pauses(all.Tick + 100))
            all.Tick += 60;
        all.Run(90);
        int most = 0;
        all.Run(1300, () => most = Math.Max(most, all.Villagers.Count(v => v.Trail.Latest.Stance == stance)));
        Assert.True(most >= all.Villagers.Count * 0.6f, $"{most} of {all.Villagers.Count}");
        all.Run(600);
        Assert.False(WorldCreatures.Pauses(all.Tick));
        Assert.True(all.Villagers.Count(v => v.Trail.Latest.Stance == stance) <= all.Villagers.Count / 3);
    }

    [Fact]
    public void Everyone_who_is_odd_is_odd_in_their_own_way()
    {
        foreach (var odd in Enum.GetValues<Oddity>())
        {
            var all = Shapes(IslandTheme.Village, 3000, Near, IslandFolk.Friendly).Where(s => s.Customs.Odd.Contains(odd)).Select(s => new Colony(s)).First(a => a.Villagers.Any(v => v.Odd == odd));
            Assert.True(all.Villagers.Count(v => v.Odd != null) <= all.Villagers.Count / 3);
            var one = all.Villagers.First(v => v.Odd == odd && (odd != Oddity.Inseparable || v.Friend != null));
            var start = all.At(one);
            var stances = new HashSet<Stance>();
            float walked = 0f;
            all.Run(1800, () => { stances.Add(one.Trail.Latest.Stance); walked += one.Trail.Latest.Speed * SimConfig.TickDelta; });
            switch (odd)
            {
                case Oddity.Sleeper: Assert.Contains(Stance.Sleeps, stances); break;
                case Oddity.Dancer or Oddity.Speaker: Assert.Contains(Stance.Dances, stances); break;
                case Oddity.Pious: Assert.Contains(Stance.Kneels, stances); break;
                case Oddity.Runner: Assert.True(walked > 60f, $"ran {walked:F0} m"); break;
                case Oddity.Gazer: Assert.True(Vector2.Distance(all.At(one), all.Middle) > Vector2.Distance(start, all.Middle), "didn't go to the edge"); break;
                case Oddity.Inseparable: Assert.InRange(Vector2.Distance(all.At(one), all.At(one.Friend!)), 0f, 4f); break;
                case Oddity.Shadow or Oddity.Timid or Oddity.Pickpocket:
                    int picked = 0;
                    all.Herd.Picks = (_, _) => ++picked;
                    // Where no house is in between
                    var here = all.At(one);
                    all.Put(1, Enumerable.Range(0, 80).Select(i => here + new Vector2(MathF.Cos(i * 0.39f), MathF.Sin(i * 0.39f)) * (6f - i / 16 * 0.7f))
                        .First(p => Enumerable.Range(1, 12).All(k => Vector2.Lerp(here, p, k / 12f) is var way && !all.Shape.CoversAt(way, all.Shape.GroundAt(way.X, way.Y), 0.5f))));
                    var at = all.People[1].Flat;
                    float least = float.MaxValue, most = 0f;
                    all.Run(900, () => (least, most) = (MathF.Min(least, Vector2.Distance(all.At(one), at)), MathF.Max(most, Vector2.Distance(all.At(one), at))));
                    if (odd == Oddity.Shadow)
                        Assert.True(least < 4f, $"{least:F1} m away");
                    else if (odd == Oddity.Timid)
                        Assert.True(most > 9f, $"only {most:F1} m away");
                    else
                        Assert.Equal(1, picked);
                    break;
            }
        }
    }
}
