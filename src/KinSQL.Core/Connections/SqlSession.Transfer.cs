using System.Data.Common;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Core.Connections;

/// <summary>The part that moves data between a database and a file. The rows never stay in memory.</summary>
public abstract partial class SqlSession
{
    /// <summary>Runs a query that only reads and writes its rows to a file.</summary>
    /// <param name="file">It gets its name only if all the rows arrived. It is closed at the end.</param>
    /// <param name="mayChange">Like in <see cref="Start"/>.</param>
    /// <param name="values">Like in <see cref="Start"/>.</param>
    public QueryRun Export(string sql, RowFile file, bool mayChange = false, IReadOnlyList<ParameterValue>? values = null)
    {
        var query = ReadQuery(sql, values);
        if (Dialect.RefuseToRead(query.Masked) is { } refusal) throw new QueryRefusedException(refusal);
        CheckTransaction();
        CheckGuard(mayChange);
        if (_running is { Completion.IsCompleted: false }) throw new InvalidOperationException("A query is already running");
        return _running = new QueryRun(async (run, cancel) =>
        {
            using (file)
            {
                await FetchAsync(query, null, new FileTarget(file), run, cancel);
                file.Finish();
            }
        });
    }

    /// <summary>Loads the rows of COPY … FROM STDIN.</summary>
    /// <param name="next">Gives each line, and null at the end.</param>
    protected virtual Task<long> CopyAsync(DbConnection connection, string sql, Func<string?> next, CancellationToken cancel) => throw new NotSupportedException();

    /// <summary>
    /// Runs a file of statements. The session is only for this: its connection is closed at the end.
    /// </summary>
    /// <param name="policy">With all or nothing, the transactions of the file are part of one that has everything.</param>
    public Task<ImportResult> ImportAsync(ScriptReader script, ImportPolicy policy, ImportProgress progress, CancellationToken cancel = default) => ImportAsync(async (connection, state) =>
    {
        while (script.Read())
        {
            state.Line = script.Line;
            cancel.ThrowIfCancellationRequested();
            var step = ScriptStep.Of(script, Dialect);
            switch (step.Kind)
            {
                case ScriptStepKind.Skip: continue;
                case ScriptStepKind.Begin or ScriptStepKind.Commit when policy == ImportPolicy.AllOrNothing: continue;
                case ScriptStepKind.Rollback when policy == ImportPolicy.AllOrNothing: throw new ScriptException(script.Line, "The file undoes a transaction, so it cannot be all or nothing");
                case ScriptStepKind.Begin:
                    if (Transaction == TransactionState.None) await BeginImportAsync(connection);
                    continue;
                case ScriptStepKind.Commit:
                    if (Transaction == TransactionState.Open) await SaveImportAsync(connection, state);
                    continue;
                case ScriptStepKind.Rollback:
                    if (Transaction == TransactionState.Open)
                    {
                        await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
                        Set(connection, TransactionState.None);
                        await ExecuteAsync(connection, AllowWrites, CancellationToken.None);
                        state.Pending = 0;
                    }
                    continue;
            }
            if (step.Info.Commits && Transaction == TransactionState.Open)
            {
                if (policy == ImportPolicy.AllOrNothing) throw new ScriptException(script.Line, "The server saves this statement at once, so it cannot be all or nothing");
                // The file says so: the server would do the same.
                await SaveImportAsync(connection, state);
            }
            // Settings go before the transaction, because some of them do nothing inside it.
            if (policy == ImportPolicy.AllOrNothing && Transaction == TransactionState.None && !step.Info.LeavesState) await BeginImportAsync(connection);
            state.Doubtful = 1;
            if (step.Kind == ScriptStepKind.Copy)
            {
                script.ReadLine();
                await CopyAsync(connection, script.Text, () => ScriptStep.NextRow(script, state.Line), cancel);
            }
            else await RunImportedAsync(connection, script.Text, cancel);
            // What is called can start a transaction, and then it is not saved yet.
            if (step.Info.LeavesState && Transaction == TransactionState.None && await IsInTransactionAsync(connection)) Set(connection, TransactionState.Open);
            state.Did(1, Transaction == TransactionState.Open);
            progress.Done++;
            if (step.Info.LeavesState)
            {
                await ExecuteAsync(connection, Transaction == TransactionState.Open ? SetupInTransaction : Setup, CancellationToken.None);
                await ExecuteAsync(connection, AllowWrites, CancellationToken.None);
            }
        }
        if (Transaction == TransactionState.Open) await SaveImportAsync(connection, state, isLast: true);
    }, cancel);

