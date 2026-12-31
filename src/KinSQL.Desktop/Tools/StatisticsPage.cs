using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tools;

/// <summary>How much a database takes, and which tables take it.</summary>
internal sealed class StatisticsPage(PageTab tab, MainWindow window) : ToolPage(tab, window, T.StatisticsTitle)
{
    protected override bool HasSchema => true;

    protected override async Task ReadAsync(SqlSession session, CancellationToken cancel)
    {
        var schema = Schema;
        Show(await Ask(() => session.MeasureAsync(schema, cancel)), schema);
    }

    private void Show(DatabaseStatistics found, string schema)
    {
        var isFile = Connection.Provider.IsFile;
        // In MySQL the sizes are of one database, that is the schema.
        var isWhole = found.TotalBytes != found.DataBytes + found.IndexBytes;
        var cards = new List<(string, string, string)>();
        if (found.TotalBytes is { } total) cards.Add((T.TotalSize, T.Measure(total), isFile ? T.SizeOfFile : isWhole ? T.SizeParts : T.SizeOfSchema));
        if (found.Sessions is { } sessions) cards.Add((T.Sessions, T.Count(sessions), found.ActiveSessions is { } active ? T.ActiveNow(active) : ""));
        if (found.CacheHits is { } hits) cards.Add((T.CacheHits, T.Percent(hits), T.CacheHitsText));
        if (found.FreeBytes is { } free) cards.Add((T.FreeSpace, T.Measure(free), T.FreeSpaceText));
        cards.Add((T.RowsByTable, T.Count(found.Tables.Count), T.SchemaOf(schema)));

        var figures = new Grid { ColumnSpacing = 11 };
        foreach (var (name, value, text) in cards)
        {
            figures.ColumnDefinitions.Add(new(GridLength.Star));
            figures.Children.Add(Ui.Card(Ui.Column(0, Ui.Line(name, "bold"), Ui.Line(value, "metric"), Ui.Line(text, "small muted")), 13).Named($"{name}: {value}").At(figures.ColumnDefinitions.Count - 1));
        }
        var page = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 14, Margin = new(20, 16), Children = { figures } };
        if (found.TotalBytes is > 0 and var all)
        {
            List<(string, long, string)> parts = isFile ? [(T.UsedPart, all - (found.FreeBytes ?? 0), "Chart1"), (T.FreePart, found.FreeBytes ?? 0, "Chart3")]
                : [(T.DataPart, found.DataBytes ?? 0, "Chart1"), (T.Indexes, found.IndexBytes ?? 0, "Chart2")];
            if (all - (found.DataBytes ?? 0) - (found.IndexBytes ?? 0) is > 0 and var others && !isFile) parts.Add((T.OtherPart, others, "Chart3"));
            page.Children.Add(Storage(all, parts, isWhole ? Connection.DatabaseName : schema).At(0, 1));
        }
        page.Children.Add(Tables(found, schema).At(0, 2));
        Body = new LowPage(page, 480);
    }

    private static Border Storage(long total, List<(string Name, long Bytes, string Color)> parts, string name)
    {
        var bar = new Grid { Height = 15, ColumnSpacing = 2, Margin = new(0, 12) };
        var legend = Ui.Row(24);
        foreach (var (part, bytes, color) in parts)
        {
            bar.ColumnDefinitions.Add(new(bytes, GridUnitType.Star));
            bar.Children.Add(new Border().Paint(Border.BackgroundProperty, color).At(bar.ColumnDefinitions.Count - 1));
            legend.Children.Add(Ui.Row(6, new Rectangle { Width = 8, Height = 8, RadiusX = 2, RadiusY = 2 }.Paint(Shape.FillProperty, color), Ui.Line(part, "bold"), Ui.Line($"{T.Measure(bytes)} · {T.Percent((double)bytes / total)}", "small mono ink2")));
        }
        return Ui.Card(Ui.Column(0,
            Ui.Spread(Ui.Column(0, Ui.Line(T.StorageByType, "section"), Ui.Line(T.StorageOf(name), "ink2")), Ui.Line(T.Measure(total), "mono ink2")),
            new Border { Child = bar, CornerRadius = new(3), ClipToBounds = true }, legend), 14);
    }

    private Border Tables(DatabaseStatistics found, string schema)
    {
        var hasSizes = found.Tables.Any(table => table.DataBytes != null);
        List<ListColumn<TableSize>> columns =
        [
            new(T.TableWord, "*", table => Ui.Row(9, Ui.Icon(IconKind.PanelsTopLeft, "ink2"), Ui.Line(table.Name, "bold"))),
            new(T.EstimatedRows, "150", table => Ui.Line(table.Rows is { } rows ? T.Count(rows) : "–", "mono ink2"), true),
        ];
        if (hasSizes)
        {
            columns.Add(new(T.DataPart, "145", table => Size(table.DataBytes, "mono ink2"), true));
            columns.Add(new(T.Indexes, "145", table => Size(table.IndexBytes, "mono ink2"), true));
            columns.Add(new($"{T.TotalWord} ↓", "132", table => Size(table.Total, "mono"), true));
        }
        var list = new DataList<TableSize>(T.SizesByTable, columns, "mid") { Name = "TableSizes", Opened = table => _ = Window.Model.OpenTableAsync(Connection, new(schema, table.Name, ObjectKind.Table)) };
        list.Show(found.Tables);
        var head = Ui.Spread(Ui.Column(0, Ui.Line(hasSizes ? T.SizesByTable : T.RowsByTable, "section"), Ui.Line(hasSizes ? $"{T.SchemaOf(schema)} · {T.OrderedBySize}" : T.SchemaOf(schema), "small muted")), Ui.Line(T.TableTotal(found.Tables.Count), "small mono ink2"));
        head.Margin = new(14, 12);
        var card = Ui.Card(new DockPanel
        {
            Children =
            {
                head.Docked(Dock.Top),
                new Border { Padding = new(14, 8), Child = Ui.Text(hasSizes ? T.SizesNote : T.SqliteSizesNote, "small muted") }.Docked(Dock.Bottom),
                list,
            },
        });
        card.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        return card;

        static TextBlock Size(long? bytes, string classes) => Ui.Line(bytes is { } known ? T.Measure(known) : "–", classes);
    }
}
