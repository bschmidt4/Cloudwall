using System.Diagnostics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Bots;

/// <summary>
/// Connects many simulated players. Scenario "spread" has each walk its own way,
/// "crowd" keeps everyone packed around the spawn point. "battle" takes a crowd to where nobody is safe, and has everyone
/// fight whoever is nearest with a bow, a spear, or a sword and shield. The server has to allow shortcuts for that.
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
        public readonly int Kind = seed % 3;
        /// <summary>The tick at which it arrived or died, after which it gets everything again.</summary>
        public int Since;
        public int Deaths, Wounds, Bites;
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
                var added = new Bot(new ClientSession(LiteNetTransport.Connect(host, port), $"Bot{bots.Count + 1}", null), bots.Count);
                added.Session.Died += (_, _) => (added.Since, added.Deaths) = (tick, added.Deaths + 1);
                added.Session.Hurt += (cause, _, _) => (added.Wounds, added.Bites) = (added.Wounds + 1, added.Bites + (cause >= DeathCause.Boar ? 1 : 0));
                bots.Add(added);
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
        if (scenario == "battle")
            Console.WriteLine($"[bots] FIGHT wounds={bots.Sum(b => b.Wounds)} by animals={bots.Sum(b => b.Bites)} deaths={bots.Sum(b => b.Deaths)}");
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
        if (!bot.WasJoined)
            (bot.Home, bot.Since) = (scenario == "crowd" ? s.Confirmed.Position : default, tick);
        bot.WasJoined = true;
        if (scenario == "battle")
        {
            Fight(bot, tick, now);
            return;
        }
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

    private static readonly string[][] Kits = [["bow", "arrow"], ["stone_spear"], ["stone_sword", "wooden_shield"]];
    /// <summary>Where they fight, as seen from where new players arrive: outside the peace there.</summary>
    private const float Away = 85f;

    private static void Fight(Bot bot, int tick, double now)
    {
        var s = bot.Session;
        int waited = tick - bot.Since;
        // Armed and brought there bit by bit, like people who come back.
        if (waited == 30)
            bot.Home = s.Confirmed.Position;
        if (waited == 40)
            foreach (string item in Kits[bot.Kind])
                s.GiveItem(s.Data.Find(item)!.Index, item == "arrow" ? 30 : 1);
        if (waited == 60 && bot.Kind == 2 && s.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == s.Data.Find("wooden_shield")!.Index) is >= 0 and var shield)
            s.Wear(shield);
        if (waited == 70)
        {
            float angle = bot.Random.NextSingle() * MathF.Tau, far = 15f * MathF.Sqrt(bot.Random.NextSingle());
            s.Teleport(bot.Home.X + Away + far * MathF.Cos(angle), bot.Home.Z + far * MathF.Sin(angle));
        }
        if (waited < 90)
        {
            s.Tick(0f, 0f, 0f, Buttons.None, now);
            return;
        }
        var me = s.Predicted.Position;
        double view = s.ViewTick(now);
        // Whoever is nearest, person or animal
        System.Numerics.Vector3 to = default;
        float nearest = float.MaxValue;
        foreach (var other in s.Entities.Values)
            if (other.Slumber == Slumber.Awake && other.Sample(view).Position - me is var way && way.Length() < nearest)
                (to, nearest) = (way, way.Length());
        foreach (var animal in s.Creatures.Values)
            if (animal.Frame == 0 && animal.Kind > CreatureKind.Fowl && animal.Trail.At(view) is var at && new System.Numerics.Vector3(at.X - me.X, 0f, at.Y - me.Z) is var way && way.Length() < nearest)
                (to, nearest) = (way, way.Length());
        if (nearest > 60f)
        {
            s.Tick(0f, 0f, 0f, Buttons.None, now);
            return;
        }
        float yaw = MathF.Atan2(-to.X, -to.Z);
        int turn = (tick + bot.Kind * 7 + (int)s.LocalId * 13) % 60;
        // Drawn for a second and let go, or a strike now and then with a guard in between. Every fourth one is heavy.
        bool heavy = (tick / 60 + s.LocalId) % 4 == 0;
        var buttons = bot.Kind == 0 ? turn < 34 ? Buttons.Attack : Buttons.None
            : turn < (heavy ? 26 : 1) || turn == 40 ? Buttons.Attack : turn is > 42 and < 55 ? Buttons.Guard : turn == 57 ? Buttons.Dodge : Buttons.None;
        float ahead = bot.Kind == 0 ? nearest < 8f ? -1f : 0f : nearest > 1.6f ? 1f : 0f;
        s.Tick(turn < 30 ? 0.4f : -0.4f, ahead, yaw, buttons, now, MathF.Atan2(to.Y, MathF.Max(1f, nearest)) + nearest * 0.006f);
    }
}
