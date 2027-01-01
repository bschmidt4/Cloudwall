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

/// <summary>Horses, boats and roads.</summary>
public sealed class RideTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly ushort Log = Data.Find("log")!.Index;

    private static Vector3 Start()
    {
        var at = GatherTests.Land.Starts[0];
        return new Vector3(at.X, GatherTests.Land.HeightAt((int)at.X, (int)at.Z), at.Z);
    }

    // --- Movement -------------------------------------------------------------------------------

    /// <summary>Level ground, below water if there is any.</summary>
    private sealed class Flat(float water = float.NaN, Vector3 flow = default, bool road = false) : ICollisionWorld
    {
        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
        {
            hit = default;
            if (motion.Y >= 0f || feet.Y + motion.Y >= 0f)
                return false;
            hit = new SweepHit { Travel = new Vector3(0f, MathF.Min(0f, -feet.Y), 0f), Normal = Vector3.UnitY };
            return true;
        }

        public float WaterAt(Vector3 feet, out Vector3 current)
        {
            current = flow;
            return water;
        }

        public float GroundAt(Vector3 feet) => 0f;
        public bool OnRoad(Vector3 feet) => road;
    }

    /// <summary>Goes toward -Z for some seconds. Returns how it ended, and how fast it was at last.</summary>
    private static (MoveState State, float Speed) Go(Burden burden, ICollisionWorld world, float forward = 1f, Buttons buttons = Buttons.Sprint, byte load = 0, byte slow = 0, float seconds = 6f)
    {
        var s = new MoveState { Burden = burden, Load = load, Slow = slow, Flags = MoveFlags.Grounded };
        if (burden.Pulls())
            (s.Cart, s.Axle) = (1, new Vector3(0f, 0f, CartShape.Longest));
        float from = 0f;
        for (int i = 0; i < seconds * 30; i++)
        {
            if (i == (int)(seconds * 30) - 30)
                from = s.Position.Z;
            Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, forward, 0f, buttons), world, new FrameTable(), i);
        }
        return (s, from - s.Position.Z);
    }

    [Fact]
    public void Horses_are_fast_and_never_tire_whoever_rides_them()
    {
        Assert.Equal(Locomotion.TrotSpeed, Go(Burden.Horse, new Flat(), buttons: Buttons.None).Speed, 1);
        var (rider, speed) = Go(Burden.Horse, new Flat(), seconds: 20f);
        Assert.Equal(Locomotion.GallopSpeed, speed, 1);
        Assert.Equal(Locomotion.MaxStamina, rider.Stamina);
        Assert.Equal(Burden.Horse, rider.Burden);
        Assert.Equal(Locomotion.TeamSpeed, Go(Burden.Team, new Flat()).Speed, 1);
    }

    [Theory]
    [InlineData(Burden.None)]
    [InlineData(Burden.Shoulder)]
    [InlineData(Burden.Cart)]
    [InlineData(Burden.Horse)]
    [InlineData(Burden.Team)]
    public void Everyone_is_quicker_on_a_road(Burden burden) =>
        Assert.Equal(Locomotion.RoadSpeed, Go(burden, new Flat(road: true), buttons: Buttons.None).Speed / Go(burden, new Flat(), buttons: Buttons.None).Speed, 2);

    [Fact]
    public void A_load_counts_half_on_a_road_and_half_for_a_horse()
    {
        float Part(Burden burden, bool road) => Go(burden, new Flat(road: road), load: 40).Speed / Go(burden, new Flat(road: road)).Speed;
        Assert.Equal(0.6f, Part(Burden.Cart, false), 2);
        Assert.Equal(0.8f, Part(Burden.Cart, true), 2);
        Assert.Equal(0.8f, Part(Burden.Team, false), 2);
        Assert.Equal(0.9f, Part(Burden.Team, true), 2);
        // What the rider carries weighs less on a horse too.
        Assert.Equal(0.8f, Go(Burden.Horse, new Flat(), slow: 40).Speed / Go(Burden.Horse, new Flat()).Speed, 2);
    }

    [Fact]
    public void Boats_float_go_with_the_current_and_hardly_move_on_land()
    {
        var hull = Hull.Of(BoatKind.Longboat);
        var (still, speed) = Go(Burden.Boat, new Flat(3f));
        Assert.Equal(hull.Speed, speed, 1);
        Assert.Equal(3f - hull.Draft, still.Position.Y, 2);
        Assert.False(still.Swimming);
        var downstream = new Vector3(0f, 0f, -0.9f);
        Assert.Equal(hull.Speed + 1.8f, Go(Burden.Boat, new Flat(3f, downstream)).Speed, 1);
        Assert.Equal(1.8f, Go(Burden.Boat, new Flat(3f, downstream), forward: 0f).Speed, 1);
        // Even the strongest river can be rowed up.
        Assert.Equal(hull.Speed - 1.8f, Go(Burden.Boat, new Flat(3f, -downstream)).Speed, 1);
        Assert.Equal(Locomotion.BeachedSpeed, Go(Burden.Boat, new Flat()).Speed, 1);
    }

    [Fact]
    public void Horses_wade_and_swim_and_stay_with_their_rider()
    {
        var (deep, speed) = Go(Burden.Horse, new Flat(4f));
        Assert.Equal(4f - Locomotion.HorseDraft, deep.Position.Y, 2);
        Assert.InRange(speed, 2f, 3f);
        Assert.Equal(Burden.Horse, deep.Burden);
        var (shallow, wades) = Go(Burden.Horse, new Flat(0.8f));
        Assert.Equal(0f, shallow.Position.Y, 2);
        Assert.InRange(wades, speed, Locomotion.GallopSpeed - 1f);
    }

    [Fact]
    public void Nobody_jumps_with_what_they_ride()
    {
        float Highest(Burden burden, ICollisionWorld world)
        {
            var s = new MoveState { Burden = burden, Flags = MoveFlags.Grounded, Cart = 1, Axle = new Vector3(0f, 0f, CartShape.Longest) };
            float top = 0f;
            for (int i = 0; i < 40; i++)
            {
                Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 1f, 0f, i == 10 ? Buttons.Jump : Buttons.None), world, new FrameTable(), i);
                top = MathF.Max(top, s.Position.Y);
            }
            return top;
        }
        Assert.Equal(0f, Highest(Burden.Horse, new Flat()), 2);
        Assert.Equal(0f, Highest(Burden.Team, new Flat()), 2);
        Assert.Equal(0f, Highest(Burden.Boat, new Flat()), 2);
    }

    // --- Together -------------------------------------------------------------------------------

    private static readonly ObjectForm Longboat = ObjectForm.BoatOf(BoatKind.Longboat);

    private static uint Put(Session s, ObjectForm form, Vector3 at, params ItemStack[] cargo) =>
        s.Objects.Add(MountShape.Pose(at with { Y = s.Map.HeightAt(at.X, at.Z) }, 0f), resting: true, form, cargo);

    private static uint Only(Session s, ObjectKind kind) => Assert.Single(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == kind);

    [Fact]
    public void Only_one_can_ride_a_horse_and_everyone_sees_it()
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint horse = Put(s, ObjectForm.HorseOf(2), Start() + new Vector3(1f, 0f, 0f));
        s.Run(20);
        Assert.Equal(2, ann.Objects[horse].Form.Variant);
        ann.Mount(horse);
        ben.Mount(horse);
        s.Run(6);
        var rider = Assert.Single(s.Clients, c => c.Predicted.Burden == Burden.Horse);
        var watcher = s.Clients.Single(c => c != rider);
        Assert.Equal(new Ridden(ObjectForm.HorseOf(2)), rider.Rides);
        Assert.Equal(new Ridden(ObjectForm.HorseOf(2)), watcher.Entities[rider.LocalId].Rides);
        Assert.False(watcher.Objects.ContainsKey(horse));
        // Someone who comes later sees it too.
        Assert.Equal(2, s.Join("Cid").Entities[rider.LocalId].Rides!.Value.Form.Variant);

        // They can't do anything else up there.
        uint log = s.Objects.Add(new ObjectPose(Start() + new Vector3(0f, 0.3f, 1f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.57f)), resting: true);
        rider.Lift(log);
        s.Run(5);
        Assert.NotNull(s.Objects.FormOf(log));
        s.Control = c => c == rider ? (0f, 1f, 0f, Buttons.Sprint) : default;
        var from = rider.Predicted.Position;
        s.Run(60);
        Assert.InRange(Vector3.Distance(from, rider.Predicted.Position), 17f, 25f);
        s.Control = null;
        rider.PutDown();
        s.Run(30);
        Assert.Equal((Burden.None, null), (rider.Predicted.Burden, rider.Rides));
        Assert.Null(watcher.Entities[rider.LocalId].Rides);
        horse = Only(s, ObjectKind.Horse);
        Assert.Equal(ObjectForm.HorseOf(2), s.Objects.FormOf(horse));
        // They stand beside it, not inside.
        Assert.InRange(Vector3.Distance(s.Objects.PoseOf(horse)!.Value.Position, rider.Predicted.Position), 0.9f, 1.6f);
    }

    [Fact]
    public void Nobody_mounts_from_far_away_or_through_a_wall_or_with_full_hands()
    {
        var s = new Session(Start(), data: Data);
        var ann = s.Join("Ann");
        uint far = Put(s, ObjectForm.HorseOf(0), Start() + new Vector3(8f, 0f, 0f)), near = Put(s, ObjectForm.HorseOf(1), Start() + new Vector3(1.2f, 0f, 0f));
        s.Run(20);
        ann.Mount(far);
        ann.Board(ann.LocalId);
        ann.Board(12345);
        s.Run(6);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        s.Wall = (_, _) => true;
        ann.Mount(near);
        s.Run(6);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        s.Wall = null;
        uint log = s.Objects.Add(new ObjectPose(Start() + new Vector3(0f, 0.3f, 1f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.57f)), resting: true);
        ann.Lift(log);
        s.Run(6);
        ann.Mount(near);
        s.Run(6);
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
    }

    [Fact]
    public void A_canoe_has_two_seats_and_whoever_is_left_rows_on()
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben"), cid = s.Join("Cid");
        var canoe = ObjectForm.BoatOf(BoatKind.Canoe);
        uint boat = Put(s, canoe, Start() + new Vector3(0.5f, 0f, 0f), new ItemStack(Log, 2));
        s.Run(20);
        ann.Mount(boat);
        s.Run(6);
        Assert.Equal(2, ben.Entities[ann.LocalId].Rides!.Value.Cargo);
        ben.Board(ann.LocalId);
        cid.Board(ann.LocalId);
        s.Run(6);
        var second = Assert.Single(s.Clients, c => c.Predicted.Burden == Burden.Seat);
        Assert.Equal(ann.LocalId, ann.Entities[second.LocalId].Rides!.Value.Driver);
        // Nobody can sit in the lap of someone who only sits there.
        s.Clients.Single(c => c != ann && c != second).Board(second.LocalId);
        s.Control = c => c == ann ? (0f, 1f, 1f, Buttons.None) : (1f, 1f, 0f, Buttons.Jump);
        s.Run(60);
        Assert.Single(s.Clients, c => c.Predicted.Burden == Burden.Seat);
        Assert.InRange(Vector3.Distance(ann.Predicted.Position, second.Predicted.Position), 1f, 1.4f);
        s.Control = null;

        s.Net.ServerEnd.RaiseDisconnected(s.Clients.IndexOf(ann), "");
        s.Clients.Remove(ann);
        s.Run(20);
        Assert.Equal(Burden.Boat, second.Predicted.Burden);
        Assert.Equal(new Ridden(canoe, Cargo: 2), second.Rides);
        second.PutDown();
        s.Run(20);
        Assert.Equal(new ItemStack(Log, 2), Assert.Single(s.Objects.CargoOf(Only(s, ObjectKind.Boat))!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Whoever_leaves_a_falling_boat_falls_on(bool rowerLeaves)
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint boat = Put(s, ObjectForm.BoatOf(BoatKind.Canoe), Start() + new Vector3(0.5f, 0f, 0f));
        s.Run(20);
        ann.Mount(boat);
        s.Run(6);
        ben.Board(ann.LocalId);
        s.Run(6);
        Assert.Equal(Burden.Seat, ben.Predicted.Burden);
        s.Server.MoveTo(ann.LocalId, Start() + new Vector3(0f, 60f, 0f));
        s.Run(55);
        float fast = s.Server.StateOf(ann.LocalId)!.Value.Velocity.Y;
        Assert.True(fast < -15f, $"{fast}");
        if (rowerLeaves)
            ann.PutDown();
        else
            ben.PutDown();
        s.Run(3);
        var left = s.Server.StateOf(ben.LocalId)!.Value;
        Assert.Equal(rowerLeaves ? Burden.Boat : Burden.None, left.Burden);
        Assert.True(left.Velocity.Y <= fast + 1f && !left.Grounded, $"{left.Velocity.Y} after {fast}");
    }

    [Theory]
    [InlineData(Hex.Frozen)]
    [InlineData(Hex.Rooted)]
    [InlineData(Hex.Slowed)]
    public void Nobody_rides_away_from_a_hex(Hex hex)
    {
        var s = new Session(Start(), data: Data);
        var ann = s.Join("Ann");
        uint boat = Put(s, ObjectForm.BoatOf(BoatKind.Canoe), Start() + new Vector3(0.5f, 0f, 0f));
        s.Run(20);
        Assert.True(s.Server.Curse(ann.LocalId, hex, 4f));
        s.Run(3);
        ann.Mount(boat);
        s.Run(6);
        var state = s.Server.StateOf(ann.LocalId)!.Value;
        Assert.Equal((hex, hex == Hex.Slowed ? Burden.Boat : Burden.None), (state.Hex, state.Burden));
        s.Run(130);
        Assert.Equal(Hex.None, s.Server.StateOf(ann.LocalId)!.Value.Hex);
        ann.Mount(boat);
        s.Run(6);
        Assert.Equal(Burden.Boat, ann.Predicted.Burden);
    }

    /// <summary>One rows, three sit. When the first leaves, the next has the oars and the others stay in their seats.</summary>
    [Fact]
    public void A_longboat_has_room_for_four()
    {
        var s = new Session(Start(), data: Data);
        var all = new[] { "Ann", "Ben", "Cid", "Dan", "Eve" }.Select(n => s.Join(n)).ToList();
        uint boat = Put(s, Longboat, Start() + new Vector3(0.5f, 0f, 0f));
        s.Run(20);
        all[0].Mount(boat);
        s.Run(6);
        foreach (var c in all.Skip(1))
        {
            c.Board(all[0].LocalId);
            s.Run(6);
        }
        Assert.Equal([Burden.Boat, Burden.Seat, Burden.Seat, Burden.Seat, Burden.None], all.Select(c => c.Predicted.Burden));
        Assert.Equal([0, 1, 2], all.Skip(1).Take(3).Select(c => (int)c.Rides!.Value.Seat));
        void Apart()
        {
            var places = all.Where(c => c.Predicted.Burden is Burden.Boat or Burden.Seat).Select(c => c.Predicted.Position).ToList();
            for (int i = 0; i < places.Count; i++)
                for (int k = 0; k < i; k++)
                    Assert.InRange(Vector3.Distance(places[i], places[k]), 0.7f, 4f);
        }
        Apart();
        all[0].PutDown();
        s.Run(10);
        Assert.Equal([Burden.None, Burden.Boat, Burden.Seat, Burden.Seat, Burden.None], all.Select(c => c.Predicted.Burden));
        Assert.All(all.Skip(2).Take(2), c => Assert.Equal(all[1].LocalId, c.Rides!.Value.Driver));
        s.Control = c => c == all[1] ? (0f, 1f, 1f, Buttons.None) : default;
        s.Run(60);
        Apart();
        // The seat that became free can be taken again.
        s.Control = null;
        s.Server.MoveTo(all[4].LocalId, all[1].Predicted.Position + new Vector3(0.5f, 0f, 0f));
        s.Run(10);
        all[4].Board(all[1].LocalId);
        s.Run(6);
        Assert.Equal((byte)0, all[4].Rides!.Value.Seat);
    }

    [Theory]
    [InlineData(BoatKind.Longboat, "boat")]
    [InlineData(BoatKind.Canoe, "canoe")]
    [InlineData(BoatKind.Raft, "raft")]
    public void Every_kind_of_boat_stays_what_it_is(BoatKind kind, string item)
    {
        var form = ObjectForm.BoatOf(kind);
        Assert.Equal(form, ObjectForm.From((byte)ObjectKind.Boat, form.Details));
        Assert.Equal(form, Data.Find(item)!.Form);
        Assert.NotNull(Data.RecipeFor(Data.Find(item)!));
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint boat = Put(s, form, Start() + new Vector3(0.8f, 0f, 0f));
        s.Run(20);
        Assert.Equal(form, ben.Objects[boat].Form);
        ann.Lift(boat);
        s.Run(6);
        Assert.Equal((1, null), (ann.Pack.CountOf(Data.Find(item)!.Index), ann.Shoulder));
        Assert.True(ann.StandBrought(0f));
        s.Run(30);
        boat = Only(s, ObjectKind.Boat);
        Assert.Equal(form, s.Objects.FormOf(boat));
        ann.Mount(boat);
        s.Run(6);
        Assert.Equal((Burden.Boat, kind), (ann.Predicted.Burden, ann.Predicted.Boat));
        Assert.Equal(form, ben.Entities[ann.LocalId].Rides!.Value.Form);
        ben.Board(ann.LocalId);
        s.Run(6);
        Assert.Equal(form, ben.Rides!.Value.Form);
        // No corrections: they know how fast it is.
        s.Control = c => c == ann ? (0f, 1f, 1f, Buttons.None) : default;
        s.Run(60);
        s.Control = null;
        ann.PutDown();
        ben.PutDown();
        s.Run(20);
        Assert.Equal(form, s.Objects.FormOf(Only(s, ObjectKind.Boat)));
    }

    [Fact]
    public void A_canoe_is_the_quickest_and_a_raft_the_slowest()
    {
        float Row(BoatKind kind)
        {
            var s = new MoveState { Burden = Burden.Boat, Boat = kind, Flags = MoveFlags.Grounded };
            for (int i = 0; i < 120; i++)
                Locomotion.Step(ref s, PlayerInput.Create((uint)i, 0f, 1f, 0f, Buttons.None), new Flat(3f), new FrameTable(), i);
            Assert.Equal(3f - Hull.Of(kind).Draft, s.Position.Y, 2);
            return s.Velocity.Length();
        }
        Assert.True(Row(BoatKind.Canoe) > Row(BoatKind.Longboat) + 0.5f);
        Assert.True(Row(BoatKind.Longboat) > Row(BoatKind.Raft) + 0.5f);
    }

    [Fact]
    public void Boats_carry_a_few_logs_and_can_be_carried_when_empty()
    {
        var s = new Session(Start(), data: Data);
        var ann = s.Join("Ann");
        uint boat = Put(s, Longboat, Start() + new Vector3(0.8f, 0f, 0f));
        for (int i = 0; i <= Data.Hauling.BoatHolds; i++)
        {
            uint log = s.Objects.Add(new ObjectPose(Start() + new Vector3(0f, 0.3f, 0.8f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.57f)), resting: true);
            s.Run(20);
            ann.Lift(log);
            s.Run(5);
            ann.LoadCart(boat);
            s.Run(5);
        }
        Assert.Equal(Data.Hauling.BoatHolds, s.Objects.CargoOf(boat)!.Sum(c => c.Count));
        Assert.Equal(Burden.Shoulder, ann.Predicted.Burden);
        ann.PutDown();
        s.Run(10);
        ann.Lift(boat);
        s.Run(5);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        for (int i = 0; i < Data.Hauling.BoatHolds; i++)
        {
            ann.UnloadCart(boat, Log);
            s.Run(5);
            ann.PutDown();
            s.Run(5);
        }
        ann.Lift(boat);
        s.Run(5);
        Assert.Equal(1, ann.Pack.CountOf(Data.Find("boat")!.Index));
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Boat);
        ann.StandBrought(0f);
        s.Run(20);
        Only(s, ObjectKind.Boat);
        Assert.Equal(0, ann.Pack.CountOf(Data.Find("boat")!.Index));
    }

    [Fact]
    public void A_horse_pulls_a_cart_and_getting_off_takes_two_steps()
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint horse = Put(s, ObjectForm.HorseOf(0), Start() + new Vector3(0.6f, 0f, 0f));
        Vector3 axle = Start() + new Vector3(0f, 0f, CartShape.Longest);
        axle.Y = s.Map.HeightAt(axle.X, axle.Z);
        uint cart = s.Objects.Add(CartShape.Pose(axle, Start()), resting: true, ObjectForm.Cart, [new ItemStack(Log, 8)]);
        s.Run(20);
        ann.Mount(horse);
        s.Run(6);
        ann.Pull(cart);
        s.Run(6);
        Assert.Equal((Burden.Team, cart), (ann.Predicted.Burden, ann.Predicted.Cart));
        Assert.Equal(8 * Data.Hauling.SlowPercentEach, ann.Predicted.Load);
        s.Control = c => c == ann ? (0f, 1f, 0f, Buttons.None) : default;
        s.Run(60);
        Assert.InRange(Vector3.Distance(axle, s.Objects.PoseOf(cart)!.Value.Position), 7f, 14f);
        s.Control = null;
        ann.PutDown();
        s.Run(6);
        Assert.Equal(Burden.Horse, ann.Predicted.Burden);
        s.Run(30);
        Assert.True(ben.Objects[cart].Resting);
        ann.PutDown();
        s.Run(6);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        Only(s, ObjectKind.Horse);
    }

    [Fact]
    public void Every_save_has_every_horse_boat_and_log_exactly_once()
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
        var s = new Session(Start(), store, Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        Put(s, ObjectForm.HorseOf(3), Start() + new Vector3(1f, 0f, 0f));
        Put(s, Longboat, Start() + new Vector3(-1f, 0f, 0f), new ItemStack(Log, 3));
        var end = Start() + new Vector3(0f, 0f, -1f);
        uint cart = s.Objects.Add(CartShape.Pose(end + new Vector3(0f, 0f, CartShape.Longest), end), resting: true, ObjectForm.Cart, [new ItemStack(Log, 2)]);
        var random = new Random(7);
        var did = new HashSet<Burden>();
        ushort boatItem = Data.Find("boat")!.Index;
        for (int i = 0; i < 2500; i++)
        {
            var who = s.Clients[random.Next(2)];
            uint? Any(ObjectKind kind) => s.Objects.Ids.Cast<uint?>().FirstOrDefault(id => s.Objects.FormOf(id!.Value)!.Value.Kind == kind);
            switch (random.Next(10))
            {
                case 0 or 1 when Any(random.Next(2) == 0 ? ObjectKind.Horse : ObjectKind.Boat) is { } mount: who.Mount(mount); break;
                case 2: who.Board((who == ann ? ben : ann).LocalId); break;
                case 3 when Any(ObjectKind.Log) is { } log: who.Lift(log); break;
                case 4 when Any(ObjectKind.Boat) is { } boat: who.LoadCart(boat); break;
                case 5 when Any(ObjectKind.Boat) is { } boat: who.UnloadCart(boat, Log); who.Lift(boat); break;
                case 6: who.Pull(cart); break;
                case 7 or 8 when !who.StandBrought(random.Next(4)): who.PutDown(); break;
                case 9: who.Teleport(Start().X + random.Next(-1, 2), Start().Z + random.Next(-1, 2)); break;
            }
            s.Run(random.Next(1, 5));
            did.UnionWith(s.Clients.Select(c => c.Predicted.Burden));
            s.Server.SaveNow();
            Assert.Equal(5, saved.Values.Sum(o => o.Form.Kind == ObjectKind.Log ? 1 : o.Contents.Where(c => c.Item == "log").Sum(c => c.Count)));
            Assert.Single(saved.Values, o => o.Form == ObjectForm.HorseOf(3));
            Assert.Equal(1, saved.Values.Count(o => o.Form.Kind == ObjectKind.Boat || o.Contents.Any(c => c.Item == Data.Items[boatItem].Id)) + s.Clients.Sum(c => s.Server.PackOf(c.LocalId).CountOf(boatItem)));
            Assert.Single(saved.Values, o => o.Form.Kind == ObjectKind.Cart);
        }
        Assert.True(ann.Joined && ben.Joined);
        Assert.Superset(new HashSet<Burden> { Burden.Horse, Burden.Team, Burden.Boat, Burden.Seat, Burden.Shoulder }, did);
    }

    /// <summary>Those far away are only told about now and then.</summary>
    [Fact]
    public void A_distant_rider_moves_evenly()
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint horse = Put(s, ObjectForm.HorseOf(0), Start() + new Vector3(0.6f, 0f, 0f));
        s.Run(20);
        ann.Mount(horse);
        s.Run(6);
        s.Server.MoveTo(ben.LocalId, Start() + new Vector3(0f, 0f, 60f));
        s.Control = c => c == ann ? (0f, 1f, 0f, Buttons.Sprint) : default;
        s.Run(60);
        float from = 0f, least = 100f, most = 0f, furthest = 0f;
        for (int i = 0; i < 100; i++)
        {
            s.Run(1);
            var seen = ben.Entities[ann.LocalId].Sample(ben.ViewTick(s.Now)).Position;
            if (i > 0)
                (least, most) = (MathF.Min(least, from - seen.Z), MathF.Max(most, from - seen.Z));
            from = seen.Z;
            furthest = MathF.Max(furthest, Vector3.Distance(seen, ben.Predicted.Position));
        }
        Assert.True(furthest > 100f);
        Assert.InRange(least, 0.3f, 0.4f);
        Assert.InRange(most, 0.4f, 0.5f);
    }

    /// <summary>A wall along x = at, with an opening one can look through.</summary>
    private static Func<Vector3, Vector3, bool> WallAt(float x, bool window) => (a, b) => (a.X < x) != (b.X < x) && !(window && a.Y != b.Y);

    [Fact]
    public void Nobody_gets_through_a_wall_by_getting_onto_something_behind_it()
    {
        var s = new Session(Start(), data: Data) { SolidWalls = true };
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        uint horse = Put(s, ObjectForm.HorseOf(0), Start() + new Vector3(1.5f, 0f, 0f));
        s.Run(20);
        // They can see it through a window, but that is all.
        s.Wall = WallAt(Start().X + 0.8f, window: true);
        ann.Mount(horse);
        s.Run(6);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        s.Wall = null;
        ann.Mount(horse);
        s.Run(6);
        Assert.Equal(Burden.Horse, ann.Predicted.Burden);
        ann.PutDown();
        s.Run(6);

        // A boat with its back to a wall has its second seat on this side of it.
        s.Server.MoveTo(ann.LocalId, Start());
        s.Server.MoveTo(ben.LocalId, Start() + new Vector3(-0.8f, 0f, 0f));
        uint boat = s.Objects.Add(MountShape.Pose(Start(), MathF.PI / 2f), resting: true, Longboat);
        s.Run(20);
        ann.Mount(boat);
        s.Run(6);
        Assert.Equal(Burden.Boat, ann.Predicted.Burden);
        s.Wall = WallAt(Start().X + 0.6f, window: false);
        ben.Board(ann.LocalId);
        s.Run(20);
        Assert.Equal(Burden.Seat, ben.Predicted.Burden);
        Assert.InRange(ben.Predicted.Position.X - Start().X, 0.2f, 0.6f);
        ben.PutDown();
        s.Run(20);
        Assert.Equal(Burden.None, ben.Predicted.Burden);
        Assert.True(ben.Predicted.Position.X < Start().X + 0.6f);
    }

    [Theory]
    [InlineData(ObjectKind.Horse)]
    [InlineData(ObjectKind.Boat)]
    public void Getting_off_or_on_in_the_air_saves_nobody_from_a_fall(ObjectKind kind)
    {
        var s = new Session(Start(), data: Data);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben"), cid = s.Join("Cid");
        uint mount = Put(s, kind == ObjectKind.Boat ? Longboat : ObjectForm.HorseOf(0), Start() + new Vector3(0.8f, 0f, 0f));
        s.Run(20);
        ann.Mount(mount);
        s.Run(6);
        ben.Board(ann.LocalId);
        s.Run(6);
        Assert.Equal(kind == ObjectKind.Boat ? Burden.Seat : Burden.None, ben.Predicted.Burden);
        // Away from where new players arrive, and high up.
        Vector3 high = BeastTests.Field + new Vector3(0f, 40f, 0f);
        uint waiting = Put(s, ObjectForm.HorseOf(1), BeastTests.Field + new Vector3(1f, 0f, 0f));
        var fell = new HashSet<ClientSession>();
        foreach (var c in s.Clients)
        {
            c.Died += (cause, _) => { if (cause == DeathCause.Fell) fell.Add(c); };
            c.Hurt += (cause, _, _) => { if (cause == DeathCause.Fell) fell.Add(c); };
        }
        s.Server.MoveTo(ann.LocalId, high);
        s.Server.MoveTo(cid.LocalId, high);
        for (int i = 0; i < 150; i++)
        {
            if (kind == ObjectKind.Horse)
                ann.PutDown();
            cid.Mount(waiting);
            s.Run(1);
        }
        Assert.Equal(kind == ObjectKind.Boat ? 3 : 2, fell.Count);
    }

    [Fact]
    public void Riders_have_no_hand_free_for_what_lies_on_the_ground()
    {
        var s = new Session(Start(), data: Data);
        var ann = s.Join("Ann");
        uint horse = Put(s, ObjectForm.HorseOf(0), Start() + new Vector3(0.8f, 0f, 0f));
        s.Run(20);
        ann.Mount(horse);
        s.Run(6);
        ann.GiveItem(Data.Find("stone")!.Index, 3);
        s.Run(6);
        ann.DropItem(0, 3);
        s.Run(60);
        uint bag = Only(s, ObjectKind.Drop);
        ann.PickUp(bag);
        s.Run(6);
        Only(s, ObjectKind.Drop);
        ann.PutDown();
        s.Run(20);
        ann.PickUp(bag);
        s.Run(6);
        Assert.DoesNotContain(s.Objects.Ids, id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop);
    }

    // --- Taming ---------------------------------------------------------------------------------

    private static readonly CreatureRules Horse = Data.Animals!.Kinds.Single(k => k.Kind == CreatureKind.Horse);

    /// <summary>Someone walks up to a wild horse with something in hand and offers it again and again.</summary>
    private static (Session S, ClientSession Ann, WorldCreatures.Creature Horse, List<int> Meals) Approach(string? food, Buttons buttons = Buttons.None, int seconds = 45)
    {
        var s = new Session(BeastTests.Field, data: Data);
        var ann = s.Join("Ann");
        if (food != null)
            ann.GiveItem(Data.Find(food)!.Index, 10);
        s.Run(10);
        Vector2 at = new(BeastTests.Field.X, BeastTests.Field.Z - 20f);
        var horse = s.Server.Creatures!.Add(Horse, at, s.Server.CurrentTick);
        var meals = new List<int>();
        ann.Fed += (_, eaten, _) => meals.Add(eaten);
        s.Control = _ =>
        {
            var to = horse.Trail.At(s.Server.CurrentTick) - new Vector2(ann.Predicted.Position.X, ann.Predicted.Position.Z);
            return (0f, to.Length() > 3f ? 1f : 0f, MathF.Atan2(-to.X, -to.Y), buttons);
        };
        for (int i = 0; i < seconds * 30 && s.Server.Creatures.All.ContainsKey(horse.Id); i++)
        {
            s.Run(1);
            if (i % 15 == 0)
                ann.Feed(horse.Id);
        }
        s.Run(5);
        return (s, ann, horse, meals);
    }

    [Fact]
    public void A_wild_horse_trusts_whoever_feeds_it_a_few_times()
    {
        var (s, ann, horse, meals) = Approach("berries");
        Assert.Equal([1, 2, 3, 4], meals);
        Assert.Equal(6, ann.Pack.Slots.Sum(x => x.Count));
        Assert.False(s.Server.Creatures!.All.ContainsKey(horse.Id));
        s.Run(30);
        uint tame = Only(s, ObjectKind.Horse);
        Assert.Equal(horse.Id % MountShape.Coats, s.Objects.FormOf(tame)!.Value.Variant);
        ann.Mount(tame);
        s.Run(10);
        Assert.Equal(Burden.Horse, ann.Predicted.Burden);
    }

    [Theory]
    [InlineData(null, Buttons.None)]
    [InlineData("stone", Buttons.None)]
    [InlineData("berries", Buttons.Sprint)]
    public void It_runs_from_whoever_has_nothing_or_runs(string? food, Buttons buttons)
    {
        var (s, _, horse, meals) = Approach(food, buttons, seconds: 12);
        Assert.Empty(meals);
        Assert.True(s.Server.Creatures!.All.ContainsKey(horse.Id));
    }

    [Fact]
    public void What_people_ride_survives_the_way_over_the_net()
    {
        foreach (var what in new Ridden?[] { null, new(ObjectForm.HorseOf(3)), new(Longboat, Cargo: 4), new(Longboat, Driver: 70_000, Seat: 2), new(ObjectForm.BoatOf(BoatKind.Raft), Cargo: 1) })
        {
            var w = new PacketWriter();
            Ridden.Write(w, what);
            var r = new PacketReader(w.Span);
            Assert.Equal(what, Ridden.Read(ref r));
            Assert.True(r.Complete);
        }
    }
}
