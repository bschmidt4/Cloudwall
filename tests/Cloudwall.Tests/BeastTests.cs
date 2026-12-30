using System.Numerics;
using Cloudwall.Game.Client;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Animals that attack people.</summary>
public sealed class BeastTests(ITestOutputHelper output)
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly LandMap Land = GatherTests.Land;
    internal static Vector3 Field => CombatTests.Field;
    private static CreatureRules Rules(CreatureKind kind) => Data.Animals!.Kinds.Single(k => k.Kind == kind);

    [Fact]
    public void Opening_a_glider_for_a_moment_does_not_call_off_a_hunt()
    {
        var a = new Arena(CreatureKind.Wolf, 6f, 2);
        a.Ann.GiveItem(Data.Find("glider")!.Index, 1);
        a.Run(300, a.Stand, () => a.Beast.Mood == WorldCreatures.Mood.Hunting);
        Assert.Equal(WorldCreatures.Mood.Hunting, a.Beast.Mood);
        a.S.Server.MoveTo(a.Ann.LocalId, a.Ann.Predicted.Position + new Vector3(0f, 4f, 0f));
        bool flew = false;
        int t = 0;
        a.Run(40, _ => (0f, 0f, 0f, t++ is 4 or 14 ? Buttons.Jump : Buttons.None), () =>
        {
            flew |= a.Ann.Predicted.Gliding;
            Assert.NotEqual(WorldCreatures.Mood.Calm, a.Beast.Mood);
            return false;
        });
        Assert.True(flew);
    }

    [Fact]
    public void Animals_ignore_whoever_glides_past()
    {
        var a = new Arena(CreatureKind.Wolf, 40f);
        a.Ann.GiveItem(Data.Find("glider")!.Index, 1);
        a.S.Run(5);
        var over = a.Beast.Trail.At(a.S.Server.CurrentTick);
        a.S.Server.MoveTo(a.Ann.LocalId, new Vector3(over.X, a.Ann.Predicted.Position.Y + 14f, over.Y + 20f));
        int t = 0;
        a.Run(150, _ => (0f, 0f, 0f, t++ == 5 ? Buttons.Jump : Buttons.None), () =>
        {
            if (a.Ann.Predicted.Gliding)
                Assert.Equal(WorldCreatures.Mood.Calm, a.Beast.Mood);
            return false;
        });
    }

    private sealed class Arena
    {
        public readonly Session S;
        public readonly ClientSession Ann;
        public readonly List<WorldCreatures.Creature> Beasts = [];
        public readonly List<DeathCause> Deaths = [];
        public float Least = 100f;
        public WorldCreatures.Creature Beast => Beasts[0];
        public WorldCreatures Creatures => S.Server.Creatures!;
        public bool Alive(WorldCreatures.Creature c) => Creatures.All.ContainsKey(c.Id);
        public float Distance => Vector2.Distance(Beast.Trail.At(S.Server.CurrentTick), new(Ann.Predicted.Position.X, Ann.Predicted.Position.Z));

        /// <param name="away">How far from them it begins.</param>
        public Arena(CreatureKind kind, float away, int count = 1, int delay = 1, string? weapon = "stone_spear", GameData? data = null)
        {
            data ??= Data;
            S = new Session(Field, data: data, delay: delay, caves: kind == CreatureKind.Crawler);
            Ann = S.Join("Ann");
            if (weapon != null)
                Ann.GiveItem(Data.Find(weapon)!.Index, 1);
            uint cave = 0;
            Vector2 at = new(Field.X, Field.Z - away);
            if (kind == CreatureKind.Crawler)
            {
                // The middle of a stretch of tunnel
                var mouth = S.Map.Cellars.First(c => c.Natural);
                cave = mouth.Id;
                var dug = S.Map.DugFrom(cave);
                var cell = dug.First(c => !c.IsStairs && dug.Contains(c.Next(3)) && !c.Next(3).IsStairs);
                Vector3 one = Tunnels.MiddleOf(mouth, cell), two = Tunnels.MiddleOf(mouth, cell.Next(3));
                at = new Vector2(one.X, one.Z);
                S.Run(5);
                S.Server.MoveTo(Ann.LocalId, two with { Y = S.Map.FloorOf(cave) + 0.05f });
            }
            S.Run(20);
            Ann.Died += (cause, _) => Deaths.Add(cause);
            var rules = data.Animals!.Kinds.Single(k => k.Kind == kind);
            for (int i = 0; i < count; i++)
                Beasts.Add(Creatures.Add(rules, at + new Vector2(i * 1.5f, 0f), S.Server.CurrentTick, cave: cave));
        }

        public void Run(int ticks, Func<ClientSession, (float, float, float, Buttons)> play, Func<bool>? until = null)
        {
            S.Control = play;
            for (int i = 0; i < ticks && until?.Invoke() != true; i++)
            {
                S.Run(1);
                Least = MathF.Min(Least, Ann.Vitals?.Health ?? 100f);
            }
        }

        public (float, float, float, Buttons) Stand(ClientSession _) => default;

        public (float, float, float, Buttons) Facing(Buttons buttons)
        {
            var at = Beast.Trail.At(S.Server.CurrentTick);
            var me = Ann.Predicted.Position;
            return (0f, 0f, MathF.Atan2(me.X - at.X, me.Z - at.Y), buttons);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_blast_hurts_animals_even_if_whoever_lit_it_was_gone_in_between(bool leaves)
    {
        var a = new Arena(CreatureKind.Bear, 12f, weapon: null);
        Cloudwall.Shared.Net.ClientSession bob = a.S.Join("Bob"), ann = a.Ann;
        ann.GiveItem(Data.Find("powder_charge")!.Index, 1);
        a.S.Run(5);
        ann.SetCharge(0, Field + new Vector3(0f, 0.8f, -1f));
        a.S.Run(5);
        a.S.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0f, 30f));
        a.S.Server.MoveTo(bob.LocalId, Field + new Vector3(4f, 0f, 30f));
        if (leaves)
        {
            a.S.Clients.Remove(ann);
            a.S.Net.ServerEnd.Disconnect(0, "");
        }
        a.S.Run(7 * SimConfig.TickRate + 10);
        var bear = a.Creatures.Add(a.Beast.Rules, new Vector2(Field.X, Field.Z - 1f), a.S.Server.CurrentTick);
        a.S.Run(SimConfig.TickRate);
        Assert.True(!a.Alive(bear) || bear.Health < bear.Rules.Health);
    }

    [Theory]
    [InlineData(CreatureKind.Boar, 6f, 1, 1)]
    [InlineData(CreatureKind.Wolf, 7f, 2, 1)]
    [InlineData(CreatureKind.Bear, 7f, 1, 1)]
    [InlineData(CreatureKind.Scorpion, 5f, 1, 1)]
    [InlineData(CreatureKind.Crawler, 0f, 1, 1)]
    [InlineData(CreatureKind.Boar, 6f, 1, 4)]
    [InlineData(CreatureKind.Wolf, 7f, 2, 4)]
    [InlineData(CreatureKind.Bear, 7f, 1, 4)]
    [InlineData(CreatureKind.Scorpion, 5f, 1, 4)]
    [InlineData(CreatureKind.Toad, 6f, 1, 4)]
    [InlineData(CreatureKind.Lizard, 7f, 1, 4)]
    [InlineData(CreatureKind.Crawler, 0f, 1, 4)]
    [InlineData(CreatureKind.Mimic, 3f, 1, 1)]
    [InlineData(CreatureKind.Mimic, 3f, 1, 4)]
    [InlineData(CreatureKind.Snapper, 3f, 1, 1)]
    [InlineData(CreatureKind.Snapper, 3f, 1, 4)]
    public void Someone_careful_with_a_spear_beats_it(CreatureKind kind, float away, int count, int delay)
    {
        int won = 0;
        var how = new List<string>();
        for (int round = 0; round < 5; round++)
        {
            var a = new Arena(kind, away, count, delay);
            var fighter = new BeastFighter(a.Ann);
            int ticks = 0;
            a.Run(30 * 120, _ => { ticks++; return fighter.Decide(a.S.Now); }, () => a.Deaths.Count > 0 || !a.Alive(a.Beast) && a.Beasts.Count(a.Alive) <= 1);
            bool good = a.Deaths.Count == 0 && a.Beasts.Count(a.Alive) <= count - 1;
            won += good ? 1 : 0;
            how.Add($"{(good ? "won" : "lost")} after {ticks / 30} s with {a.Least:0} health, {string.Join("+", a.Beasts.Select(b => $"{b.Health} {b.Mood}"))}");
        }
        Assert.True(won >= 4, string.Join("\n", how));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", how));
    }

    [Theory]
    [InlineData(CreatureKind.Boar, 6f, 1, DeathCause.Boar)]
    [InlineData(CreatureKind.Wolf, 7f, 3, DeathCause.Wolf)]
    [InlineData(CreatureKind.Bear, 7f, 1, DeathCause.Bear)]
    [InlineData(CreatureKind.Scorpion, 5f, 1, DeathCause.Scorpion)]
    [InlineData(CreatureKind.Toad, 5f, 1, DeathCause.Toad)]
    [InlineData(CreatureKind.Lizard, 6f, 1, DeathCause.Lizard)]
    [InlineData(CreatureKind.Crawler, 2f, 1, DeathCause.Crawler)]
    [InlineData(CreatureKind.Mimic, 3f, 1, DeathCause.Mimic)]
    [InlineData(CreatureKind.Snapper, 3f, 1, DeathCause.Mimic)]
    public void Someone_careless_dies(CreatureKind kind, float away, int count, DeathCause cause)
    {
        var a = new Arena(kind, away, count);
        if (kind == CreatureKind.Crawler)
            a.S.Server.MoveTo(a.Ann.LocalId, a.Creatures.PositionOf(a.Beast, a.S.Server.CurrentTick) with { Y = a.S.Map.FloorOf(a.Beast.Cave) + 0.05f });
        a.Run(30 * 60, a.Stand, () => a.Deaths.Count > 0);
        Assert.Contains(Assert.Single(a.Deaths), new[] { cause, DeathCause.Poison });
    }

    [Fact]
    public void Whoever_goes_away_when_warned_is_left_alone_but_not_whoever_stays()
    {
        foreach (bool leaves in new[] { true, false })
        {
            var a = new Arena(CreatureKind.Bear, 7f);
            a.Run(600, _ => a.Beast.Mood == WorldCreatures.Mood.Calm ? default : leaves ? (0f, -1f, a.Facing(Buttons.None).Item3, Buttons.None) : a.Facing(Buttons.None),
                () => a.Beast.Mood == WorldCreatures.Mood.Hunting);
            // It may have wandered after them, and be warning them again just now.
            if (leaves && a.Beast.Mood == WorldCreatures.Mood.Warning)
                a.Run(300, _ => (0f, -1f, a.Facing(Buttons.None).Item3, Buttons.None), () => a.Beast.Mood != WorldCreatures.Mood.Warning);
            Assert.True(a.Beast.Mood == (leaves ? WorldCreatures.Mood.Calm : WorldCreatures.Mood.Hunting), $"{leaves} {a.Beast.Mood} {a.Distance} {a.Ann.Predicted.Position - Field} {a.Beast.Trail.Latest}");
            Assert.Equal(100f, a.Least);
        }
    }

    [Fact]
    public void Nobody_is_noticed_from_far_away_by_day()
    {
        var a = new Arena(CreatureKind.Boar, 20f);
        a.Beast.Home = a.Beast.Home with { Y = a.Beast.Home.Y - 25f };
        bool noticed = false;
        a.Run(600, _ => { noticed |= a.Distance > 8f && a.Beast.Mood != WorldCreatures.Mood.Calm; return default; });
        Assert.False(noticed);
    }

    [Fact]
    public void A_raised_guard_turns_a_blow_back_and_leaves_it_open()
    {
        var a = new Arena(CreatureKind.Bear, 5f, weapon: "club");
        var results = new List<BlowResult>();
        a.Ann.HitReceived += (_, _, _, result) => results.Add(result);
        int readied = 0;
        a.Run(600, _ =>
        {
            var leg = a.Beast.Trail.Latest;
            // Raised only in the last moment
            readied = leg.Stance == Stance.Readies ? (int)(a.S.Server.CurrentTick - leg.Start) : 0;
            return a.Facing(readied >= 21 ? Buttons.Guard : Buttons.None);
        }, () => results.Count > 0);
        Assert.Equal([BlowResult.Parried], results);
        Assert.Equal((Stance.Stunned, 100f), (a.Beast.Trail.Latest.Stance, a.Least));
    }

    [Fact]
    public void Whoever_parries_one_of_a_pack_is_safe_from_all_of_it_for_a_moment()
    {
        int parried = 0, tried = 0;
        for (int go = 0; go < 10; go++)
        {
            var a = new Arena(CreatureKind.Bear, 5f, count: 3, weapon: "club");
            var results = new List<(BlowResult Result, uint At)>();
            a.Ann.HitReceived += (_, _, _, result) => results.Add((result, a.S.Server.CurrentTick));
            a.Run(500, _ =>
            {
                // Turns to whoever strikes next, and raises the guard in the last moment
                var next = a.Beasts.Where(a.Alive).Where(b => b.Trail.Latest.Stance is Stance.Readies or Stance.Strikes).MinBy(b => b.Trail.Latest.Start) ?? a.Beast;
                var (at, me) = (next.Trail.At(a.S.Server.CurrentTick), a.Ann.Predicted.Position);
                long since = (long)a.S.Server.CurrentTick - next.Trail.Latest.Start;
                return (0f, 0f, MathF.Atan2(me.X - at.X, me.Z - at.Y), next.Trail.Latest.Stance == Stance.Readies && since >= 17 + go || next.Trail.Latest.Stance == Stance.Strikes ? Buttons.Guard : Buttons.None);
            });
            uint safe = 0;
            foreach (var (result, at) in results)
            {
                if (result == BlowResult.Parried)
                    (safe, parried) = (at + CombatRules.SafeTicks, parried + 1);
                else if (at < safe)
                {
                    tried++;
                    Assert.Equal(BlowResult.Untouched, result);
                }
                else
                    Assert.NotEqual(BlowResult.Untouched, result);
            }
        }
        output.WriteLine($"{parried} parried, {tried} others tried meanwhile");
        Assert.True(parried > 0 && tried > 0);
    }

    [Fact]
    public void A_bear_breaks_a_guard_that_was_up_all_along()
    {
        var a = new Arena(CreatureKind.Bear, 5f, weapon: "club");
        var results = new List<BlowResult>();
        a.Ann.HitReceived += (_, _, _, result) => results.Add(result);
        a.Run(600, _ => a.Facing(Buttons.Guard), () => results.Count > 0);
        a.S.Run(5);
        Assert.Equal([BlowResult.Broken], results);
        Assert.InRange(a.Ann.Vitals!.Value.Health, 70f, 85f);
    }

    [Fact]
    public void The_claws_of_a_scorpion_stop_nearly_everything_from_in_front()
    {
        var a = new Arena(CreatureKind.Scorpion, 1.5f);
        var stopped = new List<bool>();
        a.Ann.CreatureHurt += (_, guarded) => stopped.Add(guarded);
        a.Run(300, _ => a.Facing(a.Beast.Trail.Latest.Stance == Stance.Warns ? Buttons.Attack : Buttons.None), () => stopped.Count > 0);
        Assert.Equal([true], stopped);
        Assert.InRange(a.Beast.Health, 70, 79);
        var c = a.Beast;
        uint tick = a.S.Server.CurrentTick;
        (float sin, float cos) = MathF.SinCos(c.Trail.Latest.Facing);
        var here = c.Trail.At(tick);
        bool up = c.Trail.Latest.Stance is Stance.Guards or Stance.Warns or Stance.Readies;
        Assert.Equal(up, WorldCreatures.Guards(c, here + new Vector2(-sin, -cos), tick));
        Assert.False(WorldCreatures.Guards(c, here + new Vector2(sin, cos), tick));
    }

    [Fact]
    public void Poison_works_on_after_a_sting_until_a_herb_ends_it()
    {
        var a = new Arena(CreatureKind.Scorpion, 2f, weapon: "herb");
        a.Run(600, a.Stand, () => a.Ann.Vitals?.Poison > 0f);
        a.Creatures.Hurt(a.Beast, 1000, a.S.Server.CurrentTick);
        a.S.Run(5);
        float then = a.Ann.Vitals!.Value.Health;
        a.S.Run(90);
        Assert.InRange(then - a.Ann.Vitals!.Value.Health, 4f, 8f);
        a.Ann.Eat(0);
        a.S.Run(10);
        Assert.Equal(0f, a.Ann.Vitals!.Value.Poison);
        then = a.Ann.Vitals!.Value.Health;
        a.S.Run(120);
        Assert.Equal(then, a.Ann.Vitals!.Value.Health);
        Assert.Equal(0, a.Ann.Pack.CountOf(Data.Find("herb")!.Index));
    }

    [Fact]
    public void Leaving_is_no_way_out_of_poison()
    {
        var a = new Arena(CreatureKind.Scorpion, 60f, weapon: "stone");
        a.S.Server.VitalsOf(a.Ann.LocalId, new Vitals { Health = 20f, Poison = 24f });
        a.S.Clients.Clear();
        a.S.Net.ServerEnd.Disconnect(0, "");
        a.S.Run(10);
        Assert.Equal((0, 0), (a.S.Server.PlayerCount, a.S.Server.SleeperCount));
    }

    [Fact]
    public void Nobody_is_hurt_asleep_or_where_newcomers_arrive()
    {
        var start = new Vector3(Land.Starts[0].X, Land.SurfaceAt(Land.Starts[0].X, Land.Starts[0].Z) + 0.05f, Land.Starts[0].Z);
        var s = new Session(start, data: Data);
        var ann = s.Join("Ann");
        var bear = s.Server.Creatures!.Add(Rules(CreatureKind.Bear), new(start.X + 2f, start.Z), s.Server.CurrentTick);
        s.Run(600);
        Assert.Equal((100f, WorldCreatures.Mood.Calm), (ann.Vitals!.Value.Health, bear.Mood));

        var a = new Arena(CreatureKind.Bear, 60f);
        var ben = a.S.Join("Ben");
        a.S.Run(10);
        a.S.Clients.Remove(a.Ann);
        a.S.Net.ServerEnd.Disconnect(0, "");
        a.S.Server.MoveTo(ben.LocalId, Field + new Vector3(0f, 0.05f, 40f));
        a.Creatures.Add(Rules(CreatureKind.Bear), new(Field.X + 1.5f, Field.Z), a.S.Server.CurrentTick);
        a.S.Run(600);
        Assert.Equal(1, a.S.Server.SleeperCount);
        Assert.Equal(100f, a.S.Server.BodyOf("ann")!.Value.Health);
    }

    [Fact]
    public void A_wolf_without_its_pack_runs_away()
    {
        var a = new Arena(CreatureKind.Wolf, 6f);
        a.Run(300, a.Stand);
        Assert.Equal(100f, a.Least);
        Assert.True(a.Distance > 12f, $"{a.Distance}");
        // Two of them attack, until one is dead.
        var b = new Arena(CreatureKind.Wolf, 6f, 2);
        b.Run(600, b.Stand, () => b.Beasts.TrueForAll(w => w.Mood == WorldCreatures.Mood.Hunting));
        Assert.All(b.Beasts, w => Assert.Equal(WorldCreatures.Mood.Hunting, w.Mood));
        b.Creatures.Hurt(b.Beasts[1], 1000, b.S.Server.CurrentTick);
        b.Run(200, b.Stand);
        Assert.NotEqual(WorldCreatures.Mood.Hunting, b.Beast.Mood);
        Assert.True(b.Distance > 12f, $"{b.Distance}");
    }

    [Fact]
    public void A_fire_keeps_a_bear_away_until_it_gives_up()
    {
        var a = new Arena(CreatureKind.Bear, 9f);
        a.S.Server.AddFire(Field + new Vector3(1.5f, 0f, 0f));
        // It is angry already.
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, a.Ann.Predicted.Position), false, a.S.Server.CurrentTick);
        Assert.Equal(WorldCreatures.Mood.Hunting, a.Beast.Mood);
        a.Run(420, a.Stand);
        Assert.Equal((100f, WorldCreatures.Mood.Calm), (a.Least, a.Beast.Mood));
    }

    [Fact]
    public void Whoever_is_out_of_reach_cannot_kill_it_from_there()
    {
        var a = new Arena(CreatureKind.Bear, 5f);
        a.Run(300, a.Stand, () => a.Beast.Mood == WorldCreatures.Mood.Hunting);
        // On a high wall
        var up = a.Ann.Predicted.Position + new Vector3(0f, 5f, 0f);
        for (int i = 0; i < 100; i++)
        {
            a.S.Server.MoveTo(a.Ann.LocalId, up);
            a.S.Run(1);
        }
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, up), false, a.S.Server.CurrentTick);
        Assert.Equal(WorldCreatures.Mood.Fleeing, a.Beast.Mood);
    }

    [Fact]
    public void A_heavy_strike_spoils_a_blow_but_not_that_of_a_bear()
    {
        foreach (var kind in new[] { CreatureKind.Boar, CreatureKind.Bear })
        {
            var a = new Arena(kind, 6f);
            a.Run(600, a.Stand, () => a.Beast.Trail.Latest.Stance == Stance.Readies);
            a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, a.Ann.Predicted.Position), true, a.S.Server.CurrentTick);
            Assert.Equal(kind == CreatureKind.Bear ? Stance.Readies : Stance.Stunned, a.Beast.Trail.Latest.Stance);
        }
    }

    [Fact]
    public void They_live_where_the_rules_say_and_not_near_the_starts()
    {
        var map = new TerrainMap(Land);
        var creatures = new WorldCreatures(map, Data.Animals!, (_, _) => false);
        var seen = new Dictionary<(CreatureKind, Biome), int>();
        uint tick = 0;
        for (int x = -900; x <= 900; x += 150)
            for (int z = -900; z <= 900; z += 150)
            {
                if (!float.IsFinite(map.HeightAt(x, z)))
                    continue;
                tick += SimConfig.TickRate;
                creatures.Update(tick, [new Vector3(x, map.HeightAt(x, z), z)], night: true);
                foreach (var c in creatures.All.Values.Where(c => c.Rules.Attack != null))
                {
                    var at = c.Trail.At(tick);
                    Assert.All(Land.Starts, s => Assert.True(Vector2.Distance(at, new(s.X, s.Z)) > 120f));
                    var place = (c.Rules.Kind, Land.BiomeAt((c.Tile.X * 64) + 32, (c.Tile.Z * 64) + 32));
                    seen[place] = seen.GetValueOrDefault(place) + 1;
                }
            }
        Assert.Contains(seen.Keys, k => k.Item1 == CreatureKind.Wolf);
        Assert.Contains(seen.Keys, k => k.Item1 == CreatureKind.Boar);
        Assert.Contains(seen.Keys, k => k.Item1 == CreatureKind.Scorpion);
        Assert.All(seen.Keys, k => Assert.True(Rules(k.Item1).Lives.GetValueOrDefault(k.Item2) > 0f, $"{k}"));
        // By day the wolves of the night are gone again.
        for (int round = 0; ; round++)
        {
            Assert.True(round < 200, "no wolf of the night came");
            // Each time in a world of its own
            creatures = new WorldCreatures(map, Data.Animals!, (_, _) => false);
            var spot = (from x in Enumerable.Range(-9, 19) from z in Enumerable.Range(-9, 19) where Land.BiomeAt(x * 90, z * 90) == Biome.Highlands select new Vector3(x * 90, map.HeightAt(x * 90, z * 90), z * 90)).ElementAt(round % 5);
            creatures.Update(30, [spot], night: false);
            Assert.DoesNotContain(creatures.All.Values, c => c.AtNight);
            creatures.Update(60, [spot], night: true);
            if (!creatures.All.Values.Any(c => c.AtNight))
                continue;
            // Nobody is close enough to see them go.
            creatures.Update(90, [spot], night: false);
            Assert.DoesNotContain(creatures.All.Values, c => c.AtNight);
            break;
        }
    }

    [Fact]
    public void Crawlers_hang_in_natural_caves_and_drop_on_whoever_passes_below()
    {
        var s = new Session(Field, data: Data, caves: true, tame: false);
        var ann = s.Join("Ann");
        var cave = s.Map.Cellars.First(c => c.Natural);
        s.Server.MoveTo(ann.LocalId, new Vector3(cave.X + 2f, cave.Height + 0.1f, cave.Z - 3f));
        s.Run(60);
        var all = s.Server.Creatures!.All.Values.Where(c => c.Cave == cave.Id).ToList();
        Assert.InRange(all.Count, 1, 4);
        Assert.All(all, c =>
        {
            Assert.Equal((CreatureKind.Crawler, Stance.Hangs), (c.Rules.Kind, c.Trail.Latest.Stance));
            Assert.True(s.Map.InTunnel(cave.Id, c.Trail.Latest.From, 0.6f));
        });
        // Nobody above ground wakes them, or is told that they fight.
        s.Server.MoveTo(ann.LocalId, new Vector3(all[0].Home.X, s.Map.StandingHeightAt(all[0].Home.X, all[0].Home.Y), all[0].Home.Y));
        s.Run(60);
        Assert.Equal(WorldCreatures.Mood.Calm, all[0].Mood);
        s.Server.MoveTo(ann.LocalId, new Vector3(all[0].Home.X + 0.5f, s.Map.FloorOf(cave.Id) + 0.02f, all[0].Home.Y));
        s.Run(60);
        Assert.NotEqual(WorldCreatures.Mood.Calm, all[0].Mood);
        Assert.True(ann.Vitals!.Value.Health < 100f);
        Assert.Equal(all[0].Cave, ann.Creatures[all[0].Id].Cave);
    }

    [Fact]
    public void Wrong_animals_are_refused_with_a_reason()
    {
        foreach (var (name, value) in new[] { ("ready", "0"), ("inCaves", "50"), ("packLeast", "4"), ("poison", "5000") })
            Assert.Throws<InvalidDataException>(() => LivingTests.With((name, value)));
    }

    [Fact]
    public void Crawlers_come_back_to_their_cave_and_nowhere_else()
    {
        var map = new TerrainMap(Land);
        var s = new Session(Field, data: Data, caves: true, tame: false);
        s.Join("Ann");
        var cave = s.Map.Cellars.First(c => c.Natural);
        var creatures = new WorldCreatures(s.Map, Data.Animals!, (_, _) => false);
        var near = new Vector3(cave.X + 95f, cave.Height + 5f, cave.Z);
        var away = new Vector3(cave.X + 700f, 0f, cave.Z);
        uint tick = 0;
        for (int visit = 0; visit < 5; visit++)
        {
            creatures.Update(tick += 30, [near]);
            var crawlers = creatures.All.Values.Where(c => c.Rules.Kind == CreatureKind.Crawler).ToList();
            Assert.InRange(crawlers.Count(c => c.Cave == cave.Id), 1, 4);
            Assert.All(crawlers, c => Assert.NotEqual(0u, c.Cave));
            // One is killed, the others are forgotten, and it stays away for a while.
            if (visit == 3)
                creatures.Hurt(crawlers.First(c => c.Cave == cave.Id), 1000, tick);
            creatures.Update(tick += 30, [away]);
            Assert.DoesNotContain(creatures.All.Values, c => c.Cave == cave.Id);
        }
        // Someone who only passes on the far side of its passages, where no other animals were ever looked for
        for (int i = 0; i < 24; i++)
        {
            var fresh = new WorldCreatures(s.Map, Data.Animals!, (_, _) => false);
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 24f);
            fresh.Update(30, [new Vector3(cave.X + sin * 98f, cave.Height + 5f, cave.Z + cos * 98f)]);
            fresh.Update(60, [away]);
        }
    }

    [Fact]
    public void Nobody_can_stab_one_from_the_water_for_long()
    {
        var map = new TerrainMap(Land);
        // Knee-deep, with water for 2 m on all sides and dry ground a little further
        var (deep, dry) = (from x in Enumerable.Range(-450, 900) from z in Enumerable.Range(-450, 900)
                           let at = new Vector2(x * 2 + 0.5f, z * 2 + 0.5f)
                           where Land.WaterAt(at.X, at.Y, out _) - map.StandingHeightAt(at.X, at.Y) is > 0.1f and < 1.35f
                           from side in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY }
                           from away in new[] { 3f, 4f, 5f, 6f, 7f, 8f }
                           let there = at + side * away
                           where Enumerable.Range(0, 2).All(i => map.StandingHeightAt((there + side * i).X, (there + side * i).Y) is var ground && ground > Land.WaterAt((there + side * i).X, (there + side * i).Y, out _) + 0.1f && MathF.Abs(ground - map.StandingHeightAt(at.X, at.Y)) < 1.4f)
                               && !map.Land.Starts.Any(s => Vector2.Distance(at, new(s.X, s.Z)) < 80f)
                               && Enumerable.Range(0, 48).All(i => at + new Vector2(MathF.Cos(i * MathF.Tau / 16f), MathF.Sin(i * MathF.Tau / 16f)) * (0.7f + i / 16 * 0.7f) is var round && Land.WaterAt(round.X, round.Y, out _) > map.StandingHeightAt(round.X, round.Y) + 0.02f)
                           select (at, there)).First();
        foreach (var kind in new[] { CreatureKind.Bear, CreatureKind.Scorpion })
        {
            var creatures = new WorldCreatures(map, Data.Animals!, (_, _) => false);
            var c = creatures.Add(Rules(kind), dry, 0);
            var who = new WorldCreatures.Person(7, new(deep.X, map.StandingHeightAt(deep.X, deep.Y), deep.Y));
            creatures.Provoke(c, who, false, 1);
            Assert.Equal(WorldCreatures.Mood.Hunting, c.Mood);
            uint tick = 1;
            // A stab every 20 ticks
            for (; tick < 200 && c.Mood == WorldCreatures.Mood.Hunting; tick++)
            {
                creatures.Update(tick, [], [], [who]);
                if (tick % 20 == 0)
                    creatures.Provoke(c, who, false, tick);
            }
            Assert.Equal((kind, WorldCreatures.Mood.Fleeing), (kind, c.Mood));
            Assert.True(tick < 100, $"{tick}");
        }
    }

    [Fact]
    public void One_that_is_shot_from_a_roof_runs_at_once()
    {
        var a = new Arena(CreatureKind.Boar, 20f);
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, a.Ann.Predicted.Position + new Vector3(0f, 4f, 0f)), false, a.S.Server.CurrentTick);
        Assert.Equal(WorldCreatures.Mood.Fleeing, a.Beast.Mood);
        // On level ground it comes.
        var b = new Arena(CreatureKind.Boar, 20f);
        b.Creatures.Provoke(b.Beast, new(b.Ann.LocalId, b.Ann.Predicted.Position), false, b.S.Server.CurrentTick);
        Assert.Equal(WorldCreatures.Mood.Hunting, b.Beast.Mood);
    }

    [Fact]
    public void A_door_closed_in_front_of_one_stops_it()
    {
        foreach (var kind in new[] { CreatureKind.Boar, CreatureKind.Bear })
        {
            var a = new Arena(kind, 12f);
            float line = Field.Z - 3f;
            a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, a.Ann.Predicted.Position), false, a.S.Server.CurrentTick);
            // Once it is on its way
            a.Run(200, a.Stand, () => a.Beast.Trail.Latest.Speed > (kind == CreatureKind.Boar ? 9f : 5f));
            a.S.Wall = (from, to) => (from.Z - line) * (to.Z - line) < 0f;
            float closest = float.MinValue;
            a.Run(120, _ => { closest = MathF.Max(closest, a.Beast.Trail.At(a.S.Server.CurrentTick).Y); return default; });
            Assert.True(closest < line, $"{kind} came to {closest - line} m behind the door");
            Assert.Equal(100f, a.Least);
        }
    }

    [Fact]
    public void One_that_is_catching_up_does_not_take_fright()
    {
        var a = new Arena(CreatureKind.Scorpion, 4f);
        var me = a.Ann.Predicted.Position;
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, me), false, a.S.Server.CurrentTick);
        a.Run(15, a.Stand);
        // They run off, and wait until it has nearly caught up.
        for (int i = 0; i < 110; i++)
        {
            float step = i < 60 ? 0.267f : 0f;
            a.S.Server.MoveTo(a.Ann.LocalId, me = me with { Y = a.S.Map.StandingHeightAt(me.X, me.Z + step) + 0.02f, Z = me.Z + step });
            a.S.Run(1);
        }
        Assert.InRange(a.Distance, 5.5f, 9f);
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, me), false, a.S.Server.CurrentTick);
        Assert.Equal(WorldCreatures.Mood.Hunting, a.Beast.Mood);
    }

    [Fact]
    public void One_that_is_dazed_stays_so_even_if_it_wants_to_run()
    {
        var a = new Arena(CreatureKind.Boar, 8f);
        uint now = a.S.Server.CurrentTick;
        a.Creatures.Stun(a.Beast, now, 60);
        a.Creatures.Provoke(a.Beast, new(a.Ann.LocalId, a.Ann.Predicted.Position + new Vector3(0f, 5f, 0f)), false, now);
        Assert.Equal((WorldCreatures.Mood.Fleeing, Stance.Stunned), (a.Beast.Mood, a.Beast.Trail.Latest.Stance));
        a.S.Run(50);
        Assert.Equal(Stance.Stunned, a.Beast.Trail.Latest.Stance);
        a.S.Run(30);
        Assert.True(a.Beast.Trail.Latest.Speed > 0f);
    }

    [Fact]
    public void A_crawler_does_not_wait_to_be_stabbed_from_the_stairs()
    {
        var a = new Arena(CreatureKind.Crawler, 0f);
        var cave = a.S.Map.Cellars.First(c => c.Id == a.Beast.Cave);
        var stair = a.S.Map.DugFrom(cave.Id).First(c => c.IsStairs);
        var middle = Tunnels.MiddleOf(cave, stair);
        var who = new WorldCreatures.Person(a.Ann.LocalId, middle with { Y = a.S.Map.FloorOf(cave.Id) + 1f }, false, cave.Id);
        a.Creatures.Provoke(a.Beast, who, false, a.S.Server.CurrentTick);
        a.S.Server.MoveTo(a.Ann.LocalId, who.At);
        a.S.Run(25);
        a.Creatures.Provoke(a.Beast, who, false, a.S.Server.CurrentTick);
        Assert.True(a.Beast.Mood is WorldCreatures.Mood.Fleeing or WorldCreatures.Mood.Calm, $"{a.Beast.Mood}");
    }
}
