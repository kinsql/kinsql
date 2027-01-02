using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using KinSQL.Core.Editing;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>The rows of a table, a page at a time, with their filters and their changes.</summary>
internal sealed class DataPart : DockPanel, IFindingPart
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly RowsPanel _rows;
    private readonly WrapPanel _filters = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _add, _import, _filter, _refresh, _export, _stop, _discard, _review, _previous, _next;
    private readonly Icon _icon = new() { Kind = IconKind.CircleCheck };
    private readonly TextBlock _notice = Ui.Line(""), _status = Ui.Line(""), _summary = Ui.Line("", "small ink2"), _range = Ui.Line("", "mono small ink2");

    public DataPart(TableTab tab, MainWindow window)
    {
        _tab = tab;
        _rows = new(tab.Rows);
        _status.Name = "TableStatus";
        _notice.Name = "TableNotice";
        // It answers a key, and nothing else changes.
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        _range.Name = "TableRange";
        _add = Ui.Button(T.Row, AddRow, IconKind.Plus, name: "TableAddRow");
        _import = Ui.Button(T.ImportShort, () => _ = window.Model.ImportCsvAsync(tab), IconKind.Upload);
        _filter = Ui.Button(T.AddFilter, () => { }, IconKind.Plus, "ghost", "AddFilterButton");
        var ask = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ask.Opening += (_, _) => ask.Content = new FilterForm(tab, filter =>
        {
            ask.Hide();
            _ = tab.AddFilterAsync(filter);
        });
        _filter.Flyout = ask;
        _refresh = Ui.Button(T.Refresh, () => _ = tab.ReadRowsAsync(tab.Offset), IconKind.RefreshCw, name: "RefreshRowsButton");
        _export = Ui.Button(T.Export, () => _ = window.Model.ExportRowsAsync(tab), IconKind.Download);
        _stop = Ui.Button(T.Stop, () => tab.Rows.CancelCommand.Execute(null), IconKind.CircleStop, "quiet");
        _discard = Ui.Button(T.DiscardEdits, tab.Rows.DiscardEdits, IconKind.Undo2, "ghost", "DiscardRowsButton");
        _review = Ui.Button(T.ReviewChanges, Save, classes: "primary", name: "ReviewRowsButton");
        _previous = Ui.Button(T.PreviousRows, () => _ = tab.ReadRowsAsync(Math.Max(0, tab.Offset - TableTab.PageRows)), IconKind.ChevronLeft, "ghost small", "PreviousRowsButton");
        _next = Ui.Button(T.NextRows, () => _ = tab.ReadRowsAsync(tab.Offset + TableTab.PageRows), IconKind.ChevronRight, "ghost small", "NextRowsButton");

        var left = Ui.Row(8);
        if (!tab.IsView) left.Children.AddRange([_add, _import, new Border { Width = 1, Height = 20, Margin = new(5, 0) }.Paint(Border.BackgroundProperty, "Line")]);
        left.Children.AddRange([_filters, _filter]);
        Value = new() { Children = { _rows } };
        Value.Watch(_rows.Grid);
        Children.Add(new Border { Child = Ui.Spread(new Border { Child = left, ClipToBounds = true }, _stop, _refresh, _export, Value.MakeButton()) }.With("bar").Docked(Dock.Top));
        Children.Add(new Border { MinHeight = 52, Child = Ui.Spread(Ui.Row(8, _icon, _notice, _status, _summary), _range, _previous, _next, _discard, _review) }.With("foot").Docked(Dock.Bottom));
        Children.Add(Value);

        Links = new(tab, window, _rows.Grid);
        Links.Changed += Show;
        _rows.Changed += Show;
        _rows.Grid.Seen += Show;
        _rows.Grid.EditRefused += () =>
        {
            _wantsToEdit = true;
            Show();
        };
        _rows.Grid.View.HeaderPressed = column => { if (tab.Rows.IsIdle && _rows.Grid.Store is { } store) _ = tab.SortAsync(store.Columns[column].Name); };
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TableTab.Filters)) ShowFilters();
            if (e.PropertyName is nameof(TableTab.Filters) or nameof(TableTab.Details) or nameof(TableTab.Estimate) or nameof(TableTab.IsLoading)) Show();
        };
        ShowFilters();
        Show();
    }

    internal RowsPanel Rows => _rows;
    internal ValueSplit Value { get; }
    internal RowLinks Links { get; }

    public bool GoTo(WantedItem wanted)
    {
        _rows.Grid.View.Focus();
        return true;
    }

    private void AddRow()
    {
        _rows.Grid.AddRow();
        _rows.Grid.MovePage(-1_000_000);
    }

    public void Save()
    {
        _rows.Grid.CloseEditor(true);
        if (_tab.Rows.HasEdits) _ = _tab.Rows.SaveEditsAsync();
    }

    private void ShowFilters()
    {
        _filters.Children.Clear();
        foreach (var filter in _tab.Filters)
        {
            var text = filter.NeedsValue ? $"{filter.Column} {(TableRows.Sign(filter.Kind) is { Length: > 0 } sign ? sign : T.Name(filter.Kind))} {ResultGrid.Cells.OneLine(filter.Value)}" : $"{filter.Column} {T.Name(filter.Kind)}";
            var words = Ui.Line(text, "mono");
            words.MaxWidth = 260;
            var chip = new Button { Content = Ui.Row(8, Ui.Icon(IconKind.Filter), words, Ui.Icon(IconKind.X, size: 12)), Margin = new(0, 0, 8, 0) }.Named(T.RemoveFilter(text));
            ToolTip.SetTip(chip, T.RemoveFilter(text));
            chip.Click += (_, _) => _ = _tab.RemoveFilterAsync(filter);
            _filters.Children.Add(chip);
        }
    }

    private Core.Results.ResultStore? _marked;
    // Somebody tried to write in a cell while the connection only reads.
    private bool _wantsToEdit;

    private void Show()
    {
        var (rows, edits, connection) = (_tab.Rows, _tab.Rows.Selected?.Edits, _tab.Connection);
        var isIdle = rows.IsIdle && !_tab.IsLoading;
        var canWrite = connection is { CanWrite: true };
        _add.IsEnabled = isIdle && edits != null;
        ToolTip.SetTip(_add, canWrite ? rows.Selected is { EditProblem: { Length: > 0 } problem } ? problem : null : T.ReadOnly);
        ToolTip.SetShowOnDisabled(_add, true);
        _import.IsEnabled = isIdle && canWrite;
        ToolTip.SetTip(_import, canWrite ? null : T.ReadOnly);
        ToolTip.SetShowOnDisabled(_import, true);
        _filter.IsEnabled = isIdle && _tab.Details != null;
        _refresh.IsEnabled = isIdle;
        _export.IsEnabled = isIdle && rows.Selected?.Store != null;
        _stop.IsVisible = rows.IsRunning;
        _refresh.IsVisible = !rows.IsRunning;

        var grid = _rows.Grid;
        if (grid.Store is { } store && store != _marked && _tab.Details is { } details && store.Columns.Count > 0)
        {
            _marked = store;
            grid.View.Marks = Marks(details);
            Links.Show(details);
            var sorted = _tab.Order is { } order ? store.Columns.ToList().FindIndex(column => column.Name == order.Column) : -1;
            grid.View.Order = sorted < 0 ? null : (sorted, _tab.Order!.IsDescending);
        }
        else if (grid.Store == null) _marked = null;
        // The keyboard can go on from the rows that a key gave.
        if (_tab.IsFollowed && grid is { SelectedRow: < 0, Store: { RowCount: > 0 } found })
            grid.View.Select(0, Math.Max(0, found.Columns.ToList().FindIndex(column => column.Name == _tab.Filters.FirstOrDefault()?.Column)));
        _rows.Empty = _tab.Filters.Count > 0 ? (T.NoRowsTitle, T.NoRowsText) : (T.EmptyTable, canWrite && !_tab.IsView ? T.EmptyTableText : "");

        var hasEdits = edits is { Count: > 0 };
        var (notice, isProblem) = Links.Notice;
        var failed = rows.Selected is { HasProblem: true } || (rows.Selected == null && rows.Status.Length > 0);
        _discard.IsVisible = _review.IsVisible = hasEdits;
        _discard.IsEnabled = _review.IsEnabled = isIdle;
        (_icon.Kind, _icon.IsVisible) = (hasEdits ? IconKind.Pencil : failed ? IconKind.CircleAlert : IconKind.CircleCheck, hasEdits || (isIdle && rows.Status.Length > 0));
        foreach (var (name, isOn) in new[] { ("warn", hasEdits), ("bad", !hasEdits && failed), ("ok", !hasEdits && !failed) })
        {
            _icon.Classes.Set(name, isOn);
            _status.Classes.Set(name, isOn && (hasEdits || isIdle));
        }
        _status.Classes.Set("bold", hasEdits);
        _status.Text = hasEdits ? T.PendingEdits(edits!.Count) : _tab.IsLoading ? T.Loading : rows.Status;
        ToolTip.SetTip(_status, rows.Status);
        _summary.Text = hasEdits ? T.EditsSummary(edits!.Added, edits.Edited, edits.Deleted) : canWrite ? rows.Selected?.EditProblem ?? "" : _wantsToEdit ? T.EditNeedsWriting : "";

        _notice.IsVisible = notice.Length > 0;
        _status.IsVisible = _summary.IsVisible = notice.Length == 0;
        if (notice.Length > 0)
        {
            _notice.Text = notice;
            ToolTip.SetTip(_notice, notice);
            _notice.Classes.Set("bad", isProblem);
            (_icon.Kind, _icon.IsVisible) = (isProblem ? IconKind.CircleAlert : IconKind.Info, true);
            foreach (var (name, isOn) in new[] { ("warn", false), ("bad", isProblem), ("ok", false) }) _icon.Classes.Set(name, isOn);
        }

        var count = grid.Store?.RowCount ?? 0;
        var isWhole = _tab is { Offset: 0, HasMore: false };
        _range.IsVisible = count > 0;
        _range.Text = T.TableRange(_tab.Offset + 1, _tab.Offset + count, isWhole ? count : _tab.Filters.Count == 0 && _tab.Estimate is { } estimate ? Math.Max(estimate, _tab.Offset + count) : null, !isWhole);
        _previous.IsVisible = _next.IsVisible = !isWhole && count > 0;
        _previous.IsEnabled = isIdle && _tab.Offset > 0;
        _next.IsEnabled = isIdle && _tab.HasMore;
    }

    private static Dictionary<string, IconKind> Marks(TableDetails details)
    {
        var marks = new Dictionary<string, IconKind>();
        foreach (var column in details.Constraints.Where(constraint => constraint.Kind == ConstraintKind.Foreign).SelectMany(constraint => constraint.Columns)) marks[column] = IconKind.Link;
        foreach (var column in details.Constraints.Where(constraint => constraint.Kind == ConstraintKind.Primary).SelectMany(constraint => constraint.Columns)) marks[column] = IconKind.Key;
        return marks;
    }
}

