using Avalonia.Controls;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tools;

/// <summary>The tables of a schema, drawn with what joins them.</summary>
internal sealed class DiagramPage : ToolPage
{
    private readonly DiagramCanvas _canvas = new();
    private readonly TextBox _search = Ui.Search(T.SearchTables, 160);
    private readonly TextBlock _zoom = Ui.Line("100%", "small mono");
    private readonly TextBlock _count = Ui.Line("", "small mono");
    private readonly ContentControl _chosen = new();
    private readonly ListBox _links;
    private readonly Control _page;
    private SchemaModel _model = new([], []);
    private bool _showing;

    public DiagramPage(PageTab tab, MainWindow window) : base(tab, window, T.Page(PageKind.Diagram), T.DiagramCrumb)
    {
        _search.Name = "TableSearch";
        _search.TextChanged += (_, _) => Find(false);
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            e.Handled = true;
            Find(true);
        };
        var zoom = new Border
        {
            Height = 33,
            Child = Ui.Row(0, Zoom(T.ZoomOut, IconKind.Minus, () => _canvas.ZoomTo(_canvas.Zoom / 1.25)), Middle(), Zoom(T.ZoomIn, IconKind.Plus, () => _canvas.ZoomTo(_canvas.Zoom * 1.25))),
        }.With("card");
        Actions.Children.AddRange([_search, zoom, Ui.Button(T.FitAll, () => _canvas.Fit(), IconKind.Maximize, name: "FitButton")]);

        _canvas.Zoomed += () => _zoom.Text = $"{_canvas.Zoom * 100:0}%";
        _canvas.Chosen += ShowChosen;
        _canvas.Opened += Open;
        _links = new ListBox
        {
            ItemTemplate = Ui.Template<ModelLink>(link =>
            {
                var line = Ui.Row(9, Ui.Icon(IconKind.Link), Ui.Line(NameOf(link)));
                ToolTip.SetTip(line, link.Name);
                return line;
            }),
        }.With("nav").Named(T.RelationsOfSchema);
        _links.Name = "Relations";
        _links.SelectionChanged += (_, _) =>
        {
            if (_showing || _links.SelectedItem is not ModelLink link) return;
            _canvas.Select(link, null);
            _canvas.Reveal(link.Table);
        };
        var title = Ui.Text(T.RelationsOfSchema, "bold");
        title.Margin = new(15, 4, 15, 8);
        var aside = new Border
        {
            Child = new DockPanel { Children = { _chosen.Docked(Dock.Top), title.Docked(Dock.Top), new Border { Padding = new(15, 0, 15, 10), Child = _links } } },
        }.With("aside");
        var foot = new Border
        {
            Child = Ui.Spread(Ui.Row(8, Key("PK", true), Ui.Line(T.PrimaryKeyWord), Ui.Line("·"), Key("FK", false), Ui.Line(T.ForeignKeyWord)), _count),
        }.With("foot");
        _page = new DockPanel { Children = { aside.Docked(Dock.Right), foot.Docked(Dock.Bottom), _canvas } };

        static Button Zoom(string text, IconKind icon, Action run)
        {
            var button = Ui.Button(text, run, icon, "ghost sq");
            (button.Height, button.CornerRadius) = (31, new(0));
            return button;
        }

