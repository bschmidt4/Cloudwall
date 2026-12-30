using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Slashes, thrusts and strikes from above, guarding, parrying, dodging and armor. Each has something that beats it.</summary>
public class WeaponTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static CombatRules Rules => Data.Combat!;
    private static WeaponKind Weapon(string id) => Data.Find(id)!.Weapon!;

    /// <summary>Two people who face each other, with a script for what each of them presses in every tick.</summary>
    private sealed class Duel
    {
        public readonly Session S;
        public readonly ClientSession Ann, Ben;
        public readonly List<(BlowResult Result, int At)> Blows = [];
        public readonly List<int> Hurt = [];
        public Func<int, Buttons> AnnDoes = _ => Buttons.None, BenDoes = _ => Buttons.None;
        public bool BenTurnsAway;
        private int _t, _began;
        /// <summary>Ticks since the last <see cref="Run"/> began.</summary>
        public int T => _t - _began;

        public Duel(string annHas, string benHas, float apart = 1.5f, params string[] benWears)
        {
            var field = CombatTests.Field;
            S = new Session(field, data: Data);
            (Ann, Ben) = (S.Join("Ann"), S.Join("Ben"));
            Give(Ann, annHas);
            Give(Ben, benHas, benWears);
            Ben.Teleport(field.X + apart, field.Z);
            S.Run(30);
            Ann.HitReceived += (by, _, _, result) =>
            {
                if (by == Ann.LocalId)
                    Blows.Add((result, T));
            };
            Ben.Hurt += (_, amount, _) => Hurt.Add(amount);
            S.Control = c =>
            {
                Vector3 to = (c == Ann ? Ben : Ann).Predicted.Position - c.Predicted.Position;
                float yaw = MathF.Atan2(-to.X, -to.Z) + (c == Ben && BenTurnsAway ? MathF.PI : 0f);
                return (0f, 0f, yaw, c == Ann ? AnnDoes(T) : BenDoes(T));
            };
        }

        private void Give(ClientSession c, string item, params string[] wears)
        {
            if (item != "")
                c.GiveItem(Data.Find(item)!.Index, 1);
            foreach (string worn in wears)
                c.GiveItem(Data.Find(worn)!.Index, 1);
            S.Run(10);
            foreach (string worn in wears)
                c.Wear(c.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Data.Find(worn)!.Index));
            S.Run(10);
        }

        public void Step()
        {
            S.Run(1);
            _t++;
        }

        public Duel Run(int ticks)
        {
            _began = _t;
            Blows.Clear();
            Hurt.Clear();
            for (int i = 0; i < ticks; i++, _t++)
                S.Run(1);
            return this;
        }
    }

    private static Buttons Tap(int t) => t == 5 ? Buttons.Attack : Buttons.None;
    private static Buttons Stab(int t) => t == 5 ? Buttons.Thrust : Buttons.None;
    private static Buttons Smash(int t) => t == 5 ? Buttons.Overhead : Buttons.None;
    private static Func<int, Buttons> Does(Strike strike) => strike switch { Strike.Thrust => Stab, Strike.Overhead => Smash, _ => Tap };
    /// <summary>When a strike lands that was asked for by one of these.</summary>
    private static int Lands(string with, Strike strike) => 5 + strike.LandTicks(Weapon(with).Ticks);
    private static Buttons Keep(int _) => Buttons.Guard;

    [Theory]
    [InlineData("stone_sword", Strike.Slash, 29)]
    [InlineData("stone_sword", Strike.Thrust, 28)]
    [InlineData("stone_sword", Strike.Overhead, 48)]
    [InlineData("stone_spear", Strike.Slash, 16)]
    [InlineData("stone_spear", Strike.Thrust, 23)]
    [InlineData("club", Strike.Overhead, 44)]
    public void Every_strike_has_its_own_time_and_strength(string with, Strike strike, int hurts)
    {
        var d = new Duel(with, "") { AnnDoes = Does(strike) };
        d.Run(60);
        var blow = Assert.Single(d.Blows);
        Assert.Equal(BlowResult.Hit, blow.Result);
        // And the way there and back over the network
        Assert.InRange(blow.At - Lands(with, strike), 0, 4);
        Assert.Equal([hurts], d.Hurt);
    }

    [Fact]
    public void Fists_strike_as_well_for_as_long_as_the_button_is_down()
    {
        var d = new Duel("", "") { AnnDoes = t => t >= 5 ? Buttons.Attack : Buttons.None };
        d.Run(60);
        Assert.InRange(d.Blows.Count, 2, 4);
        Assert.All(d.Hurt, h => Assert.Equal(Rules.FistDamage, h));
        Assert.True(d.Ann.Predicted.Fists);
        d.AnnDoes = _ => Buttons.None;
        d.Run(60);
        d.AnnDoes = Smash;
        d.Run(50);
        Assert.Equal([2 * Rules.FistDamage], d.Hurt);
    }

    [Fact]
    public void A_blow_pushes_and_leaves_a_moment_to_follow_it_up()
    {
        float Gone(Strike strike, out int reels)
        {
            var d = new Duel("stone_sword", "") { AnnDoes = Does(strike) };
            float from = d.Ben.Predicted.Position.X;
            reels = 0;
            d.Run(0);
            for (int i = 0; i < 70; i++)
            {
                d.Step();
                reels += d.Ben.Predicted.Has(MoveFlags.Staggered) ? 1 : 0;
            }
            return d.Ben.Predicted.Position.X - from;
        }
        float slash = Gone(Strike.Slash, out int little), overhead = Gone(Strike.Overhead, out int much);
        Assert.InRange(slash, 0.1f, 0.8f);
        Assert.InRange(overhead, slash + 0.2f, 2.5f);
        Assert.InRange(little, 5, 12);
        Assert.InRange(much, 15, 24);
    }

    [Fact]
    public void Half_of_a_thrust_gets_past_a_weapon_but_none_past_a_shield()
    {
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = Stab, BenDoes = Keep };
        d.Run(40);
        Assert.Equal(BlowResult.Blocked, Assert.Single(d.Blows).Result);
        Assert.Equal([14], d.Hurt);
        d = new Duel("stone_sword", "", 1.5f, "wooden_shield") { AnnDoes = Stab, BenDoes = Keep };
        d.Run(40);
        Assert.Equal(BlowResult.Blocked, Assert.Single(d.Blows).Result);
        Assert.Empty(d.Hurt);
    }

    [Theory]
    [InlineData(Strike.Slash, true, 2)]
    [InlineData(Strike.Slash, false, 1)]
    [InlineData(Strike.Thrust, true, 1)]
    public void A_slash_goes_through_everyone_who_fights(Strike strike, bool fights, int blows)
    {
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = Does(strike), BenDoes = fights ? Keep : _ => Buttons.None };
        var cem = d.S.Join("Cem");
        cem.GiveItem(Data.Find("stone_sword")!.Index, 1);
        cem.Teleport(d.Ann.Predicted.Position.X + 1.1f, d.Ann.Predicted.Position.Z + 1f);
        d.Run(4);
        d.S.Run(30);
        d.Run(40);
        Assert.Equal(blows, d.Blows.Count);
    }

    [Fact]
    public void The_strike_that_takes_the_last_breath_is_as_strong_as_any()
    {
        var d = new Duel("stone_sword", "");
        // Two dodges less than all of it, until little is left
        var plain = d.S.Control!;
        d.S.Control = c => c == d.Ann ? plain(c) with { X = d.T / 15 % 2 == 0 ? 1f : -1f, Buttons = d.T % 15 == 1 ? Buttons.Dodge : Buttons.None } : plain(c);
        for (int i = 0; i < 20 && d.Ann.Predicted.Stamina > CombatRules.DodgeCost; i++)
            d.Run(15);
        d.S.Control = plain;
        Assert.InRange(d.Ann.Predicted.Stamina, 1, CombatRules.DodgeCost);
        Assert.False(d.Ann.Predicted.Has(MoveFlags.Exhausted));
        d.Ben.Teleport(d.Ann.Predicted.Position.X + 1.5f, d.Ann.Predicted.Position.Z);
        d.AnnDoes = Smash;
        d.Run(60);
        Assert.Equal([48], d.Hurt);
    }

    [Fact]
    public void A_guard_counts_at_once_for_someone_walking_away()
    {
        // The blow lands in the very tick in which the guard goes up, or close to it. One of these is that tick.
        int lands = Lands("stone_sword", Strike.Slash);
        for (int up = lands - 4; up <= lands; up++)
        {
            var d = new Duel("stone_sword", "stone_sword") { AnnDoes = Tap };
            var plain = d.S.Control!;
            int raise = up;
            d.S.Control = c => c == d.Ben ? plain(c) with { Y = d.T < raise ? -0.3f : 0f, Buttons = d.T >= raise ? Buttons.Guard : Buttons.None } : plain(c);
            d.Run(lands + 11);
            Assert.NotEqual(BlowResult.Blocked, Assert.Single(d.Blows).Result);
            // Either it came before the guard, or it was parried. From behind would be a hit with the guard up.
            if (d.Blows[0].Result == BlowResult.Hit)
                Assert.True(raise >= lands);
        }
    }

    [Fact]
    public void Holding_back_inputs_neither_strikes_nor_stretches_a_parry()
    {
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = t => t >= 5 ? Buttons.Overhead : Buttons.None };
        d.Run(20);
        // Her connection hangs with the weapon raised.
        d.S.Silent = d.Ann;
        d.Run(60);
        Assert.Empty(d.Blows);
        d.S.Silent = null;
        d.AnnDoes = _ => Buttons.None;
        d.Run(60);
        // He sends the first moment of a guard and then nothing more.
        d.BenDoes = t => t >= 2 ? Buttons.Guard : Buttons.None;
        d.AnnDoes = t => t == 1 ? Buttons.Attack : Buttons.None;
        d.Run(4);
        d.S.Silent = d.Ben;
        d.AnnDoes = _ => Buttons.None;
        d.Run(30);
        Assert.Equal(BlowResult.Blocked, Assert.Single(d.Blows).Result);
    }

    [Theory]
    [InlineData("stone_sword", "stone_sword", "", 9, 500)]
    [InlineData("club", "stone_sword", "", 6, 900)]
    [InlineData("stone_sword", "stone_sword", "wooden_shield", 0, 250)]
    [InlineData("stone_sword", "", "wooden_shield", 0, 250)]
    [InlineData("stone_sword", "stone_spear", "wooden_shield", 9, 500)]
    public void A_guard_stops_quick_strikes_for_stamina(string with, string against, string worn, int through, int stamina)
    {
        var d = new Duel(with, against, 1.5f, worn == "" ? [] : [worn]) { AnnDoes = Tap, BenDoes = Keep };
        d.Run(26);
        Assert.Equal(BlowResult.Blocked, Assert.Single(d.Blows).Result);
        Assert.Equal(through == 0 ? [] : [through], d.Hurt);
        // None of it comes back while guarding.
        Assert.Equal(Locomotion.MaxStamina - stamina, d.Ben.Predicted.Stamina);
        // Whatever stopped it wears out.
        Assert.Contains(d.Ben.Pack.All, s => !s.Empty && s.Wear == 1);
        d.BenDoes = _ => Buttons.None;
        d.Run(60);
        Assert.Equal(Locomotion.MaxStamina, d.Ben.Predicted.Stamina);
    }

    [Theory]
    [InlineData("")]
    [InlineData("wooden_shield")]
    public void A_strike_from_above_breaks_a_guard(string worn)
    {
        var d = new Duel("club", "stone_sword", 1.5f, worn == "" ? [] : [worn]) { AnnDoes = Smash, BenDoes = Keep };
        d.Run(Lands("club", Strike.Overhead) + 8);
        Assert.Equal(BlowResult.Broken, Assert.Single(d.Blows).Result);
        Assert.Equal([22], d.Hurt);
        Assert.True(d.Ben.Predicted.Has(MoveFlags.Staggered));
        Assert.False(d.Ben.Predicted.Has(MoveFlags.Guarding));
    }

    [Fact]
    public void A_guard_gives_way_when_its_stamina_runs_out()
    {
        var d = new Duel("club", "stone_sword") { AnnDoes = t => t % 30 == 5 ? Buttons.Attack : Buttons.None, BenDoes = Keep };
        d.Run(120);
        Assert.Equal([BlowResult.Blocked, BlowResult.Blocked, BlowResult.Blocked, BlowResult.Broken], d.Blows.Select(b => b.Result));
    }

    [Fact]
    public void A_guard_does_nothing_against_blows_from_behind()
    {
        var d = new Duel("club", "stone_sword", 1.5f, "wooden_shield") { AnnDoes = Tap, BenDoes = Keep, BenTurnsAway = true };
        d.Run(30);
        Assert.Equal(BlowResult.Hit, Assert.Single(d.Blows).Result);
        Assert.Equal([18], d.Hurt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_guard_raised_in_the_last_moment_throws_the_attacker_off(bool heavy)
    {
        int lands = Lands("stone_sword", heavy ? Strike.Overhead : Strike.Slash);
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = heavy ? Smash : Tap, BenDoes = t => t >= lands - 4 ? Buttons.Guard : Buttons.None };
        d.Run(lands + 8);
        Assert.Equal(BlowResult.Parried, Assert.Single(d.Blows).Result);
        Assert.Empty(d.Hurt);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Staggered));
        Assert.Equal(Locomotion.MaxStamina, d.Ben.Predicted.Stamina);
        // There is time to strike back before they can do anything.
        int hurt = 0;
        d.Ann.Hurt += (_, amount, _) => hurt += amount;
        (d.AnnDoes, d.BenDoes) = (Keep, t => t == 1 ? Buttons.Attack : Buttons.None);
        d.Run(20);
        Assert.Equal(29, hurt);
        // And for another one, from above.
        d.BenDoes = Smash;
        d.Run(16);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Staggered));
    }

    private static Buttons Again(int t) => t > 0 && t % 6 < 3 ? Buttons.Attack : Buttons.None;

    /// <summary>Ann strikes Ben, who parries. Cat stands behind him.</summary>
    /// <param name="cat">What she does in each tick, counted from the parry, or about so before it.</param>
    /// <returns>What came of her blows and when, in ticks after the parry.</returns>
    private static (Session S, ClientSession Ben, List<(BlowResult Result, int At)> Blows) Between(Func<int, Buttons> cat, int ticks, string catHas = "stone_sword", bool parries = true, Func<int, Buttons>? ben = null)
    {
        var field = CombatTests.Field;
        var s = new Session(field, data: Data);
        ClientSession a = s.Join("Ann"), b = s.Join("Ben"), c = s.Join("Cat");
        foreach (var (who, item) in new[] { (a, "stone_sword"), (b, "stone_sword"), (c, catHas) })
            who.GiveItem(Data.Find(item)!.Index, 1);
        if (catHas == "bow")
            c.GiveItem(Data.Find("arrow")!.Index, 5);
        b.Teleport(field.X + 1.5f, field.Z);
        c.Teleport(field.X + (catHas == "bow" ? 7f : 3f), field.Z);
        s.Run(40);
        var blows = new List<(BlowResult, int)>();
        int parried = -1, t = 0;
        b.HitReceived += (by, _, _, result) =>
        {
            if (by == a.LocalId)
                parried = parried < 0 ? t : parried;
            else if (by == c.LocalId)
                blows.Add((result, t - parried));
        };
        int lands = Lands("stone_sword", Strike.Slash);
        s.Control = who =>
        {
            Vector3 to = (who == b ? a : b).Predicted.Position - who.Predicted.Position;
            var does = who == a ? Tap(t) : who == c ? cat(parried < 0 ? t - lands - 2 : t - parried)
                : parries && t >= lands - 3 && t < lands + 5 ? Buttons.Guard : parried >= 0 && ben != null ? ben(t - parried) : Buttons.None;
            // Whoever was parried is thrown back, so he follows, and so does Cat.
            return (0f, parried >= 0 && who != a && to.Length() > 1.5f && catHas != "bow" ? 1f : 0f, who == c && catHas == "bow" ? Aims().Yaw : MathF.Atan2(-to.X, -to.Z), does);
        };
        (float Yaw, float Pitch) Aims() => BowTests.Aim(c.Predicted.Position, b.Predicted.Position + new Vector3(0f, 1f, 0f), default);
        s.Pitch = who => who == c ? Aims().Pitch : 0f;
        for (; t < 60 && parried < 0 || t - parried < ticks; t++)
            s.Run(1);
        Assert.True(parried >= 0);
        return (s, b, blows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_parries_cannot_be_hurt_by_anyone_for_a_moment(bool parries)
    {
        // From behind, over and over
        var (_, ben, blows) = Between(Again, parries ? 130 : 50, parries: parries);
        int hurt = parries ? 0 : Weapon("stone_sword").Damage;
        var safe = blows.Where(b => b.At < CombatRules.SafeTicks).ToList();
        Assert.True(safe.Count >= 1, string.Join(" ", blows));
        Assert.All(safe, b => Assert.Equal(parries ? BlowResult.Untouched : BlowResult.Hit, b.Result));
        // And no longer than that
        Assert.True(CombatRules.SafeTicks < CombatRules.ParriedTicks);
        Assert.Contains(blows, b => !parries || b.At is > CombatRules.SafeTicks + 3 and < CombatRules.ParriedTicks && b.Result == BlowResult.Hit);
        Assert.DoesNotContain(blows, b => b.At > CombatRules.SafeTicks + 3 && b.Result == BlowResult.Untouched);
        Assert.True(ben.Vitals!.Value.Health < 100f - hurt);
    }

    [Fact]
    public void Not_even_a_strike_from_above_throws_them_off_balance()
    {
        var (_, ben, blows) = Between(t => t == 15 - Lands("stone_sword", Strike.Overhead) ? Buttons.Overhead : Buttons.None, 40);
        Assert.Equal(BlowResult.Untouched, Assert.Single(blows).Result);
        Assert.False(ben.Predicted.Has(MoveFlags.Staggered));
        Assert.Equal(100f, ben.Vitals!.Value.Health);
    }

    [Fact]
    public void They_can_strike_back_meanwhile()
    {
        var (s, ben, blows) = Between(Again, 50, ben: t => t is 10 or 11 ? Buttons.Overhead : Buttons.None);
        Assert.DoesNotContain(blows, b => b.Result == BlowResult.Hit && b.At < CombatRules.SafeTicks);
        Assert.Contains(s.Clients, c => c != ben && c.Vitals!.Value.Health < 60f);
    }

    [Fact]
    public void An_arrow_does_nothing_to_them_either()
    {
        Buttons Shoots(int t) => t is >= -18 and < 6 ? Buttons.Attack : Buttons.None;
        Assert.Equal(BlowResult.Hit, Assert.Single(Between(Shoots, 50, "bow", parries: false).Blows).Result);
        var (_, ben, blows) = Between(Shoots, 50, "bow");
        Assert.Equal(BlowResult.Untouched, Assert.Single(blows).Result);
        Assert.Equal(100f, ben.Vitals!.Value.Health);
    }

    [Fact]
    public void Raising_a_guard_over_and_over_is_no_way_to_parry()
    {
        // Lowered for a tick in every ten, so that it is always fresh.
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = t => t % 30 == 27 ? Buttons.Attack : Buttons.None, BenDoes = t => t % 10 == 0 ? Buttons.None : Buttons.Guard };
        d.Run(140);
        Assert.InRange(d.Blows.Count, 3, 5);
        Assert.DoesNotContain(d.Blows, b => b.Result == BlowResult.Parried);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sending_half_of_the_inputs_stretches_nothing(bool dodges)
    {
        // How long before the blow lands they begin, for which it still helps.
        int Longest(bool slowly)
        {
            int longest = 0;
            for (int before = 1; before < 24; before++)
            {
                var d = new Duel("stone_sword", dodges ? "" : "stone_sword") { AnnDoes = t => t == 25 ? Buttons.Attack : Buttons.None };
                var plain = d.S.Control!;
                int start = 23 + Strike.Slash.LandTicks(Weapon("stone_sword").Ticks) - before;
                d.BenDoes = t => dodges ? t == start || t == start + 1 ? Buttons.Dodge : Buttons.None : t >= start ? Buttons.Guard : Buttons.None;
                d.Run(0);
                var blows = new List<BlowResult>();
                d.Ann.HitReceived += (_, _, _, result) => blows.Add(result);
                for (int i = 0; i < 55; i++)
                {
                    d.S.Silent = slowly && d.T > start && (d.T - start) % 2 == 1 ? d.Ben : null;
                    d.Step();
                }
                if (blows.Contains(dodges ? BlowResult.Dodged : BlowResult.Parried))
                    longest = before;
            }
            return longest;
        }
        int honest = Longest(false);
        Assert.InRange(honest, 5, 16);
        Assert.InRange(Longest(true), 0, honest + 1);
    }

    [Fact]
    public void A_dodge_lets_a_blow_miss_only_while_it_is_fast()
    {
        // Toward the attacker, who would hit them otherwise.
        var d = new Duel("stone_sword", "", 1.5f) { AnnDoes = Tap };
        var plain = d.S.Control!;
        d.S.Control = c => c == d.Ben ? plain(c) with { Y = 1f, Buttons = d.T == 13 ? Buttons.Dodge : Buttons.None } : plain(c);
        d.Run(28);
        Assert.Equal(BlowResult.Dodged, Assert.Single(d.Blows).Result);
        Assert.Empty(d.Hurt);
    }

    [Fact]
    public void A_slash_spoils_a_strike_from_above()
    {
        var d = new Duel("stone_spear", "club") { AnnDoes = Tap, BenDoes = t => t is >= 1 and < 40 ? Buttons.Overhead : Buttons.None };
        int hurt = 0;
        d.Ann.Hurt += (_, _, _) => hurt++;
        d.Run(23);
        Assert.Equal([16], d.Hurt);
        d.BenDoes = _ => Buttons.None;
        d.Run(50);
        Assert.Equal(0, hurt);
    }

    [Theory]
    [InlineData("stone_spear", Strike.Slash, true)]
    [InlineData("stone_sword", Strike.Slash, false)]
    [InlineData("stone_sword", Strike.Thrust, true)]
    public void Spears_and_thrusts_reach_further(string with, Strike strike, bool lands)
    {
        var d = new Duel(with, "", 3f) { AnnDoes = Does(strike) };
        d.Run(40);
        Assert.Equal(lands ? 1 : 0, d.Blows.Count);
    }

    [Fact]
    public void Armor_takes_away_some_of_each_blow_and_wears_out()
    {
        var d = new Duel("stone_sword", "", 1.5f, "hide_cap", "hide_vest") { AnnDoes = Tap };
        d.Run(28);
        // 28.8 less 35 percent, rounded up for showing.
        Assert.Equal([19], d.Hurt);
        Assert.InRange(d.Ben.Vitals!.Value.Health, 81.2f, 82f);
        Assert.Equal(1, d.Ben.Pack.Worn[0].Wear);
        Assert.Equal(1, d.Ben.Pack.Worn[1].Wear);
    }

    [Fact]
    public void Someone_out_of_breath_strikes_half_as_hard()
    {
        var d = new Duel("stone_sword", "stone_sword");
        var plain = d.S.Control!;
        // Back and forth until there is no breath left
        d.S.Control = c => c == d.Ann ? plain(c) with { X = d.T / 15 % 2 == 0 ? 1f : -1f, Buttons = Buttons.Sprint } : plain(c);
        for (int i = 0; i < 20 && !d.Ann.Predicted.Has(MoveFlags.Exhausted); i++)
            d.Run(30);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Exhausted));
        d.S.Control = plain;
        d.Ben.Teleport(d.Ann.Predicted.Position.X + 1.5f, d.Ann.Predicted.Position.Z);
        d.Run(4);
        d.AnnDoes = t => t == 1 ? Buttons.Attack : Buttons.None;
        d.Run(26);
        Assert.Equal(BlowResult.Hit, Assert.Single(d.Blows).Result);
        Assert.Equal([15], d.Hurt);
    }

    // --- Moving ---------------------------------------------------------------------------------

    private static readonly BoxCollision Floor = new((new(-50, -1, -50), new(50, 0, 50)));

    private static MoveState Standing(byte swing = 20)
    {
        var s = new MoveState { Position = new Vector3(0, 0.01f, 0), SwingTicks = swing, Guard = swing > 0 ? Guard.Weapon : Guard.None };
        Do(ref s, 5, 0, 0, Buttons.None);
        return s;
    }

    private static int Do(ref MoveState s, int ticks, float x, float y, Buttons buttons)
    {
        int strikes = 0;
        for (int i = 0; i < ticks; i++)
            strikes += Locomotion.Step(ref s, PlayerInput.Create((uint)i, x, y, 0, buttons), Floor, new FrameTable(), i) ? 1 : 0;
        return strikes;
    }

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(0f, 0f)]
    public void A_roll_goes_a_few_steps_and_costs_stamina(float x, float y)
    {
        var s = Standing(0);
        Do(ref s, 1, x, y, Buttons.Dodge);
        Assert.True(s.Has(MoveFlags.Dodging));
        // Holding the key or walking elsewhere changes nothing.
        Do(ref s, CombatRules.DodgeTicks, 0, 1, Buttons.Dodge);
        float gone = x != 0f ? s.Position.X : -s.Position.Z;
        Assert.InRange(gone, 1.7f, 3.6f);
        Assert.False(s.Has(MoveFlags.Dodging));
        Assert.Equal(0, s.Dodge);
        Assert.InRange(s.Stamina, Locomotion.MaxStamina - CombatRules.DodgeCost, Locomotion.MaxStamina - CombatRules.DodgeCost + 60);
    }

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(-1f, 0f)]
    [InlineData(0f, -1f)]
    [InlineData(0.7f, 0.7f)]
    public void A_roll_goes_head_first_the_way_they_move(float x, float y)
    {
        // Also with a weapon in hand, and whatever they press while it lasts
        var s = Standing();
        Do(ref s, 1, x, y, Buttons.Dodge);
        Do(ref s, CombatRules.DodgeTicks - 2, -x, 0, Buttons.None);
        var gone = Vector2.Normalize(new Vector2(s.Position.X, s.Position.Z));
        Assert.True(Vector2.Dot(gone, Vector2.Normalize(new Vector2(x, -y))) > 0.99f);
        Assert.True(Vector2.Dot(gone, new Vector2(-MathF.Sin(s.Facing), -MathF.Cos(s.Facing))) > 0.99f);
    }

    [Fact]
    public void Without_a_key_a_roll_goes_where_they_were_going_or_look()
    {
        var s = Standing(0);
        Do(ref s, 20, 1f, 0f, Buttons.None);
        float from = s.Position.X;
        Do(ref s, 5, 0f, 0f, Buttons.Dodge);
        Assert.True(s.Position.X > from + 1f);
        // They stand and look to the right.
        Do(ref s, 60, 0f, 0f, Buttons.None);
        from = s.Position.X;
        Do(ref s, 5, 0f, 0f, Buttons.Dodge);
        Assert.True(s.Position.X > from + 1f);
    }

    [Fact]
    public void Holding_on_to_a_wall_for_a_moment_gives_no_new_breath()
    {
        // Water beside a wall that goes on below it
        var pier = new BoxCollision((new(-50, -9, -50), new(50, -8, 50)), (new(-50, -9, -3), new(50, 6, -2))) { Water = 0f };
        var s = new MoveState { Position = new Vector3(0, -1f, -1.3f) };
        s.Set(MoveFlags.Swimming, true);
        s.Spend(Locomotion.MaxStamina - 150);
        int climbed = 0, tick = 0;
        for (int round = 0; round < 12; round++)
            foreach (var (way, ticks) in new[] { (1f, 12), (-1f, 12) })
                for (int i = 0; i < ticks; i++)
                {
                    Locomotion.Step(ref s, PlayerInput.Create((uint)tick, 0, way, 0, Buttons.None), pier, new FrameTable(), tick++);
                    climbed += s.Climbing ? 1 : 0;
                    Assert.True(s.Stamina <= 150, $"{s.Stamina} after {tick}");
                }
        Assert.True(climbed > 0, "never held on");
    }

    [Fact]
    public void Getting_into_water_out_of_breath_does_not_drown_at_once()
    {
        var lake = new BoxCollision((new(-50, -9, -50), new(50, -8, 50))) { Water = 0f };
        var s = new MoveState { Position = new Vector3(0, 1f, 0) };
        s.Spend(Locomotion.MaxStamina);
        for (int i = 0; i < 60 && !s.Swimming; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0, 0, 0, Buttons.None), lake, new FrameTable(), i);
        Assert.True(s.Swimming);
        Assert.InRange(s.Stamina, 1, Locomotion.FirstBreath);
    }

    [Fact]
    public void Nobody_rolls_in_the_air_or_out_of_breath()
    {
        var s = Standing();
        // Not with both keys at once either
        Do(ref s, 1, 0, 1, Buttons.Jump | Buttons.Dodge);
        Assert.Equal(0, s.Dodge);
        s = Standing();
        Do(ref s, 3, 0, 0, Buttons.Jump);
        Do(ref s, 1, 1, 0, Buttons.Dodge);
        Assert.Equal(0, s.Dodge);
        s = Standing();
        s.Spend(Locomotion.MaxStamina);
        Do(ref s, 1, 1, 0, Buttons.Dodge);
        Assert.Equal(0, s.Dodge);
    }

    [Fact]
    public void Guarding_is_slow_and_leaves_no_way_to_strike()
    {
        var s = Standing();
        Assert.Equal(0, Do(ref s, 40, 0, 1, Buttons.Guard | Buttons.Attack | Buttons.Sprint));
        Assert.True(s.Has(MoveFlags.Guarding));
        Assert.InRange(new Vector2(s.Velocity.X, s.Velocity.Z).Length(), 1.5f, 3f);
        // Tools can't guard, and are swung for as long as the button is down.
        s = Standing(0);
        Assert.Equal(3, Do(ref s, 40, 0, 0, Buttons.Guard | Buttons.Attack));
        Assert.False(s.Has(MoveFlags.Guarding));
    }

    [Fact]
    public void Whoever_strikes_has_to_go_through_with_it()
    {
        foreach (var (key, strike) in new[] { (Buttons.Attack, Strike.Slash), (Buttons.Thrust, Strike.Thrust), (Buttons.Overhead, Strike.Overhead) })
        {
            var s = Standing();
            Do(ref s, 1, 0, 0, key);
            Assert.Equal(strike, s.Strike);
            // Nothing they press changes it, and they hardly get anywhere.
            Assert.Equal(0, Do(ref s, strike.LandTicks(20) - 1, 1, 0, Buttons.Guard | Buttons.Jump | Buttons.Sprint));
            Assert.True(s.Grounded && !s.Has(MoveFlags.Guarding));
            Assert.InRange(s.Position.X, 0f, 1.6f);
            Assert.Equal(1, Do(ref s, 1, 0, 0, Buttons.None));
            Assert.Equal(Locomotion.MaxStamina - strike.CostWith(20), s.Stamina);
            Assert.Equal(0, Do(ref s, strike.RestTicks(20) - 1, 0, 0, Buttons.Guard));
            Assert.False(s.Has(MoveFlags.Guarding));
            Do(ref s, 2, 0, 0, Buttons.Guard);
            Assert.True(s.Has(MoveFlags.Guarding));
        }
    }

    [Fact]
    public void Slashing_on_the_spot_leads_nowhere()
    {
        var s = Standing();
        for (int i = 0; i < 10; i++)
            Do(ref s, 40, 0, 0, i % 2 == 0 ? Buttons.Attack : Buttons.None);
        Assert.InRange(s.Position.Length(), 0f, 0.1f);
        // Whoever walks ahead steps into it.
        Do(ref s, 1, 0, 1, Buttons.Attack);
        Do(ref s, Strike.Slash.LandTicks(20), 0, 1, Buttons.None);
        Assert.InRange(s.Position.Z, -1.6f, -0.4f);
    }

    [Fact]
    public void A_second_press_goes_on_from_the_other_side()
    {
        var s = Standing();
        Do(ref s, 1, 0, 0, Buttons.Attack);
        Assert.Equal(1, Do(ref s, Strike.Slash.LandTicks(20), 0, 0, Buttons.None));
        // While they still get hold of the weapon again
        Do(ref s, 1, 0, 0, Buttons.Attack);
        Assert.Equal(Strike.Slash, s.Strike);
        Assert.Equal(1, Do(ref s, 40, 0, 0, Buttons.None));
        Assert.Equal(Strike.Backslash, s.Strike);
        // The third comes from the first side once more. Whoever presses while the weapon goes up is only impatient.
        Do(ref s, 60, 0, 0, Buttons.None);
        Do(ref s, 1, 0, 0, Buttons.Attack);
        Do(ref s, 1, 0, 0, Buttons.None);
        Do(ref s, 1, 0, 0, Buttons.Attack);
        Assert.Equal(Strike.Slash, s.Strike);
        Assert.Equal(1, Do(ref s, 80, 0, 0, Buttons.None));
    }

    [Fact]
    public void Whoever_fights_keeps_their_face_to_the_other_for_a_while()
    {
        var s = Standing();
        Do(ref s, 1, 0, 0, Buttons.Attack);
        Do(ref s, 40, 0, 0, Buttons.None);
        Do(ref s, 20, 0, -1, Buttons.None);
        Assert.Equal(0f, s.Facing, 2);
        // Whoever runs away does turn, and so does everyone once it is over.
        Do(ref s, 5, 0, -1, Buttons.Sprint);
        Assert.InRange(MathF.Abs(s.Facing), 3f, 3.2f);
        Do(ref s, MoveState.AlertTicks, 0, 0, Buttons.None);
        Do(ref s, 5, 1, 0, Buttons.None);
        Assert.Equal(-MathF.PI / 2f, s.Facing, 2);
    }

    [Fact]
    public void Holding_the_button_down_strikes_once_and_a_raised_weapon_comes_down_in_the_end()
    {
        var s = Standing();
        Assert.Equal(1, Do(ref s, 200, 0, 0, Buttons.Attack));
        s = Standing();
        Assert.Equal(0, Do(ref s, Strike.Overhead.LandTicks(20) + Strikes.HeldTicks - 1, 0, 0, Buttons.Overhead));
        Assert.Equal(1, Do(ref s, 3, 0, 0, Buttons.Overhead));
        Assert.True(s.Has(MoveFlags.Heavy));
        Assert.Equal(0, Do(ref s, 200, 0, 0, Buttons.Overhead));
    }

    [Fact]
    public void Someone_who_lost_their_balance_can_only_stumble()
    {
        var s = Standing();
        Do(ref s, 10, 0, 0, Buttons.Attack);
        s.Daze(20);
        Assert.Equal(0, Do(ref s, 20, 0, 1, Buttons.Attack | Buttons.Jump | Buttons.Dodge | Buttons.Sprint));
        Assert.True(s.Has(MoveFlags.Staggered) && s.Grounded);
        Assert.InRange(s.Position.Z, -1.2f, -0.3f);
        Do(ref s, 1, 0, 1, Buttons.None);
        Assert.False(s.Has(MoveFlags.Staggered));
    }

    [Fact]
    public void Others_see_every_pose()
    {
        foreach (var flag in new[] { MoveFlags.None, MoveFlags.Guarding, MoveFlags.Winding, MoveFlags.Staggered, MoveFlags.Dodging, MoveFlags.Down, MoveFlags.Sprinting })
        {
            var s = new MoveState();
            s.Set(MoveFlags.Grounded | flag, true);
            Assert.Equal(MoveFlags.Grounded | flag, MoveState.FromSeen(s.Seen));
        }
        var state = Standing();
        (state.Windup, state.Guarded, state.GuardRest, state.Dodge, state.Stagger, state.AttackCooldown) = (1, 2, 3, 4, 5, 6);
        (state.Strike, state.Next, state.KeysHeld, state.Fists, state.Falls, state.Rests, state.Alert) = (Strike.Overhead, 4, 2, true, 7, 8, 9);
        var w = new PacketWriter();
        state.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(state, MoveState.Read(ref r));
        Assert.True(r.Complete);
    }

    [Theory]
    [InlineData("\"weapon\": { \"damage\": 0, \"reach\": 2, \"seconds\": 1 }")]
    [InlineData("\"weapon\": { \"damage\": 5, \"reach\": 9, \"seconds\": 1 }")]
    [InlineData("\"weapon\": { \"damage\": 5, \"reach\": 2, \"seconds\": 0 }")]
    [InlineData("\"weapon\": { \"damage\": 5, \"reach\": 2, \"seconds\": 1 }, \"tool\": \"axe\"")]
    [InlineData("\"weapon\": { \"damage\": 5, \"reach\": 2 }")]
    [InlineData("\"armor\": 0.2")]
    [InlineData("\"armor\": 0.9, \"worn\": \"body\"")]
    [InlineData("\"worn\": \"leg\"")]
    public void Weapons_and_armor_must_make_sense(string line) =>
        Assert.Throws<InvalidDataException>(() => GameData.Parse("[{ \"id\": \"thing\", \"name\": \"Thing\", \"kg\": 1, " + line + " }]",
            "{ \"pack\": { \"slots\": 8, \"comfortKg\": 10, \"maxKg\": 20, \"slowestPercent\": 50 }, \"dropMinutes\": 5 }"));
}
