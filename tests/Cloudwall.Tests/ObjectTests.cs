using Cloudwall.Shared.Items;
using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Logs that slide in a straight line and slow down, over an endless floor.</summary>
internal sealed class FakeObjectPhysics : IObjectPhysics
{
    private sealed class Body { public ObjectPose Pose; public Vector3 Velocity; public bool Awake; }
    private readonly Dictionary<uint, Body> _bodies = [];
    public int Awake => _bodies.Values.Count(b => b.Awake);
    public float Grip = 0.9f;
    /// <summary>Shakes on the spot at this speed once it has slowed down.</summary>
    public float Shake;
    public bool River;

    public void Add(uint id, ObjectForm form, in Lump lump, in ObjectPose pose, bool resting) => _bodies[id] = new Body { Pose = pose, Awake = !resting };
    public void Remove(uint id) => _bodies.Remove(id);
    /// <summary>Puts one higher up without any speed.</summary>
    public void Lift(uint id, float height) => (_bodies[id].Pose, _bodies[id].Awake) = (_bodies[id].Pose with { Position = _bodies[id].Pose.Position + new Vector3(0f, height, 0f) }, true);
    public readonly HashSet<uint> Woken = [];
    public void Wake(uint id) { _bodies[id].Awake = true; Woken.Add(id); }
    public void Push(uint id, Vector3 velocity, Vector3 spin) { _bodies[id].Awake = true; _bodies[id].Velocity += velocity; }
    public void SetMoving(uint id) { }
    public void Park(uint id, in ObjectPose pose) => _bodies[id] = new Body { Pose = pose, Awake = true };
    public void SetResting(uint id, in ObjectPose pose)
    {
        var b = _bodies[id];
        (b.Pose, b.Velocity, b.Awake) = (pose, default, false);
    }
    public void Collect(List<ObjectReport> reports)
    {
        foreach (var (id, b) in _bodies)
        {
            if (!b.Awake) continue;
            b.Pose = b.Pose with { Position = b.Pose.Position + b.Velocity * SimConfig.TickDelta };
            b.Velocity *= Grip;
            reports.Add(new ObjectReport(id, b.Pose, MathF.Max(Shake, b.Velocity.Length()), 0f, River, b.Velocity));
        }
    }
}

public class ObjectTests
{
    private readonly FakeObjectPhysics _physics = new();
    private readonly FakeNetwork _net;
    private readonly GameServer _server;
    private readonly ClientSession _client;
    private int _tick;

    public ObjectTests() : this(3, 20) { }

    private ObjectTests(int delay, int loss)
    {
        _net = new FakeNetwork(delay, loss);
        _server = new GameServer(_net.ServerEnd, new FlatCollision(), new ServerOptions { ObjectPhysics = _physics, AllowShortcuts = true });
        _client = new ClientSession(_net.AddClient(), "Ana", null);
    }

