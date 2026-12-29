using System.Net;
using System.Net.Sockets;
using System.Text;
using LiteNetLib;

namespace Cloudwall.Shared.Net;

public sealed class LiteNetTransport : ITransport, ILiteNetEventListener
{
    private const string ConnectionKey = "cloudwall";
    /// <summary>In bytes.</summary>
    private const int MaxReason = 256;

    private readonly LiteNetManager _net;
    private readonly int _maxPeers, _maxPerAddress;
    private readonly Dictionary<int, IPAddress> _addresses = [];

    public event Action<int>? PeerConnected;
    public event Action<int, string>? PeerDisconnected;
    public event PacketHandler? PacketReceived;

    private LiteNetTransport(int maxPeers, int maxPerAddress = 0)
    {
        _maxPerAddress = maxPerAddress;
        _maxPeers = maxPeers;
        _net = new LiteNetManager(this)
        {
            AutoRecycle = true,
            DisconnectTimeout = 10_000,
            UpdateTime = 10,
            IPv6Enabled = false,
        };
    }

    /// <param name="maxPerAddress">Stops one computer from filling the world. This PC itself is exempt, for tests.</param>
    public static LiteNetTransport Listen(int port, int maxPeers, int maxPerAddress = 4)
    {
        var t = new LiteNetTransport(maxPeers, maxPerAddress);
        // Room for a message is made as soon as its first part is here. As many parts as the format allows would let someone who isn't even known yet fill the memory.
        t._net.MaxFragmentsCount = 1024;
        if (!t._net.Start(port))
            throw new InvalidOperationException($"Could not listen on UDP port {port}. Is another server running?");
        return t;
    }

    /// <summary>An address may have its own port at the end, such as "example.org:7800" or "[::1]:7800".</summary>
    public static (string Host, int Port) Split(string address, int port)
    {
        address = address.Trim();
        int colon = address.LastIndexOf(':');
        // Newer addresses are full of colons, so those need brackets around them if a port follows.
        bool more = address.IndexOf(':') != colon;
        if (colon > 0 && (!more || address[colon - 1] == ']') && ushort.TryParse(address.AsSpan(colon + 1), out ushort own) && own > 0)
            (address, port) = (address[..colon], own);
        return (address.Trim('[', ']'), port);
    }

    public static LiteNetTransport Connect(string address, int usually)
    {
        var (host, port) = Split(address, usually);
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
        {
            // Whatever is longer would not be read at the other end.
            while (Encoding.UTF8.GetByteCount(reason) > MaxReason)
                reason = reason[..^1];
            _net.DisconnectPeer(p, Encoding.UTF8.GetBytes(reason));
        }
    }

    public int RoundTripMs(int peer) => _net.GetPeerById(peer)?.RoundTripTime ?? 0;

    public string AddressOf(int peer) => _addresses.GetValueOrDefault(peer)?.ToString() ?? "";

    public void Dispose() => _net.Stop(true);

    void ILiteNetEventListener.OnConnectionRequest(LiteConnectionRequest request)
    {
        var address = request.RemoteEndPoint.Address;
        if (_net.ConnectedPeersCount >= _maxPeers)
            request.Reject(Encoding.UTF8.GetBytes("The world is full."));
        else if (!IPAddress.IsLoopback(address) && _addresses.Values.Count(address.Equals) >= _maxPerAddress)
            request.Reject(Encoding.UTF8.GetBytes("Too many players are connected from your address."));
        else if (request.AcceptIfKey(ConnectionKey) is { } peer)
            _addresses[peer.Id] = address;
    }

    void ILiteNetEventListener.OnPeerConnected(LiteNetPeer peer) => PeerConnected?.Invoke(peer.Id);

    void ILiteNetEventListener.OnPeerDisconnected(LiteNetPeer peer, DisconnectInfo info)
    {
        string reason = info.AdditionalData is { AvailableBytes: > 0 and <= MaxReason } extra
            ? Encoding.UTF8.GetString(extra.GetRemainingBytesSpan())
            : info.Reason switch
            {
                DisconnectReason.UnknownHost => "That server address could not be found.",
                DisconnectReason.ConnectionFailed => "The server did not answer.",
                DisconnectReason.Timeout => "The connection to the server was lost.",
                DisconnectReason.RemoteConnectionClose or DisconnectReason.DisconnectPeerCalled => "The server closed the connection.",
                var other => other.ToString(),
            };
        // There is no peer when a server address couldn't be found at all.
        int id = peer?.Id ?? 0;
        _addresses.Remove(id);
        PeerDisconnected?.Invoke(id, reason);
    }

    void ILiteNetEventListener.OnNetworkReceive(LiteNetPeer peer, NetPacketReader reader, DeliveryMethod method) =>
        PacketReceived?.Invoke(peer.Id, reader.GetRemainingBytesSpan());

    void ILiteNetEventListener.OnNetworkError(IPEndPoint endPoint, SocketError error) { }
    void ILiteNetEventListener.OnNetworkReceiveUnconnected(IPEndPoint ep, NetPacketReader r, UnconnectedMessageType t) { }
    void ILiteNetEventListener.OnNetworkLatencyUpdate(LiteNetPeer peer, int latency) { }
}
