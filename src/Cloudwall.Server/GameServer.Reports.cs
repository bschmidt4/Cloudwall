using System.Diagnostics;
using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What admins should look at: reports of players, what the server itself finds suspicious, and what people lost.</summary>
public sealed partial class GameServer
{
    private const int MostReports = 200, ShownReports = 50, MostLosses = 1000, ShownLosses = 100, MostIncidents = 600, ToldIncidents = 12;
    private const uint ReportEveryTicks = 15 * SimConfig.TickRate, SuspectEveryTicks = 30 * 60 * SimConfig.TickRate, HurtMattersTicks = 30 * 60 * SimConfig.TickRate;
    /// <summary>In seconds.</summary>
    private const long IncidentsMatter = 20 * 60, KeepLosses = 14 * 86400;
    /// <summary>How near and far someone has to be to say anything about how others aim at them.</summary>
    private const float AimNearest = 6f, AimFurthest = 100f, FarShot = 25f, MovesAbout = 2f;
    private static readonly float InSightCos = MathF.Cos(6f * MathF.PI / 180f);

    /// <summary>Something that people did to each other. The same several times in a row is counted.</summary>
    private sealed class Incident(long at, string who, string whom, string did)
    {
        public long At = at;
        public int Times = 1;
        public readonly string Who = who, Whom = whom, Did = did;
    }

    private readonly List<SavedReport> _reports = [];
    private readonly List<SavedLoss> _losses = [];
    private readonly HashSet<uint> _unsavedLosses = [];
    /// <summary>What losses lie in, so that not every pile has to be looked for in all of them.</summary>
    private readonly HashSet<uint> _bags = [];
    private readonly LinkedList<Incident> _incidents = [];
    private readonly Dictionary<(string Key, string Why), uint> _suspected = [];
    private bool _reportsChanged;
    /// <summary>How many ticks there should have been, and what that was last worked out from.</summary>
    private double _pace, _paceReal;
    private uint _paceTick;
    private readonly long _started = Stopwatch.GetTimestamp();
    private uint _nextReport = 1, _nextLoss = 1;

    /// <summary>Raised with whatever is new for admins to look at.</summary>
    public event Action<string>? Reported;

    private void LoadReports(WorldChanges? saved)
    {
        _reports.AddRange(saved?.Reports ?? []);
        // What was gone by then leaves its number to something else.
        foreach (var loss in saved?.Losses ?? [])
        {
            uint[] left = [.. loss.Bags.Where(b => Objects?.ContentsOf(b) != null)];
            _losses.Add(loss with { Bags = left });
            if (left.Length < loss.Bags.Length)
                _unsavedLosses.Add(loss.Id);
        }
        _bags.UnionWith(_losses.SelectMany(l => l.Bags));
        _nextReport = _reports.Select(r => r.Id).DefaultIfEmpty().Max() + 1;
        _nextLoss = _losses.Select(l => l.Id).DefaultIfEmpty().Max() + 1;
    }

    private void SaveReports(WorldChanges changes)
    {
        if (_reportsChanged)
            changes.Reports = [.. _reports];
        _reportsChanged = false;
        foreach (var loss in _losses)
            if (_unsavedLosses.Contains(loss.Id))
                changes.Losses.Add(loss);
        _unsavedLosses.Clear();
        // Written with every loss, so that they don't pile up for good.
        changes.LossesFrom = _losses.Count > 0 ? _losses[0].Id : 0;
    }

    private string NameOfKey(string key) => _book.Find(key)?.Name ?? _byPeer.Values.FirstOrDefault(o => o.Key == key)?.Name ?? key;

    // --- What happened --------------------------------------------------------------------------

    /// <summary>Remembers what someone did to someone, for reports about either of them.</summary>
    private void Happened(ServerPlayer who, ServerPlayer whom, string did)
    {
        long now = Clock();
        for (var node = _incidents.Last; node != null && now - node.Value.At < 60; node = node.Previous)
            if (node.Value.Who == who.Key && node.Value.Whom == whom.Key && node.Value.Did == did)
            {
                // Moved to the end, as they are in order.
                node.Value.Times++;
                node.Value.At = now;
                _incidents.Remove(node);
                _incidents.AddLast(node);
                return;
            }
        _incidents.AddLast(new Incident(now, who.Key, whom.Key, did));
        if (_incidents.Count > MostIncidents)
            _incidents.RemoveFirst();
    }

