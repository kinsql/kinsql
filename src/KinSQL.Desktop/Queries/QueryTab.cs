using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>A tab with a text, its connection to the server and its results.</summary>
public sealed partial class QueryTab : ViewModel
{
    private const int MaxResults = 50;
    private static readonly SqlDialect AnyDialect = Providers.All[0].Dialect;

    private readonly ITabHost _host;
    private SqlSession? _session;
    private QueryRun? _run;
    private bool _stop;

    public QueryTab(ITabHost host, Connection? connection, string text = "", string? id = null)
    {
        _host = host;
        Id = id ?? Guid.NewGuid().ToString("N");
        Document = new SqlDocument(connection?.Provider.Dialect ?? AnyDialect, text);
        Document.Text.Changed += (_, _) => Changed();
        Connection = connection;
    }

    public string Id { get; }
    public SqlDocument Document { get; }
    public ObservableCollection<QueryResult> Results { get; } = [];
    public int Caret { get; set; }
    public Avalonia.Vector Scroll { get; set; }

    /// <summary>When it was changed, if it has not been saved since.</summary>
    public DateTime? Unsaved { get; private set; }

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial Connection? Connection { get; set; }
    [ObservableProperty] public partial string Schema { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial QueryResult? Selected { get; set; }
    [ObservableProperty] public partial bool HasSeveralResults { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsStopping { get; private set; }

    public bool IsIdle => !IsRunning;

    partial void OnConnectionChanged(Connection? value)
    {
        Document.Dialect = value?.Provider.Dialect ?? AnyDialect;
        Schema = "";
        _ = CloseSessionAsync();
        Changed();
    }

    partial void OnSchemaChanged(string value)
    {
        _ = CloseSessionAsync();
        Changed();
    }

    partial void OnTitleChanged(string value) => Changed();

    private void Changed() => Unsaved = DateTime.UtcNow;

    public Draft ToDraft()
    {
        Unsaved = null;
        return new(Id, Connection?.Profile.Id ?? "", Schema, Title, "", Caret);
    }

    /// <summary>Runs the statement where the caret is, or what is selected.</summary>
    public Task RunAsync(int caret, string selection) => RunAsync(async () =>
    {
        if (selection.Trim().Length > 0) return Split(selection);
        var statements = await Document.StatementsAsync();
        return SqlScript.At(statements, caret) is { } one ? [Document.Text.GetText(one.Start, one.Length)] : [];
    });

    public Task RunAllAsync() => RunAsync(async () =>
    {
        var statements = await Document.StatementsAsync();
        var text = Document.Text.Text;
        return [.. statements.Select(statement => statement.In(text))];
    });

    private List<string> Split(string text) => SqlScript.Split(text, Document.Dialect.Syntax).ConvertAll(statement => statement.In(text));

    private async Task RunAsync(Func<Task<List<string>>> find)
    {
        if (IsRunning) return;
        if (Connection is not { } connection)
        {
            Status = T.ChooseConnection;
            return;
        }
        await BusyAsync(async () =>
        {
            var texts = await find();
            // All of them are looked at before running the first one.
            var statements = Look(texts, connection);
            if (HasEdits && !await _host.Dialogs.ConfirmAsync(T.DiscardEditsQuestion(EditCount), T.DiscardEdits)) return;
            if (!await ConfirmWritesAsync(statements, connection)) return;
            if (!connection.IsConnected && !await _host.ConnectAsync(connection)) return;
            Clear();
            Status = T.Connecting;
            var session = await SessionAsync(connection);
            for (var i = 0; i < statements.Count && !_stop; i++)
            {
                if (!await RunOneAsync(session, connection, i + 1, statements[i])) break;
            }
        });
    }

    private async Task BusyAsync(Func<Task> work)
    {
        if (IsRunning) return;
        IsRunning = true;
        _stop = false;
        _waiting = new CancellationTokenSource();
        try
        {
            await work();
        }
        catch (Exception error)
        {
            Status = Errors.Describe(error);
        }
        finally
        {
            _run = null;
            _waiting = null;
            _progress = null;
            IsRunning = IsStopping = false;
            ShowTransaction();
        }
    }

    private async Task<SqlSession> SessionAsync(Connection connection)
    {
        if (_session is { } open) return open;
        var stop = _waiting!.Token;
        stop.ThrowIfCancellationRequested();
        var session = await connection.OpenSessionAsync(Schema, stop);
        if (_stop)
        {
            // The tab was closed, or its connection was changed, while it was opening. It must not run anything.
            await Task.Run(async () => await session.DisposeAsync());
            throw new OperationCanceledException(stop);
        }
        return _session = session;
    }

    private sealed record Ready(string Sql, StatementInfo Info);

    /// <summary>What each statement does.</summary>
    /// <exception cref="QueryRefusedException">One of them cannot run. None did.</exception>
    private List<Ready> Look(List<string> texts, Connection connection)
    {
        if (texts.Count == 0) throw new QueryRefusedException(new Refusal(RefusalReason.Empty));
        var isOpen = Transaction == TransactionState.Open;
        var ready = new List<Ready>();
        foreach (var sql in texts)
        {
            var info = connection.CanWrite ? Document.Dialect.Classify(sql) : new(StatementKind.Read) { Refusal = Document.Dialect.RefuseToRead(sql) };
            if (info.Refusal is { } refusal) throw new QueryRefusedException(refusal);
            if (info.Commits && isOpen) throw new QueryRefusedException(new(RefusalReason.CommitsTransaction));
            if (info.Kind == StatementKind.Begin && isOpen) throw new QueryRefusedException(new(RefusalReason.TransactionControl, "BEGIN"));
            isOpen = info.Kind switch { StatementKind.Begin => true, StatementKind.Commit or StatementKind.Rollback => false, _ => isOpen };
            ready.Add(new(sql, info));
        }
        return ready;
    }

    /// <summary>In production every change is confirmed. In the other ones, only what changes a whole table.</summary>
    private async Task<bool> ConfirmWritesAsync(List<Ready> statements, Connection connection)
    {
        var writes = statements.Where(statement => statement.Info.Kind == StatementKind.Write).ToList();
        var isBroad = writes.Any(statement => statement.Info.IsBroad);
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (writes.Count == 0 || !(isProduction || isBroad)) return true;
        var shown = isProduction ? writes : [.. writes.Where(statement => statement.Info.IsBroad)];
        return await _host.Dialogs.ConfirmSqlAsync(T.ConfirmWrites(writes.Count, connection.Name, isProduction, isBroad), Join(shown.Select(statement => statement.Sql)), T.Run, isDanger: true);
    }

    private static string Join(IEnumerable<string> statements)
    {
        const int Most = 100_000;
        var text = string.Join(";\n\n", statements) + ";";
        return text.Length > Most ? $"{text[..Most]}\n…" : text;
    }

    private async Task<bool> RunOneAsync(SqlSession session, Connection connection, int number, Ready statement)
    {
        var result = new QueryResult(number, statement.Sql);
        if (Results.Count == MaxResults)
        {
            Results[0].Dispose();
            Results.RemoveAt(0);
        }
        Results.Add(result);
        HasSeveralResults = Results.Count > 1;
        Selected = result;
        if (statement.Info.Kind is StatementKind.Begin or StatementKind.Commit or StatementKind.Rollback)
            return await ControlAsync(session, connection, statement.Info.Kind, result);

        var isWrite = statement.Info.Kind == StatementKind.Write;
        var (run, outcome) = await FollowAsync(session, connection, result, isWrite);
        if (!isWrite && connection.CanWrite && outcome == QueryOutcome.Failed && session.NeedsWriting(run.Error!) && !_stop)
        {
            // It looked like a read. The server refused it, so nothing was done.
            var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
            if (!await _host.Dialogs.ConfirmSqlAsync(T.HiddenWrite(connection.Name), result.Sql, T.Run, isProduction || statement.Info.IsBroad)) return false;
            result.Store?.Dispose();
            result.Store = null;
            (run, outcome) = await FollowAsync(session, connection, result, write: isWrite = true);
        }
        if (isWrite && statement.Info.LeavesState | statement.Info.IsBroad | statement.Info.Commits) connection.Catalog?.Forget();
        if (outcome == QueryOutcome.Complete && !isWrite) await FindTableAsync(session, connection, result);
        return outcome == QueryOutcome.Complete && session.Transaction is TransactionState.None or TransactionState.Open;
    }

    private async Task<(QueryRun Run, QueryOutcome Outcome)> FollowAsync(SqlSession session, Connection connection, QueryResult result, bool write)
    {
        var started = DateTimeOffset.Now;
        var run = _run = session.Start(result.Sql, write);
        if (_stop) run.Cancel();
        ShowProgress();
        result.Store = await run.Store;
        var outcome = await run.Completion;
        _run = null;
        var rows = result.Store?.RowCount ?? 0;
        result.HasProblem = outcome != QueryOutcome.Complete;
        result.Message = Status = write
            ? T.WriteOutcome(outcome, run, result.Store?.RowCount, session.Transaction, run.Error == null ? "" : Errors.Describe(run.Error))
            : T.Outcome(outcome, T.Rows(rows, run.Elapsed), run.Error == null ? "" : Errors.Describe(run.Error));
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, result.Sql, started, run.Elapsed, run.Affected ?? rows, outcome.ToString()), session.Dialect.Syntax);
        ShowTransaction();
        return (run, outcome);
    }

