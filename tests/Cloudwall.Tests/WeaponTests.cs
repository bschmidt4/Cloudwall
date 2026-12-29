using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Quick and heavy strikes, guarding, parrying, dodging and armor. Each has something that beats it.</summary>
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
    private static Buttons Hold(int t) => t is >= 5 and < 34 ? Buttons.Attack : Buttons.None;
    private static Buttons Keep(int _) => Buttons.Guard;

    [Fact]
    public void Holding_the_button_strikes_twice_as_hard_and_later()
    {
        var d = new Duel("stone_sword", "") { AnnDoes = Tap };
        d.Run(30);
        Assert.Equal(BlowResult.Hit, Assert.Single(d.Blows).Result);
        int quick = d.Blows[0].At;
        Assert.Equal([24], d.Hurt);
        Assert.Equal(Locomotion.MaxStamina, d.Ann.Predicted.Stamina);
        d.AnnDoes = Hold;
        d.Run(60);
        Assert.InRange(Assert.Single(d.Blows).At - quick, CombatRules.HeavyTicks - CombatRules.LightTicks, 30);
        Assert.Equal([48], d.Hurt);
    }

    [Fact]
    public void A_raised_weapon_comes_down_by_itself_in_the_end()
    {
        var d = new Duel("club", "") { AnnDoes = _ => Buttons.Attack };
        d.Run(CombatRules.LongestTicks - 1);
        Assert.Empty(d.Blows);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Winding));
        // It costs nothing until then.
        Assert.Equal(Locomotion.MaxStamina, d.Ann.Predicted.Stamina);
        d.Run(8);
        Assert.Single(d.Blows);
        Assert.Equal([36], d.Hurt);
    }

    [Fact]
    public void The_strike_that_takes_the_last_breath_is_as_strong_as_any()
    {
        var d = new Duel("stone_sword", "");
        // Two dodges less than all of it, and then heavy strikes into the air until little is left
        var plain = d.S.Control!;
        d.S.Control = c => c == d.Ann ? plain(c) with { X = d.T / 15 % 2 == 0 ? 1f : -1f, Buttons = d.T % 15 == 1 ? Buttons.Dodge : Buttons.None } : plain(c);
        for (int i = 0; i < 20 && d.Ann.Predicted.Stamina > CombatRules.DodgeCost; i++)
            d.Run(15);
        d.S.Control = plain;
        Assert.InRange(d.Ann.Predicted.Stamina, 1, CombatRules.DodgeCost);
        Assert.False(d.Ann.Predicted.Has(MoveFlags.Exhausted));
        d.Ben.Teleport(d.Ann.Predicted.Position.X + 1.5f, d.Ann.Predicted.Position.Z);
        d.AnnDoes = t => t < 30 ? Buttons.Attack : Buttons.None;
        d.Run(40);
        Assert.Equal([48], d.Hurt);
    }

    [Fact]
    public void A_guard_counts_at_once_for_someone_walking_away()
    {
        // The blow lands in the very tick in which the guard goes up, or close to it. One of these is that tick.
        for (int up = 5; up <= 9; up++)
        {
            var d = new Duel("stone_sword", "stone_sword") { AnnDoes = Tap };
            var plain = d.S.Control!;
            int raise = up;
            d.S.Control = c => c == d.Ben ? plain(c) with { Y = d.T < raise ? -0.3f : 0f, Buttons = d.T >= raise ? Buttons.Guard : Buttons.None } : plain(c);
            d.Run(20);
            Assert.NotEqual(BlowResult.Blocked, Assert.Single(d.Blows).Result);
            // Either it came before the guard, or it was parried. From behind would be a hit with the guard up.
            if (d.Blows[0].Result == BlowResult.Hit)
                Assert.True(raise >= 9);
        }
    }

    [Fact]
    public void Holding_back_inputs_neither_strikes_nor_stretches_a_parry()
    {
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = t => t >= 5 ? Buttons.Attack : Buttons.None };
        d.Run(20);
        // Her connection hangs with the weapon raised.
        d.S.Silent = d.Ann;
        d.Run(60);
        Assert.Empty(d.Blows);
        d.S.Silent = null;
        d.AnnDoes = _ => Buttons.None;
        d.Run(60);
        // He sends the first moment of a guard and then nothing more.
        d.BenDoes = t => t >= 1 ? Buttons.Guard : Buttons.None;
        d.Run(3);
        d.S.Silent = d.Ben;
        d.AnnDoes = t => t == 4 ? Buttons.Attack : Buttons.None;
        d.Run(30);
        Assert.Equal(BlowResult.Blocked, Assert.Single(d.Blows).Result);
    }

    [Theory]
    [InlineData("stone_sword", "stone_sword", "", 8, 500)]
    [InlineData("club", "stone_sword", "", 6, 900)]
    [InlineData("stone_sword", "stone_sword", "wooden_shield", 0, 250)]
    [InlineData("stone_sword", "", "wooden_shield", 0, 250)]
    [InlineData("stone_sword", "stone_spear", "wooden_shield", 8, 500)]
    public void A_guard_stops_quick_strikes_for_stamina(string with, string against, string worn, int through, int stamina)
    {
        var d = new Duel(with, against, 1.5f, worn == "" ? [] : [worn]) { AnnDoes = Tap, BenDoes = Keep };
        d.Run(20);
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
    public void A_heavy_strike_breaks_a_guard(string worn)
    {
        var d = new Duel("club", "stone_sword", 1.5f, worn == "" ? [] : [worn]) { AnnDoes = Hold, BenDoes = Keep };
        d.Run(40);
        Assert.Equal(BlowResult.Broken, Assert.Single(d.Blows).Result);
        Assert.Equal([18], d.Hurt);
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
        d.Run(20);
        Assert.Equal(BlowResult.Hit, Assert.Single(d.Blows).Result);
        Assert.Equal([18], d.Hurt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_guard_raised_in_the_last_moment_throws_the_attacker_off(bool heavy)
    {
        int lands = heavy ? 34 : 9;
        var d = new Duel("stone_sword", "stone_sword") { AnnDoes = heavy ? Hold : Tap, BenDoes = t => t >= lands - 4 ? Buttons.Guard : Buttons.None };
        d.Run(lands + 8);
        Assert.Equal(BlowResult.Parried, Assert.Single(d.Blows).Result);
        Assert.Empty(d.Hurt);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Staggered));
        Assert.Equal(Locomotion.MaxStamina, d.Ben.Predicted.Stamina);
        // There is time to strike back before they can do anything.
        int hurt = 0;
        d.Ann.Hurt += (_, amount, _) => hurt += amount;
        (d.AnnDoes, d.BenDoes) = (Keep, t => t == 1 ? Buttons.Attack : Buttons.None);
        d.Run(12);
        Assert.Equal(24, hurt);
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
                int start = 28 - before;
                d.BenDoes = t => dodges ? t == start || t == start + 1 ? Buttons.Dodge : Buttons.None : t >= start ? Buttons.Guard : Buttons.None;
                d.Run(0);
                var blows = new List<BlowResult>();
                d.Ann.HitReceived += (_, _, _, result) => blows.Add(result);
                for (int i = 0; i < 45; i++)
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
        d.S.Control = c => c == d.Ben ? plain(c) with { Y = 1f, Buttons = d.T == 7 ? Buttons.Dodge : Buttons.None } : plain(c);
        d.Run(20);
        Assert.Equal(BlowResult.Dodged, Assert.Single(d.Blows).Result);
        Assert.Empty(d.Hurt);
    }

    [Fact]
    public void A_quick_strike_spoils_a_heavy_one()
    {
        var d = new Duel("stone_spear", "club") { AnnDoes = Tap, BenDoes = t => t is >= 1 and < 16 ? Buttons.Attack : Buttons.None };
        int hurt = 0;
        d.Ann.Hurt += (_, _, _) => hurt++;
        d.Run(17);
        Assert.Equal([16], d.Hurt);
        d.BenDoes = _ => Buttons.None;
        d.Run(20);
        Assert.Equal(0, hurt);
    }

    [Theory]
    [InlineData("stone_spear", true)]
    [InlineData("stone_sword", false)]
    public void A_spear_reaches_further(string with, bool lands)
    {
        var d = new Duel(with, "", 2.8f) { AnnDoes = Tap };
        d.Run(20);
        Assert.Equal(lands ? 1 : 0, d.Blows.Count);
    }

    [Fact]
    public void Armor_takes_away_some_of_each_blow_and_wears_out()
    {
        var d = new Duel("stone_sword", "", 1.5f, "hide_cap", "hide_vest") { AnnDoes = Tap };
        d.Run(20);
        // 24 less 35 percent, rounded up for showing.
        Assert.Equal([16], d.Hurt);
        Assert.InRange(d.Ben.Vitals!.Value.Health, 84.3f, 85f);
        Assert.Equal(1, d.Ben.Pack.Worn[0].Wear);
        Assert.Equal(1, d.Ben.Pack.Worn[1].Wear);
    }

    [Fact]
    public void Someone_out_of_breath_strikes_half_as_hard_and_never_heavily()
    {
        var d = new Duel("stone_sword", "");
        var plain = d.S.Control!;
        // Back and forth until there is no breath left
        d.S.Control = c => c == d.Ann ? plain(c) with { X = d.T / 15 % 2 == 0 ? 1f : -1f, Buttons = Buttons.Sprint } : plain(c);
        for (int i = 0; i < 20 && !d.Ann.Predicted.Has(MoveFlags.Exhausted); i++)
            d.Run(30);
        Assert.True(d.Ann.Predicted.Has(MoveFlags.Exhausted));
        d.S.Control = plain;
        d.Ben.Teleport(d.Ann.Predicted.Position.X + 1.5f, d.Ann.Predicted.Position.Z);
        d.Run(4);
        d.AnnDoes = t => t < 28 ? Buttons.Attack : Buttons.None;
        d.Run(36);
        Assert.Equal(BlowResult.Hit, Assert.Single(d.Blows).Result);
        Assert.Equal([12], d.Hurt);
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
