using System.Data;
using System.Data.Common;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Connections;

/// <summary>
/// The part that changes things. An error is only reported as an error if the server answered it. If not, what
/// happened is not known, and it is said.
/// </summary>
public abstract partial class SqlSession
{
    // It is undone when the statement fails, so an error does not take the rest of the transaction with it. It
    // also shows whether the transaction is still open.
    private const string Step = "kinsql_step";

    public TransactionState Transaction { get; private set; }

    public bool CanWrite => settings.CanWrite;

    /// <summary>From here on the connection lets things change, until <see cref="Setup"/> runs again.</summary>
    protected abstract string AllowWrites { get; }

    /// <summary>Starts a transaction that can write.</summary>
    protected abstract string BeginWrite { get; }

    /// <summary>Whether the server answered with this error. If not, it comes from the driver or from the network.</summary>
    protected virtual bool IsAnswer(Exception error) => error is DbException { SqlState: not null };

    /// <summary>Whether the server refused the query because it changes something.</summary>
    public abstract bool NeedsWriting(Exception error);

    /// <summary>Where a table is looked for now, if its schema is not written.</summary>
    protected abstract Task<string> ReadDefaultSchemaAsync(DbConnection connection, CancellationToken cancel);

    /// <summary>After undoing. Some tables of MySQL cannot undo.</summary>
    protected virtual Task<bool> WasAllUndoneAsync(DbConnection connection) => Task.FromResult(true);

    /// <summary>What an edit needs so that no value is changed in silence, and how to leave it as it was.</summary>
    protected virtual (string Before, string After)? StrictEdits => null;

    protected virtual async Task<bool> IsInTransactionAsync(DbConnection connection)
    {
        try
        {
            await ExecuteAsync(connection, $"SAVEPOINT {Step}", CancellationToken.None);
            await ExecuteAsync(connection, $"RELEASE SAVEPOINT {Step}", CancellationToken.None);
            return true;
        }
        catch (Exception e) when (IsAnswer(e) && connection.State == ConnectionState.Open)
        {
            return false;
        }
    }

    private bool Answered(Exception error, DbConnection connection) =>
        connection.State == ConnectionState.Open && IsAnswer(error is OperationCanceledException { InnerException: { } inner } ? inner : error);

    private void CheckTransaction()
    {
        if (Transaction is TransactionState.Lost or TransactionState.Ended) throw new TransactionLostException(Transaction);
    }

    private TransactionLostException Lose(Exception? cause)
    {
        Transaction = TransactionState.Lost;
        return new TransactionLostException(TransactionState.Lost, cause);
    }

    private async Task DiscardAsync(DbConnection connection)
    {
        if (_connection == connection) _connection = null;
        await CloseAsync(connection);
    }

    /// <summary>Makes the connection refuse changes again. If that fails, it is never used again.</summary>
    private async Task ProtectAsync(DbConnection connection)
    {
        try
        {
            await ExecuteAsync(connection, Setup, CancellationToken.None);
            if (_hasState) DefaultSchema = await ReadDefaultSchemaAsync(connection, CancellationToken.None);
        }
        catch (Exception)
        {
            // What the user asked for already ended, so this does not change its result.
            await DiscardAsync(connection);
        }
    }

    /// <summary>One statement that is saved when it ends.</summary>
    private async Task WriteAsync(DbConnection connection, string sql, StatementInfo info, long maxResultBytes, QueryRun run, CancellationToken cancel)
    {
        await ExecuteAsync(connection, AllowWrites, CancellationToken.None);
        if (cancel.IsCancellationRequested)
        {
            await ProtectAsync(connection);
            throw new OperationCanceledException(cancel);
        }
        try
        {
            await ReadWrittenAsync(connection, sql, maxResultBytes, run, cancel);
            _hasState |= info.LeavesState;
        }
        catch (Exception e)
        {
            if (!Answered(e, connection))
            {
                await DiscardAsync(connection);
                throw new OutcomeUnknownException(e);
            }
            // A procedure can have changed settings before it failed.
            _hasState |= info.LeavesState;
            await ProtectAsync(connection);
            throw;
        }
        await ProtectAsync(connection);
    }

