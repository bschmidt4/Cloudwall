using System.Diagnostics;
using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

public sealed class ServerOptions
{
    /// <summary>Where a new player appears, in world space.</summary>
    public Func<uint, Vector3> SpawnPoint { get; init; } = _ => Vector3.Zero;
    public ushort SpawnFrame { get; init; }
    /// <summary>Anyone who falls below this height is lost to the void and respawns.</summary>
    public float VoidHeight { get; init; } = -150f;
}

/// <summary>The authoritative world. Call <see cref="Tick"/> 30 times per second.</summary>
public sealed class GameServer
{
    private const int InterestEveryTicks = 6;
    private const int HelloTimeoutTicks = 5 * SimConfig.TickRate;
    private const int MaxStrikes = 10;
    private const float AttackReach = 2.2f;
    private const float AttackHalfAngleCos = 0.5f;

    private readonly ITransport _net;
    private readonly ICollisionWorld _collision;
    private readonly ServerOptions _options;

    private readonly Dictionary<int, uint> _waiting = [];
    private readonly Dictionary<int, int> _strikes = [];
    private readonly Dictionary<int, ServerPlayer> _byPeer = [];
    private readonly Dictionary<uint, ServerPlayer> _players = [];
    private readonly InterestGrid _grid = new();

    private readonly PacketWriter _writer = new(4096);
    private readonly List<uint> _nearby = [];
    private readonly HashSet<uint> _nearbySet = [];
    private readonly List<uint> _left = [];
    private readonly List<ServerPlayer> _entered = [];
    private readonly List<(float Priority, uint Id)> _order = [];
    private uint _nextId = 1;

    public uint CurrentTick { get; private set; } = 1;
    public FrameTable Frames { get; } = new();
    public ServerMetrics Metrics { get; } = new();
    public int PlayerCount => _players.Count;

    /// <summary>Raised when an attack lands: attacker, target.</summary>
    public event Action<uint, uint>? HitLanded;

    public GameServer(ITransport net, ICollisionWorld collision, ServerOptions options)
    {
        _net = net;
        _collision = collision;
        _options = options;
        net.PeerConnected += peer => _waiting[peer] = CurrentTick;
        net.PeerDisconnected += OnDisconnected;
        net.PacketReceived += OnPacket;
    }

    public MoveState? StateOf(uint id) => _players.TryGetValue(id, out var p) ? p.State : null;

    public void Tick()
    {
        long start = Stopwatch.GetTimestamp();
        CurrentTick++;
        _net.Poll();
        KickSilentPeers();
        _collision.PlaceFrames(Frames, CurrentTick);

        foreach (var p in _players.Values)
            Simulate(p);
        foreach (var p in _players.Values)
            p.Record(CurrentTick);

        foreach (var p in _players.Values)
        {
            // Spread this work out so it doesn't all land on the same tick.
            if ((CurrentTick + p.Id) % InterestEveryTicks == 0)
                UpdateInterest(p);
            if ((CurrentTick + p.Id) % SimConfig.SnapshotEveryTicks == 0)
                SendSnapshot(p);
        }
        Metrics.AddTick(Stopwatch.GetElapsedTime(start).TotalMilliseconds, _players.Count, SimConfig.TickDelta);
    }

    /// <summary>Adds or changes a moving island and tells everyone.</summary>
    public void SetFrame(MovingFrame frame)
    {
        Frames.Set(frame);
        WriteFrames();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
    }

    private void WriteFrames()
    {
        _writer.Begin(MessageType.Frames).UInt16((ushort)Frames.All.Count);
        foreach (var f in Frames.All)
            f.Write(_writer);
    }

    private void Send(int peer, Delivery delivery)
    {
        _net.Send(peer, _writer.Span, delivery);
        Metrics.AddBytes(_writer.Length);
    }

    // --- Connections ---------------------------------------------------------------------------

    private void KickSilentPeers()
    {
        if (_waiting.Count == 0)
            return;
        foreach (var (peer, since) in _waiting)
            if (CurrentTick - since > HelloTimeoutTicks)
                _net.Disconnect(peer, "No greeting received.");
    }

    private void OnDisconnected(int peer, string reason)
    {
        _waiting.Remove(peer);
        _strikes.Remove(peer);
        if (!_byPeer.Remove(peer, out var player))
            return;
        Metrics.Disconnects++;
        _players.Remove(player.Id);
        _grid.Remove(player.Id);
    }

