using System.Text;

namespace Cloudwall.Shared.Net;

/// <summary>What a player tells about something that is wrong with the game itself.</summary>
/// <param name="Crash">Whether the game had stopped by itself. The events are those before that.</param>
/// <param name="Graphics">The name of the graphics card.</param>
/// <param name="Events">What happened last, a line each.</param>
public sealed record Problem(string Note, bool Crash, string Version, string Graphics, string System, string Events)
{
    /// <summary>In letters.</summary>
    public const int MaxNote = 1000, MaxLine = 120, MaxEvents = 6000;
    /// <summary>In bytes.</summary>
    public const int MostPicture = 600_000, PictureStep = 4000;

    /// <summary>What the server answers once it has all of it.</summary>
    public const string Arrived = "Thank you. It has arrived.";

    /// <summary>The same, but no longer than the server takes. Of the events, the last ones stay.</summary>
    public Problem Fitting() => new(Cut(Note, MaxNote), Crash, Cut(Version, MaxLine), Cut(Graphics, MaxLine), Cut(System, MaxLine), Events.Length > MaxEvents ? Events[^MaxEvents..] : Events);

    private static string Cut(string text, int most) => text.Length > most ? text[..most] : text;

    public void Write(PacketWriter w)
    {
        w.String(Note);
        w.Bool(Crash);
        w.String(Version);
        w.String(Graphics);
        w.String(System);
        w.String(Events);
    }

    public static Problem Read(ref PacketReader r) => new(Clean(r.String(MaxNote * 4)), r.Bool(), Line(ref r), Line(ref r), Line(ref r), Clean(r.String(MaxEvents * 4)));

    private static string Line(ref PacketReader r) => Clean(r.String(MaxLine * 4)).Replace('\n', ' ');

    /// <summary>Only the letters and the ends of lines, as people read it in a file.</summary>
    private static string Clean(string text) => string.Concat(text.Replace("\r\n", "\n").Where(c => c == '\n' || !char.IsControl(c))).Trim();
}

/// <summary>A problem as it reached the server.</summary>
/// <param name="Picture">A JPEG picture, or nothing.</param>
public sealed record SentProblem(string By, Problem What, global::System.Numerics.Vector3 At, byte[] Picture)
{
    /// <summary>For people to read.</summary>
    public string Text()
    {
        var text = new StringBuilder();
        text.AppendLine($"From:     {By}");
        text.AppendLine($"About:    {(What.Crash ? "the game stopped by itself" : "a problem")}");
        text.AppendLine(FormattableString.Invariant($"Place:    {At.X:0}, {At.Y:0}, {At.Z:0}{(What.Crash ? " (where they came back)" : "")}"));
        text.AppendLine($"Version:  {What.Version}");
        text.AppendLine($"Graphics: {What.Graphics}");
        text.AppendLine($"System:   {What.System}");
        text.AppendLine().AppendLine(What.Note == "" ? "(no note)" : What.Note);
        text.AppendLine().AppendLine("What happened last:").AppendLine(What.Events == "" ? "(nothing)" : What.Events);
        return text.ToString();
    }
}
