using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>Shows the selected tab. There is only one, whatever the number of tabs, so they cost little.</summary>
public sealed partial class QueryView : UserControl
{
    private static readonly Texts T = Texts.Current;

    private QueryTab? _tab;
    private QueryResult? _result;
    private bool _changing;
    private MainWindow? _window;
    private readonly DispatcherTimer _filtering;
    private readonly TextBlock _clock = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center }.With("mono");

    public QueryView()
    {
        InitializeComponent();
        Editor.Catalog = () => _tab?.Connection?.Catalog;
        Editor.Snippets = () => Model?.SnippetsFor(_tab?.Connection?.Provider) ?? [];
        FindBox.KeyDown += OnFindKey;
        FindBox.TextChanged += (_, _) => Find(forward: true, fromStart: true);
        // With many rows, each letter would start to look for them again.
        _filtering = new(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) =>
        {
            _filtering!.Stop();
            Results.Filter = ResultFilter.Text ?? "";
        });
        _filtering.Stop();
        ResultFilter.TextChanged += (_, _) => { _filtering.Stop(); _filtering.Start(); };
        Results.Seen += ShowRange;
        Value.Watch(Results);
        ResultActions.Children.Add(Value.MakeButton());
        Results.EditRefused += () =>
        {
            _wantsToEdit = true;
            ShowEdits();
        };
        (_clock.FontSize, _clock.LineHeight) = (21, 30);
    }

    internal MainWindow? Window
    {
        get => _window;
        set
        {
            _window = value;
            ShowKeys();
        }
    }

    private MainModel? Model => _window?.Model;

    internal void ApplySettings(Settings settings)
    {
        Editor.Apply(settings);
        Results.Apply(settings);
        ShowKeys();
    }

    private void ShowKeys()
    {
        RunKeys.Content = Ui.Key(Keys("run"));
        Plan.Keys = Keys("explain");
    }

    internal bool HasSuggestions => Editor.HasSuggestions;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext == _tab) return;
        if (_tab is { } old)
        {
            old.PropertyChanged -= OnTabChanged;
            (old.Caret, old.Scroll) = (Editor.CaretOffset, new(Editor.HorizontalOffset, Editor.VerticalOffset));
        }
        _tab = DataContext as QueryTab;
        Editor.Sql = _tab?.Document;
        if (_tab is { } tab)
        {
            tab.PropertyChanged += OnTabChanged;
            Editor.CaretOffset = Math.Min(tab.Caret, tab.Document.Text.TextLength);
            Dispatcher.UIThread.Post(() =>
            {
                if (_tab != tab) return;
                Editor.ScrollToHorizontalOffset(tab.Scroll.X);
                Editor.ScrollToVerticalOffset(tab.Scroll.Y);
            }, DispatcherPriority.Loaded);
        }
        ShowConnection();
        ShowResult();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryTab.Selected)) ShowResult();
        // While it runs, the text changes with the rows. Both are drawn together.
        else if (e.PropertyName is nameof(QueryTab.Status) or nameof(QueryTab.IsRunning))
        {
            Results.Refresh();
            if (e.PropertyName == nameof(QueryTab.IsRunning)) ShowEdits();
            ShowOutcome();
        }
        else if (e.PropertyName == nameof(QueryTab.IsPlan))
        {
            ShowEdits();
            ShowOutcome();
        }
        else if (e.PropertyName == nameof(QueryTab.Transaction)) ShowMode();
        else if (e.PropertyName is nameof(QueryTab.Connection) or nameof(QueryTab.Schema)) ShowConnection();
    }

    private void ShowResult()
    {
        if (_result != null)
        {
            _result.PropertyChanged -= OnResultChanged;
            _result.Place = Results.Place;
        }
        _wantsToEdit = false;
        // It was of the other rows.
        ResultFilter.Text = Results.Filter = "";
        _result = _tab?.Selected;
        if (_result != null) _result.PropertyChanged += OnResultChanged;
        Results.Store = _result?.Store;
        Results.Place = _result?.Place;
        FollowEdits();
        ShowOutcome();
    }

    private void OnResultChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryResult.Store))
        {
            var place = Results.Place;
            Results.Edits = null;
            Results.Store = _result?.Store;
            Results.Place = place;
            ShowEdits();
            ShowOutcome();
        }
        else if (e.PropertyName == nameof(QueryResult.Outcome)) ShowOutcome();
        else if (e.PropertyName is nameof(QueryResult.Edits) or nameof(QueryResult.EditProblem)) FollowEdits();
    }

    private RowEdits? _edits;
    // Somebody tried to write in a cell while the connection only reads.
    private bool _wantsToEdit;

    private void FollowEdits()
    {
        if (_edits != null) _edits.Changed -= ShowEdits;
        _edits = _result?.Edits;
        if (_edits != null) _edits.Changed += ShowEdits;
        Results.Edits = _edits;
        ShowEdits();
    }

    private void ShowEdits()
    {
        CheckTransferButton.IsVisible = ExportButton.IsVisible = _result?.Store != null && _tab?.Connection != null;
        // What is written while the edits are being saved would be lost.
        Results.CanEdit = _tab is { IsIdle: true };
        var canWrite = _tab?.Connection is { CanWrite: true };
        AllowButton.IsVisible = !canWrite;
        EditBar.IsVisible = _tab is { IsPlan: false, Connection: not null } && (canWrite ? _edits != null || _result is { EditProblem.Length: > 0 } : _wantsToEdit);
        EditButtons.IsVisible = _edits != null;
        var hasEdits = _edits is { Count: > 0 };
        SaveEditsButton.IsVisible = DiscardEditsButton.IsVisible = EditIcon.IsVisible = hasEdits;
        SaveEditsButton.IsEnabled = DiscardEditsButton.IsEnabled = _tab is { IsIdle: true };
        EditText.Text = !canWrite ? T.EditNeedsWriting : _edits == null ? _result?.EditProblem : hasEdits ? T.PendingEdits(_edits.Count) : T.CanEditRows;
        EditText.Classes.Set("bold", hasEdits);
        EditText.Classes.Set("muted", !hasEdits && canWrite);
        ShowRange();
    }

    // How it went

    private object? _shown;

    /// <summary>Shows the rows, or why there are none.</summary>
    private void ShowOutcome()
    {
        var isRunning = _tab is { IsQuerying: true } && _result is { Outcome: null };
        var rows = _result?.Store?.RowCount ?? 0;
        var hasColumns = _result?.Store is { Columns.Count: > 0 };
        var failure = _result?.Failure;
        var isWaiting = isRunning && rows == 0;
        if (isWaiting) _clock.Text = _tab!.RunningFor.ToString(@"hh\:mm\:ss");

        // While it runs this happens many times, and most of them nothing is different.
        var state = (_tab, _result, isWaiting, isRunning, _result?.Outcome, rows == 0, rows, _tab?.Status, _tab?.IsRunning, _tab?.IsPlan);
        if (state.Equals(_shown)) return;
        _shown = state;

        Moving.IsVisible = isRunning;
        Editor.Mark(null);
        var isMessage = _result is { HasProblem: true } && rows == 0;
        ResultTitle.Text = isMessage ? T.Messages : T.Results;
        ResultFilter.IsVisible = rows > 0;
        CopyErrorButton.IsVisible = isMessage;
        ResultBadge.Children.Clear();
        if (isRunning && rows == 0)
        {
            var badge = Ui.Badge(T.InProgress, "info", IconKind.LoaderCircle);
            ((badge.Child as StackPanel)?.Children[0] as Icon)?.Classes.Add("spin");
            ResultBadge.Children.Add(badge);
        }
        else if (isMessage && _result!.Outcome != QueryOutcome.Canceled) ResultBadge.Children.Add(Ui.Badge(T.OneError, "bad"));
        else if (hasColumns) ResultBadge.Children.Add(Ui.Badge(T.RowCount(rows)).With("mono"));

        (StatusIcon.IsVisible, StatusIcon.Kind) = (_tab is { IsRunning: false, Status.Length: > 0 }, _result is { HasProblem: true } ? IconKind.CircleAlert : IconKind.CircleCheck);
        StatusIcon.Classes.Set("bad", _result is { HasProblem: true });
        StatusIcon.Classes.Set("ok", _result is { HasProblem: false });
        StatusText.Classes.Set("ok", _result is { Outcome: QueryOutcome.Complete, HasProblem: false } && _tab is { IsRunning: false });
        // A refusal has no result, and it is not something that went well.
        if (_result == null) StatusIcon.IsVisible = false;
        if (_tab is { IsPlan: true } analyzed)
        {
            var isGood = analyzed is { Plan: not null, IsRunning: false };
            (StatusIcon.IsVisible, StatusIcon.Kind) = (isGood || analyzed.PlanProblem.Length > 0, isGood ? IconKind.CircleCheck : IconKind.CircleAlert);
            StatusIcon.Classes.Set("bad", !isGood);
            StatusIcon.Classes.Set("ok", isGood);
            StatusText.Classes.Set("ok", isGood);
        }

        Message.Content = isWaiting ? Waiting()
            : isRunning || rows > 0 ? null
            : isMessage ? Problem(_result!, failure)
            : hasColumns ? NoRows()
            : _result is { Outcome: QueryOutcome.Complete } done ? Ui.Empty(done.IsWrite ? T.StatementDone : T.NoRowsTitle, done.Message)
            : _tab is { IsRunning: false, Results.Count: 0 } ? Ui.Empty(T.NothingYet, T.NothingYetText(Keys("run"), Keys("run-all"))) : null;
        ShowRange();
    }

    private string Keys(string action) => Shortcuts.Show(_window?.Actions.FirstOrDefault(known => known.Id == action)?.Gesture);

    private Control Waiting()
    {
        (_clock.Parent as Panel)?.Children.Remove(_clock);
        var panel = Ui.Empty(T.StillWorking, T.StillWorkingText);
        panel.Children.Insert(0, _clock);
        if (_tab!.ProcessId > 0) panel.Children.Add(Ui.Text(T.ServerSession(_tab.ProcessId), "small mono muted").With("center"));
        return panel;
    }

    private Control NoRows()
    {
        var panel = Ui.Empty(T.NoRowsTitle, T.NoRowsText);
        // Under the names of the columns, that are still drawn.
        panel.Margin = new(20, 40, 20, 20);
        return panel;
    }

    private Control Problem(QueryResult result, Failure? failure)
    {
        if (failure == null) return Ui.Empty(result.Outcome == QueryOutcome.Canceled ? T.CanceledTitle : T.FailedTitle, result.Message);
        var place = PlaceOf(result, failure);
        if (place is { } marked) Editor.Mark(marked);
        var error = failure.Error;
        var title = error.Kind switch
        {
            ErrorKind.MissingColumn when error.Name.Length > 0 => T.MissingColumn(error.Name),
            ErrorKind.MissingTable when error.Name.Length > 0 => T.MissingTable(error.Name),
            ErrorKind.Syntax => T.WrongSyntax,
            _ => T.FailedTitle,
        };
        var words = new List<string>();
        if (place is { } at)
        {
            var location = Editor.Document.GetLocation(at.Start);
            words.Add(T.ErrorPlace(location.Line, location.Column));
        }
        if (result.Values != null && error.Kind == ErrorKind.Syntax) words.Add(T.ParameterPlace);
        // PostgreSQL: indeterminate_datatype
        if (result.Values != null && error.Code == "42P18") words.Add(T.ParameterNeedsType);
        if (failure.Suggestion.Length > 0) words.Add(failure.Owner.Length > 0 ? T.SimilarColumn(failure.Owner, failure.Suggestion) : T.SimilarTable(failure.Suggestion));
        var actions = Ui.Row(8);
        if (place is { } wrong)
        {
            if (failure.Suggestion.Length > 0) actions.Children.Add(Ui.Button(T.ChangeTo(failure.Suggestion), () => Correct(result, wrong, failure.Suggestion), classes: "primary", name: "CorrectButton"));
            actions.Children.Add(Ui.Button(T.GoToLine(Editor.Document.GetLocation(wrong.Start).Line), () => GoTo(wrong)));
        }
        actions.Margin = new(0, 12, 0, 0);
        var body = Ui.Column(0, Ui.Text(title, "bold"));
        if (words.Count > 0) body.Children.Add(Ui.Text(string.Join(' ', words), "ink2"));
        if (actions.Children.Count > 0) body.Children.Add(actions);
        var answer = new SelectableTextBlock { Text = error.Message + (error.Hint.Length > 0 ? $"\nHINT: {error.Hint}" : ""), TextWrapping = Avalonia.Media.TextWrapping.Wrap }.With("mono");
        body.Children.Add(Ui.Text(T.ServerAnswer, "small muted"));
        body.Children[^1].Margin = new(0, 18, 0, 6);
        body.Children.Add(new Border { Child = answer }.With("code"));
        if (error.Code.Length > 0)
        {
            var details = Ui.Details((_tab?.Connection?.Provider.Id == "postgresql" ? "SQLSTATE" : T.ErrorCode, error.Code));
            (details.MaxWidth, details.HorizontalAlignment, details.Margin) = (320, HorizontalAlignment.Left, new(0, 12, 0, 0));
            details.MinWidth = 220;
            body.Children.Add(details);
        }
        var grid = new Grid { ColumnDefinitions = new("Auto,12,*"), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Children = { new Icon { Kind = IconKind.CircleAlert, Size = 18, VerticalAlignment = VerticalAlignment.Top }.With("bad"), body.At(2) } };
        return Ui.Scroll(grid, 20);
    }

    /// <summary>Where the problem is in the text of the tab, if the statement is still there as it ran.</summary>
    private (int Start, int Length)? PlaceOf(QueryResult result, Failure failure)
    {
        if (failure.Place is not { } place || result.Start < 0) return null;
        var document = Editor.Document;
        if (result.Start + result.Sql.Length > document.TextLength || document.GetText(result.Start, result.Sql.Length) != result.Sql) return null;
        return (result.Start + place.Start, place.Length);
    }

    private void GoTo((int Start, int Length) place)
    {
        Editor.Select(place.Start, place.Length);
        Editor.ScrollToLine(Editor.Document.GetLineByOffset(place.Start).LineNumber);
        FocusEditor();
    }

    /// <summary>It only writes. The user decides when to run it.</summary>
    private void Correct(QueryResult result, (int Start, int Length) place, string name)
    {
        if (result.Failure is not { } failure || PlaceOf(result, failure) != place) return;
        Editor.Mark(null);
        Editor.Document.Replace(place.Start, place.Length, name);
        Editor.CaretOffset = place.Start + name.Length;
        FocusEditor();
    }

    private async void OnCopyError(object? sender, RoutedEventArgs e)
    {
        if (_result is not { } result || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try
        {
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, result.Failure?.Error is { } error ? $"{error.Code} {error.Message}".Trim() : result.Message);
        }
        catch (Exception)
        {
            // Another program has the clipboard open.
        }
    }

    private void ShowRange()
    {
        var (first, last, all) = Results.Range;
        var isVisible = all > 0 && _tab is not { IsPlan: true };
        RangeText.IsVisible = PageUpButton.IsVisible = PageDownButton.IsVisible = isVisible;
        if (!isVisible) return;
        RangeText.Text = Results.Filter.Length > 0 ? T.FilteredRange(first, last, all, Results.IsFilterCut) : T.Range(first, last, all);
        PageUpButton.IsEnabled = first > 1;
        PageDownButton.IsEnabled = last < all;
    }

    private void OnPageUp(object? sender, RoutedEventArgs e) => Results.MovePage(-1);
    private void OnPageDown(object? sender, RoutedEventArgs e) => Results.MovePage(1);

    private void OnFormat(object? sender, RoutedEventArgs e) => Format();

    private void OnAnalyze(object? sender, RoutedEventArgs e) => Analyze();

    /// <summary>Shows how the server runs the statement where the caret is, or what is selected.</summary>
    public void Analyze()
    {
        if (_tab is not { IsIdle: true } tab) return;
        _ = tab.AnalyzeAsync(Editor.CaretOffset, Editor.SelectedText);
    }

    internal void InsertSnippet(Snippet snippet)
    {
        if (_tab == null) return;
        Editor.InsertSnippet(snippet.Text, Editor.SelectionStart, Editor.SelectionLength);
        Editor.TextArea.Focus();
    }

    /// <summary>What is selected, or the statement where the caret is.</summary>
    internal void SaveAsSnippet()
    {
        if (_tab is not { } tab) return;
        var text = Editor.SelectionLength > 0 ? Editor.SelectedText : Suggestions.StatementAt(tab.Document, Editor.CaretOffset).Text;
        _ = Model?.NewSnippetAsync(text.Trim(), tab.Connection?.Provider.Id ?? "");
    }

    /// <summary>What is selected, or everything.</summary>
    public void Format()
    {
        if (_tab is not { } tab) return;
        var settings = Settings.Current;
        var (start, length) = Editor.SelectionLength > 0 ? (Editor.SelectionStart, Editor.SelectionLength) : (0, Editor.Document.TextLength);
        if (length > MaxFormatted)
        {
            tab.Status = T.TooLongToFormat;
            return;
        }
        var words = settings.Keywords switch { KeywordCase.Upper => WordCase.Upper, KeywordCase.Lower => WordCase.Lower, _ => WordCase.AsWritten };
        var text = Editor.Document.GetText(start, length);
        var formatted = SqlFormatter.Format(text, tab.Document.Dialect, settings.Indent, words);
        if (formatted != text) Editor.Document.Replace(start, length, formatted);
        FocusEditor();
    }

    private const int MaxFormatted = 2_000_000;

    private void OnCheckTransfer(object? sender, RoutedEventArgs e) => _ = Model?.CheckTransferAsync();

    private void OnExport(object? sender, RoutedEventArgs e) => Model?.ExportCommand.Execute(null);

    private void OnAddRow(object? sender, RoutedEventArgs e) => Results.AddRow();
    private void OnDeleteRow(object? sender, RoutedEventArgs e) => Results.DeleteRow();
    private void OnDiscardEdits(object? sender, RoutedEventArgs e) => _tab?.DiscardEdits();

    private void OnSaveEdits(object? sender, RoutedEventArgs e)
    {
        Results.CloseEditor(true);
        _ = _tab?.SaveEditsAsync();
    }

    private void ShowMode()
    {
        var connection = _tab?.Connection;
        var canWrite = connection is { CanWrite: true };
        var icon = Ui.Icon(canWrite ? IconKind.TriangleAlert : IconKind.Lock, canWrite ? "warn" : "ink2");
        ModeButton.Content = Ui.Row(8, icon, new TextBlock { Text = canWrite ? T.Writing : T.ReadOnly, VerticalAlignment = VerticalAlignment.Center }.With(canWrite ? "bold warn" : "ink2"));
        Avalonia.Automation.AutomationProperties.SetName(ModeButton, canWrite ? T.Writing : T.ReadOnly);
        ModeButton.IsVisible = connection != null;
        ModeButton.Classes.Set("on", canWrite);
        ToolTip.SetTip(ModeButton, canWrite ? T.StopWriting : T.AllowWriting);
        BeginButton.IsVisible = canWrite && _tab!.Transaction == TransactionState.None;
        ShowEdits();
    }

    private void ShowLost()
    {
        var connection = _tab?.Connection;
        var isLost = connection is { IsLost: true };
        LostBar.IsVisible = OldBadge.IsVisible = isLost;
        OldBadge.IsVisible &= _result?.Store is { RowCount: > 0 };
        // Reconnecting is what is needed. Running would only fail again.
        RunButton.IsEnabled = !isLost;
        if (!isLost) return;
        LostTitle.Text = T.LostConnection(connection!.Address);
        LostText.Text = $"{(Model?.RemembersThings == true ? T.TextIsSaved : "")} {(_tab!.Transaction == TransactionState.None ? T.NothingWasOpen : "")} {connection.Retry}".Trim();
        StopTryingButton.IsVisible = Model?.IsReconnecting(connection) == true;
        OldText.Text = T.RowsOf(_result?.Time ?? DateTimeOffset.Now);
    }

    private void OnStopTrying(object? sender, RoutedEventArgs e)
    {
        if (_tab?.Connection is { } connection) Model?.StopReconnecting(connection);
        ShowLost();
    }

    private void OnReconnect(object? sender, RoutedEventArgs e)
    {
        if (_tab?.Connection is { } connection) _ = Model?.ReconnectAsync(connection, now: true);
    }

    private void OnMode(object? sender, RoutedEventArgs e)
    {
        if (_tab?.Connection is { } connection) _ = Model?.AllowWritingAsync(connection, !connection.CanWrite);
    }

    private Connection? _connection;

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Connection.Profile)) _tab?.ShowTransactionNote();
        if (e.PropertyName is nameof(Connection.CanWrite) or nameof(Connection.Profile)) ShowConnection();
        else if (e.PropertyName is nameof(Connection.IsLost) or nameof(Connection.Retry)) ShowLost();
    }

    private void ShowConnection()
    {
        if (_connection != null) _connection.PropertyChanged -= OnConnectionChanged;
        _connection = _tab?.Connection;
        if (_connection != null) _connection.PropertyChanged += OnConnectionChanged;
        ShowMode();
        ShowLost();
        _changing = true;
        ConnectionBox.ItemsSource = Model?.Connections;
        ConnectionBox.SelectedItem = _tab?.Connection;
        var schema = _tab?.Schema ?? "";
        Editor.Schema = schema;
        SchemaBox.ItemsSource = schema.Length > 0 ? new[] { schema } : [];
        SchemaBox.SelectedItem = schema.Length > 0 ? schema : null;
        SchemaBox.IsVisible = CrumbLine.IsVisible = _tab?.Connection is { Provider.IsFile: false };
        var environment = _tab?.Connection?.Profile.Environment ?? DatabaseEnvironment.Development;
        EnvironmentBadge.IsVisible = environment != DatabaseEnvironment.Development;
        EnvironmentBadge.Classes.Set("warn", environment == DatabaseEnvironment.Production);
        EnvironmentBadge.Classes.Set("info", environment != DatabaseEnvironment.Production);
        EnvironmentText.Text = T.Name(environment);
        _changing = false;
    }

    private void OnConnectionChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!_changing && _tab is { } tab && ConnectionBox.SelectedItem is Connection connection && connection != tab.Connection) _ = tab.MoveAsync(connection, "");
    }

    private void OnSchemaChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!_changing && _tab is { } tab && SchemaBox.SelectedItem is string schema && schema != tab.Schema) _ = tab.MoveAsync(tab.Connection, schema);
    }

    private async void OnSchemasOpened(object? sender, EventArgs e)
    {
        if (_tab is not { Connection: { } connection } tab) return;
        try
        {
            if (Model == null || !await Model.ConnectAsync(connection) || connection.Catalog is not { } catalog) return;
            var schemas = await catalog.SchemasAsync();
            if (tab != _tab) return;
            _changing = true;
            SchemaBox.ItemsSource = schemas;
            SchemaBox.SelectedItem = tab.Schema.Length > 0 ? tab.Schema : null;
        }
        catch (Exception error)
        {
            tab.Status = Errors.Describe(error);
        }
        finally
        {
            _changing = false;
        }
    }

    private void OnRun(object? sender, RoutedEventArgs e) => Run();

    public void Run()
    {
        Results.CloseEditor(true);
        _ = _tab?.RunAsync(Editor.CaretOffset, Editor.SelectedText, Editor.SelectionStart);
    }

    public void RunAll()
    {
        Results.CloseEditor(true);
        if (Editor.SelectionLength > 0) Run();
        else _ = _tab?.RunAllAsync();
    }

    public void FocusEditor() => Editor.TextArea.Focus();

    public void SavePlace()
    {
        if (_tab is { } tab) tab.Caret = Editor.CaretOffset;
    }

    // Find

    public void OpenFind()
    {
        FindBar.IsVisible = true;
        if (Editor.SelectedText is { Length: > 0 and < 200 } selected && !selected.Contains('\n')) FindBox.Text = selected;
        FindBox.Focus();
        FindBox.SelectAll();
    }

    /// <returns>Whether there was something to close.</returns>
    public bool CloseFind()
    {
        if (!FindBar.IsVisible) return false;
        FindBar.IsVisible = false;
        FocusEditor();
        return true;
    }

    private void OnFindKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Find(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }

    private void OnFindNext(object? sender, RoutedEventArgs e) => Find(forward: true);
    private void OnFindPrevious(object? sender, RoutedEventArgs e) => Find(forward: false);
    private void OnFindClose(object? sender, RoutedEventArgs e) => CloseFind();

    private void Find(bool forward, bool fromStart = false)
    {
        FindText.Text = "";
        if (FindBox.Text is not { Length: > 0 } text) return;
        var document = Editor.Document;
        const StringComparison Any = StringComparison.OrdinalIgnoreCase;
        int at;
        if (forward)
        {
            var from = fromStart ? Editor.SelectionStart : Editor.SelectionStart + Editor.SelectionLength;
            at = document.IndexOf(text, from, document.TextLength - from, Any);
            if (at < 0) at = document.IndexOf(text, 0, document.TextLength, Any);
        }
        else
        {
            at = document.LastIndexOf(text, 0, Editor.SelectionStart, Any);
            if (at < 0) at = document.LastIndexOf(text, 0, document.TextLength, Any);
        }
        if (at < 0)
        {
            FindText.Text = T.NoMatches;
            return;
        }
        Editor.Select(at, text.Length);
        Editor.ScrollToLine(document.GetLineByOffset(at).LineNumber);
    }
}
