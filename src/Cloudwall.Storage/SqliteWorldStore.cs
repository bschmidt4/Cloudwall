using System.Collections.Concurrent;
using Cloudwall.Shared.World;
using Microsoft.Data.Sqlite;

namespace Cloudwall.Storage;

/// <summary>Keeps the world in one SQLite file. A background thread does the writing so the game never waits.</summary>
public sealed class SqliteWorldStore : IWorldStore
{
    private readonly SqliteConnection _db;
    private readonly BlockingCollection<(WorldChanges? Changes, ManualResetEventSlim? Done)> _queue = [];
    private readonly Thread _writer;
    private volatile Exception? _failure;

    public SqliteWorldStore(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Run("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;
            CREATE TABLE IF NOT EXISTS terrain_tiles (x INTEGER, z INTEGER, data BLOB NOT NULL, PRIMARY KEY (x, z));
            CREATE TABLE IF NOT EXISTS cellars (id INTEGER PRIMARY KEY, x INTEGER, z INTEGER, height REAL);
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
                    Write(changes);
            }
            catch (Exception e)
            {
                _failure = e;
            }
            done?.Set();
        }
    }

    private void Write(WorldChanges changes)
    {
        using var transaction = _db.BeginTransaction();
        foreach (var (x, z, data) in changes.Tiles)
            Run("INSERT OR REPLACE INTO terrain_tiles VALUES ($a, $b, $c)", ("$a", x), ("$b", z), ("$c", data));
        foreach (var c in changes.Cellars)
            Run("INSERT OR REPLACE INTO cellars VALUES ($a, $b, $c, $d)", ("$a", c.Id), ("$b", c.X), ("$c", c.Z), ("$d", c.Height));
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
        _queue.CompleteAdding();
        _writer.Join();
        _db.Dispose();
    }
}
