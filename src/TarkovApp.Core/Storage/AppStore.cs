using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TarkovApp.Core;

/// <summary>
/// The app's own database. What came from the logs (events and read positions) and what was set by
/// hand are in separate tables: clearing and re-reading the logs never touches manual changes.
/// Safe to use from several threads.
/// </summary>
public sealed partial class AppStore : IDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS log_events (key TEXT PRIMARY KEY, data TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS log_files (path TEXT PRIMARY KEY, position INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS manual_quests (
            account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL,
            status TEXT NOT NULL, changed_at TEXT NOT NULL,
            PRIMARY KEY (account, mode, quest_id));
        CREATE TABLE IF NOT EXISTS manual_objectives (
            account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL, objective_id TEXT NOT NULL,
            done INTEGER NOT NULL, count INTEGER, changed_at TEXT NOT NULL,
            PRIMARY KEY (account, mode, quest_id, objective_id));
        CREATE TABLE IF NOT EXISTS quest_names (quest_id TEXT PRIMARY KEY, name TEXT NOT NULL, changed_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS owned_items (
            account TEXT NOT NULL, mode TEXT NOT NULL, item_id TEXT NOT NULL,
            have INTEGER NOT NULL, have_fir INTEGER NOT NULL, changed_at TEXT NOT NULL,
            PRIMARY KEY (account, mode, item_id));
        CREATE TABLE IF NOT EXISTS hideout_levels (
            account TEXT NOT NULL, mode TEXT NOT NULL, station_id TEXT NOT NULL,
            level INTEGER NOT NULL, changed_at TEXT NOT NULL,
            PRIMARY KEY (account, mode, station_id));
        """;

    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();

    private AppStore(SqliteConnection db)
    {
        _db = db;
        Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
        Execute(Schema + ScreenSchema + SuggestionSchema + StorySchema + GuideSchema + StatsSchema);
        Execute(
            "INSERT OR IGNORE INTO meta (key, value) VALUES ('id_salt', $salt)",
            ("$salt", Convert.ToHexString(RandomNumberGenerator.GetBytes(16))));
        IdSalt = Convert.FromHexString(Query("SELECT value FROM meta WHERE key = 'id_salt'", r => r.GetString(0)).Single());
    }

    /// <summary>Salt of the hashed ids in this database. It survives <see cref="ClearLogData"/>.</summary>
    public byte[] IdSalt { get; }

    public static AppStore Open(string databasePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        try
        {
            db.Open();
            return new AppStore(db);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>A reader whose ids match the ones already stored here.</summary>
    public LogReader CreateLogReader(TimeZoneInfo? timeZone = null) =>
        new(new LogReaderOptions { TimeZone = timeZone ?? TimeZoneInfo.Local, IdSalt = IdSalt });

    /// <summary>Reads what is new in the logs and stores it. Returns the number of new events.</summary>
    public int Import(LogReader reader, string gameFolder, CancellationToken cancellationToken = default)
    {
        var added = 0;
        foreach (var batch in reader.ReadNew(gameFolder, LoadPositions(), cancellationToken))
        {
            added += Save(batch);
        }

        return added;
    }

    /// <summary>Stores a batch: its events and positions together or not at all.</summary>
    public int Save(LogBatch batch)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            var added = 0;
            using (var insert = _db.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT OR IGNORE INTO log_events (key, data) VALUES ($key, $data)";
                var key = insert.Parameters.Add("$key", SqliteType.Text);
                var data = insert.Parameters.Add("$data", SqliteType.Text);
                foreach (var e in batch.Events)
                {
                    key.Value = e.Key;
                    data.Value = JsonSerializer.Serialize(e);
                    added += insert.ExecuteNonQuery();
                }
            }

            foreach (var (path, position) in batch.Positions)
            {
                using var upsert = _db.CreateCommand();
                upsert.Transaction = transaction;
                upsert.CommandText = "INSERT INTO log_files (path, position) VALUES ($path, $position) "
                    + "ON CONFLICT (path) DO UPDATE SET position = excluded.position";
                upsert.Parameters.AddWithValue("$path", path);
                upsert.Parameters.AddWithValue("$position", position);
                upsert.ExecuteNonQuery();
            }

            transaction.Commit();
            return added;
        }
    }

    public IReadOnlyList<GameEvent> LoadEvents() =>
        Query("SELECT data FROM log_events", r => JsonSerializer.Deserialize<GameEvent>(r.GetString(0))!);

    public Dictionary<string, long> LoadPositions() =>
        Query("SELECT path, position FROM log_files", r => (Path: r.GetString(0), Position: r.GetInt64(1)))
            .ToDictionary(r => r.Path, r => r.Position, StringComparer.Ordinal);

    /// <summary>
    /// Forgets everything read from the logs, so that the next read starts from the beginning. Stop a
    /// running <see cref="LogWatcher"/> first: it keeps its own positions.
    /// </summary>
    public void ClearLogData() => Execute("BEGIN; DELETE FROM log_events; DELETE FROM log_files; COMMIT;");

    public string? GetSetting(string key) =>
        Query("SELECT value FROM settings WHERE key = $key", r => r.GetString(0), ("$key", key)).SingleOrDefault();

    public void SetSetting(string key, string? value)
    {
        if (value is null)
        {
            Execute("DELETE FROM settings WHERE key = $key", ("$key", key));
            return;
        }

        Execute(
            "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
            ("$key", key),
            ("$value", value));
    }

    /// <summary>Sets a status by hand; null removes the manual change.</summary>
    public void SetQuestStatus(string? account, string mode, string questId, QuestStatus? status, DateTimeOffset changedAt)
    {
        if (status is null)
        {
            // also one made before any account was known, or it would come back
            Execute(
                "DELETE FROM manual_quests WHERE mode = $mode AND quest_id = $quest AND account IN ($account, '')",
                ("$account", account ?? string.Empty),
                ("$mode", mode),
                ("$quest", questId));
            return;
        }

        Execute(
            "INSERT INTO manual_quests (account, mode, quest_id, status, changed_at) VALUES ($account, $mode, $quest, $status, $at) "
            + "ON CONFLICT (account, mode, quest_id) DO UPDATE SET status = excluded.status, changed_at = excluded.changed_at",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$quest", questId),
            ("$status", status.Value.ToString()),
            ("$at", Stamp(changedAt)));
    }

    public void SetObjective(
        string? account,
        string mode,
        string questId,
        string objectiveId,
        bool done,
        int? count,
        DateTimeOffset changedAt) =>
        Execute(
            "INSERT INTO manual_objectives (account, mode, quest_id, objective_id, done, count, changed_at) "
            + "VALUES ($account, $mode, $quest, $objective, $done, $count, $at) "
            + "ON CONFLICT (account, mode, quest_id, objective_id) "
            + "DO UPDATE SET done = excluded.done, count = excluded.count, changed_at = excluded.changed_at",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$quest", questId),
            ("$objective", objectiveId),
            ("$done", done),
            ("$count", count),
            ("$at", Stamp(changedAt)));

    public ManualData LoadManual() => new(
        Query(
            "SELECT account, mode, quest_id, status, changed_at FROM manual_quests",
            r => new ManualQuestStatus(
                r.GetString(0), r.GetString(1), r.GetString(2), Enum.Parse<QuestStatus>(r.GetString(3)), Time(r.GetString(4)))),
        Query(
            "SELECT account, mode, quest_id, objective_id, done, count, changed_at FROM manual_objectives",
            r => new ManualObjective(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4),
                r.IsDBNull(5) ? null : r.GetInt32(5), Time(r.GetString(6)))));

    /// <summary>A name given by hand to a quest the quest data does not know; empty removes it.</summary>
    public void SetQuestName(string questId, string? name, DateTimeOffset changedAt)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            Execute("DELETE FROM quest_names WHERE quest_id = $quest", ("$quest", questId));
            return;
        }

        Execute(
            "INSERT INTO quest_names (quest_id, name, changed_at) VALUES ($quest, $name, $at) "
            + "ON CONFLICT (quest_id) DO UPDATE SET name = excluded.name, changed_at = excluded.changed_at",
            ("$quest", questId),
            ("$name", name.Trim()),
            ("$at", Stamp(changedAt)));
    }

    public Dictionary<string, string> LoadQuestNames() =>
        Query("SELECT quest_id, name FROM quest_names", r => (Id: r.GetString(0), Name: r.GetString(1)))
            .ToDictionary(r => r.Id, r => r.Name, StringComparer.Ordinal);

    public void Dispose() => _db.Dispose();

    private static string Stamp(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Time(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private SqliteCommand Command(string sql, (string Name, object? Value)[] parameters)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private void Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            using var command = Command(sql, parameters);
            command.ExecuteNonQuery();
        }
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> row, params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            using var command = Command(sql, parameters);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read())
            {
                rows.Add(row(reader));
            }

            return rows;
        }
    }
}
