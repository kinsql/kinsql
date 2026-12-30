using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Tables;

/// <summary>A tab that changes how tables are. What runs is always shown before.</summary>
public abstract partial class StructureTab : DocumentTab
{
    private CancellationTokenSource? _stop;

    protected StructureTab(ITabHost host, Connection? connection)
    {
        Host = host;
        Connection = connection;
    }

    protected ITabHost Host { get; }

    [ObservableProperty] public partial bool IsWorking { get; private set; }

    /// <summary>How the last change went, or what is being done.</summary>
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; protected set; }

    public void Stop() => _stop?.Cancel();

    protected void Say(string message, bool isProblem = false) => (Message, HasProblem) = (message, isProblem);

    /// <summary>Shows the statements, runs them and says what happened. Nothing is repeated.</summary>
    /// <param name="request">Its SQL is written from the statements.</param>
    /// <returns>Whether all of them were saved.</returns>
    public async Task<bool> ApplyAsync(ReviewRequest request, IReadOnlyList<string> statements)
    {
        if (IsWorking || statements.Count == 0 || Connection is not { } connection) return false;
        if (!connection.CanWrite)
        {
            Say(T.Refused(new(Core.Sql.RefusalReason.ReadOnlyConnection)), true);
            return false;
        }
        var together = connection.Provider.Tables.ChangesTogether;
        var sql = Join(statements, together);
        request = request with
        {
            Sql = sql,
            Subtitle = request.Subtitle.Length > 0 || statements.Count == 1 ? request.Subtitle : together ? T.AppliedTogether : T.AppliedOneByOne,
            Production = connection.Profile.Environment == DatabaseEnvironment.Production ? connection.Name : "",
        };
        switch (await Host.Dialogs.ReviewAsync(request))
        {
            case ReviewAnswer.No: return false;
            case ReviewAnswer.Open: Host.OpenInEditor(connection, Schema, sql); return false;
        }
        return await RunAsync(connection, [.. statements.Select(statement => (SecretStatement)statement)], together, sql);
    }

    private static string Join(IReadOnlyList<string> statements, bool together)
    {
        var sql = string.Join("\n\n", statements.Select(statement => statement.TrimEnd().TrimEnd(';') + ";"));
        return together && statements.Count > 1 ? $"BEGIN;\n\n{sql}\n\nCOMMIT;" : sql;
    }

    /// <summary>Runs statements that the user saw in a form, and accepted there.</summary>
    public virtual async Task<bool> RunSeenAsync(IReadOnlyList<string> statements)
    {
        if (Connection is not { CanWrite: true } connection) return false;
        var together = connection.Provider.Tables.ChangesTogether;
        return await RunAsync(connection, [.. statements.Select(statement => (SecretStatement)statement)], together, Join(statements, together));
    }

    /// <summary>The same, with statements that may have a password. It is not kept in the history.</summary>
    public async Task<bool> RunSeenAsync(IReadOnlyList<SecretStatement> statements)
    {
        if (Connection is not { CanWrite: true } connection) return false;
        var together = connection.Provider.Tables.ChangesTogether;
        return await RunAsync(connection, statements, together, Join([.. statements.Select(statement => statement.Shown)], together));
    }

    private async Task<bool> RunAsync(Connection connection, IReadOnlyList<SecretStatement> statements, bool together, string sql)
    {
        if (IsWorking) return false;
        IsWorking = true;
        Say(T.ApplyingChanges);
        var (started, clock) = (DateTimeOffset.Now, Stopwatch.StartNew());
        using var stop = _stop = new CancellationTokenSource();
        var outcome = QueryOutcome.Complete;
        try
        {
            await using var session = await connection.OpenSessionAsync(Schema, stop.Token);
            await Task.Run(() => session.ChangeAsync([.. statements.Select(statement => statement.Sql)], together, stop.Token));
            Say(T.ChangesApplied(clock.Elapsed));
        }
        catch (ChangeFailedException failed)
        {
            outcome = failed.InnerException is OperationCanceledException ? QueryOutcome.Canceled : QueryOutcome.Failed;
            Say(T.ChangeFailed(outcome == QueryOutcome.Canceled ? T.CanceledTitle : statements[failed.Index].Hide(Errors.Describe(failed.InnerException!)), failed.Index + 1, failed.Saved, statements.Count), true);
        }
        catch (OutcomeUnknownException unknown)
        {
            outcome = QueryOutcome.Unknown;
            Say(T.CommitUnknown(Errors.Describe(unknown)), true);
        }
        catch (Exception error)
        {
            outcome = QueryOutcome.Failed;
            Say(T.ChangeFailed(Errors.Describe(error), 1, 0, statements.Count), true);
        }
        finally
        {
            _stop = null;
            IsWorking = false;
        }
        Host.Ran(new(connection.Profile.Id, connection.Name, Schema, sql, started, clock.Elapsed, 0, outcome.ToString()) { User = connection.Profile.User }, connection.Provider.Dialect.Syntax);
        connection.Catalog?.Forget();
        return outcome == QueryOutcome.Complete;
    }

    /// <summary>What is running goes on until the server answers.</summary>
    public override Task CloseSessionAsync()
    {
        Stop();
        return base.CloseSessionAsync();
    }
}