/// <summary>Asks which rows to show.</summary>
internal sealed class FilterForm : UserControl
{
    private static readonly Texts T = Texts.Current;

    public FilterForm(TableTab tab, Action<RowFilter> add)
    {
        var columns = tab.Details?.Columns.Select(column => column.Name).ToArray() ?? [];
        var kinds = Enum.GetValues<FilterKind>();
        var column = Ui.Choice(columns, 0, classes: "mono");
        column.Name = "FilterColumn";
        var value = new TextBox { Name = "FilterValue" }.With("mono");
        var field = Ui.Field(T.Value, value);
        var kind = Ui.Choice([.. kinds.Select(T.Name)], 0, chosen =>
        {
            field.IsEnabled = new RowFilter("", kinds[chosen]).NeedsValue;
            value.PlaceholderText = kinds[chosen] == FilterKind.OneOf ? "1, 2, 3" : "";
        });
        kind.Name = "FilterKind";
        column.HorizontalAlignment = kind.HorizontalAlignment = HorizontalAlignment.Stretch;
        var accept = Ui.Button(T.ApplyFilter, Add, classes: "primary", name: "FilterButton");
        accept.HorizontalAlignment = HorizontalAlignment.Right;
        Content = new Border { Width = 260, Padding = new(6), Child = Ui.Column(12, Ui.Field(T.ColumnLabel, column), Ui.Field(T.Condition, kind), field, accept) };
        value.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };
        AttachedToVisualTree += (_, _) => column.Focus();

        void Add()
        {
            if (column.SelectedIndex >= 0) add(new(columns[column.SelectedIndex], kinds[kind.SelectedIndex], field.IsEnabled ? value.Text ?? "" : ""));
        }
    }
}
