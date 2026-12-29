using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Microsoft.Data.Sqlite;

namespace Cloudwall.Storage;

/// <summary>Keeps the world in one SQLite file. A background thread does the writing so the game never waits.</summary>
public sealed class SqliteWorldStore : IWorldStore
{
    /// <summary>Raise this whenever the tables change, and add a step to <see cref="Upgrade"/>.</summary>
    private const int Version = 36;

    /// <summary>By name, because worlds of different ages have them in different orders.</summary>
    private const string PlayerColumns = "name, start, frame, x, y, z, vx, vy, vz, facing, flags, stamina, ground, pack, known, health, food, water, exposure, wet, effect, effect_for, effect_strength, slept, fate, cause, fate_by, bed_ready, powers, clan_ready, jobs, figure, identity, look";

    private readonly SqliteConnection _db;
    private readonly BlockingCollection<(WorldChanges? Changes, ManualResetEventSlim? Done)> _queue = [];
    private readonly Thread _writer;
    private readonly FileStream _lock;
    private readonly TimeSpan _retryFor;
    private volatile Exception? _failure;
    private volatile bool _closing;
    private volatile bool _noMoreCopies;
    private readonly WorldBackups? _backups;
    private readonly Action<string>? _tell;
    /// <summary>When to look again whether a copy is due.</summary>
    private long _copyAfter;

    /// <summary>The fingerprint of the land that a saved world is on, or null if there is no such world yet.</summary>
    public static ulong? LandOf(string path)
    {
        if (!File.Exists(path))
            return null;
        using var held = WorldBackups.LockOf(path);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE name = 'facts'";
        if (command.ExecuteScalar() is not > 0L)
            return null;
        command.CommandText = "SELECT value FROM facts WHERE name = 'land'";
        return command.ExecuteScalar() is string land ? ulong.Parse(land, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
    }

    /// <param name="retryFor">How long to keep trying when the disk refuses a save. A minute if not given.</param>
    /// <param name="backups">Where to put copies of this world, at the start and then each hour in which something changed. Null for none.</param>
    /// <param name="tell">Hears when a copy was made or could not be. Called from any thread.</param>
    public SqliteWorldStore(string path, TimeSpan? retryFor = null, WorldBackups? backups = null, Action<string>? tell = null)
    {
        (_backups, _tell) = (backups, tell);
        _retryFor = retryFor ?? TimeSpan.FromMinutes(1);
        _lock = WorldBackups.LockOf(path);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            if (WorldIsGone())
                throw new InvalidDataException($"The world {path} is gone, but there are copies of it. Start once with --go-back latest to bring it back. For a new world, move the folder {backups!.Folder} somewhere else first.");
            _db.Open();
            Run("PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;");
            CopyAtStart();
            Upgrade();
        }
        catch
        {
            _db.Dispose();
            _lock.Dispose();
            throw;
        }
        _writer = new Thread(WriteLoop) { Name = "World saver", IsBackground = true };
        _writer.Start();
    }

    /// <summary>Before anything in it is changed for a newer game.</summary>
    private void CopyAtStart()
    {
        if (_backups == null)
            return;
        _backups.DropUnfinished();
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE name = 'facts'";
        if (command.ExecuteScalar() is not > 0L)
            return;
        command.CommandText = "SELECT value FROM facts WHERE name = 'version'";
        int version = command.ExecuteScalar() is string text ? int.Parse(text, CultureInfo.InvariantCulture) : 0;
        // One from a newer game is not opened at all, so there is nothing to fear for it.
        if (version > Version)
            return;
        if (Copy(b => b.DueAtStart(old: version < Version)) is { } problem && version < Version)
            throw new IOException($"This world is from an older version of the game. It must be copied before it is changed, and that failed: {problem}");
    }

