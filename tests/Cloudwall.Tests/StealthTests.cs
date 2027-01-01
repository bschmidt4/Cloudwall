using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Staying low, getting near animals and enemies like that, and strikes out of a run.</summary>
public class StealthTests
{
    private static readonly GameData Data = LivingTests.Real;

    private static MoveState Standing(int swing = 20, bool fists = false) => new() { Flags = MoveFlags.Grounded, SwingTicks = (byte)swing, Guard = fists ? Guard.None : Guard.Weapon, Fists = fists };

    private static int Do(ref MoveState s, int ticks, float ahead, Buttons buttons, ICollisionWorld? world = null, Action<MoveState>? each = null)
    {
        int strikes = 0;
        for (int i = 0; i < ticks; i++)
        {
            strikes += Locomotion.Step(ref s, PlayerInput.Create(1, 0, ahead, 0f, buttons), world ?? Floor(), new FrameTable(), 0) ? 1 : 0;
            each?.Invoke(s);
        }
        return strikes;
    }

    /// <summary>Level ground that may end somewhere.</summary>
    private static BoxCollision Floor(float ends = -90f) => new((new(-50, -1, ends), new(50, 0, 50)));

    [Fact]
    public void Whoever_crouches_is_slow_and_gets_up_to_run_or_jump()
    {
        var s = Standing();
        Do(ref s, 30, 1f, Buttons.Crouch);
        Assert.True(s.Crouching);
        Assert.Equal(Locomotion.CrouchSpeed, new Vector2(s.Velocity.X, s.Velocity.Z).Length(), 1);
        Do(ref s, 20, 1f, Buttons.Crouch | Buttons.Sprint);
        Assert.False(s.Crouching);
        Assert.InRange(new Vector2(s.Velocity.X, s.Velocity.Z).Length(), 7f, 8f);
        Do(ref s, 30, 0f, Buttons.Crouch);
        Assert.True(s.Crouching);
        // They stay low while they strike, or whatever they sneaked up to would see it coming.
        Assert.Equal(1, Do(ref s, 1, 0f, Buttons.Crouch | Buttons.Attack) + Do(ref s, 20, 0f, Buttons.Crouch, each: m => Assert.True(m.Crouching)));
        Do(ref s, 40, 0f, Buttons.Crouch);
        Do(ref s, 2, 0f, Buttons.Crouch | Buttons.Jump);
        Assert.False(s.Crouching || s.Grounded);
    }

    [Theory]
    [InlineData(Buttons.Attack, Strike.Sweep, false)]
    [InlineData(Buttons.Thrust, Strike.Lunge, false)]
    [InlineData(Buttons.Overhead, Strike.Leap, false)]
    [InlineData(Buttons.Attack, Strike.Lunge, true)]
    [InlineData(Buttons.Overhead, Strike.Lunge, true)]
    public void A_strike_from_a_run_goes_far_and_takes_longer(Buttons key, Strike strike, bool fists)
    {
        foreach (int swing in fists ? new[] { 13 } : [15, 21, 30, 43])
        {
            var s = Standing(swing, fists);
            Do(ref s, 30, 1f, Buttons.Sprint);
            float from = s.Position.Z, high = 0f;
            int air = 0, landed = -1, i = 0;
            Do(ref s, 1, 1f, Buttons.Sprint | key);
            Assert.Equal(strike, s.Strike);
            Assert.Equal(1, Do(ref s, strike.LandTicks(swing), 0f, Buttons.None, each: m =>
            {
                i++;
                high = MathF.Max(high, m.Position.Y);
                air += m.Grounded ? 0 : 1;
                if (m.Rests > 0 && landed < 0)
                    landed = i;
            }));
            Assert.Equal(strike.LandTicks(swing), landed);
            Assert.InRange(from - s.Position.Z, 1.8f, 11f);
            bool leaps = strike == Strike.Leap || fists;
            Assert.InRange(high, leaps ? 0.2f : 0f, leaps ? 1.3f : 0.01f);
            // Down again when it lands, or a moment after that
            Assert.InRange(air, leaps ? 7 : 0, leaps ? 18 : 0);
            Do(ref s, 3, 0f, Buttons.None);
            Assert.True(s.Grounded);
            Assert.True(strike.RestTicks(swing) > strike.Base().RestTicks(swing));
            Assert.Equal(strike == Strike.Leap, s.Has(MoveFlags.Heavy));
            // They come to a halt, and can't do anything else before it is over.
            Do(ref s, strike.RestTicks(swing) - 6, 1f, Buttons.Guard | Buttons.Sprint);
            Assert.False(s.Has(MoveFlags.Guarding) || s.Has(MoveFlags.Sprinting));
            Assert.InRange(MathF.Abs(s.Velocity.Z), 0f, 1f);
        }
    }

