using System.Globalization;
using Cloudwall.Shared.Net;

namespace Cloudwall.Storage;

/// <summary>What players sent about problems with the game: a text and perhaps a picture for each, in a folder beside the world.</summary>
/// <param name="most">How many are kept. The oldest ones go first.</param>
/// <param name="each">How many of those one person can have.</param>
public sealed class ProblemFolder(string worldPath, Func<DateTime>? clock = null, int most = 200, int each = 20)
{
    private const string Format = "yyyy-MM-dd_HH-mm-ss";
    private readonly Func<DateTime> _clock = clock ?? (static () => DateTime.UtcNow);
    private readonly Lock _lock = new();

    public string Folder { get; } = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldPath))!, Path.GetFileNameWithoutExtension(worldPath) + "-problems");

    /// <summary>Only files that this made itself, the oldest first.</summary>
    private IEnumerable<string> Texts => Directory.EnumerateFiles(Folder, "*.txt").Where(f => Path.GetFileName(f) is { Length: > 20 } name && name[19] == '_'
        && DateTime.TryParseExact(name[..19], Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)).Order(StringComparer.Ordinal);

    /// <summary>Writes it down, and returns the name of the text.</summary>
    public string Keep(SentProblem problem)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Folder);
            // A name may hold letters that make no good file name.
            string by = string.Concat(problem.By.Where(char.IsAsciiLetterOrDigit)), start = $"{_clock().ToString(Format, CultureInfo.InvariantCulture)}_{(by == "" ? "someone" : by)}", name = start;
            for (int i = 2; File.Exists(Path.Combine(Folder, name + ".txt")); i++)
                name = $"{start}_{i}";
            if (problem.Picture.Length > 0)
                File.WriteAllBytes(Path.Combine(Folder, name + ".jpg"), problem.Picture);
            File.WriteAllText(Path.Combine(Folder, name + ".txt"), problem.Text());
            var all = Texts.ToList();
            // Nobody can push out what everyone else sent.
            var own = all.Where(f => Path.GetFileNameWithoutExtension(f)[20..] is var of && (of == name[20..] || of == start[20..] || of.StartsWith(start[20..] + "_") && of[(start.Length - 19)..].All(char.IsAsciiDigit))).ToList();
            var gone = own.Take(Math.Max(0, own.Count - each)).ToHashSet();
            gone.UnionWith(all.Take(Math.Max(0, all.Count - most)));
            foreach (string old in gone)
            {
                File.Delete(old);
                File.Delete(Path.ChangeExtension(old, ".jpg"));
            }
            return name + ".txt";
        }
    }
}