    /// <summary>Whether the world was there once. A folder that can't be read can't tell, and is no reason to stop.</summary>
    private bool WorldIsGone()
    {
        try
        {
            return _backups is { WorldIsGone: true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Makes a copy if one is due. A world that can't be copied goes on, but someone should hear of it.</summary>
    /// <returns>What went wrong, or null.</returns>
    private string? Copy(Func<WorldBackups, bool> due)
    {
        try
        {
            if (!due(_backups!))
                return null;
            _backups!.Make(_db);
            _tell?.Invoke($"copied the world to {_backups.Folder}");
            return null;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            _copyAfter = Environment.TickCount64 + 10 * 60 * 1000;
            _tell?.Invoke($"the world could not be copied: {e.Message}");
            return e.Message;
        }
    }

    private void CopyIfDue()
    {
        if (_backups != null && !_noMoreCopies && Environment.TickCount64 >= _copyAfter)
            Copy(b => b.Due);
    }

    /// <summary>Call before the last save. Whoever stops a server should not have to wait for a copy, and the next start makes one.</summary>
    public void StopCopying() => _noMoreCopies = true;

    /// <summary>Brings a world saved by an older version of the game up to date, all at once or not at all.</summary>
    private void Upgrade()
    {
        using var transaction = _db.BeginTransaction();
        Run("""
            CREATE TABLE IF NOT EXISTS terrain_tiles (x INTEGER, z INTEGER, data BLOB NOT NULL, PRIMARY KEY (x, z));
            CREATE TABLE IF NOT EXISTS cellars (id INTEGER PRIMARY KEY, x INTEGER, z INTEGER, height REAL);
            CREATE TABLE IF NOT EXISTS facts (name TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS players (key TEXT PRIMARY KEY, name TEXT NOT NULL, start INTEGER NOT NULL,
                frame INTEGER NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL,
                facing REAL NOT NULL, flags INTEGER NOT NULL, stamina INTEGER NOT NULL, ground REAL);
            CREATE TABLE IF NOT EXISTS meetings (a TEXT, b TEXT, PRIMARY KEY (a, b));
            """);
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT value FROM facts WHERE name = 'version'";
        int version = command.ExecuteScalar() is string text ? int.Parse(text, CultureInfo.InvariantCulture) : 0;
        if (version > Version)
            throw new InvalidDataException("This world was saved by a newer version of the game. Please update the server.");
        if (version < 1)
            Run("""
                ALTER TABLE players ADD COLUMN pack TEXT NOT NULL DEFAULT '';
                CREATE TABLE objects (id INTEGER PRIMARY KEY, kind INTEGER NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                    turn INTEGER NOT NULL, resting INTEGER NOT NULL, contents TEXT NOT NULL);
                """);
        if (version < 2)
            Run("""
                ALTER TABLE objects ADD COLUMN details INTEGER NOT NULL DEFAULT 0;
                CREATE TABLE gone_props (x INTEGER, z INTEGER, rooted INTEGER NOT NULL, finds INTEGER NOT NULL, PRIMARY KEY (x, z));
                """);
        if (version < 3)
            Run("ALTER TABLE players ADD COLUMN known TEXT NOT NULL DEFAULT ''");
        if (version < 4)
            Run("""
                CREATE TABLE buildings (id INTEGER PRIMARY KEY, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL, yaw REAL NOT NULL);
                CREATE TABLE pieces (id INTEGER PRIMARY KEY, building INTEGER NOT NULL, item TEXT NOT NULL,
                    x INTEGER NOT NULL, level INTEGER NOT NULL, z INTEGER NOT NULL, turn INTEGER NOT NULL,
                    open INTEGER NOT NULL, shallow INTEGER NOT NULL, owner TEXT NOT NULL, placed INTEGER NOT NULL, chest TEXT NOT NULL);
                CREATE TABLE allowed (owner TEXT, friend TEXT, PRIMARY KEY (owner, friend));
                """);
        if (version < 5)
            Run("ALTER TABLE cellars ADD COLUMN margin INTEGER NOT NULL DEFAULT 0; ALTER TABLE cellars ADD COLUMN owner TEXT NOT NULL DEFAULT ''");
        if (version < 6)
            Run("""
                ALTER TABLE players ADD COLUMN health REAL NOT NULL DEFAULT 100;
                ALTER TABLE players ADD COLUMN food REAL NOT NULL DEFAULT 100;
                ALTER TABLE players ADD COLUMN water REAL NOT NULL DEFAULT 100;
                ALTER TABLE players ADD COLUMN exposure REAL NOT NULL DEFAULT 0;
                ALTER TABLE players ADD COLUMN wet REAL NOT NULL DEFAULT 0;
                """);
        if (version < 7)
            Run("""
                ALTER TABLE objects ADD COLUMN burns INTEGER NOT NULL DEFAULT 0;
                CREATE TABLE plants (x INTEGER, z INTEGER, spot INTEGER, ready INTEGER NOT NULL, PRIMARY KEY (x, z, spot));
                """);
        if (version < 8)
            Run("ALTER TABLE players ADD COLUMN effect INTEGER NOT NULL DEFAULT 0; ALTER TABLE players ADD COLUMN effect_for REAL NOT NULL DEFAULT 0");
        // Version 9 changed no tables, but older ones would take what is worn for things in a pack of 200 slots.
        if (version < 10)
            Run("CREATE TABLE crops (x INTEGER, z INTEGER, item TEXT NOT NULL, planted INTEGER NOT NULL, owner TEXT NOT NULL, PRIMARY KEY (x, z))");
        if (version < 11)
            Run("""
                CREATE TABLE trees (x INTEGER, z INTEGER, spot INTEGER, kind INTEGER NOT NULL, dx INTEGER NOT NULL, dz INTEGER NOT NULL,
                    grown INTEGER NOT NULL, y REAL NOT NULL, planted INTEGER NOT NULL, PRIMARY KEY (x, z, spot))
                """);
        if (version < 12)
            Run("ALTER TABLE pieces ADD COLUMN worn REAL NOT NULL DEFAULT 0");
        if (version < 13)
            Run("""
                ALTER TABLE cellars ADD COLUMN idle INTEGER NOT NULL DEFAULT 0;
                CREATE TABLE rock (cellar INTEGER, x INTEGER, z INTEGER, stones REAL, at INTEGER NOT NULL, PRIMARY KEY (cellar, x, z))
                """);
        if (version < 14)
            Run("ALTER TABLE cellars ADD COLUMN cave INTEGER NOT NULL DEFAULT 0");
        if (version < 15)
            Run("""
                ALTER TABLE players ADD COLUMN slept INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE players ADD COLUMN fate INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE players ADD COLUMN cause INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE players ADD COLUMN fate_by TEXT NOT NULL DEFAULT '';
                ALTER TABLE players ADD COLUMN bed_ready INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE pieces ADD COLUMN sleeper TEXT NOT NULL DEFAULT '';
                """);
        if (version < 16)
            Run("""
                CREATE TABLE islands (id INTEGER PRIMARY KEY, seed INTEGER NOT NULL, secret INTEGER NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                    vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL, radius REAL NOT NULL, wind REAL NOT NULL)
                """);
        if (version < 17)
            Run("""
                ALTER TABLE objects ADD COLUMN island INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE islands ADD COLUMN finds INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE islands ADD COLUMN plants INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE islands ADD COLUMN stocked INTEGER NOT NULL DEFAULT 0;
                """);
        if (version < 18)
            Run("""
                ALTER TABLE islands ADD COLUMN puzzle BLOB;
                ALTER TABLE islands ADD COLUMN open INTEGER NOT NULL DEFAULT 0;
                """);
        // Version 21 changed no tables, but older ones know of no cannons.
        // Version 19 also writes what is better about relics behind other items, which older ones could not read.
        if (version < 19)
            Run("ALTER TABLE players ADD COLUMN powers TEXT NOT NULL DEFAULT ''");
        if (version < 20)
            Run("""
                ALTER TABLE players ADD COLUMN clan_ready INTEGER NOT NULL DEFAULT 0;
                CREATE TABLE clans (id INTEGER PRIMARY KEY, name TEXT NOT NULL, members TEXT NOT NULL);
                """);
        if (version < 22)
            Run("ALTER TABLE players ADD COLUMN jobs TEXT NOT NULL DEFAULT ''");
        if (version < 23)
            Run("ALTER TABLE islands ADD COLUMN falls INTEGER");
        if (version < 24)
            Run("""
                ALTER TABLE objects ADD COLUMN owner TEXT NOT NULL DEFAULT '';
                ALTER TABLE objects ADD COLUMN health REAL NOT NULL DEFAULT 0;
                """);
        if (version < 25)
            Run("""
                CREATE TABLE ships (id INTEGER PRIMARY KEY, building INTEGER NOT NULL, owner TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                    yaw REAL NOT NULL, tied INTEGER NOT NULL, empty REAL NOT NULL);
                ALTER TABLE pieces ADD COLUMN burns REAL NOT NULL DEFAULT 0;
                """);
        // Some early worlds were opened while version 6 was still being made, and missed what was added to it last.
        command.CommandText = "SELECT count(*) FROM pragma_table_info('players') WHERE name = 'wet'";
        if (command.ExecuteScalar() is 0L)
            Run("ALTER TABLE players ADD COLUMN wet REAL NOT NULL DEFAULT 0");
        if (version < 26)
            Run("ALTER TABLE players ADD COLUMN figure INTEGER NOT NULL DEFAULT 0");
        if (version < 27)
            Run("ALTER TABLE players ADD COLUMN identity TEXT NOT NULL DEFAULT ''");
        if (version < 28)
            Run("""
                CREATE TABLE bans (name TEXT NOT NULL, identity TEXT NOT NULL, address TEXT NOT NULL, reason TEXT NOT NULL, by TEXT NOT NULL, at INTEGER NOT NULL, until INTEGER NOT NULL);
                CREATE TABLE deeds (id INTEGER PRIMARY KEY, at INTEGER NOT NULL, by TEXT NOT NULL, what TEXT NOT NULL);
                """);
        if (version < 29)
            Run("ALTER TABLE players ADD COLUMN effect_strength INTEGER NOT NULL DEFAULT 0; UPDATE players SET effect_strength = 2 WHERE effect <> 0");
        if (version < 30)
            Run("""
                CREATE TABLE reports (id INTEGER PRIMARY KEY, at INTEGER NOT NULL, by TEXT NOT NULL, about TEXT NOT NULL, kind INTEGER NOT NULL, note TEXT NOT NULL,
                    x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL, happened TEXT NOT NULL);
                CREATE TABLE losses (id INTEGER PRIMARY KEY, at INTEGER NOT NULL, name TEXT NOT NULL, how TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
                    items TEXT NOT NULL, bag INTEGER NOT NULL, given INTEGER NOT NULL);
                """);
        if (version < 31)
            // Those from before choose once more when they come back.
            Run("ALTER TABLE players ADD COLUMN look TEXT NOT NULL DEFAULT ''");
        // Version 36 changed no tables, but older ones could not read what is left of someone in several places, nor clothes that wear out.
        // Version 35 changed none either. 34 was never on main. Older ones know nothing of parts of ships.
        // Version 33 changed no tables either, but older ones know neither what else strange fruits teach nor what sets it off.
        // Version 32 changed no tables, but older ones could not read what makes finds different, nor what strange fruits taught someone.
        if (version != Version)
            Run("INSERT OR REPLACE INTO facts VALUES ('version', $a)", ("$a", Version.ToString(CultureInfo.InvariantCulture)));
        transaction.Commit();
    }

    /// <summary>
    /// Items as text, such as "0 stone 5 0;3 plank 2 0": slot, item, count and wear. Meals are followed by what they are mostly made of,
    /// food, water, effect, minutes, strength, grade, style and what comes second, such as "4 meal 1 0 trout,26,6,Warming,9,2,Good,Fried,root". Old ones end after the minutes. Relics have a - there, and then their traits: "5 bow 1 0 - Taut,Quick".
    /// Finds have what they are made of after that: "5 found_blade 1 0 - None 0204030102000105078A40207F0C11".
    /// </summary>
    private static string Write(SavedStack[] stacks) =>
        string.Join(';', stacks.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Slot} {s.Item} {s.Count} {s.Wear}{(s.Meal is { } m ? $" {m.Main},{m.Food},{m.Water},{m.Effect},{m.Minutes},{m.Strength},{m.Grade},{m.Style},{m.Side}" : "")}{(s.Traits == Trait.None && !s.Find.Made ? "" : (s.Meal == null ? " - " : " ") + s.Traits.ToString().Replace(", ", ","))}{(s.Find.Made ? " " + s.Find.ToText() : "")}")));

    private static SavedMeal ReadMeal(string text)
    {
        string[] f = text.Split(',');
        return new SavedMeal(f[0], int.Parse(f[1], CultureInfo.InvariantCulture), int.Parse(f[2], CultureInfo.InvariantCulture),
            Enum.TryParse<Effect>(f[3], out var effect) ? effect : throw new FormatException(), int.Parse(f[4], CultureInfo.InvariantCulture),
            f.Length < 9 ? 2 : int.Parse(f[5], CultureInfo.InvariantCulture), f.Length < 9 ? Grade.None : Enum.TryParse<Grade>(f[6], out var grade) ? grade : throw new FormatException(),
            f.Length < 9 ? Style.None : Enum.TryParse<Style>(f[7], out var style) ? style : throw new FormatException(), f.Length < 9 ? "" : f[8]);
    }

    private static Trait ReadTraits(string text) => !char.IsAsciiLetter(text[0]) ? throw new FormatException()
        : Enum.TryParse<Trait>(text, out var traits) ? traits : throw new FormatException();

    private static SavedStack[] ReadStacks(string text)
    {
        try
        {
            return [.. text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split(' ')).Select(f =>
                new SavedStack(int.Parse(f[0], CultureInfo.InvariantCulture), f[1], int.Parse(f[2], CultureInfo.InvariantCulture), int.Parse(f[3], CultureInfo.InvariantCulture), f.Length > 4 && f[4] != "-" ? ReadMeal(f[4]) : null, f.Length > 5 ? ReadTraits(f[5]) : Trait.None, f.Length > 6 ? Find.Parse(f[6]) : default))];
        }
        catch (Exception e) when (e is FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"Saved items are damaged: \"{text}\"", e);
        }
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
        command.CommandText = "SELECT id, x, z, height, margin, owner, idle, cave FROM cellars";
        using (var r = command.ExecuteReader())
            while (r.Read())
            {
                world.Cellars.Add(new Cellar((uint)r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetFloat(3), r.GetInt32(4), (uint)r.GetInt64(7)));
                if (r.GetString(5) is { Length: > 0 } owner)
                    world.CellarOwners.Add(((uint)r.GetInt64(0), owner));
                if (r.GetInt64(6) is > 0 and var idle)
                    world.IdleCellars.Add(((uint)r.GetInt64(0), idle));
            }
        command.CommandText = "SELECT cellar, x, z, stones, at FROM rock";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Rock.Add(new SavedRock((uint)r.GetInt64(0), new RockCell((sbyte)r.GetInt32(1), (sbyte)r.GetInt32(2)), r.IsDBNull(3) ? null : r.GetDouble(3), r.GetInt64(4)));
        command.CommandText = $"SELECT {PlayerColumns} FROM players";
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
                }, r.IsDBNull(12) ? float.NaN : r.GetFloat(12), ReadStacks(r.GetString(13)),
                    r.GetString(14).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    new Vitals { Health = r.GetFloat(15), Food = r.GetFloat(16), Water = r.GetFloat(17), Exposure = r.GetFloat(18), WetFor = r.GetFloat(19), Effect = (Effect)r.GetByte(20), EffectFor = r.GetFloat(21), Strength = r.GetByte(22) },
                    new Sleep(r.GetInt64(23), (SleepFate)r.GetByte(24), (DeathCause)r.GetByte(25), r.GetString(26)), r.GetInt64(27), Powers.Parse(r.GetString(28)), r.GetInt64(29), Job.Load(r.GetString(30)), (Figure)r.GetByte(31), r.GetString(32), Guise.Parse(r.GetString(33))));
        command.CommandText = "SELECT id, kind, x, y, z, turn, resting, contents, details, burns, island, owner, health FROM objects ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Objects.Add(new SavedObject((uint)r.GetInt64(0),
                    ObjectForm.From((byte)r.GetInt32(1), (uint)r.GetInt64(8)) ?? throw new InvalidDataException($"Saved object {r.GetInt64(0)} is damaged."),
                    new ObjectPose(new Vector3(r.GetFloat(2), r.GetFloat(3), r.GetFloat(4)), PackedRotation.Unpack((uint)r.GetInt64(5))),
                    r.GetBoolean(6), ReadStacks(r.GetString(7)), r.GetInt64(9), (ushort)r.GetInt32(10), r.GetString(11), r.GetFloat(12)));
        command.CommandText = "SELECT x, z, rooted, finds FROM gone_props";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.GoneProps.Add((r.GetInt32(0), r.GetInt32(1), new GoneProps((ulong)r.GetInt64(2), (ulong)r.GetInt64(3))));
        command.CommandText = "SELECT x, z, spot, ready FROM plants";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Plants.Add((new PropId(r.GetInt16(0), r.GetInt16(1), r.GetByte(2)), r.GetInt64(3)));
        command.CommandText = "SELECT x, z, item, planted, owner FROM crops";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Crops.Add(new SavedCrop(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetInt64(3), r.GetString(4)));
        command.CommandText = "SELECT x, z, spot, kind, dx, dz, grown, y, planted FROM trees";
        using (var r = command.ExecuteReader())
            while (r.Read())
            {
                var id = new PropId(r.GetInt16(0), r.GetInt16(1), r.GetByte(2));
                var tree = new NewTree(id.Index, (PropKind)r.GetByte(3), r.GetByte(4), r.GetByte(5), r.GetBoolean(6), r.GetFloat(7));
                world.Trees.Add(new SavedTree(id, tree.Valid ? tree : throw new InvalidDataException($"The saved tree {id} is damaged."), r.GetInt64(8)));
            }
        command.CommandText = "SELECT a, b FROM meetings";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Meetings.Add((r.GetString(0), r.GetString(1)));
        // No name has a line break in it.
        command.CommandText = "SELECT id, name, members FROM clans";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Clans.Add(new SavedClan((uint)r.GetInt64(0), r.GetString(1), r.GetString(2).Split((char)10)));
        command.CommandText = "SELECT id, x, y, z, yaw FROM buildings";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Buildings.Add(new SavedBuilding((uint)r.GetInt64(0), new Vector3(r.GetFloat(1), r.GetFloat(2), r.GetFloat(3)), r.GetFloat(4)));
        command.CommandText = "SELECT id, building, item, x, level, z, turn, open, shallow, owner, placed, chest, worn, sleeper, burns FROM pieces ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Pieces.Add(new SavedPiece((uint)r.GetInt64(0), (uint)r.GetInt64(1), r.GetString(2),
                    new Place(r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6)), r.GetBoolean(7), r.GetBoolean(8),
                    r.GetString(9), r.GetInt64(10), ReadStacks(r.GetString(11)), r.GetDouble(12), r.GetString(13), r.GetDouble(14)));
        command.CommandText = "SELECT id, building, owner, x, y, z, yaw, tied, empty FROM ships ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                (world.Ships ??= []).Add(new SavedShip((ushort)r.GetInt32(0), (uint)r.GetInt64(1), r.GetString(2), new Vector3(r.GetFloat(3), r.GetFloat(4), r.GetFloat(5)), r.GetFloat(6), r.GetInt32(7), r.GetDouble(8)));
        command.CommandText = "SELECT owner, friend FROM allowed";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Allowances.Add((r.GetString(0), r.GetString(1), true));
        command.CommandText = "SELECT value FROM facts WHERE name = 'land'";
        if (command.ExecuteScalar() is string land)
            world.LandId = ulong.Parse(land, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        command.CommandText = "SELECT value FROM facts WHERE name = 'caves'";
        world.CavesPlaced = command.ExecuteScalar() != null;
        command.CommandText = "SELECT value FROM facts WHERE name = 'kitchen'";
        if (command.ExecuteScalar() is string kitchen)
            world.Kitchen = ulong.Parse(kitchen, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        command.CommandText = "SELECT name, identity, address, reason, by, at, until FROM bans";
        using (var r = command.ExecuteReader())
            while (r.Read())
                (world.Bans ??= []).Add(new SavedBan(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt64(6)));
        command.CommandText = "SELECT at, by, what FROM (SELECT * FROM deeds ORDER BY id DESC LIMIT 100) ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Deeds.Add(new SavedDeed(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        command.CommandText = "SELECT id, at, by, about, kind, note, x, y, z, happened FROM reports ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                (world.Reports ??= []).Add(new SavedReport((uint)r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), (ReportKind)r.GetInt32(4), r.GetString(5),
                    new Vector3(r.GetFloat(6), r.GetFloat(7), r.GetFloat(8)), r.GetString(9)));
        command.CommandText = "SELECT id, at, name, how, x, y, z, items, bag, given FROM losses ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                world.Losses.Add(new SavedLoss((uint)r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), new Vector3(r.GetFloat(4), r.GetFloat(5), r.GetFloat(6)),
                    ReadStacks(r.GetString(7)), [.. r.GetString(8).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(b => uint.Parse(b, CultureInfo.InvariantCulture)).Where(b => b != 0)], r.GetBoolean(9)));
        command.CommandText = "SELECT value FROM facts WHERE name = 'watched'";
        if (command.ExecuteScalar() is string watched)
            world.Watched = JsonSerializer.Deserialize<Dictionary<string, long>>(watched);
        command.CommandText = "SELECT value FROM facts WHERE name = 'next_island'";
        if (command.ExecuteScalar() is string next)
            world.NextIsland = ushort.Parse(next, CultureInfo.InvariantCulture);
        command.CommandText = "SELECT id, seed, secret, x, y, z, vx, vy, vz, radius, wind, finds, plants, stocked, puzzle, open, falls FROM islands ORDER BY id";
        using (var r = command.ExecuteReader())
            while (r.Read())
                (world.Islands ??= []).Add(new SavedIsland((ushort)r.GetInt32(0), (uint)r.GetInt64(1), (ulong)r.GetInt64(2), new Vector3(r.GetFloat(3), r.GetFloat(4), r.GetFloat(5)),
                    new Vector3(r.GetFloat(6), r.GetFloat(7), r.GetFloat(8)), r.GetFloat(9), r.GetFloat(10),
                    new GoneProps(0, (ulong)r.GetInt64(11), (ulong)r.GetInt64(12)), r.GetBoolean(13), r.IsDBNull(14) ? null : r.GetFieldValue<byte[]>(14), r.GetBoolean(15), r.IsDBNull(16) ? null : r.GetInt32(16)));
        // Not a column, so that worlds with and without it can be opened alike.
        command.CommandText = "SELECT value FROM facts WHERE name = 'held_islands'";
        if (world.Islands != null && command.ExecuteScalar() is string held && JsonSerializer.Deserialize<Dictionary<ushort, int>>(held) is { Count: > 0 } ticks)
            world.Islands = [.. world.Islands.Select(i => i with { HeldFor = ticks.GetValueOrDefault(i.Id) })];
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
                {
                    WriteWithRetries(changes);
                    CopyIfDue();
                }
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
            Run("INSERT OR REPLACE INTO cellars VALUES ($a, $b, $c, $d, $e, '', 0, $f)", ("$a", c.Id), ("$b", c.X), ("$c", c.Z), ("$d", c.Height), ("$e", c.Margin), ("$f", c.Cave));
        foreach (var (cellar, height) in changes.LiftedCellars)
            Run("UPDATE cellars SET height = $b WHERE id = $a", ("$a", cellar), ("$b", height));
        foreach (var (cellar, owner) in changes.CellarOwners)
            Run("UPDATE cellars SET owner = $b WHERE id = $a", ("$a", cellar), ("$b", owner));
        foreach (var (cellar, seconds) in changes.IdleCellars)
            Run("UPDATE cellars SET idle = $b WHERE id = $a", ("$a", cellar), ("$b", seconds));
        foreach (var k in changes.Rock)
            Run("INSERT OR REPLACE INTO rock VALUES ($a, $b, $c, $d, $e)", ("$a", k.Cellar), ("$b", (int)k.Cell.X), ("$c", (int)k.Cell.Z), ("$d", (object?)k.Stones ?? DBNull.Value), ("$e", k.At));
        foreach (var p in changes.Players)
        {
            var s = p.State;
            var v = p.Vitals ?? new Vitals();
            Run($"INSERT OR REPLACE INTO players (key, {PlayerColumns}) VALUES ($key, $name, $start, $frame, $x, $y, $z, $vx, $vy, $vz, $facing, $flags, $stamina, $ground, $pack, $known, $health, $food, $water, $exposure, $wet, $effect, $effectFor, $effectStrength, $slept, $fate, $cause, $by, $bed, $powers, $clan, $jobs, $figure, $identity, $look)",
                ("$key", PlayerRecord.KeyOf(p.Name)), ("$name", p.Name), ("$start", p.Start), ("$frame", s.Frame),
                ("$x", s.Position.X), ("$y", s.Position.Y), ("$z", s.Position.Z),
                ("$vx", s.Velocity.X), ("$vy", s.Velocity.Y), ("$vz", s.Velocity.Z),
                ("$facing", s.Facing), ("$flags", (int)s.Flags), ("$stamina", s.Stamina),
                ("$ground", float.IsNaN(p.Ground) ? DBNull.Value : p.Ground), ("$pack", Write(p.Pack)),
                ("$known", string.Join(' ', p.Known ?? [])), ("$health", v.Health), ("$food", v.Food), ("$water", v.Water), ("$exposure", v.Exposure), ("$wet", v.WetFor),
                ("$effect", (int)v.Effect), ("$effectFor", v.EffectFor), ("$effectStrength", v.Strength),
                ("$slept", p.Sleep.Since), ("$fate", (int)p.Sleep.Fate), ("$cause", (int)p.Sleep.Cause), ("$by", p.Sleep.By ?? ""), ("$bed", p.BedReady), ("$powers", p.Powers.ToString()), ("$clan", p.ClanReady), ("$jobs", Job.Save(p.Jobs ?? [])), ("$figure", (int)p.Figure), ("$identity", p.Identity), ("$look", p.Guise?.ToString() ?? ""));
        }
        foreach (uint id in changes.GoneObjects)
            Run("DELETE FROM objects WHERE id = $a", ("$a", id));
        foreach (var o in changes.Objects)
            Run("INSERT OR REPLACE INTO objects VALUES ($a, $b, $x, $y, $z, $turn, $resting, $contents, $details, $burns, $island, $owner, $health)",
                ("$owner", o.Owner), ("$health", o.Health), ("$burns", o.Burns), ("$island", (int)o.Island), ("$details", o.Form.Details), ("$a", o.Id), ("$b", (int)o.Form.Kind), ("$x", o.Pose.Position.X), ("$y", o.Pose.Position.Y), ("$z", o.Pose.Position.Z),
                ("$turn", PackedRotation.Pack(o.Pose.Rotation)), ("$resting", o.Resting), ("$contents", Write(o.Contents)));
        foreach (var (x, z, gone) in changes.GoneProps)
            Run("INSERT OR REPLACE INTO gone_props VALUES ($a, $b, $c, $d)", ("$a", x), ("$b", z), ("$c", (long)gone.Rooted), ("$d", (long)gone.Finds));
        foreach (var (id, ready) in changes.Plants)
            if (ready == 0)
                Run("DELETE FROM plants WHERE x = $a AND z = $b AND spot = $c", ("$a", id.TileX), ("$b", id.TileZ), ("$c", id.Index));
            else
                Run("INSERT OR REPLACE INTO plants VALUES ($a, $b, $c, $d)", ("$a", id.TileX), ("$b", id.TileZ), ("$c", id.Index), ("$d", ready));
        foreach (var (x, z) in changes.GoneCrops)
            Run("DELETE FROM crops WHERE x = $a AND z = $b", ("$a", x), ("$b", z));
        foreach (var c in changes.Crops)
            Run("INSERT OR REPLACE INTO crops VALUES ($a, $b, $c, $d, $e)", ("$a", c.X), ("$b", c.Z), ("$c", c.Item), ("$d", c.Planted), ("$e", c.Owner));
        foreach (var (id, tree, planted) in changes.Trees)
            if (tree is { } t)
                Run("INSERT OR REPLACE INTO trees VALUES ($a, $b, $c, $kind, $dx, $dz, $grown, $y, $planted)", ("$a", id.TileX), ("$b", id.TileZ), ("$c", id.Index),
                    ("$kind", (int)t.Kind), ("$dx", t.Dx), ("$dz", t.Dz), ("$grown", t.Grown), ("$y", t.Y), ("$planted", planted));
            else
                Run("DELETE FROM trees WHERE x = $a AND z = $b AND spot = $c", ("$a", id.TileX), ("$b", id.TileZ), ("$c", id.Index));
        foreach (var (a, b) in changes.Meetings)
            Run("INSERT OR IGNORE INTO meetings VALUES ($a, $b)", ("$a", a), ("$b", b));
        if (changes.Bans is { } bans)
        {
            Run("DELETE FROM bans");
            foreach (var b in bans)
                Run("INSERT INTO bans VALUES ($a, $b, $c, $d, $e, $f, $g)", ("$a", b.Name), ("$b", b.Identity), ("$c", b.Address), ("$d", b.Reason), ("$e", b.By), ("$f", b.At), ("$g", b.Until));
        }
        foreach (var d in changes.Deeds)
            Run("INSERT INTO deeds (at, by, what) VALUES ($a, $b, $c)", ("$a", d.At), ("$b", d.By), ("$c", d.What));
        if (changes.Reports is { } reports)
        {
            Run("DELETE FROM reports");
            foreach (var s in reports)
                Run("INSERT INTO reports VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j)", ("$a", s.Id), ("$b", s.At), ("$c", s.By), ("$d", s.About), ("$e", (int)s.Kind), ("$f", s.Note),
                    ("$g", s.Place.X), ("$h", s.Place.Y), ("$i", s.Place.Z), ("$j", s.Happened));
        }
        foreach (var l in changes.Losses)
            Run("INSERT OR REPLACE INTO losses VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j)", ("$a", l.Id), ("$b", l.At), ("$c", l.Name), ("$d", l.How), ("$e", l.Place.X), ("$f", l.Place.Y),
                ("$g", l.Place.Z), ("$h", Write(l.Items)), ("$i", string.Join(',', l.Bags)), ("$j", l.Given));
        if (changes.Losses.Count > 0)
            Run("DELETE FROM losses WHERE id < $a", ("$a", changes.LossesFrom));
        foreach (var c in changes.Clans)
            if (c.Members.Length == 0)
                Run("DELETE FROM clans WHERE id = $a", ("$a", c.Id));
            else
                Run("INSERT OR REPLACE INTO clans VALUES ($a, $b, $c)", ("$a", c.Id), ("$b", c.Name), ("$c", string.Join((char)10, c.Members)));
        foreach (uint id in changes.GonePieces)
            Run("DELETE FROM pieces WHERE id = $a", ("$a", id));
        foreach (uint id in changes.GoneBuildings)
            Run("DELETE FROM buildings WHERE id = $a", ("$a", id));
        foreach (var b in changes.Buildings)
            Run("INSERT OR REPLACE INTO buildings VALUES ($a, $x, $y, $z, $yaw)", ("$a", b.Id), ("$x", b.Origin.X), ("$y", b.Origin.Y), ("$z", b.Origin.Z), ("$yaw", b.Yaw));
        foreach (var p in changes.Pieces)
            Run("INSERT OR REPLACE INTO pieces VALUES ($a, $b, $item, $x, $level, $z, $turn, $open, $shallow, $owner, $placed, $chest, $worn, $sleeper, $burns)",
                ("$a", p.Id), ("$b", p.Building), ("$item", p.Item), ("$x", p.At.X), ("$level", p.At.Level), ("$z", p.At.Z), ("$turn", p.At.Turn),
                ("$open", p.Open), ("$shallow", p.Shallow), ("$owner", p.Owner), ("$placed", p.Placed), ("$chest", Write(p.Chest)), ("$worn", p.Worn), ("$sleeper", p.Sleeper), ("$burns", p.Burns));
        if (changes.Ships is { } ships)
        {
            Run("DELETE FROM ships");
            foreach (var s in ships)
                Run("INSERT INTO ships VALUES ($a, $b, $c, $x, $y, $z, $yaw, $tied, $empty)", ("$a", s.Id), ("$b", s.Building), ("$c", s.Owner), ("$x", s.At.X), ("$y", s.At.Y), ("$z", s.At.Z),
                    ("$yaw", s.Yaw), ("$tied", s.Tied), ("$empty", s.Empty));
        }
        foreach (var (owner, friend, allowed) in changes.Allowances)
            Run(allowed ? "INSERT OR IGNORE INTO allowed VALUES ($a, $b)" : "DELETE FROM allowed WHERE owner = $a AND friend = $b", ("$a", owner), ("$b", friend));
        if (changes.Islands is { } islands)
        {
            Run("DELETE FROM islands");
            Run("INSERT OR REPLACE INTO facts VALUES ('held_islands', $a)", ("$a", JsonSerializer.Serialize(islands.Where(i => i.HeldFor > 0).ToDictionary(i => i.Id, i => i.HeldFor))));
            foreach (var i in islands)
                Run("INSERT INTO islands VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k, $l, $m, $n, $o, $p, $q)", ("$a", i.Id), ("$b", i.Seed), ("$c", (long)i.Secret), ("$d", i.At.X), ("$e", i.At.Y), ("$f", i.At.Z),
                    ("$g", i.Velocity.X), ("$h", i.Velocity.Y), ("$i", i.Velocity.Z), ("$j", i.Radius), ("$k", i.Wind),
                    ("$l", (long)i.Gone.Finds), ("$m", (long)i.Gone.Plants), ("$n", i.Stocked), ("$o", (object?)i.Puzzle ?? DBNull.Value), ("$p", i.Open), ("$q", (object?)i.FallsIn ?? DBNull.Value));
            Run("INSERT OR REPLACE INTO facts VALUES ('next_island', $a)", ("$a", changes.NextIsland.ToString(CultureInfo.InvariantCulture)));
        }
        if (changes.CavesPlaced)
            Run("INSERT OR REPLACE INTO facts VALUES ('caves', 'placed')");
        if (changes.Kitchen != 0)
            Run("INSERT OR REPLACE INTO facts VALUES ('kitchen', $a)", ("$a", changes.Kitchen.ToString("x16", CultureInfo.InvariantCulture)));
        if (changes.Watched is { } watched)
            Run("INSERT OR REPLACE INTO facts VALUES ('watched', $a)", ("$a", JsonSerializer.Serialize(watched)));
        if (changes.LandId != 0)
            Run("INSERT OR REPLACE INTO facts VALUES ('land', $a)", ("$a", changes.LandId.ToString("x16", CultureInfo.InvariantCulture)));
        transaction.Commit();
    }

    private void Run(string sql, params (string Name, object Value)[] values)
    {
        using var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            // The database refuses these without saying what it was.
            if (value is float.NaN or double.NaN)
                throw new InvalidOperationException($"{name} is not a number in: {sql} ({string.Join(", ", values.Select(v => $"{v.Name} {(v.Value is byte[] b ? $"{b.Length} bytes" : v.Value)}"))})");
            command.Parameters.AddWithValue(name, value);
        }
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
