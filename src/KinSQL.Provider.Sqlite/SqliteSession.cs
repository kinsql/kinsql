using System.Data.Common;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using Microsoft.Data.Sqlite;
using static SQLitePCL.raw;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession : SqlSession
{
    private readonly string _path;
    private readonly string _connectionString;

    private SqliteSession(ConnectionSettings settings) : base(SqliteDialect.Instance, settings)
    {
        _path = Path.GetFullPath(settings.Database);
        // Other names, like :memory:, would open something that is not a file.
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = settings.CanWrite ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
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

    // Also for databases that are attached.
    protected override string Setup => "PRAGMA query_only = 1";
    protected override string AllowWrites => "PRAGMA query_only = 0";
    // Nobody else can write from the start, so what is compared cannot change before it is written.
    protected override string BeginWrite => "PRAGMA query_only = 0; BEGIN IMMEDIATE";

    protected override (string Before, string? After)? ReadOnlyStep => ("PRAGMA query_only = 1", "PRAGMA query_only = 0");

    // A temporary table hides the one of the file.
    protected override string? FindSchemaSql(string table) =>
        $"SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM temp.sqlite_schema WHERE name = {Dialect.Literal(table, false, "TEXT")} COLLATE NOCASE) THEN 'main' END";

    // There is no network in the middle.
    protected override bool IsAnswer(Exception error) => error is SqliteException;

    public override bool NeedsWriting(Exception error) => error is SqliteException { SqliteErrorCode: SQLITE_READONLY };

    // A SAVEPOINT would start a transaction instead of failing.
    protected override Task<bool> IsInTransactionAsync(DbConnection connection) =>
        Task.FromResult(sqlite3_get_autocommit(((SqliteConnection)connection).Handle!) == 0);

    protected override Task<string> ReadDefaultSchemaAsync(DbConnection connection, CancellationToken cancel) => Task.FromResult("main");

    protected override DbConnection CreateConnection() => new SqliteConnection(_connectionString);

    /// <summary>SQLite writes them in the same way, so the text does not change.</summary>
    protected override DbCommand CreateCommandWithValues(DbConnection connection, SqlQuery query)
    {
        var command = (SqliteCommand)CreateCommand(connection, query.Sql);
        for (var i = 0; i < query.Marks.Count; i++)
        {
            var name = ":" + query.ValueOf(i).Name;
            if (command.Parameters.Contains(name)) continue;
            // Its numbers with decimals are of this type. The ones that would lose digits were refused before.
            command.Parameters.AddWithValue(name, query.ValueOf(i).Value switch { null => DBNull.Value, decimal number => SqliteDialect.ToDouble(number), var value => value });
        }
        return command;
    }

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
        // It reads the file, so it fails here if it is not a database.
        await ExecuteAsync(connection, $"{Setup}; SELECT COUNT(*) FROM sqlite_schema", cancel);
        AddRank(connection);
        AddCollation(connection);
        if (!CanWrite && sqlite3_db_readonly(((SqliteConnection)connection).Handle!, "main") != 1) throw new UnsafeServerException(isTooOld: false);
        await using var command = CreateCommand(connection, "PRAGMA query_only");
        if (await command.ExecuteScalarAsync(cancel) is not 1L) throw new UnsafeServerException(isTooOld: false);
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

    public override async Task<long?> EstimateRowsAsync(string schema, string table, CancellationToken cancel = default)
    {
        // It only knows it after an ANALYZE.
        if (await ListAsync($"SELECT 1 FROM {Dialect.Quote(schema)}.sqlite_schema WHERE name = 'sqlite_stat1'", [], cancel) is []) return null;
        var rows = await ListAsync($"SELECT max(CAST(stat AS INTEGER)) FROM {Dialect.Quote(schema)}.sqlite_stat1 WHERE tbl = @p0", [table], cancel);
        return rows is [[{ } count]] ? long.Parse(count, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    public override ServerError? Explain(Exception error) => Read(error);

    internal static ServerError? Read(Exception error)
    {
        if (error is not SqliteException e) return null;
        var start = e.Message.IndexOf('\'');
        var message = start >= 0 ? e.Message[(start + 1)..].TrimEnd('.').TrimEnd('\'') : e.Message;
        var kind = message.StartsWith("no such column:") ? ErrorKind.MissingColumn
            : message.StartsWith("no such table:") ? ErrorKind.MissingTable
            : message.EndsWith("syntax error") ? ErrorKind.Syntax
            : e.SqliteErrorCode == SQLITE_CONSTRAINT && message.StartsWith("UNIQUE") ? ErrorKind.Duplicate : ErrorKind.Other;
        var name = kind == ErrorKind.Syntax ? ServerError.Quoted(message, '"', '"') : kind is ErrorKind.MissingColumn or ErrorKind.MissingTable ? message[(message.IndexOf(':') + 1)..].Trim() : "";
        return new(message, kind, name) { Code = e.SqliteExtendedErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture) };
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
            columns.ConvertAll(row => new TableColumn(row[0]!, row[1]!, row[2] == "0" && row[0] != rowNumber, row[3], row[4] is "2" or "3", row[0] == rowNumber)), keys);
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