    /// <summary>One statement inside the transaction of the user. If it fails, only what it did is undone.</summary>
    private async Task RunInTransactionAsync(DbConnection connection, string sql, StatementInfo? write, long maxResultBytes, QueryRun run, CancellationToken cancel)
    {
        try
        {
            await ExecuteAsync(connection, $"SAVEPOINT {Step}", CancellationToken.None);
        }
        catch (Exception e)
        {
            await DiscardAsync(connection);
            throw Lose(e);
        }
        try
        {
            if (write == null) await ReadRowsAsync(connection, sql, maxResultBytes, run, cancel);
            else await ReadWrittenAsync(connection, sql, maxResultBytes, run, cancel);
        }
        catch (Exception e)
        {
            if (await UndoStepAsync(connection))
            {
                if (write is { LeavesState: true }) await SetUpInTransactionAsync(connection);
                throw;
            }
            await DiscardAsync(connection);
            var lost = Lose(e);
            // What is called could have saved something by itself.
            if (write is { LeavesState: true }) throw new OutcomeUnknownException(e);
            throw lost;
        }
        if (!await TryAsync(connection, $"RELEASE SAVEPOINT {Step}"))
        {
            if (connection.State != ConnectionState.Open)
            {
                await DiscardAsync(connection);
                if (write is { LeavesState: true })
                {
                    Transaction = TransactionState.Lost;
                    throw new OutcomeUnknownException(null);
                }
                throw Lose(null);
            }
            Transaction = TransactionState.Ended;
            _hasState = true;
            await ProtectAsync(connection);
            return;
        }
        if (write is { LeavesState: true }) await SetUpInTransactionAsync(connection);
    }

    /// <summary>Like <see cref="ProtectAsync"/>, for the settings that matter while the transaction goes on.</summary>
    private async Task SetUpInTransactionAsync(DbConnection connection)
    {
        _hasState = true;
        try
        {
            await ExecuteAsync(connection, Setup, CancellationToken.None);
            DefaultSchema = await ReadDefaultSchemaAsync(connection, CancellationToken.None);
        }
        catch (Exception e)
        {
            await DiscardAsync(connection);
            throw Lose(e);
        }
    }

    /// <summary>A request to stop can arrive late and stop this instead, so it is tried twice.</summary>
    private static async Task<bool> UndoStepAsync(DbConnection connection)
    {
        const string sql = $"ROLLBACK TO SAVEPOINT {Step}";
        return await TryAsync(connection, sql) || (connection.State == ConnectionState.Open && await TryAsync(connection, sql));
    }

