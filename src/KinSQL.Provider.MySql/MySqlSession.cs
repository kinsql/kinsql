using System.Data;
using System.Security.Cryptography;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using MySqlConnector;

namespace KinSQL.Provider.MySql;

/// <summary>The server cannot refuse changes, so no connection was made.</summary>
public sealed class UnsafeServerException(bool isTooOld) : Exception(isTooOld
    ? "The server is too old to refuse changes. MySQL 5.7 or MariaDB 10.0 is needed."
    : "The server does not refuse changes in a read-only transaction.")
{
    public bool IsTooOld { get; } = isTooOld;
}

/// <summary>A text that is not allowed was going to run.</summary>
public sealed class QueryRefusedException(Refusal refusal) : Exception($"The query was refused: {refusal.Reason} {refusal.Word}".TrimEnd())
{
    public Refusal Refusal { get; } = refusal;
}

/// <summary>
/// A connection to MySQL or MariaDB that only reads. The server itself refuses
/// changes: each query runs in a read-only transaction.
/// </summary>
public sealed class MySqlSession : IAsyncDisposable
{
    // lock_wait_timeout: a query that waits for a change of structure makes all
    // the later ones wait too, and by default for a day or a year.
    // A connection of an account with init_connect could start without autocommit.
    private const string Setup =
        "SET SESSION TRANSACTION READ ONLY; SET SESSION autocommit = 1, lock_wait_timeout = 10, net_write_timeout = 600";

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(3);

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
    private MySqlConnection _connection;
    private QueryRun? _running;

    private MySqlSession(string connectionString)
    {
        _connectionString = connectionString;
        _connection = new MySqlConnection(connectionString);
    }

    public string ServerVersion { get; private set; } = "";
    public bool IsEncrypted { get; private set; }

    public static async Task<MySqlSession> OpenAsync(MySqlSettings settings, CancellationToken cancel = default)
    {
        var session = new MySqlSession(new MySqlConnectionStringBuilder
        {
            Server = settings.Host,
            Port = settings.Port,
            UserID = settings.User,
            Password = settings.Password,
            Database = settings.Database,
            SslMode = settings.Encryption switch
            {
                Encryption.Verified => MySqlSslMode.VerifyFull,
                Encryption.Required => MySqlSslMode.Required,
                _ => MySqlSslMode.Preferred,
            },
            TlsCipherSuites = Ciphers,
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
        }.ConnectionString);
        try
        {
            await session.ConnectAsync(cancel);
            await session.CheckProtectionAsync(cancel);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private async Task ConnectAsync(CancellationToken cancel)
    {
        await _connection.OpenAsync(cancel);
        await ExecuteAsync(Setup, cancel);
        ServerVersion = _connection.ServerVersion;
        await using var command = new MySqlCommand("SHOW SESSION STATUS LIKE 'Ssl_cipher'", _connection);
        await using var reader = await command.ExecuteReaderAsync(cancel);
        IsEncrypted = await reader.ReadAsync(cancel) && reader.GetString(1).Length > 0;
    }

    /// <summary>Compatible servers may accept the words of a read-only transaction and ignore them.</summary>
    private async Task CheckProtectionAsync(CancellationToken cancel)
    {
        try
        {
            await ExecuteAsync("START TRANSACTION READ ONLY", cancel);
        }
        catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.ParseError)
        {
            throw new UnsafeServerException(isTooOld: true);
        }
        try
        {
            // There is no such database, so nothing happens if it is not refused.
            await ExecuteAsync($"DROP TABLE IF EXISTS `kinsql_{RandomNumberGenerator.GetHexString(24, true)}`.`none`", cancel);
        }
        catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.CannotExecuteInReadOnlyTransaction)
        {
            await ExecuteAsync("ROLLBACK", cancel);
            return;
        }
        throw new UnsafeServerException(isTooOld: false);
    }

    /// <summary>Starts a query. Its rows can be read while they arrive.</summary>
    /// <exception cref="QueryRefusedException">It could change something.</exception>
    public QueryRun Start(string sql, long maxResultBytes = 4L * 1024 * 1024 * 1024)
    {
        if (ReadOnlyRule.Refuse(sql) is { } refusal) throw new QueryRefusedException(refusal);
        if (_running is { Completion.IsCompleted: false }) throw new InvalidOperationException("A query is already running");
        return _running = new QueryRun((run, cancel) => FetchAsync(sql, maxResultBytes, run, cancel));
    }