    private string WhatHappened(string one, string other)
    {
        long now = Clock();
        return string.Join('\n', _incidents.Where(h => now - h.At < IncidentsMatter && (h.Who == one || h.Whom == one || other != "" && (h.Who == other || h.Whom == other))).TakeLast(ToldIncidents)
            .Select(h => $"{(now - h.At) / 60} min before: {NameOfKey(h.Who)} {h.Did} {NameOfKey(h.Whom)}{(h.Times > 1 ? $" {h.Times} times" : "")}"));
    }

    // --- Reports --------------------------------------------------------------------------------

    private bool OnTell(ServerPlayer p, ref PacketReader r)
    {
        var kind = (TellKind)r.Byte();
        if (kind == TellKind.Report)
            return OnReport(p, ref r);
        if (kind == TellKind.Problem)
            return OnProblem(p, ref r);
        if (kind == TellKind.Picture)
            return OnPicture(p, ref r);
        if (kind == TellKind.CallBird)
            return r.Complete && OnCallBird(p);
        bool on = kind == TellKind.God && r.Bool();
        if (!r.Complete || !_options.AllowShortcuts || kind > TellKind.CallPirates)
            return false;
        if (kind == TellKind.God)
            SetGod(p, on);
        else if (kind == TellKind.CallShip)
            CallShip(p);
        else
            CallPirates(p);
        return true;
    }

    private bool OnReport(ServerPlayer p, ref PacketReader r)
    {
        var on = (ReportOn)r.Byte();
        uint id = r.VarUInt();
        string name = r.String(SimConfig.MaxNameLength * 4);
        var kind = (ReportKind)r.Byte();
        string note = r.String(SeenReport.MaxNote * 4);
        if (!r.Complete || !Enum.IsDefined(on) || kind >= ReportKind.Suspicion)
            return false;
        Tell(p, Report(p, on, id, name, kind, Clean(note, SeenReport.MaxNote)));
        return true;
    }

    private void Tell(ServerPlayer p, string text)
    {
        _writer.Begin(MessageType.Notice).String(text);
        Send(p.Peer, Delivery.Reliable);
    }

    private string Report(ServerPlayer p, ReportOn on, uint id, string name, ReportKind kind, string note)
    {
        if (CurrentTick < p.NextReport)
            return "Wait a moment before you report anyone again.";
        // Or one could find out quickly who plays here.
        p.NextReport = CurrentTick + 2 * SimConfig.TickRate;
        string? about = on switch
        {
            ReportOn.Someone => p.Visible.ContainsKey(id) && TryPerson(id, out var them) ? them.Key : null,
            ReportOn.WhoeverHurtMe => p.HurtBy is { } by && CurrentTick - by.Tick < HurtMattersTicks ? by.Key : null,
            _ => PlayerRecord.KeyOf(name.Trim()) is { Length: > 0 } key && (_book.Find(key) != null || _byPeer.Values.Any(o => o.Key == key)) ? key : null,
        };
        if (about is null or "")
            return on switch
            {
                ReportOn.Someone => "They are too far away by now.",
                ReportOn.WhoeverHurtMe => "Nobody has hurt you lately.",
                _ => "Nobody has played with that name.",
            };
        if (about == p.Key)
            return "That is you.";
        p.NextReport = CurrentTick + ReportEveryTicks;
        // Nobody can fill the list alone. The latest says the most.
        if (_reports.FindIndex(r => r.By == p.Name && PlayerRecord.KeyOf(r.About) == about && r.Kind == kind) is >= 0 and var before)
            _reports.RemoveAt(before);
        else if (_reports.Count(r => r.By == p.Name) >= MostReports / 10)
            return "The admins have to look at your other reports first.";
        Add(p.Name, about, kind, note, p.Key, p.World);
        return "Thank you. The admins will look at it.";
    }

