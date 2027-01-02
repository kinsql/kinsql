using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Stored;
using KinSQL.Desktop.Tables;
using KinSQL.Desktop.Transfer;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace KinSQL.Desktop.Shell;

public sealed partial class MainWindow : Window, IDialogs
{
    private static readonly Texts T = Texts.Current;

    // The editor needs many times the size of the text.
    private const long MaxFile = 100_000_000;

    private readonly MainModel _model;
    private readonly Dictionary<DocumentTab, Control> _pages = [];
    private bool _closing;

    public MainWindow() : this(LocalData.DefaultFolder, []) { }

    /// <param name="files">Texts to open, each one in a tab.</param>
    public MainWindow(string folder, IReadOnlyList<string> files, SecretStore? secrets = null)
    {
        InitializeComponent();
        Folder = folder;
        var (data, problem) = OpenData(folder);
        _model = new MainModel(data, secrets ?? SecretStore.ForThisSystem(), this, problem);
        Updates = new Updates(_model.Settings);
        Actions = MakeActions();
        Query.Window = this;
        Explorer.Window = this;
        DataContext = _model;
        // The Mac has its own buttons, on the left.
        if (OperatingSystem.IsMacOS()) (WindowButtons.IsVisible, AppName.Margin) = (false, new(78, 0, 0, 0));
        else WindowDecorations = WindowDecorations.BorderOnly;
        ShowTab();
        ApplySettings();
        FollowConnection();
        _model.Settings.PropertyChanged += (_, _) => ApplySettings();
        _model.Connections.CollectionChanged += (_, _) => { ShowTab(); FollowConnection(); };
        _model.Tabs.CollectionChanged += (_, _) => { foreach (var closed in _pages.Keys.Except(_model.Tabs).ToList()) _pages.Remove(closed); };
        _model.Explorer.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExplorerModel.Selected)) FollowConnection(); };
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainModel.SelectedTab)) return;
            ShowTab();
            FollowConnection();
            if (_model.SelectedTab is { } tab) TabList.ScrollIntoView(tab);
        };
        Query.Editor.TextArea.Caret.PositionChanged += (_, _) => ShowPlace();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        // The button to add another one is always after them.
        TabBar.SizeChanged += (_, e) => TabList.MaxWidth = Math.Max(60, e.NewSize.Width - 48);
        Opened += (_, _) => _ = Updates.FindNowAndThenAsync();
        Updates.PropertyChanged += (_, _) =>
        {
            UpdateButton.IsVisible = Updates.State is UpdateState.Found or UpdateState.Ready;
            UpdateText.Text = T.UpdateShort(Updates.Found);
        };
        if (files.Count > 0) Opened += async (_, _) => { foreach (var file in files) await OpenFileAsync(file); };
    }

    internal MainModel Model => _model;
    internal string Folder { get; }
    internal Updates Updates { get; }

    /// <summary>The next keys are for a new shortcut, and not to do anything.</summary>
    internal bool IsListening { get; set; }
    internal IReadOnlyList<AppAction> Actions { get; }

    // What is shown

    private void ShowTab()
    {
        IsListening = false;
        var tab = _model.SelectedTab;
        TabBar.IsVisible = _model.Tabs.Count > 0;
        Query.IsVisible = tab is QueryTab;
        Page.IsVisible = tab is not QueryTab;
        if (tab is QueryTab) Page.Content = null;
        else if (tab == null) Page.Content = new Welcome(this);
        else
        {
            if (!_pages.TryGetValue(tab, out var page)) _pages[tab] = page = Pages.Create(tab, this);
            Page.Content = page;
            (page as IPage)?.Shown();
        }
        Explorer.ShowTools(_model.CurrentConnection?.Provider);
        ShowTool();
        if (tab is TableTab table && _model.Explorer.Rows.FirstOrDefault(row => row.IsData && row.Connection == table.Connection && row.Object == table.Item) is { } row) _model.Explorer.Selected = row;
        if (tab is StoredTab stored && _model.Explorer.Rows.FirstOrDefault(row => row.Stored == stored.Item && row.Connection == stored.Connection) is { } same) _model.Explorer.Selected = same;
        Dispatcher.UIThread.Post(() => { if (_model.SelectedTab is QueryTab && _dialogs.Count == 0) Query.FocusEditor(); }, DispatcherPriority.Loaded);
    }

    private void ApplySettings()
    {
        var settings = _model.Settings;
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = settings.Theme switch { ColorTheme.Light => ThemeVariant.Light, ColorTheme.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default };
        }
        Classes.Set("still", settings.ReduceMotion);
        var scale = Math.Clamp(settings.Scale, 80, 200) / 100.0;
        Scaled.LayoutTransform = scale == 1 ? null : new Avalonia.Media.ScaleTransform(scale, scale);
        if (Side.IsVisible == settings.HidesSide)
        {
            Side.IsVisible = SideSplitter.IsVisible = !settings.HidesSide;
            if (settings.HidesSide) _sideWidth = Columns.ColumnDefinitions[0].Width;
            Columns.ColumnDefinitions[0].Width = settings.HidesSide ? new(0) : _sideWidth;
        }
        Query.ApplySettings(settings);
    }

    private GridLength _sideWidth = new(244);
    private Connection? _connection;

    /// <summary>The bar at the bottom and the title speak of the connection that is being used.</summary>
    private QueryTab? _query;

    /// <summary>Marks the tool that is open. The analysis of a query is seen in its own tab.</summary>
    private void ShowTool()
    {
        if (_query != null) _query.PropertyChanged -= OnQueryChanged;
        _query = _model.SelectedTab as QueryTab;
        if (_query != null) _query.PropertyChanged += OnQueryChanged;
        Explorer.ShowPage(_query is { IsPlan: true } ? PageKind.Plan : (_model.SelectedTab as PageTab)?.Kind);
    }

    private void OnQueryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryTab.IsPlan)) ShowTool();
    }

    /// <summary>Goes to a query to analyze it. Nothing runs until the user asks for it.</summary>
    internal void OpenPlan()
    {
        if (_model.SelectedTab is not QueryTab)
        {
            var connection = _model.CurrentConnection;
            if (_model.Tabs.OfType<QueryTab>().LastOrDefault(tab => tab.Connection == connection) is { } last) _model.SelectedTab = last;
            else _model.Open(connection, _model.SelectedTab?.Schema ?? "");
        }
        ((QueryTab)_model.SelectedTab!).IsPlan = true;
    }

    private void FollowConnection()
    {
        if (_connection != null) _connection.PropertyChanged -= OnConnectionChanged;
        _connection = _model.CurrentConnection;
        if (_connection != null) _connection.PropertyChanged += OnConnectionChanged;
        Explorer.ShowTools(_connection?.Provider);
        ShowState();
    }

    private void OnConnectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowState();

    private void ShowState()
    {
        State.Children.Clear();
        Place.IsVisible = _connection != null;
        PlaceText.Text = _connection?.DatabaseName;
        if (_connection is not { } connection)
        {
            State.Children.AddRange([Dot(""), Ui.Line(_model.Connections.Count == 0 ? T.NoConnectionsShort : T.Offline)]);
            ShowPlace();
            return;
        }
        var isOn = connection.IsConnected && !connection.IsLost;
        State.Children.AddRange([
            Dot(connection.IsLost ? "bad" : isOn ? "on" : ""),
            Ui.Line(isOn ? T.Connected : connection.State == ConnectionState.Connecting ? T.Connecting : T.Offline, isOn ? "small bold ok" : connection.IsLost ? "small bold bad" : "small ink2")]);
        if (isOn) Add(connection.ServerVersion);
        Add(connection.Address);
        ((Control)State.Children[^1]).MaxWidth = 420;
        ToolTip.SetTip(State.Children[^1], connection.Provider.IsFile ? connection.Profile.Database : connection.Address);
        if (isOn && !connection.Provider.IsFile) Add(connection.IsEncrypted ? T.Encrypted : T.NotEncrypted, connection.IsEncrypted ? "small ink2" : "small bold warn");
        if (connection.Profile.Environment != DatabaseEnvironment.Development)
            State.Children.Add(Ui.Badge(T.Name(connection.Profile.Environment), connection.Profile.Environment == DatabaseEnvironment.Production ? "warn" : "info", IconKind.Lock));
        ShowPlace();

        void Add(string text, string classes = "small mono ink2") => State.Children.AddRange([Ui.Line("·", "small muted"), Ui.Line(text, classes)]);
        static Ellipse Dot(string kind) => new Ellipse().With($"dot {kind}".Trim());
    }

    private void ShowPlace()
    {
        var tab = _model.SelectedTab;
        StatusPlace.Text = tab switch
        {
            QueryTab => $"{T.Position(Query.Editor.TextArea.Caret.Line, Query.Editor.TextArea.Caret.Column)}   UTF-8",
            PageTab { Kind: PageKind.Connections } => T.SavedConnections(_model.Connections.Count),
            { Connection: { } connection } => string.Join("  /  ", new[] { connection.DatabaseName, tab.Schema }.Where(part => part.Length > 0)),
            _ => $"KinSQL {Updates.Version}",
        };
    }

    // The window

    private void OnUpdate(object? sender, RoutedEventArgs e) => _model.OpenPage(PageKind.Preferences, part: "updates");
    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseWindow(object? sender, RoutedEventArgs e) => Close();
    private void OnToggleSide(object? sender, RoutedEventArgs e) => ToggleSide();
    private void ToggleSide() => _model.Settings.HidesSide = !_model.Settings.HidesSide;

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && MaximizeIcon != null)
        {
            var isMaximized = WindowState == WindowState.Maximized;
            MaximizeIcon.Kind = isMaximized ? IconKind.Restore : IconKind.Square;
            Avalonia.Automation.AutomationProperties.SetName(MaximizeButton, isMaximized ? T.RestoreSize : T.Maximize);
        }
        // Maximized, Windows puts a part of the window out of the screen.
        else if (change.Property == OffScreenMarginProperty && Scaled != null) Scaled.Margin = Overlay.Margin = OffScreenMargin;
    }

    private static (LocalData?, string) OpenData(string folder)
    {
        try
        {
            var data = new LocalData(folder);
            return (data, data.OwnsTabs ? "" : T.OtherWindow);
        }
        catch (NewerDataException)
        {
            return (null, T.NewerData);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // What is there is not deleted: somebody may be able to recover it.
            return (null, T.CannotUseData(error.Message));
        }
    }

    // Actions

    private List<AppAction> MakeActions()
    {
        bool HasQuery() => _model.SelectedTab is QueryTab;
        return
        [
            new("run", ActionGroup.Queries, T.RunQuery, "Ctrl+Enter", () => Query.Run(), HasQuery),
            new("run-all", ActionGroup.Queries, T.RunSelectionOrAll, "Ctrl+Shift+Enter", () => Query.RunAll(), HasQuery),
            new("stop", ActionGroup.Queries, T.Stop, "Ctrl+OemPeriod", () => ShownRows?.CancelCommand.Execute(null), () => ShownRows?.CancelCommand.CanExecute(null) == true),
            new("explain", ActionGroup.Queries, T.AnalyzeQuery, "Ctrl+E", () => Query.Analyze(), HasQuery),
            new("format", ActionGroup.Queries, T.FormatSql, "Ctrl+Shift+F", () => Query.Format(), HasQuery),
            new("save", ActionGroup.Queries, T.SaveQuery, "Ctrl+S", SaveWhatIsShown, () => _model.SelectedTab is QueryTab or TableTab),
            new("save-snippet", ActionGroup.Queries, T.SaveAsSnippet, "", () => Query.SaveAsSnippet(), HasQuery),
            new("find", ActionGroup.Queries, T.FindText, "Ctrl+F", () => Query.OpenFind(), HasQuery),
            new("palette", ActionGroup.Navigation, T.SearchOrRun, "Ctrl+K", () => OpenPalette()),
            new("find-object", ActionGroup.Navigation, T.FindObject, "Ctrl+P", FindObject, () => _model.CurrentConnection != null),
            new("new-tab", ActionGroup.Navigation, T.NewQueryTab, "Ctrl+T", () => _model.NewTabCommand.Execute(null)),
            new("close-tab", ActionGroup.Navigation, T.CloseTab, "Ctrl+W", () => _model.CloseTabCommand.Execute(null), () => _model.SelectedTab != null),
            new("open-file", ActionGroup.Navigation, T.OpenSqlFile, "Ctrl+O", () => _ = OpenFileAsync()),
            new("next-tab", ActionGroup.Navigation, T.NextTab, "Ctrl+Tab", () => MoveTab(1), () => _model.Tabs.Count > 1),
            new("previous-tab", ActionGroup.Navigation, T.PreviousTab, "Ctrl+Shift+Tab", () => MoveTab(-1), () => _model.Tabs.Count > 1),
            // In a Mac, Alt and an arrow move by words in a text.
            new("back", ActionGroup.Navigation, T.GoToLastTab, OperatingSystem.IsMacOS() ? "Ctrl+Alt+Left" : "Alt+Left", _model.GoBack, () => _model.CanGoBack),
            new("forward", ActionGroup.Navigation, T.GoForward, OperatingSystem.IsMacOS() ? "Ctrl+Alt+Right" : "Alt+Right", _model.GoForward, () => _model.CanGoForward),
            new("side", ActionGroup.Navigation, T.ShowSide, "Ctrl+B", ToggleSide),
            new("new-connection", ActionGroup.Navigation, T.NewConnection, "Ctrl+Shift+C", () => _model.NewConnectionCommand.Execute(null)),
            new("connections", ActionGroup.Navigation, T.Page(PageKind.Connections), "", () => _model.OpenPage(PageKind.Connections)),
            new("history", ActionGroup.Navigation, T.Page(PageKind.History), "Ctrl+H", () => _model.OpenPage(PageKind.History)),
            new("snippets", ActionGroup.Navigation, T.Snippets, "", () => _model.OpenPage(PageKind.History, part: "snippets")),
            new("shortcuts", ActionGroup.Navigation, T.AllShortcuts, "F1", () => _model.OpenPage(PageKind.Preferences, part: "shortcuts")),
            new("check-transfer", ActionGroup.Tables, T.CheckTransfer, "", () => _ = _model.CheckTransferAsync(), () => _model.CanCheckTransfer),
            new("edit-cell", ActionGroup.Tables, T.EditCell, "F2"),
            new("follow", ActionGroup.Tables, T.FollowKey, "F4", () => _ = ShownLinks?.FollowAsync(), () => ShownLinks != null),
            new("referring", ActionGroup.Tables, T.SeeReferring, "Shift+F4", () => _ = ShownLinks?.SeeReferringAsync(), () => ShownLinks != null),
            new("value", ActionGroup.Tables, T.ShowValue, "Ctrl+I", () => ShownValue?.Toggle(), () => ShownValue != null),
            new("set-null", ActionGroup.Tables, T.SetNull, "Ctrl+Shift+N", () => ShownGrid?.SetNull(), () => ShownGrid is { IsKeyboardFocusWithin: true }),
        ];
    }

    private void MoveTab(int by)
    {
        var next = _model.Tabs.IndexOf(_model.SelectedTab!) + by;
        _model.SelectedTab = _model.Tabs[(next + _model.Tabs.Count) % _model.Tabs.Count];
    }

    private TablePage? ShownTable => _model.SelectedTab is TableTab ? Page.Content as TablePage : null;

    /// <summary>The rows that are seen: the ones of a query or the ones of a table.</summary>
    private QueryTab? ShownRows => _model.SelectedQuery ?? (_model.SelectedTab as TableTab)?.Rows;
    private Results.ResultGrid? ShownGrid => _model.SelectedTab is QueryTab ? Query.Results : (ShownTable?.Current as DataPart)?.Rows.Grid;

    /// <summary>Where the value of a cell of those rows is seen.</summary>
    private Results.ValueSplit? ShownValue => _model.SelectedTab is QueryTab ? Query.Value : (ShownTable?.Current as DataPart)?.Value;

    /// <summary>The foreign keys of the table whose rows are seen. In a list that opens, F4 opens it.</summary>
    private RowLinks? ShownLinks => ShownTable?.Current is DataPart data && FocusManager?.GetFocusedElement() is not (ComboBox or ComboBoxItem) ? data.Links : null;

    private void SaveWhatIsShown()
    {
        if (ShownTable is { } table) table.Save();
        else _model.SaveQueryCommand.Execute(null);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        // What had the keyboard can have been hidden by a choice, and then nothing else would hear the key.
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None } && e.Source == this && Asking is { } waiting)
        {
            waiting.Close(false);
            e.Handled = true;
            return;
        }
        // What is asked goes first.
        if (_dialogs.Count > 0 || Overlay.IsVisible || IsListening) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (Query.CloseFind()) e.Handled = true;
            else if (!Query.HasSuggestions && ShownRows is { } tab && tab.CancelCommand.CanExecute(null))
            {
                tab.CancelCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.F5 && Query.IsKeyboardFocusWithin)
        {
            Query.Run();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && ShownTable is { } table)
        {
            table.ReadAgain();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && _model.SelectedTab is StoredTab && Page.Content is StoredPage stored)
        {
            stored.ReadAgain();
            e.Handled = true;
            return;
        }
        if (Actions.FirstOrDefault(action => action.Run != null && Shortcuts.Matches(action.Gesture, e) && action.CanRun?.Invoke() != false) is not { } chosen) return;
        e.Handled = true;
        chosen.Run!();
    }

    private void FindObject() => FindObject("");

    /// <summary>Looks in the server, also for what the explorer has not read.</summary>
    internal void FindObject(string text) => OpenPalette(Palette.ObjectsMark + text);

    /// <summary>Writes it in the query that is shown, or in a new one. Nothing runs.</summary>
    internal void InsertSnippet(Snippet snippet)
    {
        if (_model.SelectedTab is not QueryTab) _model.OpenText("", null);
        // A new tab is drawn first.
        Dispatcher.UIThread.Post(() => Query.InsertSnippet(snippet), DispatcherPriority.Loaded);
    }

    internal void OpenPalette(string text = "")
    {
        if (_dialogs.Count > 0 || Overlay.IsVisible) return;
        var focused = FocusManager?.GetFocusedElement();
        var palette = new Palette(this, text);
        var cover = Cover(palette);
        cover.PointerPressed += (_, e) => { if (e.Source == cover) palette.Close(); };
        palette.Closed += action =>
        {
            Overlay.Children.Remove(cover);
            Overlay.IsVisible = Overlay.Children.Count > 0;
            focused?.Focus();
            action?.Invoke();
        };
        palette.Start();
    }

    private Border Cover(Control content)
    {
        var cover = new Border { Child = content }.Paint(Border.BackgroundProperty, "Scrim");
        Overlay.Children.Add(cover);
        Overlay.IsVisible = true;
        return cover;
    }

    internal async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T.OpenFile,
            FileTypeFilter = [new("SQL") { Patterns = ["*.sql", "*.txt"] }, FilePickerFileTypes.All],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path) await OpenFileAsync(path);
    }

    private async Task OpenFileAsync(string path)
    {
        var problem = "";
        try
        {
            if (new FileInfo(path).Length > MaxFile) problem = T.FileTooLarge;
            else _model.OpenText(await File.ReadAllTextAsync(path), System.IO.Path.GetFileName(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problem = error.Message;
        }
        if (problem.Length > 0) await ShowAsync(new Dialog(T.OpenFile, Dialog.Text(T.CannotOpenFile(problem)), "OK") { IsNotice = true });
    }

    private void OnTabClose(object? sender, RoutedEventArgs e) => _model.CloseTabCommand.Execute((sender as Control)?.DataContext as DocumentTab);

    private void OnTabReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && (e.Source as Control)?.DataContext is DocumentTab tab) _model.CloseTabCommand.Execute(tab);
    }

    // Runs when everything is closed and saved.
    private Action? _afterClosing;

    /// <summary>Closes the application, if the user does not want to keep it open, after running what it is given.</summary>
    internal void Restart(Action run)
    {
        _afterClosing = run;
        Close();
    }

    // What is asked

    public async Task<ProfileAnswer?> EditProfileAsync(ProfileRequest request)
    {
        var form = new ConnectionForm(request);
        using var closed = new CancellationTokenSource();
        var connects = true;
        Dialog? dialog = null;
        Button? test = null;
        test = Ui.Button(T.TestConnection, () => _ = TestAsync(), name: "TestButton");
        // A server that is not reached from here now can still be saved.
        var save = Ui.Button(T.OnlySave, () =>
        {
            if (form.Problem() is { } problem) dialog!.Say(problem);
            else
            {
                connects = false;
                dialog!.Close(true);
            }
        }, classes: "ghost", name: "OnlySaveButton");
        dialog = new Dialog(request.IsNew ? T.NewConnection : T.EditConnection, form, T.SaveAndConnect, async () => await form.TryAsync(closed.Token) ? null : "", 600)
        {
            Subtitle = T.NewConnectionText,
            Tabs = form.Tabs,
            Extra = [test, save],
        };
        var accepted = await ShowAsync(dialog);
        await closed.CancelAsync();
        return accepted ? new(form.ToProfile(), form.Secrets(), form.Saves, connects) : null;

        async Task TestAsync()
        {
            test!.IsEnabled = false;
            dialog!.Say("");
            await form.TryAsync(closed.Token);
            test.IsEnabled = true;
        }
    }

    public async Task<bool> AskSecretsAsync(string title, IReadOnlyList<NeededSecret> needed, IReadOnlyDictionary<string, string> known, bool canSave, string problem,
        Func<IReadOnlyDictionary<string, string>, bool, CancellationToken, Task<string?>> attempt)
    {
        var boxes = needed.Select((secret, i) => new TextBox { Name = i == needed.Count - 1 ? "PasswordBox" : $"PasswordBox{i}", PasswordChar = '●', Text = known.GetValueOrDefault(secret.Name, "") }).ToList();
        var save = new CheckBox { Name = "SavePasswordBox", Content = T.SavePassword, IsChecked = canSave, IsVisible = canSave };
        var content = new StackPanel { Spacing = 8 };
        for (var i = 0; i < boxes.Count; i++)
        {
            Avalonia.Automation.AutomationProperties.SetName(boxes[i], needed[i].Label);
            content.Children.AddRange([Dialog.Text(needed[i].Label), boxes[i]]);
        }
        content.Children.Add(canSave ? save : Dialog.Text(T.NoStore));
        boxes[0].AttachedToVisualTree += (_, _) => (boxes.FirstOrDefault(box => box.Text is null or "") ?? boxes[0]).Focus();
        using var cancel = new CancellationTokenSource();
        var dialog = new Dialog(title, content, T.Connect,
            () => attempt(needed.Zip(boxes).ToDictionary(pair => pair.First.Name, pair => pair.Second.Text ?? ""), save.IsChecked == true, cancel.Token))
        { Problem = problem };
        var accepted = await ShowAsync(dialog);
        if (!accepted) await cancel.CancelAsync();
        return accepted;
    }

    // A question can be asked while another window is open.
    private readonly Stack<Dialog> _dialogs = [];

    /// <summary>The one that has to be answered now.</summary>
    internal Dialog? Asking => _dialogs.TryPeek(out var last) ? last : null;

    internal async Task<bool> ShowAsync(Dialog dialog)
    {
        var focused = FocusManager?.GetFocusedElement();
        var cover = Cover(dialog);
        _dialogs.Push(dialog);
        Dispatcher.UIThread.Post(dialog.Start, DispatcherPriority.Loaded);
        try
        {
            return await dialog.Answer;
        }
        finally
        {
            _dialogs.Pop();
            Overlay.Children.Remove(cover);
            Overlay.IsVisible = Overlay.Children.Count > 0;
            focused?.Focus();
        }
    }

    public async Task<RowLink?> ChooseLinkAsync(LinkRequest request)
    {
        var chooser = new LinkChooser(request);
        using var closed = new CancellationTokenSource();
        var dialog = new Dialog(request.Title, chooser, T.ViewRows, width: 560) { Icon = IconKind.Link, Subtitle = request.Subtitle, CanAccept = false };
        chooser.Changed += () => dialog.CanAccept = chooser.Chosen != null;
        chooser.Accepted += () => dialog.Close(true);
        _ = chooser.LoadAsync(closed.Token);
        var accepted = await ShowAsync(dialog);
        await closed.CancelAsync();
        return accepted ? chooser.Chosen : null;
    }

    public async Task<string?> AskNameAsync(string title, string name)
    {
        var box = new TextBox { Text = name };
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        var dialog = new Dialog(title, box, T.Save, () => Task.FromResult(string.IsNullOrWhiteSpace(box.Text) ? T.NameNeeded : null));
        return await ShowAsync(dialog) ? box.Text!.Trim() : null;
    }

    public async Task<WriteAnswer> ConfirmWholeTableAsync(string word, string table, string sql, Connection connection, bool canUndo, Func<Task<long?>> estimate)
    {
        var count = Ui.Line("…", "metric");
        var facts = new WrapPanel { ItemSpacing = 28, LineSpacing = 8 };
        facts.Children.AddRange([
            Ui.Column(2, Ui.Text(T.RowsInCatalog, "small muted"), count),
            Ui.Column(2, Ui.Text(T.Connection, "small muted"), Ui.Line(connection.Name, "bold"), Ui.Line(connection.Address, "small mono muted"))]);
        var code = new SqlText(connection.Provider.Dialect, sql.Length > 5000 ? sql[..5000] + "\n…" : sql);
        var content = Ui.Column(14, facts, new Border { MaxHeight = 200, Child = Ui.Scroll(code) }.With("code"), Ui.Text(canUndo ? T.WholeTableInTransaction : T.WholeTableAtOnce, "ink2"));
        var answer = canUndo ? WriteAnswer.InTransaction : WriteAnswer.Yes;
        Dialog? dialog = null;
        var without = Ui.Button(T.RunWithoutTransaction, () =>
        {
            answer = WriteAnswer.Yes;
            dialog!.Close(true);
        }, classes: "quiet", name: "WithoutTransactionButton");
        dialog = new Dialog(T.NoWhere(word), content, canUndo ? T.RunInTransaction : T.Run, width: 520)
        {
            IsWarning = true,
            Icon = IconKind.TriangleAlert,
            Subtitle = word == "DELETE" ? T.DeletesAll(table) : T.ChangesAll(table),
            IsDanger = !canUndo,
            Extra = canUndo ? [without] : [],
        };
        _ = CountAsync();
        return await ShowAsync(dialog) ? answer : WriteAnswer.No;

        async Task CountAsync()
        {
            var rows = await estimate();
            count.Text = rows is { } known ? T.Around(known) : T.NotKnown;
        }
    }

    public Task<bool> ConfirmSqlAsync(string question, string sql, string action, bool isDanger, string title = "")
    {
        var text = new TextBox
        {
            Text = sql,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MaxHeight = 320,
        }.With("mono");
        Avalonia.Automation.AutomationProperties.SetName(text, "SQL");
        var content = new StackPanel { Spacing = 10, Children = { Dialog.Text(question), text } };
        return ShowAsync(new Dialog(title.Length > 0 ? title : action, content, action, width: 640) { Icon = IconKind.CodeXml, IsDanger = isDanger });
    }

    public async Task<IReadOnlyList<ParameterValue>?> AskParametersAsync(ParametersRequest request)
    {
        var form = new ParametersForm(request);
        var dialog = new Dialog(T.ParametersTitle, form, request.Action, () => Task.FromResult(form.Check()), width: 720)
        {
            Icon = IconKind.SquarePen,
            Subtitle = T.ParametersSubtitle(request.Known.Count, request.Connection, request.IsProduction),
        };
        return await ShowAsync(dialog) ? form.Values : null;
    }

    public async Task<Snippet?> EditSnippetAsync(Snippet snippet, Func<Snippet, string?> check)
    {
        var form = new SnippetForm(snippet);
        var dialog = new Dialog(snippet.Name.Length > 0 ? T.EditSnippet : T.NewSnippet, form, T.Save, () => Task.FromResult(check(form.Value)), width: 640) { Icon = IconKind.SquarePen };
        return await ShowAsync(dialog) ? form.Value : null;
    }

    public async Task<ReviewAnswer> ReviewAsync(ReviewRequest request)
    {
        const int Most = 100_000;
        var code = new SqlText(request.Dialect, request.Sql.Length > Most ? request.Sql[..Most] + "\n…" : request.Sql);
        var content = Ui.Column(15, new Border { MaxHeight = 360, Child = Ui.Scroll(code) }.With("code"));
        if (request.Note.Title is { Length: > 0 } title) content.Children.Add(Ui.Note("info", IconKind.Info, title, request.Note.Text));
        if (request.Production.Length > 0) content.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.IsProductionTitle(request.Production), T.IsProductionText));
        Dialog? dialog = null;
        var answer = ReviewAnswer.Yes;
        var open = Ui.Button(T.OpenInEditor, () =>
        {
            answer = ReviewAnswer.Open;
            dialog!.Close(true);
        }, IconKind.CodeXml, name: "OpenInEditorButton");
        dialog = new Dialog(request.Title, content, request.Action, width: 640)
        {
            Icon = IconKind.SquarePen,
            Subtitle = request.Subtitle,
            IsDanger = request.IsDanger,
            // In production, the key Enter is too easy.
            NeedsClick = request.IsDanger || request.Production.Length > 0,
            Back = T.ContinueEditing,
            Extra = [open],
        };
        return await ShowAsync(dialog) ? answer : ReviewAnswer.No;
    }

    public async Task<ExportChoice?> AskExportAsync(ExportRequest request)
    {
        var form = new ExportForm(request);
        var dialog = new Dialog(T.ExportResults, form, T.ChooseFile, () => Task.FromResult(form.Problem()), 600) { Icon = IconKind.Download, Subtitle = form.Subtitle, Extra = form.Actions };
        form.Changed = () => dialog.Accept = form.Accept;
        form.Changed();
        if (!await ShowAsync(dialog)) return null;
        form.Remember();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T.Export,
            SuggestedFileName = $"{string.Join('_', request.Name.Split(System.IO.Path.GetInvalidFileNameChars()))}.{form.Extension}",
            DefaultExtension = form.Extension,
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath() is { } path ? form.ToChoice(path) : null;
    }

    public async Task<ImportPolicy?> AskPolicyAsync(string question, bool canUndo, bool isDanger)
    {
        var policy = new PolicyBox(isScript: true, canUndo);
        var content = new StackPanel { Spacing = 10, Children = { Dialog.Text(question), policy } };
        return await ShowAsync(new Dialog(T.RunFile, content, T.Run, width: 520) { IsDanger = isDanger }) ? policy.Policy : null;
    }

    public async Task<CsvChoice?> AskCsvAsync(CsvRequest request)
    {
        using var form = new CsvForm(request);
        var dialog = new Dialog(T.ImportCsvInto(request.Name), form, T.Continue, () => Task.FromResult(form.Next()), 780) { Icon = IconKind.Upload, Extra = [form.Back] };
        form.Changed = () => (dialog.Accept, dialog.Subtitle, dialog.CanAccept, dialog.NeedsClick) = (form.Accept, form.Subtitle, form.CanAccept, form.IsLast && request.IsProduction);
        form.Changed();
        return await ShowAsync(dialog) ? form.ToChoice() : null;
    }

    public async Task CheckTransferAsync(TransferRequest request)
    {
        using var form = new TransferForm(request, _model.Connections);
        var dialog = new Dialog(T.TransferTitle, form, T.Continue, () => Task.FromResult<string?>(form.Next()), 820) { Icon = IconKind.ShieldCheck, Subtitle = T.TransferOnlyChecks, Back = T.Close, Extra = [form.Back] };
        form.Changed = () => (dialog.Accept, dialog.CanAccept) = (form.Accept, form.CanAccept);
        form.Changed();
        await ShowAsync(dialog);
    }

    public async Task<string?> PickFileAsync(string title, params IReadOnlyList<string> extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new(string.Join(", ", extensions)) { Patterns = extensions }, FilePickerFileTypes.All],
        });
        return files is [var file] ? file.TryGetLocalPath() : null;
    }

    /// <summary>Asks where to save a file.</summary>
    internal async Task<string?> PickPlaceAsync(string title, string path)
    {
        var folder = Directory.Exists(System.IO.Path.GetDirectoryName(path)) ? await StorageProvider.TryGetFolderFromPathAsync(System.IO.Path.GetDirectoryName(path)!) : null;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = System.IO.Path.GetFileName(path),
            SuggestedStartLocation = folder,
            DefaultExtension = System.IO.Path.GetExtension(path).TrimStart('.'),
            // It is asked when the copy starts, because the name can also be written.
            ShowOverwritePrompt = false,
        });
        return file?.TryGetLocalPath();
    }

    internal async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders is [var folder] ? folder.TryGetLocalPath() : null;
    }

    public Task<bool> ConfirmAsync(string question, string action) => ShowAsync(new Dialog(action, Dialog.Text(question), action) { Icon = IconKind.Info });

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        if (_model.UnsavedWork() is { } work)
        {
            e.Cancel = true;
            if (_dialogs.Count > 0 || !await ConfirmAsync(work, T.CloseAnyway))
            {
                _afterClosing = null;
                return;
            }
        }
        // What is written has to be saved, and the servers told to stop, before the window goes away.
        e.Cancel = true;
        _closing = true;
        Query.SavePlace();
        Hide();
        await _model.CloseAsync();
        _afterClosing?.Invoke();
        Close();
    }
}