    private void OnPacket(int peer, ReadOnlySpan<byte> data)
    {
        var r = new PacketReader(data);
        var type = (MessageType)r.Byte();
        bool known = _byPeer.TryGetValue(peer, out var player);
        bool ok = type switch
        {
            MessageType.Hello when !known => OnHello(peer, ref r),
            MessageType.Input when known => OnInput(player!, ref r),
            // Inputs can overtake the greeting being processed. Harmless.
            MessageType.Input => true,
            _ => false,
        };
        if (ok)
            return;
        int strikes = _strikes[peer] = _strikes.GetValueOrDefault(peer) + 1;
        if (strikes >= MaxStrikes)
            _net.Disconnect(peer, "Too many invalid messages.");
    }

    private bool OnHello(int peer, ref PacketReader r)
    {
        ushort version = r.UInt16();
        string name = r.String(SimConfig.MaxNameLength * 4).Trim();
        if (!r.Complete || !_waiting.Remove(peer))
            return false;
        if (version != SimConfig.ProtocolVersion)
        {
            _net.Disconnect(peer, "Your game is a different version from the server. Please update.");
            return true;
        }
        if (name.Length is 0 or > SimConfig.MaxNameLength || name.Any(char.IsControl))
        {
            _net.Disconnect(peer, "That name can't be used.");
            return true;
        }

        var p = new ServerPlayer(peer, _nextId++, name);
        Spawn(p);
        _byPeer[peer] = p;
        _players[p.Id] = p;
        _grid.Set(p.Id, p.World);

        _writer.Begin(MessageType.Welcome).UInt32(p.Id);
        _writer.UInt32(CurrentTick);
        p.State.Write(_writer);
        Send(peer, Delivery.Reliable);
        WriteFrames();
        Send(peer, Delivery.Reliable);
        return true;
    }

    private void Spawn(ServerPlayer p)
    {
        p.State = new MoveState { Frame = _options.SpawnFrame };
        p.World = _options.SpawnPoint(p.Id);
        p.State.Position = p.World - Frames.PositionAt(p.State.Frame, CurrentTick);
    }

    private static bool OnInput(ServerPlayer p, ref PacketReader r)
    {
        uint newest = r.UInt32();
        float viewAge = r.Single();
        uint viewTick = r.UInt32();
        int count = r.Byte();
        if (count is 0 or > 8 || newest < count)
            return false;
        Span<PlayerInput> inputs = stackalloc PlayerInput[count];
        for (int i = 0; i < count; i++)
            inputs[i] = PlayerInput.Read(ref r, newest - (uint)(count - 1 - i));
        if (!r.Complete || viewAge is < 0f or >= 1f)
            return false;
        p.ViewTick = viewTick + viewAge;
        foreach (var input in inputs)
            p.Enqueue(input);
        return true;
    }

    // --- Simulation ----------------------------------------------------------------------------

    private void Simulate(ServerPlayer p)
    {
        p.GrantBudget();
        bool moved = false;
        // Normally exactly one input is waiting. After a hiccup several arrive together, so catch up quickly.
        int steps = p.Inputs.Count > 3 ? 2 : 1;
        while (steps-- > 0 && p.InputBudget >= 1f && p.Inputs.TryDequeue(out var input))
        {
            p.InputBudget -= 1f;
            StepPlayer(p, input);
            p.LastSequence = input.Sequence;
            moved = true;
        }
        if (moved)
        {
            p.TicksWithoutInput = 0;
        }
        else if (++p.TicksWithoutInput > SimConfig.TickRate / 2)
        {
            // The connection has stalled: let them stand still or finish falling instead of freezing in mid-air.
            StepPlayer(p, new PlayerInput(p.LastSequence, 0, 0, 0, Buttons.None));
        }
        p.World = Frames.PositionAt(p.State.Frame, CurrentTick) + p.State.Position;
        if (p.World.Y < _options.VoidHeight)
            Spawn(p);
        _grid.Set(p.Id, p.World);
    }

    private void StepPlayer(ServerPlayer p, in PlayerInput input)
    {
        if (Locomotion.Step(ref p.State, input, _collision, Frames, CurrentTick))
            ResolveAttack(p);
    }