    private void Run(int ticks, Action? each = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            _net.Advance();
            _server.Tick();
            _client.Poll(++_tick * (double)SimConfig.TickDelta);
            _client.Tick(0, 0, 0, Buttons.None, _tick * (double)SimConfig.TickDelta);
            each?.Invoke();
        }
    }

    private static ObjectPose At(float x, float z = 0f) => new(new Vector3(x, 0.28f, z), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f));

    [Fact]
    public void RotationsSurvivePacking()
    {
        var random = new Random(3);
        for (int i = 0; i < 2000; i++)
        {
            var q = Quaternion.Normalize(new Quaternion(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            var back = PackedRotation.Unpack(PackedRotation.Pack(q));
            Assert.True(MathF.Abs(Quaternion.Dot(q, back)) > 0.99999f);
        }
    }

    [Fact]
    public void RestingLogsAreTurnedExactlyTheSameEverywhere()
    {
        // Including ones where two of the four numbers tie, which round differently a second time.
        var random = new Random(4);
        float Next() => random.Next(-3, 4) + 0.001f * random.NextSingle();
        for (int i = 0; i < 500; i++)
            _server.Objects!.Add(At(5 + i % 20, i / 20) with { Rotation = Quaternion.Normalize(new Quaternion(Next(), Next(), Next(), Next())) }, resting: true);
        Run(70);
        Assert.Equal(500, _client.Objects.Count);
        Assert.All(_client.Objects, o => Assert.Equal(_server.Objects!.PoseOf(o.Key), o.Value.Latest));
    }

    [Fact]
    public void AStruckLogSettlesInTheSamePlaceForTheClient()
    {
        uint id = _server.Objects!.Add(At(5), resting: true);
        Run(60);
        Assert.True(_client.Objects[id].Resting);
        _server.Objects.Push(id, new Vector3(4, 0, 0), default);
        bool moved = false;
        Run(200, () => moved |= !_client.Objects[id].Resting);
        Assert.True(moved);
        Assert.True(_client.Objects[id].Resting);
        Assert.Equal(0, _server.Objects.MovingCount);
        Assert.Equal(_server.Objects.PoseOf(id)!.Value.Position, _client.Objects[id].Latest.Position);
        Assert.True(_client.Objects[id].Latest.Position.X > 5.5f);
    }

    [Fact]
    public void AWokenLogStaysPutOnScreenUntilItMoves()
    {
        uint id = _server.Objects!.Add(At(5), resting: true);
        Run(200);
        _server.Objects.Push(id, new Vector3(4, 0, 0), default);
        float before = 5f;
        Run(60, () =>
        {
            float x = _client.Objects[id].Sample(_client.ViewTick(_tick * (double)SimConfig.TickDelta)).Position.X;
            // 4 m/s for one tick is 0.13 m. Lost packets are blended over, not jumped.
            Assert.InRange(x - before, -0.001f, 0.25f);
            before = x;
        });
    }

    [Fact]
    public void ANudgeIsPutBackQuietly()
    {
        uint id = _server.Objects!.Add(At(5), resting: true);
        var there = _server.Objects.PoseOf(id);
        Run(30);
        _server.Objects.Push(id, new Vector3(0.05f, 0, 0), default);
        Run(60, () => Assert.Equal(0, _server.Objects.MovingCount));
        Assert.Equal(0, _physics.Awake);
        Assert.Equal(there, _server.Objects.PoseOf(id));
    }

    [Fact]
    public void ALogShakingOnTheSpotStillComesToRest()
    {
        uint id = _server.Objects!.Add(At(5), resting: true);
        Run(30);
        _physics.Shake = 0.5f;
        _server.Objects.Push(id, new Vector3(4, 0, 0), default);
        Run(30);
        Assert.Equal(1, _server.Objects.MovingCount);
        Run(120);
        Assert.Equal(0, _server.Objects.MovingCount);
        Assert.Equal(0, _physics.Awake);
    }

    [Theory]
    [InlineData(0.18f)]
    [InlineData(0.5f)]
    [InlineData(0.9f)]
    public void ALogDriftingDownARiverNeverStops(float speed)
    {
        _physics.River = true;
        uint id = _server.Objects!.Add(At(0), resting: true);
        Run(30);
        _physics.Grip = 1f;
        _server.Objects.Push(id, new Vector3(speed, 0, 0), default);
        Run(5);
        Run(180 * SimConfig.TickRate, () => Assert.Equal(1, _server.Objects.MovingCount));
        Assert.InRange(_server.Objects.PoseOf(id)!.Value.Position.X, speed * 179f, speed * 182f);
    }

    [Fact]
    public void ALogCreepingDownAGentleSlopeStops()
    {
        uint id = _server.Objects!.Add(At(0), resting: true);
        Run(30);
        _physics.Grip = 1f;
        _server.Objects.Push(id, new Vector3(0.5f, 0, 0), default);
        Run(30 * SimConfig.TickRate);
        Assert.Equal(0, _server.Objects.MovingCount);
    }

    [Fact]
    public void LogsLostToTheVoidAreRemovedEverywhere()
    {
        uint id = _server.Objects!.Add(At(5), resting: true);
        Run(30);
        Assert.Single(_client.Objects);
        _physics.Grip = 1f;
        _server.Objects.Push(id, new Vector3(0, -60, 0), default);
        Run(150);
        Assert.Equal(0, _server.Objects.Count);
        Assert.Empty(_client.Objects);
    }

    [Fact]
    public void OnlyNearbyLogsAreSent()
    {
        uint near = _server.Objects!.Add(At(20), resting: true);
        uint far = _server.Objects.Add(At(150), resting: true);
        Run(40);
        Assert.Equal([near], _client.Objects.Keys);
        // Rolling into range makes it known, rolling out makes it forgotten.
        _physics.Grip = 1f;
        _server.Objects.Push(far, new Vector3(-30, 0, 0), default);
        _server.Objects.Push(near, new Vector3(0, 0, 60), default);
        Run(75);
        Assert.Equal([far], _client.Objects.Keys);
    }

    [Fact]
    public void ManyLogsArriveNearestFirst()
    {
        for (int i = 0; i < 300; i++)
            _server.Objects!.Add(At(90f - i * 0.25f, i % 7), resting: true);
        int seen = 0;
        Run(60, () =>
        {
            if (seen == 0 && _client.Objects.Count > 0)
            {
                seen = _client.Objects.Count;
                Assert.True(seen <= 150);
                Assert.All(_client.Objects.Values, o => Assert.True(o.Latest.Position.X < 54f));
            }
        });
        Assert.Equal(300, _client.Objects.Count);
    }

    [Fact]
    public void ManyMovingLogsTakeTurnsWithinOneSmallPacket()
    {
        _physics.Grip = 1f;
        for (int i = 0; i < 150; i++)
            _server.Objects!.Push(_server.Objects.Add(At(10 + i * 0.3f), resting: true), new Vector3(0, 0, 1), default);
        int largest = 0;
        var send = _net.ServerEnd.OnSend!;
        _net.ServerEnd.OnSend = (p, data, d) =>
        {
            if (data[0] == (byte)MessageType.ObjectsMove) largest = Math.Max(largest, data.Length);
            send(p, data, d);
        };
        Run(150);
        Assert.InRange(largest, 100, 650);
        // Nobody is starved: everything has been heard of lately.
        Assert.All(_client.Objects.Values, o => Assert.True(_server.CurrentTick - o.LatestTick < 40));
    }

    [Fact]
    public void ShortcutLogsNeedPermissionAndReach()
    {
        Run(20);
        _client.DropLog(new Vector3(50, 0, 0));
        Run(20);
        Assert.Equal(0, _server.Objects!.Count);
        _client.DropLog(new Vector3(3, 0, 0));
        Run(20);
        Assert.Equal(1, _server.Objects.Count);
    }
}
