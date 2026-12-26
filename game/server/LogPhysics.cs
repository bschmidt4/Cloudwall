using System.Collections.Generic;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>Simulates loose logs with Godot's physics. Ones that lie still are asleep and cost nothing.</summary>
public sealed class LogPhysics(Rid space, GroundCollision ground) : IObjectPhysics
{
    /// <summary>Bodies that are moving. Players don't collide with these.</summary>
    private const uint LogLayer = 2;
    private const float Mass = 120f;
    /// <summary>Contacts always sink in a little.</summary>
    private const float SinkSlack = 0.06f;

    private readonly CapsuleShape3D _shape = new() { Radius = LogShape.Radius, Height = LogShape.Length };
    private readonly Dictionary<uint, Rid> _bodies = [];
    private readonly Dictionary<uint, ObjectReport> _moved = [];

    public void Add(uint id, in ObjectPose pose, bool resting)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        _bodies[id] = body;
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodyAddShape(body, _shape.GetRid());
        PhysicsServer3D.BodySetCollisionMask(body, GodotCollision.WorldLayer | LogLayer);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Mass, Mass);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Friction, 0.8f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Bounce, 0.05f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.GravityScale, 1.6f);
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
            Place(body, pose);
    }

    public void Remove(uint id)
    {
        if (_bodies.Remove(id, out var body))
            PhysicsServer3D.FreeRid(body);
        _moved.Remove(id);
    }

    public void Wake(uint id)
    {
        Rid body = _bodies[id];
        ground.Prepare(PoseOf(body).Position, LogShape.Length);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, false);
    }

    public void Push(uint id, NVector3 velocity, NVector3 spin)
    {
        Rid body = _bodies[id];
        Wake(id);
        Vector3 v = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.LinearVelocity).AsVector3();
        Vector3 w = PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.AngularVelocity).AsVector3();
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, v + velocity.ToGodot());
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, w + spin.ToGodot());
    }

    public void SetMoving(uint id) => PhysicsServer3D.BodySetCollisionLayer(_bodies[id], LogLayer);

    public void SetResting(uint id, in ObjectPose pose)
    {
        Rid body = _bodies[id];
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, Vector3.Zero);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.AngularVelocity, Vector3.Zero);
        Place(body, pose);
        PhysicsServer3D.BodySetCollisionLayer(body, GodotCollision.WorldLayer | LogLayer);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Sleeping, true);
    }

    public void Collect(List<ObjectReport> reports)
    {
        foreach (var (id, seen) in _moved)
        {
            var report = seen;
            NVector3 at = report.Pose.Position;
            ground.Prepare(at, LogShape.Length);
            // Logs can get stuck partly in the ground, or raised ground can swallow them. Lift them out, unless
            // they are far below it, such as past the cliffs. In cellars there is no ground height to compare with.
            float sunk = SunkBy(report.Pose);
            if (sunk is > SinkSlack and < 4f)
            {
                at.Y += sunk;
                report = report with { Pose = report.Pose with { Position = at } };
                Place(_bodies[id], report.Pose);
                Vector3 v = PhysicsServer3D.BodyGetState(_bodies[id], PhysicsServer3D.BodyState.LinearVelocity).AsVector3();
                PhysicsServer3D.BodySetState(_bodies[id], PhysicsServer3D.BodyState.LinearVelocity, v with { Y = Mathf.Max(0f, v.Y) });
            }
            reports.Add(report);
        }
        _moved.Clear();
    }

    /// <summary>How far the most buried part of a log is below where it would just touch the ground.</summary>
    private float SunkBy(in ObjectPose pose)
    {
        NVector3 half = NVector3.Transform(NVector3.UnitY, pose.Rotation) * (LogShape.Length / 2f - LogShape.Radius);
        float sunk = float.NegativeInfinity;
        for (int i = -1; i <= 1; i++)
        {
            NVector3 at = pose.Position + half * i;
            if (ground.HeightAt(at) + LogShape.Radius - at.Y is var depth && depth > sunk)
                sunk = depth;
        }
        return sunk;
    }

    private void OnMoved(uint id, PhysicsDirectBodyState3D state)
    {
        if (!_bodies.ContainsKey(id))
            return;
        _moved[id] = new ObjectReport(id, state.Transform.ToPose(), state.LinearVelocity.Length(), state.AngularVelocity.Length());
    }

    private static ObjectPose PoseOf(Rid body) =>
        PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.Transform).AsTransform3D().ToPose();

    private static void Place(Rid body, in ObjectPose pose) =>
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, pose.ToGodot());

    public void Free()
    {
        foreach (var body in _bodies.Values)
            PhysicsServer3D.FreeRid(body);
        _bodies.Clear();
    }
}