    [Fact]
    public void Only_a_run_makes_a_strike_one_of_those()
    {
        var s = Standing();
        Do(ref s, 30, 1f, Buttons.None);
        Do(ref s, 1, 1f, Buttons.Attack);
        Assert.Equal(Strike.Slash, s.Strike);
        s = Standing();
        // Not before they are fast
        Do(ref s, 1, 1f, Buttons.Sprint | Buttons.Thrust);
        Assert.Equal(Strike.Thrust, s.Strike);
        s = Standing();
        s.Stamina = 50;
        Do(ref s, 30, 1f, Buttons.Sprint);
        Do(ref s, 1, 1f, Buttons.Sprint | Buttons.Overhead);
        Assert.Equal(Strike.Overhead, s.Strike);
    }

    [Theory]
    [InlineData(Buttons.Attack)]
    [InlineData(Buttons.Thrust)]
    [InlineData(Buttons.Overhead)]
    public void Nobody_strikes_themselves_off_an_island(Buttons key)
    {
        for (float ends = -11f; ends > -15f; ends -= 0.37f)
        {
            var world = Floor(ends);
            var s = Standing(21);
            while (s.Position.Z > -8f)
                Do(ref s, 1, 1f, Buttons.Sprint, world);
            Do(ref s, 1, 1f, Buttons.Sprint | key, world);
            Do(ref s, 90, 0f, Buttons.None, world);
            Assert.True(s.Grounded && s.Position.Y > -0.1f, $"{key} {ends}: {s.Position}");
        }
    }

    [Fact]
    public void Others_see_who_crouches_and_every_strike()
    {
        foreach (var also in new[] { MoveFlags.None, MoveFlags.Winding, MoveFlags.Guarding, MoveFlags.Staggered })
        {
            var flags = MoveFlags.Grounded | MoveFlags.Crouching | also;
            Assert.Equal(flags, MoveState.FromSeen(new MoveState { Flags = flags }.Seen));
        }
        foreach (var strike in Enum.GetValues<Strike>())
            foreach (var phase in new[] { StrikePhase.Raises, StrikePhase.Falls, StrikePhase.Follows })
                for (byte swing = 8; swing < 55; swing++)
                {
                    var (s, p, w) = Strikes.Unpack(Strikes.Pack(strike, phase, swing));
                    Assert.Equal((strike, phase), (s, p));
                    Assert.InRange(w - swing, -4, 4);
                }
        Assert.Equal(StrikePhase.None, Strikes.Unpack(0).Phase);
        for (int i = 0; i < 256; i++)
            Assert.InRange(Strikes.Unpack((byte)i).Strike, Strike.Slash, Strike.Leap);
    }

    // --- Who notices them -----------------------------------------------------------------------

    private static readonly Vector3 Field = CombatTests.Field;
    private static CreatureRules Rules(CreatureKind kind) => Data.Animals!.Kinds.Single(k => k.Kind == kind);

