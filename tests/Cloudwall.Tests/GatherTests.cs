using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Cloudwall.Storage;
using Xunit;

namespace Cloudwall.Tests;

public sealed class GatherTests : IDisposable
{
    internal static readonly LandMap Land = LandMap.Load(Path.Combine(AppContext.BaseDirectory, "testland.cwmap"));
    internal static readonly GameData Data = GameData.Parse("""
        [
          { "id": "branch", "name": "Branch", "kg": 0.5, "stack": 20 },
          { "id": "stone", "name": "Stone", "kg": 1.5, "stack": 20 },
          { "id": "plank", "name": "Plank", "kg": 2, "stack": 10 },
          { "id": "axe", "name": "Axe", "kg": 2, "uses": 100, "tool": "axe" },
          { "id": "pick", "name": "Pick", "kg": 2, "uses": 100, "tool": "pick" },
          { "id": "shovel", "name": "Shovel", "kg": 2, "uses": 3, "tool": "shovel" },
          { "id": "brittle", "name": "Brittle axe", "kg": 2, "uses": 2, "tool": "axe" },
          { "id": "great", "name": "Great axe", "kg": 2, "tool": "axe", "power": 100 },
          { "id": "log", "name": "Log", "kg": 120, "large": true }
        ]
        """, """
        { "pack": { "slots": 24, "comfortKg": 40, "maxKg": 60, "slowestPercent": 50 }, "dropMinutes": 60,
          "gathering": { "treeHits": [6, 10], "boulderHits": [4, 16], "boulderStones": [3, 24], "trunkHitsPerLog": 3, "logHits": 16,
                         "planksPerLog": 4, "branchesPerTree": 3, "notchCounts": 2 } }
        """);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-gather").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>Everyone stands on the ground wherever they are.</summary>
    internal sealed class Ground(TerrainMap map) : ICollisionWorld
    {
        public Func<Vector3, Vector3, bool>? Wall;
        public bool Solid;
        public Func<Vector3, bool>? Snow;
        public bool OnSnow(Vector3 feet) => Snow?.Invoke(feet) == true;
        /// <summary>The only place where a hook holds on.</summary>
        public Func<Vector3?>? Hooks;
        /// <summary>From now on the ground of another map counts.</summary>
        public void Follow(TerrainMap other) => map = other;

        public bool Hook(Vector3 from, Vector3 to, out Vector3 at, out ushort frame)
        {
            (at, frame) = (Hooks?.Invoke() ?? to, 0);
            return Hooks?.Invoke() is { } h && Vector3.Distance(from + Vector3.Normalize(to - from) * Vector3.Distance(from, h), h) < 0.5f;
        }

        public bool WallBetween(Vector3 from, Vector3 to) => Wall?.Invoke(from, to) == true;

        public bool Ray(Vector3 from, Vector3 to, out Vector3 at)
        {
            for (int i = 0; i <= 20; i++)
                if ((at = Vector3.Lerp(from, to, i / 20f)).Y < map.HeightAt(at.X, at.Z) || Wall?.Invoke(from, at) == true)
                    return true;
            foreach (var (shape, place) in _islands)
            {
                if (Vector2.Distance(new Vector2(from.X, from.Z), new Vector2(place.X, place.Z)) > shape.Radius + 50f)
                    continue;
                // Fine enough for what is thrown and seen, and exact straight down.
                for (float t = 0f, step = MathF.Min(0.05f, 0.1f / Vector3.Distance(from, to)); t <= 1f; t += step)
                    if (Vector3.Lerp(from, to, t) - place is var p && shape.GroundAt(p.X, p.Z) is var top && p.Y < top && p.Y > top - 1.5f)
                    {
                        at = place + (from.X == to.X && from.Z == to.Z ? p with { Y = top } : p);
                        return true;
                    }
            }
            at = to;
            return false;
        }

        public float WaterAt(Vector3 feet, out Vector3 flow)
        {
            foreach (var (shape, place) in _islands)
                if (shape.WaterAt(feet.X - place.X, feet.Z - place.Z, out flow) + place.Y is var river && MathF.Abs(river - feet.Y) < 4f)
                    return river;
            flow = default;
            return map.Inside(feet) == null ? map.Land.WaterAt(feet.X, feet.Z, out _) : float.NaN;
        }

        private readonly Dictionary<ushort, IslandShape> _shapes = [];
        private readonly List<(IslandShape Shape, Vector3 At)> _islands = [];

