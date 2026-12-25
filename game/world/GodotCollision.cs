using Cloudwall.Shared.Sim;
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
    private const float Margin = 0.01f;

    private readonly Rid _probe;
    private readonly CapsuleShape3D _shape = new() { Radius = Locomotion.CapsuleRadius, Height = Locomotion.CapsuleHeight };
    private readonly PhysicsTestMotionParameters3D _parameters = new() { Margin = Margin, MaxCollisions = 1 };
    private readonly PhysicsTestMotionResult3D _result = new();

    public GodotCollision(Rid space)
    {
        _probe = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(_probe, PhysicsServer3D.BodyMode.Kinematic);
        PhysicsServer3D.BodyAddShape(_probe, _shape.GetRid());
        PhysicsServer3D.BodySetCollisionLayer(_probe, 0);
        PhysicsServer3D.BodySetCollisionMask(_probe, WorldLayer);
        PhysicsServer3D.BodySetSpace(_probe, space);
    }

    public bool Sweep(NVector3 feet, NVector3 motion, out SweepHit hit)
    {
        _parameters.From = new Transform3D(Basis.Identity,
            new Vector3(feet.X, feet.Y + Locomotion.CapsuleHeight / 2f, feet.Z));
        _parameters.Motion = new Vector3(motion.X, motion.Y, motion.Z);
        hit = default;
        if (!PhysicsServer3D.BodyTestMotion(_probe, _parameters, _result))
            return false;
        Vector3 travel = _result.GetTravel(), normal = _result.GetCollisionNormal();
        hit = new SweepHit { Travel = new(travel.X, travel.Y, travel.Z), Normal = new(normal.X, normal.Y, normal.Z) };
        return true;
    }
}
