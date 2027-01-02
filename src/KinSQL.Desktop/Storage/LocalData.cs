using System.Text.Json;
using System.Text.Json.Serialization;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Ssh;
using Microsoft.Data.Sqlite;

namespace KinSQL.Desktop.Storage;

public enum DatabaseEnvironment { Development, Staging, Production }

/// <summary>A saved connection. The password is never here.</summary>
public sealed record Profile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public string Provider { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; }
    public string User { get; init; } = "";
    public string Database { get; init; } = "";
    public Encryption Encryption { get; init; } = Encryption.Required;
    public DatabaseEnvironment Environment { get; init; }
    public ProfileOptions Options { get; init; } = new();
    /// <summary>When it was connected for the last time.</summary>
    public DateTimeOffset? LastUsed { get; init; }
}

/// <summary>
/// What only some connections have. It is saved as JSON. With "set", what is not in the JSON keeps the value
/// that is written here. With "init" it would be null.
/// </summary>
public sealed record ProfileOptions
{
    /// <summary>The SSH servers on the way to the database, in the order in which they are reached.</summary>
    public IReadOnlyList<SshHop> Hops { get; set; } = [];
    public string AuthorityFile { get; set; } = "";
    public string CertificateFile { get; set; } = "";
    public string KeyFile { get; set; } = "";
    /// <summary>Only for development. The other ones are always read-only when KinSQL starts.</summary>
    public bool CanWrite { get; set; }
    /// <summary>Asks before each change also if it is not production, where it always asks.</summary>
    public bool ConfirmsWrites { get; set; }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(ProfileOptions))]
internal sealed partial class ProfileJson : JsonSerializerContext;

/// <summary>A copy that was made from this computer. The file is of the user, and it could be moved or deleted.</summary>
public sealed record BackupEntry(string Id, string ConnectionId, string Database, string Path, string Content, DateTimeOffset Created, long Bytes);

public sealed record Draft(string Id, string ConnectionId, string Schema, string Title, string Text, int Caret);

public sealed record HistoryEntry(string ConnectionId, string Connection, string Schema, string Text, DateTimeOffset Started, TimeSpan Elapsed, long Rows, string Outcome)
{
    public string User { get; init; } = "";
    /// <summary>How long the first row took, if there was one.</summary>
    public TimeSpan? FirstRow { get; init; }
    public long Id { get; init; }
}

/// <summary>A piece of SQL to write again.</summary>
/// <param name="Provider">The only engine that it is for, or empty.</param>
public sealed record Snippet(string Id, string Name, string Provider, string Text);

public sealed record SavedQuery(string Id, string Name, string ConnectionId, string Text);

/// <summary>The local data was made by a later version, so it is not touched.</summary>
public sealed class NewerDataException() : Exception("The local data was made by a later version of KinSQL.");

/// <summary>
/// What KinSQL remembers in this computer: connections, open tabs, saved queries, snippets and history. Its
/// methods can be called from any thread.
/// </summary>
public sealed class LocalData : IDisposable
{
    private const int MaxHistory = 5000;
    private const int MaxHistoryText = 100_000;

