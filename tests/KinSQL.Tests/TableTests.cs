using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The tab of a table: its rows, its structure and what changes them.</summary>
[Collection("window")]
public sealed class TableTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _database;

    public TableTests()
    {
        Directory.CreateDirectory(_folder);
        _database = Path.Combine(_folder, "comercio.db");
        Execute("""
            CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL);
            CREATE TABLE pedidos (id INTEGER PRIMARY KEY AUTOINCREMENT, cliente_id INTEGER NOT NULL REFERENCES clientes (id), estado TEXT NOT NULL DEFAULT 'Pendiente' CHECK (estado <> ''), total REAL, creado_en DATETIME DEFAULT CURRENT_TIMESTAMP);
            CREATE INDEX pedidos_estado_idx ON pedidos (estado, creado_en DESC);
            CREATE TABLE vacia (id INTEGER PRIMARY KEY, nota TEXT);
            CREATE VIEW ventas AS SELECT estado, sum(total) AS vendido FROM pedidos GROUP BY estado;
            INSERT INTO clientes VALUES (1, 'Lucía Torres'), (2, 'Mateo Ruiz');
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2500)
            INSERT INTO pedidos SELECT i, 1 + i % 2, CASE i % 3 WHEN 0 THEN 'Entregado' WHEN 1 THEN 'Enviado' ELSE 'Pendiente' END, i / 4.0, '2026-12-01 10:00' FROM n;
            """);
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(new Profile { Id = "shop", Name = "Comercio local", Provider = "sqlite", Database = _database, Environment = DatabaseEnvironment.Development });
    }

    public void Dispose() => Finding.Delete(_folder);

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private long Count(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private Task InTable(string table, TablePart part, bool canWrite, Func<MainWindow, TableTab, TablePage, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        window.Model.Settings.Theme = ColorTheme.Light;
        try
        {
            var model = window.Model;
            await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
            if (canWrite) await model.AllowWritingAsync(model.Connections[0], true);
            var tab = await OpenAsync(window, table, part);
            await use(window, tab, (TablePage)window.Page.Content!);
        }
        finally
        {
            await window.Model.CloseAsync();
            Settings.Current = new();
        }
        return true;
    }, TestContext.Current.CancellationToken);

    private static async Task<TableTab> OpenAsync(MainWindow window, string table, TablePart part)
    {
        var item = (await window.Model.Connections[0].Catalog!.ObjectsAsync("main")).Single(item => item.Name == table);
        await window.Model.OpenTableAsync(window.Model.Connections[0], item, part);
        Dispatcher.UIThread.RunJobs();
        return (TableTab)window.Model.SelectedTab!;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 1000; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail("It did not happen in time");
    }

    private static void Shoot(MainWindow window, string name)
    {
        MainWindowTests.Shoot(window, name);
        window.Model.Settings.Theme = ColorTheme.Dark;
        MainWindowTests.Shoot(window, $"{name}-dark");
        window.Model.Settings.Theme = ColorTheme.Light;
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Control inside, string name) where T : Control => inside.GetControl<T>().Single(control => control.Name == name);
    private static void Click(Control inside, string name)
    {
        // What was just written arrives a moment later.
        Dispatcher.UIThread.RunJobs();
        var button = Find<Button>(inside, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static readonly IReadOnlyList<TableColumn> Columns = [new("id", "bigint", false, null, false), new("Total", "numeric", true, null, false), new("estado", "text", false, null, false)];

    [Fact]
    public void WritesTheQueryOfAPage()
    {
        var dialect = PostgreSqlDialect.Instance;
        Assert.Equal("SELECT * FROM public.pedidos\nORDER BY id\nLIMIT 1000", TableRows.Select(dialect, "public.pedidos", Columns, [], null, ["id"], 1000));
        // The key goes at the end, so that no row is in two pages.
        Assert.Equal("SELECT * FROM t\nWHERE \"Total\" > '20'\n  AND estado IN ('a', 'it''s')\nORDER BY \"Total\" DESC, id\nLIMIT 10 OFFSET 30",
            TableRows.Select(dialect, "t", Columns, [new("Total", FilterKind.Greater, "20"), new("estado", FilterKind.OneOf, "a, it's")], new("Total", true), ["id"], 10, 30));
        Assert.Equal("SELECT * FROM t\nWHERE \"Total\" IS NULL", TableRows.Select(dialect, "t", Columns, [new("Total", FilterKind.IsNull)], null, [], null));
        Assert.Contains(@"100\%\_", TableRows.Condition(dialect, Columns, new("estado", FilterKind.Contains, "100%_")));
        // What is written in a filter never becomes SQL.
        Assert.Equal("id = '1 OR true'", TableRows.Condition(dialect, Columns, new("id", FilterKind.Equal, "1 OR true")));
        Assert.Equal("estado = '''; DROP TABLE t; --'", TableRows.Condition(SqliteDialect.Instance, Columns, new("estado", FilterKind.Equal, "'; DROP TABLE t; --")));
    }

    [Fact]
    public Task ShowsPagesFiltersAndOrder() => InTable("pedidos", TablePart.Data, false, async (window, tab, page) =>
    {
        var grid = ((DataPart)page.Current!).Rows.Grid;
        await Until(() => grid.Store?.RowCount == TableTab.PageRows && tab.Rows.IsIdle);
        Shoot(window, "t-data");
        Assert.Contains("1-1", Find<TextBlock>(page, "TableRange").Text);
        Assert.False(Find<Button>(page, "TableAddRow").IsEffectivelyEnabled);
        Assert.False(Find<Button>(page, "PreviousRowsButton").IsEnabled);

        Click(page, "NextRowsButton");
        await Until(() => tab.Offset == 1000 && tab.Rows.IsIdle);
        Click(page, "NextRowsButton");
        await Until(() => tab.Offset == 2000 && tab.Rows.IsIdle && grid.Store?.RowCount == 500);
        Assert.False(Find<Button>(page, "NextRowsButton").IsEnabled);
        grid.View.Select(0, 0);
        Assert.Equal("2001", grid.View.SelectedText());

        await tab.AddFilterAsync(new("estado", FilterKind.Equal, "Enviado"));
        await tab.AddFilterAsync(new("total", FilterKind.Greater, "620"));
        await tab.SortAsync("id");
        await tab.SortAsync("id");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, tab.Offset);
        Assert.Equal((0, true), grid.View.Order);
        grid.View.Select(0, 0);
        Assert.Equal("2500", grid.View.SelectedText());
        Shoot(window, "t-filter");
        await tab.RemoveFilterAsync(tab.Filters[1]);
        Assert.Single(tab.Filters);
        Assert.Equal(834, grid.Store!.RowCount);
    });

    [Fact]
    public Task EditsRowsAndReviewsThem() => InTable("pedidos", TablePart.Data, true, async (window, tab, page) =>
    {
        var data = (DataPart)page.Current!;
        var grid = data.Rows.Grid;
        await Until(() => tab.Rows.Selected?.Edits != null && tab.Rows.IsIdle);
        var edits = tab.Rows.Selected!.Edits!;
        edits.Set(1, 2, "Devuelto");
        edits.Delete(2);
        Click(page, "TableAddRow");
        Assert.True(tab.IsDirty);
        Shoot(window, "t-edits");
        // The new row has no customer, so it goes away again.
        edits.Delete(TableTab.PageRows);
        Assert.NotNull(tab.UnsavedWork());
        window.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.S, null);
        await Until(() => window.Asking != null);
        Shoot(window, "t-review");
        Click(window.Asking!, "AcceptButton");
        await Until(() => !tab.IsDirty && tab.Rows.IsIdle);
        Assert.Equal(1, Count("SELECT count(*) FROM pedidos WHERE id = 2 AND estado = 'Devuelto'"));
        Assert.Equal(2499, Count("SELECT count(*) FROM pedidos"));
    });

    [Fact]
    public Task ChangesColumns() => InTable("vacia", TablePart.Structure, true, async (window, tab, page) =>
    {
        Click(page, "AddColumnButton");
        Find<TextBox>(page, "ColumnName").Text = "importe";
        Find<TextBox>(page, "ColumnType").Text = "NUMERIC";
        Find<TextBox>(page, "ColumnDefault").Text = "0";
        Dispatcher.UIThread.RunJobs();
        // Writing in a field does not make another field, which would lose the keyboard.
        Assert.Equal("importe", Find<TextBox>(page, "ColumnName").Text);
        var note = tab.Draft!.Columns.Single(column => column.Now.Name == "nota");
        note.Now = note.Now with { Name = "notas" };
        tab.DraftChanged();
        Assert.Equal(2, tab.Draft.Count);
        Assert.True(tab.IsDirty);
        Shoot(window, "t-structure-changed");
        Click(page, "ReviewStructureButton");
        await Until(() => window.Asking != null);
        Shoot(window, "t-structure-review");
        Click(window.Asking!, "AcceptButton");
        await Until(() => !tab.IsWorking && !tab.IsLoading && tab.Draft!.Count == 0);
        Assert.False(tab.HasProblem, tab.Message);
        Assert.Equal(["id", "notas", "importe"], tab.Details!.Columns.Select(column => column.Name));
        Assert.Equal(2, Count("SELECT count(*) FROM pragma_table_info('vacia') WHERE name IN ('notas', 'importe')"));
        // What was read before had other columns.
        tab.Part = TablePart.Data;
        await Until(() => tab.Rows.Selected?.Store?.Columns.Count == 3 && tab.Rows.IsIdle);
        Shoot(window, "t-empty");
    });

    [Fact]
    public Task AFailedChangeSavesNothingAndKeepsTheDraft() => InTable("pedidos", TablePart.Structure, true, async (window, tab, page) =>
    {
        Click(page, "AddColumnButton");
        var draft = tab.Draft!;
        draft.Delete(draft.Columns.Single(column => column.Now.Name == "total"));
        // This one is in an index, so the database refuses it.
        draft.Columns[^1].Now = draft.Columns[^1].Now with { Name = "estado" };
        tab.DraftChanged();
        var saving = tab.SaveDraftAsync();
        await Until(() => window.Asking != null);
        Click(window.Asking!, "AcceptButton");
        await saving;
        Assert.True(tab.HasProblem);
        Assert.Equal(2, tab.Draft!.Count);
        Assert.Equal(5, Count("SELECT count(*) FROM pragma_table_info('pedidos')"));
        Shoot(window, "t-structure-failed");
    });

    [Fact]
    public Task MakesAndDropsAnIndex() => InTable("pedidos", TablePart.Indexes, true, async (window, tab, page) =>
    {
        Shoot(window, "t-indexes");
        Click(page, "NewIndexButton");
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        Assert.False(Find<Button>(dialog, "AcceptButton").IsEnabled);
        Find<ComboBox>(dialog, "ListColumn0").SelectedItem = "total";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("pedidos_total_idx", Find<TextBox>(dialog, "IndexName").Text);
        Shoot(window, "t-index-new");
        Click(dialog, "AcceptButton");
        await Until(() => tab.Details!.Indexes.Any(index => index.Name == "pedidos_total_idx"));
        Assert.Equal(1, Count("SELECT count(*) FROM sqlite_master WHERE name = 'pedidos_total_idx'"));
    });

    [Fact]
    public Task ShowsHowATableIsMade() => InTable("pedidos", TablePart.Structure, false, async (window, tab, page) =>
    {
        page.GetControl<ListBox>().Single(list => list.Name == "ColumnList").SelectedIndex = 2;
        Shoot(window, "t-structure");
        Assert.False(Find<Button>(page, "DropTableButton").IsEffectivelyEnabled);
        tab.Part = TablePart.Definition;
        await Until(() => Find<TextBlock>(page, "DefinitionLines").Text is { Length: > 0 } && page.Current is DefinitionPart);
        await Until(() => page.GetControl<CheckBox>().Count > 0);
        Shoot(window, "t-ddl");
        var editor = Find<KinSQL.Desktop.Editor.SqlEditor>(page, "DefinitionEditor");
        Assert.Contains("CREATE TABLE pedidos", editor.Document.Text);
        Assert.Contains("CREATE INDEX pedidos_estado_idx", editor.Document.Text);
        Assert.True(editor.IsReadOnly);
    });

    [Fact]
    public Task CreatesATable() => InTable("clientes", TablePart.Structure, true, async (window, _, _) =>
    {
        var model = window.Model;
        var tab = model.NewTable(model.Connections[0], "main");
        Dispatcher.UIThread.RunJobs();
        var page = (NewTablePage)window.Page.Content!;
        Assert.False(Find<Button>(page, "CreateTableButton").IsEnabled);
        Find<TextBox>(page, "NewTableName").Text = "pagos";
        Click(page, "NewTableAddColumn");
        Find<TextBox>(page, "NewColumnName1").Text = "pedido_id";
        Dispatcher.UIThread.RunJobs();
        page.SetKey(tab.Columns[1], false, true);
        await Until(() => Find<ComboBox>(page, "NewTableTarget").ItemCount > 0);
        Find<ComboBox>(page, "NewTableTarget").SelectedItem = "pedidos";
        await Until(() => tab.Columns[1].TargetColumn == "id");
        Assert.True(tab.IsDirty);
        Shoot(window, "t-new");
        Click(page, "CreateTableButton");
        await Until(() => model.SelectedTab is TableTab { Title: "pagos", Details: not null });
        Assert.DoesNotContain(tab, model.Tabs);
        Assert.Equal(1, Count("SELECT count(*) FROM pragma_foreign_key_list('pagos') WHERE \"table\" = 'pedidos'"));
        Assert.Equal(1, Count("SELECT count(*) FROM sqlite_master WHERE name = 'pagos_pedido_id_idx'"));
        await Until(() => model.Explorer.Rows.Any(row => row.Name == "pagos"));
    });

    [Fact]
    public Task ChangesAView() => InTable("ventas", TablePart.Definition, true, async (window, tab, page) =>
    {
        var editor = Find<KinSQL.Desktop.Editor.SqlEditor>(page, "ViewEditor");
        await Until(() => editor.Document.TextLength > 0 && tab.Rows.Selected?.Store != null && tab.Rows.IsIdle);
        Shoot(window, "t-view");
        Assert.False(tab.IsDirty);
        editor.Document.Text = "DROP TABLE pedidos";
        Click(page, "SaveViewButton");
        Assert.Null(window.Asking);
        Assert.NotEqual("", tab.Message);

        editor.Document.Text = "CREATE VIEW ventas AS SELECT count(*) AS pedidos FROM pedidos;";
        Assert.True(tab.IsDirty);
        Click(page, "SaveViewButton");
        await Until(() => window.Asking != null);
        Shoot(window, "t-view-review");
        Click(window.Asking!, "AcceptButton");
        await Until(() => !tab.IsDirty && tab.Rows.IsIdle && tab.Rows.Selected?.Store?.Columns.Count == 1);
        Assert.Equal(2500, Count("SELECT pedidos FROM ventas"));
    });

    [Fact]
    public Task DropsATableOnlyIfItsNameIsWritten() => InTable("pedidos", TablePart.Structure, true, async (window, tab, page) =>
    {
        Click(page, "DropTableButton");
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        Shoot(window, "t-drop");
        Assert.False(Find<Button>(dialog, "AcceptButton").IsEnabled);
        Find<TextBox>(dialog, "DropName").Text = "Pedidos";
        Assert.False(Find<Button>(dialog, "AcceptButton").IsEnabled);
        Find<TextBox>(dialog, "DropName").Text = "pedidos";
        Click(dialog, "AcceptButton");
        await Until(() => !window.Model.Tabs.Contains(tab));
        Assert.Equal(0, Count("SELECT count(*) FROM sqlite_master WHERE name = 'pedidos'"));
        await Until(() => window.Model.Explorer.Rows.Count > 1 && window.Model.Explorer.Rows.All(row => row.Name != "pedidos"));
    });
}
