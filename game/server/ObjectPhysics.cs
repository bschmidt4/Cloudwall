using System.Collections.Generic;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>Simulates logs, felled trees and dropped things with Godot's physics. Ones that lie still are asleep and cost nothing.</summary>
public sealed class ObjectPhysics(Rid space, GroundCollision ground) : IObjectPhysics
{
    /// <summary>Bodies that are moving. Players don't collide with these.</summary>
    internal const uint LooseLayer = GodotCollision.LooseLayer;
    private const float LogMass = 120f, DropMass = 10f;
    private static float MassOf(in ObjectForm form) => form.Kind == ObjectKind.Drop ? DropMass : LogMass * form.Length / LogShape.Length;
    private const float Gravity = 9.8f, GravityScale = 1.6f;
    /// <summary>Upward push when fully under water, compared with gravity. Above 1 floats.</summary>
    private const float Buoyancy = 1.6f;
    /// <summary>How quickly things in water take on its speed.</summary>
    private const float WaterDrag = 3f;
    /// <summary>Contacts always sink in a little.</summary>
    private const float SinkSlack = 0.06f;

    private readonly record struct Motion(ObjectPose Pose, Vector3 Velocity, Vector3 Spin);

    /// <summary>One shape for every form in use, kept so the engine doesn't free them.</summary>
    private readonly Dictionary<(float Radius, float Length), CapsuleShape3D> _capsules = [];
    private readonly BoxShape3D _drop = new() { Size = new Vector3(DropShape.Width, DropShape.Height, DropShape.Width) };
    private readonly BoxShape3D _cart = new() { Size = new Vector3(CartShape.Width, CartShape.Height, CartShape.Length) };
    private static readonly Transform3D CartMiddle = new(Basis.Identity, new Vector3(0, CartShape.Bottom + CartShape.Height / 2f, 0));
    private readonly BoxShape3D _bench = new() { Size = new Vector3(BenchShape.Width, BenchShape.Height, BenchShape.Depth) };
    private static readonly Transform3D BenchMiddle = new(Basis.Identity, new Vector3(0, BenchShape.Height / 2f, 0));
    private readonly BoxShape3D _fire = new() { Size = new Vector3(FireShape.Width, FireShape.Height, FireShape.Width) };
    private static readonly Transform3D FireMiddle = new(Basis.Identity, new Vector3(0, FireShape.Height / 2f, 0));
    /// <summary>What stands in camps.</summary>
    private readonly Dictionary<NVector3, BoxShape3D> _boxes = [];
    private readonly Dictionary<uint, (Rid Body, ObjectForm Form)> _bodies = [];
    private readonly Dictionary<uint, Motion> _moved = [];

    private (BoxShape3D Shape, Transform3D Middle) BoxOf(NVector3 size)
    {
        if (!_boxes.TryGetValue(size, out var shape))
            _boxes[size] = shape = new BoxShape3D { Size = size.ToGodot() };
        return (shape, new Transform3D(Basis.Identity, new Vector3(0, size.Y / 2f, 0)));
    }

    private Shape3D ShapeOf(in ObjectForm form)
    {
        if (form.Kind == ObjectKind.Drop)
            return _drop;
        var size = (form.Radius, form.Length);
        if (!_capsules.TryGetValue(size, out var shape))
            _capsules[size] = shape = new CapsuleShape3D { Radius = form.Radius, Height = form.Length };
        return shape;
    }

