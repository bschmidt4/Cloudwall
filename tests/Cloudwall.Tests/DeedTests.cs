using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What strange fruits teach beyond the first eleven, and what sets it off.</summary>
public sealed class DeedTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static GiftRules Rules => Data.Gifts!;
    private static Vector3 Field => CombatTests.Field;

    private static Gift A(Spell deed, Way way = Way.Quick, Cue cue = Cue.Press) => new(deed, way, Price.Food, Flaw.Noise, 128, 128, 0, 0, cue);

    private static (Session S, ClientSession Ann, ClientSession Ben) Two(Gift gift, float away, int delay = 1)
    {
        var s = new Session(Field, data: Data, delay: delay) { Predicts = true };
        var ann = s.Join("Ann");
        var ben = s.Join("Ben");
        s.Server.Teach(ann.LocalId, gift);
        ben.Teleport(Field.X, Field.Z - away);
        s.Run(30);
        return (s, ann, ben);
    }

    private static void Use(Session s, ClientSession who, int ticks, float y = 0f)
    {
        int t = 0;
        s.Control = c => c != who ? (0f, 0f, 0f, Buttons.None) : (0f, y, 0f, t++ is 2 or 3 ? Buttons.Gift : Buttons.None);
        s.Run(ticks);
        s.Control = null;
    }

    private static float Health(Session s, ClientSession of) => s.Server.VitalsOf(of.LocalId).Health;

    // --- What there is --------------------------------------------------------------------------

    [Fact]
    public void There_are_more_than_a_thousand_new_ones_that_differ_in_play()
    {
        int fresh = Gift.Kinds.Sum(k => k.Value.Count(v => k.Key > Spell.Mend || v.Cue != Cue.Press || v.Way == Way.Wide));
        TestContext.Current.TestOutputHelper?.WriteLine($"{fresh} new ones, {Gift.Kinds.Sum(k => k.Value.Length)} in all");
        Assert.InRange(fresh, 1000, 3000);
        Assert.Equal(Deed.All.Count, Rules.Deeds.Length);
        Assert.All(Deed.All.Keys, d => Assert.True((byte)d < (byte)Spell.Hexed));
        // Nobody could tell two apart that are told in the same words.
        var told = Gift.Kinds.SelectMany(k => k.Value.Select(v => new Gift(k.Key, v.Way, Price.Breath, Flaw.Noise, 128, 128, 0, 0, v.Cue).Tells(Rules))).ToList();
        Assert.Equal(told.Count, told.Distinct().Count());
        Assert.All(told, t => Assert.DoesNotContain("{", t));
    }

    [Fact]
    public void The_rarer_ones_are_rarer()
    {
        var random = new Random(5);
        var got = Enumerable.Range(0, 4000).Select(_ => Deed.Of(Gift.Roll([], Rules, random.Next).Deed)!.Nature).CountBy(n => n).ToDictionary();
        Assert.True(got[Nature.Element] < got[Nature.Force] && got[Nature.Force] < got[Nature.Mind] && got[Nature.Mind] < got[Nature.Body]);
        Assert.InRange(got[Nature.Element], 200, 360);
    }

    [Fact]
    public void None_kills_someone_unhurt_at_once()
    {
        foreach (var (deed, kinds) in Gift.Kinds)
            foreach (var (way, cue) in kinds)
            {
                var kind = new Gift(deed, way, Price.Breath, Flaw.Noise, 255, 255, 0, 0, cue).KindBy(Rules)!;
                bool stays = Deed.Of(deed)!.Shape is DeedShape.Field or DeedShape.Far or DeedShape.Cloak;
                float all = (kind.Hurts + (deed == Spell.Bolt ? kind.Strength : 0f)) * (stays ? Deed.MostHits : 1) * (way == Way.Echoing ? 2f : 1f) * (deed is Spell.Firering or Spell.Firewall ? Gift.Worse : 1f);
                Assert.True(all < 90f, $"{deed} {way} {cue} does {all}");
                // Whoever is held gets away before it can happen again.
                Assert.InRange(kind.Holds, 0f, 25f);
                Assert.True(Deed.Of(deed)!.Hex is not (Hex.Frozen or Hex.Rooted or Hex.Adrift or Hex.Confused) || kind.Holds < 6f, $"{deed} {way} holds {kind.Holds}");
            }
    }

    [Fact]
    public void Powers_from_older_saves_still_work()
    {
        var old = new Gift(Spell.Quake, Way.Echoing, Price.Water, Flaw.Lightning, 7, 200, 3, 9);
        Assert.Equal(old, Gift.Parse(old.ToText()[..16]));
        Assert.Equal(old with { Cue = Cue.Third }, Gift.Parse((old with { Cue = Cue.Third }).ToText()));
        Assert.Null(Gift.Parse((old with { Cue = Cue.Struck }).ToText()));
    }

    // --- What they do to others -----------------------------------------------------------------

    /// <summary>Everything that is done to others, from where it reaches them.</summary>
    public static TheoryData<Spell> OnOthers => [.. Deed.All.Values.Where(d => d.Tells != "" && d.Shape is not (DeedShape.Self or DeedShape.Move or DeedShape.Trick) && d.Does is not (Spell.Halt or Spell.Moonwell)).Select(d => d.Does)];

    [Theory]
    [MemberData(nameof(OnOthers))]
    public void Each_does_to_others_what_it_says(Spell does)
    {
        var deed = Deed.Of(does)!;
        var kind = A(does).KindBy(Rules)!;
        // With level eyes, what is aimed at a place comes down as far away as it can.
        float away = deed.Shape switch { DeedShape.Cloak => 2.5f, DeedShape.Field => kind.Reach, DeedShape.Aimed or DeedShape.Far => kind.Far, DeedShape.Around => 4f, _ => 6f };
        if (does is Spell.Vortex)
            away -= 3f;
        var (s, ann, ben) = Two(A(does), away);
        // Ben looks at Ann, or nothing could blind them.
        float health = Health(s, ben);
        var from = ben.Predicted.Position;
        var hexes = new HashSet<Hex>();
        var acts = new List<DeedInfo>();
        ben.DeedSeen += acts.Add;
        float moved = 0f, breath = s.Server.StateOf(ben.LocalId)!.Value.Stamina;
        int t = 0;
        s.Control = c => c == ann ? (0f, 0f, 0f, t is 2 or 3 ? Buttons.Gift : Buttons.None) : (0f, t < 2 ? 0.1f : 0f, MathF.PI, Buttons.None);
        for (; t < 150; t++)
        {
            s.Run(1);
            var state = s.Server.StateOf(ben.LocalId)!.Value;
            if (state.HexFor > 0)
                hexes.Add(state.Hex);
            moved = MathF.Max(moved, Vector3.Distance(from, state.Position));
            breath = MathF.Min(breath, state.Stamina);
        }
        Assert.Equal(does, Assert.Single(acts).Deed.Does);
        Assert.Equal(deed.Hex == Hex.None ? [] : [deed.Hex], hexes);
        if (kind.Hurts > 0f)
            Assert.InRange(health - Health(s, ben), 1f, 60f);
        else
            Assert.InRange(health - Health(s, ben), -1f, 25f);
        if (deed.Throws != Throws.None)
            Assert.True(moved > 0.5f, $"moved {moved}");
        if (does == Spell.Sap)
            Assert.True(breath < Locomotion.MaxStamina * 0.6f);
        s.Run(300);
        Assert.Equal(0, s.Server.ActCount);
        Assert.Equal(0, s.Server.StateOf(ben.LocalId)!.Value.HexFor);
    }

    [Fact]
    public void Nothing_holds_someone_twice_in_a_row_and_a_blow_breaks_ice()
    {
        var (s, _, ben) = Two(A(Spell.Freeze), 4f);
        Assert.True(s.Server.Curse(ben.LocalId, Hex.Frozen, 2f));
        s.Control = c => c == ben ? (0f, 1f, 0f, Buttons.None) : (0f, 0f, 0f, Buttons.None);
        s.Run(5);
        var held = ben.Predicted.Position;
        s.Run(30);
        Assert.InRange(Vector3.Distance(held, ben.Predicted.Position), 0f, 0.2f);
        Assert.False(s.Server.Curse(ben.LocalId, Hex.Rooted, 2f));
        s.Run(60);
        Assert.True(Vector3.Distance(held, ben.Predicted.Position) > 1f);
        Assert.False(s.Server.Curse(ben.LocalId, Hex.Frozen, 2f));
        s.Run(200);
        Assert.True(s.Server.Curse(ben.LocalId, Hex.Frozen, 2f));
    }

    [Fact]
    public void Mud_and_frost_free_nobody_from_ice_or_roots()
    {
        var (s, _, ben) = Two(A(Spell.Freeze), 4f);
        Assert.True(s.Server.Curse(ben.LocalId, Hex.Rooted, 3f));
        s.Run(80);
        // It would last longer than the roots still do.
        Assert.False(s.Server.Curse(ben.LocalId, Hex.Slowed, 4f));
        Assert.Equal(Hex.Rooted, s.Server.StateOf(ben.LocalId)!.Value.Hex);
        s.Run(30);
        Assert.True(s.Server.Curse(ben.LocalId, Hex.Slowed, 4f));
    }

    [Fact]
    public void A_warning_gives_time_to_walk_away_from_lightning()
    {
        foreach (bool stays in new[] { true, false })
        {
            var (s, ann, ben) = Two(A(Spell.Thunder), 0f);
            float far = ann.GiftKind!.Far;
            ben.Teleport(Field.X, Field.Z - far);
            s.Run(30);
            float health = Health(s, ben);
            int t = 0;
            s.Control = c => c == ann ? (0f, 0f, 0f, t++ is 2 or 3 ? Buttons.Gift : Buttons.None) : (stays || t < 8 ? 0f : 1f, 0f, 0f, stays ? Buttons.None : Buttons.Sprint);
            s.Run(70);
            Assert.Equal(stays, Health(s, ben) < health - 10f);
        }
    }

    // --- What they do to oneself ----------------------------------------------------------------

    public static TheoryData<Spell> OnOneself => [.. Deed.All.Values.Where(d => d.Shape is DeedShape.Self or DeedShape.Move && d.Does != Spell.Slam).Select(d => d.Does)];

    [Theory]
    [MemberData(nameof(OnOneself))]
    public void What_moves_someone_needs_no_corrections(Spell does)
    {
        var (s, ann, _) = Two(A(does), 30f, delay: 4);
        int before = ann.Corrections, t = 0;
        var from = ann.Predicted.Position;
        s.Control = c => c == ann ? (0f, t++ < 60 ? 1f : 0f, 0f, (t is 10 or 11 ? Buttons.Gift : Buttons.None) | (does == Spell.Airstep && t is 2 or 3 or 40 or 41 ? Buttons.Jump : Buttons.None)) : (0f, 0f, 0f, Buttons.None);
        s.Run(180);
        Assert.InRange(ann.Corrections - before, 0, does == Spell.Bounce ? 1 : 0);
        Assert.True(Vector3.Distance(from, ann.Predicted.Position) > (does == Spell.Stone ? 0.5f : 2f));
    }

    [Fact]
    public void Whoever_plunges_down_hits_those_below_and_is_unharmed()
    {
        var (s, ann, ben) = Two(A(Spell.Slam), 2.5f);
        float health = Health(s, ben), own = Health(s, ann);
        s.Server.MoveTo(ann.LocalId, ann.Predicted.Position + new Vector3(0f, 9f, 0f));
        Use(s, ann, 40);
        Assert.InRange(health - Health(s, ben), 10f, 40f);
        Assert.Equal(own, Health(s, ann), 1f);
    }

    [Fact]
    public void Places_are_traded_left_and_returned_to()
    {
        var (s, ann, ben) = Two(A(Spell.Swap), 8f);
        Vector3 mine = ann.Predicted.Position, theirs = ben.Predicted.Position;
        Use(s, ann, 20);
        Assert.InRange(Vector3.Distance(ann.Predicted.Position, theirs), 0f, 0.5f);
        Assert.InRange(Vector3.Distance(ben.Predicted.Position, mine), 0f, 0.5f);

        (s, ann, ben) = Two(A(Spell.Shadow), 8f);
        Use(s, ann, 20);
        Assert.InRange(Vector3.Distance(ann.Predicted.Position, ben.Predicted.Position), 0.5f, 2f);

        (s, ann, _) = Two(A(Spell.Recall), 30f);
        mine = ann.Predicted.Position;
        Use(s, ann, 20);
        Assert.Equal(1, s.Server.ActCount);
        Assert.InRange(Vector3.Distance(mine, ann.Predicted.Position), 0f, 0.5f);
        s.Control = c => (c == ann ? 1f : 0f, 0f, 0f, Buttons.None);
        s.Run(60);
        Assert.True(Vector3.Distance(mine, ann.Predicted.Position) > 4f);
        Use(s, ann, 20);
        Assert.InRange(Vector3.Distance(mine, ann.Predicted.Position), 0f, 0.5f);
        Assert.Equal(0, s.Server.ActCount);

        (s, ann, _) = Two(A(Spell.Rewind), 30f);
        mine = ann.Predicted.Position;
        s.Run(30);
        s.Control = c => (c == ann ? 1f : 0f, 0f, 0f, Buttons.None);
        s.Run(80);
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 60f });
        Use(s, ann, 20);
        Assert.InRange(Vector3.Distance(mine, ann.Predicted.Position), 0f, 1.5f);
        Assert.InRange(Health(s, ann), 75f, 95f);
    }

    // --- By itself ------------------------------------------------------------------------------

    [Fact]
    public void Blows_miss_someone_who_slips_aside_until_that_has_to_rest()
    {
        var (s, ann, ben) = Two(A(Spell.Sidestep, cue: Cue.Struck), 1.2f);
        int slipped = 0, hits = 0;
        ann.SpellCast += (_, spell, _, _, _) => slipped += spell == Spell.Sidestep ? 1 : 0;
        ann.Hurt += (_, _, _) => hits++;
        for (int round = 0; round < 4; round++)
        {
            // Back in front of Ben, who strikes
            s.Server.MoveTo(ann.LocalId, ben.Predicted.Position + new Vector3(0f, 0f, 1.2f));
            s.Run(25);
            int t = 0;
            s.Control = c => c == ben ? (0f, 0f, MathF.PI, t++ is > 2 and < 5 ? Buttons.Attack : Buttons.None) : (0f, 0f, 0f, Buttons.None);
            var from = ann.Predicted.Position;
            s.Run(20);
            Assert.Equal(round < 3, Vector3.Distance(from, ann.Predicted.Position) > 1.5f);
            Assert.Equal(round < 3 ? 0 : 1, hits);
        }
        Assert.Equal(3, slipped);
        // No button does it.
        s.Run(400);
        Use(s, ann, 20);
        Assert.Equal(3, slipped);
    }

    [Fact]
    public void The_third_blow_the_last_breath_and_a_kill_set_powers_off()
    {
        var (s, ann, ben) = Two(A(Spell.Shockwave, cue: Cue.Third), 1.2f);
        var seen = new List<Spell>();
        ann.DeedSeen += d => seen.Add(d.Deed.Does);
        int t = 0;
        s.Control = c => c == ann ? (0f, 0f, 0f, t++ % 20 < 2 ? Buttons.Attack : Buttons.None) : (0f, 0f, 0f, Buttons.None);
        s.Run(75);
        Assert.Equal([Spell.Shockwave], seen);

        (s, ann, ben) = Two(A(Spell.Shade, cue: Cue.Low), 1.2f);
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 27f });
        t = 0;
        s.Control = c => c == ben ? (0f, 0f, MathF.PI, t++ % 20 < 2 ? Buttons.Attack : Buttons.None) : (0f, 0f, 0f, Buttons.None);
        s.Run(50);
        Assert.Equal(Spell.Shade, ann.Predicted.Now);
        float health = Health(s, ann);
        Assert.InRange(health, 15f, 25f);

        (s, ann, ben) = Two(A(Spell.Fury, cue: Cue.Kill), 1.2f);
        s.Server.VitalsOf(ben.LocalId, new Vitals { Health = 2f });
        t = 0;
        s.Control = c => c == ann ? (0f, 0f, 0f, t++ is 2 or 3 ? Buttons.Attack : Buttons.None) : (0f, 0f, 0f, Buttons.None);
        s.Run(20);
        Assert.Equal(Spell.Fury, ann.Predicted.Now);
    }

    [Fact]
    public void Stored_ones_can_be_used_three_times_before_they_rest()
    {
        var (s, ann, _) = Two(A(Spell.Dash, cue: Cue.Stored), 30f);
        int uses = 0;
        ann.SpellCast += (_, _, _, _, _) => uses++;
        for (int i = 0; i < 4; i++)
            Use(s, ann, 35);
        Assert.Equal(3, uses);
        Assert.True(ann.Predicted.GiftWait > 0);
    }
}
