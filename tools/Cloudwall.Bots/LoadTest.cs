using System.Diagnostics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Bots;

/// <summary>
/// Connects many simulated players. Scenario "spread" has each walk its own way,
/// "crowd" keeps everyone packed around the spawn point.
/// </summary>
internal static class LoadTest
{
    private sealed class Bot(ClientSession session, int seed)
    {
        public readonly ClientSession Session = session;
        public readonly Random Random = new(seed);
        public float Yaw;
        public int NextTurn;
        public bool WasJoined, Lost;
        /// <summary>A crowd stays around where it arrived.</summary>
        public System.Numerics.Vector3 Home;
    }

    public static int Run(Options o)
    {
        int count = o.Get("count", 200), seconds = o.Get("seconds", 60), port = o.Get("port", SimConfig.DefaultPort);
        string host = o.Get("host", "127.0.0.1"), scenario = o.Get("scenario", "crowd");
        var bots = new List<Bot>();
        var clock = Stopwatch.StartNew();
        double next = 0, end = double.MaxValue, nextReport = 10;
        long measuredFrom = 0, snapshotsFrom = 0;
        double measureStart = 0;
        int tick = 0;

        while (clock.Elapsed.TotalSeconds < end)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now < next)
            {
                Thread.Sleep(1);
                continue;
            }
            next += SimConfig.TickDelta;
            tick++;
            if (bots.Count < count)
            {
                bots.Add(new Bot(new ClientSession(LiteNetTransport.Connect(host, port), $"Bot{bots.Count + 1}", null), bots.Count));
                if (bots.Count == count)
                {
                    measureStart = now + 3;
                    end = now + 3 + seconds;
                }
            }
            if (measuredFrom == 0 && bots.Count == count && now >= measureStart)
            {
                measuredFrom = bots.Sum(b => b.Session.BytesReceived);
                snapshotsFrom = bots.Sum(b => b.Session.SnapshotsReceived);
            }
            foreach (var bot in bots)
                Drive(bot, scenario, tick, now);
            if (now > nextReport)
            {
                nextReport += 10;
                Console.WriteLine($"[bots] {now:0}s connected={bots.Count(b => b.Session.Joined)}/{count} lost={bots.Count(b => b.Lost)}");
            }
        }

        double span = clock.Elapsed.TotalSeconds - measureStart;
        int joined = bots.Count(b => b.Session.Joined), lost = bots.Count(b => b.Lost);
        double kbps = (bots.Sum(b => b.Session.BytesReceived) - measuredFrom) / 1024.0 / span / count;
        double rate = (bots.Sum(b => b.Session.SnapshotsReceived) - snapshotsFrom) / span / count;
        Console.WriteLine($"[bots] RESULT scenario={scenario} joined={joined}/{count} lost={lost} " +
                          $"down={kbps:0.0}KB/s/player snapshots={rate:0.0}/s visible={bots.Average(b => b.Session.Entities.Count):0} logs={bots.Average(b => b.Session.Objects.Count):0}");
        foreach (string? reason in bots.Select(b => b.Session.DisconnectReason).Where(r => r != null).Distinct())
            Console.WriteLine($"[bots] disconnect reason: {reason}");
        foreach (var bot in bots)
            bot.Session.Dispose();
        return joined == count && lost == 0 && kbps < 32 ? 0 : 1;
    }

    private static void Drive(Bot bot, string scenario, int tick, double now)
    {
        var s = bot.Session;
        s.Poll(now);
        if (!s.Joined)
        {
            bot.Lost |= bot.WasJoined;
            return;
        }
        if (!bot.WasJoined && scenario == "crowd")
            bot.Home = s.Confirmed.Position;
        bot.WasJoined = true;
        if (tick >= bot.NextTurn)
        {
            bot.NextTurn = tick + bot.Random.Next(30, 150);
            bot.Yaw = bot.Random.NextSingle() * MathF.Tau;
            var p = s.Confirmed.Position - bot.Home;
            float limit = scenario == "crowd" ? 15f : 900f;
            // Yaw 0 looks along -Z, so this turns back toward the middle.
            if (p.X * p.X + p.Z * p.Z > limit * limit)
                bot.Yaw = MathF.Atan2(p.X, p.Z);
        }
        var buttons = Buttons.None;
        if (scenario != "crowd" || bot.Random.Next(3) == 0) buttons |= Buttons.Sprint;
        if (bot.Random.Next(60) == 0) buttons |= Buttons.Jump;
        if (bot.Random.Next(45) == 0) buttons |= Buttons.Attack;
        s.Tick(0f, 1f, bot.Yaw, buttons, now);
    }
}