    // Transactions

    private CancellationTokenSource? _waiting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransactionOpen), nameof(IsTransactionLost))]
    public partial TransactionState Transaction { get; private set; }

    public bool IsTransactionOpen => Transaction == TransactionState.Open;
    public bool IsTransactionLost => Transaction is TransactionState.Lost or TransactionState.Ended;

    private void ShowTransaction() => Transaction = _session?.Transaction ?? TransactionState.None;

    private async Task<bool> ControlAsync(SqlSession session, Connection connection, StatementKind kind, QueryResult? result)
    {
        var (started, clock) = (DateTimeOffset.Now, System.Diagnostics.Stopwatch.StartNew());
        var cancel = _waiting?.Token ?? CancellationToken.None;
        string message;
        var outcome = QueryOutcome.Complete;
        try
        {
            switch (kind)
            {
                case StatementKind.Begin:
                    await session.BeginAsync(cancel);
                    message = T.TransactionStarted;
                    break;
                case StatementKind.Commit when session.Transaction == TransactionState.None:
                    message = T.NoTransaction;
                    break;
                case StatementKind.Commit:
                    await session.CommitAsync(cancel);
                    message = T.TransactionSaved;
                    break;
                default:
                    var state = session.Transaction;
                    message = !await session.RollbackAsync(cancel) ? T.NotAllUndone : state == TransactionState.Open ? T.TransactionUndone : T.NoTransaction;
                    break;
            }
        }
        catch (Exception error)
        {
            outcome = error is OutcomeUnknownException ? QueryOutcome.Unknown : QueryOutcome.Failed;
            message = error is OutcomeUnknownException ? T.CommitUnknown(Errors.Describe(error)) : Errors.Describe(error);
        }
        Status = message;
        if (result != null) (result.Message, result.HasProblem) = (message, outcome != QueryOutcome.Complete);
        ShowTransaction();
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, kind.ToString().ToUpperInvariant(), started, clock.Elapsed, 0, outcome.ToString()), session.Dialect.Syntax);
        return outcome == QueryOutcome.Complete;
    }

    [RelayCommand]
    private Task BeginAsync() => ControlAsync(StatementKind.Begin);

    [RelayCommand]
    private Task CommitAsync() => ControlAsync(StatementKind.Commit);

    /// <summary>Also to go on after a transaction that was lost.</summary>
    [RelayCommand]
    private Task RollbackAsync() => ControlAsync(StatementKind.Rollback);

    private Task ControlAsync(StatementKind kind) => BusyAsync(async () =>
    {
        if (Connection is not { CanWrite: true } connection) return;
        if (!connection.IsConnected && !await _host.ConnectAsync(connection)) return;
        await ControlAsync(await SessionAsync(connection), connection, kind, null);
    });

    // Edits

    public int EditCount => Results.Sum(result => result.Edits?.Count ?? 0);
    public bool HasEdits => EditCount > 0;

    private async Task FindTableAsync(SqlSession session, Connection connection, QueryResult result)
    {
        if (!connection.CanWrite || result.Store is not { } store || connection.Catalog is not { } catalog) return;
        try
        {
            var (table, reason) = await EditableTable.FindAsync(result.Sql, session.Dialect, name => session.FindSchemaAsync(name), store.Columns, catalog.TableAsync);
            if (table == null) result.EditProblem = T.NotEditable(reason);
            else result.Edits = new RowEdits(table, store);
        }
        catch (Exception error)
        {
            // The rows are right. Only that they cannot be edited.
            result.EditProblem = Errors.Describe(error);
        }
    }

    /// <summary>Shows what is going to run, saves all the edits of the selected result or none, and reads the rows again.</summary>
    public Task SaveEditsAsync() => BusyAsync(async () =>
    {
        if (Selected is not { Edits: { Count: > 0 } edits } result || Connection is not { } connection || _session is not { } session) return;
        var changes = edits.ToEdits();
        var sql = Join(changes.Select(change => change.Edit.Sql));
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (!await _host.Dialogs.ConfirmSqlAsync(T.ConfirmEdits(changes.Count, connection.Name, isProduction), sql, T.SaveChanges, isProduction)) return;
        var (started, clock) = (DateTimeOffset.Now, System.Diagnostics.Stopwatch.StartNew());
        var outcome = QueryOutcome.Complete;
        string message;
        Status = T.SavingEdits;
        try
        {
            var kept = await session.ApplyAsync([.. changes.Select(change => change.Edit)], _waiting!.Token);
            message = session.Transaction == TransactionState.Open ? T.EditsInTransaction(changes.Count) : T.EditsSaved(changes.Count);
            if (kept.Count > 0) message += $"\n{T.KeptInAnotherWay(kept)}";
        }
        catch (EditConflictException conflict)
        {
            outcome = QueryOutcome.Failed;
            message = T.Conflict(conflict.Reason, changes[conflict.Index].Row + 1, conflict.Detail);
        }
        catch (OperationCanceledException)
        {
            outcome = QueryOutcome.Canceled;
            message = T.EditsCanceled;
        }
        catch (OutcomeUnknownException error)
        {
            outcome = QueryOutcome.Unknown;
            message = T.CommitUnknown(Errors.Describe(error));
        }
        catch (NotUndoneException error)
        {
            outcome = QueryOutcome.Failed;
            message = T.EditsNotUndone(Errors.Describe(error));
        }
        catch (Exception error)
        {
            outcome = QueryOutcome.Failed;
            message = T.EditsFailed(Errors.Describe(error));
        }
        ShowTransaction();
        var hidden = Join(changes.Select(change => SqlSecrets.HideValues(change.Edit.Sql, session.Dialect.Syntax)));
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, hidden, started, clock.Elapsed, outcome == QueryOutcome.Complete ? changes.Count : 0, outcome.ToString()), session.Dialect.Syntax);
        // If it is not known, a second attempt could insert twice. The rows of the server say what happened.
        if (outcome is QueryOutcome.Complete or QueryOutcome.Unknown) await ReadAgainAsync(session, connection, result);
        result.Message = Status = message;
    });

    private async Task ReadAgainAsync(SqlSession session, Connection connection, QueryResult result)
    {
        result.Edits = null;
        try
        {
            var run = _run = session.Start(result.Sql);
            var store = await run.Store;
            var outcome = await run.Completion;
            var old = result.Store;
            result.Store = store;
            old?.Dispose();
            result.HasProblem = outcome != QueryOutcome.Complete;
            if (outcome == QueryOutcome.Complete) await FindTableAsync(session, connection, result);
        }
        catch (Exception error)
        {
            result.EditProblem = Errors.Describe(error);
        }
        finally
        {
            _run = null;
        }
    }

    public void DiscardEdits() => Selected?.Edits?.Clear();

    /// <summary>What would be lost by closing the connection of this tab, or null.</summary>
    public string? UnsavedWork() =>
        IsTransactionOpen ? T.OpenTransactionQuestion(Title) : IsRunning ? T.RunningQuestion(Title) : HasEdits ? T.DiscardEditsQuestion(EditCount) : null;

    /// <summary>Has to be called now and then while it runs.</summary>
    public void ShowProgress()
    {
        if (_progress is { } progress)
        {
            Status = IsStopping ? T.StoppingFile : progress();
            return;
        }
        if (_run is not { } run || Results.Count == 0) return;
        var rows = Results[^1].Store?.RowCount ?? 0;
        Results[^1].Message = Status = IsStopping ? T.Canceling(rows, run.Elapsed) : T.Running(rows, run.Elapsed);
    }

    private bool CanCancel => IsRunning && !IsStopping;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        _stop = IsStopping = true;
        ShowProgress();
        _run?.Cancel();
        _waiting?.Cancel();
    }

    partial void OnSelectedChanged(QueryResult? value)
    {
        if (value is { Message.Length: > 0 }) Status = value.Message;
    }

    private void Clear()
    {
        Selected = null;
        foreach (var result in Results) result.Dispose();
        Results.Clear();
        HasSeveralResults = false;
    }

    /// <summary>Uses another connection or schema, if what is not saved can be lost.</summary>
    public async Task MoveAsync(Connection? connection, string schema)
    {
        if (IsRunning || (UnsavedWork() is { } work && !await _host.Dialogs.ConfirmAsync(work, T.GoOn)))
        {
            // The boxes show again what it was.
            OnPropertyChanged(nameof(Connection));
            return;
        }
        Connection = connection;
        Schema = schema;
    }

    /// <summary>The next query opens another one.</summary>
    public async Task CloseSessionAsync()
    {
        // Also while it is opening, so nothing runs later.
        if (IsRunning) Cancel();
        // They are of the rows that this session read.
        foreach (var result in Results)
        {
            if (result.Edits == null) continue;
            result.Edits = null;
            result.EditProblem = T.RunAgainToEdit;
        }
        if (_session is not { } session) return;
        _session = null;
        await Task.Run(async () => await session.DisposeAsync());
        ShowTransaction();
    }

    public async Task CloseAsync()
    {
        await CloseSessionAsync();
        Clear();
    }
}

/// <summary>What a tab needs from the window.</summary>
public interface ITabHost
{
    IDialogs Dialogs { get; }
    Task<bool> ConnectAsync(Connection connection);
    void Ran(HistoryEntry entry, SqlSyntax syntax);
}
