namespace Cloudwall.Shared.Net;

public enum Delivery
{
    /// <summary>May be lost or arrive out of order. For state that is replaced constantly.</summary>
    Unreliable,
    /// <summary>Always arrives, in order.</summary>
    Reliable,
}

public delegate void PacketHandler(int peer, ReadOnlySpan<byte> data);

/// <summary>
/// The only thing game code knows about networking, so the library underneath can be swapped
/// (for example for Steam's). All events are raised from <see cref="Poll"/>.
/// </summary>
public interface ITransport : IDisposable
{
    event Action<int>? PeerConnected;
    event Action<int, string>? PeerDisconnected;
    event PacketHandler? PacketReceived;

    void Poll();
    void Send(int peer, ReadOnlySpan<byte> data, Delivery delivery);
    void Disconnect(int peer, string reason);
    int RoundTripMs(int peer);
    /// <summary>Where someone connects from, without the port, or "".</summary>
    string AddressOf(int peer) => "";
}
