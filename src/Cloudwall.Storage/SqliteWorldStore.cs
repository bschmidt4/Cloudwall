using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Microsoft.Data.Sqlite;

namespace Cloudwall.Storage;

/// <summary>Keeps the world in one SQLite file. A background thread does the writing so the game never waits.</summary>
public sealed class SqliteWorldStore : IWorldStore
{
    private readonly SqliteConnection _db;
    private readonly BlockingCollection<(WorldChanges? Changes, ManualResetEventSlim? Done)> _queue = [];
    private readonly Thread _writer;
    private readonly FileStream _lock;
    private readonly TimeSpan _retryFor;
    private volatile Exception? _failure;
    private volatile bool _closing;

    /// <param name="retryFor">How long to keep trying when the disk refuses a save. A minute if not given.</param>
    public SqliteWorldStore(string path, TimeSpan? retryFor = null)
    {
        _retryFor = retryFor ?? TimeSpan.FromMinutes(1);
        try
        {
            // Held until this store closes. The system releases it even if the server is killed.
            _lock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e)
        {
            throw new InvalidOperationException($"The world {path} is already open in another server.", e);
        }
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Run("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;
            CREATE TABLE IF NOT EXISTS terrain_tiles (x INTEGER, z INTEGER, data BLOB NOT NULL, PRIMARY KEY (x, z));
            CREATE TABLE IF NOT EXISTS cellars (id INTEGER PRIMARY KEY, x INTEGER, z INTEGER, height REAL);
            CREATE TABLE IF NOT EXISTS facts (name TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS players (key TEXT PRIMARY KEY, name TEXT NOT NULL, start INTEGER NOT NULL,
                frame INTEGER NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL,
                facing REAL NOT NULL, flags INTEGER NOT NULL, stamina INTEGER NOT NULL, ground REAL);
            CREATE TABLE IF NOT EXISTS meetings (a TEXT, b TEXT, PRIMARY KEY (a, b));
            """);
        _writer = new Thread(WriteLoop) { Name = "World saver", IsBackground = true };
        _writer.Start();
    }

    /// <summary>Call before the first <see cref="Save"/>.</summary>
    public WorldChanges Load()
    {
        var world = new WorldChanges();
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT x, z, data FROM terrain_tiles";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Tiles.Add((r.GetInt32(0), r.GetInt32(1), r.GetFieldValue<byte[]>(2)));
        command.CommandText = "SELECT id, x, z, height FROM cellars";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Cellars.Add(new Cellar((uint)r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetFloat(3)));
        command.CommandText = "SELECT name, start, frame, x, y, z, vx, vy, vz, facing, flags, stamina, ground FROM players";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Players.Add(new PlayerRecord(r.GetString(0), r.GetInt32(1), new MoveState
                {
                    Frame = (ushort)r.GetInt32(2),
                    Position = new Vector3(r.GetFloat(3), r.GetFloat(4), r.GetFloat(5)),
                    Velocity = new Vector3(r.GetFloat(6), r.GetFloat(7), r.GetFloat(8)),
                    Facing = r.GetFloat(9),
                    Flags = (MoveFlags)r.GetInt32(10),
                    Stamina = (ushort)r.GetInt32(11),
                }, r.IsDBNull(12) ? float.NaN : r.GetFloat(12)));
        command.CommandText = "SELECT a, b FROM meetings";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Meetings.Add((r.GetString(0), r.GetString(1)));
        command.CommandText = "SELECT value FROM facts WHERE name = 'land'";
        if (command.ExecuteScalar() is string land)
            world.LandId = ulong.Parse(land, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return world;
    }

    public void Save(WorldChanges changes)
    {
        ThrowIfFailed();
        _queue.Add((changes, null));
    }

    public void Flush()
    {
        using var done = new ManualResetEventSlim();
        _queue.Add((null, done));
        done.Wait();
        ThrowIfFailed();
    }

    /// <summary>A world that can't be saved must stop loudly, not carry on and lose everything later.</summary>
    private void ThrowIfFailed()
    {
        if (_failure != null)
            throw new InvalidOperationException("Saving the world failed.", _failure);
    }

    private void WriteLoop()
    {
        foreach (var (changes, done) in _queue.GetConsumingEnumerable())
        {
            try
            {
                if (changes != null && _failure == null)
                    WriteWithRetries(changes);
            }
            catch (Exception e)
            {
                _failure = e;
            }
            done?.Set();
        }
    }

    private void WriteWithRetries(WorldChanges changes)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                Write(changes);
                return;
            }
            catch (SqliteException) when (!_closing && System.Diagnostics.Stopwatch.GetElapsedTime(start) < _retryFor)
            {
                // A full disk or a backup program may only be in the way for a moment.
                Thread.Sleep(500);
            }
        }
    }

    private void Write(WorldChanges changes)
    {
        using var transaction = _db.BeginTransaction();
        foreach (var (x, z, data) in changes.Tiles)
            Run("INSERT OR REPLACE INTO terrain_tiles VALUES ($a, $b, $c)", ("$a", x), ("$b", z), ("$c", data));
        foreach (var c in changes.Cellars)
            Run("INSERT OR REPLACE INTO cellars VALUES ($a, $b, $c, $d)", ("$a", c.Id), ("$b", c.X), ("$c", c.Z), ("$d", c.Height));
        foreach (var p in changes.Players)
        {
            var s = p.State;
            Run("INSERT OR REPLACE INTO players VALUES ($key, $name, $start, $frame, $x, $y, $z, $vx, $vy, $vz, $facing, $flags, $stamina, $ground)",
                ("$key", PlayerRecord.KeyOf(p.Name)), ("$name", p.Name), ("$start", p.Start), ("$frame", s.Frame),
                ("$x", s.Position.X), ("$y", s.Position.Y), ("$z", s.Position.Z),
                ("$vx", s.Velocity.X), ("$vy", s.Velocity.Y), ("$vz", s.Velocity.Z),
                ("$facing", s.Facing), ("$flags", (int)s.Flags), ("$stamina", s.Stamina),
                ("$ground", float.IsNaN(p.Ground) ? DBNull.Value : p.Ground));
        }
        foreach (var (a, b) in changes.Meetings)
            Run("INSERT OR IGNORE INTO meetings VALUES ($a, $b)", ("$a", a), ("$b", b));
        if (changes.LandId != 0)
            Run("INSERT OR REPLACE INTO facts VALUES ('land', $a)", ("$a", changes.LandId.ToString("x16", CultureInfo.InvariantCulture)));
        transaction.Commit();
    }

    private void Run(string sql, params (string Name, object Value)[] values)
    {
        using var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _closing = true;
        _queue.CompleteAdding();
        _writer.Join();
        _db.Dispose();
        _lock.Dispose();
    }
}
