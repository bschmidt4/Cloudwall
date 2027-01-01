using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed class HaulTests
{
    private static readonly GameData Data = GatherTests.Data;
    private static readonly ushort Log = Data.Find("log")!.Index;
    private static readonly Quaternion Lying = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);

    /// <summary>The start point with the most level ground around it.</summary>
    private static Vector3 Start()
    {
        var at = GatherTests.Land.Starts[0];
        return new Vector3(at.X, GatherTests.Land.HeightAt((int)at.X, (int)at.Z) + 0.1f, at.Z);
    }

    private static uint AddLog(Session s, Vector3 near) =>
        s.Objects.Add(new ObjectPose(near with { Y = s.Map.HeightAt(near.X, near.Z) + LogShape.Radius }, Lying), resting: true);

    private static uint AddCart(Session s, Vector3 axle, Vector3 end)
    {
        axle.Y = s.Map.HeightAt(axle.X, axle.Z);
        end.Y = axle.Y;
        return s.Objects.Add(CartShape.Pose(axle, end), resting: true, ObjectForm.Cart);
    }

    private static int LogsIn(WorldObjects objects) =>
        objects.Ids.Sum(id => objects.FormOf(id)!.Value.Kind == ObjectKind.Log ? 1 : objects.CargoOf(id)?.Sum(c => c.Count) ?? 0);

    [Fact]
    public void A_log_goes_onto_one_shoulder_and_back_down()
    {
        var s = new Session(Start());
        ClientSession ann = s.Join("Ann", "great"), ben = s.Join("Ben");
        uint log = AddLog(s, Start() + new Vector3(0, 0, 1f)), other = AddLog(s, Start() + new Vector3(0, 0, -1.5f));
        s.Run(20);
        ann.Lift(log);
        ben.Lift(log);
        s.Run(4);
        ann.Lift(other);
        s.Run(6);
        var carriers = s.Clients.Where(c => c.Predicted.Burden == Burden.Shoulder).ToList();
        var carrier = Assert.Single(carriers);
        Assert.Equal(1, LogsIn(s.Objects));
        Assert.Equal(Log, carrier.Shoulder);
        var watcher = s.Clients.Single(c => c != carrier);
        Assert.Equal(Log, watcher.Entities[carrier.LocalId].Shoulder);
        Assert.False(watcher.Objects.ContainsKey(log));

        carrier.PutDown();
        s.Run(60);
        Assert.Equal((Burden.None, null), (carrier.Predicted.Burden, carrier.Shoulder));
        Assert.Null(watcher.Entities[carrier.LocalId].Shoulder);
        Assert.Equal(2, LogsIn(s.Objects));
        Assert.Equal(2, watcher.Objects.Count);
    }

    [Fact]
    public void A_half_cut_log_stays_half_cut_when_someone_carries_it()
    {
        int whole = Strikes(carry: false);
        Assert.InRange(whole, 3, 50);
        Assert.Equal(whole, Strikes(carry: true));

        // How many strikes it takes until the log is planks.
        int Strikes(bool carry)
        {
            var s = new Session(Start());
            ClientSession ann = s.Join("Ann", "axe"), ben = s.Join("Ben");
            uint log = AddLog(s, Start() + new Vector3(0, 0, 1f));
            s.Run(20);
            int strikes = 0;
            ann.Struck += _ => strikes++;
            s.Until(() => strikes == 2, ann, s.Objects.PoseOf(log)!.Value.Position);
            s.Run(40);
            Assert.Equal(2, strikes);
            if (carry)
            {
                ann.Lift(log);
                s.Run(10);
                Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
                // Longer than a log is remembered that just lies there.
                s.Server.CurrentTick += GatherRules.ForgetMinutes * 60 * SimConfig.TickRate + 100;
                s.Run(40);
                ann.PutDown();
                s.Run(60);
                uint now = Assert.Single(s.Objects.Ids, id => s.Objects.FormOf(id) == ObjectForm.Log);
                Assert.NotEqual(log, now);
                log = now;
            }
            Assert.Equal(2, ann.ScarsOf(log).Count);
            Assert.Equal(ann.ScarsOf(log), ben.ScarsOf(log));
            s.Until(() => s.Objects.FormOf(log) == null, ann, s.Objects.PoseOf(log)!.Value.Position);
            return strikes;
        }
    }

    [Fact]
    public void Hands_full_means_no_fighting_digging_or_running()
    {
        var s = new Session(Start());
        var ann = s.Join("Ann", "shovel");
        uint log = AddLog(s, Start() + new Vector3(0, 0, 1f)), near = AddLog(s, Start() + new Vector3(0, 0, -1.2f));
        s.Run(20);
        ann.Lift(log);
        s.Run(5);
        ulong ground = s.Map.Fingerprint();
        ann.Dig(ann.Predicted.Position, raise: false);
        s.Run(60, ann, s.Objects.PoseOf(near)!.Value.Position);
        Assert.Equal(ground, s.Map.Fingerprint());
        Assert.False(s.Objects.IsMoving(near));

        var state = ann.Predicted;
        var world = new GatherTests.Ground(s.Map);
        for (int i = 0; i < 60; i++)
            Locomotion.Step(ref state, PlayerInput.Create((uint)i, 0, 1, 0, Buttons.Sprint | Buttons.Jump), world, new FrameTable(), i);
        Assert.InRange(new Vector2(state.Velocity.X, state.Velocity.Z).Length(), Locomotion.WalkSpeed - 0.1f, Locomotion.WalkSpeed + 0.1f);
        Assert.True(state.Grounded);
    }

    [Fact]
    public void A_cart_holds_eight_and_gives_them_back()
    {
        var s = new Session(Start());
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint cart = AddCart(s, Start() + new Vector3(0, 0, 2.5f), Start() + new Vector3(0, 0, 8f));
        for (int i = 0; i < 9; i++)
            AddLog(s, Start() + new Vector3(0, 0, -1f));
        s.Run(20);
        for (int i = 0; i < 9; i++)
        {
            ann.Lift(s.Objects.Ids.First(id => s.Objects.FormOf(id) == ObjectForm.Log));
            s.Run(4);
            ann.LoadCart(cart);
            s.Run(4);
        }
        Assert.Equal(8, s.Objects.CargoOf(cart)!.Sum(c => c.Count));
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
        Assert.Equal(new ItemStack(Log, 8), Assert.Single(ben.Objects[cart].Cargo));

        ben.UnloadCart(cart, Data.Find("stone")!.Index);
        ben.UnloadCart(cart, Log);
        ben.UnloadCart(cart, Log);
        s.Run(5);
        Assert.Equal(7, s.Objects.CargoOf(cart)!.Sum(c => c.Count));
        Assert.Equal(Log, ben.Shoulder);
        ann.PutDown();
        ben.PutDown();
        s.Run(60);
        Assert.Equal(9, LogsIn(s.Objects));
        // Someone who arrives later sees the load too.
        var cid = s.Join("Cid");
        s.Run(20);
        Assert.Equal(new ItemStack(Log, 7), Assert.Single(cid.Objects[cart].Cargo));
    }

    [Fact]
    public void Forgotten_logs_and_carts_rot_but_not_those_in_use()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall-rot").FullName;
        try
        {
            string path = Path.Combine(folder, "rot.db");
            uint log, moved, cart, used, kept;
            using (var store = new SqliteWorldStore(path))
            {
                var s = new Session(Start(), store);
                log = AddLog(s, Start() + new Vector3(0, 0, 2f));
                moved = AddLog(s, Start() + new Vector3(0, 0, 1f));
                kept = AddLog(s, Start() + new Vector3(0, 0, 9f));
                cart = AddCart(s, Start() + new Vector3(6f, 0, 2.5f), Start() + new Vector3(6f, 0, 8f));
                used = AddCart(s, Start() + new Vector3(0, 0, 2.5f), Start() + new Vector3(0, 0, 8f));
                s.Objects.AddFlyer(0, new ObjectPose(Start() + new Vector3(9f, 0f, 9f), Quaternion.Identity), new FlyerKind(3), "Ann", 40f);
                s.Run(30);
                s.Server.SaveNow();
                // As if the server had been running for that long
                var world = store.Load();
                var late = new WorldChanges { LandId = world.LandId };
                foreach (var o in world.Objects)
                    late.Objects.Add(o with { Burns = o.Id == kept ? 60 : (o.Form.Kind == ObjectKind.Cart ? Data.StandDays : Data.LogDays) * 86400L - 25 });
                store.Save(late);
                store.Flush();
            }
            using (var store = new SqliteWorldStore(path))
            {
                var s = new Session(Start(), store);
                var ann = s.Join("Ann");
                uint spare = AddLog(s, Start() + new Vector3(0, 0, -1f));
                s.Run(20);
                ann.Lift(spare);
                s.Run(5);
                ann.LoadCart(used);
                s.Objects.Push(moved, new Vector3(2f, 0f, 0f), default);
                s.Run(100);
                Assert.NotNull(s.Objects.FormOf(log));
                s.Run(900);
                Assert.Null(s.Objects.FormOf(log));
                Assert.Null(s.Objects.FormOf(cart));
                Assert.Single(s.Objects.Flyers);
                Assert.All([moved, used, kept], id => Assert.NotNull(s.Objects.FormOf(id)));
                Assert.Equal(1, s.Objects.CargoOf(used)!.Sum(c => c.Count));
                // How long it has lain there is saved now and then.
                s.Run(10 * 60 * 30);
                s.Server.SaveNow();
                Assert.InRange(store.Load().Objects.Single(o => o.Id == kept).Burns, 90, 900);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Only_one_can_pull_a_cart_and_it_stays_where_they_leave_it()
    {
        var s = new Session(Start());
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint cart = AddCart(s, Start() + new Vector3(0, 0, CartShape.Longest), Start());
        s.Run(20);
        ben.Pull(cart);
        ann.Pull(cart);
        s.Run(5);
        var puller = Assert.Single(s.Clients, c => c.Predicted.Burden == Burden.Cart);
        Assert.Equal(cart, puller.Predicted.Cart);
        var before = s.Objects.PoseOf(cart)!.Value.Position;
        // Walks away from the cart. The other has the same view of it as the server.
        for (int i = 0; i < 90; i++)
        {
            s.Run(1);
            foreach (var c in s.Clients)
                c.Tick(0, c == puller ? 1 : 0, 0f, Buttons.None, s.Now);
        }
        var other = s.Clients.Single(c => c != puller);
        var now = s.Objects.PoseOf(cart)!.Value;
        Assert.True(Vector3.Distance(before, now.Position) > 4f, $"moved {Vector3.Distance(before, now.Position)}");
        Assert.InRange(Vector3.Distance(now.Position, puller.Predicted.Position), CartShape.Shortest, CartShape.Longest + 0.5f);
        Assert.False(other.Objects[cart].Resting);

        // Leaving the game lets go too.
        s.Net.ServerEnd.RaiseDisconnected(s.Clients.IndexOf(puller), "");
        s.Clients.Remove(puller);
        s.Run(40);
        Assert.True(other.Objects[cart].Resting);
        Assert.Equal(s.Objects.PoseOf(cart), other.Objects[cart].Latest);
        var end = CartShape.ShaftsEnd(other.Objects[cart].Latest);
        other.Teleport(end.X, end.Z);
        s.Run(20);
        other.Pull(cart);
        s.Run(5);
        Assert.Equal(cart, other.Predicted.Cart);
    }

    [Fact]
    public void Every_save_has_every_log_exactly_once()
    {
        var store = new GatherTests.Recorder();
        var saved = new Dictionary<uint, SavedObject>();
        store.Saved = changes =>
        {
            foreach (uint id in changes.GoneObjects)
                saved.Remove(id);
            foreach (var o in changes.Objects)
                saved[o.Id] = o;
        };
        var s = new Session(Start(), store);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint cart = AddCart(s, Start() + new Vector3(0, 0, CartShape.Longest), Start());
        for (int i = 0; i < 6; i++)
            AddLog(s, Start() + new Vector3(i - 3, 0, -0.5f));
        var random = new Random(4);
        for (int i = 0; i < 1500; i++)
        {
            var who = s.Clients[random.Next(2)];
            switch (random.Next(7))
            {
                case 0 or 1 when s.Objects.Ids.Where(id => s.Objects.FormOf(id) == ObjectForm.Log).ToList() is { Count: > 0 } logs: who.Lift(logs[random.Next(logs.Count)]); break;
                case 2: who.LoadCart(cart); break;
                case 3: who.UnloadCart(cart, Log); break;
                case 4: who.PutDown(); break;
                case 5: who.Pull(cart); break;
                case 6 when random.Next(8) == 0: who.Teleport(Start().X + random.Next(-1, 2), Start().Z); break;
            }
            s.Run(random.Next(1, 4));
            s.Server.SaveNow();
            Assert.Equal(6, saved.Values.Sum(o => o.Form.Kind == ObjectKind.Log ? 1 : o.Contents.Sum(c => c.Count)));
            Assert.Single(saved.Values, o => o.Form.Kind == ObjectKind.Cart);
        }
        Assert.True(ann.Joined && ben.Joined);
    }

    /// <summary>Land whose height depends only on how far along Z one is.</summary>
    private sealed class Hill(Func<float, float> height, Func<float, float>? water = null, bool cellar = false) : ICollisionWorld
    {
        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
        {
            hit = default;
            float ground = height(feet.Z);
            if (motion.Y >= 0f || !(feet.Y + motion.Y < ground))
                return false;
            float slope = (height(feet.Z + 0.01f) - height(feet.Z - 0.01f)) / 0.02f;
            hit = new SweepHit { Travel = new Vector3(0f, cellar ? ground - feet.Y : Math.Min(0f, ground - feet.Y), 0f), Normal = Vector3.Normalize(new Vector3(0f, 1f, -slope)) };
            return true;
        }

        public float GroundAt(Vector3 feet) => cellar ? float.NaN : height(feet.Z);
        public float HeightAt(float z) => height(z);
        public float WaterAt(Vector3 feet, out Vector3 flow)
        {
            flow = default;
            return water?.Invoke(feet.Z) ?? float.NaN;
        }
    }

    /// <summary>Pulls a cart toward -Z for some seconds and returns where it and its puller end up.</summary>
    private static MoveState Pull(Hill world, float seconds, float forward = 1f, float side = 0f)
    {
        var s = new MoveState { Burden = Burden.Cart, Cart = 1, Position = new Vector3(0, world.HeightAt(0f), 0) };
        s.Axle = new Vector3(0, world.HeightAt(CartShape.Longest), CartShape.Longest);
        for (int i = 0; i < seconds * 30; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, side, forward, 0, Buttons.None), world, new FrameTable(), i);
        return s;
    }

    [Fact]
    public void Carts_follow_over_gentle_ground_but_not_up_steep_slopes_off_edges_or_into_deep_water()
    {
        var gentle = Pull(new Hill(z => MathF.Sin(z * 0.3f) * 1f), 8f);
        Assert.Equal(Burden.Cart, gentle.Burden);
        Assert.InRange(gentle.Position.Z, -40f, -25f);
        Assert.InRange(gentle.Axle.Z - gentle.Position.Z, 1.5f, CartShape.Longest + 0.3f);

        // 34 degrees: people can walk up, carts can't.
        var steep = Pull(new Hill(z => MathF.Max(0f, (-10f - z) * 0.67f)), 8f);
        Assert.Equal(Burden.Cart, steep.Burden);
        Assert.InRange(steep.Axle.Z, -11f, -9f);
        Assert.InRange(steep.Position.Z, -14f, -11f);

        // Out of a cave they can, or they would be stuck there for good.
        var cave = Pull(new Hill(z => Math.Clamp((-10f - z) * 0.7f, 0f, 3.5f), cellar: true), 8f);
        Assert.Equal(Burden.Cart, cave.Burden);
        Assert.InRange(cave.Axle.Z, -40f, -18f);

        var edge = Pull(new Hill(z => z < -10f ? -300f : 0f), 8f);
        Assert.InRange(edge.Axle.Z, -10.1f, 2.8f);

        var water = Pull(new Hill(z => MathF.Min(0f, (z + 5f) * 0.2f), _ => 0f), 12f);
        Assert.InRange(water.Axle.Z, -9.6f, -7f);
    }

    [Fact]
    public void Carts_come_out_of_water_and_follow_ground_that_changes()
    {
        // Starts 1.5 m under water, with the shore toward -Z.
        var shore = Pull(new Hill(z => MathF.Min(1f, -z * 0.2f - 0.9f), _ => 0f), 10f);
        Assert.True(shore.Axle.Z < -15f, $"{shore.Axle.Z}");

        float dug = 0f;
        var world = new Hill(z => z > 1f ? dug : 0f);
        var s = new MoveState { Burden = Burden.Cart, Cart = 1, Axle = new Vector3(0, 0, CartShape.Longest) };
        void Walk(int ticks, float forward)
        {
            for (int i = 0; i < ticks; i++)
                Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0, forward, 0, Buttons.None), world, new FrameTable(), i);
        }
        foreach (float height in new[] { 1f, -1f })
        {
            dug = height;
            Walk(5, 0f);
            Assert.Equal((Burden.Cart, height), (s.Burden, s.Axle.Y));
        }
        dug = -0.3f;
        Walk(90, 1f);
        Assert.True(s.Axle.Z < -5f, $"{s.Axle.Z}");
    }

    [Fact]
    public void Carts_can_be_turned_and_pushed_back()
    {
        var flat = new Hill(_ => 0f);
        var back = Pull(flat, 3f, forward: -1f);
        Assert.Equal(Burden.Cart, back.Burden);
        Assert.True(back.Axle.Z > 8f, $"{back.Axle.Z}");
        var turned = Pull(flat, 5f, forward: 0f, side: 1f);
        Assert.InRange(Vector3.Distance(turned.Axle, turned.Position), CartShape.Shortest - 0.2f, CartShape.Longest + 0.3f);
        Assert.InRange(turned.Position.X - turned.Axle.X, 2f, 3f);
    }

    [Fact]
    public void A_cart_left_over_a_ledge_can_be_pulled_back()
    {
        // Its shafts hang down as far as they go.
        var hanging = CartShape.Pose(new Vector3(0, 0, 2f), new Vector3(0, -2f, 2f - CartShape.Longest));
        Assert.True(CartShape.AtShafts(hanging, new Vector3(0.3f, 0, 0.1f), 0f));
        Assert.False(CartShape.AtShafts(hanging, new Vector3(0, 0, 4f), 0f));
        Assert.False(CartShape.AtShafts(hanging, new Vector3(0, -3f, -0.8f), 0f));
        var world = new Hill(z => z < 0f ? -3f : 0f);
        var s = new MoveState { Burden = Burden.Cart, Cart = 1, Position = new Vector3(0.3f, 0, 0.1f), Axle = new Vector3(0, 0, 2f) };
        // Back it away from the edge, then walk around.
        for (int i = 0; i < 120; i++)
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0, -1, 0, Buttons.None), world, new FrameTable(), i);
        Assert.Equal(Burden.Cart, s.Burden);
        Assert.True(s.Axle.Z > 8f);
        // Parking twice gives the same answer.
        var parked = CartShape.Pose(new Vector3(1, 2, 3), new Vector3(3, 1.4f, 5));
        Assert.True(Vector3.Distance(CartShape.ShaftsEnd(parked), CartShape.ShaftsEnd(CartShape.Pose(parked.Position, CartShape.ShaftsEnd(parked)))) < 0.001f);
    }

    [Fact]
    public void Loading_and_unloading_very_fast_does_not_flood_others()
    {
        var s = new Session(Start());
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint cart = AddCart(s, Start() + new Vector3(0, 0, 2.5f), Start() + new Vector3(0, 0, 8f));
        s.Objects.SetCargo(cart, [new ItemStack(Log, 4)]);
        s.Run(20);
        int told = 0;
        s.Net.ServerEnd.OnSend += (peer, data, _) => told += peer == 1 && data[0] == (byte)MessageType.Cargo ? 1 : 0;
        for (int i = 0; i < 200; i++)
        {
            ann.UnloadCart(cart, Log);
            ann.LoadCart(cart);
        }
        s.Run(10);
        Assert.InRange(told, 1, 2);
        Assert.True(ben.Joined);
    }

    [Fact]
    public void Ground_dug_away_right_after_letting_go_still_moves_the_cart()
    {
        var s = new Session(Start());
        var ann = s.Join("Ann");
        uint cart = AddCart(s, Start() + new Vector3(0, 0, CartShape.Longest), Start());
        s.Run(20);
        ann.Pull(cart);
        s.Run(5);
        Assert.Equal(Burden.Cart, ann.Predicted.Burden);
        s.Physics.Woken.Clear();
        s.Objects.WakeOn(new GroundRect((int)Start().X - 3, (int)Start().Z - 3, (int)Start().X + 3, (int)Start().Z + 3));
        Assert.DoesNotContain(cart, s.Physics.Woken);
        ann.PutDown();
        s.Run(2);
        Assert.True(s.Objects.IsMoving(cart));
        s.Objects.WakeOn(new GroundRect((int)Start().X - 3, (int)Start().Z - 3, (int)Start().X + 3, (int)Start().Z + 3));
        Assert.Contains(cart, s.Physics.Woken);
    }

    [Fact]
    public void Damaged_requests_are_harmless()
    {
        var s = new Session(Start());
        s.Join("Ann");
        AddCart(s, Start() + new Vector3(0, 0, CartShape.Longest), Start());
        var random = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            var data = new byte[random.Next(1, 9)];
            random.NextBytes(data);
            data[0] = (byte)random.Next((int)MessageType.Lift, (int)MessageType.UnloadCart + 1);
            s.Net.ServerEnd.RaisePacket(0, data);
        }
        s.Run(5);
        Assert.Equal(1, s.Objects.Count);
    }
}