    /// <param name="or">The place if nobody knows where the one it is about is.</param>
    private void Add(string by, string about, ReportKind kind, string note, string byKey, Vector3 or)
    {
        string name = NameOfKey(about);
        var at = _byPeer.Values.FirstOrDefault(o => o.Key == about)?.World ?? SleeperOf(about)?.World ?? or;
        // Suspicions go first, as people took the trouble to write the others.
        if (_reports.Count >= MostReports)
            _reports.RemoveAt(Math.Max(0, _reports.FindIndex(r => r.Kind == ReportKind.Suspicion)));
        _reports.Add(new SavedReport(_nextReport++, Clock(), by, name, kind, note, at, WhatHappened(about, byKey)));
        _reportsChanged = true;
        string what = by == "" ? $"{name} looks suspicious. {note}" : $"{by} reported {name} ({kind.ToString().ToLowerInvariant()}){(note == "" ? "" : $": {note}")}";
        Reported?.Invoke(what);
        foreach (var o in _byPeer.Values)
            // Nobody hears who reported them.
            if (IsAdmin(o) && o.Key != byKey && o.Key != about)
                Tell(o, by == "" ? $"The server suspects {name}." : $"{by} reported {name}.");
    }

    /// <summary>The server found something odd about someone. Nothing happens to them.</summary>
    /// <param name="why">What kind of thing. Each is reported only once in a while.</param>
    private void Suspect(ServerPlayer p, string why, string note)
    {
        if (_suspected.TryGetValue((p.Key, why), out uint until) && CurrentTick < until)
            return;
        _suspected[(p.Key, why)] = CurrentTick + SuspectEveryTicks;
        Add("", p.Key, ReportKind.Suspicion, note, "", p.World);
    }

    private string? Settle(ServerPlayer p, uint id)
    {
        if (_reports.Find(r => r.Id == id) is not { } report)
            return "Someone else has settled that already.";
        _reports.Remove(report);
        _reportsChanged = true;
        Note(p, $"settled {(report.By == "" ? "a suspicion" : $"the report of {report.By}")} about {report.About}" + (report.Note == "" ? "" : $": {report.Note}"));
        return null;
    }

    private List<SeenReport> SeenReports(long now) =>
        [.. Enumerable.Reverse(_reports).Take(ShownReports).Select(r => new SeenReport(r.Id, (uint)Math.Clamp(now - r.At, 0, uint.MaxValue), r.By, r.About, r.Kind, r.Note, r.Place, r.Happened))];

    // --- Suspicion ------------------------------------------------------------------------------

    /// <summary>Checks how someone aims with what they are about to do. Call for each input.</summary>
    private void WatchAim(ServerPlayer p, in PlayerInput input)
    {
        if (WeaponOf(p) == null && p.Pack.KindIn(p.Hand)?.Bow == null)
        {
            p.Suspicion.LoseSight();
            return;
        }
        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        var forward = new Vector2(-sin, -cos);
        double view = SeenBy(p);
        // Finding someone takes longer than following them.
        if (p.Suspicion.Target != 0 && (!TryPerson(p.Suspicion.Target, out var known) || !InSight(p, known, forward)))
            p.Suspicion.LoseSight();
        if (p.Suspicion.Target == 0 && (CurrentTick + p.Id) % 6 != 0)
            return;
        ServerPlayer? them = null;
        if (p.Suspicion.Target != 0)
            TryPerson(p.Suspicion.Target, out them);
        else
        {
            float best = InSightCos;
            foreach (uint id in p.Visible.Keys)
                if (TryPerson(id, out var other) && !other.Asleep && Ahead(p, other, forward) is var ahead && ahead > best)
                    (best, them) = (ahead, other);
        }
        if (them == null || !them.TryRewind(view, out ushort frame, out var then))
            return;
        Placed on = Frames.At(p.State.Frame, CurrentTick);
        Vector3 to = Frames.At(frame, view).ToWorld(then) - Frames.At(p.State.Frame, view).ToWorld(p.State.Position);
        float bearing = MathF.Atan2(-to.X, -to.Z);
        if (p.Suspicion.Follow(them.Id, MathF.IEEERemainder(input.YawRadians - bearing, MathF.Tau), bearing, on.FacingIn(bearing), CurrentTick) is { } odd)
            Suspect(p, "aim", odd);
    }

