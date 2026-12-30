using System.Data.Common;
using KinSQL.Core.Connections;
using Microsoft.Data.Sqlite;
using static SQLitePCL.raw;

namespace KinSQL.Provider.Sqlite;

internal sealed class SqliteSession : SqlSession
{
    private readonly string _connectionString;

    private SqliteSession(ConnectionSettings settings) : base(SqliteDialect.Instance, settings)
    {
        // Other names, like :memory:, would open something that is not a file.
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(settings.Database),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 10,
        }.ConnectionString;
        DefaultSchema = "main";
        ServerVersion = $"SQLite {sqlite3_libversion().utf8_to_string()}";
    }

    public static async Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel)
    {
        if (!File.Exists(settings.Database)) throw new FileNotFoundException($"There is no file {settings.Database}");
        var session = new SqliteSession(settings);
        await session.OpenAsync(cancel);
        return session;
    }

    protected override string BeginReadOnly => "BEGIN";

    protected override DbConnection CreateConnection() => new SqliteConnection(_connectionString);

    protected override RowDecoder CreateDecoder(DbDataReader reader) => new SqliteRowDecoder(reader);

    protected override bool IsStopped(Exception error) => error is SqliteException { SqliteErrorCode: SQLITE_INTERRUPT };

    protected override void Stop(DbCommand command)
    {
        // The rows are read one by one from the file, so closing the reader is enough.
    }

    protected override IDisposable? StopWhenAsked(DbCommand command, CancellationToken cancel) =>
        new Interruption(((SqliteConnection)command.Connection!).Handle!, cancel);

    protected override async Task PrepareAsync(DbConnection connection, CancellationToken cancel)
    {
        // Also for databases that are attached. It reads the file, so it fails here if it is not a database.
        await ExecuteAsync(connection, "PRAGMA query_only = 1; SELECT COUNT(*) FROM sqlite_schema", cancel);
        if (sqlite3_db_readonly(((SqliteConnection)connection).Handle!, "main") != 1) throw new UnsafeServerException(isTooOld: false);
    }

    public override async Task<IReadOnlyList<string>> ListSchemasAsync(CancellationToken cancel = default)
    {
        var rows = await ListAsync("SELECT name FROM pragma_database_list ORDER BY seq", [], cancel);
        return rows.ConvertAll(row => row[0]!);
    }

    public override async Task<IReadOnlyList<SchemaObject>> ListObjectsAsync(string schema, CancellationToken cancel = default)
    {
        var rows = await ListAsync($"""
            SELECT name, type FROM {Dialect.Quote(schema)}.sqlite_schema
            WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite\_%' ESCAPE '\' ORDER BY name COLLATE NOCASE
            """, [], cancel);
        return rows.ConvertAll(row => new SchemaObject(schema, row[0]!, row[1] == "view" ? ObjectKind.View : ObjectKind.Table));
    }

    public override async Task<TableInfo> DescribeAsync(string schema, string table, CancellationToken cancel = default)
    {
        var columns = await ListAsync(
            "SELECT name, type, \"notnull\", dflt_value, hidden, pk FROM pragma_table_xinfo(@p0, @p1) ORDER BY cid", [table, schema], cancel);
        var primary = columns.Where(row => row[5] != "0").OrderBy(row => int.Parse(row[5]!)).ToArray();
        // It is another name for the number of the row, which always exists. Any other primary key accepts nulls.
        var rowNumber = primary is [var only] && only[1]!.Equals("INTEGER", StringComparison.OrdinalIgnoreCase) ? only[0] : null;
        var unique = await ListAsync("""
            SELECT l.name, i.name FROM pragma_index_list(@p0, @p1) l JOIN pragma_index_info(l.name, @p1) i
            WHERE l."unique" AND NOT l.partial AND l.origin <> 'pk' ORDER BY l.name, i.seqno
            """, [table, schema], cancel);
        var keys = unique.GroupBy(row => row[0]!).Where(key => key.All(row => row[1] != null))
            .Select(key => new TableKey(key.Key, false, [.. key.Select(row => row[1]!)])).ToList();
        if (primary.Length > 0) keys.Insert(0, new TableKey("PRIMARY", true, [.. primary.Select(row => row[0]!)]));
        return new TableInfo(
            columns.ConvertAll(row => new TableColumn(row[0]!, row[1]!, row[2] == "0" && row[0] != rowNumber, row[3], row[4] is "2" or "3")), keys);
    }

    /// <summary>
    /// An interruption does nothing if the query is between two steps, so it is repeated until the
    /// query ends.
    /// </summary>
    private sealed class Interruption : IDisposable
    {
        private readonly SQLitePCL.sqlite3 _database;
        private readonly Lock _lock = new();
        private readonly Timer _timer;
        private readonly CancellationTokenRegistration _registration;
        private bool _ended;

        public Interruption(SQLitePCL.sqlite3 database, CancellationToken cancel)
        {
            _database = database;
            _timer = new Timer(_ => Interrupt());
            _registration = cancel.Register(() => _timer.Change(0, 20));
        }

        private void Interrupt()
        {
            lock (_lock)
            {
                if (!_ended) sqlite3_interrupt(_database);
            }
        }

        public void Dispose()
        {
            _registration.Dispose();
            lock (_lock) _ended = true;
            _timer.Dispose();
        }
    }
}