        Border Middle()
        {
            _zoom.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            var reset = new Button { Content = _zoom, Height = 31, Width = 50, Padding = new(0), CornerRadius = new(0), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center }.With("ghost").Named(T.ZoomReset);
            ToolTip.SetTip(reset, T.ZoomReset);
            reset.Click += (_, _) => _canvas.ZoomTo(1);
            return new Border { Child = reset, BorderThickness = new(1, 0) }.Paint(Border.BorderBrushProperty, "Line");
        }
    }

    protected override bool HasSchema => true;

    private static Border Key(string text, bool isPrimary)
    {
        var word = Ui.Line(text, "mono");
        word.FontSize = 10;
        return new Border { Child = word.Paint(TextBlock.ForegroundProperty, isPrimary ? "AccentInk" : "Ink2"), Padding = new(4, 0), Height = 17, CornerRadius = new(3) }.Paint(Border.BackgroundProperty, isPrimary ? "AccentSoft" : "NeutralSoft");
    }

    private string NameOf(ModelLink link) => $"{Full(link.Target.Schema, link.Target.Table)} → {link.Table}";

    private string Full(string schema, string table) => schema.Length == 0 || schema == Schema ? table : $"{schema}.{table}";

    protected override async Task ReadAsync(SqlSession session, CancellationToken cancel)
    {
        var schema = Schema;
        var before = _canvas.Table?.Name;
        _model = await Ask(() => session.ReadModelAsync(schema, cancel));
        if (_model.Tables.Count == 0)
        {
            Body = Ui.Empty(T.NoTablesHere);
            return;
        }
        _canvas.Show(_model);
        _count.Text = $"{T.TableTotal(_model.Tables.Count)} · {T.RelationTotal(_model.Links.Count)}";
        _showing = true;
        _links.ItemsSource = _model.Links.OrderBy(link => link.Target.Table, StringComparer.OrdinalIgnoreCase).ThenBy(link => link.Table, StringComparer.OrdinalIgnoreCase).ToList();
        _showing = false;
        Body = _page;
        if (_model.Tables.FirstOrDefault(table => table.Name == before) is { } again) _canvas.Select(null, again);
        else if (_links.Items.FirstOrDefault() is ModelLink first) _canvas.Select(first, null);
        ShowChosen();
    }

    private void Open(ModelTable table) => _ = Window.Model.OpenTableAsync(Connection, new(Schema, table.Name, ObjectKind.Table));

    /// <param name="next">The one after the table that is selected.</param>
    private void Find(bool next)
    {
        var written = (_search.Text ?? "").Trim();
        if (written.Length == 0) return;
        var found = _model.Tables.Where(table => table.Name.Contains(written, StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(table => table.Name.StartsWith(written, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _search.Classes.Set("wrong", found.Count == 0);
        if (found.Count == 0) return;
        var table = found[next && _canvas.Table is { } now ? (found.IndexOf(now) + 1) % found.Count : 0];
        _canvas.Select(null, table);
        _canvas.Reveal(table.Name);
    }

    private void ShowChosen()
    {
        _showing = true;
        _links.SelectedItem = _canvas.Link;
        if (_canvas.Link != null) _links.ScrollIntoView(_canvas.Link);
        _showing = false;
        var (link, table) = (_canvas.Link, _canvas.Table);
        var body = Ui.Column(12);
        if (link != null)
        {
            body.Children.Add(Ui.Column(0, Ui.Row(8, Ui.Icon(IconKind.Link, "accent"), Ui.Line(T.ForeignKeyWord, "bold")), Tip(link.Name)));
            var many = link.IsUnique ? "1" : "N";
            body.Children.Add(Ui.Card(Ui.Column(0,
                new Border { Padding = new(11, 9), BorderThickness = new(0, 0, 0, 1), Child = Ui.Column(0, Ui.Row(5, Ui.Line(T.ReferencedTableLong, "muted"), Key("1", true)), Side(Full(link.Target.Schema, link.Target.Table), link.Target.Columns)) }.Paint(Border.BorderBrushProperty, "Line"),
                new Border { Padding = new(11, 9), Child = Ui.Column(0, Ui.Row(5, Ui.Line(T.DependentTable, "muted"), Key(many, true)), Side(link.Table, link.Columns)) })));
            body.Children.Add(Ui.Details((T.Cardinality, link.IsUnique ? T.OneToOne : T.OneToMany), (T.OnUpdate, link.Target.OnUpdate), (T.OnDelete, link.Target.OnDelete)));
        }
        else if (table != null)
        {
            body.Children.Add(Ui.Row(8, Ui.Icon(IconKind.PanelsTopLeft, "accent"), Ui.Line(table.Name, "bold")));
            body.Children.Add(Ui.Details((T.ColumnsWord, T.Count(table.Columns.Count)), (T.ReferencesOut, T.TableTotal(_model.Links.Where(known => known.Table == table.Name).Select(known => known.Target.Table).Distinct().Count())), (T.ReferencesIn, T.TableTotal(_model.Links.Where(known => known.Target.Table == table.Name).Select(known => known.Table).Distinct().Count()))));
            var open = Ui.Button(T.OpenTableAction, () => Open(table), IconKind.ExternalLink, name: "OpenTableButton");
            open.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            body.Children.Add(open);
        }
        if (_model.Links.Count == 0) body.Children.Add(Ui.Text(T.NoRelations, "muted"));
        var under = new Border { Padding = new(15), Child = body };
        _chosen.Content = Ui.Column(0, new Border { Child = Ui.Column(0, Ui.Line(T.Inspector, "section"), Ui.Line(link != null ? T.SelectedRelation : table != null ? T.SelectedTable : T.NothingSelected, "muted")) }.With("sec"), under);

        static TextBlock Tip(string text)
        {
            var line = Ui.Line(text, "small mono ink2");
            ToolTip.SetTip(line, text);
            return line;
        }

        static TextBlock Side(string table, IReadOnlyList<string> columns) => Ui.Text(columns.Count == 1 ? $"{table}.{columns[0]}" : $"{table} ({string.Join(", ", columns)})", "mono");
    }
}
