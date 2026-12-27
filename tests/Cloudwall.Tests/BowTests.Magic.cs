using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Staffs.</summary>
public sealed partial class BowTests
{
    private static Range Staff(string staff, float away = Away, int delay = 1, bool predicts = false)
    {
        var r = new Range(away, arrows: 0, delay: delay, predicts: predicts);
        if (Item(staff).Spell!.Bolt is { } bolt)
            r.Speed = bolt.Speed;
        r.Ann.GiveItem(Item(staff).Index, 1);
        r.Ann.Hold(1);
        r.S.Run(15);
        return r;
    }

    private static Func<int, Buttons> Press(int at = 2) => t => t == at ? Buttons.Attack : Buttons.None;

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_bolt_of_fire_hits_who_it_is_aimed_at_and_costs_stamina_and_wear(int delay)
    {
        var r = Staff("staff_fire", delay: delay);
        r.Leads = true;
        // Held down, it is still only one.
        r.AnnDoes = t => t >= 2 ? Buttons.Attack : Buttons.None;
        r.Run(40);
        Assert.Equal([BlowResult.Hit], r.Blows);
        // Then the grass around them burns.
        Assert.Equal(45, r.Hurt[0]);
        Assert.All(r.Hurt.Skip(1), h => Assert.Equal(3, h));
        Assert.Equal(1, r.Ann.Pack.Slots[1].Wear);
    }

    [Fact]
    public void A_staff_needs_breath_and_rest()
    {
        var r = Staff("staff_wind", predicts: true);
        var spells = new List<Spell>();
        r.Ann.SpellCast += (_, spell, _, _, _) => spells.Add(spell);
        // Pressed again and again
        r.AnnDoes = t => t % 4 < 2 ? Buttons.Attack : Buttons.None;
        r.Run(70);
        Assert.Single(spells);
        r.Run(20);
        Assert.Equal(2, spells.Count);
        r.S.Server.Exhaust(r.Ann.LocalId);
        r.Run(30);
        Assert.Equal(2, spells.Count);
        Assert.Equal(2, r.Ann.Pack.Slots[1].Wear);
    }

    [Theory]
    [InlineData(4f, true)]
    [InlineData(14f, false)]
    public void A_gust_throws_back_whoever_is_near_and_in_front(float away, bool thrown)
    {
        var r = Staff("staff_wind", away: away);
        var before = r.Ben.Predicted.Position;
        r.AnnDoes = Press();
        r.Run(60);
        float moved = Vector3.Distance(before, r.Ben.Predicted.Position);
        Assert.True(thrown ? moved > 3f : moved < 0.1f, $"moved {moved}");
        Assert.Empty(r.Hurt);
    }

    [Fact]
    public void A_gust_does_nothing_behind_a_wall()
    {
        var r = Staff("staff_wind", away: 4f);
        var before = r.Ben.Predicted.Position;
        r.S.Wall = (from, to) => (from.Z - Field.Z + 2f) * (to.Z - Field.Z + 2f) < 0f;
        r.AnnDoes = Press();
        r.Run(60);
        Assert.True(Vector3.Distance(before, r.Ben.Predicted.Position) < 0.1f);
    }

    [Fact]
    public void A_gust_turns_an_arrow_back()
    {
        var r = new Range(20f, arrows: 5, predicts: true);
        r.Ben.GiveItem(Item("staff_wind").Index, 1);
        r.S.Run(10);
        r.Ben.Hold(Enumerable.Range(0, 8).First(i => r.Ben.Pack.Slots[i] is { Empty: false } s && Data.Items[s.Item].Spell != null));
        r.S.Run(10);
        int seen = 0;
        r.Ben.SpellCast += (_, _, _, _, _) => seen++;
        r.AnnDoes = Draw(40);
        // Once the arrow is close
        r.BenDoes = _ => (0f, r.Ben.Arrows.Any(a => Vector3.Distance(a.Flight.At(r.Ben.ServerTick(r.S.Now)), r.Ben.Here) < 9f) ? Buttons.Attack : Buttons.None);
        r.Run(120);
        Assert.Equal(1, seen);
        Assert.Empty(r.Hurt);
    }