    /// <summary>From how near one notices someone who comes straight at it, in meters.</summary>
    /// <param name="from">0 from in front, and half a turn from behind.</param>
    private static float NoticedAt(CreatureKind kind, float from, bool sneaks, bool grass = false)
    {
        var creatures = new WorldCreatures(new TerrainMap(GatherTests.Land), Data.Animals! with { Kinds = [] }, (_, _) => false);
        for (float away = 30f; away > 0.1f; away -= 0.1f)
        {
            uint tick = 1;
            var c = creatures.Add(Rules(kind), new(Field.X, Field.Z), tick);
            c.Trail.Add(Leg.Standing(tick, new(Field.X, Field.Z), 0f));
            c.Until = 1000;
            (float sin, float cos) = MathF.SinCos(from);
            var who = new WorldCreatures.Person(7, Field + new Vector3(-sin, 0f, -cos) * away, Sneaks: sneaks, InGrass: grass);
            for (; tick < 8; tick++)
                creatures.Update(tick, [who.At], [who], [who]);
            bool noticed = c.RunsSince != 0 || c.Mood != WorldCreatures.Mood.Calm;
            creatures.TakeAway(c, tick);
            if (noticed)
                return away;
        }
        return 0f;
    }

    [Theory]
    [InlineData(CreatureKind.Rabbit)]
    [InlineData(CreatureKind.Horse)]
    [InlineData(CreatureKind.Boar)]
    [InlineData(CreatureKind.Scorpion)]
    public void Animals_notice_whoever_sneaks_much_later(CreatureKind kind)
    {
        float alarm = Rules(kind).Alarm, upright = NoticedAt(kind, 0f, false), behind = NoticedAt(kind, MathF.PI, false);
        // Upright it makes no difference where they come from.
        Assert.Equal(alarm, upright, 0.2f);
        Assert.Equal(alarm, behind, 0.2f);
        Assert.Equal(alarm * 0.5f, NoticedAt(kind, 0f, true), 0.2f);
        Assert.Equal(alarm * 0.1f, NoticedAt(kind, MathF.PI, true), 0.2f);
        Assert.Equal(alarm * 0.06f, NoticedAt(kind, MathF.PI, true, grass: true), 0.2f);
        // Near enough for a blow, even where there is no grass
        Assert.InRange(NoticedAt(kind, MathF.PI, true), 0f, 2f);
    }

    /// <summary>Someone who stands behind an animal with a sword, and strikes it.</summary>
    private static (int Lost, bool Runs, List<BlowNews> Blows) Struck(CreatureKind kind, bool crouches, Buttons key = Buttons.Attack, string weapon = "stone_sword", float away = 1.6f, int strikes = 1)
    {
        var s = new GatherTests.Session(Field, data: Data);
        var ann = s.Join("Ann");
        ann.GiveItem(Data.Find(weapon)!.Index, 1);
        if (weapon == "bow")
            ann.GiveItem(Data.Find("arrow")!.Index, 10);
        var low = crouches ? Buttons.Crouch : Buttons.None;
        s.Control = _ => (0f, 0f, 0f, low);
        s.Run(25);
        List<BlowNews> blows = [];
        ann.BlowSeen += blows.Add;
        var at = new Vector2(ann.Predicted.Position.X, ann.Predicted.Position.Z - away);
        var c = s.Server.Creatures!.Add(Rules(kind), at, s.Server.CurrentTick);
        // It looks the other way, and has just found something to eat.
        c.Trail.Add(Leg.Standing(s.Server.CurrentTick, at, 0f));
        c.Until = s.Server.CurrentTick + 1000;
        int most = c.Health, t = 0;
        s.Run(3);
        if (weapon == "bow")
        {
            (float yaw, float pitch) = BowTests.Aim(ann.Predicted.Position, new(at.X, ann.Predicted.Position.Y + 0.7f, at.Y), default, Data.Find("bow")!.Bow!.Speed);
            s.Pitch = _ => pitch;
            s.Control = _ => (0f, 0f, yaw, low | (t < 45 ? key : Buttons.None));
        }
        else
            s.Control = _ => (0f, 0f, 0f, low | (t % 60 == 0 ? key : Buttons.None));
        for (; t < 60 * strikes; t++)
            s.Run(1);
        return (most - c.Health, c.RunsSince != 0 || c.Mood != WorldCreatures.Mood.Calm, blows);
    }

