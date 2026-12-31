using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.World;

/// <summary>
/// Sweeps the character capsule through Godot's physics. One hidden probe body serves every
/// character, so 200 players don't mean 200 physics bodies.
/// </summary>
public sealed class GodotCollision : ICollisionWorld
{
    public const uint WorldLayer = 1;
    /// <summary>Parked carts. Solid to people, but not to other carts.</summary>
    public const uint CartLayer = 4;
    /// <summary>Built pieces that nobody can reach through.</summary>
    public const uint WallLayer = 16;
    /// <summary>Logs, carts and whatever else can be moved.</summary>
    public const uint LooseLayer = 2;
    /// <summary>Built of stone, which nobody can climb.</summary>
    public const uint SmoothLayer = 32;
    /// <summary>The hulls of ships and what stands on them. Loose things pass through, because these jump instead of moving.</summary>
    public const uint ShipLayer = 128;
    /// <summary>Balloons, which people push aside and see past. Only shots and grapples meet them.</summary>
    public const uint AiryLayer = 256;
    /// <summary>Everything that people can stand on or bump into, and what wheels can.</summary>
    private const uint ForPeople = WorldLayer | CartLayer | ShipLayer, ForWheels = WorldLayer | ShipLayer;
    private const float Margin = 0.01f;

    private readonly Rid _space;
    private readonly Rid _probe;
    private readonly CapsuleShape3D _shape = new() { Radius = Locomotion.CapsuleRadius, Height = Locomotion.CapsuleHeight }, _riderShape = new() { Radius = Locomotion.RiderRadius, Height = Locomotion.RiderHeight };
    private readonly Rid _rider;
    /// <summary>For looking for ships only.</summary>
    private readonly Rid _boarder;
    private readonly Rider _riding;
    private readonly PhysicsTestMotionParameters3D _parameters = new() { Margin = Margin, MaxCollisions = 6 };
    private readonly PhysicsTestMotionResult3D _result = new();
    /// <summary>The ground with its trees and boulders, the ruins, which nobody can see or reach through, and the door of the vault.</summary>
    private readonly Dictionary<ushort, (Rid Ground, Rid Ruins, Rid Door, Shape3D[] Shapes)> _islands = [];
    /// <summary>The stone balls on each island that has any.</summary>
    private readonly Dictionary<ushort, Rid[]> _balls = [];
    private readonly SphereShape3D _ball = new() { Radius = IslandShape.BallRadius };
    private readonly SortedDictionary<ushort, (ShipFrame Frame, ShipBodies Bodies)> _ships = [];
    private readonly Dictionary<Rid, ushort> _shipOf = [];
    private readonly PieceShapes _pieceShapes = new();

    public GodotCollision(Rid space)
    {
        _space = space;
        _probe = Probe(_shape);
        _rider = Probe(_riderShape);
        _boarder = Probe(_shape, ShipLayer);
        _riding = new Rider(this);
    }

    private Rid Probe(Shape3D shape, uint meets = ForPeople)
    {
        Rid probe = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(probe, PhysicsServer3D.BodyMode.Kinematic);
        PhysicsServer3D.BodyAddShape(probe, shape.GetRid());
        PhysicsServer3D.BodySetCollisionLayer(probe, 0);
        PhysicsServer3D.BodySetCollisionMask(probe, meets);
        PhysicsServer3D.BodySetSpace(probe, _space);
        return probe;
    }

    /// <summary>The same world for someone on a horse or in a boat.</summary>
    private sealed class Rider(GodotCollision world) : ICollisionWorld
    {
        public bool Sweep(NVector3 feet, NVector3 motion, out SweepHit hit) => world.Sweep(world._rider, Locomotion.RiderHeight, feet, motion, out hit);
    }

    public ICollisionWorld Riding => _riding;

    public bool OnRoad(NVector3 feet) => Ground?.OnRoad(feet) == true;

    public bool OnSnow(NVector3 feet) => Ground?.OnSnow(feet) == true;

    /// <summary>Set once the land is known. Worlds of only islands have none.</summary>
    public GroundCollision? Ground { get; set; }

