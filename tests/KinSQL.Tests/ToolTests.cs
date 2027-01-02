using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using KinSQL.Desktop.Tools;
using KinSQL.ProviderTests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The tools of a database. The ones with a server need KINSQL_TEST_POSTGRESQL or KINSQL_TEST_MYSQL.</summary>
[Collection("window")]
public sealed partial class ToolTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public ToolTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Finding.Delete(_folder);

    private static CancellationToken Timeout => TestContext.Current.CancellationToken;

    private const string Shop = """
        CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre VARCHAR(80) NOT NULL, email VARCHAR(120));
        CREATE TABLE productos (id INTEGER PRIMARY KEY, nombre VARCHAR(80) NOT NULL, precio DECIMAL(10,2));
        CREATE TABLE inventario (producto_id INTEGER PRIMARY KEY, unidades INTEGER NOT NULL, FOREIGN KEY (producto_id) REFERENCES productos (id));
        CREATE TABLE pedidos (id INTEGER PRIMARY KEY, cliente_id INTEGER NOT NULL, estado VARCHAR(20), total DECIMAL(10,2), FOREIGN KEY (cliente_id) REFERENCES clientes (id) ON DELETE CASCADE);
        INSERT INTO clientes VALUES (1, 'Lucía Torres', 'lucia@example.com'), (2, 'Mateo Ruiz', NULL);
        INSERT INTO productos VALUES (1, 'Café', 12.5), (2, 'Té', 7);
        INSERT INTO inventario VALUES (1, 30), (2, 12);
        """;

    private string Orders(int count) => $"INSERT INTO pedidos VALUES {string.Join(", ", Enumerable.Range(1, count).Select(i => $"({i}, {1 + i % 2}, '{(i % 3 == 0 ? "Entregado" : i % 3 == 1 ? "Enviado" : "Pendiente")}', {i}.25)"))}";

    private Task InWindow(Profile profile, string password, Func<MainWindow, Connection, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        using (var data = new LocalData(Path.Combine(_folder, "data"))) data.Save(profile);
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets { Saved = { [$"{profile.Id}/password"] = password } });
        window.Show();
        window.Model.Settings.Theme = ColorTheme.Light;
        try
        {
            await window.Model.Explorer.ExpandAsync(window.Model.Explorer.Rows[0]);
            Assert.True(window.Model.Connections[0].IsConnected);
            await use(window, window.Model.Connections[0]);
        }
        finally
        {
            await window.Model.CloseAsync();
            Settings.Current = new();
        }
        return true;
    }, Timeout);

    private Task InFile(Func<MainWindow, Connection, Task> use)
    {
        var file = Path.Combine(_folder, "comercio.db");
        using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"{Shop}{Orders(300)}; CREATE INDEX pedidos_estado_idx ON pedidos (estado); ANALYZE";
            command.ExecuteNonQuery();
        }
        return InWindow(new Profile { Id = "shop", Name = "Comercio local", Provider = "sqlite", Database = file, Environment = DatabaseEnvironment.Development }, "", use);
    }

    /// <param name="limit">Makes the account of the window, and not only the database. It has the same password as the one of the tests.</param>
    private async Task InServer(string engine, Func<MainWindow, Connection, SqlSession, Task> use, Func<SqlSession, string, string, Task>? limit = null)
    {
        var server = TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL");
        if (server == null) Assert.Skip($"There is no server of {engine} for the tests");
        var provider = Desktop.Providers.Find(engine);
        var name = TestServer.NewDatabase();
        var account = limit == null ? server.User : $"{name}_u";
        await using (var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = engine == "mysql" ? "" : "postgres" }, Timeout))
        {
            await admin.ChangeAsync([$"CREATE DATABASE {name}"], false, Timeout);
        }
        try
        {
            await using var session = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = name }, Timeout);
            await session.ChangeAsync([.. Shop.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Orders(300), engine == "mysql" ? "ANALYZE TABLE pedidos" : "ANALYZE"], false, Timeout);
            if (limit != null) await limit(session, account, server.Password);
            await InWindow(new Profile { Id = "shop", Name = "Comercio local", Provider = engine, Host = server.Host, Port = server.Port, User = account, Database = name, Encryption = Encryption.Preferred, Environment = DatabaseEnvironment.Development },
                server.Password, (window, connection) => use(window, connection, session));
        }
        finally
        {
            await using var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = engine == "mysql" ? "" : "postgres" }, CancellationToken.None);
            await admin.ChangeAsync([$"DROP DATABASE IF EXISTS {name}"], false, CancellationToken.None);
            if (limit != null) await admin.ChangeAsync([$"DROP USER IF EXISTS {account}"], false, CancellationToken.None);
        }
    }

    private static async Task Until(Func<bool> condition, string what = "It did not happen in time")
    {
        for (var i = 0; i < 1000; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail(what);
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
    private static bool Has(Control inside, string name) => inside.GetControl<Control>().Any(control => control.Name == name);
    private static void Click(Control inside, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var button = Find<Button>(inside, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<Control> OpenAsync(MainWindow window, PageKind kind)
    {
        window.Model.OpenPage(kind);
        Dispatcher.UIThread.RunJobs();
        var page = (Control)window.Page.Content!;
        await Until(() => Find<Button>(page, "RefreshToolButton").IsEffectivelyEnabled);
        Dispatcher.UIThread.RunJobs();
        Assert.False(Has(page, "ToolNote"), string.Join('\n', page.GetControl<TextBlock>().Select(text => text.Text)));
        return page;
    }

    private static List<string> Texts(Control inside) => [.. inside.GetControl<TextBlock>().Select(text => text.Text ?? "")];

    [Fact]
    public Task ShowsOnlyTheToolsThatAFileHas() => InFile(async (window, _) =>
    {
        var tools = window.Explorer.GetControl<ListBox>().Single(list => list.Name == "Tools");
        Assert.DoesNotContain(PageKind.Processes, tools.Items.OfType<Desktop.Explorer.ExplorerView.Tool>().Select(tool => tool.Kind));
        var page = await OpenAsync(window, PageKind.Statistics);
        Assert.Equal(PageKind.Statistics, (tools.SelectedItem as Desktop.Explorer.ExplorerView.Tool)?.Kind);
        Assert.Contains("300", string.Join(" | ", Texts(page)));
        Assert.Equal(4, Find<DataList<TableSize>>(page, "TableSizes").List.ItemCount);
        Shoot(window, "f-stats-file");
    });

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task ShowsHowMuchADatabaseTakes(string engine) => InServer(engine, async (window, connection, _) =>
    {
        var page = await OpenAsync(window, PageKind.Statistics);
        Assert.Equal(["clientes", "inventario", "pedidos", "productos"], Find<DataList<TableSize>>(page, "TableSizes").List.Items.OfType<TableSize>().Select(table => table.Name).Order());
        Assert.Contains("300", string.Join(" | ", Texts(page)));
        Shoot(window, $"f-stats-{engine}");
    });

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task ShowsWhoWaitsAndStopsIt(string engine) => InServer(engine, async (window, connection, session) =>
    {
        await using var other = await connection.Provider.OpenAsync(TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL")!.Settings with { CanWrite = true, Database = connection.Profile.Database }, Timeout);
        await session.BeginAsync(Timeout);
        await session.Start("UPDATE pedidos SET estado = 'Enviado' WHERE id = 7", write: true).Completion;
        var waits = other.Start("UPDATE pedidos\nSET estado = 'Pagado'\nWHERE id = 7", write: true);

        var page = await OpenAsync(window, PageKind.Processes);
        var list = Find<DataList<ServerProcess>>(page, "Processes");
        for (var i = 0; i < 50 && list.Selected?.IsBlocked != true; i++)
        {
            await Task.Delay(100, Timeout);
            Click(page, "RefreshToolButton");
            await Until(() => Find<Button>(page, "RefreshToolButton").IsEffectivelyEnabled);
        }
        Assert.Equal((long)other.ProcessId, list.Selected?.Id);
        Assert.Equal([(long)session.ProcessId], list.Selected!.BlockedBy);
        Assert.Contains("Pagado", Find<SqlText>(page, "ProcessSql").Sql);
        Shoot(window, $"f-processes-{engine}");

        // The connection only reads, so the work of another one is seen and not stopped. It says how to do it.
        Assert.False(connection.CanWrite);
        Assert.False(Has(page, "StopProcessButton"));
        Assert.Contains("permite los cambios en esta conexión", string.Join(" | ", Texts(Find<Border>(page, "StopNote"))));
        var reading = await ((PageTab)window.Model.SelectedTab!).SessionAsync(connection);
        await Assert.ThrowsAsync<QueryRefusedException>(() => reading.StopAsync(list.Selected, false, Timeout));
        Assert.False(waits.Completion.IsCompleted);
        Click(page, "AllowStopButton");
        await Until(() => connection.CanWrite && Has(page, "StopProcessButton"));
        Assert.False(Has(page, "StopNote"));

        // While it is asked, the connection goes back to only reading, or is closed and opened again: the order is not sent.
        foreach (var change in (Func<Task>[])[() => window.Model.AllowWritingAsync(connection, false), () => ReopenAsync(window, connection)])
        {
            if (!connection.CanWrite) await window.Model.AllowWritingAsync(connection, true);
            Click(page, "StopProcessButton");
            await Until(() => window.Asking != null);
            await change();
            Click(window.Asking!, "AcceptButton");
            await Until(() => Has(page, "ToolNote"));
            Assert.Contains("la orden no se envió", string.Join(" | ", Texts(page)));
            Assert.False(waits.Completion.IsCompleted);
            Click(page, "RefreshToolButton");
            await Until(() => !Has(page, "ToolNote") && Find<Button>(page, "RefreshToolButton").IsEffectivelyEnabled);
        }

        Assert.True(connection.CanWrite);
        Click(page, "StopProcessButton");
        await Until(() => window.Asking != null);
        Shoot(window, $"f-stop-{engine}");
        // It names the server and the session.
        var question = string.Join(" | ", Texts(window.Asking!));
        Assert.Contains($"Comercio local ({connection.Address})", question);
        Assert.Contains(other.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), question);
        // The one that holds the row is looked at, and nothing is stopped.
        Click(window.Asking!, "SeeBlockerButton");
        await Until(() => list.Selected?.Id == session.ProcessId);
        Assert.Equal(ProcessState.IdleInTransaction, list.Selected!.State);
        Assert.False(waits.Completion.IsCompleted);

        list.Selected = list.List.Items.OfType<ServerProcess>().Single(process => process.Id == other.ProcessId);
        Click(page, "StopProcessButton");
        await Until(() => window.Asking != null);
        Click(window.Asking!, "AcceptButton");
        Assert.Equal(QueryOutcome.Failed, await waits.Completion.WaitAsync(TimeSpan.FromSeconds(20), Timeout));
        await Until(() => Has(page, "ToolNote"));
        await session.RollbackAsync(Timeout);

        Find<TextBox>(page, "ProcessSearch").Text = "nobody";
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(list.List.Items);
    });

    private static async Task ReopenAsync(MainWindow window, Connection connection)
    {
        await window.Model.DisconnectAsync(connection);
        Assert.True(await window.Model.ConnectAsync(connection));
    }

    private static async Task<QueryTab> AnalyzeAsync(MainWindow window, string sql)
    {
        var tab = window.Model.SelectedTab as QueryTab ?? window.Model.Open(window.Model.Connections[0]);
        tab.Document.Text.Text = sql;
        Dispatcher.UIThread.RunJobs();
        window.Query.Editor.CaretOffset = 0;
        window.Query.Analyze();
        await Until(() => tab.IsIdle);
        Dispatcher.UIThread.RunJobs();
        return tab;
    }

    private const string Report = "SELECT c.nombre, SUM(p.total) AS vendido\nFROM pedidos p\nJOIN clientes c ON c.id = p.cliente_id\nWHERE p.estado <> 'Pendiente'\nGROUP BY c.nombre\nORDER BY vendido DESC\nLIMIT 10;";

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task ShowsHowAQueryRuns(string engine) => InServer(engine, async (window, connection, session) =>
    {
        var tab = await AnalyzeAsync(window, Report);
        Assert.Equal("", tab.PlanProblem);
        Assert.Equal(session.CanMeasurePlans, tab.Plan!.IsMeasured);
        if (session.CanMeasurePlans) Assert.Contains(tab.Plan.Roots.SelectMany(root => root.All()), node => Math.Abs((node.Rows * node.Loops ?? 0) - 200) < 1);
        Shoot(window, $"f-plan-{engine}");
        Assert.Equal(PageKind.Plan, (window.Explorer.GetControl<ListBox>().Single(list => list.Name == "Tools").SelectedItem as Desktop.Explorer.ExplorerView.Tool)?.Kind);

        // A change is never made only to measure it.
        await window.Model.AllowWritingAsync(connection, true);
        tab = await AnalyzeAsync(window, "DELETE FROM pedidos WHERE id < 100");
        Assert.True(tab.Plan is null or { IsMeasured: false });
        Assert.True(engine == "mysql" || tab.Plan != null, tab.PlanProblem);
        Assert.Equal(300, await session.EstimateRowsAsync(engine == "mysql" ? connection.Profile.Database : "public", "pedidos", Timeout));

        tab.Document.Text.Text = "SELECT 1";
        await tab.RunAllAsync();
        Assert.False(tab.IsPlan);
        Assert.Single(tab.Results);
    });

    [Fact]
    public Task ExplainsAQueryOfAFile() => InFile(async (window, _) =>
    {
        window.OpenPlan();
        Dispatcher.UIThread.RunJobs();
        var tab = (QueryTab)window.Model.SelectedTab!;
        Assert.Null(tab.Plan);
        Shoot(window, "f-plan-none");
        await AnalyzeAsync(window, Report);
        Assert.False(tab.Plan!.IsMeasured);
        Shoot(window, "f-plan-file");
        // The steps that are inside another one can be hidden.
        await AnalyzeAsync(window, "SELECT * FROM (SELECT DISTINCT estado FROM pedidos ORDER BY total) UNION SELECT nombre FROM clientes");
        var list = window.Query.GetControl<ListBox>().Single(list => list.Classes.Contains("tall"));
        var all = list.ItemCount;
        list.SelectedIndex = 0;
        Assert.NotEmpty(tab.Plan!.Roots[0].Children);
        list.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Assert.True(list.ItemCount < all);
        await AnalyzeAsync(window, "SELECT nada FROM pedidos");
        Assert.Contains("nada", tab.PlanProblem);
        Shoot(window, "f-plan-wrong");
        Click(window.Query, "ClosePlanButton");
        Assert.False(tab.IsPlan);
    });

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task GivesAndRemovesPermissions(string engine) => InServer(engine, async (window, connection, session) =>
    {
        Assert.SkipUnless(session.HasGroups, "This server has no groups");
        var mark = Guid.NewGuid().ToString("N")[..6];
        string person = $"kinsql_test_ana{mark}", group = $"kinsql_test_lectura{mark}";
        var schema = engine == "mysql" ? connection.Profile.Database : "public";
        try
        {
            await session.ChangeAsync([$"CREATE ROLE {group}", $"GRANT SELECT ON {schema}.clientes TO {group}", $"GRANT SELECT ON {schema}.productos TO {group}"], false, Timeout);
            var page = await OpenAsync(window, PageKind.Roles);
            // Without permission to write, everything is seen and nothing is changed.
            Assert.False(Find<Button>(page, "NewRoleButton").IsEnabled);
            await window.Model.AllowWritingAsync(connection, true);
            Dispatcher.UIThread.RunJobs();

            Click(page, "NewRoleButton");
            await Until(() => window.Asking != null);
            var dialog = window.Asking!;
            Find<TextBox>(dialog, "RoleNameBox").Text = person;
            var groups = Find<ComboBox>(dialog, "RoleGroupBox");
            groups.SelectedItem = groups.Items.Single(item => item is string text && text.StartsWith(group));
            Find<TextBox>(dialog, "NewPasswordBox").Text = "a good secret";
            Find<TextBox>(dialog, "RepeatPasswordBox").Text = "another";
            Dispatcher.UIThread.RunJobs();
            Assert.False(Find<Button>(dialog, "AcceptButton").IsEnabled);
            Shoot(window, $"f-role-new-{engine}");
            Find<TextBox>(dialog, "RepeatPasswordBox").Text = "a good secret";
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("a good secret", Find<SqlText>(dialog, "FormSql").Sql);
            Click(dialog, "AcceptButton");
            await Until(() => window.Asking == null && Find<ListBox>(page, "Roles").SelectedItem is ServerRole { Kind: RoleKind.Login } role && role.Name == person && Has(page, "AccessList"), string.Join(" | ", Texts(page)));
            await Until(() => Cell("clientes/SELECT") != null);
            Assert.Contains(group, string.Join(" | ", Texts(page)));
            // The password is not anywhere of what is kept.
            Assert.Contains(await window.Model.ReadHistoryAsync(""), entry => entry.Text.Contains(person) && !entry.Text.Contains("a good secret"));

            // What the group gives is not changed from here.
            await PressAsync("clientes/SELECT");
            Assert.False(Find<Button>(page, "ApplyAccessButton").IsVisible);
            await PressAsync("pedidos/UPDATE");
            await PressAsync("pedidos/SELECT");
            await PressAsync("pedidos/SELECT");
            await Until(() => Has(page, "AccessSql") && Find<SqlText>(page, "AccessSql").Sql.Contains("GRANT UPDATE ON") == true);
            Assert.True(window.Model.SelectedTab!.IsDirty);
            Shoot(window, $"f-roles-{engine}");
            Click(page, "ApplyAccessButton");
            await Until(() => !window.Model.SelectedTab!.IsDirty, string.Join(" | ", Texts(page)));
            await Until(() => Cell("pedidos/UPDATE") is { Content: Icon });
            var role = (await session.ListRolesAsync(Timeout)).Roles.Single(known => known.Name == person);
            var access = await session.ReadAccessAsync(role, schema, Timeout);
            Assert.Equal([new(AccessKind.Direct)], access.Tables.Single(table => table.Table == "pedidos").Of("UPDATE"));
            Assert.True(access.CanEnter);

            // While the permissions of another one are read, the ones that are still seen are not changed.
            var roles = Find<ListBox>(page, "Roles");
            var other = roles.Items.OfType<ServerRole>().First(known => known.Name == group);
            roles.SelectedItem = other;
            Cell("pedidos/UPDATE")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.Model.SelectedTab!.IsDirty);
            await Until(() => Cell("pedidos/UPDATE") is { IsEffectivelyEnabled: true, Content: TextBlock });
            roles.SelectedItem = roles.Items.OfType<ServerRole>().First(known => known.Name == person);
            await Until(() => Cell("pedidos/UPDATE") is { IsEffectivelyEnabled: true, Content: Icon });

            // And it is removed again.
            await PressAsync("pedidos/UPDATE");
            await Until(() => Find<SqlText>(page, "AccessSql").Sql.StartsWith("REVOKE UPDATE") == true);
            Click(page, "ApplyAccessButton");
            await Until(() => Cell("pedidos/UPDATE") is { Content: TextBlock } && !window.Model.SelectedTab!.IsDirty, string.Join(" | ", Texts(page)));

            Click(page, "PasswordButton");
            await Until(() => window.Asking != null);
            Shoot(window, $"f-role-password-{engine}");
            window.Asking!.Close(false);

            Button? Cell(string name) => page.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => Equals(button.Tag, name));

            // The list is made again after each reading, and nothing changes while the page is saving.
            async Task PressAsync(string name)
            {
                await Until(() => window.Model.SelectedTab is StructureTab { IsWorking: false } && Cell(name) is { IsEffectivelyEnabled: true }, name);
                Cell(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            foreach (var name in new[] { person, group })
            {
                await session.ChangeAsync([engine == "mysql" ? $"DROP {(name == person ? "USER" : "ROLE")} IF EXISTS {name}" : $"DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = '{name}') THEN DROP OWNED BY {name}; DROP ROLE {name}; END IF; END $$"], false, CancellationToken.None);
            }
        }
    });

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task ChangesATableOfAServer(string engine) => InServer(engine, async (window, connection, session) =>
    {
        await window.Model.AllowWritingAsync(connection, true);
        var schema = engine == "mysql" ? connection.Profile.Database : "public";
        await window.Model.OpenTableAsync(connection, new(schema, "pedidos", ObjectKind.Table));
        Dispatcher.UIThread.RunJobs();
        var (tab, page) = ((TableTab)window.Model.SelectedTab!, (TablePage)window.Page.Content!);

        // A row.
        await Until(() => tab.Rows.Selected?.Edits != null && tab.Rows.IsIdle);
        Assert.Equal(300, tab.Rows.Selected!.Store!.RowCount);
        tab.Rows.Selected!.Edits!.Set(1, 2, "Devuelto");
        Dispatcher.UIThread.RunJobs();
        Shoot(window, $"s-data-{engine}");
        await Accept("ReviewRowsButton", $"s-rows-{engine}", () => !tab.IsDirty && tab.Rows.IsIdle);
        var grid = ((DataPart)page.Current!).Rows.Grid;
        grid.View.Select(1, 2);
        Assert.Equal("Devuelto", grid.View.SelectedText());

        // Its columns.
        tab.Part = TablePart.Structure;
        await Until(() => tab.Details != null && !tab.IsLoading && Has(page, "AddColumnButton"));
        Click(page, "AddColumnButton");
        Find<TextBox>(page, "ColumnName").Text = "nota";
        Find<TextBox>(page, "ColumnType").Text = "varchar(40)";
        Find<TextBox>(page, "ColumnComment").Text = "Lo que pidió";
        var state = tab.Draft!.Columns.Single(column => column.Now.Name == "estado");
        state.Now = state.Now with { Name = "situacion" };
        tab.DraftChanged();
        Dispatcher.UIThread.RunJobs();
        Shoot(window, $"s-structure-{engine}");
        await Accept("ReviewStructureButton", $"s-structure-review-{engine}", () => !tab.IsWorking && !tab.IsLoading && tab.Draft!.Count == 0);
        Assert.Equal(["id", "cliente_id", "situacion", "total", "nota"], tab.Details!.Columns.Select(column => column.Name));
        Assert.Equal("Lo que pidió", tab.Details.Columns[^1].Comment);

        // An index and a condition.
        tab.Part = TablePart.Indexes;
        await Until(() => Has(page, "NewIndexButton"));
        Click(page, "NewIndexButton");
        await Until(() => window.Asking != null);
        Find<ComboBox>(window.Asking!, "ListColumn0").SelectedItem = "total";
        Dispatcher.UIThread.RunJobs();
        Shoot(window, $"s-index-{engine}");
        Click(window.Asking!, "AcceptButton");
        await Until(() => tab.Details!.Indexes.Any(index => index.Name == "pedidos_total_idx") && window.Asking == null, tab.Message);
        Click(page, "NewConstraintButton");
        await Until(() => window.Asking != null);
        Shoot(window, $"s-constraint-{engine}");
        window.Asking!.Close(false);
        Dispatcher.UIThread.RunJobs();
        Shoot(window, $"s-indexes-{engine}");

        // How it is made, and who can use a view.
        tab.Part = TablePart.Definition;
        await Until(() => Has(page, "DefinitionEditor") && Find<Desktop.Editor.SqlEditor>(page, "DefinitionEditor").Document.Text.Contains("situacion"));
        Shoot(window, $"s-ddl-{engine}");
        await session.ChangeAsync(["CREATE VIEW ventas AS SELECT situacion, SUM(total) AS vendido FROM pedidos GROUP BY situacion"], false, Timeout);
        await window.Model.OpenTableAsync(connection, new(schema, "ventas", ObjectKind.View), TablePart.Permissions);
        Dispatcher.UIThread.RunJobs();
        page = (TablePage)window.Page.Content!;
        await Until(() => Has(page, "GrantList") && Find<ListBox>(page, "GrantList").ItemCount > 0, string.Join(" | ", Texts(page)));
        Shoot(window, $"s-permissions-{engine}");

        async Task Accept(string button, string name, Func<bool> done)
        {
            Click(page, button);
            await Until(() => window.Asking != null);
            Shoot(window, name);
            Click(window.Asking!, "AcceptButton");
            await Until(() => window.Asking == null && done(), $"{tab.Message} {string.Join(" | ", Texts(page))}");
        }
    });

    [Fact]
    public Task CopiesAFileAndRestoresIt() => InFile(async (window, connection) =>
    {
        window.Model.Settings.BackupFolder = _folder;
        var page = await OpenAsync(window, PageKind.Backups);
        await MakesACopy(window, page, "comercio-", ".db");
        Assert.False(Find<Button>(page, "RestoreFileButton").IsEnabled);

        await window.Model.AllowWritingAsync(connection, true);
        await using (var session = await connection.OpenSessionAsync("", Timeout)) await session.ChangeAsync(["DELETE FROM pedidos"], false, Timeout);
        Click(page, "RestoreButton");
        await Until(() => window.Asking != null);
        // Without writing which one it is, nothing is replaced.
        Assert.False(Find<Button>(window.Asking!, "AcceptButton").IsEnabled);
        Shoot(window, "f-restore-sqlite");
        Find<TextBox>(window.Asking!, "RestoreName").Text = "comercio.db";
        Dispatcher.UIThread.RunJobs();
        Click(window.Asking!, "AcceptButton");
        await Until(() => window.Asking == null && Find<Button>(page, "CreateCopyButton").IsVisible && Has(page, "ToolNote") && Texts(page).Any(text => text.Contains("se restauró")), string.Join(" | ", Texts(page)));
        await using (var session = await connection.OpenSessionAsync("", Timeout)) Assert.Equal(300, await session.EstimateRowsAsync("main", "pedidos", Timeout));
        IReadOnlyList<HistoryEntry> history = [];
        for (var i = 0; i < 100 && history.Count == 0; i++)
        {
            await Task.Delay(50, Timeout);
            history = await window.Model.ReadHistoryAsync();
        }
        Assert.StartsWith("-- Restaurada", history[0].Text);

        // A file that is not there any more is not said to be.
        File.Delete(Directory.GetFiles(_folder, "comercio-*.db").Single());
        await ((ToolPage)page).RefreshAsync();
        await Until(() => Has(page, "LocateButton"));
        Shoot(window, "f-backups-missing");
    });

    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task CopiesADatabaseOfAServer(string engine) => InServer(engine, async (window, connection, session) =>
    {
        window.Model.Settings.BackupFolder = _folder;
        window.Model.Settings.ProgramFolder = (Environment.GetEnvironmentVariable("KINSQL_TEST_CLIENTS") ?? "").Split(';') is var folders && engine == "mysql" ? folders[^1] : folders[0];
        var page = await OpenAsync(window, PageKind.Backups);
        await Until(() => Find<Button>(page, "CreateCopyButton").IsEnabled || Has(page, "ChooseProgramButton"), string.Join(" | ", Texts(page)));
        if (Has(page, "ChooseProgramButton"))
        {
            Shoot(window, $"f-backups-none-{engine}");
            Assert.Skip($"There is no program to copy {engine} in this computer");
        }
        Assert.DoesNotContain(TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL")!.Password, Find<SelectableTextBlock>(page, "CopyCommand").Text!.Replace(_folder, ""));
        await MakesACopy(window, page, "kinsql_test_", engine == "mysql" ? ".sql" : ".dump");

        // From the dialog that deletes a table, it comes here with that table.
        await window.Model.AllowWritingAsync(connection, true);
        var schema = engine == "mysql" ? connection.Profile.Database : "public";
        var asking = DropForm.AskAsync(window, connection, new(schema, "inventario", ObjectKind.Table));
        await Until(() => window.Asking != null);
        Shoot(window, $"f-drop-copy-{engine}");
        Click(window.Asking!, "CopyFirstButton");
        await asking;
        await Until(() => Find<SelectableTextBlock>(page, "CopyCommand").Text!.Contains("inventario"), string.Join(" | ", Texts(page)));

        if (engine == "mysql") return;
        await session.ChangeAsync(["DELETE FROM pedidos"], false, Timeout);
        Click(page, "RestoreButton");
        await Until(() => window.Asking != null);
        window.Asking!.GetVisualDescendants().OfType<RadioButton>().Last().IsChecked = true;
        Find<TextBox>(window.Asking!, "RestoreName").Text = connection.Profile.Database;
        Dispatcher.UIThread.RunJobs();
        Shoot(window, "f-restore-postgresql");
        Click(window.Asking!, "AcceptButton");
        await Until(() => window.Asking == null && Texts(page).Any(text => text.Contains("se restauró") || text.Contains("no se restauró")), string.Join(" | ", Texts(page)));
        Assert.Equal(300, (await session.ReadModelAsync(schema, Timeout)).Tables.Count * 75);
        await session.ChangeAsync(["ANALYZE"], false, Timeout);
        Assert.Equal(300, await session.EstimateRowsAsync("public", "pedidos", Timeout));
    });

    /// <summary>In the smallest window, and with bigger letters, no control covers another one.</summary>
    [Theory]
    [InlineData("mysql")]
    [InlineData("postgresql")]
    public Task NothingIsCovered(string engine) => InServer(engine, async (window, connection, session) =>
    {
        var model = window.Model;
        var schema = engine == "mysql" ? connection.Profile.Database : "public";
        var problems = new List<string>();
        foreach (var kind in Enum.GetValues<PageKind>().Where(kind => kind != PageKind.Plan)) await SeeAsync(kind.ToString(), () => model.OpenPage(kind));
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        await Until(() => model.Explorer.Rows.Any(row => row.Name == schema));
        await model.Explorer.ExpandAsync(model.Explorer.Rows.First(row => row.Name == schema));
        await Until(() => model.Explorer.Rows.Any(row => row.IsData && row.Name == "pedidos"));
        var table = model.Explorer.Rows.First(row => row.IsData && row.Name == "pedidos");
        foreach (var part in new[] { TablePart.Data, TablePart.Structure, TablePart.Indexes, TablePart.Definition }) await SeeAsync($"table-{part}", () => _ = model.OpenTableAsync(table, part));
        await session.ChangeAsync([engine == "mysql" ? "CREATE FUNCTION una_funcion_con_un_nombre_bastante_largo (cliente INT, desde DATE, hasta DATE) RETURNS INT DETERMINISTIC RETURN cliente"
            : "CREATE FUNCTION una_funcion_con_un_nombre_bastante_largo (cliente int, desde date, hasta date) RETURNS int LANGUAGE sql AS 'SELECT 1'"], false, Timeout);
        var function = (await session.ListStoredAsync(schema, StoredKind.Function, Timeout)).Single(item => item.Name.StartsWith("una_funcion"));
        await SeeAsync("stored", () => _ = model.OpenStoredAsync(connection, function));
        await SeeAsync("stored-missing", () => _ = model.OpenStoredAsync(connection, function with { Name = "otra" }));
        await SeeAsync("table-new", () => model.NewTable(connection, schema));
        await SeeAsync("query", () => _ = model.Open(connection, "", "SELECT * FROM pedidos").RunAllAsync());
        Assert.True(problems.Count == 0, string.Join("\n", problems));

        async Task SeeAsync(string name, Action open)
        {
            open();
            await Task.Delay(100);
            await Until(() => window.Page.Content is not ToolPage page || page.IsReady);
            // Some servers have a version with a long name.
            foreach (var place in window.Page.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Name == "PlaceText")) place.Text += " (Debian 18.7-1.pgdg13+5)";
            foreach (var (width, height, scale) in new[] { (820.0, 520.0, 100), (1280.0, 824.0, 150) })
            {
                (window.Width, window.Height, model.Settings.Scale) = (width, height, scale);
                for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
                MainWindowTests.Shoot(window, $"small-{engine}-{scale}-{name}");
                problems.AddRange(Covered(window).Select(what => $"{name} at {width}x{height}, {scale} %: {what}"));
            }
            (window.Width, window.Height, model.Settings.Scale) = (1280, 824, 100);
        }
    });

    private static IEnumerable<string> Covered(MainWindow window)
    {
        var seen = window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Button or TextBox or ComboBox or CheckBox or RadioButton or ToggleSwitch or TextBlock && control.TemplatedParent == null && control.IsEffectivelyVisible)
            .Select(control => (Control: control, Place: PlaceOf(control))).Where(one => one.Place.Width > 3 && one.Place.Height > 3).ToList();
        for (var i = 0; i < seen.Count; i++)
        {
            for (var j = i + 1; j < seen.Count; j++)
            {
                var both = seen[i].Place.Intersect(seen[j].Place);
                if (both.Width <= 2 || both.Height <= 3) continue;
                if (seen[i].Control.IsVisualAncestorOf(seen[j].Control) || seen[j].Control.IsVisualAncestorOf(seen[i].Control)) continue;
                yield return $"{NameOf(seen[i].Control)} and {NameOf(seen[j].Control)}";
            }
        }

        static string NameOf(Control control) => $"{control.GetType().Name} '{(control as TextBlock)?.Text ?? control.Name ?? AutomationProperties.GetName(control)}'";

        static Rect PlaceOf(Control control) => control.GetTransformedBounds() is { } place ? place.Bounds.TransformToAABB(place.Transform).Intersect(place.Clip) : default;
    }

    /// <summary>MySQL saves each table at once, so a copy that is broken in the middle leaves a part.</summary>
    [Fact]
    public Task SaysWhatStaysOfABrokenCopy() => InServer("mysql", async (window, connection, session) =>
    {
        var path = Path.Combine(_folder, "copy.sql");
        File.WriteAllText(path, "CREATE TABLE one (id INT);\nINSERT INTO one VALUES (1);\nCREATE TABLE two (id NOTHING);\nCREATE TABLE three (id INT);");
        await window.Model.AllowWritingAsync(connection, true);
        var page = (BackupsPage)await OpenAsync(window, PageKind.Backups);
        var restoring = page.RestoreAsync(path);
        await Until(() => window.Asking != null);
        Assert.False(Find<RadioButton>(window.Asking!, "AllBox").IsEnabled);
        Assert.Contains("Una parte puede quedar guardada", Texts(window.Asking!));
        Shoot(window, "f-restore-part");
        Click(window.Asking!, "AcceptButton");
        await restoring;
        var tab = Assert.IsType<QueryTab>(window.Model.SelectedTab);
        await Until(() => tab.IsIdle);
        Assert.Contains("en la línea 3", tab.Status);
        Assert.Contains("2 sentencias quedaron GUARDADAS", tab.Status);
        var tables = (await session.ListObjectsAsync(connection.Profile.Database, Timeout)).Select(item => item.Name).ToList();
        Assert.Contains("one", tables);
        Assert.DoesNotContain("three", tables);
    });

    /// <summary>A function that writes, called by something that looks like a read.</summary>
    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    public Task SaysWhenAReadCanWrite(string engine) => InServer(engine, async (window, connection, session) =>
    {
        await session.ChangeAsync([engine == "mysql"
            ? "CREATE FUNCTION change_it() RETURNS INT DETERMINISTIC MODIFIES SQL DATA BEGIN UPDATE inventario SET unidades = 0; RETURN 1; END"
            : "CREATE FUNCTION change_it() RETURNS INT LANGUAGE sql AS 'UPDATE inventario SET unidades = 0; SELECT 1'"], false, Timeout);
        var tab = window.Model.Open(connection);
        // Without permission nothing can be done.
        await tab.RunAsync(0, "SELECT change_it()");
        Assert.True(tab.Results[0].HasProblem);
        Assert.Null(window.Asking);
        Assert.Equal(42, await Units());

        // With it, it is asked, because it does not look like a change.
        await window.Model.AllowWritingAsync(connection, true);
        var running = tab.RunAsync(0, "SELECT change_it()");
        await Until(() => window.Asking != null);
        window.Asking!.Close(false);
        await running;
        Assert.Equal(42, await Units());

        await tab.BeginCommand.ExecuteAsync(null);
        window.Query.IsVisible = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(engine == "mysql", window.Query.TransactionText.Text!.Contains("se ejecuta sin preguntar"));
        Shoot(window, $"f-transaction-{engine}");
        running = tab.RunAsync(0, "SELECT change_it()");
        await Until(() => window.Asking != null || running.IsCompleted);
        // MySQL cannot refuse it there. That is what the notice says, and it can still be undone.
        Assert.Equal(engine == "mysql", window.Asking == null);
        window.Asking?.Close(false);
        await running;
        await tab.RollbackCommand.ExecuteAsync(null);
        Assert.Equal(42, await Units());

        async Task<long> Units()
        {
            var run = session.Start("SELECT SUM(unidades) FROM inventario");
            using var store = await run.Store;
            await run.Completion;
            Assert.True(store!.TryRead(0, out var row));
            var cells = row.Cells();
            cells.Next();
            return long.Parse(cells.Text());
        }
    });

    /// <summary>Waits until something ends, and answers what it asks.</summary>
    /// <returns>The words and the SQL of each question.</returns>
    private static async Task<List<(string Question, string Sql)>> Answer(MainWindow window, Task work, bool accepts, Func<Task>? meanwhile = null)
    {
        var asked = new List<(string, string)>();
        while (true)
        {
            await Until(() => window.Asking != null || work.IsCompleted);
            if (window.Asking is not { } dialog) break;
            asked.Add((string.Join(" | ", Texts(dialog)), dialog.GetControl<TextBox>().FirstOrDefault(box => AutomationProperties.GetName(box) == "SQL")?.Text ?? ""));
            if (meanwhile != null) await meanwhile();
            dialog.Close(accepts);
            await Until(() => window.Asking != dialog);
        }
        await work;
        return asked;
    }

    /// <summary>A shop of production that lets things change, with a function that writes and what calls it without saying so.</summary>
    private Task InProduction(string engine, Func<MainWindow, Connection, SqlSession, Func<Task<string>>, Task> use) => InServer(engine, async (window, connection, session) =>
    {
        await session.ChangeAsync(engine == "mysql"
            ? [
                "CREATE FUNCTION change_it() RETURNS INT DETERMINISTIC MODIFIES SQL DATA BEGIN UPDATE inventario SET unidades = 0; RETURN 1; END",
                "CREATE VIEW seen AS SELECT change_it() AS n",
                "CREATE PROCEDURE leaves() BEGIN START TRANSACTION; UPDATE productos SET precio = 1 WHERE id = 1; END",
            ]
            : ["CREATE FUNCTION change_it() RETURNS INT LANGUAGE sql AS 'UPDATE inventario SET unidades = 0; SELECT 1'", "CREATE VIEW seen AS SELECT change_it() AS n"], false, Timeout);
        connection.Profile = connection.Profile with { Environment = DatabaseEnvironment.Production };
        Assert.Single(await Answer(window, window.Model.AllowWritingAsync(connection, true), true));
        Assert.True(connection.CanWrite);
        // What the others see.
        await use(window, connection, session, async () =>
        {
            var run = session.Start("SELECT SUM(unidades) FROM inventario");
            using var store = await run.Store;
            await run.Completion;
            return First(store!);
        });
    });

    private static string First(ResultStore store)
    {
        Assert.True(store.TryRead(0, out var row));
        var cells = row.Cells();
        cells.Next();
        return cells.Text();
    }

    /// <summary>MySQL and MariaDB cannot refuse there what a function writes, and no text is enough to know that it does not.</summary>
    [Fact]
    public Task ConfirmsEveryReadInATransactionOfProduction() => InProduction("mysql", async (window, connection, _, units) =>
    {
        var tab = window.Model.Open(connection);
        window.Query.IsVisible = true;
        // Without a transaction the server refuses it, so what only reads is not asked about.
        Assert.Empty(await Answer(window, tab.RunAsync(0, "SELECT 1; SELECT * FROM inventario; SHOW TABLES"), false));
        Assert.Equal(3, tab.Results.Count);
        Assert.Contains("la rechazó como lectura", Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT change_it()"), false)).Question);

        await tab.BeginCommand.ExecuteAsync(null);
        Assert.Single(await Answer(window, tab.RunAsync(0, "UPDATE productos SET precio = 99 WHERE id = 1"), true));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("pregunta antes de ejecutarse", window.Query.TransactionText.Text);
        var database = connection.Profile.Database;
        foreach (var sql in (string[])
            [
                "SELECT change_it()", "select\n/* a read */ CHANGE_IT ( )", "SELECT `change_it`()", $"SELECT {database}.change_it()", $"SELECT `{database}` . `change_it`()",
                "SELECT * FROM seen", $"SELECT n FROM `{database}`.`seen`", "TABLE seen", "SELECT (SELECT change_it())", "SELECT * FROM productos WHERE id = (SELECT n FROM seen)",
                "WITH a AS (SELECT change_it() AS n) SELECT * FROM a", "(SELECT 1) UNION (SELECT change_it())", "VALUES (change_it())", "SHOW TABLES WHERE change_it() = 1",
                "SELECT change_it() INTO @a", "EXPLAIN SELECT * FROM (SELECT change_it()) a",
                // They write nothing, but their text does not prove it.
                "SELECT 1", "SELECT COUNT(*) FROM inventario", "SHOW TABLES",
            ])
        {
            var asked = await Answer(window, tab.RunAsync(0, sql), false);
            Assert.True(asked.Count == 1, $"{sql}: {asked.Count} questions, {tab.Status}");
            var (question, shown) = asked[0];
            Assert.Contains("PRODUCCIÓN", question);
            Assert.Contains("Comercio local", question);
            Assert.Equal($"{sql};", shown);
            Assert.True(tab.IsTransactionOpen, sql);
        }
        // A comment that the server runs can have anything, so it is refused there without asking.
        foreach (var sql in (string[])["SELECT 1 /*!, change_it() */", "SELECT 1 /*!50000 , change_it() */", "SELECT 1 /*M!, change_it() */"])
        {
            Assert.Empty(await Answer(window, tab.RunAsync(0, sql), true));
            Assert.StartsWith("El servidor guardaría la transacción abierta", tab.Status);
        }
        // Nothing of that ran, and what was pending is still there.
        Assert.Equal("42", await InTab("SELECT SUM(unidades) FROM inventario"));
        Assert.Equal("99.00", await InTab("SELECT precio FROM productos WHERE id = 1"));

        // Accepting it does not decide for the user how the transaction ends.
        var running = tab.RunAsync(0, "SELECT change_it()");
        await Until(() => window.Asking != null);
        Assert.Contains($"({connection.Address})", string.Join(" | ", Texts(window.Asking!)));
        Assert.True(window.Asking!.IsDanger);
        Shoot(window, "f-read-in-transaction");
        window.Asking!.Close(true);
        await running;
        Assert.Equal("0", await InTab("SELECT SUM(unidades) FROM inventario"));
        Assert.Equal("42", await units());
        await tab.RollbackCommand.ExecuteAsync(null);
        Assert.Equal("42", await units());
        await tab.BeginCommand.ExecuteAsync(null);
        await InTab("SELECT change_it()");
        await tab.CommitCommand.ExecuteAsync(null);
        Assert.Equal("0", await units());

        async Task<string> InTab(string sql)
        {
            Assert.Single(await Answer(window, tab.RunAsync(0, sql), true));
            Assert.False(tab.Results[0].HasProblem, tab.Status);
            return First(tab.Results[0].Store!);
        }
    });

    /// <summary>The button that runs is not the only way to send the SQL of the user.</summary>
    [Fact]
    public Task ConfirmsTheReadsOfEveryWayToRunThem() => InProduction("mysql", async (window, connection, _, units) =>
    {
        var tab = window.Model.Open(connection);
        // The script opens the transaction: everything is asked before anything runs.
        var (_, shown) = Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT 1; BEGIN; SELECT change_it(); SELECT 2; ROLLBACK; SELECT 3"), false));
        Assert.Equal("SELECT change_it();\n\nSELECT 2;", shown);
        Assert.Empty(tab.Results);
        Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT 1; BEGIN; SELECT change_it(); ROLLBACK; SELECT 3"), true));
        Assert.Equal(5, tab.Results.Count);
        Assert.Equal("42", await units());

        // A procedure opens it, and that is only known when it ends. The call is asked first, and then the read.
        var running = tab.RunAsync(0, "CALL leaves(); SELECT change_it()");
        await Until(() => window.Asking != null);
        window.Asking!.Close(true);
        await Until(() => tab.Results.Count == 1 && window.Asking != null);
        window.Asking!.Close(false);
        await running;
        Assert.Single(tab.Results);
        Assert.True(tab.IsTransactionOpen);
        await tab.RollbackCommand.ExecuteAsync(null);
        Assert.Equal("42", await units());

        // The transaction that the preferences ask for.
        window.Model.Settings.SavesEachStatement = false;
        var asked = await Answer(window, tab.RunAsync(0, "UPDATE productos SET precio = 5 WHERE id = 1; SELECT change_it()"), true);
        Assert.Equal(["UPDATE productos SET precio = 5 WHERE id = 1;", "SELECT change_it();"], asked.Select(one => one.Sql));
        Assert.True(tab.IsTransactionOpen);
        await tab.RollbackCommand.ExecuteAsync(null);
        window.Model.Settings.SavesEachStatement = true;
        Assert.Equal("42", await units());

        // A file runs the query again.
        var choice = new Desktop.Transfer.ExportChoice(Path.Combine(_folder, "seen.csv"), Desktop.Transfer.ExportFormat.Csv);
        await tab.BeginCommand.ExecuteAsync(null);
        Assert.Equal("SELECT * FROM seen;", Assert.Single(await Answer(window, tab.ExportAsync("SELECT * FROM seen", choice), false)).Sql);
        Assert.False(File.Exists(choice.Path));
        Assert.Equal("42", First((await Read("SELECT SUM(unidades) FROM inventario")).Store!));
        Assert.Single(await Answer(window, tab.ExportAsync("SELECT * FROM seen", choice), true));
        Assert.True(File.Exists(choice.Path), tab.Status);
        Assert.Equal("0", First((await Read("SELECT SUM(unidades) FROM inventario")).Store!));
        await tab.RollbackCommand.ExecuteAsync(null);

        // How a query runs is never measured in there.
        await tab.BeginCommand.ExecuteAsync(null);
        tab.Measures = true;
        Assert.Empty(await Answer(window, tab.AnalyzeAsync(0, "SELECT change_it()"), true));
        Assert.Null(tab.Plan);
        tab.IsPlan = false;

        // After saving the edits, the rows are read again.
        var result = await Read("SELECT * FROM clientes ORDER BY id");
        Assert.NotNull(result.Edits);
        result.Edits.Set(0, 1, "Ana");
        var saving = tab.SaveEditsAsync();
        await Until(() => window.Asking != null);
        window.Asking!.Close(true);
        await Until(() => window.Asking != null && Texts(window.Asking).Any(text => text.Contains("solo lea")));
        window.Asking!.Close(false);
        await saving;
        Assert.Null(result.Edits);
        Assert.Contains("no se leyeron de nuevo", result.EditProblem);
        Assert.Equal("Ana", First((await Read("SELECT nombre FROM clientes WHERE id = 1")).Store!));
        Assert.True(tab.IsTransactionOpen);
        await tab.RollbackCommand.ExecuteAsync(null);
        Assert.Equal("42", await units());

        async Task<QueryResult> Read(string sql)
        {
            Assert.Single(await Answer(window, tab.RunAsync(0, sql), true));
            Assert.False(tab.Results[0].HasProblem, tab.Status);
            return tab.Results[0];
        }
    });

    /// <summary>The connection is lost while it is asked: accepting it then does not run it in another one.</summary>
    [Fact]
    public Task DoesNotRunAnAcceptedReadInAnotherConnection() => InProduction("mysql", async (window, connection, session, units) =>
    {
        var tab = window.Model.Open(connection);
        await tab.BeginCommand.ExecuteAsync(null);
        await Answer(window, tab.RunAsync(0, "UPDATE productos SET precio = 99 WHERE id = 1"), true);
        var id = tab.ProcessId;
        Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT change_it()"), true, async () =>
        {
            Assert.Equal(QueryOutcome.Complete, await session.Start($"KILL {id}", write: true).Completion);
            await Task.Delay(300, Timeout);
        }));
        Assert.True(tab.IsTransactionLost, $"{tab.Transaction}, {tab.Status}");
        Assert.Equal("42", await units());
        // Nothing runs, and nothing is asked, until the user knows it.
        Assert.Empty(await Answer(window, tab.RunAsync(0, "SELECT 1"), true));
        Assert.Null(tab.Results[0].Outcome);
        await tab.RollbackCommand.ExecuteAsync(null);
        Assert.Equal("42", await units());

        // Closing the connection while it is asked is not accepting it.
        await tab.BeginCommand.ExecuteAsync(null);
        await Answer(window, tab.RunAsync(0, "SELECT change_it()"), true, () => window.Model.DisconnectAsync(connection));
        Assert.Equal("42", await units());
    });

    /// <summary>The option that confirms the changes is like production, and without it nothing else is asked.</summary>
    [Fact]
    public Task ConfirmsTheReadsIfTheConnectionConfirmsItsChanges() => InServer("mysql", async (window, connection, _) =>
    {
        await window.Model.AllowWritingAsync(connection, true);
        var tab = window.Model.Open(connection);
        window.Query.IsVisible = true;
        await tab.BeginCommand.ExecuteAsync(null);
        Assert.Empty(await Answer(window, tab.RunAsync(0, "SELECT 1"), true));
        await window.Model.ConfirmWritesAsync(connection, true);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("pregunta antes de ejecutarse", window.Query.TransactionText.Text);
        var (question, _) = Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT 1"), true));
        Assert.DoesNotContain("PRODUCCIÓN", question);
        Assert.Equal(QueryOutcome.Complete, tab.Results[0].Outcome);
        await window.Model.ConfirmWritesAsync(connection, false);
        Assert.Empty(await Answer(window, tab.RunAsync(0, "SELECT 1"), true));
    });

    /// <summary>PostgreSQL refuses it also inside a transaction, so only what it refuses is asked about.</summary>
    [Fact]
    public Task AsksNothingNewWhereTheServerRefusesIt() => InProduction("postgresql", async (window, connection, _, units) =>
    {
        var tab = window.Model.Open(connection);
        window.Query.IsVisible = true;
        await tab.BeginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("pregunta", window.Query.TransactionText.Text);
        Assert.Empty(await Answer(window, tab.RunAsync(0, "SELECT 1; SELECT * FROM inventario"), false));
        Assert.Equal(2, tab.Results.Count);
        Assert.Contains("la rechazó como lectura", Assert.Single(await Answer(window, tab.RunAsync(0, "SELECT * FROM seen"), false)).Question);
        Assert.Equal("42", await units());
    });

    private static async Task MakesACopy(MainWindow window, Control page, string name, string end)
    {
        await Until(() => Find<Button>(page, "CreateCopyButton").IsEnabled, string.Join(" | ", Texts(page)));
        var path = Find<TextBox>(page, "CopyPlace").Text!;
        Assert.StartsWith(name, Path.GetFileName(path));
        Assert.EndsWith(end, path);
        Click(page, "CreateCopyButton");
        await Until(() => Has(page, "ToolNote") && Find<Button>(page, "CreateCopyButton").IsVisible && Has(page, "RestoreButton"), string.Join(" | ", Texts(page)));
        Assert.True(File.Exists(path));
        // The next one has another name.
        Assert.NotEqual(path, Find<TextBox>(page, "CopyPlace").Text);
        Shoot(window, $"f-backups{end}");
    }

    [Fact]
    public Task DrawsHowTheTablesAreJoined() => InFile(async (window, _) =>
    {
        var page = await OpenAsync(window, PageKind.Diagram);
        var canvas = Find<DiagramCanvas>(page, "Diagram");
        Assert.Equal("clientes", canvas.Link?.Target.Table);
        Assert.Equal("pedidos", canvas.Link?.Table);
        Assert.Contains("CASCADE", string.Join(" | ", Texts(page)));
        Shoot(window, "f-diagram");

        Find<TextBox>(page, "TableSearch").Text = "inv";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("inventario", canvas.Table?.Name);
        Shoot(window, "f-diagram-table");
        // A table is moved with the mouse, and the paper too.
        var before = canvas.Places["inventario"];
        var center = canvas.TranslatePoint(new(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, Avalonia.Input.MouseButton.Left);
        window.MouseMove(center + new Avalonia.Point(80, 40));
        window.MouseUp(center + new Avalonia.Point(80, 40), Avalonia.Input.MouseButton.Left);
        Assert.Equal(before + new Avalonia.Point(80 / canvas.Zoom, 40 / canvas.Zoom), canvas.Places["inventario"]);
        Click(page, "OpenTableButton");
        await Until(() => window.Model.SelectedTab is Desktop.Tables.TableTab { Title: "inventario" });
    });

    /// <summary>What was closed while it was still opening does not run later, and leaves no connection that nobody closes.</summary>
    [Fact]
    public Task LeavesNothingOpenWhenItIsClosedTooSoon() => InFile(async (window, connection) =>
    {
        var model = window.Model;
        var item = new SchemaObject("main", "pedidos", ObjectKind.Table);
        for (var i = 0; i < 40; i++)
        {
            if (!connection.IsConnected) Assert.True(await model.ConnectAsync(connection));
            var opening = model.OpenTableAsync(connection, item);
            // Each time a little later, to fall in each step.
            for (var wait = System.Diagnostics.Stopwatch.StartNew(); wait.Elapsed.TotalMilliseconds < i / 2.0;) Dispatcher.UIThread.RunJobs();
            var tab = Assert.IsType<Desktop.Tables.TableTab>(model.SelectedTab);
            var ran = tab.Rows.IsRunning || tab.Rows.Results.Count > 0;
            var closing = model.CloseTabCommand.ExecuteAsync(tab);
            await Until(() =>
            {
                // It asks if the query is already running.
                window.Asking?.Close(true);
                return closing.IsCompleted && opening.IsCompleted;
            });
            await Until(() => !tab.IsLoading && !tab.Rows.IsRunning);
            if (!ran) Assert.Empty(tab.Rows.Results);
            await tab.Rows.RunAllAsync();
            Assert.Empty(tab.Rows.Results);
            await connection.DisconnectAsync();
            // Windows only allows it if nobody else has the file.
            await Until(() =>
            {
                try
                {
                    using var alone = new FileStream(Path.Combine(_folder, "comercio.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            }, $"Something stayed open, round {i}");
        }
    });

    [Fact]
    public Task DrawsHundredsOfTables() => InFile(async (window, _) =>
    {
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_folder, "comercio.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "BEGIN;" + string.Concat(Enumerable.Range(0, 790).Select(i => $"CREATE TABLE tabla_{i} (id INTEGER PRIMARY KEY, nombre TEXT, {string.Join(", ", Enumerable.Range(0, i % 25).Select(c => $"dato_{c} TEXT"))}{(i % 25 > 0 ? ", " : "")}otra_id INTEGER{(i % 3 == 0 ? "" : $" REFERENCES tabla_{i / 7}")});")) + "COMMIT";
            command.ExecuteNonQuery();
        }
        var page = await OpenAsync(window, PageKind.Diagram);
        var canvas = Find<DiagramCanvas>(page, "Diagram");
        Assert.Equal(794, canvas.Places.Count);
        Shoot(window, "f-diagram-many");
        Click(page, "FitButton");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Shoot(window, "f-diagram-all");
        TestContext.Current.TestOutputHelper?.WriteLine($"{clock.ElapsedMilliseconds} ms for two images");
    });

    [Fact]
    public void PlacesManyTablesWithoutPuttingOneOverAnother()
    {
        // A table that all of them use, a chain, a circle, one that uses itself and some that are alone.
        var names = Enumerable.Range(0, 800).Select(i => $"t{i}").ToList();
        var links = new List<ModelLink>();
        void Join(int from, int to) => links.Add(new($"fk_{from}_{to}", names[from], ["other_id"], new("s", names[to], ["id"], "NO ACTION", "NO ACTION"), false));
        for (var i = 1; i < 500; i++) Join(i, 0);
        for (var i = 500; i < 600; i++) Join(i + 1, i);
        Join(500, 600);
        Join(650, 650);
        var model = new SchemaModel([.. names.Select((name, i) => new ModelTable(name, [.. Enumerable.Range(0, 1 + i % 40).Select(c => new ModelColumn($"c{c}", "int", c == 0, false))]))], links);
        var places = DiagramLayout.Arrange(model);
        Assert.Equal(800, places.Count);
        var boxes = model.Tables.Select(table => new Avalonia.Rect(places[table.Name], new Avalonia.Size(DiagramLayout.Width, DiagramLayout.HeightOf(table)))).ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++) Assert.False(boxes[i].Intersects(boxes[j]), $"{names[i]} and {names[j]}");
        }
        // It is not a line of a thousand tables.
        var (width, height) = (boxes.Max(box => box.Right), boxes.Max(box => box.Bottom));
        Assert.InRange(width / height, 0.3, 5);
        // What depends on another one is on its right, except where a circle has to be cut.
        Assert.True(links.Count(link => link.Table != link.Target.Table && places[link.Table].X <= places[link.Target.Table].X) <= 1);
    }
}
