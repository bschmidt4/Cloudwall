using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>An in-memory network with a fixed delay in ticks and optional loss of unreliable packets.</summary>
internal sealed class FakeNetwork(int delay = 0, int lossPercent = 0)
{
    private readonly Random _random = new(5);
    private readonly List<End> _clients = [];
    public readonly End ServerEnd = new();
    private int _tick;

    internal sealed class End : ITransport
    {
        public event Action<int>? PeerConnected;
        public event Action<int, string>? PeerDisconnected;
        public event PacketHandler? PacketReceived;
        public Action<int, byte[], Delivery>? OnSend;
        public Action<int, string>? OnDisconnect;
        public readonly List<(int Due, Action Run)> Inbox = [];
        public int Now;

        public void Poll()
        {
            var ready = Inbox.Where(m => m.Due <= Now).ToList();
            Inbox.RemoveAll(m => m.Due <= Now);
            foreach (var m in ready) m.Run();
        }
        public void Send(int peer, ReadOnlySpan<byte> data, Delivery d) => OnSend?.Invoke(peer, data.ToArray(), d);
        public void Disconnect(int peer, string reason) => OnDisconnect?.Invoke(peer, reason);
        public int RoundTripMs(int peer) => 0;
        public void Dispose() { }
        public void RaiseConnected(int p) => PeerConnected?.Invoke(p);
        public void RaiseDisconnected(int p, string r) => PeerDisconnected?.Invoke(p, r);
        public void RaisePacket(int p, byte[] d) => PacketReceived?.Invoke(p, d);
    }

    private void Post(End to, Delivery d, Action run)
    {
        if (d == Delivery.Unreliable && _random.Next(100) < lossPercent) return;
        to.Inbox.Add((_tick + delay, run));
    }

    public End AddClient()
    {
        var c = new End();
        int peer = _clients.Count;
        _clients.Add(c);
        c.OnSend = (_, data, d) => Post(ServerEnd, d, () => ServerEnd.RaisePacket(peer, data));
        ServerEnd.OnSend = (p, data, d) => Post(_clients[p], d, () => _clients[p].RaisePacket(0, data));
        ServerEnd.OnDisconnect = (p, reason) =>
        {
            ServerEnd.Inbox.Add((0, () => ServerEnd.RaiseDisconnected(p, reason)));
            _clients[p].Inbox.Add((0, () => _clients[p].RaiseDisconnected(0, reason)));
        };
        Post(ServerEnd, Delivery.Reliable, () => ServerEnd.RaiseConnected(peer));
        Post(c, Delivery.Reliable, () => c.RaiseConnected(0));
        return c;
    }

    public void Advance()
    {
        _tick++;
        ServerEnd.Now = _tick;
        foreach (var c in _clients) c.Now = _tick;
    }
}

public class ServerTests
{
    private sealed class World
    {
        public readonly FakeNetwork Net;
        public readonly GameServer Server;
        public readonly List<ClientSession> Clients = [];
        private int _tick;
        public double Now => _tick * (double)SimConfig.TickDelta;
        private readonly ICollisionWorld _collision;

        public World(int delay = 0, int loss = 0, ICollisionWorld? collision = null, ServerOptions? options = null)
        {
            Net = new FakeNetwork(delay, loss);
            _collision = collision ?? new FlatCollision();
            Server = new GameServer(Net.ServerEnd, _collision, options ?? new ServerOptions());
        }

        public ClientSession Join(string name)
        {
            var c = new ClientSession(Net.AddClient(), name, _collision);
            Clients.Add(c);
            return c;
        }

