using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>Shows the selected tab. There is only one, whatever the number of tabs, so they cost little.</summary>
public sealed partial class QueryView : UserControl
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private QueryTab? _tab;
    private QueryResult? _result;
    private bool _changing;

    public QueryView()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => Results.Refresh();
        Editor.Catalog = () => _tab?.Connection?.Catalog;
        FindBox.KeyDown += OnFindKey;
        FindBox.TextChanged += (_, _) => Find(forward: true, fromStart: true);
    }

    public MainModel? Model { get; set; }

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
        ShowRunning();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryTab.Selected)) ShowResult();
        else if (e.PropertyName == nameof(QueryTab.IsRunning)) ShowRunning();
        else if (e.PropertyName is nameof(QueryTab.Connection) or nameof(QueryTab.Schema)) ShowConnection();
    }

    private void ShowRunning()
    {
        if (_tab is { IsRunning: true }) _refresh.Start();
        else _refresh.Stop();
        Results.Refresh();
    }

    private void ShowResult()
    {
        if (_result != null)
        {
            _result.PropertyChanged -= OnResultChanged;
            _result.Place = Results.Place;
        }
        _result = _tab?.Selected;
        if (_result != null) _result.PropertyChanged += OnResultChanged;
        Results.Store = _result?.Store;
        Results.Place = _result?.Place;
    }

    private void OnResultChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryResult.Store)) Results.Store = _result?.Store;
    }

    private void ShowConnection()
    {
        _changing = true;
        ConnectionBox.ItemsSource = Model?.Connections;
        ConnectionBox.SelectedItem = _tab?.Connection;
        var schema = _tab?.Schema ?? "";
        Editor.Schema = schema;
        SchemaBox.ItemsSource = schema.Length > 0 ? new[] { schema } : [];
        SchemaBox.SelectedItem = schema.Length > 0 ? schema : null;
        SchemaBox.IsVisible = _tab?.Connection is { Provider.IsFile: false };
        var environment = _tab?.Connection?.Profile.Environment ?? DatabaseEnvironment.Development;
        EnvironmentBadge.IsVisible = environment != DatabaseEnvironment.Development;
        EnvironmentBadge.Classes.Set("danger", environment == DatabaseEnvironment.Production);
        EnvironmentText.Text = Localization.Texts.Current.Name(environment);
        _changing = false;
    }

    private void OnConnectionChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!_changing && _tab is { } tab && ConnectionBox.SelectedItem is Connection connection) tab.Connection = connection;
    }

    private void OnSchemaChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!_changing && _tab is { } tab && SchemaBox.SelectedItem is string schema) tab.Schema = schema;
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
    private void OnRunAll(object? sender, RoutedEventArgs e) => RunAll();

    public void Run() => _ = _tab?.RunAsync(Editor.CaretOffset, Editor.SelectedText);
    public void RunAll() => _ = _tab?.RunAllAsync();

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
            FindText.Text = Localization.Texts.Current.NoMatches;
            return;
        }
        Editor.Select(at, text.Length);
        Editor.ScrollToLine(document.GetLineByOffset(at).LineNumber);
    }
}