    /// <summary>
    /// Inserts the rows of a file. The session is only for this: its connection is closed at the end.
    /// </summary>
    /// <param name="rows">Each row with its line. It is read once.</param>
    /// <param name="reject">Receives each row that the server or the table did not accept, and why.</param>
    public Task<ImportResult> InsertAsync(RowInserter inserter, IEnumerable<(long Line, IReadOnlyList<string?> Values)> rows, ImportPolicy policy, ImportProgress progress,
        Action<long, IReadOnlyList<string?>, string> reject, CancellationToken cancel = default) => ImportAsync(async (connection, state) =>
    {
        if (policy == ImportPolicy.AllOrNothing && !inserter.CanUndo) throw new NotSupportedException("The engine of the table cannot undo");
        if (StrictEdits is { } strict) await ExecuteAsync(connection, strict.Before, CancellationToken.None);
        if (policy == ImportPolicy.AllOrNothing) await BeginImportAsync(connection);
        var batch = new List<(long Line, IReadOnlyList<string?> Values, string Text)>();
        var length = 0L;
        foreach (var (line, values) in rows)
        {
            cancel.ThrowIfCancellationRequested();
            string text;
            try
            {
                text = inserter.Row(values);
            }
            catch (FormatException e)
            {
                // The ones before it go first, so they are told in the order of the file.
                if (batch.Count > 0) await SendAsync();
                Refuse(line, values, e);
                continue;
            }
            batch.Add((line, values, text));
            length += text.Length;
            if (batch.Count >= inserter.MaxRows || length >= RowInserter.MaxLength) await SendAsync();
        }
        if (batch.Count > 0) await SendAsync();
        if (Transaction == TransactionState.Open) await SaveImportAsync(connection, state, isLast: true);

        void Refuse(long line, IReadOnlyList<string?> values, Exception reason)
        {
            state.Line = line;
            if (policy == ImportPolicy.AllOrNothing) throw new ScriptException(line, reason.Message);
            progress.Rejected++;
            reject(line, values, reason.Message);
        }

        async Task SendAsync()
        {
            state.Line = batch[0].Line;
            var isInside = Transaction == TransactionState.Open;
            if (isInside) await ExecuteAsync(connection, $"SAVEPOINT {Step}", CancellationToken.None);
            try
            {
                await InsertAllAsync(batch.Select(row => row.Text), batch.Count);
            }
            catch (Exception e) when (Answered(e, connection) && !IsStopped(e) && !cancel.IsCancellationRequested)
            {
                state.Doubtful = 0;
                if (isInside && !await UndoStepAsync(connection)) throw Lose(connection, e);
                if (batch is [var only])
                {
                    Refuse(only.Line, only.Values, e);
                    batch.Clear();
                    length = 0;
                    return;
                }
                // The server refused the statement and undid it. One by one, it says which rows are wrong.
                foreach (var row in batch)
                {
                    cancel.ThrowIfCancellationRequested();
                    try
                    {
                        state.Line = row.Line;
                        await InsertAllAsync([row.Text], 1);
                    }
                    catch (Exception problem) when (Answered(problem, connection) && !IsStopped(problem))
                    {
                        state.Doubtful = 0;
                        Refuse(row.Line, row.Values, problem);
                    }
                }
            }
            batch.Clear();
            length = 0;
        }

        async Task InsertAllAsync(IEnumerable<string> texts, int count)
        {
            state.Doubtful = count;
            var affected = await RunImportedAsync(connection, inserter.Statement(texts), cancel);
            state.Did(affected, Transaction == TransactionState.Open);
            progress.Done += affected;
            if (affected != count) throw new InvalidOperationException($"The table took {affected} rows of {count}. A trigger or a rule could be leaving them out");
        }
    }, cancel);

    private sealed class ImportState
    {
        public long Line { get; set; }
        public long Saved { get; private set; }
        /// <summary>Done in the open transaction.</summary>
        public long Pending { get; set; }
        /// <summary>What is being done now.</summary>
        public long Doubtful { get; set; }