    public void Add(uint id, ObjectForm form, in ObjectPose pose, bool resting)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        _bodies[id] = (body, form);
        if (form.Stands)
        {
            // Never simulated. It only moves when someone pulls it, or when the ground below it changes.
            PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
            var (shape, middle) = form.Kind switch { ObjectKind.Cart or ObjectKind.Cannon => (_cart, CartMiddle), ObjectKind.Campfire => (_fire, FireMiddle), ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Flyer => (_drop, Transform3D.Identity), ObjectKind.Camp or ObjectKind.Cache => BoxOf(form.Box), _ => (_bench, BenchMiddle) };
            PhysicsServer3D.BodyAddShape(body, shape.GetRid(), middle);
            PhysicsServer3D.BodySetSpace(body, space);
            if (resting)
                SetResting(id, pose);
            else
                Park(id, pose);
            return;
        }
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodyAddShape(body, ShapeOf(form).GetRid());
        PhysicsServer3D.BodySetCollisionMask(body, GodotCollision.WorldLayer | LooseLayer);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Mass, MassOf(form));
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Friction, 0.8f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Bounce, 0.05f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.GravityScale, GravityScale);
        // Grass and bark slow a rolling log. Without this it would roll on for ever.
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDamp, 0.1f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDamp, 0.8f);
        // The ground has no thickness, so a fast log could otherwise pass through it between two steps.
        PhysicsServer3D.BodySetEnableContinuousCollisionDetection(body, true);
        PhysicsServer3D.BodySetStateSyncCallback(body, Callable.From<PhysicsDirectBodyState3D>(state => OnMoved(id, state)));
        PhysicsServer3D.BodySetSpace(body, space);
        if (resting)
            SetResting(id, pose);
        else
        {
            ground.Prepare(pose.Position, form.Reach + 1.5f);
            Place(body, pose);
        }
    }

    public void Remove(uint id)
    {
        if (_bodies.Remove(id, out var it))
            PhysicsServer3D.FreeRid(it.Body);
        _moved.Remove(id);
    }

    public void Wake(uint id)
    {
        var (body, form) = _bodies[id];
        if (form.Stands)
        {
            Park(id, PoseOf(body));
            return;
        }
        ground.Prepare(PoseOf(body).Position, form.Reach + 1.5f);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, false);
    }

    public void Park(uint id, in ObjectPose pose)
    {
        var (body, form) = _bodies[id];
        ground.Prepare(pose.Position, CartShape.Longest + 1.5f);
        if (form.Rideable)
        {
            // On whatever is below it, however far down, or on the water. Below the edge of the land there is nothing.
            float stands = Below(pose.Position, body, 400f) ?? pose.Position.Y - 1000f, floats = ground.WaterAt(pose.Position, out _) - MountShape.DraftOf(form.Kind);
            var settled = pose with { Position = pose.Position with { Y = floats > stands && floats < pose.Position.Y + 4f ? floats : stands } };
            _moved[id] = new Motion(settled, Vector3.Zero, Vector3.Zero);
            Place(body, settled);
            return;
        }
        if (!form.Wheeled)
        {
            // Level, on the highest ground below it
            NVector3 side = NVector3.Transform(NVector3.UnitX, pose.Rotation) * (form.Length * 0.4f);
            float? highest = null;
            for (int i = -1; i <= 1; i++)
                if (Below(pose.Position + side * i, body) is { } height && !(height < highest))
                    highest = height;
            var stood = pose with { Position = pose.Position with { Y = highest ?? pose.Position.Y } };
            _moved[id] = new Motion(stood, Vector3.Zero, Vector3.Zero);
            Place(body, stood);
            return;
        }
        NVector3 end = CartShape.ShaftsEnd(pose), axle = pose.Position;
        axle.Y = Below(axle, body) ?? axle.Y;
        // The shafts rest on the ground, so the end is lower than in someone's hands.
        // They don't follow a sheer drop down, or nobody could reach them.
        end.Y = Mathf.Max((Below(end, body) ?? axle.Y) - 0.7f, axle.Y - 2f);
        var parked = CartShape.Pose(axle, end);
        _moved[id] = new Motion(parked, Vector3.Zero, Vector3.Zero);
        Place(body, parked);
    }

    /// <summary>The height of whatever is solid below a point, or above it if ground was raised over it.</summary>
    private float? Below(NVector3 at, Rid self, float reach = 12f)
    {
        float top = Mathf.Max(at.Y, ground.HeightAt(at) is var h && h - at.Y is > 0f and < 4f ? h : at.Y) + 0.6f;
        _down.From = new Vector3(at.X, top, at.Z);
        _down.To = new Vector3(at.X, top - reach, at.Z);
        _down.Exclude = [self];
        var hit = PhysicsServer3D.SpaceGetDirectState(space).IntersectRay(_down);
        return hit.Count > 0 ? hit["position"].AsVector3().Y : null;
    }

    private readonly PhysicsRayQueryParameters3D _down = new() { CollisionMask = GodotCollision.WorldLayer };

    public void Push(uint id, NVector3 velocity, NVector3 spin)
    {
        Rid body = _bodies[id].Body;
        Wake(id);
        Vector3 v = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.LinearVelocity).AsVector3();
        Vector3 w = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.AngularVelocity).AsVector3();
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, v + velocity.ToGodot());
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, w + spin.ToGodot());
    }

    public void SetMoving(uint id) =>
        PhysicsServer3D.BodySetCollisionLayer(_bodies[id].Body, _bodies[id].Form.Stands ? 0 : LooseLayer);

    public void SetResting(uint id, in ObjectPose pose)
    {
        Rid body = _bodies[id].Body;
        if (_bodies[id].Form is { Stands: true, Kind: var kind })
        {
            Place(body, pose);
            // Nobody bumps into a horse or boat.
            PhysicsServer3D.BodySetCollisionLayer(body, new ObjectForm(kind).Rideable ? 0 : (kind is ObjectKind.Cart or ObjectKind.Cannon ? GodotCollision.CartLayer : GodotCollision.WorldLayer) | LooseLayer);
            return;
        }
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, Vector3.Zero);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, Vector3.Zero);
        Place(body, pose);
        PhysicsServer3D.BodySetCollisionLayer(body, _bodies[id].Form.Kind != ObjectKind.Drop ? GodotCollision.WorldLayer | LooseLayer : LooseLayer);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, true);
    }

    public void Collect(List<ObjectReport> reports)
    {
        foreach (var (id, seen) in _moved)
        {
            var (body, form) = _bodies[id];
            var pose = seen.Pose;
            if (form.Stands)
            {
                reports.Add(new ObjectReport(id, pose, 0f, 0f));
                continue;
            }
            NVector3 at = pose.Position;
            ground.Prepare(at, form.Reach + 1.5f);
            // Logs can get stuck partly in the ground, or raised ground can swallow them. Lift them out, unless
            // they are far below it, such as past the cliffs. In cellars there is no ground height to compare with.
            float sunk = SunkBy(form, pose);
            if (sunk is > SinkSlack and < 4f)
            {
                at.Y += sunk;
                pose = pose with { Position = at };
                Place(body, pose);
                PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, seen.Velocity with { Y = Mathf.Max(0f, seen.Velocity.Y) });
            }
            bool carried = Float(body, form, seen with { Pose = pose });
            reports.Add(new ObjectReport(id, pose, seen.Velocity.Length(), seen.Spin.Length(), carried, seen.Velocity.ToShared(), seen.Spin.ToShared()));
        }
        _moved.Clear();
    }

    /// <summary>From the middle of an object to the middle of its rounded end. Dropped things are treated as a ball.</summary>
    private static (NVector3 Half, float Radius) Extent(in ObjectForm form, in ObjectPose pose) =>
        (NVector3.Transform(NVector3.UnitY, pose.Rotation) * form.HalfAxis, form.Radius);

    /// <summary>How far the most buried part is below where it would just touch the ground.</summary>
    private float SunkBy(in ObjectForm form, in ObjectPose pose)
    {
        var (half, radius) = Extent(form, pose);
        float sunk = float.NegativeInfinity;
        for (int i = -1; i <= 1; i++)
        {
            NVector3 at = pose.Position + half * i;
            if (ground.HeightAt(at) + radius - at.Y is var depth && depth > sunk)
                sunk = depth;
        }
        return sunk;
    }

    /// <summary>Holds up whatever is under water and carries it along with the current. Lasts for one step.</summary>
    /// <returns>Whether there was a current.</returns>
    private bool Float(Rid body, in ObjectForm form, in Motion motion)
    {
        var (half, radius) = Extent(form, motion.Pose);
        float mass = MassOf(form) / 3f;
        bool carried = false;
        for (int i = -1; i <= 1; i++)
        {
            NVector3 at = motion.Pose.Position + half * i;
            float under = (ground.WaterAt(at, out var flow) - (at.Y - radius)) / (2f * radius);
            if (!(under > 0f))
                continue;
            under = Mathf.Min(under, 1f);
            carried |= flow != default;
            Vector3 arm = (half * i).ToGodot(), speed = motion.Velocity + motion.Spin.Cross(arm);
            Vector3 force = new Vector3(0, Gravity * GravityScale * Buoyancy, 0) + (flow.ToGodot() - speed) * WaterDrag;
            PhysicsServer3D.BodyApplyForce(body, force * (mass * under), arm);
        }
        return carried;
    }

    private void OnMoved(uint id, PhysicsDirectBodyState3D state)
    {
        if (!_bodies.ContainsKey(id))
            return;
        _moved[id] = new Motion(state.Transform.ToPose(), state.LinearVelocity, state.AngularVelocity);
    }

    private static ObjectPose PoseOf(Rid body) =>
        PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.Transform).AsTransform3D().ToPose();

    private static void Place(Rid body, in ObjectPose pose) =>
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, pose.ToGodot());

    public void Free()
    {
        foreach (var (body, _) in _bodies.Values)
            PhysicsServer3D.FreeRid(body);
        _bodies.Clear();
    }
}
