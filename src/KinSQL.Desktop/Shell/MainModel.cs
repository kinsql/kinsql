using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

/// <summary>The window: its connections, its tabs and what is remembered of them.</summary>
public sealed partial class MainModel : ViewModel, ITabHost
{
    private const int RowsOfATable = 1000;
    private const int LongText = 1_000_000;

    private readonly LocalData? _data;
    private readonly SecretStore _secrets;
    private readonly HostKeys _hosts;
    // Only for when there is no local data.
    private readonly List<HostKey> _trusted = [];
    private readonly IDialogs _dialogs;
    private readonly DispatcherTimer _progress;
    private readonly DispatcherTimer _saving;
    private readonly SemaphoreSlim _writing = new(1);
    private int _lastNumber;

    /// <param name="data">It is null if the local data cannot be used. Then nothing is remembered.</param>
    public MainModel(LocalData? data, SecretStore secrets, IDialogs dialogs, string problem = "")
    {
        (_data, _secrets, _dialogs, Problem) = (data, secrets, dialogs, problem);
        _hosts = new HostKeys(() => [.. _data?.SshHosts() ?? [], .. _trusted], HostKeys.OpenSshFile);
        foreach (var profile in data?.Profiles() ?? [])
        {
            // It could be of a database that this version does not have.
            if (Providers.Knows(profile.Provider)) Connections.Add(new Connection(profile));
        }
        Explorer = new ExplorerModel(Connections, ConnectAsync);
        foreach (var draft in data?.Drafts() ?? [])
        {
            Tabs.Add(new QueryTab(this, Connections.FirstOrDefault(c => c.Profile.Id == draft.ConnectionId), draft.Text, draft.Id)
            {
                Schema = draft.Schema,
                Title = draft.Title,
                Caret = Math.Clamp(draft.Caret, 0, draft.Text.Length),
            });
        }
        foreach (var tab in Tabs)
        {
            tab.ToDraft();
            _lastNumber = Math.Max(_lastNumber, NumberOf(tab.Title));
        }
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoTabs));
        SelectedTab = Tabs.FirstOrDefault();
        ReadSaved();
        _progress = new(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => { foreach (var tab in Tabs) tab.ShowProgress(); });
        _saving = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => _ = SaveDraftsAsync(all: false));
        _progress.Start();
        _saving.Start();
    }

    public ObservableCollection<Connection> Connections { get; } = [];
    public ObservableCollection<QueryTab> Tabs { get; } = [];
    public ObservableCollection<SavedQuery> SavedQueries { get; } = [];
    public ObservableCollection<HistoryEntry> History { get; } = [];
    public ExplorerModel Explorer { get; }
    public IDialogs Dialogs => _dialogs;
    public string Problem { get; }
    public bool HasProblem => Problem.Length > 0;
    public bool HasNoTabs => Tabs.Count == 0;

    [ObservableProperty] public partial QueryTab? SelectedTab { get; set; }
    [ObservableProperty] public partial string HistorySearch { get; set; } = "";

    // Connections

    [RelayCommand]
    private async Task NewConnectionAsync()
    {
        if (await _dialogs.EditProfileAsync(null) is not { } profile) return;
        await WriteAsync(data => data.Save(profile));
        var connection = new Connection(profile);
        Connections.Insert(Connections.Count(c => string.Compare(c.Name, profile.Name, StringComparison.OrdinalIgnoreCase) < 0), connection);
        if (Explorer.Rows.FirstOrDefault(row => row.Connection == connection) is { } row) await Explorer.ExpandAsync(row);
    }

    /// <summary>What would be lost by closing everything, or null.</summary>
    public string? UnsavedWork() => Tabs.Select(tab => tab.UnsavedWork()).FirstOrDefault(work => work != null);

    private async Task<bool> CanLoseWorkAsync(IEnumerable<QueryTab> tabs, string action)
    {
        foreach (var tab in tabs)
        {
            if (tab.UnsavedWork() is { } work && !await _dialogs.ConfirmAsync(work, action)) return false;
        }
        return true;
    }

    private IEnumerable<QueryTab> TabsOf(Connection connection) => Tabs.Where(tab => tab.Connection == connection).ToList();

    /// <summary>Lets the tabs of a connection change data, or not any more.</summary>
    public async Task AllowWritingAsync(Connection connection, bool allow)
    {
        if (connection.CanWrite == allow) return;
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (allow && isProduction && !await _dialogs.ConfirmAsync(T.AllowWritingQuestion(connection.Name), T.AllowWriting)) return;
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn)) return;
        // The sessions that are open were made for the other mode.
        await Task.WhenAll(TabsOf(connection).Select(tab => tab.CloseSessionAsync()));
        if (connection.Profile.Environment == DatabaseEnvironment.Development)
        {
            connection.Profile = connection.Profile with { Options = connection.Profile.Options with { CanWrite = allow } };
            await WriteAsync(data => data.Save(connection.Profile));
        }
        connection.CanWrite = allow;
    }

    public async Task EditConnectionAsync(Connection connection)
    {
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn)) return;
        if (await _dialogs.EditProfileAsync(connection.Profile) is not { } profile || profile == connection.Profile) return;
        await DisconnectAsync(connection);
        // They could be of another server.
        await Task.Run(() => DeleteSecrets(connection));
        connection.Profile = profile;
        await WriteAsync(data => data.Save(profile));
        foreach (var tab in Tabs.Where(tab => tab.Connection == connection)) tab.Document.Dialect = connection.Provider.Dialect;
    }

    public async Task DeleteConnectionAsync(Connection connection)
    {
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn) || !await _dialogs.ConfirmAsync(T.DeleteConnection(connection.Name), T.Delete)) return;
        await DisconnectAsync(connection);
        foreach (var tab in Tabs.Where(tab => tab.Connection == connection)) tab.Connection = null;
        Connections.Remove(connection);
        await WriteAsync(data => data.DeleteProfile(connection.Profile.Id));
        await Task.Run(() => DeleteSecrets(connection));
    }

    public async Task<bool> ConnectAsync(Connection connection)
    {
        if (connection.IsConnected) return true;
        if (connection.State == ConnectionState.Connecting) return false;
        var needed = await Task.Run(connection.NeededSecrets);
        if (needed.Count == 0)
        {
            await connection.ConnectAsync(new Dictionary<string, string>(), _hosts);
            return true;
        }
        var known = await Task.Run(() => needed.Select(secret => (secret.Name, Value: _secrets.Read(NameOf(connection, secret.Name))))
            .Where(secret => secret.Value != null).ToDictionary(secret => secret.Name, secret => secret.Value!));
        var problem = "";
        if (known.Count == needed.Count)
        {
            problem = await TryAsync(known, true, CancellationToken.None);
            if (problem == null) return true;
        }
        return await _dialogs.AskSecretsAsync(T.ConnectTo(connection.Name), needed, known, _secrets.IsAvailable, problem, TryAsync);

        async Task<string?> TryAsync(IReadOnlyDictionary<string, string> secrets, bool save, CancellationToken cancel)
        {
            while (true)
            {
                try
                {
                    await connection.ConnectAsync(secrets, _hosts, cancel);
                    break;
                }
                catch (UnknownHostException unknown)
                {
                    if (!await _dialogs.ConfirmAsync(T.TrustQuestion(unknown.Key), T.Trust)) return Errors.Describe(unknown);
                    _trusted.Add(unknown.Key);
                    await WriteAsync(data => data.Trust(unknown.Key));
                }
                catch (Exception error)
                {
                    return T.CannotConnect(Errors.Describe(error));
                }
            }
            await Task.Run(() =>
            {
                foreach (var (name, value) in secrets)
                {
                    if (save && value.Length > 0) _secrets.Save(NameOf(connection, name), value);
                    else _secrets.Delete(NameOf(connection, name));
                }
            });
            return null;
        }
    }

    private static string NameOf(Connection connection, string secret) => $"{connection.Profile.Id}/{secret}";

    private void DeleteSecrets(Connection connection)
    {
        foreach (var name in (string[])["password", .. connection.Profile.Options.Hops.Select((_, i) => $"ssh{i}")]) _secrets.Delete(NameOf(connection, name));
    }

    /// <summary>After it, the user is asked again whether the SSH servers can be trusted.</summary>
    public async Task ForgetSshHostsAsync(Connection connection)
    {
        if (!await _dialogs.ConfirmAsync(T.ForgetHostsQuestion, T.ForgetHosts)) return;
        foreach (var hop in connection.Profile.Options.Hops)
        {
            _trusted.RemoveAll(key => key.Host == hop.Host && key.Port == hop.Port);
            await WriteAsync(data => data.ForgetSshHost(hop.Host, hop.Port));
        }
    }

    public async Task AskToDisconnectAsync(Connection connection)
    {
        if (await CanLoseWorkAsync(TabsOf(connection), T.Disconnect)) await DisconnectAsync(connection);
    }

    public async Task DisconnectAsync(Connection connection)
    {
        // The tunnel is the last one, because the others go through it.
        await Task.WhenAll(Tabs.Where(tab => tab.Connection == connection).Select(tab => tab.CloseSessionAsync()));
        await connection.DisconnectAsync();
    }

    // Tabs

    [RelayCommand]
    private void NewTab() => OpenText("", null);

    /// <summary>Opens a tab with the connection that is being used.</summary>
    public void OpenText(string text, string? title) =>
        Open(SelectedTab?.Connection ?? Explorer.Selected?.Connection ?? (Connections.Count == 1 ? Connections[0] : null), SelectedTab?.Schema ?? "", text, title);

    public QueryTab Open(Connection? connection, string schema = "", string text = "", string? title = null)
    {
        var tab = new QueryTab(this, connection, text) { Schema = schema, Title = title ?? T.QueryTitle(++_lastNumber) };
        Tabs.Insert(SelectedTab == null ? Tabs.Count : Tabs.IndexOf(SelectedTab) + 1, tab);
        SelectedTab = tab;
        return tab;
    }

    /// <summary>Shows the first rows of a table in another tab.</summary>
    public async Task OpenTableAsync(ExplorerRow row)
    {
        if (row.Object is not { } table) return;
        var dialect = row.Connection.Provider.Dialect;
        var tab = Open(row.Connection, row.Schema, $"SELECT * FROM {dialect.Write(table.Schema)}.{dialect.Write(table.Name)} LIMIT {RowsOfATable}", table.Name);
        await tab.RunAllAsync();
    }

    /// <summary>Writes the rows of the selected result to a file. The query runs again, so there is no limit of size.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (SelectedTab is not { IsRunning: false, Selected: { } result } tab) return;
        if (await _dialogs.AskExportAsync(tab.Title, EditableTable.NameIn(result.Sql, tab.Document.Dialect)) is { } choice) await tab.ExportAsync(result.Sql, choice);
    }

    /// <summary>Writes a whole table to a file.</summary>
    public async Task ExportTableAsync(ExplorerRow row)
    {
        if (row.Object is not { } table) return;
        var dialect = row.Connection.Provider.Dialect;
        var name = $"{dialect.Write(table.Schema)}.{dialect.Write(table.Name)}";
        if (await _dialogs.AskExportAsync(table.Name, name) is not { } choice) return;
        var sql = $"SELECT * FROM {name}";
        await Open(row.Connection, row.Schema, sql, table.Name).ExportAsync(sql, choice);
    }

    public async Task ImportCsvAsync(ExplorerRow row)
    {
        if (row.Object is not { } table || await _dialogs.PickFileAsync(T.ImportCsv, "*.csv", "*.tsv", "*.txt") is not { } path) return;
        await Open(row.Connection, row.Schema, $"-- {T.ImportCsv} {Path.GetFileName(path)}", table.Name).ImportCsvAsync(path, table.Schema, table.Name);
    }

    public async Task RunFileAsync(ExplorerRow row)
    {
        if (await _dialogs.PickFileAsync(T.RunFile, "*.sql", "*.txt") is not { } path) return;
        await Open(row.Connection, row.Schema, $"-- {T.RunFile} {Path.GetFileName(path)}", Path.GetFileName(path)).RunFileAsync(path);
    }

    [RelayCommand]
    private async Task CloseTabAsync(QueryTab? tab)
    {
        tab ??= SelectedTab;
        if (tab == null) return;
        var at = Tabs.IndexOf(tab);
        if (at < 0) return;
        if (!await CanLoseWorkAsync([tab], T.CloseTab)) return;
        if (SelectedTab == tab) SelectedTab = at + 1 < Tabs.Count ? Tabs[at + 1] : at > 0 ? Tabs[at - 1] : null;
        Tabs.Remove(tab);
        await tab.CloseAsync();
        await SaveDraftsAsync(all: false);
    }

    private static int NumberOf(string title) => int.TryParse(title.AsSpan(title.LastIndexOf(' ') + 1), out var number) ? number : 0;

    // What is remembered

    private string? _savedOrder;

    private async Task SaveDraftsAsync(bool all)
    {
        if (_data is not { OwnsTabs: true }) return;
        var now = DateTime.UtcNow;
        var changes = new List<(Draft Draft, AvaloniaEdit.Document.ITextSource Text, SqlSyntax Syntax)>();
        foreach (var tab in Tabs)
        {
            // While it is being written it waits, longer if the text is long.
            var wait = TimeSpan.FromSeconds(tab.Document.Text.TextLength > LongText ? 5 : 1);
            if (tab.Unsaved is { } since && (all || now - since >= wait)) changes.Add((tab.ToDraft(), tab.Document.Text.CreateSnapshot(), tab.Document.Dialect.Syntax));
        }
        var order = Tabs.Select(tab => tab.Id).ToArray();
        var orderText = string.Join(' ', order);
        if (changes.Count == 0 && orderText == _savedOrder) return;
        _savedOrder = orderText;
        await WriteAsync(data =>
        {
            foreach (var (draft, text, syntax) in changes) data.Save(draft with { Text = SqlSecrets.Hide(text.Text, syntax) });
            data.KeepDrafts(order);
        });
    }

    public void Ran(HistoryEntry entry, SqlSyntax syntax) => _ = WriteAsync(data => data.Add(entry with { Text = SqlSecrets.Hide(entry.Text, syntax) }));

    /// <summary>Writes in the background, one thing after another.</summary>
    private async Task WriteAsync(Action<LocalData> write)
    {
        if (_data is not { } data) return;
        await _writing.WaitAsync();
        try
        {
            await Task.Run(() => write(data));
        }
        catch (Microsoft.Data.Sqlite.SqliteException error)
        {
            if (SelectedTab is { } tab) tab.Status = T.CannotSave(error.Message);
        }
        finally
        {
            _writing.Release();
        }
    }

    private void ReadSaved()
    {
        SavedQueries.Clear();
        foreach (var query in _data?.SavedQueries() ?? []) SavedQueries.Add(query);
    }

    [RelayCommand]
    private async Task SaveQueryAsync()
    {
        if (_data == null || SelectedTab is not { } tab || await _dialogs.AskNameAsync(T.SaveQuery, tab.Title) is not { } name) return;
        var query = SavedQueries.FirstOrDefault(q => q.Name == name);
        if (query != null && !await _dialogs.ConfirmAsync(T.ReplaceQuery(name), T.Replace)) return;
        tab.Title = name;
        var text = SqlSecrets.Hide(tab.Document.Text.Text, tab.Document.Dialect.Syntax);
        await WriteAsync(data => data.Save(new SavedQuery(query?.Id ?? Guid.NewGuid().ToString("N"), name, tab.Connection?.Profile.Id ?? "", text)));
        ReadSaved();
    }

    public void OpenSaved(SavedQuery query) =>
        Open(Connections.FirstOrDefault(c => c.Profile.Id == query.ConnectionId) ?? SelectedTab?.Connection, "", query.Text, query.Name);

    public async Task DeleteSavedAsync(SavedQuery query)
    {
        if (!await _dialogs.ConfirmAsync(T.DeleteQuery(query.Name), T.Delete)) return;
        await WriteAsync(data => data.DeleteSavedQuery(query.Id));
        ReadSaved();
    }

    partial void OnHistorySearchChanged(string value) => _ = ReadHistoryAsync();

    public async Task ReadHistoryAsync()
    {
        if (_data is not { } data) return;
        var search = HistorySearch;
        var entries = await Task.Run(() => data.History(search));
        if (search != HistorySearch) return;
        History.Clear();
        foreach (var entry in entries) History.Add(entry);
    }

    public void OpenHistory(HistoryEntry entry) => Open(Connections.FirstOrDefault(c => c.Profile.Id == entry.ConnectionId), entry.Schema, entry.Text);

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!await _dialogs.ConfirmAsync(T.ClearHistoryQuestion, T.ClearHistory)) return;
        await WriteAsync(data => data.ClearHistory());
        await ReadHistoryAsync();
    }

    private async Task CloseConnectionsAsync()
    {
        await Task.WhenAll(Tabs.Select(tab => tab.CloseAsync()));
        await Task.WhenAll(Connections.Select(connection => connection.DisconnectAsync()));
    }

    /// <summary>Saves what is written and tells the servers to stop.</summary>
    public async Task CloseAsync()
    {
        _saving.Stop();
        _progress.Stop();
        await SaveDraftsAsync(all: true);
        await Task.WhenAny(
            CloseConnectionsAsync(),
            Task.Delay(TimeSpan.FromSeconds(5)));
        await _writing.WaitAsync(TimeSpan.FromSeconds(2));
        _data?.Dispose();
    }
}