        public void PlaceFrames(FrameTable frames, double tick)
        {
            _islands.Clear();
            foreach (var frame in frames.All)
            {
                if (!_shapes.TryGetValue(frame.Id, out var shape))
                    _shapes[frame.Id] = shape = new IslandShape(frame.ShapeSeed, frame.Radius);
                _islands.Add((shape, frame.PositionAt(tick)));
            }
        }

        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit)
        {
            hit = default;
            // Walls only stop what goes sideways. Only those tests know of them that care how someone gets past.
            for (float t = 0.05f; Solid && motion.Y == 0f && t <= 1f; t += 0.05f)
                if (Wall?.Invoke(feet + Vector3.UnitY, feet + Vector3.UnitY + motion * t) == true)
                {
                    hit = new SweepHit { Travel = motion * (t - 0.05f), Normal = -Vector3.Normalize(motion) };
                    return true;
                }
            float ground = map.HeightAt(feet.X, feet.Z);
            // Underground there are only floors. Stairs are as low as where they lead.
            if (map.Inside(feet) is var (cellar, cell))
                ground = cellar.Height - (cell.InRoom ? Cellar.FloorDepth : Tunnels.FloorDepth);
            foreach (var (shape, at) in _islands)
                if (shape.GroundAt(feet.X - at.X, feet.Z - at.Z) + at.Y is var top && feet.Y > top - 1.5f)
                    ground = top;
            if (motion.Y >= 0f || !(feet.Y + motion.Y < ground))
                return false;
            hit = new SweepHit { Travel = new Vector3(0f, MathF.Min(0f, ground - feet.Y), 0f), Normal = Vector3.UnitY };
            return true;
        }
    }

    internal sealed class Session
    {
        public readonly FakeNetwork Net;
        public readonly GameServer Server;
        public readonly TerrainMap Map;
        public readonly FakeObjectPhysics Physics = new();
        public readonly List<ClientSession> Clients = [];
        private int _tick;
        public double Now => _tick * (double)SimConfig.TickDelta;
        public WorldObjects Objects => Server.Objects!;
        /// <summary>Says whether a wall is between two points.</summary>
        public Func<Vector3, Vector3, bool>? Wall { set => _ground.Wall = value; }
        /// <summary>Says where snow lies.</summary>
        public Func<Vector3, bool>? Snow { set => _ground.Snow = value; }
        public bool SolidWalls { set => _ground.Solid = value; }
        private readonly Ground _ground;
        /// <summary>The only place where a hook holds on.</summary>
        public Vector3? Hooks;
        /// <summary>Someone whose connection hangs, so that nothing arrives from them.</summary>
        public ClientSession? Silent;
        /// <summary>What everyone does, if they should do more than stand and swing.</summary>
        public Func<ClientSession, (float X, float Y, float Yaw, Buttons Buttons)>? Control;
        public Func<ClientSession, float>? Pitch;

        /// <summary>Who comes along the roads in new worlds. Always the same trader with one guard and one mule if left out.</summary>
        [ThreadStatic] public static Func<Biome, uint>? Caravans;

        public Session(Vector3 spawn, IWorldStore? store = null, GameData? data = null, bool caves = false, int delay = 1, Func<long>? clock = null, bool tame = true, uint tick = 1, bool islands = false, int? islandSeed = null, LandMap? land = null, RoadMap? roads = null, bool? pirates = null, bool keys = false, IslandTheme[]? themes = null, bool meadow = false)
        {
            _keys = keys ? [] : null;
            Map = new TerrainMap(land ?? Land);
            Net = new FakeNetwork(delay);
            Server = new GameServer(Net.ServerEnd, new FleetCollision(_ground = new Ground(Map) { Hooks = () => Hooks }), new ServerOptions
            {
                TestMeadow = meadow, NamesNeedKeys = keys, Admins = keys ? ["everyone"] : [],
                Terrain = Map, Roads = roads, Store = store, Data = data ?? Data, ObjectPhysics = Physics, AllowShortcuts = true, VoidHeight = -850f,
                SpawnPoint = (_, _) => spawn, Sky = SkyKind.Clear, Caves = caves, Clock = clock, Tame = tame, Pirates = pirates, Islands = islands, IslandSeed = islandSeed, Themes = themes,
                // Or it would depend on when the tests run, and animals are bolder at night.
                TimeOfDay = 0.5f,
                Caravans = Caravans ?? (_ => TradeTests.Pair),
            }) { CurrentTick = tick };
        }

        /// <summary>Whether whoever joins works out where they are, like the game does. Otherwise they wait for the server.</summary>
        public bool Predicts;
        /// <summary>And whether they feel the ground as it is for them, and not as it is on the server.</summary>
        public bool OwnGround;
        /// <summary>The key of everyone, if this is a server where names need them. All are admins there.</summary>
        internal Dictionary<string, PlayerKey>? _keys;

        public ClientSession Join(string name, params string[] tools)
        {
            var ground = new Ground(Map) { Hooks = () => Hooks };
            var c = new ClientSession(Net.AddClient(), name, Predicts ? new FleetCollision(ground) : null, Map.Land)
            {
                Key = _keys == null ? null : _keys.TryGetValue(name, out var key) ? key : _keys[name] = PlayerKey.Create(),
            };
            Clients.Add(c);
            Run(_keys != null ? 20 : 10);
            if (OwnGround)
                ground.Follow(c.Terrain!);
            foreach (string tool in tools)
                c.GiveItem(Data.Find(tool)!.Index, 1);
            Run(10);
            return c;
        }

        public void Run(int ticks, ClientSession? busy = null, Vector3 at = default)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in Clients)
                {
                    c.Poll(Now);
                    if (c == Silent)
                        continue;
                    if (Control != null)
                    {
                        var (x, y, yaw, buttons) = Control(c);
                        c.Tick(x, y, yaw, buttons, Now, Pitch?.Invoke(c) ?? 0f);
                        continue;
                    }
                    // A weapon needs a press for every strike.
                    Vector3 from = c.Predicted.Position - at;
                    c.Tick(0, 0, MathF.Atan2(from.X, from.Z), c == busy && Now * SimConfig.TickRate % 10 >= 1 ? Buttons.Attack : Buttons.None, Now);
                }
            }
        }

        /// <summary>Swings until something is true, and returns how many ticks that took.</summary>
        public int Until(Func<bool> done, ClientSession busy, Vector3 at, int limit = 600)
        {
            int i = 0;
            for (; i < limit && !done(); i++)
                Run(1, busy, at);
            Assert.True(i < limit, "it never happened");
            Run(5);
            return i;
        }
    }

    private static (PropId Id, Prop Prop) Pick(Func<Prop, bool> wanted, bool finds = false)
    {
        var flora = new Flora(Land);
        for (int z = -12; z < 12; z++)
            for (int x = -12; x < 12; x++)
                foreach (var p in finds ? flora.FindsIn((x, z)) : flora.InTile((x, z)))
                    // On its own, so that nothing else is nearer.
                    if (wanted(p) && (finds || flora.InFront(p.Position + new Vector3(0, 0, p.Radius + 1f), -Vector3.UnitZ, 5f)?.Prop.Position == p.Position))
                        return (new PropId((short)x, (short)z, p.Index), p);
        throw new InvalidOperationException("none");
    }

    private static readonly (PropId Id, Prop Prop) Tree = Pick(p => p.IsTree && p.Scale is > 1.1f and < 1.2f);
    private static readonly (PropId Id, Prop Prop) Boulder = Pick(p => p.Kind == PropKind.Rock && p.Scale is > 1f and < 1.5f);
    private static Vector3 Beside(in Prop p) => p.Position + new Vector3(0, 0.05f, p.Radius + 0.8f);
    private static int Carried(ClientSession c, string item) => c.Pack.Slots.Where(s => !s.Empty && Data.Items[s.Item].Id == item).Sum(s => s.Count);
    private static List<RemoteObject> Of(ClientSession c, ObjectKind kind) => [.. c.Objects.Values.Where(o => o.Kind == kind)];

    [Fact]
    public void Finds_lie_in_the_open_and_new_players_have_enough_nearby()
    {
        var flora = new Flora(Land);
        int count = 0;
        for (int z = -16; z < 16; z++)
            for (int x = -16; x < 16; x++)
                foreach (var p in flora.FindsIn((x, z)))
                {
                    count++;
                    Assert.Equal((x, z), TerrainMap.TileOf((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z)));
                    Assert.InRange(p.Index, 64, 127);
                    Assert.False(Land.HasWater((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z)));
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            foreach (var tree in flora.InTile((x + dx, z + dz)))
                                Assert.True(Vector2.Distance(new(tree.Position.X, tree.Position.Z), new(p.Position.X, p.Position.Z)) > tree.Radius + 0.3f);
                }
        Assert.InRange(count, 3000, 20000);
        foreach (var start in Land.Starts)
        {
            var near = from x in Enumerable.Range(-1, 3) from z in Enumerable.Range(-1, 3)
                       let home = TerrainMap.TileOf((int)start.X, (int)start.Z)
                       from p in flora.FindsIn((home.X + x, home.Z + z))
                       where Vector2.Distance(new(start.X, start.Z), new(p.Position.X, p.Position.Z)) < 60f select p.Kind;
            var found = near.ToList();
            Assert.True(found.Count(k => k == PropKind.Branch) >= 8 && found.Count(k => k == PropKind.Stone) >= 8,
                $"{start.Name}: {found.Count(k => k == PropKind.Branch)} branches, {found.Count(k => k == PropKind.Stone)} stones");
        }
    }

    [Fact]
    public void Every_tree_has_a_spot_of_its_own_and_the_ground_is_free_once_it_is_gone()
    {
        var flora = new Flora(Land);
        for (int z = -12; z < 12; z++)
            for (int x = -12; x < 12; x++)
                Assert.Equal(flora.InTile((x, z)).Count, flora.InTile((x, z)).Select(p => p.Index).Distinct().Count());
        var (id, tree) = Tree;
        int px = (int)tree.Position.X, pz = (int)tree.Position.Z;
        Assert.True(flora.Covers(px, pz) && flora.Find(id) == tree);
        int changes = 0;
        flora.Changed += _ => changes++;
        flora.Remove(id);
        flora.Remove(id);
        Assert.Equal(1, changes);
        Assert.False(flora.Covers(px, pz));
        Assert.Null(flora.Find(id));
        Assert.Null(flora.Find(id with { Index = 200 }));
    }

    [Fact]
    public void Felling_needs_an_axe_and_gives_the_same_trunk_and_logs_to_everyone()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        ClientSession ann = s.Join("Ann", "pick", "axe"), ben = s.Join("Ben");
        int struck = 0;
        ben.Struck += _ => struck++;
        s.Run(300, ann, tree.Position);
        Assert.True(struck == 0 && s.Map.Flora.Find(id) != null);
        ann.Hold(1);
        s.Run(5);
        Assert.Equal(Data.Find("axe")!.Index, ben.Entities[ann.LocalId].Held);
        s.Until(() => s.Map.Flora.Find(id) == null, ann, tree.Position);
        Assert.All(s.Clients, c => Assert.Null(c.Terrain!.Flora.Find(id)));
        // Nobody moves around the tree, so only some hits may land on the notch by luck.
        Assert.InRange(struck, 5, Data.Gathering!.HitsFor(tree));
        Assert.Equal(struck, ann.Pack.Slots[1].Wear);
        var trunk = Assert.Single(Of(ben, ObjectKind.Trunk));
        Assert.Equal(ObjectForm.TrunkOf(tree), trunk.Form);
        Assert.Equal(3, trunk.Form.Logs);

        // It must be at rest before it can be cut.
        s.Run(120);
        s.Until(() => Of(ben, ObjectKind.Trunk).Count == 0, ann, s.Objects.PoseOf(trunk.Id)!.Value.Position);
        Assert.Equal(3, Of(ben, ObjectKind.Log).Count);
        Assert.Equal(3, Of(ben, ObjectKind.Drop).Single().Items.Count);
        Assert.Equal(ann.Objects.Keys.Order(), ben.Objects.Keys.Order());

        s.Run(120);
        ann.Teleport(tree.Position.X, tree.Position.Z + 0.8f);
        s.Run(5);
        s.Until(() => Of(ben, ObjectKind.Log).Count == 2, ann, tree.Position);
        s.Run(60);
        Assert.Equal(4, Of(ben, ObjectKind.Drop).Single(o => Data.Items[o.Items.Item].Id == "plank").Items.Count);
    }

    [Fact]
    public void Hitting_the_notch_is_quicker()
    {
        var (id, tree) = Tree;
        int Fell(bool chase)
        {
            var s = new Session(Beside(tree));
            var ann = s.Join("Ann", "axe");
            int hits = 0;
            ann.Struck += struck =>
            {
                hits++;
                // Jump straight to the notch, or to the side facing away from it.
                float side = (struck.Notch ?? 0f) + (chase ? 0f : MathF.PI);
                ann.Teleport(tree.Position.X + MathF.Sin(side), tree.Position.Z + MathF.Cos(side));
            };
            s.Until(() => s.Map.Flora.Find(id) == null, ann, tree.Position);
            return hits;
        }
        int needed = Data.Gathering!.HitsFor(tree);
        Assert.Equal(needed, Fell(false));
        Assert.Equal((needed + 2) / 2, Fell(true));
    }

    [Fact]
    public void A_world_that_is_too_full_says_so()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        var ann = s.Join("Ann", "axe");
        for (int i = 0; i < 4995; i++)
            s.Objects.Add(new ObjectPose(new Vector3(i % 70 * 10f, 900f, i / 70 * 10f), Quaternion.Identity), resting: true);
        var refused = new List<Cloudwall.Shared.Building.BuildProblem>();
        ann.BuildRefused += refused.Add;
        s.Run(200, ann, tree.Position);
        Assert.NotNull(s.Map.Flora.Find(id));
        Assert.InRange(refused.Count, 1, 4);
        Assert.All(refused, r => Assert.Equal(Cloudwall.Shared.Building.BuildProblem.Littered, r));
    }

    [Fact]
    public void Boulders_break_into_all_their_stones()
    {
        var (id, boulder) = Boulder;
        var s = new Session(Beside(boulder));
        var ann = s.Join("Ann", "axe", "pick");
        s.Run(100, ann, boulder.Position);
        Assert.NotNull(s.Map.Flora.Find(id));
        ann.Hold(1);
        s.Until(() => s.Map.Flora.Find(id) == null, ann, boulder.Position);
        s.Run(90);
        Assert.Equal(Data.Gathering!.StonesFrom(boulder), Of(ann, ObjectKind.Drop).Sum(o => o.Items.Count));
    }

    /// <summary>The cuts are where whoever made them stood, everyone knows the same ones, and the trunk that falls has them too.</summary>
    [Fact]
    public void Everyone_sees_where_an_axe_went_into_a_tree()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        ClientSession ann = s.Join("Ann", "axe"), ben = s.Join("Ben");
        int cuts = 0;
        ben.Struck += struck => cuts += struck.Cut != null ? 1 : 0;
        s.Until(() => cuts == 3, ann, tree.Position);
        Assert.Equal(3, ben.ScarsOf(id).Count);
        Assert.Equal(ben.ScarsOf(id), ann.ScarsOf(id));
        Vector3 to = Vector3.Transform((ann.Predicted.Position - tree.Position) with { Y = 0f }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -tree.Yaw));
        Assert.All(ben.ScarsOf(id), scar =>
        {
            Assert.True(Vector3.Dot(Vector3.Normalize(to), scar.Out) > 0.8f);
            Assert.InRange(scar.Height, 0.3f, 2.1f);
        });
        // Someone who comes later
        var cid = s.Join("Cid");
        s.Run(40);
        Assert.Equal(ben.ScarsOf(id), cid.ScarsOf(id));

        s.Until(() => s.Map.Flora.Find(id) == null, ann, tree.Position);
        s.Run(3);
        var trunk = Assert.Single(Of(cid, ObjectKind.Trunk));
        Assert.True(cid.ScarsOf(trunk.Id).Count > 3);
        Assert.Equal(cid.ScarsOf(trunk.Id), ann.ScarsOf(trunk.Id));
        s.Run(40);
        Assert.Empty(cid.ScarsOf(id));
        s.Run(120);
        int before = ben.ScarsOf(trunk.Id).Count;
        s.Until(() => ben.ScarsOf(trunk.Id).Count > before, ann, s.Objects.PoseOf(trunk.Id)!.Value.Position);
        Assert.InRange(ben.ScarsOf(trunk.Id)[^1].Height, 0f, trunk.Form.Length);
        s.Until(() => Of(ben, ObjectKind.Trunk).Count == 0, ann, s.Objects.PoseOf(trunk.Id)!.Value.Position);
        s.Run(40);
        Assert.Empty(ben.ScarsOf(trunk.Id));
    }

    [Fact]
    public void Stones_come_off_a_boulder_while_it_is_worked_on()
    {
        var (id, boulder) = Boulder;
        var s = new Session(Beside(boulder));
        var ann = s.Join("Ann", "pick");
        int all = Data.Gathering!.StonesFrom(boulder);
        float done = 0f;
        ann.Struck += struck => done = struck.Progress;
        s.Until(() => done > 0.7f, ann, boulder.Position);
        s.Run(30);
        Assert.NotNull(s.Map.Flora.Find(id));
        Assert.InRange(Of(ann, ObjectKind.Drop).Sum(o => o.Items.Count), all / 2, all - 1);
        Assert.NotEmpty(ann.ScarsOf(id));
    }

    [Fact]
    public void Boulders_of_the_canyon_have_sulfur_in_them_and_others_do_not()
    {
        var data = LivingTests.Real;
        ushort sulfur = data.Find("sulfur")!.Index;
        foreach (bool canyon in new[] { true, false })
        {
            var (id, boulder) = Pick(p => p.Kind == PropKind.Rock && p.Scale is > 0.8f and < 1.6f
                && Land.BiomeAt((int)MathF.Floor(p.Position.X), (int)MathF.Floor(p.Position.Z)) == Biome.Canyon == canyon);
            var s = new Session(Beside(boulder), data: data);
            var ann = s.Join("Ann");
            ann.GiveItem(data.Find("stone_pick")!.Index, 1);
            s.Until(() => s.Map.Flora.Find(id) == null, ann, boulder.Position, 4000);
            s.Run(90);
            int found = Of(ann, ObjectKind.Drop).Where(o => o.Items.Item == sulfur).Sum(o => o.Items.Count) + ann.Pack.CountOf(sulfur);
            Assert.InRange(found, canyon ? 1 : 0, canyon ? 3 : 0);
        }
    }

    [Fact]
    public void Logs_stay_put_when_the_button_is_held_after_cutting_them()
    {
        var (_, tree) = Tree;
        var s = new Session(Beside(tree));
        var ann = s.Join("Ann", "great");
        uint trunk = s.Objects.Add(new ObjectPose(tree.Position + new Vector3(0f, 0.3f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)),
            resting: true, ObjectForm.TrunkOf(tree));
        ann.Teleport(tree.Position.X, tree.Position.Z + 1.2f);
        s.Run(5);
        // Freshly cut logs shake for a while, as in the real game.
        s.Physics.Shake = 0.2f;
        for (int i = 0; i < 100 && s.Objects.FormOf(trunk) != null; i++)
            s.Run(1, ann, tree.Position);
        Assert.Null(s.Objects.FormOf(trunk));
        var logs = s.Objects.Ids.Where(id => s.Objects.FormOf(id)!.Value.Kind == ObjectKind.Log).ToDictionary(id => id, id => s.Objects.PoseOf(id)!.Value.Position);
        Assert.Equal(3, logs.Count);
        s.Run(25, ann, tree.Position);
        foreach (var (id, at) in logs)
            if (s.Objects.PoseOf(id) is { } now)
                Assert.True(Vector3.Distance(now.Position, at) < 0.01f, $"a log was pushed {Vector3.Distance(now.Position, at):0.00} m");
    }

    [Fact]
    public void Whatever_lies_on_a_boulder_falls_when_it_breaks()
    {
        var (id, boulder) = Boulder;
        var s = new Session(Beside(boulder));
        var ann = s.Join("Ann", "pick");
        uint onTop = s.Objects.Add(new ObjectPose(boulder.Position + new Vector3(0f, boulder.Radius, 0f), Quaternion.Identity), resting: true,
            ObjectForm.Drop, [new ItemStack(Data.Find("plank")!.Index, 1)]);
        s.Until(() => s.Map.Flora.Find(id) == null, ann, boulder.Position);
        Assert.Contains(onTop, s.Physics.Woken);
    }

    [Fact]
    public void A_world_full_of_logs_can_still_be_cleared()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        var ann = s.Join("Ann", "great");
        var lying = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        var far = Land.Starts.MaxBy(p => Vector2.Distance(new(p.X, p.Z), new(tree.Position.X, tree.Position.Z)));
        for (int i = 0; i < 4999; i++)
            s.Objects.Add(new ObjectPose(new Vector3(far.X + i % 70 * 4f, 500f, far.Z + i / 70 * 4f), lying), resting: true);
        s.Run(60, ann, tree.Position);
        Assert.NotNull(s.Map.Flora.Find(id));
        Vector3 at = Beside(tree) + new Vector3(0f, 0.3f, 1f);
        uint log = s.Objects.Add(new ObjectPose(at, lying), resting: true);
        s.Run(60, ann, at);
        Assert.Null(s.Objects.FormOf(log));
        Assert.Equal(5000, s.Objects.Count);
    }

    [Fact]
    public void Switching_hands_quickly_does_not_flood_others()
    {
        var (_, tree) = Tree;
        var s = new Session(Beside(tree));
        ClientSession ann = s.Join("Ann", "axe", "pick"), ben = s.Join("Ben");
        int told = 0;
        s.Net.ServerEnd.OnSend += (peer, data, _) => told += peer == 1 && data[0] == (byte)MessageType.Held ? 1 : 0;
        for (int i = 0; i < 101; i++)
            ann.Hold(i % 2 == 0 ? 1 : 0);
        s.Run(10);
        Assert.Equal(1, told);
        Assert.Equal(Data.Find("pick")!.Index, ben.Entities[ann.LocalId].Held);
    }

    [Fact]
    public void Tools_wear_out_and_then_stop_working()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        ClientSession ann = s.Join("Ann", "brittle"), ben = s.Join("Ben");
        int hits = 0;
        string broke = "";
        ann.Struck += _ => hits++;
        ann.ToolBroke += tool => broke = tool.Id;
        s.Run(200, ann, tree.Position);
        Assert.Equal((2, "brittle"), (hits, broke));
        Assert.True(ann.Pack.Empty);
        Assert.Null(ben.Entities[ann.LocalId].Held);
        Assert.NotNull(s.Map.Flora.Find(id));
    }

    [Fact]
    public void Someone_who_arrives_later_sees_what_is_in_hand_and_what_is_gone()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        var ann = s.Join("Ann", "great");
        s.Until(() => s.Map.Flora.Find(id) == null, ann, tree.Position);
        var ben = s.Join("Ben");
        Assert.Equal(Data.Find("great")!.Index, ben.Entities[ann.LocalId].Held);
        Assert.Null(ben.Terrain!.Flora.Find(id));

        // Felled while someone is too far away to be told, who then comes close.
        ben.Teleport(Land.Starts.MaxBy(p => Vector2.Distance(new(p.X, p.Z), new(tree.Position.X, tree.Position.Z))) is var far ? far.X : 0f, far.Z);
        s.Run(20);
        var other = s.Map.Flora.InTile(id.Tile).First(p => p.IsTree && s.Map.Flora.Stands(id.Tile, p));
        ann.Teleport(other.Position.X, other.Position.Z + 1f);
        s.Run(10);
        var second = id with { Index = other.Index };
        s.Until(() => s.Map.Flora.Find(second) == null, ann, other.Position);
        Assert.NotNull(ben.Terrain.Flora.Find(second));
        ben.Teleport(tree.Position.X, tree.Position.Z + 3f);
        s.Run(20);
        Assert.Null(ben.Terrain.Flora.Find(second));
    }

    [Fact]
    public void A_find_goes_to_exactly_one_player_within_reach()
    {
        var (id, find) = Pick(p => p.Kind == PropKind.Branch, finds: true);
        var s = new Session(find.Position + new Vector3(1f, 0.1f, 0));
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben");
        ann.Gather(id with { TileX = 30000 });
        ann.Gather(id with { TileX = (short)(id.TileX + 1) });
        ann.Teleport(find.Position.X + 6f, find.Position.Z);
        s.Run(5);
        ann.Gather(id);
        s.Run(5);
        Assert.True(ann.Pack.Empty && s.Map.Flora.Find(id) != null);
        ann.Teleport(find.Position.X + 1f, find.Position.Z);
        s.Run(5);
        foreach (var c in new[] { ann, ben, ann, ben })
            c.Gather(id);
        s.Run(5);
        Assert.Equal(1, Carried(ann, "branch") + Carried(ben, "branch"));
        Assert.Null(ben.Terrain!.Flora.Find(id));
    }

    [Fact]
    public void Digging_needs_a_shovel_and_wears_it_out()
    {
        // Level ground right at a start point
        var start = Land.Starts[0];
        var at = new Vector3(start.X, Land.HeightAt((int)start.X, (int)start.Z), start.Z);
        var s = new Session(at + new Vector3(0, 0.1f, 0));
        var ann = s.Join("Ann", "axe", "shovel");
        ulong before = s.Map.Fingerprint();
        ann.Dig(at, raise: false);
        s.Run(10);
        Assert.Equal(before, s.Map.Fingerprint());
        ann.Hold(1);
        for (int i = 0; i < 6; i++)
        {
            ann.Dig(at, raise: false);
            s.Run(10);
        }
        Assert.Equal(-1.5f, s.Map.HeightAt(at.X, at.Z) - at.Y, 1);
        Assert.Equal(0, Carried(ann, "shovel"));
    }

    [Fact]
    public void Damaged_requests_are_harmless()
    {
        var (id, tree) = Tree;
        var s = new Session(Beside(tree));
        var ann = s.Join("Ann", "axe");
        string? kicked = null;
        s.Net.ServerEnd.OnDisconnect += (_, reason) => kicked = reason;
        var random = new Random(2);
        for (int i = 0; i < 400; i++)
        {
            var data = new byte[random.Next(1, 9)];
            random.NextBytes(data);
            data[0] = (byte)(i % 2 == 0 ? MessageType.Hold : MessageType.Gather);
            s.Net.ServerEnd.RaisePacket(0, data);
        }
        s.Run(5);
        Assert.NotNull(kicked);
        Assert.True(s.Map.Flora.Find(id) != null && s.Objects.Count == 0);
    }

    [Fact]
    public void Trees_trunks_and_finds_survive_a_restart_together()
    {
        string path = Path.Combine(_folder, "gather.db");
        var (id, tree) = Tree;
        var (findId, find) = Pick(p => p.Kind == PropKind.Stone, finds: true);
        ObjectPose lying;
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Beside(tree), store);
            var ann = s.Join("Ann", "great");
            s.Until(() => s.Map.Flora.Find(id) == null, ann, tree.Position);
            // From now on, every save must have either the tree or its trunk.
            s.Run(90);
            lying = s.Objects.PoseOf(s.Objects.Ids.Single())!.Value;
            ann.Teleport(find.Position.X, find.Position.Z);
            s.Run(5);
            ann.Gather(findId);
            s.Run(5);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Beside(tree), store);
            Assert.True(s.Map.Flora.Find(id) == null && s.Map.Flora.Find(findId) == null);
            var trunk = s.Objects.Ids.Single();
            Assert.Equal((ObjectForm.TrunkOf(tree), lying.Position), (s.Objects.FormOf(trunk)!.Value, s.Objects.PoseOf(trunk)!.Value.Position));
            var ann = s.Join("Ann");
            Assert.Equal((1, 1), (Carried(ann, "stone"), Carried(ann, "great")));
            Assert.Null(ann.Terrain!.Flora.Find(findId));
        }
    }

    internal sealed class Recorder : IWorldStore
    {
        public Action<WorldChanges>? Saved;
        public WorldChanges Load() => new();
        public void Save(WorldChanges changes) => Saved?.Invoke(changes);
        public void Flush() { }
        public void Dispose() { }
    }

    [Fact]
    public void A_tree_and_its_trunk_are_never_saved_apart()
    {
        var (id, tree) = Tree;
        var store = new Recorder();
        int felled = 0;
        store.Saved = changes =>
        {
            if (changes.GoneProps.Count == 0)
                return;
            felled++;
            Assert.Equal(id.Tile, (changes.GoneProps.Single().X, changes.GoneProps.Single().Z));
            Assert.Equal(ObjectKind.Trunk, changes.Objects.Single().Form.Kind);
            // The wear of the axe belongs to the same moment.
            Assert.True(changes.Players.Single().Pack.Single(p => p.Item == "axe").Wear > 0);
        };
        var s = new Session(Beside(tree), store);
        var ann = s.Join("Ann", "axe");
        s.Until(() =>
        {
            s.Server.SaveNow();
            return s.Map.Flora.Find(id) == null;
        }, ann, tree.Position);
        s.Server.SaveNow();
        Assert.Equal(1, felled);
    }

    [Fact]
    public void Damaged_forms_are_refused()
    {
        Assert.Equal(ObjectForm.TrunkOf(Tree.Prop), ObjectForm.From((byte)ObjectKind.Trunk, ObjectForm.TrunkOf(Tree.Prop).Details));
        Assert.Null(ObjectForm.From((byte)(Enum.GetValues<ObjectKind>().Max() + 1), 0));
        Assert.Null(ObjectForm.From((byte)ObjectKind.Horse, MountShape.Coats << 8));
        Assert.Null(ObjectForm.From((byte)ObjectKind.Boat, 1));
        Assert.Null(ObjectForm.From((byte)ObjectKind.Log, 5));
        Assert.Null(ObjectForm.From((byte)ObjectKind.Trunk, 0));
        Assert.Null(ObjectForm.From((byte)ObjectKind.Trunk, (uint)PropKind.Rock | 100 << 16));
    }
}