        public void Did(long count, bool isInside)
        {
            if (isInside) Pending += count;
            else Saved += count;
            Doubtful = 0;
        }

        public void SavedAll() => (Saved, Pending, Doubtful, IsSaving) = (Saved + Pending, 0, 0, false);

        /// <summary>The server was asked to save the transaction.</summary>
        public bool IsSaving { get; set; }
    }

    private async Task BeginImportAsync(DbConnection connection)
    {
        await ExecuteAsync(connection, BeginWrite, CancellationToken.None);
        Set(connection, TransactionState.Open);
    }

    /// <param name="isLast">After it nothing else is sent, so nothing can hide that it went well.</param>
    private async Task SaveImportAsync(DbConnection connection, ImportState state, bool isLast = false)
    {
        state.Doubtful = state.Pending;
        state.IsSaving = true;
        // Only one deadline counts, and it is the one of the whole import.
        await SaveAsync(connection, CancellationToken.None);
        state.SavedAll();
        if (isLast) return;
        if (_connection != connection) throw new IOException("The connection was lost after saving");
        // Saving takes the permission away.
        await ExecuteAsync(connection, AllowWrites, CancellationToken.None);
    }

    private async Task<int> RunImportedAsync(DbConnection connection, string sql, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, sql);
        using var stopping = StopWhenAsked(command, cancel);
        await using var asking = AskToStop(command, cancel);
        return await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private Task<ImportResult> ImportAsync(Func<DbConnection, ImportState, Task> work, CancellationToken cancel) => AloneAsync(async () =>
    {
        if (!settings.CanWrite) throw new QueryRefusedException(new(RefusalReason.ReadOnlyConnection));
        if (Transaction != TransactionState.None) throw new InvalidOperationException("There is an open transaction");
        var connection = await EnsureOpenAsync(cancel);
        var state = new ImportState();
        try
        {
            await ExecuteAsync(connection, AllowWrites, CancellationToken.None);
            var working = Task.Run(() => work(connection, state), CancellationToken.None);
            if (!await EndsAsync(working, connection, cancel))
                return new ImportResult(state.IsSaving || (state.Doubtful > 0 && !(Transaction == TransactionState.Lost)) ? ImportOutcome.Unknown : ImportOutcome.Canceled, state.Saved, state.IsSaving || !(Transaction == TransactionState.Lost) ? state.Doubtful : 0, state.Line);
            await working;
            return new ImportResult(ImportOutcome.Complete, state.Saved);
        }
        catch (Exception e)
        {
            // In a transaction that was not asked to be saved, nothing is in doubt.
            var isInside = Transaction != TransactionState.None;
            if (e is OutcomeUnknownException || (!isInside && state.Doubtful > 0 && !Answered(e, connection) && e is not (CommitFailedException or TransactionLostException or InvalidOperationException)))
                return new ImportResult(ImportOutcome.Unknown, state.Saved, state.Doubtful, state.Line, e);
            var isCanceled = cancel.IsCancellationRequested && (e is OperationCanceledException || IsStopped(e));
            return new ImportResult(isCanceled ? ImportOutcome.Canceled : ImportOutcome.Failed, state.Saved, 0, state.Line, e);
        }
        finally
        {
            // Closing also undoes what was not saved. The settings of a file are not for anything else.
            var wasOpen = Transaction == TransactionState.Open;
            Transaction = TransactionState.None;
            if (wasOpen && connection.State == System.Data.ConnectionState.Open) await UndoWritesAsync(connection, cancel);
            await DiscardAsync(connection);
            _hasState = false;
        }
    });

    /// <summary>Where the rows of a query go.</summary>
    private interface IRowTarget
    {
        void Start(IReadOnlyList<ResultColumn> columns, QueryRun run);
        void Add(RowWriter row);
    }

    private sealed class StoreTarget(long maxBytes) : IRowTarget
    {
        private ResultStore? _store;

        public void Start(IReadOnlyList<ResultColumn> columns, QueryRun run) => run.HasColumns(_store = new ResultStore(columns, maxBytes));
        public void Add(RowWriter row) => _store!.Add(row);
    }

    private sealed class FileTarget(RowFile file) : IRowTarget
    {
        public void Start(IReadOnlyList<ResultColumn> columns, QueryRun run) => file.Start(columns);
        public void Add(RowWriter row) => file.Add(row.Row);
    }
}