    public bool SweepWheels(NVector3 axle, NVector3 motion, out SweepHit hit)
    {
        PhysicsServer3D.BodySetCollisionMask(_probe, ForWheels);
        bool any = Sweep(axle, motion, out hit);
        PhysicsServer3D.BodySetCollisionMask(_probe, ForPeople);
        return any;
    }

    public float? Reaches(ushort ship, NVector3 feet, NVector3 motion)
    {
        if (!_ships.ContainsKey(ship))
            return null;
        if (_ships.Count > 1)
            _parameters.ExcludeBodies = [.. _ships.Where(s => s.Key != ship).SelectMany(s => s.Value.Bodies.All)];
        bool any = Sweep(_boarder, Locomotion.CapsuleHeight, feet, motion, out var hit);
        if (_ships.Count > 1)
            _parameters.ExcludeBodies = [];
        return any ? hit.Travel.Length() : null;
    }

    public bool SweepBeside(ushort ship, NVector3 feet, NVector3 motion, out SweepHit hit)
    {
        if (_ships.TryGetValue(ship, out var its))
            _parameters.ExcludeBodies = [.. its.Bodies.All];
        bool any = Sweep(feet, motion, out hit);
        _parameters.ExcludeBodies = [];
        return any;
    }

    /// <summary>Which ship and which piece of it a body and one of its shapes are, or nothing.</summary>
    public (ushort Ship, uint Piece)? ShipPiece(Rid body, int shape) => _shipOf.TryGetValue(body, out ushort ship) ? (ship, _ships[ship].Bodies.PieceOf(body, shape)) : null;

    public bool Sweep(NVector3 feet, NVector3 motion, out SweepHit hit) => Sweep(_probe, Locomotion.CapsuleHeight, feet, motion, out hit);

    private bool Sweep(Rid probe, float height, NVector3 feet, NVector3 motion, out SweepHit hit)
    {
        Ground?.Prepare(feet);
        _parameters.From = new Transform3D(Basis.Identity,
            new Vector3(feet.X, feet.Y + height / 2f, feet.Z));
        _parameters.Motion = motion.ToGodot();
        hit = default;
        if (!PhysicsServer3D.BodyTestMotion(probe, _parameters, _result))
            return false;
        // Touching several things at once, the engine lists them in an order that differs between computers.
        // Taking the one most in the way gives the client and server the same answer.
        Vector3 normal = _result.GetCollisionNormal();
        float against = normal.Dot(_parameters.Motion);
        for (int i = 1; i < _result.GetCollisionCount(); i++)
            if (_result.GetCollisionNormal(i) is var other && other.Dot(_parameters.Motion) is var dot && dot < against)
                (normal, against) = (other, dot);
        hit = new SweepHit { Travel = _result.GetTravel().ToShared(), Normal = normal.ToShared() };
        // Asking for the layer takes time, and nobody climbs a floor.
        if (normal.Y < 0.8f)
        {
            // Where wood and stone meet, both may be equally in the way. Then the wood can be held on to, on every computer.
            hit.Smooth = true;
            float nearly = against + 0.02f * _parameters.Motion.Length();
            for (int i = 0; i < _result.GetCollisionCount() && hit.Smooth; i++)
                if (_result.GetCollisionNormal(i).Dot(_parameters.Motion) <= nearly)
                    hit.Smooth = (PhysicsServer3D.BodyGetCollisionLayer(_result.GetColliderRid(i)) & SmoothLayer) != 0;
        }
        return true;
    }

    private readonly BoxShape3D _hullBox = new();
    private PhysicsShapeQueryParameters3D? _hull;