    private void ResolveAttack(ServerPlayer attacker)
    {
        // Check against what the attacker was seeing, but never trust them further back than the limit.
        double view = Math.Clamp(attacker.ViewTick, CurrentTick - (SimConfig.MaxRewindTicks + SimConfig.InterpolationTicks), CurrentTick - 1);
        (float sin, float cos) = MathF.SinCos(attacker.State.Facing);
        var forward = new Vector3(-sin, 0f, -cos);

        foreach (uint id in attacker.Visible.Keys)
        {
            if (!_players.TryGetValue(id, out var target) || !target.TryRewind(view, out ushort frame, out var position))
                continue;
            // Within one frame, compare local positions: the island's own motion then can't affect the result.
            Vector3 to = frame == attacker.State.Frame
                ? position - attacker.State.Position
                : Frames.PositionAt(frame, view) + position - (Frames.PositionAt(attacker.State.Frame, view) + attacker.State.Position);
            if (MathF.Abs(to.Y) > Locomotion.CapsuleHeight)
                continue;
            to.Y = 0f;
            float distance = to.Length();
            if (distance > AttackReach || (distance > 0.3f && Vector3.Dot(to / distance, forward) < AttackHalfAngleCos))
                continue;

            _writer.Begin(MessageType.Hit).UInt32(attacker.Id);
            _writer.UInt32(id);
            Send(attacker.Peer, Delivery.Reliable);
            Send(target.Peer, Delivery.Reliable);
            HitLanded?.Invoke(attacker.Id, id);
        }
    }

    // --- Telling clients about the world -------------------------------------------------------

    private void UpdateInterest(ServerPlayer viewer)
    {
        _nearby.Clear();
        _nearbySet.Clear();
        _left.Clear();
        _entered.Clear();
        _grid.Query(viewer.World, SimConfig.InterestLeave, _nearby);
        foreach (uint id in _nearby)
        {
            if (id == viewer.Id)
                continue;
            var other = _players[id];
            bool seen = viewer.Visible.ContainsKey(id);
            float limit = seen ? SimConfig.InterestLeave : SimConfig.InterestEnter;
            if (Vector3.DistanceSquared(other.World, viewer.World) > limit * limit)
                continue;
            _nearbySet.Add(id);
            if (!seen)
                _entered.Add(other);
        }
        foreach (uint id in viewer.Visible.Keys)
            if (!_nearbySet.Contains(id))
                _left.Add(id);

        if (_left.Count > 0)
        {
            _writer.Begin(MessageType.EntitiesLeave).VarUInt((uint)_left.Count);
            foreach (uint id in _left)
            {
                viewer.Visible.Remove(id);
                _writer.VarUInt(id);
            }
            Send(viewer.Peer, Delivery.Reliable);
        }
        if (_entered.Count > 0)
        {
            _writer.Begin(MessageType.EntitiesEnter).UInt32(CurrentTick);
            _writer.VarUInt((uint)_entered.Count);
            foreach (var other in _entered)
            {
                // New arrivals start overdue, so their first position goes out quickly.
                viewer.Visible[other.Id] = 100f;
                _writer.VarUInt(other.Id);
                _writer.String(other.Name);
                _writer.UInt16(other.State.Frame);
                _writer.Vector3(other.State.Position);
                _writer.Single(other.State.Facing);
            }
            Send(viewer.Peer, Delivery.Reliable);
        }
    }

    private void SendSnapshot(ServerPlayer viewer)
    {
        _writer.Begin(MessageType.Snapshot).UInt32(CurrentTick);
        _writer.UInt32(viewer.LastSequence);
        viewer.State.Write(_writer);

        // Everything visible becomes more overdue each time, nearer things faster. The most overdue go
        // first until the packet is full, so a crowd costs detail instead of bandwidth.
        _order.Clear();
        foreach (uint id in viewer.Visible.Keys)
        {
            if (!_players.TryGetValue(id, out var other))
                continue;
            float distance = Vector3.Distance(other.World, viewer.World);
            ref float overdue = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(viewer.Visible, id);
            overdue += distance < 40f ? 1f : distance < 90f ? 0.5f : 0.25f;
            if (overdue >= 1f)
                _order.Add((overdue, id));
        }
        _order.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));

        int countAt = _writer.Length;
        _writer.UInt16(0);
        ushort count = 0;
        foreach (var (_, id) in _order)
        {
            if (_writer.Length + SnapshotCodec.MaxEntityBytes > SimConfig.MaxDatagram)
                break;
            var s = _players[id].State;
            Vector3 origin = s.Frame == viewer.State.Frame
                ? viewer.State.Position
                : viewer.World - Frames.PositionAt(s.Frame, CurrentTick);
            SnapshotCodec.Write(_writer, id, new EntityPose(s.Frame, s.Position, s.Facing, (byte)s.Flags), viewer.State.Frame, origin);
            viewer.Visible[id] = 0f;
            count++;
        }
        _writer.PatchUInt16(countAt, count);
        Send(viewer.Peer, Delivery.Unreliable);
    }
}
