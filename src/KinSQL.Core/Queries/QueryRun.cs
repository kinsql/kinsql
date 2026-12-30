using System.Diagnostics;
using KinSQL.Core.Results;

namespace KinSQL.Core.Queries;

public enum QueryOutcome
{
    /// <summary>All the rows arrived.</summary>
    Complete,
    /// <summary>The server confirmed that it stopped, as the user asked. The rows that had arrived can be read.</summary>
    Canceled,
    /// <summary>The space for temporary data ran out. The rows that had arrived can be read.</summary>
    TooLarge,
    /// <summary>The server or the connection reported an error.</summary>
    Failed,
    /// <summary>The connection was lost before knowing how it ended. It may still be running in the server.</summary>
    Unknown,
}

/// <summary>The connection was lost, so what happened in the server is not known.</summary>
public sealed class OutcomeUnknownException(Exception? cause)
    : Exception(cause?.Message ?? "The connection was lost", cause);

/// <summary>A query in progress or finished.</summary>
public sealed class QueryRun
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly TaskCompletionSource<ResultStore?> _store = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();

    /// <param name="fetch">
    /// Runs the query. It throws <see cref="OperationCanceledException"/> only if the server confirmed that it stopped.
    /// </param>
    public QueryRun(Func<QueryRun, CancellationToken, Task> fetch)
    {
        Completion = Task.Run(() => RunAsync(fetch));
    }

    /// <summary>Ready when the columns are known. It is null if the query ended before that.</summary>
    public Task<ResultStore?> Store => _store.Task;

    /// <summary>Never fails. The connection can be used again once it ends.</summary>
    public Task<QueryOutcome> Completion { get; }

    public bool CancelRequested => _cancel.IsCancellationRequested;
    public Exception? Error { get; private set; }
    /// <summary>The rows that it changed, if the server said it.</summary>
    public long? Affected { get; internal set; }
    /// <summary>
    /// After it failed or was stopped, whether what it had done was undone. It is false if something may have stayed, and
    /// null if it depends on the tables, like in MySQL.
    /// </summary>
    public bool? WasUndone { get; internal set; }
    /// <summary>It ended well, but not all of its rows were kept.</summary>
    public bool IsTruncated { get; internal set; }
    /// <summary>The results that it gave after the first one, which are not kept.</summary>
    public int MoreResults { get; internal set; }
    public TimeSpan Elapsed => _elapsed.Elapsed;

    /// <summary>
    /// Asks for it to stop, and does not wait. <see cref="Completion"/> says whether it did.
    /// </summary>
    public void Cancel() => _ = _cancel.CancelAsync();

    /// <summary>Lets the rows be read while they arrive.</summary>
    public void HasColumns(ResultStore store) => _store.TrySetResult(store);

    private async Task<QueryOutcome> RunAsync(Func<QueryRun, CancellationToken, Task> fetch)
    {
        try
        {
            await fetch(this, _cancel.Token);
            return QueryOutcome.Complete;
        }
        catch (ResultTooLargeException)
        {
            return QueryOutcome.TooLarge;
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
            return QueryOutcome.Canceled;
        }
        catch (OutcomeUnknownException e)
        {
            Error = e;
            return QueryOutcome.Unknown;
        }
        catch (Exception e)
        {
            Error = e;
            return QueryOutcome.Failed;
        }
        finally
        {
            _elapsed.Stop();
            _store.TrySetResult(null);
        }
    }
}
