using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Stored;
using KinSQL.Desktop.Tables;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Desktop.Shell;

/// <summary>The window: its connections, its tabs and what is remembered of them.</summary>
public sealed partial class MainModel : ViewModel, ITabHost
{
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
        Settings = Settings.Current = data?.Settings() ?? new();
        Settings.PropertyChanged += (_, _) => _ = WriteAsync(data => data.Save(Settings));
        _hosts = new HostKeys(() => [.. _data?.SshHosts() ?? [], .. _trusted], HostKeys.OpenSshFile);
        foreach (var profile in data?.Profiles() ?? [])
        {
            // It could be of a database that this version does not have.
            if (Providers.Knows(profile.Provider)) Connections.Add(new Connection(profile));
        }
        Explorer = new ExplorerModel(Connections, ConnectAsync);
        foreach (var draft in Settings.KeepsTabs ? data?.Drafts() ?? [] : [])
        {
            Tabs.Add(new QueryTab(this, Connections.FirstOrDefault(c => c.Profile.Id == draft.ConnectionId), draft.Text, draft.Id)
            {
                Schema = draft.Schema,
                Title = draft.Title,
                Caret = Math.Clamp(draft.Caret, 0, draft.Text.Length),
            });
        }
        foreach (var tab in Queries)
        {
            tab.ToDraft();
            _lastNumber = Math.Max(_lastNumber, NumberOf(tab.Title));
        }
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoTabs));
        SelectedTab = Tabs.FirstOrDefault();
        ReadSaved();
        ReadSnippets();
        _ = WriteAsync(data =>
        {
            // What the preferences do not keep can still be there, if it was closed by force or another window had the tabs.
            var isLeft = data.ForgetHistory(Settings.HistoryDays) && Settings.HistoryDays == 0;
            if (!Settings.KeepsTabs) isLeft |= data.ForgetDrafts();
            if (isLeft) data.Clean();
        });
        _progress = new(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => { foreach (var tab in Tabs) tab.ShowProgress(); });
        _saving = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => _ = SaveDraftsAsync(all: false));
        _progress.Start();
        _saving.Start();
    }

    public ObservableCollection<Connection> Connections { get; } = [];
    public ObservableCollection<DocumentTab> Tabs { get; } = [];
    public IEnumerable<QueryTab> Queries => Tabs.OfType<QueryTab>();
    public Settings Settings { get; }
    public bool RemembersThings => _data != null;
    public ObservableCollection<SavedQuery> SavedQueries { get; } = [];
    public ExplorerModel Explorer { get; }
    public IDialogs Dialogs => _dialogs;
    public string Problem { get; }
    public bool HasProblem => Problem.Length > 0;
    public bool HasNoTabs => Tabs.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedQuery), nameof(CurrentConnection))]
    public partial DocumentTab? SelectedTab { get; set; }

    public QueryTab? SelectedQuery => SelectedTab as QueryTab;

    private DocumentTab? _before;

    // The ones that going back left, the last one at the end.
    private readonly List<DocumentTab> _after = [];
    private bool _isMoving;

    partial void OnSelectedTabChanged(DocumentTab? oldValue, DocumentTab? newValue)
    {
        _before = oldValue;
        if (!_isMoving) _after.Clear();
    }

    private TabOrigin? Origin => (SelectedTab as TableTab)?.Origin;

    public bool CanGoBack => Origin != null || _before != null;
    public bool CanGoForward => _after.Count > 0;

    /// <summary>
    /// From the rows that a key gave, goes to the row where it started, whatever was seen in between, and from there to the one before.
    /// From any other tab, goes to the one that was seen before. Doing it again comes back here.
    /// </summary>
    public void GoBack()
    {
        if (SelectedTab is not { } from) return;
        if (Origin is { } origin)
        {
            Move(origin.Tab);
            _before = origin.Before == origin.Tab ? null : origin.Before;
        }
        else if (_before is { } tab) Move(tab);
        else return;
        // Between two tabs it goes back and forth, and the way does not grow.
        if (_after.Count > 0 && _after[^1] == SelectedTab) _after.RemoveAt(_after.Count - 1);
        else _after.Add(from);
    }

    /// <summary>Undoes the last time that it went back.</summary>
    public void GoForward()
    {
        if (_after.Count == 0) return;
        var tab = _after[^1];
        _after.RemoveAt(_after.Count - 1);
        Move(tab);
    }

    private void Move(DocumentTab tab)
    {
        _isMoving = true;
        SelectedTab = tab;
        _isMoving = false;
        FocusRows(tab);
    }

    /// <summary>The keyboard goes to its rows when they are seen.</summary>
    private static void FocusRows(DocumentTab tab)
    {
        if (tab is TableTab { Part: TablePart.Data } table) table.Wanted = new(FoundKind.Table, table.Item.Name);
    }

    /// <summary>The connection that is being used, or the only one.</summary>
    public Connection? CurrentConnection =>
        SelectedTab?.Connection ?? Explorer.Selected?.Connection ?? Connections.FirstOrDefault(c => c.IsConnected) ?? (Connections.Count == 1 ? Connections[0] : null);

    // Connections

    [RelayCommand]
    private Task NewConnectionAsync() => NewConnectionAsync(null);

    /// <param name="address">What is already known of it.</param>
    public async Task NewConnectionAsync(ConnectionAddress? address)
    {
        if (await AskProfileAsync(address?.Profile, address?.Password ?? "", null) is not { } answer) return;
        var connection = await AddAsync(answer.Profile);
        await StartAsync(connection, answer, answer.Secrets);
    }

    private async Task<Connection> AddAsync(Profile profile)
    {
        await WriteAsync(data => data.Save(profile));
        var connection = new Connection(profile);
        Connections.Insert(Connections.Count(c => string.Compare(c.Name, profile.Name, StringComparison.OrdinalIgnoreCase) < 0), connection);
        return connection;
    }

    public async Task AddConnectionsAsync(IReadOnlyList<Profile> profiles)
    {
        foreach (var profile in profiles) await AddAsync(profile);
    }

    /// <summary>Its passwords are not copied.</summary>
    public Task<Connection> DuplicateConnectionAsync(Connection connection) =>
        AddAsync(connection.Profile with { Id = Guid.NewGuid().ToString("N"), Name = T.CopyOf(connection.Name), LastUsed = null });

    /// <param name="of">The connection that is changed, or null if it is new.</param>
    private async Task<ProfileAnswer?> AskProfileAsync(Profile? profile, string password, Connection? of)
    {
        var saved = of == null ? [] : await Task.Run(() => SecretNames(of).Where(name => _secrets.Read(NameOf(of, name)) != null).ToList());
        return await _dialogs.EditProfileAsync(new ProfileRequest
        {
            Profile = profile,
            IsNew = of == null,
            Password = password,
            Saved = saved,
            CanSave = _secrets.IsAvailable,
            Check = (changed, secrets, cancel) => CheckAsync(changed, secrets, of, cancel),
            Trust = TrustAsync,
        });
    }

    /// <summary>Opens a connection only to see if it works.</summary>
    private async Task<ConnectionCheck> CheckAsync(Profile profile, IReadOnlyDictionary<string, string> written, Connection? of, CancellationToken cancel)
    {
        var probe = new Connection(profile);
        try
        {
            await probe.ConnectAsync(await Task.Run(() => Complete(written, of, profile), cancel), _hosts, cancel);
            return new() { Version = probe.ServerVersion, IsEncrypted = probe.IsEncrypted };
        }
        catch (UnknownHostException unknown)
        {
            return new() { Unknown = unknown.Key };
        }
        catch (Exception error)
        {
            return new() { Problem = ConnectionProblem.Of(error, profile) };
        }
        finally
        {
            await probe.DisconnectAsync();
        }
    }

    /// <summary>Adds the saved secrets to the ones that were written, but only if they still go to the same server.</summary>
    private Dictionary<string, string> Complete(IReadOnlyDictionary<string, string> written, Connection? of, Profile profile)
    {
        var secrets = new Dictionary<string, string>(written);
        if (of == null) return secrets;
        foreach (var name in SecretNames(of))
        {
            if (!secrets.ContainsKey(name) && Connection.IsSameLogin(of.Profile, profile, name) && _secrets.Read(NameOf(of, name)) is { } value) secrets[name] = value;
        }
        return secrets;
    }

    private async Task StartAsync(Connection connection, ProfileAnswer answer, IReadOnlyDictionary<string, string> secrets)
    {
        if (answer.Connect)
        {
            _given[connection.Profile.Id] = (secrets, answer.Save);
            if (Explorer.Rows.FirstOrDefault(row => row.IsConnection && row.Connection == connection) is { } row)
            {
                Explorer.Selected = row;
                await Explorer.ExpandAsync(row);
            }
        }
        else await KeepAsync(connection, secrets, answer.Save);
    }

    private Task KeepAsync(Connection connection, IReadOnlyDictionary<string, string> secrets, bool save) => Task.Run(() =>
    {
        foreach (var (name, value) in secrets)
        {
            if (save && value.Length > 0) _secrets.Save(NameOf(connection, name), value);
            else _secrets.Delete(NameOf(connection, name));
        }
    });

    private async Task TrustAsync(HostKey key)
    {
        _trusted.Add(key);
        await WriteAsync(data => data.Trust(key));
    }

    /// <summary>Whether its password is saved in this computer.</summary>
    public Task<bool> HasPasswordAsync(Connection connection) => Task.Run(() => _secrets.Read(NameOf(connection, "password")) != null);

    /// <summary>Asks before each change, or only when it is of a whole table.</summary>
    public Task ConfirmWritesAsync(Connection connection, bool confirms) =>
        ChangeOptionsAsync(connection, connection.Profile.Options with { ConfirmsWrites = confirms });

    // The mode in which it is now stays, also if it is not saved.
    private async Task ChangeOptionsAsync(Connection connection, ProfileOptions options)
    {
        var canWrite = connection.CanWrite;
        connection.Profile = connection.Profile with { Options = options };
        connection.CanWrite = canWrite;
        await WriteAsync(data => data.Save(connection.Profile));
    }

    /// <summary>What would be lost by closing everything, or null.</summary>
    public string? UnsavedWork() => Tabs.Select(tab => tab.UnsavedWork()).FirstOrDefault(work => work != null);

    private async Task<bool> CanLoseWorkAsync(IEnumerable<DocumentTab> tabs, string action)
    {
        foreach (var tab in tabs)
        {
            if (tab.UnsavedWork() is { } work && !await _dialogs.ConfirmAsync(work, action)) return false;
        }
        return true;
    }

    private IEnumerable<DocumentTab> TabsOf(Connection connection) => Tabs.Where(tab => tab.Connection == connection).ToList();

    /// <summary>Lets the tabs of a connection change data, or not any more.</summary>
    public async Task AllowWritingAsync(Connection connection, bool allow)
    {
        if (connection.CanWrite == allow) return;
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (allow && isProduction && !await _dialogs.ConfirmAsync(T.AllowWritingQuestion(connection.Name), T.AllowWriting)) return;
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn)) return;
        var starts = new List<Action>();
        if (allow) foreach (var tab in Queries.Where(tab => tab.Connection == connection && tab.IsIdle).ToList()) starts.Add(await tab.PrepareEditsAsync());
        // The sessions that are open were made for the other mode.
        await Task.WhenAll(TabsOf(connection).Select(tab => tab.CloseSessionAsync()));
        if (connection.Profile.Environment == DatabaseEnvironment.Development)
        {
            connection.Profile = connection.Profile with { Options = connection.Profile.Options with { CanWrite = allow } };
            await WriteAsync(data => data.Save(connection.Profile));
        }
        connection.CanWrite = allow;
        starts.ForEach(start => start());
    }

    public async Task EditConnectionAsync(Connection connection)
    {
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn)) return;
        if (await AskProfileAsync(connection.Profile, "", connection) is not { } answer) return;
        var profile = answer.Profile;
        await DisconnectAsync(connection);
        var secrets = await Task.Run(() =>
        {
            var complete = Complete(answer.Secrets, connection, profile);
            // The other ones could be of another server.
            DeleteSecrets(connection);
            return complete;
        });
        connection.Profile = profile;
        await WriteAsync(data => data.Save(profile));
        foreach (var tab in Queries.Where(tab => tab.Connection == connection)) tab.Document.Dialect = connection.Provider.Dialect;
        await StartAsync(connection, answer, secrets);
    }

    public async Task DeleteConnectionAsync(Connection connection)
    {
        if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn) || !await _dialogs.ConfirmAsync(T.DeleteConnection(connection.Name), T.Delete)) return;
        await ForgetConnectionAsync(connection);
    }

    private async Task ForgetConnectionAsync(Connection connection)
    {
        await DisconnectAsync(connection);
        _given.Remove(connection.Profile.Id);
        foreach (var tab in Queries.Where(tab => tab.Connection == connection)) tab.Connection = null;
        // The other ones are nothing without it.
        foreach (var tab in TabsOf(connection)) await RemoveAsync(tab);
        Connections.Remove(connection);
        await WriteAsync(data => data.DeleteProfile(connection.Profile.Id));
        await Task.Run(() => DeleteSecrets(connection));
    }

    // Only until they are used.
    private readonly Dictionary<string, (IReadOnlyDictionary<string, string> Secrets, bool Save)> _given = [];

    public async Task<bool> ConnectAsync(Connection connection)
    {
        if (connection.IsConnected) return true;
        if (connection.State == ConnectionState.Connecting) return false;
        var needed = await Task.Run(connection.NeededSecrets);
        if (needed.Count == 0)
        {
            await connection.ConnectAsync(new Dictionary<string, string>(), _hosts);
            Used(connection);
            return true;
        }
        var known = await Task.Run(() => needed.Select(secret => (secret.Name, Value: _secrets.Read(NameOf(connection, secret.Name))))
            .Where(secret => secret.Value != null).ToDictionary(secret => secret.Name, secret => secret.Value!));
        var problem = "";
        // They were written with the connection.
        if (_given.Remove(connection.Profile.Id, out var given))
        {
            problem = await TryAsync(given.Secrets, given.Save, CancellationToken.None);
            if (problem == null) return true;
            foreach (var (name, value) in given.Secrets) known[name] = value;
        }
        else if (known.Count == needed.Count)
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
                    await TrustAsync(unknown.Key);
                }
                catch (Exception error)
                {
                    return T.CannotConnect(Errors.Describe(error));
                }
            }
            Used(connection);
            await KeepAsync(connection, secrets, save);
            return null;
        }
    }

    private void Used(Connection connection)
    {
        var now = DateTimeOffset.Now;
        connection.LastUsed = now;
        _ = WriteAsync(data => data.Used(connection.Profile.Id, now));
    }

    // When the network fails

    /// <summary>How long it waits before each try.</summary>
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)];

    private readonly Dictionary<Connection, CancellationTokenSource> _trying = [];

    public void Lost(Connection connection)
    {
        if (connection.IsLost || !connection.IsConnected) return;
        connection.IsLost = true;
        _ = ReconnectAsync(connection, now: false);
    }

    /// <summary>Tries a few times. It only connects: nothing that was running runs again.</summary>
    public async Task ReconnectAsync(Connection connection, bool now)
    {
        StopReconnecting(connection);
        var stop = _trying[connection] = new CancellationTokenSource();
        try
        {
            for (var i = 0; i < Waits.Length; i++)
            {
                for (var wait = now && i == 0 ? TimeSpan.Zero : Waits[i]; wait > TimeSpan.Zero; wait -= TimeSpan.FromSeconds(1))
                {
                    connection.Retry = T.NextTry((int)wait.TotalSeconds, i + 1, Waits.Length);
                    await Task.Delay(TimeSpan.FromSeconds(1), stop.Token);
                }
                connection.Retry = T.Reconnecting;
                if (connection.Catalog is not { } catalog) return;
                try
                {
                    await catalog.CheckAsync(stop.Token);
                    connection.IsLost = false;
                    return;
                }
                catch (Exception) when (!stop.IsCancellationRequested)
                {
                    // It is still lost, and that is already shown.
                }
            }
            connection.Retry = T.NoMoreTries;
        }
        catch (OperationCanceledException)
        {
            if (_trying.GetValueOrDefault(connection) == stop) connection.Retry = T.NoMoreTries;
        }
        finally
        {
            if (_trying.GetValueOrDefault(connection) == stop) _trying.Remove(connection);
        }
    }

    public void StopReconnecting(Connection connection)
    {
        if (_trying.Remove(connection, out var stop)) stop.Cancel();
        connection.Retry = T.NoMoreTries;
    }

    public bool IsReconnecting(Connection connection) => _trying.ContainsKey(connection);
    public bool Warns => Settings.WarnsOfWholeTables;
    public bool SavesEachStatement => Settings.SavesEachStatement;
    public bool UsesParameters => Settings.UsesParameters;
    public TimeSpan? Limit => Settings.Timeout > 0 ? TimeSpan.FromSeconds(Settings.Timeout) : null;

    private static string NameOf(Connection connection, string secret) => $"{connection.Profile.Id}/{secret}";

    private static string[] SecretNames(Connection connection) => ["password", .. connection.Profile.Options.Hops.Select((_, i) => $"ssh{i}")];

    private void DeleteSecrets(Connection connection)
    {
        foreach (var name in SecretNames(connection)) _secrets.Delete(NameOf(connection, name));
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
        StopReconnecting(connection);
        // The tunnel is the last one, because the others go through it.
        await Task.WhenAll(Tabs.Where(tab => tab.Connection == connection).Select(tab => tab.CloseSessionAsync()));
        await connection.DisconnectAsync();
    }

    // Tabs

    [RelayCommand]
    private void NewTab() => OpenText("", null);

    /// <summary>Opens a tab with the connection that is being used.</summary>
    public void OpenText(string text, string? title) =>
        Open(CurrentConnection, SelectedTab?.Schema ?? "", text, title);

    public QueryTab Open(Connection? connection, string schema = "", string text = "", string? title = null)
    {
        var tab = new QueryTab(this, connection, text) { Schema = schema, Title = title ?? T.QueryTitle(++_lastNumber) };
        return Show(tab);
    }

    void ITabHost.OpenInEditor(Connection connection, string schema, string sql) => Open(connection, schema, sql);

    private T Show<T>(T tab) where T : DocumentTab
    {
        Tabs.Insert(SelectedTab == null ? Tabs.Count : Tabs.IndexOf(SelectedTab) + 1, tab);
        SelectedTab = tab;
        return tab;
    }

    /// <summary>Opens a page, or goes to it if it is already open.</summary>
    /// <param name="part">What it has to show first.</param>
    public PageTab OpenPage(PageKind kind, Connection? connection = null, string schema = "", string part = "")
    {
        var isOfTheServer = kind is not (PageKind.Connections or PageKind.History or PageKind.Preferences);
        if (isOfTheServer) connection ??= CurrentConnection;
        else connection = null;
        var known = Tabs.OfType<PageTab>().FirstOrDefault(tab => tab.Kind == kind && tab.Connection == connection && (schema.Length == 0 || tab.Schema == schema));
        if (known == null) return Show(new PageTab(this, kind, connection, schema.Length > 0 ? schema : isOfTheServer ? SchemaOf(connection) : "") { Part = part });
        if (part.Length > 0) known.Part = part;
        // It has to look at the part even if it was already there.
        if (SelectedTab == known) OnPropertyChanged(nameof(SelectedTab));
        SelectedTab = known;
        return known;
    }

    /// <summary>The schema that is being used of a connection, or nothing.</summary>
    private string SchemaOf(Connection? connection) =>
        SelectedTab is { Schema.Length: > 0 } tab && tab.Connection == connection ? tab.Schema : Explorer.Selected is { } row && row.Connection == connection ? row.Schema : "";

    /// <summary>Shows a table, and reads its first rows.</summary>
    public Task OpenTableAsync(ExplorerRow row, TablePart part = TablePart.Data) => row.Object is { } table ? OpenTableAsync(row.Connection, table, part) : Task.CompletedTask;

    /// <summary>Goes to what a search found: a table, the place where a table shows its columns, its keys and its indexes, or the page of a routine.</summary>
    public Task OpenFoundAsync(Connection connection, FoundObject found)
    {
        if (found.Stored is { } stored) return OpenStoredAsync(connection, stored);
        var part = found.Kind is FoundKind.Table or FoundKind.View || found.Owner.Kind == ObjectKind.View ? TablePart.Data : found.Kind == FoundKind.Column ? TablePart.Structure : TablePart.Indexes;
        return OpenTableAsync(connection, found.Owner, part, new(found.Kind, found.Name));
    }

    public async Task OpenTableAsync(Connection connection, SchemaObject table, TablePart part = TablePart.Data, WantedItem? wanted = null)
    {
        var tab = ShowTable(connection, table, part);
        tab.Wanted = wanted;
        await tab.LoadAsync();
        if (part == TablePart.Data) await tab.ShowRowsAsync();
    }

    /// <summary>Shows a routine, a trigger, a sequence or an event. It never runs it.</summary>
    public Task OpenStoredAsync(Connection connection, StoredObject item)
    {
        var tab = Tabs.OfType<StoredTab>().FirstOrDefault(tab => tab.Connection == connection && tab.Item == item);
        if (tab == null) tab = Show(new StoredTab(this, connection, item));
        else SelectedTab = tab;
        return tab.LoadAsync();
    }

    /// <summary>Goes to a table, if it is already open.</summary>
    public TableTab ShowTable(Connection connection, SchemaObject table, TablePart part = TablePart.Structure)
    {
        var tab = Tabs.OfType<TableTab>().FirstOrDefault(tab => !tab.IsFollowed && tab.Connection == connection && tab.Item == table);
        if (tab == null) return Show(new TableTab(this, connection, table) { Part = part });
        tab.Part = part;
        SelectedTab = tab;
        return tab;
    }

    /// <summary>
    /// Shows the rows that a foreign key joins to a row, in a tab of their own: nothing that is open loses its filters or its changes.
    /// </summary>
    public async Task FollowAsync(TableTab from, SchemaObject target, IReadOnlyList<RowFilter> filters)
    {
        if (from.Connection is not { } connection) return;
        var before = SelectedTab == from ? _before : null;
        // The same rows are not opened twice, unless they are on the way back from here.
        var tab = Tabs.OfType<TableTab>().FirstOrDefault(open => open.IsFollowed && open.Connection == connection && open.Item == target && open.Filters.SequenceEqual(filters) && !IsOnTheWay(open));
        if (tab == null)
        {
            tab = new TableTab(this, connection, target) { IsFollowed = true };
            tab.StartWith(filters);
            Show(tab);
        }
        else
        {
            tab.Part = TablePart.Data;
            SelectedTab = tab;
        }
        tab.Origin = new(from, before == tab ? null : before);
        FocusRows(tab);
        await tab.LoadAsync();
        await tab.ShowRowsAsync();

        bool IsOnTheWay(TableTab open)
        {
            for (DocumentTab? at = from; at != null; at = (at as TableTab)?.Origin?.Tab) if (at == open) return true;
            return false;
        }
    }

    public NewTableTab NewTable(Connection connection, string schema) => Show(new NewTableTab(this, connection, schema));

    /// <summary>Goes from the form to the table that it made.</summary>
    public async Task TableCreatedAsync(NewTableTab tab)
    {
        var table = new SchemaObject(tab.Schema, tab.Name.Trim(), ObjectKind.Table);
        await CloseTabAsync(tab);
        ShowTable(tab.Connection!, table).Message = tab.Message;
        await RefreshExplorerAsync(tab.Connection!);
    }

    /// <summary>The table does not exist any more, so there is nothing to lose.</summary>
    public async Task ForgetTableAsync(TableTab tab)
    {
        foreach (var open in TabsOf(tab.Connection!, tab.Item)) await RemoveAsync(open);
        await RefreshExplorerAsync(tab.Connection!);
    }

    /// <summary>All the tabs of a table: the one of the whole table and the ones that a key opened.</summary>
    public IReadOnlyList<TableTab> TabsOf(Connection connection, SchemaObject table) => [.. Tabs.OfType<TableTab>().Where(tab => tab.Connection == connection && tab.Item == table)];

    private Task RefreshExplorerAsync(Connection connection) =>
        Explorer.Rows.FirstOrDefault(row => row.IsConnection && row.Connection == connection) is { } root ? Explorer.RefreshAsync(root) : Task.CompletedTask;

    /// <summary>Writes the rows of a table to a file, with the filters that it has now.</summary>
    public async Task ExportRowsAsync(TableTab tab)
    {
        if (tab.Rows is not { IsRunning: false, Selected: { Store: { } rows } result } || tab.Connection is not { } connection) return;
        var request = new ExportRequest(tab.Item.Name, tab.FullName, connection.Provider.Dialect) { Loaded = rows, IsComplete = tab is { Offset: 0, HasMore: false }, CanRunAgain = true, HasEdits = result.HasEdits };
        if (await _dialogs.AskExportAsync(request) is not { } choice) return;
        await (choice.OnlyLoaded ? tab.Rows.ExportLoadedAsync(rows, choice) : tab.Rows.ExportAsync(tab.Sql(), choice));
    }

    public async Task ImportCsvAsync(TableTab tab)
    {
        if (await _dialogs.PickFileAsync(T.ImportCsv, "*.csv", "*.tsv", "*.txt") is not { } path) return;
        await tab.Rows.ImportCsvAsync(path, tab.Item.Schema, tab.Item.Name);
        var message = tab.Rows.Status;
        if (tab.Rows.HasEdits) return;
        await tab.ReadRowsAsync(tab.Offset);
        tab.Rows.Status = message;
    }

    /// <summary>Writes the selected result to a file: the rows that are here, or all of them if the query runs again.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (SelectedQuery is not { IsRunning: false, Selected: { } result } tab) return;
        var dialect = tab.Document.Dialect;
        var sql = result.Masked(dialect);
        var request = new ExportRequest(tab.Title, EditableTable.NameIn(sql, dialect), dialect)
        {
            Loaded = result.Store,
            IsComplete = result.Outcome == QueryOutcome.Complete,
            CanRunAgain = dialect.RefuseToRead(sql) == null,
            HasEdits = result.HasEdits,
        };
        if (await _dialogs.AskExportAsync(request) is not { } choice) return;
        await (choice.OnlyLoaded && result.Store is { } rows ? tab.ExportLoadedAsync(rows, choice) : tab.ExportAsync(result.Sql, choice, result.Values));
    }

    /// <summary>Writes a whole table to a file.</summary>
    public async Task ExportTableAsync(ExplorerRow row)
    {
        if (row.Object is not { } table) return;
        var dialect = row.Connection.Provider.Dialect;
        var name = $"{dialect.Write(table.Schema)}.{dialect.Write(table.Name)}";
        if (await _dialogs.AskExportAsync(new(table.Name, name, dialect)) is not { } choice) return;
        var sql = $"SELECT * FROM {name}";
        await Open(row.Connection, row.Schema, sql, table.Name).ExportAsync(sql, choice);
    }

    public async Task ImportCsvAsync(ExplorerRow row)
    {
        if (row.Object is not { } table || await _dialogs.PickFileAsync(T.ImportCsv, "*.csv", "*.tsv", "*.txt") is not { } path) return;
        await Open(row.Connection, row.Schema, $"-- {T.ImportCsv} {Path.GetFileName(path)}", table.Name).ImportCsvAsync(path, table.Schema, table.Name);
    }

    /// <summary>What is seen has rows that could go to another table.</summary>
    public bool CanCheckTransfer => SelectedTab is TableTab or QueryTab { IsRunning: false, Connection: not null, Selected.Store: not null };

    /// <summary>Plans and checks how the rows that are seen would go to another table. It writes nothing.</summary>
    public async Task CheckTransferAsync()
    {
        if (!CanCheckTransfer) return;
        if (SelectedTab is TableTab { Connection: { } connection } table)
        {
            // With filters it is not the table that is seen.
            await (table is { Filters.Count: > 0, Rows.Selected.Store: { } rows }
                ? _dialogs.CheckTransferAsync(new(connection, table.Item.Schema, table.Title) { Sql = table.Sql(), Masked = table.Sql(), Columns = [.. rows.Columns.Select(TransferColumn.Of)], Limit = Limit })
                : CheckTransferAsync(connection, table.Item));
            return;
        }
        if (SelectedTab is not QueryTab { Connection: { } source, Selected: { Store: { } store } result } tab) return;
        var dialect = tab.Document.Dialect;
        var masked = result.Masked(dialect);
        if (dialect.RefuseToRead(masked) != null)
        {
            tab.Status = T.TransferOnlyReads;
            return;
        }
        await _dialogs.CheckTransferAsync(new(source, tab.Schema, tab.Title) { Sql = result.Sql, Masked = masked, Values = result.Values, Columns = [.. store.Columns.Select(TransferColumn.Of)], Limit = Limit });
    }

    public Task CheckTransferAsync(Connection connection, SchemaObject table) => _dialogs.CheckTransferAsync(new(connection, table.Schema, table.Name, table) { Limit = Limit });

    public async Task RunFileAsync(ExplorerRow row)
    {
        if (await _dialogs.PickFileAsync(T.RunFile, "*.sql", "*.txt") is not { } path) return;
        await Open(row.Connection, row.Schema, $"-- {T.RunFile} {Path.GetFileName(path)}", Path.GetFileName(path)).RunFileAsync(path);
    }

    /// <summary>Runs a file that is already chosen. It asks before.</summary>
    public Task RunFileAsync(Connection connection, string schema, string path) =>
        Open(connection, schema, $"-- {T.RunFile} {Path.GetFileName(path)}", Path.GetFileName(path)).RunFileAsync(path);

    [RelayCommand]
    public async Task CloseTabAsync(DocumentTab? tab)
    {
        tab ??= SelectedTab;
        if (tab == null) return;
        if (await CanLoseWorkAsync([tab], T.CloseTab)) await RemoveAsync(tab);
    }

    /// <summary>Closes it without asking.</summary>
    private async Task RemoveAsync(DocumentTab tab)
    {
        var at = Tabs.IndexOf(tab);
        if (at < 0) return;
        var before = _before == tab ? null : _before;
        if (SelectedTab == tab) SelectedTab = at + 1 < Tabs.Count ? Tabs[at + 1] : at > 0 ? Tabs[at - 1] : null;
        Tabs.Remove(tab);
        _before = before == SelectedTab ? null : before;
        _after.Remove(tab);
        // What was opened from it goes back to where it came from.
        foreach (var open in Tabs.OfType<TableTab>())
        {
            if (open.Origin is not { } origin) continue;
            if (origin.Tab == tab) open.Origin = (tab as TableTab)?.Origin;
            else if (origin.Before == tab) open.Origin = origin with { Before = null };
        }
        tab.StopFollowing();
        await tab.CloseAsync();
        await SaveDraftsAsync(all: false);
    }

    private static int NumberOf(string title) => int.TryParse(title.AsSpan(title.LastIndexOf(' ') + 1), out var number) ? number : 0;

    // What is remembered

    private string? _savedOrder;

    private async Task SaveDraftsAsync(bool all)
    {
        if (_data is not { OwnsTabs: true } || !Settings.KeepsTabs) return;
        var now = DateTime.UtcNow;
        var changes = new List<(Draft Draft, AvaloniaEdit.Document.ITextSource Text, SqlSyntax Syntax)>();
        foreach (var tab in Queries)
        {
            // While it is being written it waits, longer if the text is long.
            var wait = TimeSpan.FromSeconds(tab.Document.Text.TextLength > LongText ? 5 : 1);
            if (tab.Unsaved is { } since && (all || now - since >= wait)) changes.Add((tab.ToDraft(), tab.Document.Text.CreateSnapshot(), tab.Document.Dialect.Syntax));
        }
        var order = Queries.Select(tab => tab.Id).ToArray();
        var orderText = string.Join(' ', order);
        if (changes.Count == 0 && orderText == _savedOrder) return;
        _savedOrder = orderText;
        await WriteAsync(data =>
        {
            foreach (var (draft, text, syntax) in changes) data.Save(draft with { Text = SqlSecrets.Hide(text.Text, syntax) });
            data.KeepDrafts(order);
        });
    }

    public void Ran(HistoryEntry entry, SqlSyntax syntax)
    {
        if (Settings.HistoryDays > 0) _ = WriteAsync(data => data.Add(entry with { Text = SqlSecrets.Hide(entry.Text, syntax) }));
    }

    public Task<IReadOnlyList<BackupEntry>> ReadBackupsAsync(string connectionId) =>
        _data is { } data ? Task.Run(() => data.Backups(connectionId)) : Task.FromResult<IReadOnlyList<BackupEntry>>([]);

    public Task KeepAsync(BackupEntry entry) => WriteAsync(data => data.Save(entry));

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
            if (SelectedQuery is { } tab) tab.Status = T.CannotSave(error.Message);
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
        if (_data == null || SelectedQuery is not { } tab || await _dialogs.AskNameAsync(T.SaveQuery, tab.Title) is not { } name) return;
        var query = SavedQueries.FirstOrDefault(q => q.Name == name);
        if (query != null && !await _dialogs.ConfirmAsync(T.ReplaceQuery(name), T.Replace)) return;
        tab.Title = name;
        var text = SqlSecrets.Hide(tab.Document.Text.Text, tab.Document.Dialect.Syntax);
        await WriteAsync(data => data.Save(new SavedQuery(query?.Id ?? Guid.NewGuid().ToString("N"), name, tab.Connection?.Profile.Id ?? "", text)));
        ReadSaved();
    }

    /// <summary>Saves with a name something that already ran.</summary>
    public async Task SaveTextAsync(string text, string connectionId)
    {
        if (_data == null || await _dialogs.AskNameAsync(T.SaveQuery, "") is not { } name) return;
        var query = SavedQueries.FirstOrDefault(q => q.Name == name);
        if (query != null && !await _dialogs.ConfirmAsync(T.ReplaceQuery(name), T.Replace)) return;
        await WriteAsync(data => data.Save(new SavedQuery(query?.Id ?? Guid.NewGuid().ToString("N"), name, connectionId, text)));
        ReadSaved();
    }

    public void OpenSaved(SavedQuery query) =>
        Open(Connections.FirstOrDefault(c => c.Profile.Id == query.ConnectionId) ?? SelectedTab?.Connection, "", query.Text, query.Name);

    public async Task DeleteSavedAsync(SavedQuery query)
    {
        if (!await _dialogs.ConfirmAsync(T.DeleteQuery(query.Name), T.Delete)) return;
        await WriteAsync(data =>
        {
            data.DeleteSavedQuery(query.Id);
            data.Clean();
        });
        ReadSaved();
    }

    /// <summary>What ran before, the latest first.</summary>
    /// <param name="connectionId">Empty for all of them.</param>
    public Task<IReadOnlyList<HistoryEntry>> ReadHistoryAsync(string search = "", string connectionId = "", int limit = 500) =>
        _data is { } data ? Task.Run(() => data.History(search, limit, connectionId)) : Task.FromResult<IReadOnlyList<HistoryEntry>>([]);

    public void OpenHistory(HistoryEntry entry) => Open(Connections.FirstOrDefault(c => c.Profile.Id == entry.ConnectionId), entry.Schema, entry.Text);

    public async Task ClearHistoryAsync()
    {
        if (!await _dialogs.ConfirmAsync(T.ClearHistoryQuestion, T.ClearHistory)) return;
        await WriteAsync(data =>
        {
            data.ClearHistory();
            data.Clean();
        });
    }

    public bool CanKeepSecrets => _secrets.IsAvailable;

    /// <summary>What is older goes away now, not the next time that it starts.</summary>
    public void KeepHistory(int days)
    {
        Settings.HistoryDays = days;
        _ = WriteAsync(data =>
        {
            if (data.ForgetHistory(days)) data.Clean();
        });
    }

    public void KeepTabs(bool keep)
    {
        Settings.KeepsTabs = keep;
        _savedOrder = null;
        if (!keep)
        {
            _ = WriteAsync(data =>
            {
                if (data.ForgetDrafts()) data.Clean();
            });
        }
        // They are written again, because what was saved is not there any more.
        else foreach (var tab in Queries) tab.MarkUnsaved();
    }

    /// <summary>Connections, passwords, history, saved queries and snippets. What is in the servers is not touched.</summary>
    public async Task ForgetEverythingAsync()
    {
        foreach (var connection in Connections.ToList())
        {
            if (!await CanLoseWorkAsync(TabsOf(connection), T.GoOn)) return;
        }
        foreach (var connection in Connections.ToList()) await ForgetConnectionAsync(connection);
        _trusted.Clear();
        await WriteAsync(data =>
        {
            data.Clear();
            data.Clean();
        });
        ReadSaved();
        ReadSnippets();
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