    /// <returns>False if the server refuses it or does not answer.</returns>
    private static async Task<bool> TryAsync(DbConnection connection, string sql)
    {
        try
        {
            await ExecuteAsync(connection, sql, CancellationToken.None);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs something that writes until the server says how it ended. Being too large or closing the result does not
    /// stop it, because then it would not be known whether it was saved.
    /// </summary>
    private async Task ReadWrittenAsync(DbConnection connection, string sql, long maxResultBytes, QueryRun run, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, sql);
        using var stopping = StopWhenAsked(command, cancel);
        await using var asking = AskToStop(command, cancel);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        ResultStore? store = null;
        do
        {
            if (reader.FieldCount == 0) continue;
            var isFirst = store == null;
            if (!isFirst) run.MoreResults++;
            var decoder = isFirst ? CreateDecoder(reader) : null;
            if (decoder != null) run.HasColumns(store = new ResultStore(decoder.Columns, maxResultBytes));
            var row = new RowWriter();
            while (await reader.ReadAsync(CancellationToken.None))
            {
                if (decoder == null || run.IsTruncated) continue;
                row.Clear();
                decoder.Read(row);
                try
                {
                    store!.Add(row);
                }
                catch (Exception)
                {
                    // There is no space, or the result was closed.
                    run.IsTruncated = true;
                }
            }
        }
        while (await reader.NextResultAsync(CancellationToken.None));
        await reader.CloseAsync();
        if (reader.RecordsAffected >= 0) run.Affected = reader.RecordsAffected;
    }

    /// <summary>The server says whether it stopped, with the answer of the statement.</summary>
    private CancellationTokenRegistration AskToStop(DbCommand command, CancellationToken cancel) => cancel.Register(() => _ = Task.Run(() =>
    {
        try
        {
            Stop(command);
        }
        catch (Exception)
        {
            // It ended in the meantime, or the network does not work, and then the deadline decides.
        }
    }));

    /// <summary>From here on, nothing is saved until <see cref="CommitAsync"/>.</summary>
    public Task BeginAsync(CancellationToken cancel = default) => AloneAsync(async () =>
    {
        if (!settings.CanWrite) throw new QueryRefusedException(new(RefusalReason.ReadOnlyConnection));
        if (Transaction != TransactionState.None) throw new InvalidOperationException("There is already a transaction");
        var connection = await EnsureOpenAsync(cancel);
        var beginning = BeginWriteAsync(connection);
        if (!await EndsAsync(beginning, connection, cancel)) throw new OperationCanceledException(cancel);
        await beginning;
        Transaction = TransactionState.Open;
    });

    private async Task BeginWriteAsync(DbConnection connection)
    {
        try
        {
            await ExecuteAsync(connection, BeginWrite, CancellationToken.None);
        }
        catch (Exception e)
        {
            // Nothing was done yet.
            if (Answered(e, connection)) await ProtectAsync(connection);
            else await DiscardAsync(connection);
            throw;
        }
    }

    /// <summary>Saves the transaction. It is never repeated.</summary>
    /// <param name="cancel">Stops waiting for the server. Then the outcome is not known.</param>
    /// <exception cref="CommitFailedException">The server refused it.</exception>
    /// <exception cref="TransactionLostException">It was already lost, so nothing was saved.</exception>
    /// <exception cref="OutcomeUnknownException">The connection was lost before the server answered.</exception>
    public Task CommitAsync(CancellationToken cancel = default) => AloneAsync(async () =>
    {
        CheckTransaction();
        if (Transaction != TransactionState.Open || _connection is not { } connection) throw new InvalidOperationException("There is no transaction");
        await SaveAsync(connection, cancel);
    });

    private async Task SaveAsync(DbConnection connection, CancellationToken cancel)
    {
        // The request to save is only sent if the transaction is there. So, if it was lost before, it is known.
        var checking = IsInTransactionAsync(connection);
        var isOpen = false;
        Exception? problem = null;
        if (!await EndsAsync(checking, connection, cancel)) throw Lose(new TimeoutException("The server did not answer"));
        try
        {
            isOpen = await checking;
        }
        catch (Exception e)
        {
            problem = e;
        }
        if (!isOpen)
        {
            await DiscardAsync(connection);
            throw Lose(problem);
        }
        var saving = ExecuteAsync(connection, "COMMIT", CancellationToken.None);
        if (!await EndsAsync(saving, connection, cancel))
        {
            Transaction = TransactionState.None;
            throw new OutcomeUnknownException(new TimeoutException("The server did not answer"));
        }
        try
        {
            await saving;
        }
        catch (Exception e)
        {
            if (!Answered(e, connection))
            {
                await DiscardAsync(connection);
                Transaction = TransactionState.None;
                throw new OutcomeUnknownException(e);
            }
            var isStillOpen = false;
            try
            {
                isStillOpen = await IsInTransactionAsync(connection);
            }
            catch (Exception)
            {
                await DiscardAsync(connection);
            }
            Transaction = isStillOpen ? TransactionState.Open : TransactionState.None;
            if (!isStillOpen && _connection != null) await ProtectAsync(connection);
            throw new CommitFailedException(isStillOpen, e);
        }
        Transaction = TransactionState.None;
        await ProtectAsync(connection);
    }

    /// <summary>Undoes the transaction. If the server does not answer, the connection is closed and the server undoes it.</summary>
    /// <returns>False if some table could not undo its changes.</returns>
    public Task<bool> RollbackAsync(CancellationToken cancel = default) => AloneAsync(async () =>
    {
        var state = Transaction;
        Transaction = TransactionState.None;
        if (state != TransactionState.Open || _connection is not { } connection) return true;
        return await UndoWritesAsync(connection, cancel);
    });

    private async Task<bool> UndoWritesAsync(DbConnection connection, CancellationToken cancel)
    {
        var undoing = UndoAllAsync();
        if (!await EndsAsync(undoing, connection, cancel)) return true;
        return await undoing;

        async Task<bool> UndoAllAsync()
        {
            try
            {
                await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
                var all = await WasAllUndoneAsync(connection);
                await ProtectAsync(connection);
                return all;
            }
            catch (Exception)
            {
                await DiscardAsync(connection);
                return true;
            }
        }
    }

    /// <summary>
    /// Makes all the edits or none. Before each one, the row is locked and compared with what the user saw. Without an open
    /// transaction they are saved at the end. With one, they stay in it.
    /// </summary>
    /// <exception cref="EditConflictException">A row is not like the user saw it. Nothing was changed.</exception>
    /// <exception cref="OutcomeUnknownException">The connection was lost while saving.</exception>
    public Task ApplyAsync(IReadOnlyList<RowEdit> edits, CancellationToken cancel = default) => AloneAsync(async () =>
    {
        if (!settings.CanWrite) throw new QueryRefusedException(new(RefusalReason.ReadOnlyConnection));
        CheckTransaction();
        var connection = await EnsureOpenAsync(cancel);
        var isInside = Transaction == TransactionState.Open;
        var editing = EditAllAsync(connection, edits, isInside, cancel);
        if (!await EndsAsync(editing, connection, cancel)) throw isInside ? Lose(null) : new OperationCanceledException(cancel);
        try
        {
            await editing;
        }
        catch (Exception e)
        {
            var isOpen = connection.State == ConnectionState.Open;
            if (!isInside)
            {
                // Saving was not asked for, so without a connection it is undone as well.
                if (isOpen) await UndoWritesAsync(connection, cancel);
                else await DiscardAsync(connection);
            }
            else if (!await UndoStepAsync(connection))
            {
                await DiscardAsync(connection);
                throw Lose(e);
            }
            if (cancel.IsCancellationRequested && isOpen && (e is OperationCanceledException || IsStopped(e))) throw new OperationCanceledException(cancel);
            throw;
        }
        if (isInside) return;
        Transaction = TransactionState.Open;
        try
        {
            await SaveAsync(connection, cancel);
        }
        catch (CommitFailedException e) when (e.IsOpen)
        {
            await UndoWritesAsync(connection, cancel);
            Transaction = TransactionState.None;
            throw new CommitFailedException(false, e.InnerException!);
        }
        catch (TransactionLostException e)
        {
            // This transaction was not of the user, so there is nothing to tell apart from the error.
            Transaction = TransactionState.None;
            throw new CommitFailedException(false, e.InnerException ?? e);
        }
    });

    private async Task EditAllAsync(DbConnection connection, IReadOnlyList<RowEdit> edits, bool isInside, CancellationToken cancel)
    {
        await ExecuteAsync(connection, isInside ? $"SAVEPOINT {Step}" : BeginWrite, CancellationToken.None);
        if (StrictEdits is not { } strict)
        {
            await EditEachAsync(connection, edits, cancel);
        }
        else
        {
            await ExecuteAsync(connection, strict.Before, CancellationToken.None);
            try
            {
                await EditEachAsync(connection, edits, cancel);
            }
            finally
            {
                await TryAsync(connection, strict.After);
            }
        }
        if (isInside) await ExecuteAsync(connection, $"RELEASE SAVEPOINT {Step}", CancellationToken.None);
    }

    private async Task EditEachAsync(DbConnection connection, IReadOnlyList<RowEdit> edits, CancellationToken cancel)
    {
        for (var i = 0; i < edits.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            if (edits[i].Check is { } check) await CheckRowAsync(connection, i, check, edits[i], cancel);
            await using var command = CreateCommand(connection, edits[i].Sql);
            using var stopping = StopWhenAsked(command, cancel);
            await using var asking = AskToStop(command, cancel);
            var affected = await command.ExecuteNonQueryAsync(CancellationToken.None);
            if (affected != 1) throw new EditConflictException(i, ConflictReason.NotOneRow, affected.ToString());
        }
    }

    private async Task CheckRowAsync(DbConnection connection, int index, string check, RowEdit edit, CancellationToken cancel)
    {
        await using var command = CreateCommand(connection, check);
        using var stopping = StopWhenAsked(command, cancel);
        await using var asking = AskToStop(command, cancel);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        var decoder = CreateDecoder(reader);
        if (!await reader.ReadAsync(CancellationToken.None)) throw new EditConflictException(index, ConflictReason.Gone);
        var row = new RowWriter();
        decoder.Read(row);
        if (await reader.ReadAsync(CancellationToken.None)) throw new EditConflictException(index, ConflictReason.NotOneRow, "2");
        if (FindDifference(row.Row, edit) is { } column) throw new EditConflictException(index, ConflictReason.Changed, column);
    }

    private static string? FindDifference(ReadOnlySpan<byte> now, RowEdit edit)
    {
        var current = new CellReader(now);
        var original = new CellReader(edit.Original.Span);
        foreach (var column in edit.Columns)
        {
            current.Next();
            original.Next();
            if (current.IsNull != original.IsNull || current.IsBinary != original.IsBinary || !current.Value.SequenceEqual(original.Value)) return column;
        }
        return null;
    }

    private async Task AloneAsync(Func<Task> work) => await AloneAsync(async () =>
    {
        await work();
        return true;
    });

    private async Task<T> AloneAsync<T>(Func<Task<T>> work)
    {
        await _busy.WaitAsync();
        try
        {
            return await work();
        }
        finally
        {
            _lastUsed = Environment.TickCount64;
            _busy.Release();
        }
    }
}