        public void Run(int ticks, Action<int>? drive = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in Clients) c.Poll(Now);
                drive?.Invoke(i);
            }
        }
    }

    [Fact]
    public void Players_join_and_see_each_other()
    {
        var w = new World();
        var a = w.Join("Ann");
        var b = w.Join("Ben");
        w.Run(30);
        Assert.True(a.Joined && b.Joined);
        Assert.Equal(b.LocalId, Assert.Single(a.Entities).Key);
        Assert.Equal(a.LocalId, Assert.Single(b.Entities).Key);
    }

    [Fact]
    public void Prediction_matches_the_server_despite_lag_and_loss()
    {
        var w = new World(delay: 3, loss: 5);
        var a = w.Join("Ann");
        w.Run(20, _ => a.Tick(0, 0, 0, Buttons.None, w.Now));
        float furthest = 0f;
        w.Run(600, i =>
        {
            a.Tick(MathF.Sin(i * 0.05f), 1f, i * 0.02f, i % 40 == 0 ? Buttons.Jump : Buttons.Sprint, w.Now);
            furthest = MathF.Max(furthest, a.Predicted.Position.Length());
        });
        Assert.Equal(0, a.Corrections);
        w.Run(30, _ => a.Tick(0, 0, 0, Buttons.None, w.Now));
        Assert.True(Vector3.Distance(a.Predicted.Position, w.Server.StateOf(a.LocalId)!.Value.Position) < 0.01f);
        Assert.True(furthest > 15f, $"only moved {furthest:0.0} m");
    }

    [Fact]
    public void Sending_inputs_too_fast_gains_nothing()
    {
        var w = new World();
        var honest = w.Join("Honest");
        var cheat = w.Join("Cheat");
        w.Run(10);
        w.Run(300, _ =>
        {
            honest.Tick(0, 1, 0, Buttons.Sprint, w.Now);
            for (int k = 0; k < 4; k++) cheat.Tick(0, 1, 0, Buttons.Sprint, w.Now);
        });
        float h = w.Server.StateOf(honest.LocalId)!.Value.Position.Length();
        float c = w.Server.StateOf(cheat.LocalId)!.Value.Position.Length();
        Assert.True(c <= h + Locomotion.SprintSpeed * 0.5f, $"honest {h:0.0} m, cheat {c:0.0} m");
    }

    [Fact]
    public void Far_away_players_are_not_sent()
    {
        var w = new World(options: new ServerOptions { SpawnPoint = (id, _) => new Vector3(id * 400f, 0, 0) });
        var a = w.Join("Ann");
        w.Join("Ben");
        w.Run(30);
        Assert.Empty(a.Entities);
    }

    [Fact]
    public void Garbage_senders_are_disconnected()
    {
        var w = new World();
        var bad = w.Net.AddClient();
        string? reason = null;
        bad.PeerDisconnected += (_, r) => reason = r;
        w.Run(2);
        for (int i = 0; i < 12; i++) bad.Send(0, [2, 9, 9], Delivery.Reliable);
        for (int i = 0; i < 12; i++) bad.Send(0, [77], Delivery.Reliable);
        w.Run(3);
        bad.Now = int.MaxValue; bad.Poll();
        Assert.Equal("Too many invalid messages.", reason);
    }

    [Fact]
    public void Walking_on_a_drifting_island_needs_no_corrections()
    {
        var w = new World(delay: 3, loss: 2, collision: new FlatCollision(50f),
            options: new ServerOptions { SpawnFrame = 1, SpawnPoint = (id, _) => new Vector3(id, 50f, 0) });
        w.Server.SetFrame(new MovingFrame(1, new Vector3(0, 50, 0), new Vector3(1, 0, 0), 0, 200, 20, 40));
        var a = w.Join("Ann");
        w.Run(20, _ => a.Tick(0, 0, 0, Buttons.None, w.Now));
        w.Run(600, i => a.Tick(MathF.Sin(i * 0.1f), MathF.Cos(i * 0.07f), 0, i % 50 == 0 ? Buttons.Jump : Buttons.None, w.Now));
        Assert.Equal(1, a.Predicted.Frame);
        Assert.Equal(0, a.Corrections);
    }

    [Fact]
    public void Attacks_hit_what_the_attacker_saw_on_a_moving_island()
    {
        var w = new World(delay: 3, collision: new FlatCollision(50f),
            options: new ServerOptions { SpawnFrame = 1, SpawnPoint = (id, _) => new Vector3(0, 50f, id * -1.5f) });
        w.Server.SetFrame(new MovingFrame(1, new Vector3(0, 50, 0), new Vector3(1, 0, 0), 0, 200, 20, 40));
        var a = w.Join("Ann");
        w.Join("Ben");
        w.Run(20);
        var hits = new List<(uint, uint)>();
        a.HitReceived += (x, y, _, _) => hits.Add((x, y));
        w.Run(40, i => a.Tick(0, 0, 0, i == 10 ? Buttons.Attack : Buttons.None, w.Now));
        Assert.Equal((1u, 2u), Assert.Single(hits));
    }
}
