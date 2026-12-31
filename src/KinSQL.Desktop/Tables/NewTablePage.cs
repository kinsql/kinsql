using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using KinSQL.Core.Connections;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>The form of a new table. What will run is always at its side.</summary>
internal sealed class NewTablePage : UserControl, IPage
{
    private const string Shape = "*,136,62,58,130,40";
    private static readonly Texts T = Texts.Current;

    private readonly NewTableTab _tab;
    private readonly MainWindow _window;
    private readonly StackPanel _rows = new();
    private readonly Border _foreign = new Border().With("card");
    private readonly SqlText _sql;
    private readonly Border _code;
    private readonly TextBlock _missing = Ui.Text(T.NewTableMissing, "muted");
    private readonly Button _create;
    private readonly ComboBox _schema = Ui.Choice([], -1);
    private NewColumn? _selected;
    private IReadOnlyList<string> _tables = [];

    public NewTablePage(NewTableTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var connection = tab.Connection!;
        var writer = connection.Provider.Tables;
        _sql = new(connection.Provider.Dialect) { Name = "NewTableSql", FontSize = 11 };
        _code = new Border { Child = _sql }.With("code");
        _create = Ui.Button(T.CreateTable, () => _ = CreateAsync(), classes: "primary", name: "CreateTableButton");
        var head = new TableHead(tab, window);
        head.Actions.Children.AddRange([Ui.Button(T.DiscardEdits, () => _ = window.Model.CloseTabAsync(tab), classes: "ghost"), _create]);

        var name = new TextBox { Name = "NewTableName", Text = tab.Name }.With("mono");
        name.TextChanged += (_, _) => Set(() => tab.Name = name.Text ?? "");
        var comment = new TextBox { Name = "NewTableComment", Text = tab.Comment };
        comment.TextChanged += (_, _) => Set(() => tab.Comment = comment.Text ?? "");
        _schema.Name = "NewTableSchema";
        _schema.HorizontalAlignment = HorizontalAlignment.Stretch;
        _schema.ItemsSource = new[] { tab.Schema };
        _schema.SelectedIndex = 0;
        _schema.SelectionChanged += (_, _) =>
        {
            if (_schema.SelectedItem is not string schema || schema == tab.Schema) return;
            tab.Schema = schema;
            Set(() => { });
            _ = ReadTablesAsync();
        };
        var names = new Grid { ColumnDefinitions = new(connection.Provider.IsFile ? "0,0,*" : "150,12,*"), Children = { Ui.Field(T.NameLabel, name).At(2) } };
        if (!connection.Provider.IsFile) names.Children.Add(Ui.Field(T.Schema, _schema));

        var header = new Grid { ColumnDefinitions = new(Shape), Height = 32 };
        string[] titles = [T.ColumnLabel, T.Type, T.Key, "NULL", T.Default, ""];
        for (var i = 0; i < titles.Length; i++) header.Children.Add(new Border { Padding = new(12, 0), Child = Ui.Line(titles[i], "bold ink2 small") }.At(i));
        var add = Ui.Button(T.AddColumn, AddColumn, IconKind.Plus, "ghost", "NewTableAddColumn");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new(8, 6);
        var columns = Ui.Column(0, new Border { Child = header, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BackgroundProperty, "SurfaceApp").Paint(Border.BorderBrushProperty, "Line"), _rows, add);
        columns.MinWidth = 620;

        var form = Ui.Column(16, names);
        if (writer.HasComments) form.Children.Add(Ui.Field(T.Comment, comment));
        form.Children.AddRange([Ui.Card(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = columns }), _foreign]);

