using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>Copies of a world, and going back to one.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-copies").FullName;
    private DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private string World => Path.Combine(_folder, "world.db");
    private WorldBackups Copies => new(World, () => _now);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private static WorldChanges Dug(uint cellar)
    {
        var changes = new WorldChanges { LandId = 7 };
        changes.Cellars.Add(new Cellar(cellar, 10, 20, 5f));
        return changes;
    }

    private uint[] CellarsNow()
    {
        using var store = new SqliteWorldStore(World);
        return [.. store.Load().Cellars.Select(c => c.Id)];
    }

    [Fact]
    public void A_world_comes_back_from_a_copy_after_its_file_is_destroyed()
    {
        using (var store = new SqliteWorldStore(World, backups: Copies))
        {
            store.Save(Dug(1));
            store.Flush();
            // Made with the first save, and again only an hour later
            string first = Assert.Single(Copies.All).Name;
            Assert.Equal("2026-12-01_12-00-00", first);
            store.Save(Dug(2));
            store.Flush();
            Assert.Single(Copies.All);
            _now += TimeSpan.FromHours(1);
            store.Save(Dug(3));
            store.Flush();
            Assert.Equal(2, Copies.All.Count);
            Assert.Contains("open in another", Assert.Throws<InvalidOperationException>(() => Copies.GoBackTo("latest")).Message);
        }
        File.WriteAllText(World, "This is no world any more, and what is worse, nobody knows why.");
        Assert.ThrowsAny<Exception>(CellarsNow);
        Assert.Equal("2026-12-01_13-00-00", Copies.GoBackTo("latest"));
        Assert.Equal([1u, 2u, 3u], CellarsNow());
        Assert.Contains("There are: 2026", Assert.Throws<ArgumentException>(() => Copies.GoBackTo("2025")).Message);
        Assert.Equal("2026-12-01_12-00-00", Copies.GoBackTo("2026-12-01_12"));
        Assert.Equal([1u], CellarsNow());
        // Nothing is lost by going back, and what was put aside is not taken for a copy.
        Assert.Equal(2, Copies.All.Count);
        Assert.NotEmpty(Directory.GetFiles(Copies.Folder, "before-going-back_*.db"));
        File.Delete(World);
        // A new world in its place would soon be all that is left.
        Assert.Contains("is gone", Assert.Throws<InvalidDataException>(() => new SqliteWorldStore(World, backups: Copies)).Message);
        Assert.False(File.Exists(World));
        Copies.GoBackTo("latest");
        Assert.Equal([1u, 2u, 3u], CellarsNow());
    }

    [Fact]
    public void A_copy_is_made_at_the_start_but_not_by_a_server_that_starts_over_and_over()
    {
        void Start() => new SqliteWorldStore(World, backups: Copies).Dispose();
        // Nothing to copy yet
        Start();
        Assert.Empty(Copies.All);
        Start();
        Assert.Single(Copies.All);
        for (int i = 0; i < 5; i++)
        {
            _now += TimeSpan.FromMinutes(1);
            Start();
        }
        Assert.Single(Copies.All);
        // Always before an old world is changed for a newer game
        using (var db = new SqliteConnection($"Data Source={World};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DROP TABLE reports; DROP TABLE losses; ALTER TABLE players DROP COLUMN look; UPDATE facts SET value = '29' WHERE name = 'version'";
            command.ExecuteNonQuery();
        }
        Start();
        Assert.Equal(2, Copies.All.Count);
        _now += TimeSpan.FromMinutes(11);
        Start();
        Assert.Equal(3, Copies.All.Count);
    }

    [Fact]
    public void Old_copies_are_forgotten_and_nothing_else_is()
    {
        Directory.CreateDirectory(Copies.Folder);
        string mine = Path.Combine(Copies.Folder, "my own.db");
        File.WriteAllText(mine, "");
        using var store = new SqliteWorldStore(World, backups: Copies);
        for (int hour = 0; hour < 24 * 20; hour++)
        {
            store.Save(Dug(1));
            store.Flush();
            _now += TimeSpan.FromHours(1);
        }
        var all = Copies.All;
        var last = all[0].At;
        Assert.Equal(25, all.Count(b => last - b.At <= TimeSpan.FromDays(1)));
        var older = all.Where(b => last - b.At > TimeSpan.FromDays(1)).ToList();
        Assert.Equal(older.Count, older.Select(b => b.At.Date).Distinct().Count());
        Assert.InRange(older.Count, 13, 14);
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void After_a_long_break_or_with_a_wrong_clock_the_old_copies_stay()
    {
        void Play()
        {
            using var store = new SqliteWorldStore(World, backups: Copies);
            store.Save(Dug(1));
            store.Flush();
        }
        for (int day = 0; day < 5; day++, _now += TimeSpan.FromDays(1))
            Play();
        var before = Copies.All;
        _now += TimeSpan.FromDays(365);
        Play();
        Assert.All(before, b => Assert.Contains(b, Copies.All));
        // The clock is put right again, so the last one seems to be from the future.
        _now -= TimeSpan.FromDays(365);
        Play();
        Assert.Equal(before.Count + 2, Copies.All.Count);
        Assert.Equal(_now.ToString("yyyy-MM-dd_HH-mm-ss"), Copies.GoBackTo("latest"));
    }

    [Fact]
    public void Going_back_that_fails_halfway_changes_nothing()
    {
        using (var store = new SqliteWorldStore(World, backups: Copies))
        {
            store.Save(Dug(1));
            store.Flush();
            store.Save(Dug(2));
        }
        File.WriteAllText(World + "-wal", "");
        // Some other program reads what lies beside the world.
        using (File.Open(World + "-wal", FileMode.Open, FileAccess.Read, FileShare.None))
            if (OperatingSystem.IsWindows())
                Assert.ThrowsAny<IOException>(() => Copies.GoBackTo("latest"));
        if (OperatingSystem.IsWindows())
            Assert.Equal([1u, 2u], CellarsNow());
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));

        // What is no world is not put in the place of one.
        File.WriteAllText(Path.Combine(Copies.Folder, "2026-12-02_00-00-00.db"), "");
        Assert.Contains("damaged", Assert.Throws<InvalidDataException>(() => Copies.GoBackTo("2026-12-02")).Message);
    }

    [Fact]
    public void An_old_world_is_only_changed_after_it_was_copied_and_not_copied_over_and_over()
    {
        new SqliteWorldStore(World).Dispose();
        void Set(string sql)
        {
            using var db = new SqliteConnection($"Data Source={World};Pooling=False");
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        // Its tables are there already, so making it newer fails each time.
        Set("UPDATE facts SET value = '29' WHERE name = 'version'");
        _now = DateTime.UtcNow.AddHours(1);
        for (int i = 0; i < 4; i++, _now += TimeSpan.FromMinutes(1))
            Assert.ThrowsAny<Exception>(() => new SqliteWorldStore(World, backups: Copies));
        Assert.Single(Copies.All);
        Set("UPDATE facts SET value = '999' WHERE name = 'version'");
        _now += TimeSpan.FromDays(1);
        Assert.Contains("newer version", Assert.Throws<InvalidDataException>(() => new SqliteWorldStore(World, backups: Copies)).Message);
        Assert.Single(Copies.All);

        Set("DROP TABLE reports; DROP TABLE losses; ALTER TABLE players DROP COLUMN look; UPDATE facts SET value = '29' WHERE name = 'version'");
        var full = new WorldBackups(World, () => _now, () => 1000);
        Assert.Contains("too little room", Assert.Throws<IOException>(() => new SqliteWorldStore(World, backups: full)).Message);
        Assert.Empty(Directory.GetFiles(Copies.Folder, "*.part"));
        new SqliteWorldStore(World, backups: Copies).Dispose();
        Assert.Equal(2, Copies.All.Count);
        // One of today is no reason to stop.
        _now += TimeSpan.FromDays(1);
        new SqliteWorldStore(World, backups: full).Dispose();
    }

    [Fact]
    public void A_copy_that_fails_does_not_stop_the_world()
    {
        // A file is where the folder should be.
        File.WriteAllText(Copies.Folder, "");
        var said = new List<string>();
        using var store = new SqliteWorldStore(World, backups: Copies, tell: said.Add);
        store.Save(Dug(1));
        store.Save(Dug(2));
        store.Flush();
        Assert.Contains("could not be copied", Assert.Single(said));
        Assert.Equal(2, store.Load().Cellars.Count);
    }
}