    /// <summary>How straight someone looks at someone, as the cosine of the angle between, or -1 if they are too near or far to tell.</summary>
    private static float Ahead(ServerPlayer p, ServerPlayer them, Vector2 forward)
    {
        var to = new Vector2(them.World.X - p.World.X, them.World.Z - p.World.Z);
        float far = to.LengthSquared();
        return far is < AimNearest * AimNearest or > AimFurthest * AimFurthest ? -1f : Vector2.Dot(to, forward) / MathF.Sqrt(far);
    }

    private static bool InSight(ServerPlayer p, ServerPlayer them, Vector2 forward) => !them.Asleep && Ahead(p, them, forward) > InSightCos;

    /// <summary>Whether a shot goes about where someone far away moves, so that it says something whether it hits.</summary>
    private bool IsHardShot(ServerPlayer p, in PlayerInput input)
    {
        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        var forward = new Vector2(-sin, -cos);
        // Far enough to the side for whoever aims ahead of them
        foreach (uint id in p.Visible.Keys)
            if (TryPerson(id, out var them) && !them.Asleep && Ahead(p, them, forward) > 0.97f && IsHard(them, p.World))
                return true;
        return false;
    }

    private static bool IsHard(ServerPlayer them, Vector3 from) =>
        !them.Asleep && Vector3.Distance(them.World, from) > FarShot && new Vector2(them.State.Velocity.X, them.State.Velocity.Z).Length() > MovesAbout;

    /// <summary>Checks whether games run too fast. Call now and then.</summary>
    private void WatchPace()
    {
        // A server that falls behind has fewer ticks than there were, which is not the fault of anyone who plays.
        double real = Stopwatch.GetElapsedTime(_started).TotalSeconds * SimConfig.TickRate;
        _pace += Math.Max(CurrentTick - _paceTick, real - _paceReal);
        (_paceTick, _paceReal) = (CurrentTick, real);
        foreach (var p in _players.Values)
            if (p.Suspicion.Pace(p.ViewSequence, _pace) is { } odd)
                Suspect(p, "pace", odd);
    }

    // --- What people lost -----------------------------------------------------------------------

    private static string HowOf(DeathCause cause, ServerPlayer p, ServerPlayer? by) => by != null && by != p ? $"killed by {by.Name}" : cause switch
    {
        DeathCause.Void => "fell into the void",
        DeathCause.Lost => "gone with an island",
        DeathCause.Drowned => "drowned",
        DeathCause.Fell => "fell too far",
        _ => $"died: {cause.ToString().ToLowerInvariant()}",
    };

    private void NoteLoss(ServerPlayer p, string how, ItemStack[] items, uint[] bags)
    {
        if (items.Length == 0)
            return;
        var loss = new SavedLoss(_nextLoss++, Clock(), p.Name, how, p.World, SavedStack.From(items, _options.Data), bags, false);
        _losses.Add(loss);
        _bags.UnionWith(bags);
        _unsavedLosses.Add(loss.Id);
        while (_losses.Count > MostLosses || Clock() - _losses[0].At > KeepLosses && _losses.Count > 1)
        {
            _unsavedLosses.Remove(_losses[0].Id);
            _losses.RemoveAt(0);
        }
    }

    /// <summary>What someone lost lies in something else now.</summary>
    private void OnBecame(uint old, uint next)
    {
        if (!_bags.Remove(old))
            return;
        for (int i = 0; i < _losses.Count; i++)
            if (_losses[i].Bags.Contains(old))
            {
                // Two piles may have become one.
                _losses[i] = _losses[i] with { Bags = [.. _losses[i].Bags.Select(b => b == old ? next : b).Where(b => b != 0).Distinct()] };
                _unsavedLosses.Add(_losses[i].Id);
            }
        if (next != 0)
            _bags.Add(next);
    }