    private async Task FetchAsync(string sql, long maxResultBytes, QueryRun run, CancellationToken cancel)
    {
        if (_connection.State != ConnectionState.Open)
        {
            // It was lost before. Nothing was open in it, because it only reads.
            await CloseAsync(_connection);
            _connection = new MySqlConnection(_connectionString);
            await ConnectAsync(cancel);
            await CheckProtectionAsync(cancel);
        }
        var connection = _connection;
        var reading = ReadAsync(connection, sql, maxResultBytes, run, cancel);
        await Task.WhenAny(reading, DeadlineAsync(reading, cancel));
        if (!reading.IsCompleted)
        {
            // The network does not answer. The driver ends by itself when it finds out.
            _connection = new MySqlConnection(_connectionString);
            _ = reading.ContinueWith(ended => { _ = ended.Exception; return CloseAsync(connection); }, TaskScheduler.Default);
            throw new OutcomeUnknownException(new TimeoutException("The server did not answer to the request to stop"));
        }
        try
        {
            await reading;
        }
        catch (Exception e) when (cancel.IsCancellationRequested && e is not ResultTooLargeException)
        {
            // While the connection works, the server has answered that it stopped.
            if (connection.State != ConnectionState.Open) throw new OutcomeUnknownException(e);
            if (e is OperationCanceledException or MySqlException { ErrorCode: MySqlErrorCode.QueryInterrupted }) throw new OperationCanceledException(cancel);
            throw;
        }
    }

    /// <summary>Ends some time after the query was asked to stop, or when it ended.</summary>
    private static async Task DeadlineAsync(Task query, CancellationToken cancel)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = cancel.Register(asked.SetResult);
        await Task.WhenAny(query, asked.Task);
        if (!query.IsCompleted) await Task.WhenAny(query, Task.Delay(StopTimeout, CancellationToken.None));
    }

    private static async Task ReadAsync(MySqlConnection connection, string sql, long maxResultBytes, QueryRun run, CancellationToken cancel)
    {
        await ExecuteAsync(connection, "START TRANSACTION READ ONLY", cancel);
        try
        {
            await using var command = new MySqlCommand(sql, connection);
            var reader = await command.ExecuteReaderAsync(cancel);
            var finished = false;
            try
            {
                var decoder = new RowDecoder(reader);
                var store = new ResultStore(decoder.Columns, maxResultBytes);
                run.HasColumns(store);
                var row = new RowWriter();
                while (await reader.ReadAsync(cancel))
                {
                    // The rows that already arrived are read without checking it. After
                    // the deadline nobody waits for this, so nothing may be added.
                    cancel.ThrowIfCancellationRequested();
                    row.Clear();
                    decoder.Read(row);
                    store.Add(row);
                }
                finished = true;
            }
            finally
            {
                // Closing the reader waits for all the rows, unless the server is told to stop.
                if (!finished) command.Cancel();
                await reader.DisposeAsync();
            }
        }
        finally
        {
            if (connection.State == ConnectionState.Open) await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
        }
    }

    private Task ExecuteAsync(string sql, CancellationToken cancel) => ExecuteAsync(_connection, sql, cancel);

    private static async Task ExecuteAsync(MySqlConnection connection, string sql, CancellationToken cancel)
    {
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancel);
    }

    /// <summary>Says goodbye to the server, but does not wait long for a network that does not answer.</summary>
    private static async Task CloseAsync(MySqlConnection connection)
    {
        var closing = Task.Run(async () => await connection.DisposeAsync());
        await Task.WhenAny(closing, Task.Delay(CloseTimeout));
        _ = closing.ContinueWith(ended => _ = ended.Exception, TaskScheduler.Default);
    }

    public async ValueTask DisposeAsync()
    {
        if (_running is { } run)
        {
            run.Cancel();
            await run.Completion;
        }
        await CloseAsync(_connection);
    }
}
