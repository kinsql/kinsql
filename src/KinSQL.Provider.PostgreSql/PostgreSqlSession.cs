using System.Data.Common;
using System.Globalization;
using System.Numerics;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using Npgsql;
using NpgsqlTypes;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession : SqlSession
{
    private const int OldestVersion = 12;

    // The first ones make values and texts be written always in the same way.
    // lock_timeout: a query that waits for a change of structure makes all the later ones wait too.
    protected override string Setup =>
        "SET default_transaction_read_only = on; SET standard_conforming_strings = on; SET bytea_output = hex; SET datestyle = 'ISO, YMD'; " +
        "SET intervalstyle = postgres; SET extra_float_digits = 1; SET lock_timeout = '10s'; SET client_encoding = 'UTF8'";

    protected override string AllowWrites => "SET default_transaction_read_only = off";
    protected override string BeginWrite => "BEGIN TRANSACTION READ WRITE";

    protected override (string Before, string? After)? ReadOnlyStep => ("SET LOCAL transaction_read_only = on", null);

    // The user can have changed where names are looked for, or have a temporary table with the same name.
    protected override string? FindSchemaSql(string table) => $"""
        SELECT n.nspname FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE c.oid = pg_catalog.to_regclass({Dialect.Literal(Dialect.Quote(table), false, "text")}) AND c.relpersistence <> 't'
        """;

    public override bool NeedsWriting(Exception error) => error is PostgresException { SqlState: PostgresErrorCodes.ReadOnlySqlTransaction };

    protected override async Task<string> ReadDefaultSchemaAsync(DbConnection connection, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, "SELECT current_schema()");
        return await command.ExecuteScalarAsync(cancel) as string ?? "";
    }

    private readonly NpgsqlDataSource _source;
    private readonly string _schema;

    private PostgreSqlSession(ConnectionSettings settings) : base(PostgreSqlDialect.Instance, settings)
    {
        _schema = settings.Schema;
        var builder = new NpgsqlSlimDataSourceBuilder(new NpgsqlConnectionStringBuilder
        {
            Host = settings.Host,
            Port = settings.Port,
            Username = settings.User,
            Password = settings.Password,
            Database = settings.Database.Length > 0 ? settings.Database : settings.User,
            SslMode = settings.Encryption switch
            {
                // When it is verified, the callback decides.
                Encryption.Verified or Encryption.Authority or Encryption.Required => SslMode.Require,
                _ => SslMode.Prefer,
            },
            SslCertificate = Path(settings.CertificateFile),
            SslKey = Path(settings.KeyFile),
            ApplicationName = "KinSQL",
            Pooling = false,
            Timeout = 15,
            CommandTimeout = 0,
            CancellationTimeout = 2000,
            KeepAlive = 60,
            // An error could show values of the rows, and they must not end up in a report.
            IncludeErrorDetail = false,
        }.ConnectionString);
        builder.EnableTransportSecurity();
        if (settings.Encryption is Encryption.Verified or Encryption.Authority)
            builder.UseSslClientAuthenticationOptionsCallback(options => options.RemoteCertificateValidationCallback =
                (_, certificate, chain, errors) => CertificateCheck.IsTrusted(certificate, chain, errors, settings.Encryption == Encryption.Verified ? settings.ExpectedName : null, settings.AuthorityFile));
        _source = builder.Build();
    }

    private static string? Path(string file) => file.Length > 0 ? file : null;

    public static async Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel)
    {
        var session = new PostgreSqlSession(settings);
        await session.OpenAsync(cancel);
        return session;
    }

    protected override string BeginReadOnly => "BEGIN TRANSACTION READ ONLY";

    protected override DbConnection CreateConnection() => _source.CreateConnection();

    protected override DbCommand CreateCommand(DbConnection connection, string sql) =>
        new NpgsqlCommand(sql, (NpgsqlConnection)connection) { AllResultTypesAreUnknown = true };

    protected override DbCommand CreateCommandWithValues(DbConnection connection, SqlQuery query)
    {
        var numbers = new Dictionary<(string Name, bool IsAlone), int>();
        // The short names get the short numbers, so that everything stays in its place and the server says well where an error is.
        foreach (var mark in Enumerable.Range(0, query.Marks.Count).OrderBy(mark => query.Marks[mark].Length)) numbers.TryAdd(Key(mark), numbers.Count + 1);
        var command = (NpgsqlCommand)CreateCommand(connection, query.Write(mark =>
            $"{(query.IsJoined(mark) ? " " : "")}${numbers[Key(mark)]}".PadRight(query.Marks[mark].Length)));
        foreach (var (key, _) in numbers.OrderBy(number => number.Value))
        {
            var value = query.ValueOf(Enumerable.Range(0, query.Marks.Count).First(mark => Key(mark) == key)).Value;
            (object sent, NpgsqlDbType type) = value switch
            {
                // Like a text between quotes, that takes the type of what it is compared with. In :name IS NULL there is nothing that gives it one.
                string or null => (value ?? DBNull.Value, key.IsAlone ? NpgsqlDbType.Text : NpgsqlDbType.Unknown),
                long number when number is >= int.MinValue and <= int.MaxValue => ((int)number, NpgsqlDbType.Integer),
                long => (value, NpgsqlDbType.Bigint),
                BigInteger number when BigInteger.Abs(number) <= new BigInteger(decimal.MaxValue) => ((decimal)number, NpgsqlDbType.Numeric),
                // The driver does not write it without losing digits, and the server reads it well.
                BigInteger number => (number.ToString(CultureInfo.InvariantCulture), NpgsqlDbType.Unknown),
                DateOnly => (value, NpgsqlDbType.Date),
                DateTime => (value, NpgsqlDbType.Timestamp),
                bool => (value, NpgsqlDbType.Boolean),
                _ => (value, NpgsqlDbType.Numeric),
            };
            command.Parameters.Add(new NpgsqlParameter { Value = sent, NpgsqlDbType = type });
        }
        return command;

        (string, bool) Key(int mark) => (query.ValueOf(mark).Name, query.ValueOf(mark).Value is string or null && IsBeforeIs(query.Masked, query.Marks[mark].End));
    }

    private bool IsBeforeIs(string sql, int at)
    {
        var scanner = new SqlScanner(sql, Dialect.Syntax) { End = at };
        while (scanner.Next())
        {
            if (scanner.Kind is not (TokenKind.Space or TokenKind.Comment)) return scanner.Kind == TokenKind.Word && scanner.Text.Equals("is", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    protected override RowDecoder CreateDecoder(DbDataReader reader) => new PostgreSqlRowDecoder(reader);

    protected override bool IsStopped(Exception error) => error is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled };

    protected override async Task<long> CopyAsync(DbConnection connection, string sql, Func<string?> next, CancellationToken cancel)
    {
        var rows = 0L;
        // If it is left without being closed, the server undoes it.
        var writer = await ((NpgsqlConnection)connection).BeginTextImportAsync(sql, CancellationToken.None);
        try
        {
            while (next() is { } line)
            {
                cancel.ThrowIfCancellationRequested();
                await writer.WriteAsync(line);
                await writer.WriteAsync('\n');
                rows++;
            }
        }
        catch
        {
            await writer.CancelAsync();
            throw;
        }
        await writer.DisposeAsync();
        return rows;
    }

    protected override async Task PrepareAsync(DbConnection connection, CancellationToken cancel)
    {
        var postgres = (NpgsqlConnection)connection;
        if (postgres.PostgreSqlVersion.Major < OldestVersion) throw new UnsafeServerException(isTooOld: true);
        await ExecuteAsync(connection, Setup, cancel);
        // Extensions are usually in public.
        if (_schema.Length > 0) await ExecuteAsync(connection, $"SET search_path = {Dialect.Quote(_schema)}, public", cancel);
        ServerVersion = $"PostgreSQL {connection.ServerVersion}";
        await using (var command = CreateCommand(connection, "SELECT (SELECT ssl FROM pg_catalog.pg_stat_ssl WHERE pid = pg_catalog.pg_backend_pid())"))
        {
            await using var reader = await command.ExecuteReaderAsync(cancel);
            await reader.ReadAsync(cancel);
            IsEncrypted = !await reader.IsDBNullAsync(0, cancel) && reader.GetString(0) == "t";
        }
        ProcessId = postgres.ProcessID;
        DefaultSchema = await ReadDefaultSchemaAsync(connection, cancel);
        await ExecuteAsync(connection, BeginReadOnly, cancel);
        try
        {
            // There is no such table, so nothing happens if it is not refused. The server checks the mode before.
            await ExecuteAsync(connection, "CREATE TABLE pg_catalog.kinsql_none ()", cancel);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ReadOnlySqlTransaction)
        {
            return;
        }
        catch (PostgresException)
        {
            // Another error does not say that changes are refused.
        }
        finally
        {
            await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
        }
        throw new UnsafeServerException(isTooOld: false);
    }

    public override async Task<IReadOnlyList<string>> ListSchemasAsync(CancellationToken cancel = default)
    {
        var rows = await ListAsync("""
            SELECT nspname FROM pg_catalog.pg_namespace WHERE nspname !~ '^pg_(toast|temp_|toast_temp_)'
            ORDER BY nspname IN ('pg_catalog', 'information_schema'), nspname
            """, [], cancel);
        return rows.ConvertAll(row => row[0]!);
    }

    public override async Task<IReadOnlyList<SchemaObject>> ListObjectsAsync(string schema, CancellationToken cancel = default)
    {
        // A partition is shown inside its table.
        var rows = await ListAsync("""
            SELECT c.relname, c.relkind IN ('v', 'm') FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @p0 AND c.relkind IN ('r', 'p', 'v', 'm', 'f') AND NOT c.relispartition ORDER BY c.relname
            """, [schema], cancel);
        return rows.ConvertAll(row => new SchemaObject(schema, row[0]!, row[1] == "t" ? ObjectKind.View : ObjectKind.Table));
    }

    public override async Task<long?> EstimateRowsAsync(string schema, string table, CancellationToken cancel = default)
    {
        // Before the first ANALYZE it is -1 in the new versions, and zero in the old ones.
        var rows = await ListAsync("""
            SELECT CASE WHEN c.relkind = 'p' THEN (SELECT sum(greatest(p.reltuples, 0)) FROM pg_catalog.pg_inherits i JOIN pg_catalog.pg_class p ON p.oid = i.inhrelid WHERE i.inhparent = c.oid)
              WHEN c.reltuples > 0 OR (c.reltuples = 0 AND c.relpages = 0 AND pg_catalog.pg_relation_size(c.oid) = 0) THEN c.reltuples END::bigint
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = @p0 AND c.relname = @p1 AND c.relkind IN ('r', 'p', 'm')
            """, [schema, table], cancel);
        return rows is [[{ } count]] ? long.Parse(count, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    public override ServerError? Explain(Exception error) => Read(error);

    internal static ServerError? Read(Exception error)
    {
        if (error is not PostgresException e) return null;
        var kind = e.SqlState switch
        {
            PostgresErrorCodes.UndefinedColumn => ErrorKind.MissingColumn,
            PostgresErrorCodes.UndefinedTable => ErrorKind.MissingTable,
            PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification => ErrorKind.WrongLogin,
            PostgresErrorCodes.InvalidCatalogName => ErrorKind.MissingDatabase,
            PostgresErrorCodes.SyntaxError => ErrorKind.Syntax,
            PostgresErrorCodes.InsufficientPrivilege => ErrorKind.Denied,
            PostgresErrorCodes.UniqueViolation => ErrorKind.Duplicate,
            _ => ErrorKind.Other,
        };
        var name = ServerError.Quoted(e.MessageText, '"', '"');
        // With an alias it is not between quotes: column p.estdo does not exist
        if (name.Length == 0 && kind == ErrorKind.MissingColumn && e.MessageText.Split(' ') is { Length: > 2 } words) name = words[1];
        return new(e.MessageText, kind, name) { Code = e.SqlState, Hint = e.Hint ?? "", Position = e.Position };
    }

    public override async Task<TableInfo> DescribeAsync(string schema, string table, CancellationToken cancel = default)
    {
        const string from = """
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            """;
        var columns = await ListAsync($"""
            SELECT a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), a.attnotnull, pg_catalog.pg_get_expr(d.adbin, d.adrelid), a.attgenerated <> '',
              a.attidentity <> '' OR COALESCE(pg_catalog.pg_get_expr(d.adbin, d.adrelid), '') LIKE 'nextval(%', pg_catalog.col_description(c.oid, a.attnum)
            {from} LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
            WHERE n.nspname = @p0 AND c.relname = @p1 ORDER BY a.attnum
            """, [schema, table], cancel);
        // A key over some of the rows, over an expression or that is being created does not say which row it is.
        var keys = await ListAsync($"""
            SELECT i.relname, x.indisprimary, a.attname
            {from} JOIN pg_catalog.pg_index x ON x.indrelid = c.oid AND a.attnum = ANY (x.indkey)
            JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid
            WHERE n.nspname = @p0 AND c.relname = @p1 AND x.indisunique AND x.indisvalid AND x.indimmediate AND x.indpred IS NULL AND x.indexprs IS NULL
              AND pg_catalog.array_position(x.indkey::int2[], a.attnum) < x.indnkeyatts
            ORDER BY i.relname, pg_catalog.array_position(x.indkey::int2[], a.attnum)
            """, [schema, table], cancel);
        return new TableInfo(
            columns.ConvertAll(row => new TableColumn(row[0]!, row[1]!, row[2] == "f", row[3], row[4] == "t", row[5] == "t", row[6] ?? "")),
            [.. keys.GroupBy(row => row[0]!).Select(key => new TableKey(key.Key, key.First()[1] == "t", [.. key.Select(row => row[2]!)]))]);
    }
}
