using System.Data;
using System.Data.Common;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Core.Connections;

/// <summary>
/// A connection to a server. It does one thing at a time. The server itself refuses changes: each query runs in a
/// read-only transaction, unless it is started as a write. What writes is never repeated, and if its end is not
/// known, it is said.
/// </summary>
public abstract partial class SqlSession(SqlDialect dialect, ConnectionSettings settings) : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _busy = new(1);
    private DbConnection? _connection;
    private QueryRun? _running;
    private long _lastUsed;
    private bool _hasState;
    private bool _wasOpen;

    /// <summary>After this time without use, the connection is tried before it is used.</summary>
    internal TimeSpan CheckAfter { get; set; } = TimeSpan.FromSeconds(30);

    public SqlDialect Dialect { get; } = dialect;
    public string ServerVersion { get; protected set; } = "";
    public bool IsEncrypted { get; protected set; }
    /// <summary>Where a table is looked for if its schema is not written. It can be empty.</summary>
    public string DefaultSchema { get; protected set; } = "";

    protected abstract DbConnection CreateConnection();

    /// <summary>Leaves the connection as it has to be: it refuses changes, and texts are read in the way that KinSQL expects.</summary>
    protected abstract string Setup { get; }

    /// <summary>Sets up a connection that was just opened, and checks that the server refuses changes in it.</summary>
    protected abstract Task PrepareAsync(DbConnection connection, CancellationToken cancel);

    protected abstract string BeginReadOnly { get; }

    protected abstract RowDecoder CreateDecoder(DbDataReader reader);

    /// <summary>Whether the error is how the server says that it stopped because it was asked to.</summary>
    protected abstract bool IsStopped(Exception error);

    protected virtual DbCommand CreateCommand(DbConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private DbCommand CreateCommand(DbConnection connection, SqlQuery query) => query.Marks.Count == 0 ? CreateCommand(connection, query.Sql) : CreateCommandWithValues(connection, query);

    /// <summary>The same, with each value as a parameter of the driver.</summary>
    protected abstract DbCommand CreateCommandWithValues(DbConnection connection, SqlQuery query);

    protected virtual void Stop(DbCommand command) => command.Cancel();

    /// <summary>For drivers that do not tell the server to stop by themselves.</summary>
    protected virtual IDisposable? StopWhenAsked(DbCommand command, CancellationToken cancel) => null;

    /// <summary>The schemas or databases that the user can see.</summary>
    public abstract Task<IReadOnlyList<string>> ListSchemasAsync(CancellationToken cancel = default);

    public abstract Task<IReadOnlyList<SchemaObject>> ListObjectsAsync(string schema, CancellationToken cancel = default);

    public abstract Task<TableInfo> DescribeAsync(string schema, string table, CancellationToken cancel = default);

    /// <summary>Everything that a table or a view has.</summary>
    public abstract Task<TableDetails> InspectAsync(SchemaObject item, CancellationToken cancel = default);

    /// <summary>The foreign keys of other tables, and of this one, that refer to it. Only the ones that the account can see. It can take a while.</summary>
    public abstract Task<IReadOnlyList<RowLink>> ListReferringAsync(SchemaObject item, CancellationToken cancel = default);

    /// <summary>The SQL that makes it again.</summary>
    public abstract Task<IReadOnlyList<DefinitionPart>> DefineAsync(SchemaObject item, CancellationToken cancel = default);

    /// <summary>Who can use it. It is empty if the database has no users, or if this one cannot see it.</summary>
    public virtual Task<IReadOnlyList<Grant>> ListGrantsAsync(SchemaObject item, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<Grant>>([]);

    /// <summary>How many rows a table has, as the server guesses it without counting them. It is null if it does not know.</summary>
    public abstract Task<long?> EstimateRowsAsync(string schema, string table, CancellationToken cancel = default);

    /// <summary>What the server said of an error, or null if the error is not of the server.</summary>
    public abstract ServerError? Explain(Exception error);

    /// <summary>The number of the session in the server, to find it among the others. Zero if it has none.</summary>
    public int ProcessId { get; protected set; }

    /// <summary>It was open, and the connection is not there any more.</summary>
    public bool IsLost => _wasOpen && _connection is not { State: ConnectionState.Open };

    /// <summary>Asks the server for something, to know if it still answers. If it does not, it connects again.</summary>
    /// <exception cref="Exception">There is no connection.</exception>
    public Task CheckAsync(CancellationToken cancel = default) => AloneAsync(async () =>
    {
        if (Transaction != TransactionState.None) return;
        if (_connection is { State: ConnectionState.Open }) _lastUsed = 0;
        await EnsureOpenAsync(cancel);
    });

    /// <summary>Connects. If it fails, nothing is left open.</summary>
    protected async Task OpenAsync(CancellationToken cancel)
    {
        try
        {
            await EnsureOpenAsync(cancel);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts a query. Its rows can be read while they arrive.</summary>
    /// <param name="write">
    /// Lets it change things. Without an open transaction, what it does is saved when it ends.
    /// </param>
    /// <param name="mayChange">
    /// It is accepted that a read changes something if the server cannot refuse it. Without this, it does not run when
    /// <see cref="GuardsReads"/> is false.
    /// </param>
    /// <param name="values">What the parameters of the text are worth. Null if it has none, and then it is sent as it is.</param>
    /// <exception cref="QueryRefusedException">It could change something and it was not started as a write, or it cannot run.</exception>
    /// <exception cref="ArgumentException">There is a parameter without a value.</exception>
    public QueryRun Start(string sql, bool write = false, long maxResultBytes = 4L * 1024 * 1024 * 1024, bool mayChange = false, IReadOnlyList<ParameterValue>? values = null)
    {
        var query = ReadQuery(sql, values);
        var info = write ? Dialect.Classify(query.Masked) : new StatementInfo(StatementKind.Read) { Refusal = Dialect.RefuseToRead(query.Masked) };
        if (info.Refusal is { } refusal) throw new QueryRefusedException(refusal);
        if (info.Kind is not (StatementKind.Read or StatementKind.Write)) throw new InvalidOperationException("Transactions have their own methods");
        if (write && !settings.CanWrite) throw new QueryRefusedException(new(RefusalReason.ReadOnlyConnection));
        if (info.Commits && Transaction == TransactionState.Open) throw new QueryRefusedException(new(RefusalReason.CommitsTransaction));
        CheckTransaction();
        if (!write) CheckGuard(mayChange);
        if (_running is { Completion.IsCompleted: false }) throw new InvalidOperationException("A query is already running");
        return _running = new QueryRun((run, cancel) => FetchAsync(query, write ? info : null, new StoreTarget(maxResultBytes), run, cancel));
    }

    private SqlQuery ReadQuery(string sql, IReadOnlyList<ParameterValue>? values)
    {
        var query = SqlQuery.Read(sql, Dialect.Syntax, values);
        for (var i = 0; i < query.Marks.Count; i++)
        {
            if (Dialect.Check(query.ValueOf(i)) is { } problem) throw new FormatException($"The value of :{query.ValueOf(i).Name} cannot be sent: {problem}");
        }
        if (query.Marks.Count > 0 && SqlParameters.OtherMark(query.Masked, Dialect.Syntax) is { } other) throw new QueryRefusedException(new(RefusalReason.OtherMarks, other));
        return query;
    }

    private async Task<DbConnection> EnsureOpenAsync(CancellationToken cancel)
    {
        if (_connection is { State: ConnectionState.Open } open && await AnswersAsync(open)) return open;
        if (_connection is { } lost) await DiscardAsync(lost);
        // Going on in another connection as if nothing had happened could change other data than the user expects.
        if (Transaction == TransactionState.Open)
        {
            Transaction = TransactionState.Lost;
            throw new TransactionLostException(TransactionState.Lost);
        }
        if (_hasState)
        {
            _hasState = false;
            throw new StateLostException(null);
        }
        if (settings.BeforeOpen is { } before) await before(cancel);
        var connection = CreateConnection();
        try
        {
            await connection.OpenAsync(cancel);
            await PrepareAsync(connection, cancel);
        }
        catch
        {
            // Without the setup it could change something, so it is never used.
            await CloseAsync(connection);
            throw;
        }
        _lastUsed = Environment.TickCount64;
        _wasOpen = true;
        return _connection = _owner = connection;
    }

    /// <summary>
    /// After some time without use, or if the computer slept, the network may have forgotten the connection. Then
    /// a query would wait for minutes.
    /// </summary>
    private async Task<bool> AnswersAsync(DbConnection connection)
    {
        if (Environment.TickCount64 - _lastUsed < CheckAfter.TotalMilliseconds) return true;
        var checking = Task.Run(() => ExecuteAsync(connection, "SELECT 1", CancellationToken.None));
        try
        {
            await checking.WaitAsync(CheckTimeout);
            return true;
        }
        catch (Exception)
        {
            _ = checking.ContinueWith(ended => _ = ended.Exception, TaskScheduler.Default);
            return false;
        }
    }

    /// <param name="write">What it does, or null if it only reads.</param>
    private async Task FetchAsync(SqlQuery query, StatementInfo? write, IRowTarget target, QueryRun run, CancellationToken cancel)
    {
        await _busy.WaitAsync(cancel);
        try
        {
            CheckTransaction();
            var connection = await EnsureOpenAsync(cancel);
            var work = Transaction == TransactionState.Open ? RunInTransactionAsync(connection, query, write, target, run, cancel)
                : write != null ? WriteAsync(connection, query, write, target, run, cancel)
                : ReadAsync(connection, query, target, run, cancel);
            if (!await EndsAsync(work, connection, cancel))
                throw new OutcomeUnknownException(new TimeoutException("The server did not answer to the request to stop"));
            try
            {
                await work;
            }
            catch (Exception e) when (write == null && _hasState && connection.State != ConnectionState.Open && e is not (OutcomeUnknownException or TransactionLostException))
            {
                _hasState = false;
                throw new StateLostException(e);
            }
            catch (Exception e) when (cancel.IsCancellationRequested && e is not (ResultTooLargeException or OutcomeUnknownException or TransactionLostException))
            {
                // While the connection works, the server has answered that it stopped.
                if (connection.State != ConnectionState.Open) throw new OutcomeUnknownException(e);
                if (e is OperationCanceledException || IsStopped(e)) throw new OperationCanceledException(cancel);
                throw;
            }
        }
        finally
        {
            _lastUsed = Environment.TickCount64;
            _busy.Release();
        }
    }

    /// <summary>Waits for the work. After asking it to stop, only for some time.</summary>
    /// <returns>False if the network does not answer. Then the connection is not used any more.</returns>
    private async Task<bool> EndsAsync(Task work, DbConnection connection, CancellationToken cancel)
    {
        await Task.WhenAny(work, DeadlineAsync(work, cancel));
        if (work.IsCompleted) return true;
        // The driver ends by itself when it finds out.
        _connection = _owner = null;
        if (Transaction == TransactionState.Open) Transaction = TransactionState.Lost;
        _ = work.ContinueWith(ended => { _ = ended.Exception; return CloseAsync(connection); }, TaskScheduler.Default);
        return false;
    }

    /// <summary>Ends some time after the query was asked to stop, or when it ended.</summary>
    private static async Task DeadlineAsync(Task query, CancellationToken cancel)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = cancel.Register(asked.SetResult);
        await Task.WhenAny(query, asked.Task);
        if (!query.IsCompleted) await Task.WhenAny(query, Task.Delay(StopTimeout, CancellationToken.None));
    }

    private async Task ReadAsync(DbConnection connection, SqlQuery query, IRowTarget target, QueryRun run, CancellationToken cancel)
    {
        await ExecuteAsync(connection, BeginReadOnly, cancel);
        try
        {
            await ReadRowsAsync(connection, query, target, run, cancel);
        }
        catch
        {
            await UndoAsync(connection);
            throw;
        }
        await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
    }

    private async Task ReadRowsAsync(DbConnection connection, SqlQuery query, IRowTarget target, QueryRun run, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, query);
        using var stopping = StopWhenAsked(command, cancel);
        var reader = await command.ExecuteReaderAsync(cancel);
        var finished = false;
        try
        {
            var decoder = CreateDecoder(reader);
            target.Start(decoder.Columns, run);
            var row = new RowWriter();
            while (await reader.ReadAsync(cancel))
            {
                // The rows that already arrived are read without checking it. After
                // the deadline nobody waits for this, so nothing may be added.
                cancel.ThrowIfCancellationRequested();
                row.Clear();
                decoder.Read(row);
                target.Add(row);
            }
            finished = true;
        }
        finally
        {
            // Closing the reader waits for all the rows, unless the server is told to stop.
            if (!finished) Stop(command);
            await reader.DisposeAsync();
        }
    }

    /// <summary>Ends the transaction after an error, without hiding that error.</summary>
    private static async Task UndoAsync(DbConnection connection)
    {
        if (connection.State != ConnectionState.Open) return;
        try
        {
            await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
        }
        catch (DbException)
        {
            // What is left in it is not known, so the next query uses another one.
            await CloseAsync(connection);
        }
    }

    /// <summary>For what not every account can see. Without it, the rest is still useful.</summary>
    protected async Task<List<string?[]>> ListIfAllowedAsync(string sql, string[] parameters, CancellationToken cancel)
    {
        try
        {
            return await ListAsync(sql, parameters, cancel);
        }
        catch (DbException) when (!IsLost)
        {
            return [];
        }
    }

    /// <summary>For short lists, like the tables of a schema. The parameters are @p0, @p1…</summary>
    protected Task<List<string?[]>> ListAsync(string sql, string[] parameters, CancellationToken cancel) => ListAsync(connection =>
    {
        var command = CreateCommand(connection, sql);
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = $"@p{i}";
            parameter.Value = parameters[i];
            command.Parameters.Add(parameter);
        }
        return command;
    }, cancel);

    protected Task<List<string?[]>> ListAsync(SqlQuery query, CancellationToken cancel) => ListAsync(connection => CreateCommand(connection, query), cancel);

    private async Task<List<string?[]>> ListAsync(Func<DbConnection, DbCommand> create, CancellationToken cancel)
    {
        await _busy.WaitAsync(cancel);
        try
        {
            // Starting another transaction would end the one of the user.
            if (Transaction != TransactionState.None) throw new InvalidOperationException("There is an open transaction");
            var connection = await EnsureOpenAsync(cancel);
            await ExecuteAsync(connection, BeginReadOnly, cancel);
            try
            {
                await using var command = create(connection);
                using var stopping = StopWhenAsked(command, cancel);
                await using var reader = await command.ExecuteReaderAsync(cancel);
                var decoder = CreateDecoder(reader);
                var row = new RowWriter();
                var rows = new List<string?[]>();
                while (await reader.ReadAsync(cancel))
                {
                    row.Clear();
                    decoder.Read(row);
                    var cells = new CellReader(row.Row);
                    var values = new string?[decoder.Columns.Count];
                    for (var c = 0; c < values.Length; c++)
                    {
                        cells.Next();
                        values[c] = cells.IsNull ? null : cells.Text();
                    }
                    rows.Add(values);
                }
                return rows;
            }
            catch (Exception e) when (cancel.IsCancellationRequested && IsStopped(e))
            {
                throw new OperationCanceledException(e.Message, e, cancel);
            }
            finally
            {
                await UndoAsync(connection);
            }
        }
        finally
        {
            _lastUsed = Environment.TickCount64;
            _busy.Release();
        }
    }

    protected static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken cancel)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancel);
    }

    /// <summary>Says goodbye to the server, but does not wait long for a network that does not answer.</summary>
    private static async Task CloseAsync(DbConnection connection)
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
        if (_connection is { } connection) await CloseAsync(connection);
        _connection = null;
        GC.SuppressFinalize(this);
    }
}
