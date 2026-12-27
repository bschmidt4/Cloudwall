using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Drawing a bow, how arrows fly, and what they hit.</summary>
public partial class BowTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static BowKind Bow => Data.Find("bow")!.Bow!;
    private static ArrowKind Arrow => Data.Find("arrow")!.Arrow!;
    private static int Full => Bow.Damage + Arrow.Damage;
    private static readonly LandMap Land = GatherTests.Land;
    private const int Away = 25;
    /// <summary>Where an archer can stand, with an open field in front of them towards -Z.</summary>
    internal static readonly Vector3 Field = FindField();

    private static Vector3 FindField()
    {
        var map = new TerrainMap(Land);
        for (int x = -900; x < 900; x += 9)
            for (int z = -900; z < 900; z += 9)
                if (map.HeightAt(x, z) is var y && !float.IsNaN(y) && Land.Starts.All(s => new Vector2(s.X - x, s.Z - z).Length() > 110f)
                    && Enumerable.Range(-9, 19).All(dx => Enumerable.Range(-Away - 8, Away + 11).All(dz =>
                        MathF.Abs(map.HeightAt(x + dx, z + dz) - y) < 1.1f && !Land.HasWater(x + dx, z + dz) && !map.Flora.Covers(x + dx, z + dz))))
                    return new Vector3(x, y + 0.05f, z);
        throw new InvalidOperationException("none");
    }

    /// <summary>Ann shoots at Ben, who stands some way in front of her.</summary>
    private sealed class Range
    {
        public readonly Session S;
        public readonly ClientSession Ann, Ben;
        public readonly List<BlowResult> Blows = [];
        public readonly List<int> Hurt = [];
        public readonly List<ArrowEnd> Ends = [];
        public Func<int, Buttons> AnnDoes = _ => Buttons.None;
        public Func<int, (float X, Buttons Buttons)> BenDoes = _ => (0f, Buttons.None);
        /// <summary>What she aims at. Ben, as she sees him, if left out.</summary>
        public Func<Vector3>? Target;
        public bool Leads;
        public float Speed = Bow.Speed;
        public int T;
        private readonly Queue<(double, Vector3)> _seen = [];

        public Range(float away = Away, int arrows = 10, int delay = 1, string benHas = "", Vector3? at = null, uint tick = 1, string arrow = "arrow", bool predicts = false, bool keys = false, params string[] benWears)
        {
            var field = at ?? Field;
            S = new Session(field, data: Data, delay: delay, tick: tick, keys: keys) { Predicts = predicts };
            (Ann, Ben) = (S.Join("Ann"), S.Join("Ben"));
            S.Run(20);
            Ann.GiveItem(Data.Find("bow")!.Index, 1);
            if (arrows > 0)
                Ann.GiveItem(Data.Find(arrow)!.Index, arrows);
            foreach (string item in benWears.Append(benHas).Where(i => i != ""))
                Ben.GiveItem(Data.Find(item)!.Index, 1);
            Ben.Teleport(field.X, field.Z - away);
            S.Run(20);
            for (int i = 0; i < benWears.Length; i++)
                Ben.Wear(i);
            if (benHas != "")
                Ben.Hold(benWears.Length);
            S.Run(30);
            Ann.HitReceived += (_, _, _, result) => Blows.Add(result);
            Ben.Hurt += (_, amount, _) => Hurt.Add(amount);
            Ben.ArrowEnded += a => Ends.Add(a.End);
            float pitch = 0f;
            S.Pitch = c => c == Ann ? pitch : 0f;
            S.Control = c =>
            {
                if (c != Ann)
                {
                    var (x, does) = BenDoes(T);
                    return (x, 0f, MathF.PI, does);
                }
                double view = Ann.ViewTick(S.Now);
                Vector3 seen = Ann.Entities[Ben.LocalId].Sample(view).Position;
                _seen.Enqueue((view, seen));
                if (_seen.Count > 8)
                    _seen.Dequeue();
                Vector3 way = Leads && _seen.Count > 1 ? (seen - _seen.Peek().Item2) / (float)((view - _seen.Peek().Item1) * SimConfig.TickDelta) : default;
                (float yaw, pitch) = Aim(Ann.Predicted.Position, Target?.Invoke() ?? seen + new Vector3(0f, 1f, 0f), way, Speed);
                return (0f, 0f, yaw, AnnDoes(T));
            };
        }

        public Range Run(int ticks)
        {
            Blows.Clear();
            Hurt.Clear();
            Ends.Clear();
            for (T = 0; T < ticks; T++)
                S.Run(1);
            return this;
        }
    }

    internal static (float Yaw, float Pitch) Aim(Vector3 feet, Vector3 at, Vector3 way, float speed = 0f)
    {
        float yaw = 0f, pitch = 0f, seconds = 0f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 to = at + way * seconds - ArrowFlight.Shoulder(feet, yaw);
            float far = new Vector2(to.X, to.Z).Length();
            (yaw, pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y + ArrowFlight.Gravity / 2f * seconds * seconds, far));
            seconds = far / ((speed > 0f ? speed : Bow.Speed) * MathF.Cos(pitch));
        }
        return (yaw, pitch);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    public void Whoever_drifts_by_on_an_island_is_hit_where_the_archer_sees_them(int delay, int longer)
    {
        var r = new Range(delay: delay, predicts: true);
        // It passes high above, and carries whoever is below it along.
        Vector3 speed = new(4f, 0f, 0f), above = Field + new Vector3(-6f, 45f, -Away);
        uint now = r.S.Server.CurrentTick;
        r.S.Server.SetFrame(new MovingFrame(1, above, speed, now, 20f, 70f, 20f, ShapeSeed: 5));
        r.S.Run(20);
        Assert.Equal(1, r.S.Server.StateOf(r.Ben.LocalId)!.Value.Frame);
        r.Target = () =>
        {
            var seen = r.Ann.Entities[r.Ben.LocalId].Sample(r.Ann.ViewTick(r.S.Now));
            return r.Ann.Frames.At(seen.Frame, r.Ann.FrameTick(r.S.Now)).ToWorld(seen.Position) + new Vector3(0f, 1f, 0f) + speed * (Away / Bow.Speed);
        };
        r.AnnDoes = Draw(40 + longer);
        r.Run(90);
        Assert.Equal([BlowResult.Hit], r.Blows);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(70_000_001u)]
    public void A_server_that_ran_for_weeks_still_knows_what_the_archer_saw(uint tick)
    {
        for (int more = 0; more < 3; more++)
        {
            var r = new Range(tick: tick);
            var saw = new List<double>();
            r.AnnDoes = t =>
            {
                saw.Add(r.Ann.ViewTick(r.S.Now));
                return Draw(40 + more)(t);
            };
            double born = 0;
            for (int i = 0; i < 60; i++)
            {
                r.T = i;
                r.S.Run(1);
                if (r.Ben.Arrows.FirstOrDefault() is { } arrow)
                    born = arrow.Flight.Birth;
            }
            Assert.InRange(saw.Min(s => Math.Abs(s - born)), 0.0, 0.01);
            Assert.InRange(born - saw[42 + more], -1.01, 1.01);
        }
    }

    [Fact]
    public void Poison_that_kills_later_is_still_the_archers_doing()
    {
        var r = new Range(arrow: "venom_arrow") { AnnDoes = Fully };
        Vector3 far = r.Ben.Predicted.Position;
        r.Ben.Teleport(Field.X, Field.Z - 2f);
        r.S.Run(20);
        r.Ann.Greet(r.Ben.LocalId);
        r.S.Run(20);
        r.Ben.Greet(r.Ann.LocalId);
        r.Ben.Teleport(far.X, far.Z);
        r.S.Run(30);
        r.S.Server.VitalsOf(r.Ben.LocalId, new Vitals { Health = 40f });
        (DeathCause, string)? died = null;
        bool told = false;
        r.Ben.Died += (cause, by) => died = (cause, by);
        r.Ann.HitReceived += (by, whom, killed, _) => told |= killed && by == r.Ann.LocalId && whom == r.Ben.LocalId;
        r.Run(100);
        Assert.Equal((null, false), (died, told));
        r.AnnDoes = _ => Buttons.None;
        r.Run(200);
        Assert.Equal(((DeathCause.Poison, "Ann"), true), (died!.Value, told));
    }

    [Fact]
    public void Arrows_are_seen_to_fly_over_whoever_lies_in_the_way()
    {
        // Far enough from the server that she sees it end before she is told
        var r = new Range(away: 10f, delay: 6, predicts: true);
        var cid = r.S.Join("Cid");
        // Whoever never did anything leaves no body behind.
        cid.GiveItem(Data.Find("stone")!.Index, 1);
        // A sleeper just in front of him, where the arrow is low enough to hit someone who stands
        cid.Teleport(r.Ben.Predicted.Position.X, r.Ben.Predicted.Position.Z + 3f);
        r.S.Run(30);
        r.S.Clients.Remove(cid);
        r.S.Net.ServerEnd.Disconnect(2, "");
        r.S.Run(30);
        Assert.Contains(r.Ann.Entities.Values, e => e.Slumber == Slumber.Asleep);
        r.AnnDoes = Fully;
        var touched = new List<double>();
        for (r.T = 0; r.T < 110; r.T++)
        {
            r.S.Run(1);
            touched.AddRange(r.Ann.Arrows.Where(a => a.EndsAt == null && !a.FliesAt(r.Ann.ViewTick(r.S.Now)) && r.Ann.ViewTick(r.S.Now) > a.Flight.Birth)
                .Select(a => (double)Vector3.Distance(a.Flight.At(r.Ann.ViewTick(r.S.Now)), r.Ann.Predicted.Position)));
        }
        Assert.Equal(BlowResult.Hit, Assert.Single(r.Blows));
        Assert.NotEmpty(touched);
        Assert.All(touched, t => Assert.True(t > 8f, $"seen to end after {t} m"));
    }

    /// <summary>Draws for some ticks and lets go.</summary>
    private static Func<int, Buttons> Draw(int ticks) => t => t >= 2 && t < 2 + ticks ? Buttons.Attack : Buttons.None;
    private static readonly Func<int, Buttons> Fully = Draw(40);

    [Fact]
    public void Everyone_works_out_the_same_flight()
    {
        var flight = ArrowFlight.Loose(1234.5678, new Vector3(1.5f, 20.25f, -3f), 0.7f, 0.2f, Bow, 0.63f, new Vector3(1f, 0f, 0.333f));
        var w = new PacketWriter();
        w.Begin(MessageType.ArrowFlies);
        flight.Write(w);
        var r = new PacketReader(w.Span);
        r.Byte();
        Assert.Equal(flight, ArrowFlight.Read(ref r));
        Assert.True(r.Complete);
        // It goes where the camera looks, and falls as anything thrown does.
        var level = ArrowFlight.Loose(100, default, 0f, 0f, Bow, 1f);
        Assert.InRange(Vector3.Distance(level.At(130), new Vector3(0f, -ArrowFlight.Gravity / 2f, -Bow.Speed)), 0f, 0.05f);
        Assert.True(ArrowFlight.Loose(0, default, 0f, 0.5f, Bow, 1f).Velocity.Y > 0f);
        Assert.True(ArrowFlight.Loose(0, default, 0f, 0f, Bow, 0.3f).Velocity.Length() < Bow.Speed * 0.7f);
    }

    [Theory]
    [InlineData(-5, 1, 0, 5, 1, 0, true)]
    [InlineData(-5, 1, 0.6f, 5, 1, 0.6f, false)]
    [InlineData(-5, 2.1f, 0, 5, 2.1f, 0, false)]
    [InlineData(-5, 1, 0, -1, 1, 0, false)]
    [InlineData(0, 5, 0, 0, 1, 0, true)]
    [InlineData(0.1f, 1, 0, 0.1f, 1, 0, true)]
    public void Arrows_touch_what_they_pass_through(float ax, float ay, float az, float bx, float by, float bz, bool meets) =>
        Assert.Equal(meets, ArrowFlight.Meets(new(ax, ay, az), new(bx, by, bz), Locomotion.CapsuleRadius, Locomotion.CapsuleHeight) != null);

    [Fact]
    public void A_drawn_bow_hits_what_it_is_aimed_at()
    {
        var r = new Range { AnnDoes = Fully };
        r.Run(42);
        Assert.Empty(r.Blows);
        r.AnnDoes = _ => Buttons.None;
        r.Run(40);
        Assert.Equal([BlowResult.Hit], r.Blows);
        Assert.Equal([Full], r.Hurt);
        Assert.Equal([ArrowEnd.Person], r.Ends);
        Assert.Equal(9, r.Ann.Pack.CountOf(Data.Find("arrow")!.Index));
        Assert.Equal(1, r.Ann.Pack.Slots[0].Wear);
        Assert.Equal(0, r.S.Server.ArrowsInTheAir);
        Assert.Empty(r.Ann.Arrows);
        Assert.Empty(r.Ben.Arrows);
    }

    [Fact]
    public void Letting_go_early_does_less_and_a_mere_click_nothing()
    {
        var r = new Range(6f) { AnnDoes = Draw(CombatRules.ShortestDraw - 2) };
        r.Run(40);
        Assert.Empty(r.Blows);
        Assert.Equal(10, r.Ann.Pack.CountOf(Data.Find("arrow")!.Index));
        Assert.Equal(Locomotion.MaxStamina, r.Ann.Predicted.Stamina);
        r.AnnDoes = Draw(16);
        r.Run(60);
        Assert.InRange(Assert.Single(r.Hurt), Full * 0.45f, Full * 0.65f);
    }

    [Fact]
    public void The_guard_button_lowers_a_bow_without_a_shot()
    {
        var r = new Range { AnnDoes = t => t is >= 2 and < 40 ? Buttons.Attack | (t >= 35 ? Buttons.Guard : 0) : Buttons.None };
        r.Run(80);
        Assert.Empty(r.Blows);
        Assert.Equal(10, r.Ann.Pack.CountOf(Data.Find("arrow")!.Index));
    }

    [Fact]
    public void Nobody_can_hold_a_bow_drawn_for_ever()
    {
        var r = new Range { AnnDoes = t => t >= 2 ? Buttons.Attack : Buttons.None };
        r.Run(30 + Locomotion.MaxStamina / CombatRules.HoldCost - 20);
        Assert.True(r.Ann.Predicted.Has(MoveFlags.Winding));
        r.AnnDoes = _ => Buttons.Attack;
        r.Run(40);
        Assert.False(r.Ann.Predicted.Has(MoveFlags.Winding));
        Assert.Empty(r.Blows);
    }

    [Fact]
    public void Without_arrows_there_is_nothing_to_draw()
    {
        var r = new Range(arrows: 1) { AnnDoes = Fully };
        r.Run(80);
        Assert.Single(r.Blows);
        r.Run(80);
        Assert.Empty(r.Blows);
        Assert.Equal(MoveState.NoArrow, r.Ann.Predicted.DrawTicks);
        Assert.Empty(r.Hurt);
        // Nor is the bow a club, for someone right in front of it.
        r.Ben.Teleport(Field.X, Field.Z - 1.2f);
        r.S.Run(20);
        r.Run(80);
        Assert.Empty(r.Hurt);
        Assert.Equal(1, r.Ann.Pack.Slots[0].Wear);
    }

    [Fact]
    public void Two_people_can_dodge_the_same_arrow_at_once()
    {
        int both = 0;
        for (int at = 44; at < 60; at++)
        {
            int when = at;
            var r = new Range(10f) { AnnDoes = Fully, BenDoes = t => (0f, t == when ? Buttons.Dodge : Buttons.None) };
            var carl = r.S.Join("Carl");
            carl.Teleport(Field.X, Field.Z - 10.5f);
            r.S.Run(30);
            r.Run(110);
            both += r.Blows.Count(b => b == BlowResult.Dodged) == 2 ? 1 : 0;
            Assert.Equal(0, r.S.Server.ArrowsInTheAir);
            Assert.True(r.Blows.Count <= 2);
        }
        Assert.True(both > 0);
    }

    [Fact]
    public void A_drawn_bow_does_not_become_a_raised_sword()
    {
        var r = new Range(1.5f);
        r.Ann.GiveItem(Data.Find("stone_sword")!.Index, 1);
        r.S.Run(10);
        r.AnnDoes = t => t < 34 ? Buttons.Attack : Buttons.None;
        for (r.T = 0; r.T < 60; r.T++)
        {
            if (r.T == 30)
                r.Ann.Hold(2);
            r.S.Run(1);
        }
        Assert.All(r.Hurt, h => Assert.Equal(24, h));
    }

    /// <summary>Sprinting is 4 m in the time the arrow needs, so an arrow aimed right at them comes too late.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void A_runner_is_hit_by_someone_who_aims_ahead_of_what_they_see(int delay)
    {
        foreach (bool leads in new[] { true, false })
        {
            var r = new Range(delay: delay) { AnnDoes = Fully, Leads = leads, BenDoes = t => (t < 8 ? 0f : -1f, Buttons.Sprint) };
            r.Run(110);
            Assert.Equal(leads ? [BlowResult.Hit] : [], r.Blows);
        }
    }

    [Fact]
    public void Whoever_steps_aside_in_time_is_missed_even_by_someone_with_a_slow_connection()
    {
        var r = new Range(delay: 5) { AnnDoes = Fully, BenDoes = t => (t > 34 ? 1f : 0f, Buttons.Sprint) };
        r.Run(100);
        Assert.Empty(r.Blows);
        Assert.Equal([ArrowEnd.Stuck], r.Ends);
    }

    [Theory]
    [InlineData("wooden_shield", "", BlowResult.Blocked)]
    [InlineData("", "stone_sword", BlowResult.Hit)]
    public void Only_a_shield_stops_arrows(string worn, string held, BlowResult result)
    {
        var r = new Range(benHas: held, benWears: worn == "" ? [] : [worn]) { AnnDoes = Fully, BenDoes = _ => (0f, Buttons.Guard) };
        r.Run(100);
        Assert.Equal([result], r.Blows);
        Assert.Equal(result == BlowResult.Hit ? [Full] : [], r.Hurt);
        if (worn != "")
            Assert.Equal(1, r.Ben.Pack.Worn[(int)WornOn.Arm - 1].Wear);
    }

    [Fact]
    public void Armor_takes_some_of_an_arrow_away()
    {
        var r = new Range(benWears: ["hide_cap", "hide_vest"]) { AnnDoes = Fully };
        r.Run(100);
        Assert.Equal([(int)MathF.Ceiling(Full * 0.65f)], r.Hurt);
    }

    [Fact]
    public void An_arrow_flies_on_past_someone_who_dodges()
    {
        int dodged = 0;
        for (int at = 44; at < 70; at += 2)
        {
            int when = at;
            var r = new Range(10f) { AnnDoes = Fully, BenDoes = t => (0f, t == when ? Buttons.Dodge : Buttons.None) };
            // On the spot, or the arrow would only miss.
            r.Run(110);
            if (!r.Blows.Contains(BlowResult.Dodged))
                continue;
            dodged++;
            Assert.Empty(r.Hurt);
            Assert.Equal([ArrowEnd.Stuck], r.Ends);
        }
        Assert.True(dodged > 0);
    }

    [Fact]
    public void Walls_stop_arrows()
    {
        var r = new Range { AnnDoes = Fully };
        float wall = Field.Z - 12f;
        r.S.Wall = (a, b) => (a.Z - wall) * (b.Z - wall) < 0f;
        r.Run(100);
        Assert.Empty(r.Blows);
        Assert.Equal([ArrowEnd.Stuck], r.Ends);
        // Whatever is left of it lies on her side.
        Assert.All(r.Ann.Objects.Values, o => Assert.True(o.Latest.Position.Z > wall));
    }

    [Fact]
    public void Arrows_in_the_ground_can_often_be_picked_up_again()
    {
        var r = new Range(arrows: 20) { AnnDoes = t => t % 60 is >= 2 and < 42 ? Buttons.Attack : Buttons.None, Target = () => Field + new Vector3(0f, 0f, -8f) };
        r.Run(60 * 20);
        Assert.Equal(20, r.Ends.Count);
        Assert.Equal(0, r.Ann.Pack.CountOf(Data.Find("arrow")!.Index));
        int left = r.Ann.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).Sum(o => o.Items.Count);
        Assert.InRange(left, 8, 20);
    }

    [Fact]
    public void Nobody_is_hurt_where_new_players_arrive()
    {
        var start = Land.Starts[0];
        var r = new Range(3f, at: new Vector3(start.X, Land.SurfaceAt(start.X, start.Z) + 0.05f, start.Z)) { AnnDoes = Fully };
        r.Run(100);
        Assert.Empty(r.Hurt);
    }

    [Fact]
    public void Animals_can_be_shot()
    {
        var r = new Range();
        var kind = Data.Animals!.Kinds.First(k => k.Kind == CreatureKind.Rabbit);
        var at = new Vector2(Field.X + 3f, Field.Z - 20f);
        r.S.Run(20);
        var rabbit = r.S.Server.Creatures!.Add(kind, at, r.S.Server.CurrentTick);
        r.S.Run(20);
        r.Target = () => r.Ann.Creatures.TryGetValue(rabbit.Id, out var c) && c.Trail.At(r.Ann.ViewTick(r.S.Now)) is var p ? new Vector3(p.X, r.S.Map.StandingHeightAt(p.X, p.Y) + 0.3f, p.Y) : Field;
        r.AnnDoes = t => t % 60 is >= 2 and < 36 ? Buttons.Attack : Buttons.None;
        for (int i = 0; i < 8 && r.S.Server.Creatures.All.ContainsKey(rabbit.Id); i++)
            r.Run(60);
        Assert.DoesNotContain(rabbit.Id, r.S.Server.Creatures.All.Keys);
        Assert.Contains(r.Ann.Objects.Values, o => o.Kind == ObjectKind.Drop && o.Items.Item == Data.Find("raw_meat")!.Index);
    }

    [Fact]
    public void An_archer_who_is_hit_loses_the_draw()
    {
        var r = new Range(1.5f, benHas: "club") { AnnDoes = t => t >= 2 ? Buttons.Attack : Buttons.None, BenDoes = t => (0f, t == 20 ? Buttons.Attack : Buttons.None) };
        r.Run(24);
        Assert.True(r.Ann.Predicted.Has(MoveFlags.Winding));
        r.Run(8);
        Assert.False(r.Ann.Predicted.Has(MoveFlags.Winding));
    }
}