    [Fact]
    public void A_ward_takes_blows_for_everyone_in_it_until_it_has_had_enough()
    {
        var r = Staff("staff_fire", away: 12f);
        r.Ben.GiveItem(Item("staff_ward").Index, 1);
        r.S.Run(10);
        r.Ben.Hold(Enumerable.Range(0, 8).First(i => r.Ben.Pack.Slots[i] is { Empty: false } s && Data.Items[s.Item].Spell != null));
        r.S.Run(10);
        var left = new List<float>();
        var blows = new List<BlowResult>();
        var hurt = new List<int>();
        r.Ann.WardStruck += (_, share) => left.Add(MathF.Round(share, 2));
        r.BenDoes = t => (0f, t == 2 ? Buttons.Attack : Buttons.None);
        r.Run(20);
        for (int i = 0; i < 4; i++)
        {
            r.S.Server.Refresh(r.Ann.LocalId);
            r.AnnDoes = Press();
            r.Run(45);
            blows.AddRange(r.Blows);
            hurt.AddRange(r.Hurt);
        }
        // Four times 45 is 180, and it takes 150.
        Assert.Equal([BlowResult.Warded, BlowResult.Warded, BlowResult.Warded, BlowResult.Hit], blows);
        // Once it is gone, so is what kept the burning grass off.
        Assert.Equal(30, hurt[0]);
        Assert.All(hurt.Skip(1), h => Assert.Equal(3, h));
        Assert.Equal([0.7f, 0.4f, 0.1f, 0f], left);
    }

