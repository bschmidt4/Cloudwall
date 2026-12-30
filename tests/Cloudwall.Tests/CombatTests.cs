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

/// <summary>Blows, falls and rolling logs.</summary>
public sealed class CombatTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly CombatRules Rules = Data.Combat!;
    private static readonly LandMap Land = GatherTests.Land;
    /// <summary>Level ground away from where new players arrive, with nothing else to hit.</summary>
    internal static readonly Vector3 Field = FindField();

    private static Vector3 FindField()
    {
        var map = new TerrainMap(Land);
        for (int x = -800; x < 800; x += 7)
            for (int z = -800; z < 800; z += 7)
                if (!float.IsNaN(map.HeightAt(x, z)) && !Land.HasWater(x, z) && Land.Starts.All(s => new Vector2(s.X - x, s.Z - z).Length() > Rules.Peace + 20f)
                    && Enumerable.Range(-4, 9).All(dx => Enumerable.Range(-4, 9).All(dz => MathF.Abs(map.HeightAt(x + dx, z + dz) - map.HeightAt(x, z)) < 0.4f && !map.Flora.Covers(x + dx, z + dz))))
                    return new Vector3(x, map.HeightAt(x, z) + 0.05f, z);
        throw new InvalidOperationException("none");
    }

    private static Vector3 Start => new(Land.Starts[0].X, Land.SurfaceAt(Land.Starts[0].X, Land.Starts[0].Z) + 0.05f, Land.Starts[0].Z);

    private static ClientSession Join(Session s, string name, params string[] tools)
    {
        var c = s.Join(name);
        foreach (string tool in tools)
            c.GiveItem(Data.Find(tool)!.Index, 1);
        s.Run(10);
        return c;
    }

    private static float Health(ClientSession c) => c.Vitals!.Value.Health;

    /// <summary>Both stand at the same place, a step apart.</summary>
    private static (Session S, ClientSession Ann, ClientSession Ben) Two(Vector3 at, params string[] tools)
    {
        var s = new Session(at, data: Data);
        ClientSession ann = Join(s, "Ann", tools), ben = Join(s, "Ben");
        ben.Teleport(at.X + 1f, at.Z);
        s.Run(30);
        return (s, ann, ben);
    }

    [Fact]
    public void Blows_take_health_and_kill_in_the_end()
    {
        var (s, ann, ben) = Two(Field, "stone_axe");
        ben.GiveItem(Data.Find("stone")!.Index, 3);
        s.Run(10);
        int hits = 0, kills = 0, hurt = 0;
        float? from = null;
        (DeathCause, string)? died = null;
        ann.HitReceived += (by, whom, killed, _) =>
        {
            Assert.Equal((ann.LocalId, ben.LocalId), (by, whom));
            hits++;
            kills += killed ? 1 : 0;
        };
        ben.Hurt += (cause, amount, where) =>
        {
            Assert.Equal((DeathCause.Slain, Rules.ToolDamage), (cause, amount));
            (hurt, from) = (hurt + 1, where);
        };
        ben.Died += (cause, by) => died = (cause, by);
        Assert.Equal(100f, Health(ben));
        s.Until(() => hurt == 4, ann, ben.Predicted.Position);
        Assert.Equal(100f - 4 * Rules.ToolDamage, Health(ben));
        // Ann stands to the west, and yaw 0 looks north.
        Assert.Equal(MathF.PI / 2f, from!.Value, 1);
        Assert.Equal(100f, Health(ann));
        s.Until(() => died != null, ann, ben.Predicted.Position);
        Assert.Equal((DeathCause.Slain, ""), died);
        Assert.Equal((100 / Rules.ToolDamage, 1), (hits, kills));
        Assert.Equal(hits, ann.Pack.Slots[0].Wear);
        Assert.Equal(100f, Health(ben));
        Assert.True(ben.Pack.Empty);
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id) is [{ Count: 3 }]);
    }

    [Fact]
    public void Someone_you_know_is_named_as_your_killer()
    {
        var (s, ann, ben) = Two(Field, "stone_axe");
        ann.Greet(ben.LocalId);
        s.Run(10);
        ben.Greet(ann.LocalId);
        s.Run(10);
        string? killer = null;
        ben.Died += (_, by) => killer = by;
        s.Until(() => killer != null, ann, ben.Predicted.Position);
        Assert.Equal("Ann", killer);
    }

    [Fact]
    public void Nobody_is_hurt_where_new_players_arrive_nor_from_there()
    {
        var (s, ann, ben) = Two(Start, "stone_axe");
        int hits = 0;
        ann.HitReceived += (_, _, _, result) =>
        {
            hits++;
            Assert.Equal(BlowResult.Peaceful, result);
        };
        s.Run(100, ann, ben.Predicted.Position);
        Assert.True(hits > 3);
        Assert.Equal(100f, Health(ben));
        Assert.Equal(0, ann.Pack.Slots[0].Wear);
        // From just inside to just outside
        var start = Land.Starts[0];
        ann.Teleport(start.X + Rules.Peace - 0.5f, start.Z);
        ben.Teleport(start.X + Rules.Peace + 0.7f, start.Z);
        s.Run(60);
        hits = 0;
        s.Run(60, ann, ben.Predicted.Position);
        Assert.Equal(100f, Health(ben));
        s.Run(60, ben, ann.Predicted.Position);
        Assert.Equal(100f, Health(ann));
    }

    [Fact]
    public void Wounds_only_heal_after_a_while()
    {
        var (s, ann, ben) = Two(Field);
        int hurt = 0;
        ben.Hurt += (_, _, _) => hurt++;
        s.Until(() => hurt >= 6, ann, ben.Predicted.Position);
        // One more may be on its way.
        s.Run(20);
        float low = Health(ben);
        Assert.Equal(100f - hurt * Rules.FistDamage, low);
        s.Run((int)(Rules.HealDelay - 2) * SimConfig.TickRate);
        Assert.Equal(low, Health(ben));
        s.Run(30 * SimConfig.TickRate);
        Assert.InRange(Health(ben), low + 5f, low + 12f);
    }

    [Fact]
    public void Being_hurt_interrupts_what_someone_makes()
    {
        var (s, ann, ben) = Two(Field);
        ben.GiveItem(Data.Find("branch")!.Index, 10);
        ben.GiveItem(Data.Find("stone")!.Index, 10);
        s.Run(10);
        ben.Craft(Data.RecipeFor(Data.Find("stone_axe")!)!, 1);
        s.Run(10);
        Assert.NotNull(ben.Making);
        int hurt = 0;
        ben.Hurt += (_, _, _) => hurt++;
        s.Until(() => hurt > 0, ann, ben.Predicted.Position);
        Assert.Null(ben.Making);
    }

    [Fact]
    public void Whoever_fells_a_tree_spares_the_friend_beside_it_unless_they_aim_at_them()
    {
        var map = new TerrainMap(Land);
        var (id, tree) = (from x in Enumerable.Range(-12, 24) from z in Enumerable.Range(-12, 24) from p in map.Flora.InTile((x, z))
            where p.IsTree && p.Scale > 1.1f && Land.Starts.All(s => new Vector2(s.X - p.Position.X, s.Z - p.Position.Z).Length() > Rules.Peace + 10f)
                && map.Flora.InFront(p.Position + new Vector3(0, 0, p.Radius + 1f), -Vector3.UnitZ, 5f)?.Prop.Position == p.Position
            select (new PropId((short)x, (short)z, p.Index), p)).First();
        var at = tree.Position + new Vector3(0f, 0.05f, tree.Radius + 0.8f);
        var s = new Session(at, data: Data);
        ClientSession ann = Join(s, "Ann", "stone_axe"), ben = s.Join("Ben");
        ben.Teleport(at.X + 1f, at.Z - 1f);
        s.Run(30);
        int struck = 0, hurt = 0;
        ann.Struck += _ => struck++;
        ben.Hurt += (_, _, _) => hurt++;
        s.Until(() => struck >= 2, ann, tree.Position);
        Assert.Equal(0, hurt);
        // Nor someone right behind it
        ben.Teleport(tree.Position.X, tree.Position.Z - tree.Radius - 0.4f);
        s.Run(30);
        struck = 0;
        s.Until(() => struck >= 2, ann, tree.Position);
        Assert.Equal(0, hurt);
        ben.Teleport(at.X + 1f, at.Z - 1f);
        s.Run(30);
        int before = struck;
        s.Until(() => hurt >= 2, ann, ben.Predicted.Position);
        Assert.Equal(before, struck);
    }

    [Theory]
    [InlineData(3.8f, 0f, 0f)]
    [InlineData(10f, 45f, 55f)]
    [InlineData(17f, 100f, 100f)]
    public void Falls_hurt_by_how_far_they_were(float height, float least, float most)
    {
        var s = new Session(Field + new Vector3(0f, height, 0f), data: Data);
        var ann = s.Join("Ann");
        int hurt = 0;
        DeathCause? died = null, cause = null;
        ann.Hurt += (why, amount, _) => (hurt, cause) = (hurt + amount, why);
        ann.Died += (why, _) => died = why;
        for (int i = 0; i < 90 && died == null; i++)
            s.Run(1);
        Assert.InRange(hurt, least, most);
        Assert.Equal(least > 0f ? DeathCause.Fell : null, cause);
        Assert.Equal(most >= 100f ? DeathCause.Fell : null, died);
        Assert.Equal(0f, Rules.FallHarm(Locomotion.JumpSpeed));
    }

    [Fact]
    public void Someone_knocked_down_can_do_nothing_for_a_second()
    {
        var map = new TerrainMap(Land);
        var world = new GatherTests.Ground(map);
        var state = new MoveState { Position = Field };
        var frames = new FrameTable();
        var run = PlayerInput.Create(1, 0, 1, 0, Buttons.Attack | Buttons.Jump);
        Locomotion.Step(ref state, PlayerInput.Create(0, 0, 0, 0, Buttons.None), world, frames, 0);
        state.Knock(new Vector3(3f, 2f, 0f), CombatRules.DownTicks);
        for (int i = 0; i < CombatRules.DownTicks; i++)
        {
            Assert.False(Locomotion.Step(ref state, run, world, frames, i));
            Assert.True(state.Has(MoveFlags.Down));
        }
        Assert.Equal(Vector3.Zero, state.Velocity with { Y = 0f });
        Assert.InRange(state.Position.X - Field.X, 0.3f, 2.5f);
        Assert.Equal(Field.Z, state.Position.Z, 3);
        Assert.True(Locomotion.Step(ref state, PlayerInput.Create(1, 0, 1, 0, Buttons.Attack), world, frames, 99));
        Assert.False(state.Has(MoveFlags.Down));
        // It travels to the client and back unchanged, and others see it too.
        state.Knock(default, 7);
        var w = new PacketWriter();
        state.Write(w);
        var r = new PacketReader(w.Span);
        var read = MoveState.Read(ref r);
        Assert.Equal((state.Down, state.Flags), (read.Down, read.Flags));
        Assert.True(((MoveFlags)(byte)state.Flags).HasFlag(MoveFlags.Down));
    }

    [Fact]
    public void A_lying_log_that_raised_ground_lifts_hurts_nobody()
    {
        var s = new Session(Field, data: Data);
        var ann = s.Join("Ann");
        int hurt = 0;
        ann.Hurt += (_, _, _) => hurt++;
        uint log = s.Objects.Add(new ObjectPose(Field - new Vector3(0f, 0.2f, 0f), Lying), resting: true);
        s.Run(10);
        // What the engine does with one that raised ground has swallowed
        s.Physics.Lift(log, 0.5f);
        s.Run(20);
        Assert.Equal(0, hurt);
    }

    [Theory]
    [InlineData(1.6f)]
    [InlineData(1.2f)]
    public void Water_breaks_a_fall_wherever_the_steps_begin(float depth)
    {
        // Somewhere in a river or lake that is about this deep
        var map = new TerrainMap(Land);
        var at = (from x in Enumerable.Range(-450, 900) from z in Enumerable.Range(-450, 900) let px = x * 2 let pz = z * 2
            where Land.HasWater(px, pz) && MathF.Abs(Land.WaterAt(px, pz, out _) - map.HeightAt(px, pz) - depth) < 0.1f select new Vector3(px, map.HeightAt(px, pz), pz)).First();
        for (int i = 0; i < 6; i++)
        {
            var s = new Session(at + new Vector3(0f, 20f + i * 0.15f, 0f), data: Data);
            var ann = s.Join("Ann");
            int hurt = 0;
            ann.Hurt += (_, _, _) => hurt++;
            s.Run(80);
            Assert.True(ann.Predicted.Position.Y < at.Y + 3f);
            Assert.Equal(0, hurt);
        }
    }

    [Fact]
    public void Blows_go_to_whoever_is_aimed_at_and_not_through_a_tree()
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = Join(s, "Ann", "stone_axe"), ben = Join(s, "Ben"), carl = Join(s, "Carl");
        // Ben is nearer, but well to the side.
        carl.Teleport(Field.X, Field.Z - 1.6f);
        ben.Teleport(Field.X + 0.8f, Field.Z - 0.57f);
        s.Run(30);
        int hurtBen = 0, hurtCarl = 0;
        ben.Hurt += (_, _, _) => hurtBen++;
        carl.Hurt += (_, _, _) => hurtCarl++;
        s.Until(() => hurtCarl >= 3, ann, carl.Predicted.Position);
        Assert.Equal(0, hurtBen);
    }

    private static readonly Quaternion Lying = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);

    [Fact]
    public void A_log_only_hits_whoever_it_moves_towards_and_touches()
    {
        var log = ObjectForm.Log;
        ObjectPose At(float z, float y = LogShape.Radius) => new(new Vector3(0f, y, z), Lying);
        // It rolls along Z at 6 m/s, and lies along X. Rolling itself changes nothing.
        Vector3 Hit(Vector3 feet) => GameServer.Blow(log, At(0f), new Vector3(0f, 0f, 6f), new Vector3(24f, 0f, 0f), feet);
        Assert.InRange(Hit(new Vector3(0f, 0f, 0.5f)).Length(), 5f, 6.01f);
        Assert.InRange(Hit(new Vector3(log.HalfAxis, 0f, 0.5f)).Length(), 5f, 6.01f);
        Assert.Equal(Vector3.Zero, Hit(new Vector3(0f, 0f, -0.5f)));
        Assert.Equal(Vector3.Zero, Hit(new Vector3(0f, 0f, 1.5f)));
        Assert.Equal(Vector3.Zero, Hit(new Vector3(log.HalfAxis + 1f, 0f, 0.2f)));
        // From above, onto someone's head
        Assert.InRange(GameServer.Blow(log, At(0f, 1.9f), new Vector3(0f, -6f, 0f), default, default).Length(), 5.9f, 6.1f);
        // A tree that tips over is fast at its tip and slow at its foot.
        var trunk = ObjectForm.TrunkOf(new Prop(PropKind.Broadleaf, default, 0f, 1f, 0));
        ObjectPose Tipped(float angle) => new(Vector3.Transform(new Vector3(0f, trunk.Reach, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle)), Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle));
        Vector3 middle = Tipped(1.35f).Position, spin = new(1.5f, 0f, 0f);
        Vector3 Fall(float z) => GameServer.Blow(trunk, Tipped(1.35f), Vector3.Cross(spin, middle), spin, new Vector3(0f, 0f, z));
        Assert.True(Fall(trunk.Reach * 1.5f).Length() > 2.5f * Fall(1.5f).Length());
        Assert.True(Fall(trunk.Reach * 1.5f).Y < 0f);
    }

    [Fact]
    public void A_rolling_log_knocks_people_down()
    {
        var s = new Session(Field, data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        ben.Teleport(Field.X, Field.Z + 4f);
        s.Run(20);
        ann.GiveItem(Data.Find("stone")!.Index, 1);
        var wounds = new List<(DeathCause Cause, int Amount)>();
        ann.Hurt += (cause, amount, _) => wounds.Add((cause, amount));
        void Roll(float speed)
        {
            s.Physics.Grip = 1f;
            uint log = s.Objects.Add(new ObjectPose(Field + new Vector3(0f, LogShape.Radius, -2.5f), Lying), resting: false);
            s.Objects.Push(log, new Vector3(0f, 0f, speed), default);
            for (int i = 0; i < 60; i++)
            {
                s.Run(1);
                if (ann.Predicted.Down > 0)
                    break;
            }
            s.Objects.Remove(log);
        }
        Roll(3f);
        Assert.Empty(wounds);
        // A light one hurts, but leaves them on their feet.
        Roll(5f);
        Assert.InRange(Assert.Single(wounds).Amount, 5, 11);
        Assert.Equal(0, ann.Predicted.Down);
        wounds.Clear();
        s.Run(40);
        Roll(8f);
        Assert.Equal(DeathCause.Crushed, Assert.Single(wounds).Cause);
        Assert.InRange(wounds[0].Amount, 30, 41);
        Assert.True(ann.Predicted.Down > 0);
        // Lying there, they can't even eat.
        int stones = ann.Pack.CountOf(Data.Find("stone")!.Index);
        ann.DropItem(ann.Pack.Slots.ToList().FindIndex(i => !i.Empty), 1);
        s.Run(8);
        Assert.Equal(stones, ann.Pack.CountOf(Data.Find("stone")!.Index));
        Assert.True(((MoveFlags)ben.Entities[ann.LocalId].Sample(ben.ViewTick(s.Now)).Flags).HasFlag(MoveFlags.Down));
        s.Run(60);
        Assert.Equal(0, ann.Predicted.Down);
        // Along the way it was rolling
        Assert.True(ann.Predicted.Position.Z > Field.Z + 0.2f);
        Roll(14f);
        s.Run(5);
        Assert.Equal(2, wounds.Count);
    }

    [Fact]
    public void A_log_can_set_off_a_power_that_throws_everyone_back()
    {
        var s = new Session(Field, data: Data) { Predicts = true };
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        ben.Teleport(Field.X + 1.4f, Field.Z);
        s.Server.Teach(ann.LocalId, new Gift(Spell.Shade, Way.Windy, Price.Food, Flaw.Noise, 128, 128, 0, 0, Cue.Low));
        s.Run(20);
        s.Server.VitalsOf(ann.LocalId, new Vitals { Health = 32f });
        bool thrown = false;
        s.Physics.Grip = 1f;
        uint log = s.Objects.Add(new ObjectPose(Field + new Vector3(0f, LogShape.Radius, -2.5f), Lying), resting: false);
        s.Objects.Push(log, new Vector3(0f, 0f, 6f), default);
        for (int i = 0; i < 60; i++)
        {
            s.Run(1);
            thrown |= ben.Predicted.Down > 0;
        }
        Assert.True(thrown);
    }

    [Fact]
    public void A_dodge_in_time_gets_past_a_log()
    {
        var s = new Session(Field, data: Data);
        var ann = s.Join("Ann");
        s.Run(20);
        int wounds = 0;
        ann.Hurt += (_, _, _) => wounds++;
        s.Physics.Grip = 1f;
        uint log = s.Objects.Add(new ObjectPose(Field + new Vector3(0f, LogShape.Radius, -2.5f), Lying), resting: false);
        s.Objects.Push(log, new Vector3(0f, 0f, 9f), default);
        // Over it, once it is close
        int t = 0;
        s.Control = _ => (0f, 1f, 0f, ++t is 3 or 4 ? Buttons.Dodge : Buttons.None);
        s.Run(14);
        Assert.Equal((0, 0), (wounds, (int)ann.Predicted.Down));
    }

    [Fact]
    public void Blows_with_a_tool_cost_breath_once_they_land()
    {
        var (s, ann, ben) = Two(Field, "stone_axe");
        s.Run(40, ann, ann.Predicted.Position + new Vector3(0f, 0f, 5f));
        Assert.Equal(Locomotion.MaxStamina, ann.Predicted.Stamina);
        int hits = 0;
        ann.HitReceived += (_, _, _, _) => hits++;
        s.Until(() => hits >= 2, ann, ben.Predicted.Position);
        Assert.True(ann.Predicted.Stamina < Locomotion.MaxStamina, $"{ann.Predicted.Stamina}");
    }

    [Fact]
    public void Whoever_just_died_is_not_struck_again_where_they_wake_up()
    {
        var (s, ann, ben) = Two(Field, "stone_axe");
        int hurt = 0;
        ben.Hurt += (_, _, _) => hurt++;
        s.Server.MoveTo(ben.LocalId, ben.Predicted.Position + new Vector3(0f, 0f, 30f));
        // In the very next ticks, as she still sees him in front of her
        s.Run(3, ann, Field + new Vector3(1f, 0f, 0f));
        Assert.Equal(0, hurt);
    }

    [Fact]
    public void Nonsense_in_the_rules_is_refused()
    {
        foreach (var (name, value) in new[] { ("fistDamage", "-1"), ("healDelay", "-1"), ("deadlyFall", "3"), ("deadlyFall", "80"), ("safeFall", "1"), ("deadlyLog", "4"), ("peace", "-5") })
            Assert.Throws<InvalidDataException>(() => LivingTests.With((name, value)));
    }
}