        var copy = Ui.Button(T.Copy, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_sql.Sql), IconKind.Copy, "sq");
        var side = Ui.Column(0, new Border { Child = Ui.Column(12, Ui.Spread(Ui.Line(T.SqlToRun, "section"), copy), _code, _missing) }.With("sec"));
        if (!writer.IndexesForeignKeys) side.Children.Add(new Border { Child = Ui.Note("info", IconKind.Info, T.ForeignNotIndexed(connection.Provider.Name), T.ForeignNotIndexedText) }.With("sec"));
        var aside = new Border { Child = Ui.Scroll(side) }.With("aside").Paint(Border.BackgroundProperty, "SurfaceSubtle");
        aside.Width = 372;
        // The form comes first.
        SizeChanged += (_, e) => aside.Width = Math.Clamp(e.NewSize.Width - 480, 180, 372);
        var foot = new ChangeFoot(tab, new Panel()) { IsVisible = false };
        tab.PropertyChanged += (_, _) =>
        {
            foot.IsVisible = tab.Message.Length > 0;
            _create.IsEnabled = CanCreate();
        };
        tab.Follow(connection, Show);
        var scroll = Ui.Scroll(form);
        scroll.Padding = new(19, 18);
        Content = new DockPanel { Children = { head.Docked(Dock.Top), foot.Docked(Dock.Bottom), aside.Docked(Dock.Right), scroll } };
        ToolTip.SetShowOnDisabled(_create, true);
        ShowRows();
        Show();
        AttachedToVisualTree += (_, _) => { if (tab.Name.Length == 0) Avalonia.Threading.Dispatcher.UIThread.Post(() => name.Focus(), Avalonia.Threading.DispatcherPriority.Loaded); };
        _ = ReadTablesAsync();
    }

    public void Shown() { }

    private bool CanCreate() => _tab is { IsWorking: false, Connection.CanWrite: true } && _tab.Statements() != null;

    private async Task ReadTablesAsync()
    {
        if (_tab.Connection is not { } connection) return;
        try
        {
            if (!connection.IsConnected || connection.Catalog is not { } catalog) return;
            if (!connection.Provider.IsFile && _schema.ItemCount <= 1)
            {
                var schemas = await catalog.SchemasAsync();
                if (schemas.Contains(_tab.Schema))
                {
                    _schema.ItemsSource = schemas;
                    _schema.SelectedItem = _tab.Schema;
                }
            }
            _tables = [.. (await catalog.ObjectsAsync(_tab.Schema)).Where(item => item.Kind == ObjectKind.Table).Select(item => item.Name)];
            ShowForeign();
        }
        catch (Exception error)
        {
            _tab.Message = Errors.Describe(error);
        }
    }

    private void Set(Action change)
    {
        change();
        _tab.Changed();
        Show();
    }

    private void Show()
    {
        var statements = _tab.Statements();
        _sql.Sql = statements == null ? "" : string.Join("\n\n", statements.Select(statement => statement + ";"));
        _code.IsVisible = statements != null;
        _missing.IsVisible = statements == null;
        _create.IsEnabled = CanCreate();
        ToolTip.SetTip(_create, _tab.Connection is { CanWrite: true } ? null : T.ReadOnly);
    }

    private void AddColumn()
    {
        var column = new NewColumn(new("", _tab.Connection!.Provider.Tables.Types[0]));
        _tab.Columns.Add(column);
        Set(() => { });
        ShowRows();
        Select(column);
        (((Border)_rows.Children[^1]).Child as Grid)?.Children.OfType<Border>().Select(cell => cell.Child).OfType<TextBox>().FirstOrDefault()?.Focus();
    }

    private void ShowRows()
    {
        _rows.Children.Clear();
        foreach (var column in _tab.Columns) _rows.Children.Add(RowOf(column));
        Select(_selected != null && _tab.Columns.Contains(_selected) ? _selected : _tab.Columns.FirstOrDefault());
    }

    private void Select(NewColumn? column)
    {
        _selected = column;
        for (var i = 0; i < _rows.Children.Count; i++)
        {
            ((Border)_rows.Children[i]).Paint(Border.BackgroundProperty, _tab.Columns[i] == column ? "AccentSoft" : "Surface");
        }
        ShowForeign();
    }

    private Border RowOf(NewColumn column)
    {
        var number = _tab.Columns.IndexOf(column);
        var name = new TextBox { Text = column.Column.Name, Name = $"NewColumnName{number}" }.With("mono cell").Named(T.ColumnLabel);
        name.TextChanged += (_, _) => Set(() => column.Column = column.Column with { Name = (name.Text ?? "").Trim() });
        var type = new TypeBox(_tab.Connection!.Provider.Tables.Types, column.Column.Type, value => Set(() => column.Column = column.Column with { Type = value }));
        type.Box.With("cell").Name = $"NewColumnType{number}";
        var value = new TextBox { Text = column.Column.IsAuto ? "identity" : column.Column.Default, IsReadOnly = column.Column.IsAuto, Name = $"NewColumnDefault{number}" }.With("mono cell").Named(T.Default);
        value.TextChanged += (_, _) => { if (!column.Column.IsAuto) Set(() => column.Column = column.Column with { Default = (value.Text ?? "").Trim() }); };
        var nullable = Ui.Check("", column.Column.IsNullable, isOn => Set(() => column.Column = column.Column with { IsNullable = isOn })).Named(T.AllowsNull);
        nullable.IsEnabled = !column.Column.IsPrimary;

        var isForeign = column.IsForeign;
        var key = new Button { Content = column.Column.IsPrimary ? Ui.Badge("PK", "info key") : isForeign ? Ui.Badge("FK", "key") : Ui.Line("–", "muted"), Name = $"NewColumnKey{number}", Width = 46 }.With("ghost small").Named(T.Key);
        key.Flyout = Menu(
            (T.Name(ConstraintKind.Primary), IconKind.Key, () => SetKey(column, true, false), true),
            (T.Name(ConstraintKind.Foreign), IconKind.Link, () => SetKey(column, false, true), true),
            (T.NoKey, IconKind.Minus, () => SetKey(column, false, false), true));
        var more = new Button { Content = Ui.Icon(IconKind.EllipsisVertical) }.With("ghost small").Named(T.MoreAbout(column.Column.Name));
        more.Flyout = Menu(
            (column.Column.IsAuto ? T.NotAutomatic : T.MakeAutomatic, IconKind.RefreshCw, () => Rebuild(() => column.Column = column.Column with { IsAuto = !column.Column.IsAuto, Default = "", IsNullable = false }), column.Column.IsPrimary),
            (T.MoveUp, IconKind.ArrowUp, () => Move(column, -1), number > 0),
            (T.MoveDown, IconKind.ArrowDown, () => Move(column, 1), number < _tab.Columns.Count - 1),
            (T.RemoveColumn, IconKind.Trash2, () => Rebuild(() => _tab.Columns.Remove(column)), _tab.Columns.Count > 1));

        var grid = new Grid { ColumnDefinitions = new(Shape), MinHeight = 38, Children = { Cell(name, 0), Cell(type, 1), Cell(key, 2, 8), Cell(nullable, 3, 12), Cell(value, 4), Cell(more, 5, 4) } };
        var row = new Border { Child = grid, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, "LineSoft");
        row.GotFocus += (_, _) => { if (_selected != column) Select(column); };
        row.AddHandler(PointerPressedEvent, (_, _) => { if (_selected != column) Select(column); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return row;
    }

    private static Border Cell(Control control, int at, double padding = 0)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = control, Padding = new(padding, 0), BorderThickness = new(0, 0, at < 5 ? 1 : 0, 0) }.Paint(Border.BorderBrushProperty, "LineSoft").At(at);
    }

    private static MenuFlyout Menu(params ReadOnlySpan<(string Text, IconKind Icon, Action Run, bool IsEnabled)> items)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var (text, icon, run, isEnabled) in items) menu.Items.Add(Ui.Item(text, icon, run, isEnabled, isDanger: icon == IconKind.Trash2));
        return menu;
    }

    private void Rebuild(Action change)
    {
        Set(change);
        ShowRows();
    }

    internal void SetKey(NewColumn column, bool isPrimary, bool isForeign) => Rebuild(() =>
    {
        _selected = column;
        column.Column = column.Column with { IsPrimary = isPrimary, IsNullable = !isPrimary && column.Column.IsNullable, IsAuto = isPrimary && column.Column.IsAuto };
        column.IsForeign = isForeign;
    });

    private void Move(NewColumn column, int by) => Rebuild(() =>
    {
        var at = _tab.Columns.IndexOf(column);
        _tab.Columns.RemoveAt(at);
        _tab.Columns.Insert(at + by, column);
    });

    private void ShowForeign()
    {
        _foreign.IsVisible = _selected is { IsForeign: true };
        if (_selected is not { IsForeign: true } column) return;
        var target = Ui.Choice(_tables, _tables.ToList().IndexOf(column.Table), classes: "mono");
        target.Name = "NewTableTarget";
        var other = Ui.Choice(column.TargetColumn.Length > 0 ? [column.TargetColumn] : [], 0, classes: "mono");
        other.Name = "NewTableTargetColumn";
        target.SelectionChanged += (_, _) => _ = ReadColumnsAsync(true);
        other.SelectionChanged += (_, _) => { if (other.SelectedItem is string chosen && chosen != column.TargetColumn) Set(() => column.TargetColumn = chosen); };
        var onUpdate = Ui.Choice(TableWriter.Actions, TableWriter.Actions.ToList().IndexOf(column.OnUpdate), chosen => Set(() => column.OnUpdate = TableWriter.Actions[chosen]), "mono");
        var onDelete = Ui.Choice(TableWriter.Actions, TableWriter.Actions.ToList().IndexOf(column.OnDelete), chosen => Set(() => column.OnDelete = TableWriter.Actions[chosen]), "mono");
        foreach (var box in new[] { target, other, onUpdate, onDelete }) box.HorizontalAlignment = HorizontalAlignment.Stretch;
        var fields = new Grid
        {
            ColumnDefinitions = new("*,12,*,12,*,12,*"),
            Children = { Ui.Field(T.ReferencedTable, target), Ui.Field(T.ColumnLabel, other).At(2), Ui.Field(T.OnUpdate, onUpdate).At(4), Ui.Field(T.OnDelete, onDelete).At(6) },
        };
        var form = Ui.Column(12, Ui.Spread(Ui.Line(T.ForeignKeyOf(column.Column.Name), "section"), Ui.Icon(IconKind.Link, "ink2")), fields);
        if (!_tab.Connection!.Provider.Tables.IndexesForeignKeys) form.Children.Add(Ui.Check(T.MakeIndexOn(column.Column.Name), column.HasIndex, isOn => Set(() => column.HasIndex = isOn)));
        _foreign.Child = new Border { Padding = new(14), Child = form };
        if (column.Table.Length > 0) _ = ReadColumnsAsync(false);

        async Task ReadColumnsAsync(bool isNew)
        {
            if (target.SelectedItem is not string table || _tab.Connection?.Catalog is not { } catalog) return;
            try
            {
                var info = await catalog.TableAsync(_tab.Schema, table);
                if (target.SelectedItem as string != table) return;
                var chosen = isNew ? info.Keys.FirstOrDefault(key => key.IsPrimary)?.Columns[0] ?? "" : column.TargetColumn;
                if (isNew) Set(() => (column.Table, column.TargetColumn) = (table, chosen));
                other.ItemsSource = info.Columns.Select(item => item.Name).ToList();
                other.SelectedItem = chosen.Length > 0 ? chosen : null;
            }
            catch (Exception error)
            {
                _tab.Message = Errors.Describe(error);
            }
        }
    }

    private async Task CreateAsync()
    {
        if (!await _tab.CreateAsync()) return;
        _tab.Done();
        await _window.Model.TableCreatedAsync(_tab);
    }
}
