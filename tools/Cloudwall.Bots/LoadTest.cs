using System.Diagnostics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Bots;

/// <summary>
/// Connects many simulated players. Scenario "spread" has each walk its own way,
/// "crowd" keeps everyone packed around the spawn point. "battle" takes a crowd to where nobody is safe, and has everyone
/// fight whoever is nearest with a bow, a spear, or a sword and shield. With "--perfect 2", two of the archers never miss their aim. The server has to allow shortcuts for that.
/// "raid" takes them to the same place to break down the houses there with cannons, powder and axes, while some defend them with guns and staffs.
/// "voices" is a crowd in which everyone talks all the time. "island" sends the first 60 of a crowd to one cloud island, which needs shortcuts too.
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
        public readonly bool Visits = seed < 60;
        /// <summary>A crowd stays around where it arrived.</summary>
        public System.Numerics.Vector3 Home;
        public readonly int Kind = seed % 3;
        /// <summary>The tick at which it arrived or died, after which it gets everything again.</summary>
        public int Since;
        public int Deaths, Wounds, Bites, Heard;
        public float ToSay;
        /// <summary>By how much its aim is off now, in radians. A hand is never still. Null for one that aims perfectly, as if with a program that cheats.</summary>
        public float? Off = 0f;
        /// <summary>Whom such a program holds on to for as long as it can.</summary>
        public uint Prey;

        /// <summary>Which way it looks if it wants to look there. Call once per tick.</summary>
        public float Aims(float yaw) => Off == null ? yaw : yaw + (float)(Off = Off * 0.85f + (Random.NextSingle() - 0.5f) * 0.028f);
        /// <summary>What a raider attacks: the middle of a piece nearby.</summary>
        public System.Numerics.Vector3? Target;
    }

    public static int Run(Options o)
    {
        int count = o.Get("count", 200), seconds = o.Get("seconds", 60), port = o.Get("port", SimConfig.DefaultPort);
        string host = o.Get("host", "127.0.0.1"), scenario = o.Get("scenario", "crowd");
        var bots = new List<Bot>();
        // Only whoever has the map hears of what is built on it. The rest is fine without.
        var land = scenario == "raid" ? LandMap.Load($"game/world/{o.Get("map", "mainland")}.cwmap") : null;
        var clock = Stopwatch.StartNew();
        double next = 0, end = double.MaxValue, nextReport = 10;
        long measuredFrom = 0, snapshotsFrom = 0, heardFrom = 0;
        double measureStart = 0;
        int tick = 0, shots = 0, blasts = 0, spells = 0;
        var fallen = new HashSet<uint>();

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
                var added = new Bot(new ClientSession(LiteNetTransport.Connect(host, port), $"Bot{bots.Count + 1}", null, land) { Key = o.Key, Password = o.Get("password", "") }, bots.Count);
                // Each third one is an archer.
                if (bots.Count % 3 == 0 && bots.Count / 3 < o.Get("perfect", 0))
                    added.Off = null;
                added.Session.Died += (_, _) => (added.Since, added.Deaths) = (tick, added.Deaths + 1);
                added.Session.Hurt += (cause, _, _) => (added.Wounds, added.Bites) = (added.Wounds + 1, added.Bites + (cause >= DeathCause.Boar ? 1 : 0));
                added.Session.Heard += (_, _, _, _) => added.Heard++;
                added.Session.PieceStruck += (_, piece, worn, _) => { if (worn >= 0.999f) fallen.Add(piece); };
                if (bots.Count == 0)
                {
                    added.Session.Shot += (_, cannon) => shots += cannon ? 1 : 0;
                    added.Session.Blast += (_, _) => blasts++;
                    added.Session.SpellCast += (_, _, _, _, _) => spells++;
                }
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
                heardFrom = bots.Sum(b => (long)b.Heard);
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
        if (joined < count || lost > 0)
            Console.WriteLine("[bots] PROBLEM: not everyone is still connected");
        if (scenario == "raid")
        {
            Console.WriteLine($"[bots] RAID pieces broken={fallen.Count} cannon shots={shots} blasts={blasts} spells={spells} wounds={bots.Sum(b => b.Wounds)} deaths={bots.Sum(b => b.Deaths)}");
            if (fallen.Count < 50 || shots < 3 || blasts < 30 || spells < 50)
                Console.WriteLine("[bots] PROBLEM: that was not much of a raid");
        }
        if (scenario == "battle")
            Console.WriteLine($"[bots] FIGHT wounds={bots.Sum(b => b.Wounds)} by animals={bots.Sum(b => b.Bites)} deaths={bots.Sum(b => b.Deaths)}");
        if (scenario == "island")
        {
            int aboard = bots.Where(b => b.Session.Joined).GroupBy(b => b.Session.Confirmed.Frame).Where(g => g.Key != 0).Select(g => g.Count()).DefaultIfEmpty().Max();
            Console.WriteLine($"[bots] ISLAND aboard={aboard} deaths={bots.Sum(b => b.Deaths)}");
            // A few may have died there and be on their way back.
            if (aboard < 50)
                Console.WriteLine("[bots] PROBLEM: too few are on the island");
        }
        if (scenario == "ships")
        {
            var crews = bots.Where(b => b.Session.Joined && b.Session.Confirmed.Frame >= ShipFrame.FirstId).GroupBy(b => b.Session.Confirmed.Frame).ToList();
            Console.WriteLine($"[bots] SHIPS aboard={crews.Sum(c => c.Count())} on {crews.Count} ships deaths={bots.Sum(b => b.Deaths)}");
            if (crews.Sum(c => c.Count()) < 50 || crews.Count < 8)
                Console.WriteLine("[bots] PROBLEM: too few are on the ships");
        }
        if (scenario == "voices")
        {
            double voices = (bots.Sum(b => (long)b.Heard) - heardFrom) / span / count / VoiceRules.FramesPerSecond;
            Console.WriteLine($"[bots] VOICES each hears {voices:0.0} at once");
            if (voices < 5)
                Console.WriteLine("[bots] PROBLEM: too few voices get through");
        }
        foreach (string? reason in bots.Select(b => b.Session.DisconnectReason).Where(r => r != null).Distinct())
            Console.WriteLine($"[bots] disconnect reason: {reason}");
        foreach (var bot in bots)
            bot.Session.Dispose();
        return joined == count && lost == 0 && kbps < (scenario == "voices" ? 48 : 32) ? 0 : 1;
    }

    /// <summary>As much as real speech takes. The server never looks into it.</summary>
    private static readonly byte[] Speech = new byte[82];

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
            (bot.Home, bot.Since) = (scenario is "crowd" or "voices" or "island" or "ships" or "spread" ? s.Confirmed.Position : default, tick);
        bot.WasJoined = true;
        if (scenario == "battle")
        {
            Fight(bot, tick, now);
            return;
        }
        if (scenario == "raid")
        {
            Raid(bot, tick, now);
            return;
        }
        if (scenario == "island")
        {
            scenario = "crowd";
            if (bot.Visits && s.Confirmed.Frame != 0)
                bot.Home = default;
            // The one that stays the longest, so that all of them choose the same.
            else if (bot.Visits && (tick - bot.Since) % 60 == 40 && s.Frames.All.Where(f => f.LeavesAt > 0).OrderByDescending(f => f.LeavesAt).ThenBy(f => f.Id).FirstOrDefault() is { } island)
            {
                var middle = island.PositionAt(s.ServerTick(now));
                s.Teleport(middle.X + bot.Random.Next(-10, 11), middle.Z + bot.Random.Next(-10, 11));
            }
        }
        if (scenario == "ships")
        {
            scenario = "crowd";
            if (bot.Visits)
            {
                Sail(bot, tick, now);
                return;
            }
        }
        if (scenario == "voices")
        {
            for (bot.ToSay += (float)VoiceRules.FramesPerSecond / SimConfig.TickRate; bot.ToSay >= 1f; bot.ToSay--)
                s.Say(Loudness.Talk, Speech);
            scenario = "crowd";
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

    /// <summary>Gets aboard one of the ships and walks up and down there.</summary>
    private static void Sail(Bot bot, int tick, double now)
    {
        var s = bot.Session;
        double at = s.ServerTick(now);
        // Where there is room on both kinds
        var middle = new System.Numerics.Vector3(0f, 0f, 3.2f);
        if (s.Frames.Ships.FirstOrDefault(f => f.Id == s.Confirmed.Frame) is { } ship)
        {
            if (tick >= bot.NextTurn)
            {
                bot.NextTurn = tick + bot.Random.Next(5, 20);
                var off = middle + new System.Numerics.Vector3(bot.Random.NextSingle() - 0.5f, 0f, bot.Random.NextSingle() - 0.5f) - s.Confirmed.Position;
                bot.Yaw = MathF.Atan2(-off.X, -off.Z);
            }
            s.Tick(0f, 0.4f, ship.PlacedAt(at, s.Frames).FacingOut(bot.Yaw), Buttons.None, now);
            return;
        }
        var ships = s.Frames.Ships.OrderBy(f => f.Id).ToList();
        if ((tick - bot.Since) % 60 == 40 && ships.Count > 0)
        {
            var to = ships[(int)(s.LocalId % (uint)ships.Count)].PlacedAt(at, s.Frames).ToWorld(middle);
            s.Teleport(to.X, to.Z);
        }
        s.Tick(0f, 0f, 0f, Buttons.None, now);
    }

    private static readonly string[][] Kits = [["bow", "arrow"], ["stone_spear"], ["stone_sword", "wooden_shield"]];
    /// <summary>Where they fight, as seen from where new players arrive: outside the peace there.</summary>
    private const float Away = 85f;

    // One in ten has a cannon, two set charges, three have axes, and four defend with guns and staffs.
    private static readonly string[][] Raiders =
    [
        ["fire_powder:40", "cannonball:5"], ["powder_charge:5"], ["powder_charge:5"], ["stone_axe"], ["stone_axe"], ["stone_axe"], ["loaded_matchlock", "fire_powder:20", "stone_shot:20"],
        ["staff_fire"], ["staff_wind"], ["staff_ward"],
    ];

    private static void Raid(Bot bot, int tick, double now)
    {
        var s = bot.Session;
        int waited = tick - bot.Since, role = (int)(s.LocalId % (uint)Raiders.Length);
        if (waited == 30)
            bot.Home = s.Confirmed.Position;
        // More powder and balls come from time to time.
        if (waited >= 40 && (waited - 40) % 900 == 0)
            foreach (string item in Raiders[role])
                if (waited == 40 || item.Contains(':'))
                    s.GiveItem(s.Data.Find(item.Split(':')[0])!.Index, item.Split(':') is [_, var n] ? int.Parse(n) : 1);
        if (waited == 70)
        {
            float angle = bot.Random.NextSingle() * MathF.Tau, far = 25f * MathF.Sqrt(bot.Random.NextSingle());
            s.Teleport(bot.Home.X + Away + far * MathF.Cos(angle), bot.Home.Z + far * MathF.Sin(angle));
        }
        if (waited < 90)
        {
            s.Tick(0f, 0f, 0f, Buttons.None, now);
            return;
        }
        var me = s.Predicted.Position;
        if ((tick + (int)s.LocalId) % 20 == 0)
            bot.Target = s.Builds?.PiecesNear(me, 14f).Where(p => p.Piece.Shape is not (PieceShape.Foundation or PieceShape.Chest) && p.Building.MiddleOf(p.Piece.Shape, p.Piece.At).Y < me.Y + 2.5f).OrderBy(p => p.Distance)
                .Select(p => (System.Numerics.Vector3?)p.Building.MiddleOf(p.Piece.Shape, p.Piece.At)).FirstOrDefault();
        if (role >= 6)
        {
            Defend(bot, role, tick, now);
            return;
        }
        if (bot.Target is not { } target)
        {
            // Back to the middle, where there are more houses.
            var back = bot.Home + new System.Numerics.Vector3(Away, 0f, 0f) - me;
            s.Tick(0f, 1f, MathF.Atan2(-back.X, -back.Z), Buttons.None, now);
            return;
        }
        var to = target - me;
        float yaw = MathF.Atan2(-to.X, -to.Z), away = new System.Numerics.Vector2(to.X, to.Z).Length();
        if (role == 0)
        {
            // A cannon appears in front of them, and points to where they look.
            if (Nearest(s, me) is { } cannon)
            {
                if (waited % 30 == 0)
                    s.UseCannon(cannon.Id, fires: cannon.Cargo.Length > 0, yaw, 0f);
            }
            else if (waited % 150 == 100)
                s.MakeCart(ObjectKind.Cannon);
            s.Tick(0f, 0f, yaw, Buttons.None, now);
            return;
        }
        if (role < 3 && away < 3.5f && (tick + (int)s.LocalId * 7) % 120 == 0 && s.Pack.Slots.ToList().FindIndex(i => !i.Empty && i.Item == s.Data.Find("powder_charge")!.Index) is >= 0 and var charge)
            s.SetCharge(charge, me + new System.Numerics.Vector3(-MathF.Sin(yaw), 0.5f, -MathF.Cos(yaw)));
        s.Tick(0f, away > 1.4f ? 1f : 0f, yaw, role >= 3 && (tick + (int)s.LocalId * 7) % 16 < 2 ? Buttons.Attack : Buttons.None, now, MathF.Atan2(to.Y - 1.6f, MathF.Max(1f, away)));
    }

    private static RemoteObject? Nearest(ClientSession s, System.Numerics.Vector3 me) => s.Objects.Values
        .Where(o => o.Kind == ObjectKind.Cannon && System.Numerics.Vector3.Distance(o.Sample(double.MaxValue).Position, me) < 4f)
        .MinBy(o => System.Numerics.Vector3.Distance(o.Sample(double.MaxValue).Position, me));

    /// <summary>Shoots or uses a staff at whoever is nearest, whenever that is possible.</summary>
    private static void Defend(Bot bot, int role, int tick, double now)
    {
        var s = bot.Session;
        var me = s.Predicted.Position;
        System.Numerics.Vector3 to = new(0f, 0f, -30f);
        double view = s.ViewTick(now);
        foreach (var other in s.Entities.Values)
            if (other.Slumber == Slumber.Awake && other.Sample(view).Position - me is var way && way.Length() < to.Length())
                to = way;
        int turn = (tick + (int)s.LocalId * 13) % 300;
        if (role == 6 && turn == 60 && s.InHand?.Loads != null)
            s.LoadGun();
        // Someone who loads stands still.
        bool still = role == 6 && turn is >= 55 and < 250;
        s.Tick(still ? 0f : turn % 60 < 30 ? 0.4f : -0.4f, !still && to.Length() > 8f ? 1f : 0f, bot.Aims(MathF.Atan2(-to.X, -to.Z)),
            role == 6 ? turn is > 250 and < 285 ? Buttons.Attack : Buttons.None : turn % 100 < 2 ? Buttons.Attack : Buttons.None, now,
            MathF.Atan2(to.Y, MathF.Max(1f, to.Length())));
    }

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
            float angle = bot.Random.NextSingle() * MathF.Tau, far = bot.Off == null ? 24f : 15f * MathF.Sqrt(bot.Random.NextSingle());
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
        if (bot.Off == null)
        {
            System.Numerics.Vector3 To(uint id) => s.Entities.GetValueOrDefault(id) is { Slumber: Slumber.Awake } them ? them.Sample(view).Position - me : default;
            if (To(bot.Prey).Length() is < 7f or > 50f)
                bot.Prey = s.Entities.Keys.Where(id => To(id).Length() is > 9f and < 40f).OrderBy(id => To(id).Length()).FirstOrDefault();
            if (bot.Prey != 0)
                (to, nearest) = (To(bot.Prey), To(bot.Prey).Length());
        }
        if (nearest > 60f)
        {
            s.Tick(0f, 0f, 0f, Buttons.None, now);
            return;
        }
        float yaw = bot.Aims(MathF.Atan2(-to.X, -to.Z));
        int turn = (tick + bot.Kind * 7 + (int)s.LocalId * 13) % 60;
        // Drawn for a second and let go, or a strike now and then with a guard in between. Every fourth one comes from above.
        bool heavy = (tick / 60 + s.LocalId) % 4 == 0;
        var buttons = bot.Kind == 0 ? turn < 34 ? Buttons.Attack : Buttons.None
            : turn == 0 ? heavy ? Buttons.Overhead : Buttons.Attack : turn is > 42 and < 55 ? Buttons.Guard : turn == 57 ? Buttons.Dodge : Buttons.None;
        // Standing still, it is off by nothing at all.
        float ahead = bot.Off == null ? 0f : bot.Kind == 0 ? nearest < 8f ? -1f : 0f : nearest > 1.6f ? 1f : 0f;
        // Archers run from side to side, two seconds each way.
        float aside = bot.Off == null ? 0f : bot.Kind == 0 ? (tick / 60 + s.LocalId) % 2 == 0 ? 0.9f : -0.9f : turn < 30 ? 0.4f : -0.4f;
        s.Tick(aside, ahead, yaw, buttons, now, MathF.Atan2(to.Y, MathF.Max(1f, nearest)) + nearest * 0.006f);
    }
}
