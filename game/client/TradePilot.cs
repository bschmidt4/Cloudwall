using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks traders. "merchant" sells, buys, takes on what can be done quickly, and is paid for it. After the server was killed and restarted
/// "debtor", who is the same person, still has the coins and one job, then attacks a trader, and loses the coins to the guard.
/// </summary>
public sealed class TradePilot(ClientSession session, string role, TradeView trade, Func<string> prompt) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private readonly HashSet<string> _taken = [];
    private readonly List<TradeResult> _dealt = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private bool _done;
    private double _tick;
    private DeathCause? _died;

    public string? Picture { get; private set; }
    private NVector3 Me => session.Predicted.Position;
    private int Coins => session.Pack.CountOf(session.Data.Trade!.Coin.Index);

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = $"trade-{name}";
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (_script == null)
        {
            session.Dealt += (result, _) => _dealt.Add(result);
            session.Died += (cause, _) => _died = cause;
            _script = (role == "merchant" ? Merchant() : Debtor()).GetEnumerator();
        }
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private float Toward(NVector3 at) => MathF.Atan2(Me.X - at.X, Me.Z - at.Z);

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, session.Predicted.Facing, Buttons.None);
    }

    /// <summary>Asks now and then, until it is so.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> so, string what, float seconds, Action? ask = null)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
        {
            if (i % 20 == 0)
                ask?.Invoke();
            yield return (Vector2.Zero, session.Predicted.Facing, Buttons.None);
        }
        Check(so(), $"waited in vain until {what} (at {Me}, {Coins} coins, {string.Join(" ", _dealt)})");
    }

    private RemoteCreature? The(CreatureKind kind) => session.Creatures.Values.Where(c => c.Kind == kind).MinBy(c => NVector3.Distance(There(c), Me));
    private NVector3 There(RemoteCreature c) => c.PositionAt(_tick, session.Terrain!);

    /// <summary>To a road where no new players arrive.</summary>
    private IEnumerable<(Vector2, float, Buttons)> ToRoad()
    {
        var (land, start) = (session.Terrain!.Land, session.Terrain.Land.Starts[0]);
        for (int r = 150; r < 500; r += 3)
            for (int i = 0; i < 180; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 180);
                (int x, int z) = ((int)(start.X + r * cos), (int)(start.Z + r * sin));
                if (!land.IsRoad(x, z) || !float.IsNaN(land.WaterAt(x, z, out _)))
                    continue;
                session.Teleport(x, z);
                foreach (var s in Wait(45)) yield return s;
                yield break;
            }
        Check(false, "no road");
    }

    /// <summary>Has a trader come, and walks up to them.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Meet()
    {
        session.Summon(CreatureKind.Trader);
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in Until(() => The(CreatureKind.Trader) is { } near && NVector3.Distance(There(near), Me) < 60f, "a trader comes", 5)) yield return s;
        if (The(CreatureKind.Trader) == null)
            yield break;
        float Left() => The(CreatureKind.Trader) is { } c ? NVector3.Distance(There(c), Me) : 0f;
        for (int i = 0; i < 30 * 30 && Left() > 2.2f; i++)
        {
            if (Left() < 7f)
                Shoot("party");
            yield return (new Vector2(0, 1), Toward(There(The(CreatureKind.Trader)!)), Buttons.None);
        }
        Check(Left() <= 2.2f, $"is still {Left():0.0} m from the trader");
        for (int i = 0; i < 10 && The(CreatureKind.Trader) is { } them; i++)
            yield return (Vector2.Zero, Toward(There(them)), Buttons.None);
    }

    private ShopView? Shop => session.Shops.Values.FirstOrDefault(s => s.Pose != null);

    /// <summary>Meets a trader, and has them put up their stand.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Talk()
    {
        foreach (var s in Meet()) yield return s;
        Check(prompt().Contains("E: trade"), $"the screen says \"{prompt()}\"");
        foreach (var s in Until(() => Shop != null, "they stop", 8, () => session.Talk(The(CreatureKind.Trader)?.Id ?? 0))) yield return s;
        foreach (var s in Until(() => Shop?.Phase == ShopPhase.Open, "the stand is ready", 80)) yield return s;
    }

    /// <summary>Goes far enough away that they pack up. Then another one can be fetched.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Leave()
    {
        foreach (var s in ToRoad()) yield return s;
        session.Teleport(Me.X + 45f, Me.Z);
        foreach (var s in Wait(45)) yield return s;
    }

    /// <summary>Lays something on the stand and agrees with the price.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Sell(string id, int count)
    {
        int before = Coins;
        foreach (var s in Until(() => Shop?.Offer != null, "it lies on the stand", 20, () => session.Offer(Shop!, SlotOf(id), count))) yield return s;
        foreach (var s in Until(() => Shop?.Offer is { Worth: > 0 }, "they name a price", 20)) yield return s;
        if (Shop is { Offer: { } offer } shop)
        {
            session.Accept(shop);
            foreach (var s in Until(() => Coins == before + offer.Worth, "they are paid for it", 5)) yield return s;
        }
    }

    /// <summary>Is paid for whatever is done.</summary>
    private IEnumerable<(Vector2, float, Buttons)> HandIn(Job job)
    {
        int before = Coins, index = session.Jobs.ToList().FindIndex(j => j.Kind == job.Kind && j.What == job.What);
        Check(index >= 0 && trade.CanBePaid(session.Jobs[index]), $"{job.What} doesn't count as done");
        if (index >= 0)
            session.HandIn(Shop!, index);
        foreach (var s in Until(() => Coins == before + job.Pay, $"they are paid {job.Pay} for {job.What}", 5)) yield return s;
    }

    private int SlotOf(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Id == id);

    private IEnumerable<(Vector2, float, Buttons)> Give(string id, int count)
    {
        var kind = session.Data.Find(id)!;
        int before = session.Pack.CountOf(kind.Index);
        for (int left = count; left > 0; left -= kind.Stack)
            session.GiveItem(kind.Index, Math.Min(left, kind.Stack));
        foreach (var s in Until(() => session.Pack.CountOf(kind.Index) >= before + count, $"they have {count} {id}", 5)) yield return s;
    }

    private IEnumerable<(Vector2, float, Buttons)> Merchant()
    {
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in ToRoad()) yield return s;
        foreach (var s in Give("fang", 10)) yield return s;
        foreach (var s in Talk()) yield return s;
        if (Shop is not { } first)
            yield break;
        _notes.Add($"{first.Notes.Count} jobs, purse {first.Purse}, next at {first.Next}");

        // Coins for something, then something for coins
        foreach (var s in Sell("fang", 10)) yield return s;
        int earned = Coins;
        foreach (var s in Until(() => Shop?.Lots.Any(l => l.Cost <= Coins) == true, "something lies there that they can pay for", 60)) yield return s;
        if (Shop!.Lots.Where(l => l.Cost <= Coins).Select(l => (ShopLot?)l).FirstOrDefault() is { } lot)
        {
            int had = session.Pack.CountOf(lot.Item.Item);
            session.Buy(Shop, lot);
            foreach (var s in Until(() => session.Pack.CountOf(lot.Item.Item) == had + lot.Item.Count && Coins == earned - lot.Cost, "they bought it", 5)) yield return s;
            _notes.Add($"sold for {earned}, {session.Data.Items[lot.Item.Item].Name} for {lot.Cost}");
        }
        // Whatever can be done without a fight
        foreach (var s in Give("arrow", 10)) yield return s;
        for (int i = 0; i < Shop!.Notes.Count && session.Jobs.Count < 2; i++)
            if (Shop.Notes[i] is { By: 0, Job.Kind: not JobKind.Hunt })
            {
                int had = session.Jobs.Count, arrows = session.Pack.CountOf(session.Data.Find("arrow")!.Index);
                session.Pin(Shop, i);
                foreach (var s in Until(() => session.Jobs.Count > had, "they took on a job", 5)) yield return s;
                Check(session.Pack.CountOf(session.Data.Find("arrow")!.Index) == arrows - 1, "that took no arrow");
            }
        var jobs = session.Jobs.ToList();
        _notes.Add(jobs.Count == 0 ? "NOTHING TO DO WITHOUT A FIGHT" : $"took on {string.Join(", ", jobs.Select(j => $"{j.Kind} {j.What}"))}");
        foreach (var s in Wait(5)) yield return s;
        Shoot("stand");
        foreach (var job in jobs.Where(j => j.Kind == JobKind.Bring))
        {
            foreach (var s in Give(job.What, job.Count)) yield return s;
            foreach (var s in HandIn(job)) yield return s;
        }
        if (jobs.FirstOrDefault(j => j.Kind == JobKind.Scout) is { } scout)
        {
            Check(trade.Reminder(0f).Contains(scout.What), $"no word of {scout.What}: \"{trade.Reminder(0f)}\"");
            Shoot("reminder");
            session.Teleport(scout.Place.X, scout.Place.Y);
            foreach (var s in Until(() => session.Jobs.Any(j => j.Kind == JobKind.Scout && j.Complete), $"they have seen {scout.What}", 5)) yield return s;
            // Any trader pays
            foreach (var s in ToRoad()) yield return s;
            foreach (var s in Talk()) yield return s;
            foreach (var s in HandIn(scout)) yield return s;
        }
        // One is left for after the restart.
        for (int tries = 0; tries < 6 && session.Jobs.Count == 0; tries++)
        {
            if (Shop is { } now && now.Notes.ToList().FindIndex(n => n.By == 0) is >= 0 and var free)
            {
                session.Pin(now, free);
                foreach (var s in Wait(30)) yield return s;
                continue;
            }
            foreach (var s in Leave()) yield return s;
            foreach (var s in ToRoad()) yield return s;
            foreach (var s in Talk()) yield return s;
        }
        Check(session.Jobs.Count > 0, "no job is left");
        foreach (var s in Wait(30)) yield return s;
        GD.Print($"[trade] LEFT {Coins},{Job.Save(session.Jobs)}");
    }

    private IEnumerable<(Vector2, float, Buttons)> Debtor()
    {
        var args = OS.GetCmdlineUserArgs().ToList();
        string left = args[args.IndexOf("--left") + 1];
        foreach (var s in Wait(45)) yield return s;
        string now = $"{Coins},{Job.Save(session.Jobs)}";
        Check(now == left, $"left with {left}, came back with {now}");
        foreach (var s in ToRoad()) yield return s;
        foreach (var s in Give("iron_sword", 1)) yield return s;
        foreach (var s in Give("coin", 20)) yield return s;
        session.Hold(SlotOf("iron_sword"));
        foreach (var s in Meet()) yield return s;
        int blows = 0;
        for (int i = 0; i < 40 * 30 && _died == null; i++)
        {
            if (The(CreatureKind.Guard) is { } guard && guard.Trail.LegAt(_tick).Stance == Stance.Readies)
                Shoot("guard");
            var foe = blows < 3 ? The(CreatureKind.Trader) : null;
            blows += i % 30 == 29 ? 1 : 0;
            // First at the trader, then waits for what comes of it.
            yield return (new Vector2(0, foe != null && NVector3.Distance(There(foe), Me) > 1.6f ? 1 : 0), foe != null ? Toward(There(foe)) : The(CreatureKind.Guard) is { } g ? Toward(There(g)) : 0f, i % 30 < 4 && foe != null ? Buttons.Attack : Buttons.None);
        }
        Check(_died == DeathCause.Guard, $"the guard did nothing ({_died})");
        foreach (var s in Until(() => Coins == 0, "the coins are gone", 5)) yield return s;
        Check(session.Jobs.Count > 0, "the job is gone as well");
        foreach (var s in Wait(120)) yield return s;
        foreach (var s in ToRoad()) yield return s;
        foreach (var s in Meet()) yield return s;
        _dealt.Clear();
        foreach (var s in Until(() => _dealt.Count > 0, "the trader answers", 5, () => session.Talk(The(CreatureKind.Trader)?.Id ?? 0))) yield return s;
        Check(Shop == null && _dealt.FirstOrDefault() is TradeResult.Grudge or TradeResult.Scared, $"traders still deal with them ({string.Join(" ", _dealt)})");
        _notes.Add($"afterwards: {_dealt.FirstOrDefault()}");
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick - SimConfig.InterpolationTicks;
        return _done;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[trade] {role} PROBLEM: {p}");
        GD.Print($"[trade] RESULT role={role} problems={_problems.Count} corrections={session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