    /// <summary>Someone takes something out of what may be their own bag. What they got themselves is not given to them again.</summary>
    private void NoteTakenBack(ServerPlayer p, uint bag, in ItemStack stack, int count)
    {
        if (!_bags.Contains(bag))
            return;
        for (int i = 0; i < _losses.Count && count > 0; i++)
        {
            var loss = _losses[i];
            if (!loss.Bags.Contains(bag) || loss.Given || PlayerRecord.KeyOf(loss.Name) != p.Key)
                continue;
            var left = new List<SavedStack>();
            foreach (var item in loss.Items)
            {
                int some = count > 0 && _options.Data.Find(item.Item) != null && item.ToStack(_options.Data).Same(stack) ? Math.Min(count, item.Count) : 0;
                count -= some;
                if (item.Count > some)
                    left.Add(item with { Count = item.Count - some });
            }
            _losses[i] = left.Count > 0 ? loss with { Items = [.. left] } : loss with { Given = true };
            _unsavedLosses.Add(loss.Id);
        }
    }

    /// <summary>Gives someone back what they lost, once. What still lies there is taken away, or there would be two of it.</summary>
    private string? GiveBack(ServerPlayer p, uint id)
    {
        int at = _losses.FindIndex(l => l.Id == id);
        if (at < 0)
            return "That is too long ago.";
        var loss = _losses[at];
        if (loss.Given)
            return $"{loss.Name} has it back already.";
        if (_players.Values.FirstOrDefault(o => o.Key == PlayerRecord.KeyOf(loss.Name)) is not { } them)
            return $"{loss.Name} is not here.";
        // What they can't carry has to land somewhere.
        if (them.State.Down > 0 || !them.State.Grounded || Objects == null)
            return $"{them.Name} can't take anything now. They have to stand on the ground.";
        // Items that the game no longer has are gone for good.
        var items = loss.Items.Where(s => _options.Data.Find(s.Item) != null).Select(s => s.ToStack(_options.Data)).ToList();
        _losses[at] = loss with { Given = true };
        _unsavedLosses.Add(id);
        int[] owed = [.. items.Select(item => (int)item.Count)];
        foreach (uint bag in loss.Bags)
        {
            if (Objects.ContentsOf(bag) is not { } lies)
                continue;
            var left = lies.ToList();
            for (int k = 0; k < items.Count; k++)
                for (int i = 0; i < left.Count && owed[k] > 0; i++)
                    if (left[i].Same(items[k]))
                    {
                        int some = Math.Min(owed[k], left[i].Count);
                        owed[k] -= some;
                        left[i] = left[i] with { Count = (ushort)(left[i].Count - some) };
                    }
            // Food may have been roasted since by a fire beside it.
            if (left is [{ Count: > 0 } other] && items.FindIndex(item => _options.Data.KindOf(item).Edible && item.Item != other.Item) is >= 0 and var raw && _options.Data.KindOf(other).Edible && !items.Exists(item => item.Same(other)) && loss.Bags.Length <= items.Count && owed[raw] > 0)
            {
                int some = Math.Min(owed[raw], other.Count);
                owed[raw] -= some;
                left[0] = other with { Count = (ushort)(other.Count - some) };
            }
            left.RemoveAll(s => s.Count == 0);
            Objects.SetContents(bag, [.. left]);
        }
        var over = new List<ItemStack>();
        foreach (var item in items)
            if (item.Count - them.Pack.Add(item) is > 0 and var more)
                over.Add(item with { Count = (ushort)more });
        if (over.Count > 0)
            Leave(them.State.Frame, them.World + new Vector3(0f, 0.9f, 0f), [.. over], default);
        PackChanged(them);
        Tell(them, "An admin gave you back what you lost." + (over.Count > 0 ? " What you can't carry lies at your feet." : ""));
        Note(p, $"gave {them.Name} back what they lost ({loss.How}): {InWords(loss.Items)}");
        return null;
    }

    private string InWords(IEnumerable<SavedStack> items) =>
        string.Join(", ", items.Select(s => $"{s.Count} {_options.Data.Find(s.Item)?.Name.ToLowerInvariant() ?? s.Item}"));

    private List<SeenLoss> SeenLosses(long now) =>
        [.. Enumerable.Reverse(_losses).Take(ShownLosses).Select(l => new SeenLoss(l.Id, (uint)Math.Clamp(now - l.At, 0, uint.MaxValue), l.Name, l.How, l.Place, InWords(l.Items), l.Given))];
}
