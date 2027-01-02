using System.Data.Common;
using System.Net.Security;
using System.Security.Cryptography;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using MySqlConnector;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession : SqlSession
{
    // lock_wait_timeout: a query that waits for a change of structure makes all
    // the later ones wait too, and by default for a day or a year.
    // A connection of an account with init_connect could start without autocommit.
    // sql_mode: with NO_BACKSLASH_ESCAPES a text would have other statements than the ones that KinSQL sees.
    // The driver always sends texts in utf8mb4. After something like SET NAMES latin1 the server would read them wrong.
    protected override string SetupInTransaction =>
        "SET SESSION TRANSACTION READ ONLY; SET SESSION lock_wait_timeout = 10, net_write_timeout = 600, " +
        "sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', ''), character_set_client = utf8mb4, character_set_results = utf8mb4, " +
        "collation_connection = IF(LEFT(@@collation_connection, 8) = 'utf8mb4_', @@collation_connection, 'utf8mb4_general_ci')";

    // Turning it on saves an open transaction.
    protected override string Setup => $"SET SESSION autocommit = 1; {SetupInTransaction}";

    // A table without transactions keeps what a statement had done, and nothing says so.
    protected override bool UndoesFailures => false;

    protected override string AllowWrites => "SET SESSION TRANSACTION READ WRITE";
    protected override string BeginWrite => "START TRANSACTION READ WRITE";

    // Without the strict mode, the server cuts what does not fit and only gives a warning.
    protected override (string Before, string After)? StrictEdits =>
        ("SET @kinsql_mode = @@sql_mode; SET SESSION sql_mode = CONCAT(@@sql_mode, ',STRICT_ALL_TABLES')", "SET SESSION sql_mode = COALESCE(@kinsql_mode, @@sql_mode); SET @kinsql_mode = NULL");

    /// <summary>
    /// MySQL 5.7 has no cipher in common with what .NET uses in Linux. The last two are for it, and
    /// they also keep past traffic secret if the key of the server is stolen.
    /// </summary>
    private const string LinuxCiphers =
        "TLS_AES_256_GCM_SHA384,TLS_AES_128_GCM_SHA256,TLS_CHACHA20_POLY1305_SHA256," +
        "TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256," +
        "TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256," +
        "TLS_DHE_RSA_WITH_AES_256_GCM_SHA384,TLS_DHE_RSA_WITH_AES_128_GCM_SHA256";

    /// <summary>Empty where the system chooses them.</summary>
    internal static string Ciphers => OperatingSystem.IsLinux() ? LinuxCiphers : "";

    private readonly string _connectionString;
    private readonly RemoteCertificateValidationCallback? _checkCertificate;

    private MySqlSession(ConnectionSettings settings) : base(MySqlDialect.Instance, settings)
    {
        if (settings.Encryption is Encryption.Verified or Encryption.Authority)
            _checkCertificate = (_, certificate, chain, errors) => CertificateCheck.IsTrusted(certificate, chain, errors, settings.Encryption == Encryption.Verified ? settings.ExpectedName : null, settings.AuthorityFile);
        _connectionString = new MySqlConnectionStringBuilder
        {
            Server = settings.Host,
            Port = (uint)settings.Port,
            UserID = settings.User,
            Password = settings.Password,
            Database = settings.Schema.Length > 0 ? settings.Schema : settings.Database,
            SslMode = settings.Encryption switch
            {
                // When it is verified, the callback decides.
                Encryption.Verified or Encryption.Authority or Encryption.Required => MySqlSslMode.Required,
                _ => MySqlSslMode.Preferred,
            },
            TlsCipherSuites = Ciphers,
            SslCert = settings.CertificateFile,
            SslKey = settings.KeyFile,
            ApplicationName = "KinSQL",
            Pooling = false,
            ConnectionTimeout = 15,
            DefaultCommandTimeout = 0,
            CancellationTimeout = 2,
            Keepalive = 60,
            AllowLoadLocalInfile = false,
            // Values are shown as the server has them.
            AllowUserVariables = true,
            AllowZeroDateTime = true,
            TreatTinyAsBoolean = false,
            GuidFormat = MySqlGuidFormat.None,
        }.ConnectionString;
    }

    public static async Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel)
    {
        var session = new MySqlSession(settings);
        await session.OpenAsync(cancel);
        return session;
    }

    protected override string BeginReadOnly => "START TRANSACTION READ ONLY";

    protected override DbConnection CreateConnection() => new MySqlConnection(_connectionString) { RemoteCertificateValidationCallback = _checkCertificate };

    /// <summary>
    /// The driver writes each value in the text that it sends, with its own rules, and the server never keeps a prepared
    /// statement: one would go on using the database where it was prepared, also after USE.
    /// </summary>
    protected override DbCommand CreateCommandWithValues(DbConnection connection, SqlQuery query)
    {
        var name = "@kinsql_p";
        while (query.Sql.Contains(name, StringComparison.OrdinalIgnoreCase)) name += "_";
        // A space that is not needed could start a comment: 5--:a is a number, and 5-- is not.
        var command = (MySqlCommand)CreateCommand(connection, query.Write(mark => $"{(query.IsJoined(mark) ? " " : "")}{name}{mark}"));
        for (var i = 0; i < query.Marks.Count; i++) command.Parameters.AddWithValue($"{name}{i}", query.ValueOf(i).Value ?? DBNull.Value);
        return command;
    }

    protected override RowDecoder CreateDecoder(DbDataReader reader) => new MySqlRowDecoder((MySqlDataReader)reader);

    // MySQL 5.7 gives the second one if it was ordering the rows.
    protected override bool IsStopped(Exception error) => error is MySqlException { ErrorCode: MySqlErrorCode.QueryInterrupted or MySqlErrorCode.FileSortAborted };

    protected override async Task PrepareAsync(DbConnection connection, CancellationToken cancel)
    {
        await ExecuteAsync(connection, Setup, cancel);
        ServerVersion = VersionOf(connection.ServerVersion);
        ProcessId = ((MySqlConnection)connection).ServerThread;
        await using (var command = CreateCommand(connection, "SHOW SESSION STATUS LIKE 'Ssl_cipher'"))
        {
            await using var reader = await command.ExecuteReaderAsync(cancel);
            IsEncrypted = await reader.ReadAsync(cancel) && reader.GetString(1).Length > 0;
        }
        DefaultSchema = await ReadDefaultSchemaAsync(connection, cancel);
        await CheckProtectionAsync(connection, cancel);
    }

    /// <summary>MariaDB says 11.4.2-MariaDB-log, and the old ones 5.5.5-10.6.18-MariaDB.</summary>
    private static string VersionOf(string text)
    {
        var isMaria = text.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
        if (isMaria && text.StartsWith("5.5.5-")) text = text[6..];
        return $"{(isMaria ? "MariaDB" : "MySQL")} {text.Split('-')[0]}";
    }

    protected override async Task<string> ReadDefaultSchemaAsync(DbConnection connection, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, "SELECT DATABASE()");
        return await command.ExecuteScalarAsync(cancel) as string ?? "";
    }

    public override bool NeedsWriting(Exception error) => error is MySqlException { ErrorCode: MySqlErrorCode.CannotExecuteInReadOnlyTransaction };

    protected override async Task<bool> WasAllUndoneAsync(DbConnection connection)
    {
        await using var command = CreateCommand(connection, "SHOW WARNINGS");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (Convert.ToInt32(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture) == (int)MySqlErrorCode.WarningNotCompleteRollback) return false;
        }
        return true;
    }

    /// <summary>Compatible servers may accept the words of a read-only transaction and ignore them.</summary>
    private async Task CheckProtectionAsync(DbConnection connection, CancellationToken cancel)
    {
        try
        {
            await ExecuteAsync(connection, BeginReadOnly, cancel);
        }
        catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.ParseError)
        {
            throw new UnsafeServerException(isTooOld: true);
        }
        try
        {
            // There is no such database, so nothing happens if it is not refused.
            await ExecuteAsync(connection, $"DROP TABLE IF EXISTS `kinsql_{RandomNumberGenerator.GetHexString(24, true)}`.`none`", cancel);
        }
        catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.CannotExecuteInReadOnlyTransaction)
        {
            await ExecuteAsync(connection, "ROLLBACK", cancel);
            return;
        }
        throw new UnsafeServerException(isTooOld: false);
    }

    public override async Task<IReadOnlyList<string>> ListSchemasAsync(CancellationToken cancel = default)
    {
        var rows = await ListAsync("SELECT SCHEMA_NAME FROM information_schema.SCHEMATA ORDER BY SCHEMA_NAME", [], cancel);
        return rows.ConvertAll(row => row[0]!);
    }

    public override async Task<IReadOnlyList<SchemaObject>> ListObjectsAsync(string schema, CancellationToken cancel = default)
    {
        // MariaDB also has the sequences there.
        var rows = await ListAsync(
            "SELECT TABLE_NAME, TABLE_TYPE LIKE '%VIEW%' FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_TYPE <> 'SEQUENCE' ORDER BY TABLE_NAME", [schema], cancel);
        return rows.ConvertAll(row => new SchemaObject(schema, row[0]!, row[1] == "1" ? ObjectKind.View : ObjectKind.Table));
    }

    public override async Task<long?> EstimateRowsAsync(string schema, string table, CancellationToken cancel = default)
    {
        var rows = await ListAsync("SELECT TABLE_ROWS FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1", [schema, table], cancel);
        return rows is [[{ } count]] ? long.Parse(count, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    public override ServerError? Explain(Exception error) => Read(error);

    internal static ServerError? Read(Exception error)
    {
        // MariaDB on Windows offers the account of Windows after it refuses the password, and the driver only tells the second part.
        if (error is MySqlException { SqlState: null } offered && offered.Message.Contains("'auth_gssapi_client'", StringComparison.Ordinal)) return new(offered.Message, ErrorKind.WrongLogin, "");
        // The driver does not always say the state when the server refuses the user.
        if (error is not MySqlException e || (e.SqlState == null && e.ErrorCode is not (MySqlErrorCode.AccessDenied or MySqlErrorCode.UnknownDatabase))) return null;
        var kind = e.ErrorCode switch
        {
            MySqlErrorCode.BadFieldError => ErrorKind.MissingColumn,
            MySqlErrorCode.NoSuchTable or MySqlErrorCode.UnknownTable => ErrorKind.MissingTable,
            MySqlErrorCode.AccessDenied => ErrorKind.WrongLogin,
            MySqlErrorCode.UnknownDatabase => ErrorKind.MissingDatabase,
            MySqlErrorCode.ParseError => ErrorKind.Syntax,
            MySqlErrorCode.TableAccessDenied or MySqlErrorCode.ColumnAccessDenied or MySqlErrorCode.DatabaseAccessDenied => ErrorKind.Denied,
            MySqlErrorCode.DuplicateKeyEntry => ErrorKind.Duplicate,
            _ => ErrorKind.Other,
        };
        var name = ServerError.Quoted(e.Message, '\'', '\'');
        var line = 0;
        if (kind == ErrorKind.Syntax && e.Message.LastIndexOf("at line ", StringComparison.Ordinal) is > 0 and var at) _ = int.TryParse(e.Message.AsSpan(at + 8), out line);
        var near = kind == ErrorKind.Syntax ? name : "";
        // It gives the text that follows, that can be long, and its first word is what it did not expect.
        if (kind == ErrorKind.Syntax) name = name.TrimStart().Split([' ', '\n', '\r', '(', ')', ',', ';'], 2)[0];
        return new(e.Message, kind, name) { Code = $"{(int)e.ErrorCode} ({e.SqlState})", Line = line, Near = near };
    }

    public override async Task<TableInfo> DescribeAsync(string schema, string table, CancellationToken cancel = default)
    {
        var columns = await ListAsync("""
            SELECT COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, EXTRA LIKE '%GENERATED%' AND EXTRA NOT LIKE '%DEFAULT_GENERATED%', EXTRA LIKE '%auto_increment%', COLUMN_COMMENT
            FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1 ORDER BY ORDINAL_POSITION
            """, [schema, table], cancel);
        // A key over part of a column, or over an expression, does not say which row it is.
        var keys = await ListAsync("""
            SELECT INDEX_NAME, COLUMN_NAME, SUB_PART FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = @p0 AND TABLE_NAME = @p1 AND NON_UNIQUE = 0 ORDER BY INDEX_NAME, SEQ_IN_INDEX
            """, [schema, table], cancel);
        var engine = await ListAsync("""
            SELECT t.TABLE_TYPE NOT LIKE '%VIEW%' AND e.TRANSACTIONS <> 'YES' FROM information_schema.TABLES t
            JOIN information_schema.ENGINES e ON e.ENGINE = t.ENGINE WHERE t.TABLE_SCHEMA = @p0 AND t.TABLE_NAME = @p1
            """, [schema, table], cancel);
        return new TableInfo(
            columns.ConvertAll(row => new TableColumn(row[0]!, row[1]!, row[2] == "YES", row[3], row[4] == "1", row[5] == "1", row[6] ?? "")),
            [.. keys.GroupBy(row => row[0]!).Where(key => key.All(row => row[1] != null && row[2] == null))
                .Select(key => new TableKey(key.Key, key.Key == "PRIMARY", [.. key.Select(row => row[1]!)]))],
            engine is not [["1"]]);
    }
}
