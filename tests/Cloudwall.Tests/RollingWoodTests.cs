using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Logs that move are as solid to people as those that lie still.</summary>
public class RollingWoodTests
{
    /// <summary>Lies across the way, along X.</summary>
    private static readonly Quaternion Across = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
    private static ObjectForm Log => new(ObjectKind.Log);
    private static readonly ICollisionWorld Flat = new FlatCollision();

    private static float Gap(in MoveState s, in RollingLog log) => RollingLog.Apart(log.Form, log.Pose, s.Position, out _).Length() - log.Form.Radius - Locomotion.CapsuleRadius;

    [Theory, InlineData(0.5f), InlineData(3f), InlineData(9f)]
    public void A_rolling_log_shoves_whoever_stands_in_its_way(float speed)
    {
        var s = new MoveState { Flags = MoveFlags.Grounded };
        float z = 3f;
        bool touched = false;
        for (int i = 0; i < 6f / speed * 30f; i++)
        {
            z -= speed / 30f;
            var log = new RollingLog(Log, new ObjectPose(new Vector3(0f, Log.Radius, z), Across), new Vector3(0f, 0f, -speed), default);
            Locomotion.KeepOffWood(ref s, Flat, [log]);
            touched |= s.Position.Z < -0.1f;
            Assert.True(Gap(s, log) > -0.02f, $"{-Gap(s, log)} m inside of it");
        }
        Assert.True(touched);
        Assert.True(s.Position.Z < z, "it went through them");
        Assert.Equal(0f, s.Position.Y, 2);
    }

    [Fact]
    public void Nobody_walks_through_one_that_moves()
    {
        var s = new MoveState { Position = new Vector3(0f, 0f, 3f), Flags = MoveFlags.Grounded };
        var log = new RollingLog(Log, new ObjectPose(new Vector3(0f, Log.Radius, 0f), Across), new Vector3(0f, 0f, 0.1f), default);
        var frames = new FrameTable();
        for (uint i = 1; i < 120; i++)
        {
            Locomotion.Step(ref s, new PlayerInput(i, 0, 127, 0, Buttons.None), Flat, frames, i);
            Locomotion.KeepOffWood(ref s, Flat, [log]);
        }
        Assert.InRange(s.Position.Z, 0.3f, 1.2f);
    }

    [Fact]
    public void Whoever_lands_on_one_stands_on_it_and_can_jump()
    {
        var log = new RollingLog(Log, new ObjectPose(new Vector3(0f, Log.Radius, 0f), Across), default, default);
        var s = new MoveState { Position = new Vector3(0f, 2f * Log.Radius - 0.1f, 0f), Velocity = new Vector3(0f, -4f, 0f) };
        Locomotion.KeepOffWood(ref s, Flat, [log]);
        Assert.True(s.Grounded);
        Assert.Equal(2f * Log.Radius, s.Position.Y, 2);
        Assert.Equal(0f, s.Velocity.Y, 2);
    }

    [Fact]
    public void Nobody_is_moved_by_one_beside_them_or_while_they_ride()
    {
        var log = new RollingLog(Log, new ObjectPose(new Vector3(0f, Log.Radius, 0f), Across), new Vector3(0f, 0f, 5f), default);
        var beside = new MoveState { Position = new Vector3(0f, 0f, 1.5f) };
        var rider = new MoveState { Burden = Burden.Horse };
        var (one, two) = (beside, rider);
        Locomotion.KeepOffWood(ref one, Flat, [log]);
        Locomotion.KeepOffWood(ref two, Flat, [log]);
        Assert.Equal((beside.Position, rider.Position), (one.Position, two.Position));
    }

    [Fact]
    public void A_player_knows_where_a_log_will_be()
    {
        var item = new RemoteObject(1, Log);
        for (uint t = 0; t <= 4; t += 2)
            item.Add(t, new ObjectPose(new Vector3(0f, 0f, t * 0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, t * 0.2f)), resting: false);
        var ahead = item.Foresee(9);
        Assert.Equal(0.9f, ahead.Pose.Position.Z, 3);
        Assert.Equal(3f, ahead.Velocity.Z, 2);
        Assert.Equal(6f, ahead.Turning.X, 2);
        Assert.True(MathF.Abs(Quaternion.Dot(ahead.Pose.Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1.8f))) > 0.9999f);
        Assert.Equal(0.3f, item.Foresee(3).Pose.Position.Z, 3);
        // Not for ever, if nothing more is heard
        Assert.Equal(1.2f, item.Foresee(100).Pose.Position.Z, 3);
    }
}
