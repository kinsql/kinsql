using KinSQL.Core.Queries;

namespace KinSQL.Core.Connections;

/// <summary>The part that changes how tables are.</summary>
public abstract partial class SqlSession
{
    /// <summary>
    /// Runs statements that the user saw, in order. It stops at the first one that fails, and it never repeats anything.
    /// The session is only for this.
    /// </summary>
    /// <param name="together">In one transaction. It is only possible if the server can undo changes of structure.</param>
    /// <exception cref="ChangeFailedException">It says how many were saved.</exception>
    /// <exception cref="OutcomeUnknownException">The connection was lost and it is not known whether they were saved.</exception>
    public async Task ChangeAsync(IReadOnlyList<string> statements, bool together, CancellationToken cancel = default)
    {
        // One alone is saved or not. Some, like CREATE INDEX CONCURRENTLY, do not accept a transaction.
        var inside = together && statements.Count > 1;
        if (inside) await BeginAsync(cancel);
        for (var i = 0; i < statements.Count; i++)
        {
            var run = Start(statements[i], write: true);
            await using var stopping = cancel.Register(run.Cancel);
            (await run.Store)?.Dispose();
            var outcome = await run.Completion;
            if (outcome == QueryOutcome.Complete) continue;
            if (inside && Transaction != TransactionState.None) await RollbackAsync(CancellationToken.None);
            // Without a COMMIT, the server undoes it even if the connection was lost.
            if (outcome == QueryOutcome.Unknown && !inside) throw run.Error as OutcomeUnknownException ?? new OutcomeUnknownException(run.Error!);
            throw new ChangeFailedException(i, inside ? 0 : i, run.Error ?? new OperationCanceledException(cancel));
        }
        if (inside) await CommitAsync(cancel);
    }
}

/// <param name="Index">The statement that failed.</param>
/// <param name="saved">How many were saved before it.</param>
public sealed class ChangeFailedException(int index, int saved, Exception cause) : Exception(cause.Message, cause)
{
    public int Index { get; } = index;
    public int Saved { get; } = saved;
}
