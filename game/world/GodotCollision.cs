using System.Collections.Generic;
using System.Linq;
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
    /// <summary>Built of stone, which nobody can climb.</summary>
    public const uint SmoothLayer = 32;
    private const float Margin = 0.01f;

    private readonly Rid _space;
    private readonly Rid _probe;
    private readonly CapsuleShape3D _shape = new() { Radius = Locomotion.CapsuleRadius, Height = Locomotion.CapsuleHeight }, _riderShape = new() { Radius = Locomotion.RiderRadius, Height = Locomotion.RiderHeight };
    private readonly Rid _rider;
    private readonly Rider _riding;
    private readonly PhysicsTestMotionParameters3D _parameters = new() { Margin = Margin, MaxCollisions = 6 };
    private readonly PhysicsTestMotionResult3D _result = new();
    /// <summary>The ground with its trees and boulders, the ruins, which nobody can see or reach through, and the door of the vault.</summary>
    private readonly Dictionary<ushort, (Rid Ground, Rid Ruins, Rid Door, Shape3D[] Shapes)> _islands = [];

    public GodotCollision(Rid space)
    {
        _space = space;
        _probe = Probe(_shape);
        _rider = Probe(_riderShape);
        _riding = new Rider(this);
    }

    private Rid Probe(Shape3D shape)
    {
        Rid probe = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(probe, PhysicsServer3D.BodyMode.Kinematic);
        PhysicsServer3D.BodyAddShape(probe, shape.GetRid());
        PhysicsServer3D.BodySetCollisionLayer(probe, 0);
        PhysicsServer3D.BodySetCollisionMask(probe, WorldLayer | CartLayer);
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

    /// <summary>Set once the land is known. Worlds of only islands have none.</summary>
    public GroundCollision? Ground { get; set; }

    public bool SweepWheels(NVector3 axle, NVector3 motion, out SweepHit hit)
    {
        PhysicsServer3D.BodySetCollisionMask(_probe, WorldLayer);
        bool any = Sweep(axle, motion, out hit);
        PhysicsServer3D.BodySetCollisionMask(_probe, WorldLayer | CartLayer);
        return any;
    }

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

    private readonly PhysicsRayQueryParameters3D _sight = new() { CollisionMask = WallLayer };

    public bool WallBetween(NVector3 from, NVector3 to)
    {
        (_sight.From, _sight.To) = (from.ToGodot(), to.ToGodot());
        return PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_sight).Count > 0;
    }

    private readonly PhysicsRayQueryParameters3D _flight = new() { CollisionMask = WorldLayer | CartLayer | WallLayer };

    public bool Ray(NVector3 from, NVector3 to, out NVector3 at)
    {
        at = to;
        Ground?.Prepare(to);
        (_flight.From, _flight.To) = (from.ToGodot(), to.ToGodot());
        var hit = PhysicsServer3D.SpaceGetDirectState(_space).IntersectRay(_flight);
        if (hit.Count == 0)
            return false;
        at = hit["position"].AsVector3().ToShared();
        return true;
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

    public float WaterAt(NVector3 feet, out NVector3 flow)
    {
        flow = default;
        return Ground?.WaterAt(feet, out flow) ?? float.NaN;
    }

    public void PlaceFrames(FrameTable frames, double tick)
    {
        if (_islands.Count > frames.All.Count || _islands.Keys.Any(id => frames.Get(id) == null))
            foreach (ushort gone in _islands.Keys.Where(id => frames.Get(id) == null).ToList())
            {
                PhysicsServer3D.FreeRid(_islands[gone].Ground);
                PhysicsServer3D.FreeRid(_islands[gone].Ruins);
                PhysicsServer3D.FreeRid(_islands[gone].Door);
                _islands.Remove(gone);
            }
        foreach (var frame in frames.All)
        {
            if (!_islands.TryGetValue(frame.Id, out var island))
                _islands[frame.Id] = island = BuildIsland(frame);
            // Static bodies jump to a new place at once. Kinematic ones would wait for the next physics step.
            var at = new Transform3D(Basis.Identity, frame.PositionAt(tick).ToGodot());
            PhysicsServer3D.BodySetState(island.Ground, PhysicsServer3D.BodyState.Transform, at);
            PhysicsServer3D.BodySetState(island.Ruins, PhysicsServer3D.BodyState.Transform, at);
            PhysicsServer3D.BodySetState(island.Door, PhysicsServer3D.BodyState.Transform, at);
            uint shut = frame.Open ? 0 : WorldLayer | WallLayer;
            if (PhysicsServer3D.BodyGetCollisionLayer(island.Door) != shut)
                PhysicsServer3D.BodySetCollisionLayer(island.Door, shut);
        }
    }

    private (Rid, Rid, Rid, Shape3D[]) BuildIsland(MovingFrame frame)
    {
        var solid = IslandShape.Of(frame.ShapeSeed, frame.Radius);
        var shapes = new List<Shape3D>();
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
        var ground = new ConcavePolygonShape3D { Data = [.. solid.Indices.Select(i => solid.Vertices[i].ToGodot())] };
        return (Body(WorldLayer, solid.Rooted.Select(GroundCollision.Solid).Prepend((ground, Transform3D.Identity))),
            Body(WorldLayer | WallLayer, solid.Walls.Select(Box)), Body(WorldLayer | WallLayer, [Box(solid.Door)]), [.. shapes]);
    }

    private static (Shape3D, Transform3D) Box(SolidBox box) => (new BoxShape3D { Size = box.Size.ToGodot() },
        new Transform3D(new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W)), box.Center.ToGodot()));

    /// <summary>Frees the engine-side objects. Call before the scene shuts down.</summary>
    public void Free()
    {
        Ground?.Free();
        PhysicsServer3D.FreeRid(_probe);
        PhysicsServer3D.FreeRid(_rider);
        foreach (var (ground, ruins, door, _) in _islands.Values)
        {
            PhysicsServer3D.FreeRid(ground);
            PhysicsServer3D.FreeRid(ruins);
            PhysicsServer3D.FreeRid(door);
        }
        _islands.Clear();
    }
}
