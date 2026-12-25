using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Cloudwall.Bots;

/// <summary>
/// Sits between clients and the server, delaying and dropping real packets.
/// --latency is the added round trip in ms, --loss the percentage dropped in each direction.
/// </summary>
internal static class LagProxy
{
    public static int Run(Options o)
    {
        int listen = o.Get("listen", 7778), port = o.Get("port", 7777);
        double oneWayMs = o.Get("latency", 100) / 2.0;
        int jitterMs = o.Get("jitter", 10), loss = o.Get("loss", 2);
        var server = new IPEndPoint(IPAddress.Loopback, port);

        using var front = Open(listen);
        var routes = new ConcurrentDictionary<IPEndPoint, UdpClient>();
        var queue = new PriorityQueue<(UdpClient From, byte[] Data, IPEndPoint To), double>();
        var clock = Stopwatch.StartNew();
        var random = new Random(1);

        void Schedule(UdpClient from, byte[] data, IPEndPoint to)
        {
            lock (queue)
            {
                if (random.Next(100) < loss)
                    return;
                queue.Enqueue((from, data, to), clock.Elapsed.TotalMilliseconds + oneWayMs + random.NextDouble() * jitterMs);
            }
        }

        async Task Pump(UdpClient socket, Action<UdpReceiveResult> handle)
        {
            while (true)
            {
                try { handle(await socket.ReceiveAsync()); }
                catch (SocketException) { }
            }
        }

        _ = Pump(front, packet =>
        {
            var route = routes.GetOrAdd(packet.RemoteEndPoint, client =>
            {
                var back = Open(0);
                _ = Pump(back, reply => Schedule(front, reply.Buffer, client));
                return back;
            });
            Schedule(route, packet.Buffer, server);
        });

        Console.WriteLine($"[proxy] {listen} -> {port}, +{oneWayMs * 2:0} ms round trip, {jitterMs} ms jitter, {loss}% loss");
        while (true)
        {
            lock (queue)
                while (queue.TryPeek(out var item, out double due) && due <= clock.Elapsed.TotalMilliseconds)
                {
                    queue.Dequeue();
                    item.From.Send(item.Data, item.To);
                }
            Thread.Sleep(1);
        }
    }

    private static UdpClient Open(int port)
    {
        var client = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        if (OperatingSystem.IsWindows())
            client.Client.IOControl(-1744830452, [0, 0, 0, 0], null); // Ignore "port unreachable" replies.
        return client;
    }
}
