using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using KinSQL.ProviderTests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>From a row of a table to the ones that a foreign key joins to it, and back.</summary>
[Collection("window")]
public sealed class RelationTests : IDisposable
{
    private static readonly Texts T = Texts.Current;
    private static readonly RawInputModifiers Back = RawInputModifiers.Alt | (OperatingSystem.IsMacOS() ? HeadlessApp.MainKey : RawInputModifiers.None);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public RelationTests()
    {
        Directory.CreateDirectory(_folder);
        var database = Path.Combine(_folder, "comercio.db");
        using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL, avalado_por INTEGER REFERENCES clientes (id));
                CREATE TABLE empresas (id INTEGER PRIMARY KEY, nif TEXT NOT NULL);
                CREATE TABLE cajas (tienda TEXT, numero INTEGER, cajera TEXT, PRIMARY KEY (tienda, numero));
                CREATE TABLE pedidos (id INTEGER PRIMARY KEY, cliente_id INTEGER REFERENCES clientes, estado TEXT NOT NULL, total REAL, tienda TEXT, caja INTEGER, notas TEXT, FOREIGN KEY (tienda, caja) REFERENCES cajas (tienda, numero));
                CREATE TABLE facturas (id INTEGER PRIMARY KEY, titular INTEGER REFERENCES clientes (id), pedido_id INTEGER REFERENCES pedidos (id), FOREIGN KEY (titular) REFERENCES empresas (id));
                INSERT INTO clientes VALUES (1, 'Lucía Torres', NULL), (2, 'Mateo Ruiz', 1), (3, 'Nora Vidal', 2);
                INSERT INTO empresas VALUES (1, 'B-001'), (2, 'B-002');
                INSERT INTO cajas VALUES ('Centro', 1, 'Ana'), ('Centro', 2, 'Eva'), ('Norte', 1, 'Iris');
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2500)
                INSERT INTO pedidos SELECT i, CASE WHEN i % 7 = 0 THEN NULL ELSE 1 + i % 3 END, CASE i % 2 WHEN 0 THEN 'Entregado' ELSE 'Enviado' END, i / 4.0, CASE i % 2 WHEN 0 THEN 'Centro' ELSE 'Norte' END, 1, 'nota ' || i FROM n;
                INSERT INTO facturas VALUES (1, 1, 2), (2, 2, 2), (3, 1, 5);
                """;
            command.ExecuteNonQuery();
        }
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(new Profile { Id = "shop", Name = "Comercio local", Provider = "sqlite", Database = database, Environment = DatabaseEnvironment.Development });
    }

    public void Dispose() => Finding.Delete(_folder);

    private Task InWindow(Func<MainWindow, Task> use, string password = "") => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets { Saved = { ["server/password"] = password } });
        window.Show();
        window.Model.Settings.Theme = ColorTheme.Light;
        try
        {
            await use(window);
        }
        finally
        {
            await window.Model.CloseAsync();
            Settings.Current = new();
        }
        return true;
    }, TestContext.Current.CancellationToken);

    private static async Task Until(Func<bool> condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        for (var i = 0; i < 3000; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(5);
        }
        Assert.Fail($"It did not happen in time: {what}");
    }

    private static void Shoot(MainWindow window, string name)
    {
        MainWindowTests.Shoot(window, name);
        window.Model.Settings.Theme = ColorTheme.Dark;
        MainWindowTests.Shoot(window, $"{name}-dark");
        window.Model.Settings.Theme = ColorTheme.Light;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(MainWindow window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Control inside, string name) where T : Control => inside.GetControl<T>().Single(control => control.Name == name);

    private static DataPart Data(MainWindow window) => Assert.IsType<DataPart>(Assert.IsType<TablePage>(window.Page.Content).Current);
    private static ResultGrid Grid(MainWindow window) => Data(window).Rows.Grid;
    private static string Notice(MainWindow window) => Find<TextBlock>(Data(window), "TableNotice") is { IsVisible: true } notice ? notice.Text ?? "" : "";
    private static TableTab Shown(MainWindow window) => Assert.IsType<TableTab>(window.Model.SelectedTab);
    private static string FiltersOf(TableTab tab) => string.Join(" & ", tab.Filters.Select(filter => $"{filter.Column} {TableRows.Sign(filter.Kind)} {filter.Value}"));

    private static string?[] ColumnOf(MainWindow window, string name)
    {
        var grid = Grid(window);
        var column = Column(grid, name);
        return [.. Enumerable.Range(0, (int)grid.Store!.RowCount).Select(row => grid.View.CurrentText(row, column))];
    }

    private static int Column(ResultGrid grid, string name) => grid.Store!.Columns.ToList().FindIndex(column => column.Name == name);

    private static bool IsRead(MainWindow window) => window.Model.SelectedTab is TableTab { Rows: { IsIdle: true, Results.Count: > 0 } } && window.Page.Content is TablePage { Current: DataPart };

    private static async Task<TableTab> OpenAsync(MainWindow window, string table)
    {
        await window.Model.OpenTableAsync(window.Model.Connections[0], new("main", table, ObjectKind.Table));
        await Until(() => IsRead(window));
        return Shown(window);
    }

    /// <summary>Selects a cell and presses the key.</summary>
    private static async Task FollowAsync(MainWindow window, long row, string column)
    {
        var (grid, from) = (Grid(window), window.Model.SelectedTab);
        grid.View.Focus();
        grid.View.Select(row, Column(grid, column));
        Press(window, Key.F4);
        await Until(() => window.Model.SelectedTab != from && IsRead(window));
    }

    private static async Task ChooseAsync(MainWindow window, string find)
    {
        await Until(() => window.Asking is { } dialog && Find<ListBox>(dialog, "LinkList").ItemCount > 0);
        Find<TextBox>(window.Asking!, "LinkFind").Text = find;
        Dispatcher.UIThread.RunJobs();
        Press(window, Key.Enter);
        await Until(() => window.Asking == null);
    }

    [Fact]
    public Task GoingBackReturnsToTheSameFilterPageRowAndScroll() => InWindow(async window =>
    {
        var orders = await OpenAsync(window, "pedidos");
        await orders.AddFilterAsync(new("total", FilterKind.Greater, "10"));
        await orders.SortAsync("total");
        await orders.SortAsync("total");
        await orders.ReadRowsAsync(TableTab.PageRows);
        await Until(() => IsRead(window));
        var grid = Grid(window);
        grid.View.Select(700, Column(grid, "cliente_id"));
        grid.View.Top = 695;
        grid.View.Left = 15;
        Dispatcher.UIThread.RunJobs();
        var (place, store, client) = (grid.Place!, grid.Store, grid.View.SelectedText());
        Assert.InRange(place.Top, 680, 700);
        Assert.Contains(T.FollowTo("clientes"), grid.View.Describe());
        Shoot(window, "relation-from");

        grid.View.Focus();
        Press(window, Key.F4);
        await Until(() => window.Model.SelectedTab != orders && IsRead(window) && Grid(window).SelectedRow == 0);
        var followed = Shown(window);
        Assert.Equal((new("main", "clientes", ObjectKind.Table), true, $"id = {client}"), (followed.Item, followed.IsFollowed, FiltersOf(followed)));
        Assert.Equal([client], ColumnOf(window, "id"));
        Assert.Equal($"clientes · {client}", followed.Title);
        // The keyboard is already in the rows, to go on from there.
        await Until(() => Grid(window).View.IsFocused);
        Shoot(window, "relation-to");

        Press(window, Key.Left, Back);
        Assert.Equal(orders, window.Model.SelectedTab);
        Assert.Equal(grid, Grid(window));
        Assert.Equal(store, grid.Store);
        Assert.Equal(("total > 10", new RowOrder("total", true), (long)TableTab.PageRows), (FiltersOf(orders), orders.Order, orders.Offset));
        Assert.Equal((place.Top, place.Left, place.Row, place.Column), (grid.Place!.Top, grid.Place.Left, grid.Place.Row, grid.Place.Column));
        await Until(() => grid.View.IsFocused);

        Press(window, Key.Right, Back);
        Assert.Equal(followed, window.Model.SelectedTab);
        Assert.False(window.Model.CanGoForward);
        var button = Find<Button>((Control)window.Page.Content!, "BackToRowButton");
        Assert.Equal(T.BackTo("pedidos"), Avalonia.Automation.AutomationProperties.GetName(button));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(orders, window.Model.SelectedTab);
    });

    [Fact]
    public Task EachStepGoesBackToTheOneBefore() => InWindow(async window =>
    {
        var model = window.Model;
        var query = model.Open(model.Connections[0], "", "SELECT 1", "Consulta");
        var orders = await OpenAsync(window, "pedidos");
        // The order 2 is of the client 3, whose guarantor is the 2, and that one has the 1.
        await FollowAsync(window, 1, "cliente_id");
        var third = Shown(window);
        await FollowAsync(window, 0, "avalado_por");
        var second = Shown(window);
        Assert.Equal(("id = 3", "id = 2"), (FiltersOf(third), FiltersOf(second)));
        await FollowAsync(window, 0, "avalado_por");
        var first = Shown(window);
        Assert.Equal(["Lucía Torres"], ColumnOf(window, "nombre"));
        // What is seen in between does not change the way back.
        model.SelectedTab = query;
        model.SelectedTab = first;

        foreach (var expected in new DocumentTab[] { second, third, orders, query })
        {
            Press(window, Key.Left, Back);
            Assert.Equal(expected, model.SelectedTab);
        }
        foreach (var expected in new DocumentTab[] { orders, third, second, first })
        {
            Press(window, Key.Right, Back);
            Assert.Equal(expected, model.SelectedTab);
        }

        // Without the one in the middle, it goes to where that one came from.
        await model.CloseTabAsync(second);
        model.SelectedTab = first;
        Press(window, Key.Left, Back);
        Assert.Equal(third, model.SelectedTab);
        // Going somewhere else forgets the way forward.
        Assert.True(model.CanGoForward);
        model.SelectedTab = query;
        Assert.False(model.CanGoForward);
        await model.CloseTabAsync(orders);
        Assert.Null(third.Origin);
    });

    [Fact]
    public Task TheTabsThatAreOpenKeepWhatTheyHave() => InWindow(async window =>
    {
        var model = window.Model;
        var clients = await OpenAsync(window, "clientes");
        await clients.AddFilterAsync(new("nombre", FilterKind.Contains, "Nora"));
        var orders = await OpenAsync(window, "pedidos");
        await FollowAsync(window, 0, "cliente_id");
        var followed = Shown(window);
        Assert.NotEqual(clients, followed);
        Assert.Equal("Nora", Assert.Single(clients.Filters).Value);

        // The same row is not opened twice, and another one does not take its place.
        model.SelectedTab = orders;
        await FollowAsync(window, 3, "cliente_id");
        Assert.Equal(followed, model.SelectedTab);
        model.SelectedTab = orders;
        await FollowAsync(window, 1, "cliente_id");
        Assert.NotEqual(followed, model.SelectedTab);
        Assert.Equal("id = 2", FiltersOf(followed));

        // Somebody who opens the table wants it whole.
        await OpenAsync(window, "clientes");
        Assert.Equal(clients, model.SelectedTab);
        await model.CloseTabAsync(clients);
        Assert.Equal((false, 0), (await OpenAsync(window, "clientes") is var whole && whole.IsFollowed, whole.Filters.Count));

        // And without the filter, the title does not say it any more.
        model.SelectedTab = followed;
        await followed.RemoveFilterAsync(followed.Filters[0]);
        Assert.Equal("clientes", followed.Title);

        // When the table is dropped, nothing of it stays.
        await model.ForgetTableAsync(followed);
        Assert.Equal([orders], model.Tabs);
    });

    [Fact]
    public Task ChangesThatAreNotSavedAreKept() => InWindow(async window =>
    {
        await window.Model.Explorer.ExpandAsync(window.Model.Explorer.Rows[0]);
        await window.Model.AllowWritingAsync(window.Model.Connections[0], true);
        var orders = await OpenAsync(window, "pedidos");
        await Until(() => Grid(window).Edits != null);
        var grid = Grid(window);
        grid.Edits!.Set(0, Column(grid, "notas"), "otra");
        await FollowAsync(window, 0, "cliente_id");
        Assert.True(orders.Rows.HasEdits);
        Press(window, Key.Left, Back);
        Assert.Equal((1, "otra"), (orders.Rows.EditCount, grid.View.CurrentText(0, Column(grid, "notas"))));

        // The server does not have this value yet, so it refers to nothing.
        grid.Edits.Set(1, Column(grid, "cliente_id"), "1");
        grid.View.Select(1, Column(grid, "cliente_id"));
        Assert.DoesNotContain(T.FollowTo("clientes"), grid.View.Describe());
        Press(window, Key.F4);
        Assert.Equal((T.KeyNotSaved, orders), (Notice(window), window.Model.SelectedTab));
        // What was said goes away with the cell.
        Press(window, Key.Down);
        Assert.Equal("", Notice(window));
        grid.AddRow();
        Press(window, Key.F4);
        if (window.Asking != null) await ChooseAsync(window, "clientes");
        Assert.Equal((T.KeyNotSaved, orders), (Notice(window), window.Model.SelectedTab));
    });

    [Fact]
    public Task NullRefersToNothing() => InWindow(async window =>
    {
        var orders = await OpenAsync(window, "pedidos");
        var grid = Grid(window);
        grid.View.Focus();
        grid.View.Select(6, Column(grid, "cliente_id"));
        Assert.False(grid.View.CanFollow(6, Column(grid, "cliente_id")));
        Press(window, Key.F4);
        Assert.Equal((T.KeyHasNull("cliente_id", false), 1), (Notice(window), window.Model.Tabs.Count));
        Shoot(window, "relation-null");
        // Reading the rows again is another thing.
        await orders.ReadRowsAsync();
        await Until(() => IsRead(window) && Notice(window).Length == 0);
    });

    [Fact]
    public Task AKeyOfTwoColumnsIsFollowedFromAnyOfThem() => InWindow(async window =>
    {
        await OpenAsync(window, "pedidos");
        await FollowAsync(window, 0, "caja");
        Assert.Equal("tienda = Norte & numero = 1", FiltersOf(Shown(window)));
        Assert.Equal(["Iris"], ColumnOf(window, "cajera"));
        Assert.Equal("cajas · Norte, 1", Shown(window).Title);

        // And from there, the ones that refer to it. A page has the same limit as any other.
        Press(window, Key.F4, RawInputModifiers.Shift);
        await ChooseAsync(window, "");
        await Until(() => Shown(window).Item.Name == "pedidos" && Shown(window).IsFollowed && IsRead(window));
        Assert.Equal(("tienda = Norte & caja = 1", true), (FiltersOf(Shown(window)), Shown(window).HasMore));
        Assert.Equal(TableTab.PageRows, Grid(window).Store!.RowCount);
    });

    [Fact]
    public Task TheUserChoosesWhenThereAreSeveral() => InWindow(async window =>
    {
        var invoices = await OpenAsync(window, "facturas");
        var grid = Grid(window);
        grid.View.Focus();
        grid.View.Select(1, Column(grid, "titular"));
        Press(window, Key.F4);
        await Until(() => window.Asking is { } dialog && Find<ListBox>(dialog, "LinkList").GetControl<ListBoxItem>().Count == 2);
        Assert.Equal(["main.clientes, titular → id", "main.empresas, titular → id"], Names(window).Order());
        Shoot(window, "relation-choose");
        // Going back does nothing.
        Press(window, Key.Escape);
        await Until(() => window.Asking == null);
        Assert.Equal(invoices, window.Model.SelectedTab);
        await Until(() => grid.View.IsFocused);
        Press(window, Key.F4);
        await ChooseAsync(window, "empre");
        await Until(() => window.Model.SelectedTab != invoices && IsRead(window));
        Assert.Equal(["B-002"], ColumnOf(window, "nif"));

        // A column that is in no key: all the ones of the table.
        window.Model.SelectedTab = invoices;
        grid.View.Focus();
        grid.View.Select(0, 0);
        Press(window, Key.F4);
        await Until(() => window.Asking is { } dialog && Find<ListBox>(dialog, "LinkList").ItemCount == 3);
        Press(window, Key.Escape);
        await Until(() => window.Asking == null);

        static IEnumerable<string> Names(MainWindow window) => Find<ListBox>(window.Asking!, "LinkList").GetControl<Border>().Where(row => row.Classes.Contains("entry")).Select(row => Avalonia.Automation.AutomationProperties.GetName(row)!);
    });

    [Fact]
    public Task TheTablesThatReferToARowAreOnlyLookedForWhenTheyAreAsked() => InWindow(async window =>
    {
        var clients = await OpenAsync(window, "clientes");
        Grid(window).View.Focus();
        Grid(window).View.Select(1, 1);
        Press(window, Key.F4, RawInputModifiers.Shift);
        await Until(() => window.Asking is { } dialog && Find<ListBox>(dialog, "LinkList").ItemCount == 3);
        Shoot(window, "relation-referring");
        Press(window, Key.Down);
        var chosen = Assert.IsType<RowLink>(Find<ListBox>(window.Asking!, "LinkList").SelectedItem);
        Assert.Equal(("facturas", "titular"), (chosen.Target.Name, chosen.To[0]));
        Press(window, Key.Enter);
        await Until(() => window.Model.SelectedTab != clients && IsRead(window));
        Assert.Equal(["2"], ColumnOf(window, "id"));
        Assert.Equal("titular = 2", FiltersOf(Shown(window)));

        // To the same table too.
        Press(window, Key.Left, Back);
        await Until(() => Grid(window).View.IsFocused);
        Press(window, Key.F4, RawInputModifiers.Shift);
        await ChooseAsync(window, "avalado");
        await Until(() => window.Model.SelectedTab != clients && IsRead(window));
        Assert.Equal(["Nora Vidal"], ColumnOf(window, "nombre"));

        // Nothing refers to this one.
        await OpenAsync(window, "facturas");
        Grid(window).View.Focus();
        Grid(window).View.Select(0, 0);
        Press(window, Key.F4, RawInputModifiers.Shift);
        await Until(() => window.Asking is { } dialog && Find<TextBlock>(dialog, "LinkStatus").Text == T.NothingRefers);
        Assert.False(Find<Button>(window.Asking!, "AcceptButton").IsEnabled);
        Press(window, Key.Escape);
        await Until(() => window.Asking == null);
    });

    [Fact]
    public Task TheListOfTablesIsStoppedAndRemembered() => InWindow(async window =>
    {
        await OpenAsync(window, "clientes");
        var catalog = window.Model.Connections[0].Catalog!;
        var item = new SchemaObject("main", "clientes", ObjectKind.Table);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => catalog.ReferringAsync(item, new(true)));
        var links = await catalog.ReferringAsync(item, CancellationToken.None);
        Assert.Same(links, await catalog.ReferringAsync(item, CancellationToken.None));
        catalog.Forget();
        Assert.NotSame(links, await catalog.ReferringAsync(item, CancellationToken.None));

        // Going back before it ends tells the server to stop.
        var stopped = new TaskCompletionSource();
        var choosing = window.ChooseLinkAsync(new("Filas", "", async cancel =>
        {
            await using var registration = cancel.Register(stopped.SetResult);
            await Task.Delay(Timeout.Infinite, cancel);
            return [];
        }, ""));
        await Until(() => window.Asking != null);
        Press(window, Key.Escape);
        Assert.Null(await choosing);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // What went wrong is said, and there is nothing to accept.
        choosing = window.ChooseLinkAsync(new("Filas", "", _ => Task.FromException<IReadOnlyList<RowLink>>(new InvalidOperationException("roto")), ""));
        await Until(() => window.Asking is { } dialog && Find<TextBlock>(dialog, "LinkStatus").Text == "roto");
        Press(window, Key.Enter);
        Assert.NotNull(window.Asking);
        Press(window, Key.Escape);
        Assert.Null(await choosing);
    });

    [Fact]
    public Task TheSignOfACellIsPressedAndTheRestOfItOnlySelectsIt() => InWindow(async window =>
    {
        var orders = await OpenAsync(window, "pedidos");
        var grid = Grid(window);
        var column = Column(grid, "cliente_id");
        grid.View.Select(1, column);
        Dispatcher.UIThread.RunJobs();
        var cell = grid.View.CellBounds(1, column)!.Value;
        Click(new(cell.X + 14, cell.Center.Y));
        Assert.Equal(orders, window.Model.SelectedTab);
        Assert.Null(ToolTip.GetTip(grid.View));
        // In a NULL there is no sign.
        var empty = grid.View.CellBounds(6, column)!.Value;
        Click(new(empty.Right - 15, empty.Center.Y));
        Assert.Equal((orders, 6L), (window.Model.SelectedTab, grid.SelectedRow));
        window.MouseMove(grid.View.TranslatePoint(new(cell.Right - 15, cell.Center.Y), window)!.Value);
        Assert.Equal(T.FollowTo("clientes"), ToolTip.GetTip(grid.View));
        Click(new(cell.Right - 15, cell.Center.Y));
        await Until(() => window.Model.SelectedTab != orders && IsRead(window));
        Assert.Equal("id = 3", FiltersOf(Shown(window)));

        void Click(Point inGrid)
        {
            var place = grid.View.TranslatePoint(inGrid, window)!.Value;
            window.MouseDown(place, MouseButton.Left);
            window.MouseUp(place, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    });

    [Fact]
    public Task TheMenuOfACellSaysWhereItGoes() => InWindow(async window =>
    {
        var orders = await OpenAsync(window, "pedidos");
        var grid = Grid(window);
        grid.View.Select(0, Column(grid, "tienda"));
        var items = grid.MoreActions!();
        Assert.Equal([$"{T.FollowTo("cajas")} (tienda, caja → tienda, numero)", T.SeeReferring], items.Select(item => Avalonia.Automation.AutomationProperties.GetName(item)));
        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => window.Model.SelectedTab != orders && IsRead(window));
        Assert.Equal(["Iris"], ColumnOf(window, "cajera"));
        window.Model.SelectedTab = orders;
        grid.View.Select(0, Column(grid, "notas"));
        Assert.Equal([T.SeeReferring], grid.MoreActions!().Select(item => Avalonia.Automation.AutomationProperties.GetName(item)));
    });

    [Fact]
    public Task TheRecordAlsoGoesToTheOtherRow() => InWindow(async window =>
    {
        var orders = await OpenAsync(window, "pedidos");
        var grid = Grid(window);
        grid.View.Select(1, 0);
        window.Model.Settings.ShowsValue = true;
        await Until(() => Data(window).Value.Panel != null);
        var panel = Data(window).Value.Panel!;
        Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 1;
        await Until(() => Buttons().Count == 3);
        Shoot(window, "relation-record");
        Buttons()[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.Model.SelectedTab != orders && IsRead(window));
        Assert.Equal("id = 3", FiltersOf(Shown(window)));
        window.Model.SelectedTab = orders;
        // The client is NULL, and the other two columns are not.
        grid.View.Select(6, 0);
        await Until(() => Data(window).Value.Panel is { } again && Find<ListBox>(again, "ValueOrRecord").IsEffectivelyVisible);
        panel = Data(window).Value.Panel!;
        Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 1;
        await Until(() => Buttons().Count == 2);

        List<Button> Buttons() => [.. panel.GetControl<Button>().Where(button => button.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(button) is { } name && (name == T.FollowTo("clientes") || name == T.FollowTo("cajas")))];
    });

    /// <summary>With another schema, a text that two capitals make the same, and an account that only sees some tables.</summary>
    [Theory]
    [InlineData("mysql")]
    [InlineData("postgresql")]
    public async Task WorksWithAServer(string engine)
    {
        var server = TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL");
        if (server == null) Assert.Skip($"There is no server of {engine} for the tests");
        var timeout = TestContext.Current.CancellationToken;
        var provider = Desktop.Providers.Find(engine);
        var isMySql = engine == "mysql";
        var (name, other) = (TestServer.NewDatabase(), isMySql ? TestServer.NewDatabase() : "Ven tas");
        var (own, schema) = isMySql ? (name, $"`{other}`") : ("public", $"\"{other}\"");
        await using (var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = isMySql ? "" : "postgres" }, timeout))
            await admin.ChangeAsync(isMySql ? [$"CREATE DATABASE {name}", $"CREATE DATABASE {other}"] : [$"CREATE DATABASE {name}"], false, timeout);
        try
        {
            await using (var session = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = name }, timeout))
            {
                if (!isMySql) await session.ChangeAsync([$"CREATE SCHEMA {schema}"], false, timeout);
                await session.ChangeAsync([
                    $"CREATE TABLE {schema}.pedidos (numero bigint, serie varchar(20), nota varchar(40), PRIMARY KEY (numero, serie))",
                    $"CREATE TABLE lineas (id int PRIMARY KEY, serie varchar(20), numero bigint, CONSTRAINT lineas_pedido FOREIGN KEY (numero, serie) REFERENCES {schema}.pedidos (numero, serie))",
                    $"INSERT INTO {schema}.pedidos VALUES (9007199254740993, 'Año ''26', 'este'), (9007199254740992, 'Año ''26', 'otro')",
                    "INSERT INTO lineas VALUES (1, 'Año ''26', 9007199254740993), (2, 'Año ''26', 9007199254740992), (3, NULL, 9007199254740992), (4, 'Año ''26', 9007199254740993)"], false, timeout);
            }
            using (var data = new LocalData(Path.Combine(_folder, "data")))
                data.Save(new Profile { Id = "server", Name = "Servidor", Provider = engine, Host = server.Host, Port = server.Port, User = server.User, Database = name, Encryption = Encryption.Preferred, Environment = DatabaseEnvironment.Production });
            await InWindow(async window =>
            {
                var connection = window.Model.Connections.Single(connection => connection.Profile.Id == "server");
                await window.Model.OpenTableAsync(connection, new(own, "lineas", ObjectKind.Table));
                await Until(() => IsRead(window));
                var lines = Shown(window);
                Assert.Contains(T.FollowTo($"{other}.pedidos"), Describe(window, 0, "serie"));
                await FollowAsync(window, 0, "serie");
                Assert.Equal((other, "numero = 9007199254740993 & serie = Año '26"), (Shown(window).Item.Schema, FiltersOf(Shown(window))));
                Assert.Equal(["este"], ColumnOf(window, "nota"));
                // Production goes on being only to read.
                Assert.False(connection.CanWrite);
                Assert.Null(Grid(window).Edits);

                Press(window, Key.F4, RawInputModifiers.Shift);
                await Until(() => window.Asking is { } dialog && Find<ListBox>(dialog, "LinkList").ItemCount == 1);
                Assert.Contains(window.Asking!.GetControl<TextBlock>(), text => text.Text == T.ReferringNote);
                Shoot(window, $"relation-referring-{engine}");
                Press(window, Key.Enter);
                await Until(() => Shown(window).Item.Name == "lineas" && Shown(window) != lines && IsRead(window));
                Assert.Equal(["1", "4"], ColumnOf(window, "id"));
                Press(window, Key.Left, Back);
                Press(window, Key.Left, Back);
                Assert.Equal(lines, window.Model.SelectedTab);

                // One of the two columns is NULL.
                var grid = Grid(window);
                grid.View.Focus();
                grid.View.Select(2, Column(grid, "numero"));
                Press(window, Key.F4);
                Assert.Equal((T.KeyHasNull("serie", false), lines), (Notice(window), window.Model.SelectedTab));
            }, server.Password);
        }
        finally
        {
            await using var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = isMySql ? "" : "postgres" }, CancellationToken.None);
            await admin.ChangeAsync(isMySql ? [$"DROP DATABASE IF EXISTS {name}", $"DROP DATABASE IF EXISTS {other}"] : [$"DROP DATABASE IF EXISTS {name}"], false, CancellationToken.None);
        }

        static string Describe(MainWindow window, long row, string column)
        {
            Grid(window).View.Select(row, Column(Grid(window), column));
            return Grid(window).View.Describe();
        }
    }
}
