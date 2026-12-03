using System.Globalization;
using ConvertStudio.Core.Logging;
using Microsoft.Data.Sqlite;

namespace ConvertStudio.Core.History;

public enum HistoryStatus { Completed, Failed, Cancelled }

/// <summary>One history row. Contains names, sizes and settings only, never file contents.</summary>
public sealed record HistoryEntry
{
    public long Id { get; init; }
    public required string SourcePath { get; init; }
    public string? OutputPath { get; init; }
    public required string SourceFormat { get; init; }
    public required string TargetFormat { get; init; }
    public required DateTimeOffset CompletedAt { get; init; }
    public long SourceSize { get; init; }
    public long? OutputSize { get; init; }
    public HistoryStatus Status { get; init; }
    public string? ErrorMessage { get; init; }
    public string? Settings { get; init; }
    public double DurationSeconds { get; init; }
    public bool IsCompression { get; init; }

    public string SourceName => Path.GetFileName(SourcePath);
    public string? OutputName => OutputPath is null ? null : Path.GetFileName(OutputPath);
    public string? OutputFolder => OutputPath is null ? null : Path.GetDirectoryName(OutputPath);
}

/// <summary>
/// SQLite-backed local history. All queries are parameterised. If the database is damaged it is set aside
/// (renamed) and a new one is created, so a corrupt file can never stop the app from starting.
/// </summary>
public sealed class HistoryStore : IDisposable
{
    private const int SchemaVersion = 1;
    private const int MaxRows = 5000;

    private readonly string _path;
    private readonly Lock _gate = new();
    private SqliteConnection? _connection;

    public HistoryStore(string appDataRoot)
    {
        _path = Path.Combine(appDataRoot, "history.db");
    }

    public event Action? Changed;

    public bool RecoveredFromCorruption { get; private set; }

    private SqliteConnection Connection
    {
        get
        {
            if (_connection is not null) return _connection;
            try
            {
                _connection = Open();
            }
            catch (SqliteException e)
            {
                AppLog.Error("History database could not be opened; starting a new one.", e);
                SqliteConnection.ClearAllPools();
                try { File.Move(_path, _path + $".corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}", true); } catch (IOException) { }
                RecoveredFromCorruption = true;
                _connection = Open();
            }
            return _connection;
        }
    }

    private SqliteConnection Open()
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = _path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        try
        {
            c.Open();
            using var check = c.CreateCommand();
            check.CommandText = "PRAGMA quick_check;";
            var result = check.ExecuteScalar() as string;
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new SqliteException("History database failed integrity check.", 11);
        }
        catch
        {
            // Release the file handle so the damaged database can be moved aside.
            c.Dispose();
            throw;
        }
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source_path TEXT NOT NULL,
                output_path TEXT,
                source_format TEXT NOT NULL,
                target_format TEXT NOT NULL,
                completed_at TEXT NOT NULL,
                source_size INTEGER NOT NULL,
                output_size INTEGER,
                status INTEGER NOT NULL,
                error_message TEXT,
                settings TEXT,
                duration_seconds REAL NOT NULL DEFAULT 0,
                is_compression INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_history_completed ON history(completed_at DESC);
            """;
        cmd.ExecuteNonQuery();
        using var v = c.CreateCommand();
        v.CommandText = $"PRAGMA user_version = {SchemaVersion};";
        v.ExecuteNonQuery();
        return c;
    }

    public long Add(HistoryEntry e)
    {
        long id;
        lock (_gate)
        {
            using var cmd = Connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO history (source_path, output_path, source_format, target_format, completed_at, source_size,
                    output_size, status, error_message, settings, duration_seconds, is_compression)
                VALUES ($src, $out, $sf, $tf, $at, $ss, $os, $st, $err, $set, $dur, $cmp);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$src", e.SourcePath);
            cmd.Parameters.AddWithValue("$out", (object?)e.OutputPath ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sf", e.SourceFormat);
            cmd.Parameters.AddWithValue("$tf", e.TargetFormat);
            cmd.Parameters.AddWithValue("$at", e.CompletedAt.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$ss", e.SourceSize);
            cmd.Parameters.AddWithValue("$os", (object?)e.OutputSize ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$st", (int)e.Status);
            cmd.Parameters.AddWithValue("$err", (object?)Truncate(e.ErrorMessage, 500) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$set", (object?)Truncate(e.Settings, 500) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dur", e.DurationSeconds);
            cmd.Parameters.AddWithValue("$cmp", e.IsCompression ? 1 : 0);
            id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);

            using var trim = Connection.CreateCommand();
            trim.CommandText = "DELETE FROM history WHERE id NOT IN (SELECT id FROM history ORDER BY completed_at DESC LIMIT $max);";
            trim.Parameters.AddWithValue("$max", MaxRows);
            trim.ExecuteNonQuery();
        }
        Changed?.Invoke();
        return id;
    }

    public IReadOnlyList<HistoryEntry> GetRecent(int limit = 500, string? search = null)
    {
        lock (_gate)
        {
            using var cmd = Connection.CreateCommand();
            cmd.CommandText = string.IsNullOrWhiteSpace(search)
                ? "SELECT * FROM history ORDER BY completed_at DESC LIMIT $limit;"
                : "SELECT * FROM history WHERE source_path LIKE $q ESCAPE '\\' OR output_path LIKE $q ESCAPE '\\' ORDER BY completed_at DESC LIMIT $limit;";
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, MaxRows));
            if (!string.IsNullOrWhiteSpace(search))
            {
                var escaped = search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                cmd.Parameters.AddWithValue("$q", "%" + escaped + "%");
            }
            using var r = cmd.ExecuteReader();
            var list = new List<HistoryEntry>();
            while (r.Read())
            {
                list.Add(new HistoryEntry
                {
                    Id = r.GetInt64(r.GetOrdinal("id")),
                    SourcePath = r.GetString(r.GetOrdinal("source_path")),
                    OutputPath = r.IsDBNull(r.GetOrdinal("output_path")) ? null : r.GetString(r.GetOrdinal("output_path")),
                    SourceFormat = r.GetString(r.GetOrdinal("source_format")),
                    TargetFormat = r.GetString(r.GetOrdinal("target_format")),
                    CompletedAt = DateTimeOffset.TryParse(r.GetString(r.GetOrdinal("completed_at")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTimeOffset.MinValue,
                    SourceSize = r.GetInt64(r.GetOrdinal("source_size")),
                    OutputSize = r.IsDBNull(r.GetOrdinal("output_size")) ? null : r.GetInt64(r.GetOrdinal("output_size")),
                    Status = (HistoryStatus)r.GetInt32(r.GetOrdinal("status")),
                    ErrorMessage = r.IsDBNull(r.GetOrdinal("error_message")) ? null : r.GetString(r.GetOrdinal("error_message")),
                    Settings = r.IsDBNull(r.GetOrdinal("settings")) ? null : r.GetString(r.GetOrdinal("settings")),
                    DurationSeconds = r.GetDouble(r.GetOrdinal("duration_seconds")),
                    IsCompression = r.GetInt32(r.GetOrdinal("is_compression")) == 1,
                });
            }
            return list;
        }
    }

    public void Remove(long id)
    {
        lock (_gate)
        {
            using var cmd = Connection.CreateCommand();
            cmd.CommandText = "DELETE FROM history WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            using var cmd = Connection.CreateCommand();
            cmd.CommandText = "DELETE FROM history; VACUUM;";
            cmd.ExecuteNonQuery();
        }
        Changed?.Invoke();
    }

    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }
}
