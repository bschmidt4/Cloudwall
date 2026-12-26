using System.Collections.Generic;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>Simulates logs and dropped things with Godot's physics. Ones that lie still are asleep and cost nothing.</summary>
public sealed class ObjectPhysics(Rid space, GroundCollision ground) : IObjectPhysics
{
    /// <summary>Bodies that are moving. Players don't collide with these.</summary>
    private const uint LooseLayer = 2;
    private const float LogMass = 120f, DropMass = 10f;
    private const float Gravity = 9.8f, GravityScale = 1.6f;
    /// <summary>Upward push when fully under water, compared with gravity. Above 1 floats.</summary>
    private const float Buoyancy = 1.6f;
    /// <summary>How quickly things in water take on its speed.</summary>
    private const float WaterDrag = 3f;
    /// <summary>Contacts always sink in a little.</summary>
    private const float SinkSlack = 0.06f;

    private readonly record struct Motion(ObjectPose Pose, Vector3 Velocity, Vector3 Spin);

    private readonly CapsuleShape3D _log = new() { Radius = LogShape.Radius, Height = LogShape.Length };
    private readonly BoxShape3D _drop = new() { Size = new Vector3(DropShape.Width, DropShape.Height, DropShape.Width) };
    private readonly Dictionary<uint, (Rid Body, ObjectKind Kind)> _bodies = [];
    private readonly Dictionary<uint, Motion> _moved = [];

    public void Add(uint id, ObjectKind kind, in ObjectPose pose, bool resting)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        _bodies[id] = (body, kind);
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodyAddShape(body, kind == ObjectKind.Log ? _log.GetRid() : _drop.GetRid());
        PhysicsServer3D.BodySetCollisionMask(body, GodotCollision.WorldLayer | LooseLayer);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Mass, kind == ObjectKind.Log ? LogMass : DropMass);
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
            ground.Prepare(pose.Position, LogShape.Length);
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
        Rid body = _bodies[id].Body;
        ground.Prepare(PoseOf(body).Position, LogShape.Length);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, false);
    }

    public void Push(uint id, NVector3 velocity, NVector3 spin)
    {
        Rid body = _bodies[id].Body;
        Wake(id);
        Vector3 v = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.LinearVelocity).AsVector3();
        Vector3 w = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.AngularVelocity).AsVector3();
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, v + velocity.ToGodot());
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, w + spin.ToGodot());
    }

    public void SetMoving(uint id) => PhysicsServer3D.BodySetCollisionLayer(_bodies[id].Body, LooseLayer);

    public void SetResting(uint id, in ObjectPose pose)
    {
        Rid body = _bodies[id].Body;
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, Vector3.Zero);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, Vector3.Zero);
        Place(body, pose);
        PhysicsServer3D.BodySetCollisionLayer(body, _bodies[id].Kind == ObjectKind.Log ? GodotCollision.WorldLayer | LooseLayer : LooseLayer);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, true);
    }

    public void Collect(List<ObjectReport> reports)
    {
        foreach (var (id, seen) in _moved)
        {
            var (body, kind) = _bodies[id];
            var pose = seen.Pose;
            NVector3 at = pose.Position;
            ground.Prepare(at, LogShape.Length);
            // Logs can get stuck partly in the ground, or raised ground can swallow them. Lift them out, unless
            // they are far below it, such as past the cliffs. In cellars there is no ground height to compare with.
            float sunk = SunkBy(kind, pose);
            if (sunk is > SinkSlack and < 4f)
            {
                at.Y += sunk;
                pose = pose with { Position = at };
                Place(body, pose);
                PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, seen.Velocity with { Y = Mathf.Max(0f, seen.Velocity.Y) });
            }
            bool carried = Float(body, kind, seen with { Pose = pose });
            reports.Add(new ObjectReport(id, pose, seen.Velocity.Length(), seen.Spin.Length(), carried));
        }
        _moved.Clear();
    }

    /// <summary>From the middle of an object to the middle of its rounded end. Dropped things are treated as a ball.</summary>
    private static (NVector3 Half, float Radius) Extent(ObjectKind kind, in ObjectPose pose) => kind == ObjectKind.Log
        ? (NVector3.Transform(NVector3.UnitY, pose.Rotation) * (LogShape.Length / 2f - LogShape.Radius), LogShape.Radius)
        : (default, DropShape.Height / 2f);

    /// <summary>How far the most buried part is below where it would just touch the ground.</summary>
    private float SunkBy(ObjectKind kind, in ObjectPose pose)
    {
        var (half, radius) = Extent(kind, pose);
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
    private bool Float(Rid body, ObjectKind kind, in Motion motion)
    {
        var (half, radius) = Extent(kind, motion.Pose);
        float mass = (kind == ObjectKind.Log ? LogMass : DropMass) / 3f;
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