    [Fact]
    public void A_ward_ends_by_itself()
    {
        var r = Staff("staff_ward");
        r.AnnDoes = Press();
        r.Run(20);
        Assert.Equal(1, r.S.Server.WardCount);
        r.Run(12 * SimConfig.TickRate);
        Assert.Equal(0, r.S.Server.WardCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void A_leap_goes_eight_meters_without_any_correction(int delay)
    {
        var r = Staff("staff_leap", delay: delay, predicts: true);
        r.S.Run(60);
        var before = r.Ann.Predicted.Position;
        int corrections = r.Ann.Corrections;
        r.AnnDoes = Press();
        r.Run(40);
        var moved = r.Ann.Predicted.Position - before;
        Assert.Equal(8f, new Vector2(moved.X, moved.Z).Length(), 0.3f);
        Assert.True(Vector3.Distance(r.Ann.Predicted.Position, r.S.Server.StateOf(r.Ann.LocalId)!.Value.Position) < 0.05f);
        Assert.Equal(corrections, r.Ann.Corrections);
    }

    [Fact]
    public void Nobody_leaps_through_a_wall()
    {
        var r = Staff("staff_leap");
        var before = r.Ann.Predicted.Position;
        r.S.Wall = (from, to) => (from.Z - Field.Z + 3f) * (to.Z - Field.Z + 3f) < 0f;
        r.AnnDoes = Press();
        r.Run(40);
        float moved = Vector3.Distance(r.S.Server.StateOf(r.Ann.LocalId)!.Value.Position, before);
        Assert.InRange(moved, 1f, 3f);
    }

    [Fact]
    public void A_leap_saves_nobody_from_a_fall()
    {
        // On the way down, just before the ground
        var s = new MoveState { Position = new Vector3(0f, 3f, 0f), Velocity = new Vector3(0f, -25f, 0f), Spell = Spell.Blink, SpellCost = 1000, SpellReach = 80, SpellRest = 45 };
        Locomotion.Step(ref s, PlayerInput.Create(1, 0, 0, 0f, Buttons.Attack, 0f), new FlatCollision(), new FrameTable(), 1);
        Assert.True(s.Position.Z < -7.5f);
        Assert.True(s.Velocity.Y < -24f);
        Assert.False(s.Grounded);
    }

    [Fact]
    public void A_leap_in_the_moment_of_landing_comes_after_the_landing()
    {
        var s = new MoveState { Position = new Vector3(0f, 0.3f, 0f), Velocity = new Vector3(0f, -25f, 0f), Spell = Spell.Blink, SpellCost = 1000, SpellReach = 80, SpellRest = 45 };
        var frames = new FrameTable();
        var press = PlayerInput.Create(1, 0, 0, 0f, Buttons.Attack, 0f);
        Assert.False(Locomotion.Step(ref s, press, new FlatCollision(), frames, 1));
        // This is what the server goes by to see that someone fell.
        Assert.True(s.Grounded);
        Assert.True(Locomotion.Step(ref s, press, new FlatCollision(), frames, 2));
        Assert.True(s.Position.Z < -7.5f);
    }

    [Theory]
    [InlineData("down")]
    [InlineData("dazed")]
    [InlineData("sword")]
    [InlineData("bow")]
    public void A_button_that_stays_down_uses_a_staff_only_once(string between)
    {
        var s = new MoveState { Stamina = 3000, Spell = Spell.Gust, SpellCost = 100, SpellRest = 5 };
        s.Set(MoveFlags.Grounded, true);
        var frames = new FrameTable();
        int uses = 0;
        void Run(int ticks, Buttons buttons)
        {
            for (int i = 0; i < ticks; i++)
                uses += Locomotion.Step(ref s, PlayerInput.Create(1, 0, 0, 0f, buttons, 0f), new FlatCollision(), frames, 1) && s.Spell != Spell.None ? 1 : 0;
        }
        Run(3, Buttons.Attack);
        Assert.Equal(1, uses);
        var staff = s.Spell;
        if (between == "down")
            s.Down = 20;
        else if (between == "dazed")
            s.Stagger = 20;
        else
            (s.Spell, s.SwingTicks, s.DrawTicks) = (Spell.None, between == "sword" ? (byte)20 : (byte)0, between == "bow" ? (byte)30 : (byte)0);
        Run(22, Buttons.Attack);
        (s.Spell, s.SwingTicks, s.DrawTicks) = (staff, 0, 0);
        Run(40, Buttons.Attack);
        Assert.Equal(1, uses);
        Run(1, Buttons.None);
        Run(1, Buttons.Attack);
        Assert.Equal(2, uses);
    }

    [Fact]
    public void A_click_right_after_changing_staffs_does_what_the_new_one_does()
    {
        var r = Staff("staff_leap", delay: 4, predicts: true);
        r.Ann.GiveItem(Item("staff_wind").Index, 1);
        r.S.Run(20);
        var spells = new List<Spell>();
        r.Ann.SpellCast += (_, spell, _, _, _) => spells.Add(spell);
        var before = r.Ann.Predicted.Position;
        r.Ann.Hold(2);
        r.AnnDoes = _ => Buttons.Attack;
        float furthest = 0f;
        for (int i = 0; i < 30; i++)
        {
            r.Run(1);
            furthest = MathF.Max(furthest, Vector3.Distance(before, r.Ann.Predicted.Position));
        }
        Assert.Equal([Spell.Gust], spells);
        Assert.True(furthest < 0.5f, $"moved {furthest}");
        Assert.Equal((0, 1), (r.Ann.Pack.Slots[1].Wear, r.Ann.Pack.Slots[2].Wear));
    }

    [Fact]
    public void Holding_the_button_while_taking_a_staff_in_hand_does_not_use_it()
    {
        var r = Staff("staff_leap", delay: 4, predicts: true);
        r.Ann.GiveItem(Item("stone_axe").Index, 1);
        r.S.Run(20);
        r.Ann.Hold(2);
        r.S.Run(20);
        int casts = 0;
        r.Ann.SpellCast += (_, _, _, _, _) => casts++;
        r.AnnDoes = _ => Buttons.Attack;
        r.Run(50);
        r.Ann.Hold(1);
        r.Run(90);
        Assert.Equal(0, casts);
        Assert.Equal(0, r.Ann.Pack.Slots[1].Wear);
        // Nor does passing it by on the way to something else and back, faster than the server can answer
        r.Ann.Hold(2);
        r.Run(2);
        r.Ann.Hold(1);
        r.Run(60);
        Assert.Equal(0, casts);
        r.AnnDoes = t => t < 3 ? Buttons.None : Buttons.Attack;
        r.Run(60);
        Assert.Equal(1, casts);
        // Still down from that use
        r.AnnDoes = _ => Buttons.Attack;
        r.Ann.Hold(2);
        r.Run(2);
        r.Ann.Hold(1);
        r.Run(60);
        Assert.Equal(1, casts);
        Assert.Equal(1, r.Ann.Pack.Slots[1].Wear);
    }

    [Fact]
    public void Whoever_comes_near_a_ward_sees_it()
    {
        var r = Staff("staff_ward", away: 14f);
        r.S.Server.MoveTo(r.Ben.LocalId, Field + new Vector3(0f, 0f, -130f));
        r.S.Run(20);
        var seen = new List<(float Seconds, bool Stood)>();
        float left = 0f;
        r.Ben.WardRaised += (_, _, _, _, seconds, stood) => seen.Add((seconds, stood));
        r.Ben.WardStruck += (_, share) => left = share;
        r.AnnDoes = Press();
        r.Run(90);
        Assert.Equal(1, r.S.Server.WardCount);
        Assert.Empty(seen);
        r.S.Server.MoveTo(r.Ben.LocalId, Field + new Vector3(0f, 0f, -14f));
        r.Run(60);
        var (seconds, stood) = Assert.Single(seen);
        Assert.InRange(seconds, 6f, 10f);
        Assert.True(stood);
        Assert.Equal(1f, left);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fire_burns_wood_but_not_from_where_nobody_can_be_hurt(bool safe)
    {
        var start = GatherTests.Land.Starts[0];
        Vector3 field = !safe ? Field : new Vector3(start.X, new TerrainMap(GatherTests.Land).HeightAt(start.X, start.Z) + 0.1f, start.Z);
        var r = new Range(30f, arrows: 0, at: field) { Speed = Item("staff_fire").Spell!.Speed };
        r.Ann.GiveItem(Item("staff_fire").Index, 1);
        r.Ann.Hold(1);
        r.S.Run(15);
        PieceKind Of(string id) => Data.PieceOf(Item(id))!;
        var origin = field + new Vector3(-1.5f, 0.1f, -10f);
        r.S.Server.AddBuilding(origin, 0f, [(Of("stone_foundation"), new Place(0, 0, 0)), (Of("wood_wall"), new Place(0, 0, 1))], "ben");
        r.S.Run(40);
        r.S.Wall = (_, to) => MathF.Abs(to.Z - (origin.Z + 3f)) < 0.3f && MathF.Abs(to.X - field.X) < 1.5f && to.Y < field.Y + 3f;
        r.Target = () => origin + new Vector3(1.5f, 1.5f, 3f);
        uint wall = r.Ben.Builds!.Buildings.Values.Single().Pieces.Single(p => p.Shape == PieceShape.Wall).Id;
        r.AnnDoes = Press();
        r.Run(40);
        Assert.Equal(safe ? 0 : 0.02, r.S.Server.WornOf(wall), 0.001);
        Assert.Equal(1, r.Ann.Pack.Slots[1].Wear);
        Assert.Empty(r.Hurt);
    }

    [Theory]
    [InlineData("\"does\": \"bolt\"", "\"does\": \"none\"")]
    [InlineData("\"does\": \"blink\"", "\"does\": \"3\"")]
    [InlineData("\"rest\": 8", "\"rest\": 9")]
    [InlineData("\"reach\": 8 }", "\"reach\": 20 }")]
    public void A_staff_that_cannot_work_is_refused(string right, string wrong)
    {
        Assert.Contains(right, Data.ItemsText);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText.Replace(right, wrong), Data.RulesText, Data.RecipesText, Data.PiecesText));
    }
}
