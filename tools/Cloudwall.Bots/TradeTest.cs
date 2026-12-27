using System.Diagnostics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;

namespace Cloudwall.Bots;

/// <summary>
/// Players who never stop dropping things and picking up each other's. The server gets killed while they
/// do, and "count" then checks the saved world for lost or copied items.
/// </summary>
internal static class TradeTest
{
    /// <summary>What each player starts with, if "--give 1" is used.</summary>
    private static readonly (string Item, int Count)[] Goods = [("stone", 10), ("branch", 14), ("plank", 3), ("stone_axe", 1)];

    public static int Run(Options o)
    {
        int count = o.Get("count", 20), seconds = o.Get("seconds", 20), port = o.Get("port", SimConfig.DefaultPort);
        bool give = o.Get("give", 0) == 1;
        var random = new Random(o.Get("seed", 1));
        var clock = Stopwatch.StartNew();
        var bots = new List<ClientSession>();
        var given = new HashSet<ClientSession>();
        int drops = 0, picks = 0, moves = 0;
        bool ready = false;
        double next = 0;
        while (clock.Elapsed.TotalSeconds < seconds && bots.All(b => b.DisconnectReason == null))
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now < next)
            {
                Thread.Sleep(1);
                continue;
            }
            next += SimConfig.TickDelta;
            // One at a time. On a busy computer, connecting all of them first takes longer than a server waits for a greeting.
            if (bots.Count < count)
                bots.Add(new ClientSession(LiteNetTransport.Connect("127.0.0.1", port), $"Trader{bots.Count + 1}", null) { Key = o.Key });
            // Counting only means something once everyone has what they were given.
            if (give && !ready && bots.Count == count && bots.All(b => b.Joined && Goods.All(g => b.Pack.CountOf(b.Data.Find(g.Item)!.Index) == g.Count)))
            {
                ready = true;
                Console.WriteLine($"[trade] everyone has their goods after {now:0.0} s");
            }
            foreach (var bot in bots)
            {
                bot.Poll(now);
                if (!bot.Joined)
                    continue;
                bot.Tick(0f, 0f, random.NextSingle() * MathF.Tau, Buttons.None, now);
                if (give && given.Add(bot))
                    foreach (var (item, n) in Goods)
                        bot.GiveItem(bot.Data.Find(item)!.Index, n);
                if ((give && !ready) || random.Next(3) != 0)
                    continue;
                var full = Enumerable.Range(0, bot.Pack.Slots.Count).Where(i => !bot.Pack.Slots[i].Empty).ToList();
                var near = bot.Objects.Values.Where(x => x.Kind == ObjectKind.Drop).ToList();
                switch (random.Next(4))
                {
                    case 0 when full.Count > 0:
                        bot.DropItem(full[random.Next(full.Count)], random.Next(1, 8));
                        drops++;
                        break;
                    case 1 or 2 when near.Count > 0:
                        bot.PickUp(near[random.Next(near.Count)].Id);
                        picks++;
                        break;
                    case 3 when full.Count > 0:
                        bot.MoveItem(full[random.Next(full.Count)], random.Next(bot.Pack.Slots.Count), random.Next(1, 8));
                        moves++;
                        break;
                }
            }
        }
        Console.WriteLine($"[trade] {count} players: {drops} drops, {picks} pick-ups, {moves} moves, on the ground at the end: {bots.Max(b => b.Objects.Count)}, {bots.Count(b => b.Joined)} still connected, ended by: {bots.Select(b => b.DisconnectReason).FirstOrDefault(r => r != null) ?? "time"}");
        foreach (var bot in bots)
            bot.Dispose();
        return 0;
    }

    public static int Count(Options o)
    {
        int players = o.Get("players", 20);
        using var store = new SqliteWorldStore(o.Get("world", ""));
        var world = store.Load();
        // Nobody trades what lies in the ruins of islands.
        var found = world.Players.SelectMany(p => p.Pack).Concat(world.Objects.Where(x => x.Form.Kind != ObjectKind.Cache).SelectMany(x => x.Contents))
            .GroupBy(s => s.Item).ToDictionary(g => g.Key, g => g.Sum(s => s.Count));
        bool right = Goods.All(g => found.GetValueOrDefault(g.Item) == g.Count * players) && found.Count == Goods.Length;
        Console.WriteLine($"[count] {(right ? "right" : "WRONG")}: {string.Join(", ", Goods.Select(g => $"{found.GetValueOrDefault(g.Item)} of {g.Count * players} {g.Item}"))}, " +
                          $"in {world.Players.Count} packs and {world.Objects.Count} piles");
        return right ? 0 : 1;
    }
}
