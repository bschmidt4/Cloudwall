namespace Cloudwall.Shared.Net;

/// <summary>What an admin asks the server for.</summary>
public enum AdminWish : byte { Look, GoTo, GoBack, Watch, StopWatching, Kick, Ban, Unban, FreeName, Announce, Settle, GiveBack }

/// <summary>Someone who plays now, as an admin sees them.</summary>
/// <param name="Ping">How long a message takes there and back, in milliseconds.</param>
/// <param name="Minutes">Since they joined.</param>
public readonly record struct SeenPlayer(string Name, System.Numerics.Vector3 At, ushort Ping, ushort Minutes, bool Admin, bool Watching);

/// <param name="HoursLeft">0 if it never ends.</param>
public readonly record struct SeenBan(string Name, string By, string Reason, uint HoursLeft);

/// <param name="Ago">In seconds.</param>
public readonly record struct SeenDeed(uint Ago, string By, string What);

/// <summary>What the window of an admin shows.</summary>
/// <param name="Away">Others who have played before.</param>
/// <param name="Deeds">What admins did, the last one first.</param>
/// <param name="Waiting">How many wait because the world is full.</param>
/// <param name="Open">How many reports nobody has settled yet.</param>
/// <param name="Reports">The last one first. Only if they look at <see cref="ReportsPage"/>.</param>
/// <param name="Losses">What people lost, the last one first. Only if they look at <see cref="LossesPage"/>.</param>
public sealed record AdminSight(IReadOnlyList<SeenPlayer> Here, IReadOnlyList<string> Away, IReadOnlyList<SeenBan> Bans, IReadOnlyList<SeenDeed> Deeds,
    uint Waiting, uint Open, IReadOnlyList<SeenReport> Reports, IReadOnlyList<SeenLoss> Losses)
{
    /// <summary>What to say with <see cref="AdminWish.Look"/> to see more than who is there.</summary>
    public const string ReportsPage = "reports", LossesPage = "losses";

    /// <summary>How much of a reason and an announcement is kept, in letters.</summary>
    public const int MaxReason = 100, MaxNews = 200;
    /// <summary>A year. Anything longer should be for good.</summary>
    public const uint MaxHours = 24 * 365;
    private const int MaxName = SimConfig.MaxNameLength * 4, MaxDeed = 2000;

    public void Write(PacketWriter w)
    {
        w.VarUInt((uint)Here.Count);
        foreach (var p in Here)
        {
            w.String(p.Name);
            w.Vector3(p.At);
            w.UInt16(p.Ping);
            w.UInt16(p.Minutes);
            w.Byte((byte)((p.Admin ? 1 : 0) | (p.Watching ? 2 : 0)));
        }
        w.VarUInt((uint)Away.Count);
        foreach (string name in Away)
            w.String(name);
        w.VarUInt((uint)Bans.Count);
        foreach (var b in Bans)
        {
            w.String(b.Name);
            w.String(b.By);
            w.String(b.Reason);
            w.VarUInt(b.HoursLeft);
        }
        w.VarUInt((uint)Deeds.Count);
        foreach (var d in Deeds)
        {
            w.VarUInt(d.Ago);
            w.String(d.By);
            w.String(d.What);
        }
        w.VarUInt(Waiting);
        w.VarUInt(Open);
        w.VarUInt((uint)Reports.Count);
        foreach (var s in Reports)
        {
            w.VarUInt(s.Id);
            w.VarUInt(s.Ago);
            w.String(s.By);
            w.String(s.About);
            w.Byte((byte)s.Kind);
            w.String(s.Note);
            w.Vector3(s.At);
            w.String(s.Happened);
        }
        w.VarUInt((uint)Losses.Count);
        foreach (var l in Losses)
        {
            w.VarUInt(l.Id);
            w.VarUInt(l.Ago);
            w.String(l.Name);
            w.String(l.How);
            w.Vector3(l.At);
            w.String(l.Items);
            w.Bool(l.Given);
        }
    }

    public static AdminSight Read(ref PacketReader r)
    {
        var here = new List<SeenPlayer>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
        {
            var (name, at, ping, minutes, flags) = (r.String(MaxName), r.Vector3(), r.UInt16(), r.UInt16(), r.Byte());
            here.Add(new SeenPlayer(name, at, ping, minutes, (flags & 1) != 0, (flags & 2) != 0));
        }
        var away = new List<string>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            away.Add(r.String(MaxName));
        var bans = new List<SeenBan>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            bans.Add(new SeenBan(r.String(MaxName), r.String(MaxName), r.String(MaxReason * 4), r.VarUInt()));
        var deeds = new List<SeenDeed>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            deeds.Add(new SeenDeed(r.VarUInt(), r.String(MaxName), r.String(MaxDeed)));
        uint waiting = r.VarUInt(), open = r.VarUInt();
        var reports = new List<SeenReport>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            reports.Add(new SeenReport(r.VarUInt(), r.VarUInt(), r.String(MaxName), r.String(MaxName), (ReportKind)r.Byte(), r.String(SeenReport.MaxNote * 4), r.Vector3(), r.String(SeenReport.MaxHappened)));
        var losses = new List<SeenLoss>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            losses.Add(new SeenLoss(r.VarUInt(), r.VarUInt(), r.String(MaxName), r.String(MaxName * 2), r.Vector3(), r.String(SeenLoss.MaxItems), r.Bool()));
        return new AdminSight(here, away, bans, deeds, waiting, open, reports, losses);
    }
}
