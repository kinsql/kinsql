using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>A tab with a text, its connection to the server and its results.</summary>
public sealed partial class QueryTab : DocumentTab
{
    private const int MaxResults = 50;
    private static readonly SqlDialect AnyDialect = Providers.All[0].Dialect;

    private readonly ITabHost _host;
    private SqlSession? _session;
    // The one that read the results.
    private SqlSession? _read;
    private QueryRun? _run;
    private bool _stop;
    private Connection? _used;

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

    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial QueryResult? Selected { get; set; }
    [ObservableProperty] public partial bool HasSeveralResults { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowsRun), nameof(ShowsAnalyze))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsStopping { get; private set; }

    public bool IsIdle => !IsRunning;

    public override IconKind Icon => IconKind.CodeXml;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            // It is also said when nothing changed, so that the boxes show it again.
            case nameof(Connection) when _used == Connection: return;
            case nameof(Connection):
                _used = Connection;
                Document.Dialect = Connection?.Provider.Dialect ?? AnyDialect;
                Schema = "";
                (Plan, PlanProblem, IsPlan, CanMeasure) = (null, "", false, true);
                _ = CloseSessionAsync();
                break;
            case nameof(Schema): _ = CloseSessionAsync(); break;
            case nameof(Title): break;
            default: return;
        }
        Changed();
    }

    public void MarkUnsaved() => Changed();

    private void Changed() => Unsaved = DateTime.UtcNow;

    public Draft ToDraft()
    {
        Unsaved = null;
        return new(Id, Connection?.Profile.Id ?? "", Schema, Title, "", Caret);
    }

    /// <summary>Runs the statement where the caret is, or what is selected.</summary>
    /// <param name="start">Where the selection starts.</param>
    public Task RunAsync(int caret, string selection, int start = -1) => RunAsync(async () =>
    {
        if (selection.Trim().Length > 0) return [.. SqlScript.Split(selection, Document.Dialect.Syntax).Select(statement => (statement.In(selection), start < 0 ? -1 : start + statement.Start))];
        var statements = await Document.StatementsAsync();
        return SqlScript.At(statements, caret) is { } one ? [(Document.Text.GetText(one.Start, one.Length), one.Start)] : [];
    });

    public Task RunAllAsync() => RunAsync(async () =>
    {
        var statements = await Document.StatementsAsync();
        var written = Document.Text.CreateSnapshot();
        return await Task.Run(() =>
        {
            var text = written.Text;
            return statements.Select(statement => (statement.In(text), statement.Start)).ToList();
        });
    });

    private async Task RunAsync(Func<Task<List<(string Sql, int Start)>>> find)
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
            var statements = await LookAsync(texts, await FindParametersAsync(texts.ConvertAll(text => text.Sql)), connection);
            if (HasEdits && !await _host.Dialogs.ConfirmAsync(T.DiscardEditsQuestion(EditCount), T.DiscardEdits)) return;
            // The values go first, because what is confirmed after them shows them.
            if (await AskValuesAsync(statements.ConvertAll(statement => (statement.Sql, statement.Marks)), connection, T.Run) is not { } values) return;
            statements = [.. statements.Select((statement, i) => statement with { Values = values[i] })];
            var answer = await ConfirmWritesAsync(statements, connection);
            if (answer == WriteAnswer.No) return;
            _waiting!.Token.ThrowIfCancellationRequested();
            // Nothing is saved until the user has seen what it did.
            var begins = answer == WriteAnswer.InTransaction || (!_host.SavesEachStatement && NeedsTransaction(statements));
            if (UnguardedReads(statements, connection, begins) is { Count: > 0 } reads)
            {
                if (!await ConfirmReadsAsync(reads, connection)) return;
                statements = [.. statements.Select(statement => statement with { IsAccepted = reads.Exists(read => ReferenceEquals(read, statement)) })];
            }
            IsPlan = false;
            if (!connection.IsConnected && !await _host.ConnectAsync(connection)) return;
            Clear();
            Status = T.Connecting;
            var session = _read = await SessionAsync(connection);
            if (begins && !await ControlAsync(session, connection, StatementKind.Begin, null)) return;
            for (var i = 0; i < statements.Count && !_stop; i++)
            {
                if (!await RunOneAsync(session, connection, i + 1, statements[i])) break;
            }
        });
    }

    /// <summary>If the user does not want each statement to be saved by itself. The ones that the server saves at once cannot wait.</summary>
    private bool NeedsTransaction(List<Ready> statements) =>
        Transaction == TransactionState.None && statements.Any(statement => statement.Info is { Kind: StatementKind.Write })
        && statements.All(statement => statement.Info is { Kind: StatementKind.Read or StatementKind.Write, Commits: false });

    private async Task BusyAsync(Func<Task> work)
    {
        // What was still being prepared when the tab was closed does not start.
        if (IsRunning || _isClosed) return;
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
        var opening = OpenAsync();
        _opening = opening;
        try
        {
            return _session = await opening;
        }
        finally
        {
            _opening = null;
        }

        async Task<SqlSession> OpenAsync()
        {
            var session = await connection.OpenSessionAsync(Schema, stop);
            if (!_stop) return session;
            // The tab was closed, or its connection was changed, while it was opening. It must not run anything.
            await Task.Run(async () => await session.DisposeAsync());
            throw new OperationCanceledException(stop);
        }
    }

    private Task? _opening;
    private bool _isClosed;

    /// <param name="IsAccepted">The user knows that the server cannot refuse what it changes.</param>
    private sealed record Ready(string Sql, int Start, StatementInfo Info, IReadOnlyList<ParameterMark> Marks, bool IsAccepted = false)
    {
        /// <summary>The ones of its parameters, or null if it has none.</summary>
        public IReadOnlyList<ParameterValue>? Values { get; init; }

        /// <summary>To look at what it does. See <see cref="SqlParameters.Mask"/>.</summary>
        public string Masked => SqlParameters.Mask(Sql, Marks);
    }

    /// <summary>What each statement does.</summary>
    /// <exception cref="QueryRefusedException">One of them cannot run. None did.</exception>
    private async Task<List<Ready>> LookAsync(List<(string Sql, int Start)> texts, IReadOnlyList<ParameterMark>[] marks, Connection connection)
    {
        const int Long = 100_000;
        var (dialect, canWrite, isOpen) = (Document.Dialect, connection.CanWrite, Transaction == TransactionState.Open);
        if (texts.Sum(text => (long)text.Sql.Length) < Long) return Look(texts, marks, dialect, canWrite, isOpen);
        // The window would wait for it.
        var ready = await Task.Run(() => Look(texts, marks, dialect, canWrite, isOpen));
        _waiting!.Token.ThrowIfCancellationRequested();
        // What was looked at is only true for the mode that it had.
        if (connection.CanWrite != canWrite) throw new OperationCanceledException();
        return ready;
    }

    private static List<Ready> Look(List<(string Sql, int Start)> texts, IReadOnlyList<ParameterMark>[] marks, SqlDialect dialect, bool canWrite, bool isOpen)
    {
        if (texts.Count == 0) throw new QueryRefusedException(new Refusal(RefusalReason.Empty));
        var ready = new List<Ready>();
        for (var i = 0; i < texts.Count; i++)
        {
            var (sql, start) = texts[i];
            var masked = SqlParameters.Mask(sql, marks[i]);
            var info = canWrite ? dialect.Classify(masked) : new(StatementKind.Read) { Refusal = dialect.RefuseToRead(masked) };
            if (info.Refusal is { } refusal) throw new QueryRefusedException(refusal);
            if (info.Commits && isOpen) throw new QueryRefusedException(new(RefusalReason.CommitsTransaction));
            if (info.Kind == StatementKind.Begin && isOpen) throw new QueryRefusedException(new(RefusalReason.TransactionControl, "BEGIN"));
            isOpen = info.Kind switch { StatementKind.Begin => true, StatementKind.Commit or StatementKind.Rollback => false, _ => isOpen };
            ready.Add(new(sql, start, info, marks[i]));
        }
        return ready;
    }

    /// <summary>In production every change is confirmed. In the other ones, only what changes a whole table.</summary>
    private async Task<WriteAnswer> ConfirmWritesAsync(List<Ready> statements, Connection connection)
    {
        var writes = statements.Where(statement => statement.Info.Kind == StatementKind.Write).ToList();
        var isBroad = writes.Any(statement => statement.Info.IsBroad);
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (writes.Count == 0 || !(connection.ConfirmsWrites || (isBroad && _host.Warns))) return WriteAnswer.Yes;
        if (writes is [{ Info.IsBroad: true } only] && WholeTable(only.Masked) is { } whole)
        {
            // If the server saves it at once, a transaction would only give a false calm.
            var canUndo = Transaction == TransactionState.None && !only.Info.Commits;
            var target = whole.Table;
            return await _host.Dialogs.ConfirmWholeTableAsync(whole.Word, target.Name, ParameterTexts.WithValues(only.Sql, only.Values ?? []), connection, canUndo, () => EstimateAsync(connection, target));
        }
        var shown = connection.ConfirmsWrites ? writes : [.. writes.Where(statement => statement.Info.IsBroad)];
        return await _host.Dialogs.ConfirmSqlAsync(T.ConfirmWrites(writes.Count, connection.Name, isProduction, isBroad), ToConfirm(shown), T.Run, isDanger: true) ? WriteAnswer.Yes : WriteAnswer.No;
    }

    /// <summary>
    /// What looks like a read and has to be confirmed, because it will run where the server cannot refuse what it changes.
    /// There are no exceptions for a text that looks harmless: the name of a table can be the one of a view that calls a
    /// function, and a function can have the name of one of the server.
    /// </summary>
    /// <param name="begins">A transaction starts before all of them.</param>
    private List<Ready> UnguardedReads(List<Ready> statements, Connection connection, bool begins)
    {
        var reads = new List<Ready>();
        if (!connection.ConfirmsWrites || connection.Provider.Dialect.GuardsReadsInTransactions) return reads;
        var isOpen = begins || Transaction == TransactionState.Open;
        foreach (var statement in statements)
        {
            if (isOpen && statement.Info.Kind == StatementKind.Read) reads.Add(statement);
            isOpen = statement.Info.Kind switch { StatementKind.Begin => true, StatementKind.Commit or StatementKind.Rollback => false, _ => isOpen };
        }
        return reads;
    }

    /// <exception cref="OperationCanceledException">The tab or its connection was closed in the meantime.</exception>
    private async Task<bool> ConfirmReadsAsync(IReadOnlyList<Ready> reads, Connection connection)
    {
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        var accepts = await _host.Dialogs.ConfirmSqlAsync(T.ConfirmReads(reads.Count, connection.Name, connection.Address, isProduction), ToConfirm(reads), T.Run, isDanger: true);
        _waiting!.Token.ThrowIfCancellationRequested();
        return accepts;
    }

    /// <summary>
    /// Asks before a read that the server cannot guard, if the connection confirms its changes. Who calls it looks before at
    /// whether it is guarded, so the session refuses it if that is not true any more when it starts.
    /// </summary>
    private async Task<bool> MayReadAsync(SqlSession session, Connection connection, string sql, IReadOnlyList<ParameterValue>? values) =>
        session.GuardsReads || !connection.ConfirmsWrites || await ConfirmReadsAsync([new(sql, -1, new(StatementKind.Read), []) { Values = values }], connection);

    /// <summary>The table that an UPDATE or a DELETE without a condition changes. The other ones have their own words.</summary>
    private (string Word, TableReference Table)? WholeTable(string sql)
    {
        var word = sql.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0].ToUpperInvariant();
        if (word is not ("UPDATE" or "DELETE")) return null;
        return SqlContext.Read(sql, 0, Document.Dialect.Syntax).Tables is [var table] ? (word, table) : null;
    }

    private async Task<long?> EstimateAsync(Connection connection, TableReference table)
    {
        try
        {
            if (connection.Catalog is not { } catalog) return null;
            return await catalog.EstimateRowsAsync(table.Schema.Length > 0 ? table.Schema : Schema.Length > 0 ? Schema : catalog.DefaultSchema, table.Name);
        }
        catch (Exception)
        {
            // It only helps to decide.
            return null;
        }
    }


    private static string Join(IEnumerable<string> statements)
    {
        const int Most = 100_000;
        var text = string.Join(";\n\n", statements) + ";";
        return text.Length > Most ? $"{text[..Most]}\n…" : text;
    }

    private async Task<bool> RunOneAsync(SqlSession session, Connection connection, int number, Ready statement)
    {
        // A procedure before it can have left a transaction open, and that was not known when it was asked.
        var mayChange = statement.IsAccepted || !session.GuardsReads;
        if (statement is { Info.Kind: StatementKind.Read, IsAccepted: false } && !await MayReadAsync(session, connection, statement.Sql, statement.Values)) return false;
        var result = new QueryResult(number, statement.Sql, statement.Start, statement.Values) { IsWrite = statement.Info.Kind == StatementKind.Write };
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
        var (run, outcome) = await FollowAsync(session, connection, result, isWrite, mayChange);
        if (!isWrite && connection.CanWrite && outcome == QueryOutcome.Failed && session.NeedsWriting(run.Error!) && !_stop)
        {
            // It looked like a read. The server refused it, so nothing was done.
            var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
            if (!await _host.Dialogs.ConfirmSqlAsync(T.HiddenWrite(connection.Name), ToConfirm([statement]), T.Run, isProduction || statement.Info.IsBroad)) return false;
            result.Store?.Dispose();
            result.Store = null;
            (run, outcome) = await FollowAsync(session, connection, result, write: isWrite = true, mayChange);
        }
        if (isWrite && statement.Info.LeavesState | statement.Info.IsBroad | statement.Info.Commits) connection.Catalog?.Forget();
        if (outcome == QueryOutcome.Complete && !isWrite) await FindTableAsync(session, connection, result);
        return outcome == QueryOutcome.Complete && session.Transaction is TransactionState.None or TransactionState.Open;
    }

    private async Task<(QueryRun Run, QueryOutcome Outcome)> FollowAsync(SqlSession session, Connection connection, QueryResult result, bool write, bool mayChange)
    {
        var started = DateTimeOffset.Now;
        var run = _run = session.Start(result.Sql, write, mayChange: mayChange, values: result.Values);
        if (_stop) run.Cancel();
        using var limit = _host.Limit is { } most ? new Timer(_ => run.Cancel(), null, most, Timeout.InfiniteTimeSpan) : null;
        ShowProgress();
        result.Store = await run.Store;
        TimeSpan? first = result.Store == null ? null : run.Elapsed;
        var outcome = await run.Completion;
        _run = null;
        var rows = result.Store?.RowCount ?? 0;
        (result.IsWrite, result.Elapsed) = (write, run.Elapsed);
        result.Failure = run.Error is { } error && session.Explain(error) is { } explained ? await ExplainAsync(explained, connection, result) : null;
        var problem = run.Error == null ? "" : ParameterTexts.Hide(Errors.Describe(run.Error), result.Values);
        // The other sessions of the connection go through the same network.
        if (session.IsLost && outcome is QueryOutcome.Failed or QueryOutcome.Unknown) _host.Lost(connection);
        else if (outcome == QueryOutcome.Complete) connection.IsLost = false;
        result.HasProblem = outcome != QueryOutcome.Complete;
        result.Message = Status = write
            ? T.WriteOutcome(outcome, run, result.Store?.RowCount, session.Transaction, problem)
            : outcome == QueryOutcome.Complete && !run.IsTruncated ? T.QueryDone(run.Elapsed) : T.Outcome(outcome, T.Rows(rows, run.Elapsed), problem);
        if (outcome == QueryOutcome.Canceled && !_stop && _host.Limit is { } reached && run.Elapsed >= reached) result.Message = Status = T.LimitReached(reached);
        result.Outcome = outcome;
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, result.Sql, started, run.Elapsed, run.Affected ?? rows, outcome.ToString()) { User = connection.Profile.User, FirstRow = first }, session.Dialect.Syntax);
        ShowTransaction();
        return (run, outcome);
    }

    /// <summary>Looks for the name that the user may have wanted to write.</summary>
    private async Task<Failure> ExplainAsync(ServerError error, Connection connection, QueryResult result)
    {
        var sql = result.Masked(Document.Dialect);
        var place = error.Find(result.Sql, Document.Dialect.Syntax);
        string Hide(string text) => ParameterTexts.Hide(text, result.Values);
        error = error with { Message = Hide(error.Message), Hint = Hide(error.Hint), Name = Hide(error.Name), Near = Hide(error.Near) };
        if (error.Kind is not (ErrorKind.MissingColumn or ErrorKind.MissingTable) || place is not { } at || connection.Catalog is not { } catalog) return new(error, place);
        try
        {
            var name = error.Name[(error.Name.LastIndexOf('.') + 1)..];
            var usual = Schema.Length > 0 ? Schema : catalog.DefaultSchema;
            var tables = SqlContext.Read(sql, 0, Document.Dialect.Syntax).Tables;
            if (error.Kind == ErrorKind.MissingTable)
            {
                var schema = tables.FirstOrDefault(table => table.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Schema is { Length: > 0 } written ? written : usual;
                return ServerError.Closest(name, (await catalog.ObjectsAsync(schema)).Select(o => o.Name)) is { } like ? new(error, place, Document.Dialect.Write(like)) : new(error, place);
            }
            foreach (var table in tables)
            {
                var schema = table.Schema.Length > 0 ? table.Schema : usual;
                var columns = (await catalog.TableAsync(schema, table.Name)).Columns;
                if (ServerError.Closest(name, columns.Select(column => column.Name)) is { } like) return new(error, place, Document.Dialect.Write(like), table.Name);
            }
        }
        catch (Exception)
        {
            // What the server said is enough.
        }
        return new(error, place);
    }

    /// <summary>The number of the session of this tab in the server, or zero.</summary>
    public int ProcessId => _session?.ProcessId ?? 0;
    public TimeSpan RunningFor => _run?.Elapsed ?? TimeSpan.Zero;
    /// <summary>It runs a query, and not something with a file.</summary>
    public bool IsQuerying => _run != null;

    // Transactions

    private CancellationTokenSource? _waiting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransactionOpen), nameof(IsTransactionLost), nameof(TransactionNote))]
    public partial TransactionState Transaction { get; private set; }

    public bool IsTransactionOpen => Transaction == TransactionState.Open;
    /// <summary>MySQL cannot refuse what a function does when the transaction can write.</summary>
    public string TransactionNote => Connection is { Provider.Dialect.GuardsReadsInTransactions: false } connection
        ? $"{T.TransactionOpenText} {(connection.ConfirmsWrites ? T.ReadsAskInTransaction : T.HiddenWritesInTransaction)}" : T.TransactionOpenText;

    /// <summary>The connection asks for more or less than before.</summary>
    internal void ShowTransactionNote() => OnPropertyChanged(nameof(TransactionNote));

    public bool IsTransactionLost => Transaction is TransactionState.Lost or TransactionState.Ended;

    private void ShowTransaction()
    {
        Transaction = _session?.Transaction ?? TransactionState.None;
        ShowDirty();
    }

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
        if (result != null) (result.Message, result.HasProblem, result.IsWrite, result.Outcome) = (message, outcome != QueryOutcome.Complete, true, outcome);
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

    private void ShowDirty() => IsDirty = HasEdits || IsTransactionOpen;

    private async Task FindTableAsync(SqlSession session, Connection connection, QueryResult result)
    {
        if (connection.CanWrite && result.Store is { } store && connection.Catalog is { } catalog) (await LookForTableAsync(session, catalog, result, store))();
    }

    /// <summary>Finds which table the rows are of.</summary>
    /// <returns>What lets them be edited, or says why they cannot.</returns>
    private async Task<Action> LookForTableAsync(SqlSession session, Catalog catalog, QueryResult result, Core.Results.ResultStore store)
    {
        try
        {
            var (table, reason) = await EditableTable.FindAsync(result.Masked(session.Dialect), session.Dialect, name => session.FindSchemaAsync(name), store.Columns, catalog.TableAsync);
            if (table == null) return () => result.EditProblem = T.NotEditable(reason);
            return () =>
            {
                // They may be other rows by then.
                if (result.Store != store) return;
                result.EditProblem = "";
                result.Edits = new RowEdits(table, store);
                result.Edits.Changed += ShowDirty;
            };
        }
        catch (Exception error)
        {
            // The rows are right. Only that they cannot be edited.
            return () => result.EditProblem = Errors.Describe(error);
        }
    }

    /// <summary>
    /// Has to be called before the connection allows changes: the session that read the rows knows of which table they are, and
    /// it is closed then. An edit compares the values that were seen, so it does not matter how old they are.
    /// </summary>
    /// <returns>What has to be done when the changes are allowed.</returns>
    public async Task<Action> PrepareEditsAsync()
    {
        var found = new List<Action>();
        await BusyAsync(async () =>
        {
            foreach (var result in Results.ToList())
            {
                if (result is not { Outcome: QueryOutcome.Complete, IsWrite: false, Store: { } store }) continue;
                if (_session is { IsLost: false } session && session == _read && Connection?.Catalog is { } catalog) found.Add(await LookForTableAsync(session, catalog, result, store));
                else found.Add(() => result.EditProblem = T.RunAgainToEdit);
            }
        });
        return () => found.ForEach(act => act());
    }

    /// <summary>Shows what is going to run, saves all the edits of the selected result or none, and reads the rows again.</summary>
    public Task SaveEditsAsync() => BusyAsync(async () =>
    {
        if (Selected is not { Edits: { Count: > 0 } edits } result || Connection is not { CanWrite: true, IsConnected: true } connection) return;
        // The rows may have been read before the changes were allowed, by a session that is closed.
        var session = await SessionAsync(connection);
        var changes = edits.ToEdits();
        var sql = Join(changes.Select(change => change.Edit.Sql));
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        var isInside = session.Transaction == TransactionState.Open;
        var review = new ReviewRequest(T.ReviewCount(changes.Count), isInside ? sql : $"BEGIN;\n\n{sql}\n\nCOMMIT;", T.ApplyChanges(changes.Count), session.Dialect)
        {
            Subtitle = isInside ? T.AppliedInTransaction : T.AppliedTogether,
            Production = isProduction ? connection.Name : "",
            Note = (T.OthersChanges, T.OthersChangesText),
        };
        var answer = await _host.Dialogs.ReviewAsync(review);
        if (answer == ReviewAnswer.Open) _host.OpenInEditor(connection, Schema, review.Sql);
        if (answer != ReviewAnswer.Yes) return;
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
        Status = message;
        // If it is not known, a second attempt could insert twice. The rows of the server say what happened.
        if (outcome is QueryOutcome.Complete or QueryOutcome.Unknown) await ReadAgainAsync(session, connection, result);
        result.Message = Status = message;
    });

    private async Task ReadAgainAsync(SqlSession session, Connection connection, QueryResult result)
    {
        result.Edits = null;
        _read = session;
        try
        {
            var mayChange = !session.GuardsReads;
            if (!await MayReadAsync(session, connection, result.Sql, result.Values))
            {
                result.EditProblem = T.NotReadAgain;
                return;
            }
            var run = _run = session.Start(result.Sql, mayChange: mayChange, values: result.Values);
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
            result.EditProblem = ParameterTexts.Hide(Errors.Describe(error), result.Values);
        }
        finally
        {
            _run = null;
        }
    }

    public void DiscardEdits() => Selected?.Edits?.Clear();

    /// <summary>What would be lost by closing the connection of this tab, or null.</summary>
    public override string? UnsavedWork() =>
        IsTransactionOpen ? T.OpenTransactionQuestion(Title) : IsRunning ? T.RunningQuestion(Title) : HasEdits ? T.DiscardEditsQuestion(EditCount) : null;

    /// <summary>Has to be called now and then while it runs.</summary>
    public override void ShowProgress()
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
    public override async Task CloseSessionAsync()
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
        // It was told to stop, and then it closes what it opened. How it ended is said by who asked for it.
        if (_opening is { } opening) await opening.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        if (_session is not { } session) return;
        _session = null;
        // Before waiting: what runs from now on goes to another session.
        ShowTransaction();
        await Task.Run(async () => await session.DisposeAsync());
    }

    public override async Task CloseAsync()
    {
        _isClosed = true;
        await CloseSessionAsync();
        Clear();
        _values.Clear();
    }
}

/// <summary>What a tab needs from the window.</summary>
public interface ITabHost
{
    IDialogs Dialogs { get; }
    Task<bool> ConnectAsync(Connection connection);
    void Ran(HistoryEntry entry, SqlSyntax syntax);
    /// <summary>Opens a tab with this text, and does not run it.</summary>
    void OpenInEditor(Connection connection, string schema, string sql);
    /// <summary>The connection does not answer any more.</summary>
    void Lost(Connection connection);
    /// <summary>Whether the user wants to be asked before changing a whole table. In production it is always asked.</summary>
    bool Warns { get; }
    /// <summary>If not, what is written waits in a transaction.</summary>
    bool SavesEachStatement { get; }
    /// <summary>Whether :name is a parameter, and its value is asked. If not, it is sent as it is.</summary>
    bool UsesParameters { get; }
    /// <summary>How long a query can take, or null.</summary>
    TimeSpan? Limit { get; }
}

public enum WriteAnswer { No, Yes, InTransaction }
