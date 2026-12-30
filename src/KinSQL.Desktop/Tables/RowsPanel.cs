using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Queries;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Results;

namespace KinSQL.Desktop.Tables;

/// <summary>Shows the rows that a tab read, or why there are none.</summary>
internal sealed class RowsPanel : Panel
{
    private static readonly Texts T = Texts.Current;

    private readonly QueryTab _tab;
    private readonly ContentControl _message = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ProgressBar _moving = new ProgressBar { IsIndeterminate = true, Height = 4, MinHeight = 4, VerticalAlignment = VerticalAlignment.Top, IsVisible = false }.Paint(ProgressBar.ForegroundProperty, "AccentInk").Paint(BackgroundProperty, "NeutralSoft");
    private QueryResult? _result;
    private RowEdits? _edits;

    public RowsPanel(QueryTab tab)
    {
        _tab = tab;
        Children.AddRange([Grid, _message, _moving]);
        tab.PropertyChanged += OnTabChanged;
        Follow();
    }

    public ResultGrid Grid { get; } = new();

    /// <summary>The rows, their changes or what is being done are different.</summary>
    public event Action? Changed;

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryTab.Selected)) Follow();
        else if (e.PropertyName is nameof(QueryTab.Status) or nameof(QueryTab.IsRunning))
        {
            Grid.Refresh();
            Show();
        }
    }

    private void Follow()
    {
        if (_result != null) _result.PropertyChanged -= OnResultChanged;
        _result = _tab.Selected;
        if (_result != null) _result.PropertyChanged += OnResultChanged;
        FollowEdits(null);
        Grid.Store = _result?.Store;
        FollowEdits(_result?.Edits);
        Show();
    }

    private void OnResultChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryResult.Store))
        {
            var place = Grid.Place;
            FollowEdits(null);
            Grid.Store = _result?.Store;
            Grid.Place = place;
        }
        else if (e.PropertyName == nameof(QueryResult.Edits)) FollowEdits(_result?.Edits);
        Show();
    }

    private void FollowEdits(RowEdits? edits)
    {
        if (_edits != null) _edits.Changed -= Show;
        _edits = edits;
        if (_edits != null) _edits.Changed += Show;
        Grid.Edits = edits;
    }

    private void Show()
    {
        Grid.CanEdit = _tab.IsIdle;
        var isRunning = _tab.IsRunning;
        var rows = (_result?.Store?.RowCount ?? 0) + (_edits?.Added ?? 0);
        _moving.IsVisible = isRunning;
        _message.Content = rows > 0 || isRunning || _result == null ? null
            : _result.HasProblem ? Ui.Empty(_result.Outcome == QueryOutcome.Canceled ? T.CanceledTitle : T.FailedTitle, _result.Failure?.Error.Message ?? _result.Message)
            : _result.Outcome == null ? null : Nothing();
        // Without rows, the grid behind still has the menu to add one.
        _message.IsHitTestVisible = _result is { HasProblem: true };
        Changed?.Invoke();
    }

    /// <summary>What is said when the table has no rows.</summary>
    public (string Title, string Text) Empty { get; set; }

    private StackPanel Nothing()
    {
        var panel = Ui.Empty(Empty.Title, Empty.Text);
        panel.Margin = new(20, 40, 20, 20);
        return panel;
    }
}
