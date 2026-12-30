using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Editor;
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
        IsRunning = true;
        _stop = false;
        try
        {
            var statements = await find();
            // All of them are looked at before running the first one.
            if (statements.Count == 0) throw new QueryRefusedException(new Refusal(RefusalReason.Empty));
            foreach (var sql in statements)
            {
                if (Document.Dialect.RefuseToRead(sql) is { } refusal) throw new QueryRefusedException(refusal);
            }
            if (!connection.IsConnected && !await _host.ConnectAsync(connection)) return;
            Clear();
            Status = T.Connecting;
            _session ??= await connection.OpenSessionAsync(Schema);
            for (var i = 0; i < statements.Count && !_stop; i++)
            {
                if (!await RunOneAsync(_session, connection, i + 1, statements[i])) break;
            }
        }
        catch (Exception error)
        {
            Status = Errors.Describe(error);
        }
        finally
        {
            _run = null;
            IsRunning = IsStopping = false;
        }
    }

    private async Task<bool> RunOneAsync(SqlSession session, Connection connection, int number, string sql)
    {
        var started = DateTimeOffset.Now;
        var run = _run = session.Start(sql);
        if (_stop) run.Cancel();
        var result = new QueryResult(number, sql);
        if (Results.Count == MaxResults)
        {
            Results[0].Dispose();
            Results.RemoveAt(0);
        }
        Results.Add(result);
        HasSeveralResults = Results.Count > 1;
        Selected = result;
        ShowProgress();
        result.Store = await run.Store;
        var outcome = await run.Completion;
        _run = null;
        var rows = result.Store?.RowCount ?? 0;
        result.HasProblem = outcome != QueryOutcome.Complete;
        result.Message = Status = T.Outcome(outcome, T.Rows(rows, run.Elapsed), run.Error == null ? "" : Errors.Describe(run.Error));
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, sql, started, run.Elapsed, rows, outcome.ToString()), session.Dialect.Syntax);
        return outcome == QueryOutcome.Complete;
    }

    /// <summary>Has to be called now and then while it runs.</summary>
    public void ShowProgress()
    {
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

    /// <summary>The next query opens another one.</summary>
    public async Task CloseSessionAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        if (IsRunning) Cancel();
        await Task.Run(async () => await session.DisposeAsync());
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
    Task<bool> ConnectAsync(Connection connection);
    void Ran(HistoryEntry entry, SqlSyntax syntax);
}