    [Fact]
    public void A_blow_out_of_nowhere_does_three_times_as_much_but_only_once()
    {
        var plain = Struck(CreatureKind.Bear, false);
        var sneaked = Struck(CreatureKind.Bear, true);
        Assert.InRange(plain.Lost, 10, 60);
        Assert.InRange(sneaked.Lost / (float)plain.Lost, 2.9f, 3.1f);
        Assert.Equal(BlowResult.Hit, Assert.Single(plain.Blows, b => b.By != 0).Result);
        Assert.Equal(BlowResult.Surprised, Assert.Single(sneaked.Blows, b => b.By != 0).Result);
        // From then on it knows that someone is there, however low they stay.
        Assert.True(sneaked.Runs);
        Assert.All(Struck(CreatureKind.Bear, true, strikes: 3).Blows.Where(b => b.By != 0).Skip(1), b => Assert.NotEqual(BlowResult.Surprised, b.Result));
        // A harmless one runs as well, and a small one is dead at once.
        Assert.True(Struck(CreatureKind.Horse, true).Runs);
        Assert.InRange(Struck(CreatureKind.Rabbit, true).Lost, 10, 1000);
    }

    [Fact]
    public void An_arrow_out_of_nowhere_does_twice_as_much()
    {
        var plain = Struck(CreatureKind.Bear, false, weapon: "bow", away: 12f);
        var sneaked = Struck(CreatureKind.Bear, true, weapon: "bow", away: 12f);
        Assert.InRange(plain.Lost, 5, 100);
        Assert.InRange(sneaked.Lost / (float)plain.Lost, 1.9f, 2.1f);
        Assert.Equal(BlowResult.Surprised, Assert.Single(sneaked.Blows, b => b.By != 0).Result);
    }

    [Theory]
    [InlineData(Buttons.Attack, Strike.Sweep)]
    [InlineData(Buttons.Thrust, Strike.Lunge)]
    [InlineData(Buttons.Overhead, Strike.Leap)]
    public void A_strike_from_a_run_hits_harder_and_whoever_hits_is_ready_sooner(Buttons key, Strike strike)
    {
        (int Lost, int Rests) Runs(float away, bool there = true)
        {
            var s = new GatherTests.Session(Field, data: Data);
            var ann = s.Join("Ann");
            ann.GiveItem(Data.Find("stone_sword")!.Index, 1);
            s.Run(25);
            var me = ann.Predicted.Position;
            var at = new Vector2(me.X + (there ? 0f : 40f), me.Z - 12f);
            var c = s.Server.Creatures!.Add(Rules(CreatureKind.Bear), at, s.Server.CurrentTick);
            c.Trail.Add(Leg.Standing(s.Server.CurrentTick, at, 0f));
            (c.Until, c.Busy) = (uint.MaxValue, uint.MaxValue);
            int most = c.Health, rests = 0;
            bool asked = false;
            s.Control = a =>
            {
                float left = a.Predicted.Position.Z - (me.Z - 12f);
                bool now = !asked && left < away;
                asked |= now;
                return (0f, asked ? 0f : 1f, 0f, asked ? now ? key | Buttons.Sprint : Buttons.None : Buttons.Sprint);
            };
            for (int i = 0; i < 130; i++)
            {
                s.Run(1);
                rests += ann.Predicted.Rests > 0 ? 1 : 0;
                if (asked && ann.Predicted.Committed)
                    Assert.Equal(strike, ann.Predicted.Strike);
            }
            return (most - c.Health, rests);
        }
        int swing = Data.Find("stone_sword")!.Weapon!.Ticks;
        var hit = Runs(strike == Strike.Leap ? 6f : 4.5f);
        var missed = Runs(5f, there: false);
        Assert.Equal(Data.Find("stone_sword")!.Weapon!.DamageOf(strike), hit.Lost, 1f);
        Assert.True(Data.Find("stone_sword")!.Weapon!.DamageOf(strike) > Data.Find("stone_sword")!.Weapon!.DamageOf(strike.Base()) * 1.2f);
        Assert.Equal(0, missed.Lost);
        Assert.InRange(missed.Rests, strike.RestTicks(swing) - 2, strike.RestTicks(swing) + 2);
        Assert.InRange(hit.Rests, 5, missed.Rests - 5);
    }
}