    // Each one takes the data from its position to the next version. They are never changed.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE connections (id TEXT PRIMARY KEY, name TEXT NOT NULL, provider TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL,
            user TEXT NOT NULL, database TEXT NOT NULL, encryption TEXT NOT NULL, environment TEXT NOT NULL) STRICT;
        CREATE TABLE tabs (id TEXT PRIMARY KEY, connection_id TEXT NOT NULL, schema TEXT NOT NULL, title TEXT NOT NULL, text TEXT NOT NULL,
            caret INTEGER NOT NULL, position INTEGER NOT NULL DEFAULT 0) STRICT;
        CREATE TABLE history (id INTEGER PRIMARY KEY, connection_id TEXT NOT NULL, connection TEXT NOT NULL, schema TEXT NOT NULL, text TEXT NOT NULL,
            started INTEGER NOT NULL, milliseconds INTEGER NOT NULL, rows INTEGER NOT NULL, outcome TEXT NOT NULL) STRICT;
        CREATE TABLE saved_queries (id TEXT PRIMARY KEY, name TEXT NOT NULL, connection_id TEXT NOT NULL, text TEXT NOT NULL) STRICT;
        """,
        """
        ALTER TABLE connections ADD COLUMN options TEXT NOT NULL DEFAULT '{}';
        CREATE TABLE ssh_hosts (host TEXT NOT NULL, port INTEGER NOT NULL, type TEXT NOT NULL, key TEXT NOT NULL, PRIMARY KEY (host, port, type)) STRICT;
        """,
        """
        CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK (id = 1), value TEXT NOT NULL) STRICT;
        ALTER TABLE connections ADD COLUMN last_used INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE history ADD COLUMN user TEXT NOT NULL DEFAULT '';
        ALTER TABLE history ADD COLUMN first_row INTEGER NOT NULL DEFAULT -1;
        """,
        """
        CREATE TABLE backups (id TEXT PRIMARY KEY, connection_id TEXT NOT NULL, database TEXT NOT NULL, path TEXT NOT NULL, content TEXT NOT NULL,
            created INTEGER NOT NULL, bytes INTEGER NOT NULL) STRICT;
        """,
        """
        CREATE TABLE snippets (id TEXT PRIMARY KEY, name TEXT NOT NULL, provider TEXT NOT NULL, text TEXT NOT NULL) STRICT;
        """,
    ];

    private readonly SqliteConnection _connection;
    private readonly Lock _lock = new();
    private readonly FileStream? _tabsLock;

    /// <param name="folder">Only the user should be able to read it.</param>
    public LocalData(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, "kinsql.db"),
            Pooling = false,
            DefaultTimeout = 5,
        }.ConnectionString);
        try
        {
            _connection.Open();
            Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA secure_delete = ON; PRAGMA trusted_schema = OFF");
            Migrate();
            _tabsLock = TryLock(Path.Combine(folder, "tabs.lock"));
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>Another KinSQL that is open has the tabs, so this one does not restore nor save them.</summary>
    public bool OwnsTabs => _tabsLock != null;

    public static string DefaultFolder
    {
        get
        {
            if (Environment.GetEnvironmentVariable("KINSQL_DATA") is { Length: > 0 } chosen) return chosen;
            // In Windows the installer uses the local folder, and deletes it when it is uninstalled.
            var folder = OperatingSystem.IsWindows() ? Environment.SpecialFolder.ApplicationData : Environment.SpecialFolder.LocalApplicationData;
            return Path.Combine(Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create), "KinSQL");
        }
    }

    private static FileStream? TryLock(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void Migrate()
    {
        using var transaction = _connection.BeginTransaction();
        int version;
        using (var command = Command("PRAGMA user_version")) version = (int)(long)command.ExecuteScalar()!;
        if (version > Migrations.Length) throw new NewerDataException();
        for (; version < Migrations.Length; version++) Execute(Migrations[version]);
        Execute($"PRAGMA user_version = {version}");
        transaction.Commit();
    }

    public IReadOnlyList<Profile> Profiles() => Read("SELECT id, name, provider, host, port, user, database, encryption, environment, options, last_used FROM connections ORDER BY name COLLATE NOCASE", [],
        r => new Profile
        {
            Id = r.GetString(0),
            Name = r.GetString(1),
            Provider = r.GetString(2),
            Host = r.GetString(3),
            Port = r.GetInt32(4),
            User = r.GetString(5),
            Database = r.GetString(6),
            // What is not known is taken as the safest one.
            Encryption = Enum.TryParse<Encryption>(r.GetString(7), out var encryption) ? encryption : Encryption.Verified,
            Environment = Enum.TryParse<DatabaseEnvironment>(r.GetString(8), out var environment) ? environment : DatabaseEnvironment.Production,
            Options = JsonSerializer.Deserialize(r.GetString(9), ProfileJson.Default.ProfileOptions) ?? new(),
            LastUsed = r.GetInt64(10) is > 0 and var used ? DateTimeOffset.FromUnixTimeMilliseconds(used) : null,
        });

    public void Save(Profile profile) => Write("""
        INSERT INTO connections (id, name, provider, host, port, user, database, encryption, environment, options) VALUES (@0, @1, @2, @3, @4, @5, @6, @7, @8, @9)
        ON CONFLICT (id) DO UPDATE SET name = @1, provider = @2, host = @3, port = @4, user = @5, database = @6, encryption = @7, environment = @8, options = @9
        """,
        profile.Id, profile.Name, profile.Provider, profile.Host, profile.Port, profile.User, profile.Database, profile.Encryption.ToString(), profile.Environment.ToString(),
        JsonSerializer.Serialize(profile.Options, ProfileJson.Default.ProfileOptions));

    public void Used(string id, DateTimeOffset when) => Write("UPDATE connections SET last_used = @1 WHERE id = @0", id, when.ToUnixTimeMilliseconds());

    public void Save(Settings settings) => Write("INSERT OR REPLACE INTO settings (id, value) VALUES (1, @0)", settings.ToJson());

    public Settings Settings() => Storage.Settings.Read(Read("SELECT value FROM settings", [], r => r.GetString(0)).FirstOrDefault());

    /// <summary>The ones that are saved, before anything else starts. If they cannot be read, the usual ones.</summary>
    public static Settings ReadSettings(string folder)
    {
        var path = Path.Combine(folder, "kinsql.db");
        if (!File.Exists(path)) return new();
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM settings";
            return Storage.Settings.Read(command.ExecuteScalar() as string);
        }
        catch (SqliteException)
        {
            // They are not there until this version opens the data.
            return new();
        }
    }

    public void DeleteProfile(string id) => Write("DELETE FROM connections WHERE id = @0", id);

    public IReadOnlyList<HostKey> SshHosts() => Read("SELECT host, port, type, key FROM ssh_hosts", [],
        r => new HostKey(r.GetString(0), r.GetInt32(1), r.GetString(2), r.GetString(3)));

    public void Trust(HostKey key) => Write("INSERT OR REPLACE INTO ssh_hosts (host, port, type, key) VALUES (@0, @1, @2, @3)", key.Host, key.Port, key.Type, key.Key);

    public void ForgetSshHost(string host, int port) => Write("DELETE FROM ssh_hosts WHERE host = @0 AND port = @1", host, port);

    public IReadOnlyList<Draft> Drafts() => !OwnsTabs ? [] : Read("SELECT id, connection_id, schema, title, text, caret FROM tabs ORDER BY position, rowid", [],
        r => new Draft(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5)));

    public void Save(Draft draft)
    {
        if (!OwnsTabs) return;
        Write("""
            INSERT INTO tabs (id, connection_id, schema, title, text, caret) VALUES (@0, @1, @2, @3, @4, @5)
            ON CONFLICT (id) DO UPDATE SET connection_id = @1, schema = @2, title = @3, text = @4, caret = @5
            """, draft.Id, draft.ConnectionId, draft.Schema, draft.Title, draft.Text, draft.Caret);
    }

    /// <summary>Keeps only these tabs, in this order.</summary>
    public void KeepDrafts(IReadOnlyList<string> ids)
    {
        if (!OwnsTabs) return;
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            Execute("UPDATE tabs SET position = -1");
            for (var i = 0; i < ids.Count; i++) Execute("UPDATE tabs SET position = @0 WHERE id = @1", i, ids[i]);
            Execute("DELETE FROM tabs WHERE position = -1");
            transaction.Commit();
        }
    }

    public void Add(HistoryEntry entry)
    {
        var text = entry.Text.Length > MaxHistoryText ? entry.Text[..MaxHistoryText] : entry.Text;
        lock (_lock)
        {
            Execute("INSERT INTO history (connection_id, connection, schema, text, started, milliseconds, rows, outcome, user, first_row) VALUES (@0, @1, @2, @3, @4, @5, @6, @7, @8, @9)",
                entry.ConnectionId, entry.Connection, entry.Schema, text, entry.Started.ToUnixTimeMilliseconds(), (long)entry.Elapsed.TotalMilliseconds, entry.Rows, entry.Outcome,
                entry.User, (long?)entry.FirstRow?.TotalMilliseconds ?? -1);
            Execute("DELETE FROM history WHERE id <= (SELECT max(id) FROM history) - @0", MaxHistory);
        }
    }

    /// <summary>The latest first.</summary>
    public IReadOnlyList<HistoryEntry> History(string search = "", int limit = 200, string connectionId = "") => Read(
        """
        SELECT connection_id, connection, schema, text, started, milliseconds, rows, outcome, user, first_row, id FROM history
        WHERE (instr(lower(text), lower(@0)) > 0 OR @0 = '') AND (connection_id = @2 OR @2 = '') ORDER BY id DESC LIMIT @1
        """, [search, limit, connectionId],
        r => new HistoryEntry(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4)),
            TimeSpan.FromMilliseconds(r.GetInt64(5)), r.GetInt64(6), r.GetString(7))
        {
            User = r.GetString(8),
            FirstRow = r.GetInt64(9) is >= 0 and var first ? TimeSpan.FromMilliseconds(first) : null,
            Id = r.GetInt64(10),
        });

    /// <summary>Forgets what is older. With zero days, everything, whatever the clock said.</summary>
    /// <returns>There was something to forget.</returns>
    public bool ForgetHistory(int days) => days > 0
        ? Write("DELETE FROM history WHERE started < @0", DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeMilliseconds()) > 0
        : Write("DELETE FROM history") > 0;

    /// <returns>There was something to forget.</returns>
    public bool ForgetDrafts() => OwnsTabs && Write("DELETE FROM tabs") > 0;

    /// <summary>
    /// Takes out of the file what was deleted. SQLite writes zeros over a row that is deleted, but not over the copy that stays
    /// when a row moves to another page, and the journal keeps what was written until it is closed. It writes the whole file
    /// again, so it is only for when the user asks to forget something.
    /// </summary>
    public void Clean()
    {
        lock (_lock)
        {
            try
            {
                Execute("VACUUM");
            }
            finally
            {
                Execute("PRAGMA wal_checkpoint(TRUNCATE)");
            }
        }
    }

    /// <summary>Everything but the preferences and the open tabs.</summary>
    public void Clear() => Write("DELETE FROM history; DELETE FROM saved_queries; DELETE FROM snippets; DELETE FROM ssh_hosts; DELETE FROM backups; DELETE FROM connections");

    public void ClearHistory() => Write("DELETE FROM history");

    public IReadOnlyList<SavedQuery> SavedQueries() => Read("SELECT id, name, connection_id, text FROM saved_queries ORDER BY name COLLATE NOCASE", [],
        r => new SavedQuery(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));

    public void Save(SavedQuery query) => Write("INSERT OR REPLACE INTO saved_queries (id, name, connection_id, text) VALUES (@0, @1, @2, @3)", query.Id, query.Name, query.ConnectionId, query.Text);

    public void DeleteSavedQuery(string id) => Write("DELETE FROM saved_queries WHERE id = @0", id);

    public IReadOnlyList<Snippet> Snippets() => Read("SELECT id, name, provider, text FROM snippets ORDER BY name COLLATE NOCASE", [],
        r => new Snippet(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));

    public void Save(Snippet snippet) => Write("INSERT OR REPLACE INTO snippets (id, name, provider, text) VALUES (@0, @1, @2, @3)", snippet.Id, snippet.Name, snippet.Provider, snippet.Text);

    public void DeleteSnippet(string id) => Write("DELETE FROM snippets WHERE id = @0", id);

    /// <summary>The copies of a connection, the latest first.</summary>
    public IReadOnlyList<BackupEntry> Backups(string connectionId) => Read("SELECT id, connection_id, database, path, content, created, bytes FROM backups WHERE connection_id = @0 ORDER BY created DESC LIMIT 200", [connectionId],
        r => new BackupEntry(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(5)), r.GetInt64(6)));

    /// <summary>There is only one in each file.</summary>
    public void Save(BackupEntry entry)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            Execute("DELETE FROM backups WHERE path = @0 OR id = @1", entry.Path, entry.Id);
            Execute("INSERT INTO backups (id, connection_id, database, path, content, created, bytes) VALUES (@0, @1, @2, @3, @4, @5, @6)", entry.Id, entry.ConnectionId, entry.Database, entry.Path, entry.Content, entry.Created.ToUnixTimeMilliseconds(), entry.Bytes);
            transaction.Commit();
        }
    }

    private List<T> Read<T>(string sql, object[] parameters, Func<SqliteDataReader, T> read)
    {
        lock (_lock)
        {
            using var command = Command(sql, parameters);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(read(reader));
            return rows;
        }
    }

    /// <returns>How many rows changed.</returns>
    private int Write(string sql, params object[] parameters)
    {
        lock (_lock) return Execute(sql, parameters);
    }

    /// <summary>A command that is not closed keeps the file open after closing it, until its memory is collected.</summary>
    private int Execute(string sql, params object[] parameters)
    {
        using var command = Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, params object[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < parameters.Length; i++) command.Parameters.AddWithValue($"@{i}", parameters[i]);
        return command;
    }

    public void Dispose()
    {
        lock (_lock) _connection.Dispose();
        _tabsLock?.Dispose();
    }
}