    public bool Blocks(in SolidBox box, out ushort island)
    {
        island = 0;
        // All of it: trees only become solid once someone asked for the ground they stand on.
        Ground?.Prepare(box.Center - new NVector3(0f, box.Size.Y / 2f, 0f), MathF.Max(3f, new System.Numerics.Vector2(box.Size.X, box.Size.Z).Length() / 2f));
        // Not the wall layer, which the walls of ships are in as well: a ship would always be in its own way.
        _hull ??= new PhysicsShapeQueryParameters3D { Shape = _hullBox, CollisionMask = WorldLayer };
        _hullBox.Size = box.Size.ToGodot();
        _hull.Transform = new Transform3D(new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W)), box.Center.ToGodot());
        bool any = false;
        foreach (var hit in PhysicsServer3D.SpaceGetDirectState(_space).IntersectShape(_hull, 8))
        {
            var body = hit["rid"].AsRid();
            any = true;
            foreach (var (id, its) in _islands)
                if (body == its.Ground || body == its.Ruins || body == its.Door || _balls.TryGetValue(id, out var balls) && balls.Contains(body))
                    island = id;
        }
        return any;
    }

    private readonly PhysicsRayQueryParameters3D _sight = new() { CollisionMask = WallLayer };

    public bool WallBetween(NVector3 from, NVector3 to)
    {
        (_sight.From, _sight.To) = (from.ToGodot(), to.ToGodot());
        return PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_sight).Count > 0;
    }

    private readonly PhysicsRayQueryParameters3D _flight = new() { CollisionMask = WorldLayer | CartLayer | WallLayer | ShipLayer | AiryLayer };

    public bool Ray(NVector3 from, NVector3 to, out NVector3 at) => Ray(from, to, out at, out _);

    public bool Ray(NVector3 from, NVector3 to, out NVector3 at, out ushort ship)
    {
        (at, ship) = (to, 0);
        Ground?.Prepare(to);
        (_flight.From, _flight.To) = (from.ToGodot(), to.ToGodot());
        var hit = PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_flight);
        if (hit.Count == 0)
            return false;
        at = hit["position"].AsVector3().ToShared();
        if (_ships.Count > 0)
            ship = _shipOf.GetValueOrDefault(hit["rid"].AsRid());
        return true;
    }

    /// <summary>The moment that the islands were placed at.</summary>
    private double _placed;

    public float? Meets(NVector3 from, NVector3 to, FrameTable frames, double before, double after, out ushort ship)
    {
        const float still = 0.02f;
        float length = Mathf.Max(NVector3.Distance(from, to), 1e-3f);
        float? nearest = null;
        ship = 0;
        Godot.Collections.Array<Rid> seen = [];
        // Whatever is somewhere else at those moments is looked at by itself, from where it is now. Everything else is then met as it is.
        void Alone(ushort id, NVector3 first, NVector3 last, uint mask, Godot.Collections.Array<Rid> bodies, ref ushort ship)
        {
            (_only.From, _only.To, _only.CollisionMask) = (first.ToGodot(), last.ToGodot(), mask);
            _only.Exclude = [];
            seen.AddRange(bodies);
            for (int tries = 0; tries < 4 && PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_only) is { Count: > 0 } hit; tries++)
            {
                if (bodies.Contains(hit["rid"].AsRid()))
                {
                    float met = Mathf.Clamp(_only.From.DistanceTo(hit["position"].AsVector3()) / Mathf.Max(_only.From.DistanceTo(_only.To), 1e-3f), 0f, 1f);
                    if (!(met >= nearest))
                        (nearest, ship) = (met, FrameTable.IsShip(id) ? id : (ushort)0);
                    return;
                }
                _only.Exclude = [.. _only.Exclude, hit["rid"].AsRid()];
            }
        }
        foreach (var (id, island) in _islands)
        {
            if (frames.Get(id) is not { } frame)
                continue;
            NVector3 now = frame.PositionAt(_placed), first = now - frame.PositionAt(before), last = now - frame.PositionAt(after), away = from - frame.PositionAt(before);
            if (away.X * away.X + away.Z * away.Z > (frame.Radius + length) * (frame.Radius + length) || Mathf.Max(first.LengthSquared(), last.LengthSquared()) < still * still)
                continue;
            Alone(id, from + first, to + last, WorldLayer | WallLayer, [island.Ground, island.Ruins, island.Door, .. _balls.GetValueOrDefault(id) ?? []], ref ship);
        }
        foreach (var (id, (frame, bodies)) in _ships)
        {
            Placed then = frame.PlacedAt(before, frames), now = frame.PlacedAt(_placed, frames);
            var (least, most) = frame.Box;
            NVector3 local = then.ToLocal(from), outside = local - NVector3.Clamp(local, least, most);
            // It moves as well meanwhile, but never far in the moment that an arrow takes for this.
            if (outside.Length() > length + 2f)
                continue;
            NVector3 first = now.ToWorld(local), last = now.ToWorld(frame.PlacedAt(after, frames).ToLocal(to));
            if (NVector3.Distance(first, from) >= still || NVector3.Distance(last, to) >= still)
                Alone(id, first, last, ShipLayer | AiryLayer, [.. bodies.All], ref ship);
        }
        _flight.Exclude = seen;
        bool any = Ray(from, to, out var at, out ushort other);
        _flight.Exclude = [];
        if (any && Mathf.Clamp(NVector3.Distance(from, at) / length, 0f, 1f) is var part && !(part >= nearest))
            (nearest, ship) = (part, other);
        return nearest;
    }

    private readonly PhysicsRayQueryParameters3D _only = new() { CollisionMask = WorldLayer | WallLayer };

    private readonly PhysicsRayQueryParameters3D _hook = new() { CollisionMask = WorldLayer | WallLayer | ShipLayer | CartLayer | AiryLayer };

    public bool Hook(NVector3 from, NVector3 to, out NVector3 at, out ushort frame)
    {
        (at, frame) = (to, 0);
        for (float t = 0f; t <= 1f; t += 0.1f)
            Ground?.Prepare(NVector3.Lerp(from, to, t));
        (_hook.From, _hook.To) = (from.ToGodot(), to.ToGodot());
        var hit = PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_hook);
        if (hit.Count == 0)
            return false;
        at = hit["position"].AsVector3().ToShared();
        Rid body = hit["rid"].AsRid();
        frame = _shipOf.GetValueOrDefault(body);
        foreach (var (id, island) in _islands)
            if (body == island.Ground || body == island.Ruins || body == island.Door || _balls.TryGetValue(id, out var balls) && balls.Contains(body))
                frame = id;
        return true;
    }

    private static readonly Vector3[] Sides = [Vector3.Down, Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back, Vector3.Up];

    public bool HookHolds(NVector3 at)
    {
        // Whoever swings may be far from it by now, where the ground isn't solid yet.
        Ground?.Prepare(at);
        // From all sides, because the ground of an island can only be felt from outside. The engine often misses it with anything but a line.
        foreach (var way in Sides)
        {
            (_hook.From, _hook.To) = (at.ToGodot() - way * 0.4f, at.ToGodot() + way * 0.4f);
            if (PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_hook).Count > 0)
                return true;
        }
        return false;
    }

    /// <summary>The first solid thing on a long line, for looking only: ground that nobody has been near yet is not there.</summary>
    public bool FarRay(NVector3 from, NVector3 to, out NVector3 at)
    {
        (_flight.From, _flight.To) = (from.ToGodot(), to.ToGodot());
        var hit = PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_flight);
        at = hit.Count == 0 ? to : hit["position"].AsVector3().ToShared();
        return hit.Count > 0;
    }

    public float GroundAt(NVector3 feet) => Ground?.HeightAt(feet) ?? float.NaN;

    /// <summary>Islands with a river, and where they are.</summary>
    private readonly List<(IslandShape Solid, NVector3 Middle)> _wet = [];

    public float WaterAt(NVector3 feet, out NVector3 flow)
    {
        flow = default;
        foreach (var (solid, middle) in _wet)
            if (feet - middle is var local && local.X * local.X + local.Z * local.Z < solid.Radius * solid.Radius && local.Y > -solid.Depth)
                return middle.Y + solid.WaterAt(local.X, local.Z, out flow);
        return Ground?.WaterAt(feet, out flow) ?? float.NaN;
    }

    /// <summary>For players' computers: where the player is. Islands far from there are worked out on the side, and become solid once that is done.</summary>
    public System.Func<NVector3>? Watching { get; set; }
    private const float AtOnce = 250f;
    private readonly Dictionary<ushort, Task<(IslandShape, Vector3[])>> _shaping = [];

    /// <summary>What an island is made of, or null if that is still being worked out.</summary>
    private (IslandShape Solid, Vector3[] Ground)? ShapeOf(MovingFrame frame, double tick)
    {
        static (IslandShape, Vector3[]) Shape(MovingFrame frame)
        {
            var solid = IslandShape.Of(frame.ShapeSeed, frame.Radius);
            _ = solid.Rooted.Count + solid.Walls.Count + solid.Camp.Count;
            return (solid, [.. solid.Indices.Select(i => solid.Vertices[i].ToGodot())]);
        }
        if (Watching == null)
            return Shape(frame);
        if (!_shaping.TryGetValue(frame.Id, out var shaping))
            _shaping[frame.Id] = shaping = Task.Run(() => Shape(frame));
        if (!shaping.IsCompleted && Distant(frame, tick))
            return null;
        _shaping.Remove(frame.Id);
        return shaping.GetAwaiter().GetResult();
    }

    private bool Distant(MovingFrame frame, double tick) => Watching != null && ((frame.PositionAt(tick) - Watching()) with { Y = 0f }).Length() > frame.Radius + AtOnce;

    /// <summary>The moment that everything was put where it is.</summary>
    public double PlacedAt => _placed;

    private void PlaceShips(FrameTable frames, double tick)
    {
        // One that comes back is a new one, even if it has the same number.
        foreach (ushort gone in _ships.Where(s => frames.Ship(s.Key) != s.Value.Frame).Select(s => s.Key).ToList())
        {
            foreach (var body in _ships[gone].Bodies.All)
                _shipOf.Remove(body);
            _ships[gone].Bodies.Free();
            _ships.Remove(gone);
        }
        foreach (var ship in frames.Ships)
        {
            if (!_ships.TryGetValue(ship.Id, out var its))
            {
                _ships[ship.Id] = its = (ship, new ShipBodies(ship, _space, _pieceShapes));
                foreach (var body in its.Bodies.All)
                    _shipOf[body] = ship.Id;
            }
            its.Bodies.Place(ship.PlacedAt(tick, frames));
        }
    }

    public void PlaceFrames(FrameTable frames, double tick)
    {
        _placed = tick;
        if (_ships.Count > 0 || frames.Ships.Count > 0)
            PlaceShips(frames, tick);
        _wet.Clear();
        bool built = false;
        if (_shaping.Count > 0)
            foreach (ushort gone in _shaping.Keys.Where(id => frames.Get(id) == null).ToList())
                _shaping.Remove(gone);
        if (_islands.Count > frames.All.Count || _islands.Keys.Any(id => frames.Get(id) == null))
            foreach (ushort gone in _islands.Keys.Where(id => frames.Get(id) == null).ToList())
            {
                PhysicsServer3D.FreeRid(_islands[gone].Ground);
                PhysicsServer3D.FreeRid(_islands[gone].Ruins);
                PhysicsServer3D.FreeRid(_islands[gone].Door);
                if (_balls.Remove(gone, out var balls))
                    foreach (var ball in balls)
                        PhysicsServer3D.FreeRid(ball);
                _islands.Remove(gone);
            }
        foreach (var frame in frames.All)
        {
            if (!_islands.TryGetValue(frame.Id, out var island))
            {
                // Players' computers make at most one of those far away solid in each tick.
                if (built && Distant(frame, tick) || ShapeOf(frame, tick) is not var (solid, ground))
                    continue;
                _islands[frame.Id] = island = BuildIsland(solid, ground);
                built = true;
            }
            if (Wonders.On(frame.ShapeSeed, frame.Radius).Stream == StreamKind.Water)
                _wet.Add((IslandShape.Of(frame.ShapeSeed, frame.Radius), frame.PositionAt(tick)));
            // Static bodies jump to a new place at once. Kinematic ones would wait for the next physics step.
            var at = new Transform3D(Basis.Identity, frame.PositionAt(tick).ToGodot());
            PhysicsServer3D.BodySetState(island.Ground, PhysicsServer3D.BodyState.Transform, at);
            PhysicsServer3D.BodySetState(island.Ruins, PhysicsServer3D.BodyState.Transform, at);
            PhysicsServer3D.BodySetState(island.Door, PhysicsServer3D.BodyState.Transform, at);
            uint shut = frame.Open ? 0 : WorldLayer | WallLayer;
            if (PhysicsServer3D.BodyGetCollisionLayer(island.Door) != shut)
                PhysicsServer3D.BodySetCollisionLayer(island.Door, shut);
            if (frame.Balls.Length > 0)
                PlaceBalls(frame, at.Origin, tick);
        }
    }

    private void PlaceBalls(MovingFrame frame, Vector3 island, double tick)
    {
        if (!_balls.TryGetValue(frame.Id, out var balls))
        {
            _balls[frame.Id] = balls = new Rid[frame.Balls.Length];
            for (int i = 0; i < balls.Length; i++)
            {
                balls[i] = PhysicsServer3D.BodyCreate();
                PhysicsServer3D.BodySetMode(balls[i], PhysicsServer3D.BodyMode.Static);
                PhysicsServer3D.BodyAddShape(balls[i], _ball.GetRid());
                PhysicsServer3D.BodySetCollisionLayer(balls[i], 0);
                PhysicsServer3D.BodySetSpace(balls[i], _space);
            }
        }
        for (int i = 0; i < balls.Length; i++)
        {
            PhysicsServer3D.BodySetState(balls[i], PhysicsServer3D.BodyState.Transform, new Transform3D(Basis.Identity, island + frame.Balls[i].At.ToGodot()));
            // One that rolls is not solid. The server pushes whoever is in its way.
            uint layer = tick >= frame.Balls[i].From ? WorldLayer | SmoothLayer : 0;
            if (PhysicsServer3D.BodyGetCollisionLayer(balls[i]) != layer)
                PhysicsServer3D.BodySetCollisionLayer(balls[i], layer);
        }
    }

    private (Rid, Rid, Rid, Shape3D[]) BuildIsland(IslandShape solid, Vector3[] triangles)
    {
        var shapes = new List<Shape3D>();
        // Many walls of a city are equally large.
        var boxes = new Dictionary<NVector3, BoxShape3D>();
        (Shape3D, Transform3D) Box(SolidBox box)
        {
            if (!boxes.TryGetValue(box.Size, out var shape))
                boxes[box.Size] = shape = new BoxShape3D { Size = box.Size.ToGodot() };
            return (shape, new Transform3D(new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W)), box.Center.ToGodot()));
        }
        Rid Body(uint layers, IEnumerable<(Shape3D Shape, Transform3D At)> parts)
        {
            Rid body = PhysicsServer3D.BodyCreate();
            PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
            foreach (var (shape, at) in parts)
            {
                shapes.Add(shape);
                PhysicsServer3D.BodyAddShape(body, shape.GetRid(), at);
            }
            PhysicsServer3D.BodySetCollisionLayer(body, layers);
            // Last, or the engine would work it out anew for each shape.
            PhysicsServer3D.BodySetSpace(body, _space);
            return body;
        }
        var ground = new ConcavePolygonShape3D { Data = triangles };
        // Rocks are solid just where they are drawn, and not where the boxes are that roughly fill them.
        var cores = (solid.Relic?.Cores ?? []).ToHashSet();
        var crags = (solid.Relic?.Crags ?? []).Select(c => ((Shape3D)new ConcavePolygonShape3D { Data = [.. c.Corners.Select(i => c.Points[i].ToGodot())] }, Transform3D.Identity));
        return (Body(WorldLayer, solid.Rooted.Select(GroundCollision.Solid).Prepend((ground, Transform3D.Identity)).Concat(solid.Camp.Select(Box))),
            Body(WorldLayer | WallLayer, solid.Walls.Where(w => !cores.Contains(w)).Select(Box).Concat(crags)), Body(WorldLayer | WallLayer, solid.HasVault ? [Box(solid.Door)] : []), [.. shapes]);
    }

    /// <summary>Frees the engine-side objects. Call before the scene shuts down.</summary>
    public void Free()
    {
        Ground?.Free();
        PhysicsServer3D.FreeRid(_probe);
        PhysicsServer3D.FreeRid(_rider);
        PhysicsServer3D.FreeRid(_boarder);
        foreach (var (_, bodies) in _ships.Values)
            bodies.Free();
        _ships.Clear();
        _shipOf.Clear();
        foreach (var (ground, ruins, door, _) in _islands.Values)
        {
            PhysicsServer3D.FreeRid(ground);
            PhysicsServer3D.FreeRid(ruins);
            PhysicsServer3D.FreeRid(door);
        }
        foreach (var ball in _balls.Values.SelectMany(b => b))
            PhysicsServer3D.FreeRid(ball);
        _balls.Clear();
        _islands.Clear();
    }
}
