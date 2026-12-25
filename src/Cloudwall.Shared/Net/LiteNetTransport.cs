using System.Net;
using System.Net.Sockets;
using System.Text;
using LiteNetLib;

namespace Cloudwall.Shared.Net;

public sealed class LiteNetTransport : ITransport, ILiteNetEventListener
{
    private const string ConnectionKey = "cloudwall";

    private readonly LiteNetManager _net;
    private readonly int _maxPeers;

    public event Action<int>? PeerConnected;
    public event Action<int, string>? PeerDisconnected;
    public event PacketHandler? PacketReceived;

    private LiteNetTransport(int maxPeers)
    {
        _maxPeers = maxPeers;
        _net = new LiteNetManager(this)
        {
            AutoRecycle = true,
            DisconnectTimeout = 10_000,
            UpdateTime = 10,
            IPv6Enabled = false,
        };
    }

    public static LiteNetTransport Listen(int port, int maxPeers)
    {
        var t = new LiteNetTransport(maxPeers);
        if (!t._net.Start(port))
            throw new InvalidOperationException($"Could not listen on UDP port {port}. Is another server running?");
        return t;
    }

    public static LiteNetTransport Connect(string host, int port)
    {
        var t = new LiteNetTransport(0);
        if (!t._net.Start())
            throw new InvalidOperationException("Could not open a network socket.");
        t._net.Connect(host, port, ConnectionKey);
        return t;
    }

    public void Poll() => _net.PollEvents();

    public void Send(int peer, ReadOnlySpan<byte> data, Delivery delivery) =>
        _net.GetPeerById(peer)?.Send(data,
            delivery == Delivery.Reliable ? DeliveryMethod.ReliableOrdered : DeliveryMethod.Unreliable);

    public void Disconnect(int peer, string reason)
    {
        if (_net.GetPeerById(peer) is { } p)
            _net.DisconnectPeer(p, Encoding.UTF8.GetBytes(reason));
    }

    public int RoundTripMs(int peer) => _net.GetPeerById(peer)?.RoundTripTime ?? 0;

    public void Dispose() => _net.Stop(true);

    void ILiteNetEventListener.OnConnectionRequest(LiteConnectionRequest request)
    {
        if (_net.ConnectedPeersCount < _maxPeers)
            request.AcceptIfKey(ConnectionKey);
        else
            request.Reject(Encoding.UTF8.GetBytes("The world is full."));
    }

    void ILiteNetEventListener.OnPeerConnected(LiteNetPeer peer) => PeerConnected?.Invoke(peer.Id);

    void ILiteNetEventListener.OnPeerDisconnected(LiteNetPeer peer, DisconnectInfo info)
    {
        string reason = info.AdditionalData is { AvailableBytes: > 0 and <= 256 } extra
            ? Encoding.UTF8.GetString(extra.GetRemainingBytesSpan())
            : info.Reason.ToString();
        PeerDisconnected?.Invoke(peer.Id, reason);
    }

    void ILiteNetEventListener.OnNetworkReceive(LiteNetPeer peer, NetPacketReader reader, DeliveryMethod method) =>
        PacketReceived?.Invoke(peer.Id, reader.GetRemainingBytesSpan());

    void ILiteNetEventListener.OnNetworkError(IPEndPoint endPoint, SocketError error) { }
    void ILiteNetEventListener.OnNetworkReceiveUnconnected(IPEndPoint ep, NetPacketReader r, UnconnectedMessageType t) { }
    void ILiteNetEventListener.OnNetworkLatencyUpdate(LiteNetPeer peer, int latency) { }
}
