using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Cloudwall.Storage;

/// <summary>Copies of a world, in a folder beside it. Those of the last day are kept, and one a day for the last two weeks that have any.</summary>
/// <param name="room">How many bytes are free where the copies go. Asks the disk if not given.</param>
public sealed class WorldBackups(string worldPath, Func<DateTime>? clock = null, Func<long>? room = null)
{
    private const string Format = "yyyy-MM-dd_HH-mm-ss", Ending = ".db", Aside = "before-going-back_";
    public static readonly TimeSpan Every = TimeSpan.FromHours(1), KeepAll = TimeSpan.FromDays(1);
    public const int KeepDays = 14;
    /// <summary>A server that starts over and over must not fill the disk.</summary>
    private static readonly TimeSpan StartsApart = TimeSpan.FromMinutes(10);
    /// <summary>In bytes. The world itself must still have room to grow after a copy.</summary>
    private const long LeaveFree = 64 << 20;

    private readonly Func<DateTime> _clock = clock ?? (static () => DateTime.UtcNow);
    private readonly string _world = Path.GetFullPath(worldPath);

    public string Folder { get; } = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldPath))!, Path.GetFileNameWithoutExtension(worldPath) + "-backups");

    /// <summary>Always the same name, so what a killed server left behind can't pile up.</summary>
    private string Unfinished => Path.Combine(Folder, "copy.part");

    /// <summary>All copies, the newest first.</summary>
    public IReadOnlyList<(string Name, DateTime At)> All => !Directory.Exists(Folder) ? [] :
        [.. Directory.EnumerateFiles(Folder, "*" + Ending).Select(f => (Name: Path.GetFileNameWithoutExtension(f), At: TimeOf(f))).Where(b => b.At != null).Select(b => (b.Name, b.At!.Value)).OrderByDescending(b => b.Item2)];

    /// <summary>When a copy was made, or null if the file is something else, which is then left alone.</summary>
    private static DateTime? TimeOf(string file) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    /// <summary>When the last copy was made. One from the future comes from a clock that was wrong, and must not keep others from being made.</summary>
    private DateTime? Last => All.Select(b => b.At).Where(at => at <= _clock()).Cast<DateTime?>().FirstOrDefault();

    public bool Due => Last is not { } last || _clock() - last >= Every;

    /// <param name="old">Whether the world is about to be changed for a newer game.</param>
    internal bool DueAtStart(bool old) => Last is not { } last || _clock() - last >= StartsApart || old && ChangedSince(last);

    private bool ChangedSince(DateTime at) =>
        new[] { _world, _world + "-wal" }.Select(f => new FileInfo(f)).Any(f => f.Exists && f.Length > 0 && f.LastWriteTimeUtc > at);

    /// <summary>Whether there was a world here that now is gone or empty. A new one in its place would hide that.</summary>
    internal bool WorldIsGone => new FileInfo(_world) is not { Exists: true, Length: > 0 }
        && (File.Exists(_world + ".part") || All.Count > 0 || Directory.Exists(Folder) && Directory.EnumerateFiles(Folder, Aside + "*").Any());

    /// <summary>Copies an open world as it is on disk now, and forgets the copies that are too old.</summary>
    internal void Make(SqliteConnection world)
    {
        Directory.CreateDirectory(Folder);
        DropUnfinished();
        long needed = new[] { _world, _world + "-wal" }.Select(f => new FileInfo(f)).Sum(f => f.Exists ? f.Length : 0) + LeaveFree;
        if (Room() is var free && free < needed)
            throw new IOException($"there is too little room on the disk. {needed >> 20} MB are needed and {free >> 20} MB are free.");
        try
        {
            using (var command = world.CreateCommand())
            {
                command.CommandText = "VACUUM INTO $to";
                command.Parameters.AddWithValue("$to", Unfinished);
                command.ExecuteNonQuery();
            }
            ToDisk(Unfinished);
            // Only a whole one gets a name by which it is found.
            File.Move(Unfinished, Path.Combine(Folder, _clock().ToString(Format, CultureInfo.InvariantCulture) + Ending), overwrite: true);
        }
        finally
        {
            DropUnfinished();
        }
        Prune();
    }

    internal void DropUnfinished()
    {
        foreach (string file in new[] { Unfinished, Unfinished + "-journal" })
            TryDelete(file);
    }

    private long Room()
    {
        if (room != null)
            return room();
        try
        {
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Folder)! : Folder).AvailableFreeSpace;
        }
        catch (ArgumentException)
        {
            // A folder on another computer has no drive to ask.
            return long.MaxValue;
        }
    }

    /// <summary>Otherwise a power cut could leave a file with the right name and nothing in it.</summary>
    private static void ToDisk(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite);
        stream.Flush(flushToDisk: true);
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Someone may be reading it. It goes next time.
        }
    }

    /// <summary>Counts days that have copies, not days of the calendar: after a long break the old ones are all there is.</summary>
    private void Prune()
    {
        DateTime now = _clock();
        var days = new HashSet<DateTime>();
        foreach (var (name, at) in All)
            // The last of each day.
            if (now - at > KeepAll && (!days.Add(at.Date) || days.Count > KeepDays))
                TryDelete(Path.Combine(Folder, name + Ending));
    }

    /// <summary>Puts a copy in the place of the world, which is kept beside the copies. No server may have it open.</summary>
    /// <param name="which">The name of a copy, the beginning of one, or "latest".</param>
    /// <returns>The name of the copy.</returns>
    public string GoBackTo(string which)
    {
        // The last ones are from a clock that was wrong.
        var fitting = All.Where(b => which == "latest" || b.Name.StartsWith(which, StringComparison.Ordinal)).OrderBy(b => b.At > _clock()).ToList();
        if (which.Length == 0 || fitting.Count == 0)
            throw new ArgumentException($"There is no copy \"{which}\" in {Folder}. " + (All.Count == 0 ? "There are none at all." : "There are: " + string.Join(", ", All.Select(b => b.Name))));
        string name = fitting[0].Name, copy = Path.Combine(Folder, name + Ending), half = _world + ".part";
        using (LockOf(_world))
        {
            CheckWhole(copy);
            var moved = new List<(string From, string To)>();
            try
            {
                File.Copy(copy, half, overwrite: true);
                ToDisk(half);
                string stem = Path.Combine(Folder, Aside + _clock().ToString(Format, CultureInfo.InvariantCulture)), aside = stem + Ending;
                for (int i = 2; File.Exists(aside); i++)
                    aside = $"{stem}_{i}{Ending}";
                // What SQLite has not yet put into the file lies beside it, and would spoil the copy if it stayed there.
                // The world goes first: if this ends halfway there is none, and the server says so. One without the rest would look whole.
                foreach (string part in new[] { "", "-wal", "-shm", "-journal" })
                    if (File.Exists(_world + part))
                    {
                        File.Move(_world + part, aside + part);
                        moved.Add((_world + part, aside + part));
                    }
                File.Move(half, _world);
            }
            catch
            {
                // The world goes back last, for the same reason.
                foreach (var (from, to) in Enumerable.Reverse(moved))
                    File.Move(to, from);
                TryDelete(half);
                throw;
            }
        }
        return name;
    }

    internal static FileStream LockOf(string path)
    {
        try
        {
            // Held until it is closed. The system releases it even if the server is killed.
            return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e)
        {
            throw new InvalidOperationException($"The world {path} is already open in another server.", e);
        }
    }

    private static void CheckWhole(string copy)
    {
        try
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA quick_check";
            bool whole = command.ExecuteScalar() is "ok";
            // An empty file is a whole database too, but no world.
            command.CommandText = "SELECT count(*) FROM sqlite_master WHERE name = 'facts'";
            if (whole && command.ExecuteScalar() is > 0L)
                return;
        }
        catch (SqliteException e)
        {
            throw new InvalidDataException($"The copy {copy} is damaged. Choose another one.", e);
        }
        throw new InvalidDataException($"The copy {copy} is damaged. Choose another one.");
    }
}
