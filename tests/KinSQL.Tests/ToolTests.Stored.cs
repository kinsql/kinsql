using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Stored;
using KinSQL.ProviderTests;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Routines, triggers, sequences and events: where they are found and the page that shows one. All of it in connections that only read.</summary>
public sealed partial class ToolTests
{
    private static readonly Texts T = Desktop.Localization.Texts.Current;

    private const string TotalBody = """
        BEGIN
          -- Lo que un cliente ha comprado, sin lo que está pendiente.
          DECLARE suma DECIMAL(12,2);
          SELECT COALESCE(SUM(total), 0) INTO suma
          FROM pedidos
          WHERE cliente_id = cliente AND estado <> 'Pendiente';
          RETURN suma;
        END
        """;

    private static ExplorerRow GroupOf(MainWindow window, StoredKind kind) => window.Model.Explorer.Rows.First(row => row.Kind == ExplorerKind.StoredGroup && row.StoredKind == kind);

    private static async Task<List<ExplorerRow>> ExpandAsync(MainWindow window, StoredKind kind)
    {
        var group = GroupOf(window, kind);
        await window.Model.Explorer.ExpandAsync(group);
        return [.. window.Model.Explorer.Rows.Where(row => row.Parent == group)];
    }

    private static async Task ExpandSchemaAsync(MainWindow window, string schema)
    {
        var explorer = window.Model.Explorer;
        await Until(() => explorer.Rows.Any(row => row.Kind == ExplorerKind.Schema && row.Name == schema));
        await explorer.ExpandAsync(explorer.Rows.First(row => row.Kind == ExplorerKind.Schema && row.Name == schema));
    }

    private static void PressOn(MainWindow window, ExplorerRow row, Key key)
    {
        window.Model.Explorer.Selected = row;
        Dispatcher.UIThread.RunJobs();
        var list = window.Explorer.Rows;
        list.ScrollIntoView(row);
        Dispatcher.UIThread.RunJobs();
        Assert.True(list.ContainerFromItem(row)!.Focus());
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<StoredPage> ReadAsync(MainWindow window, StoredObject item)
    {
        await Until(() => window.Page.Content is StoredPage && window.Model.SelectedTab is StoredTab { IsLoading: false } tab && tab.Item == item);
        Dispatcher.UIThread.RunJobs();
        return (StoredPage)window.Page.Content!;
    }

    private static string DefinitionOf(StoredPage page) => Find<SqlEditor>(page, "StoredEditor").Sql!.Text.Text;

    [Fact]
    public Task ShowsATriggerOfAFile() => InFile(async (window, connection) =>
    {
        var model = window.Model;
        // SQLite has no more than this. What it does not have is not there as an empty list.
        Assert.Equal([T.Tables, "Triggers"], model.Explorer.Rows.Where(row => row.IsGroup).Select(row => row.Name.Replace(T.Names(StoredKind.Trigger), "Triggers")));
        var group = GroupOf(window, StoredKind.Trigger);
        // It is not counted until somebody opens it.
        Assert.Equal("", group.Detail);
        Assert.Equal(T.NothingHere, Assert.Single(await ExpandAsync(window, StoredKind.Trigger)).Name);
        Assert.Equal("0", group.Detail);

        using (var file = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={connection.Profile.Database};Pooling=False"))
        {
            file.Open();
            using var command = file.CreateCommand();
            command.CommandText = "CREATE TRIGGER \"resta 100%\" AFTER INSERT ON pedidos BEGIN UPDATE inventario SET unidades = unidades - 1; END";
            command.ExecuteNonQuery();
        }
        // The group is still open after asking again.
        PressOn(window, group, Key.F5);
        await Until(() => model.Explorer.Rows.Any(row => row.Stored != null));
        var row = model.Explorer.Rows.Single(row => row.Stored != null);
        Assert.Equal(("resta 100%", "pedidos", "1"), (row.Name, row.Detail, GroupOf(window, StoredKind.Trigger).Detail));

        model.Explorer.Filter = "no such";
        Assert.DoesNotContain(model.Explorer.Rows, row => row.Stored != null);
        model.Explorer.Filter = "100%";
        row = model.Explorer.Rows.Single(row => row.Stored != null);
        model.Explorer.Filter = "";

        // Only with the keyboard.
        PressOn(window, row, Key.Enter);
        var page = await ReadAsync(window, row.Stored!);
        Assert.StartsWith("CREATE TRIGGER \"resta 100%\"", DefinitionOf(page));
        Assert.EndsWith("END;", DefinitionOf(page));
        Assert.False(Has(page, "HiddenDefinition") && Find<Control>(page, "HiddenDefinition").IsVisible);

        // From here to its table, and back without another tab.
        var tabs = model.Tabs.Count;
        var link = page.GetControl<Button>().Single(button => Equals(ToolTip.GetTip(button), "main.pedidos"));
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => model.SelectedTab is Desktop.Tables.TableTab);
        await model.OpenStoredAsync(connection, row.Stored!);
        Assert.Equal(tabs + 1, model.Tabs.Count);

        // It is opened as text. Nothing runs.
        page = await ReadAsync(window, row.Stored!);
        Click(page, "OpenStoredButton");
        var query = Assert.IsType<QueryTab>(model.SelectedTab);
        Assert.StartsWith("CREATE TRIGGER", query.Document.Text.Text);
        Assert.Empty(query.Results);
        Assert.False(query.IsRunning);
    });

    [Fact]
    public Task SaysWhenItIsNotThereAnyMore() => InFile(async (window, connection) =>
    {
        void Execute(string sql)
        {
            using var file = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={connection.Profile.Database};Pooling=False");
            file.Open();
            using var command = file.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        Execute("CREATE TRIGGER uno AFTER INSERT ON pedidos BEGIN SELECT 1; END");
        var item = new StoredObject("main", "uno", StoredKind.Trigger, Table: "pedidos");
        await window.Model.OpenStoredAsync(connection, item);
        var page = await ReadAsync(window, item);
        Assert.Contains("SELECT 1", DefinitionOf(page));
        Execute("DROP TRIGGER uno");
        window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.None, null);
        await Until(() => Texts(page).Contains(T.StoredMissing("uno")));
        Assert.False(Has(page, "StoredEditor"));
        Shoot(window, "r-missing");
        Execute("CREATE TRIGGER uno AFTER INSERT ON pedidos BEGIN SELECT 2; END");
        Click(page, "TryAgainButton");
        await Until(() => Has(page, "StoredEditor"));
        Assert.Contains("SELECT 2", DefinitionOf(page));
    });

    [Fact]
    public Task ShowsTheRoutinesOfMySql() => InServer("mysql", async (window, connection, session) =>
    {
        var schema = connection.Profile.Database;
        await session.ChangeAsync(
        [
            $"CREATE FUNCTION total_de_cliente (cliente INT) RETURNS DECIMAL(12,2) READS SQL DATA COMMENT 'Lo comprado por un cliente' {TotalBody}",
            "CREATE PROCEDURE cierra_mes (IN mes DATE, OUT cerrados INT) UPDATE pedidos SET estado = 'Cerrado' WHERE total < 0",
            "CREATE TRIGGER pedidos_estado BEFORE INSERT ON pedidos FOR EACH ROW SET NEW.estado = COALESCE(NEW.estado, 'Nuevo')",
            "CREATE EVENT limpieza_nocturna ON SCHEDULE EVERY 1 DAY STARTS '2037-01-01 03:00:00' DISABLE DO DELETE FROM pedidos WHERE total < 0",
        ], false, Timeout);
        await ExpandSchemaAsync(window, schema);
        var groups = window.Model.Explorer.Rows.Where(row => row.IsGroup).Select(row => row.Name);
        Assert.Equal(session.StoredKinds.Select(T.Names).Prepend(T.Tables), groups);
        Assert.Equal(session.ServerVersion.Contains("MariaDB"), groups.Contains(T.Names(StoredKind.Sequence)));
        foreach (var (kind, name) in new[] { (StoredKind.Procedure, "cierra_mes"), (StoredKind.Trigger, "pedidos_estado"), (StoredKind.Event, "limpieza_nocturna"), (StoredKind.Function, "total_de_cliente") })
        {
            var row = Assert.Single(await ExpandAsync(window, kind));
            Assert.Equal(name, row.Name);
            PressOn(window, row, Key.Enter);
            var page = await ReadAsync(window, row.Stored!);
            Assert.Contains(name, DefinitionOf(page));
            if (kind is StoredKind.Event or StoredKind.Function) Shoot(window, $"r-mysql-{kind}");
        }
        Assert.Contains(T.Name(StoredFactKind.Returns), Texts((Control)window.Page.Content!));
    });

    /// <summary>That something cannot be seen is not the same as that there is nothing.</summary>
    [Fact]
    public Task SaysThatTheDefinitionCannotBeSeen() => InServer("mysql", async (window, connection, session) =>
    {
        var schema = connection.Profile.Database;
        await ExpandSchemaAsync(window, schema);
        var row = Assert.Single(await ExpandAsync(window, StoredKind.Function));
        await window.Model.OpenStoredAsync(connection, row.Stored!);
        var page = await ReadAsync(window, row.Stored!);
        Assert.True(Find<Control>(page, "HiddenDefinition").IsEffectivelyVisible);
        Assert.False(Find<SqlEditor>(page, "StoredEditor").IsEffectivelyVisible);
        Assert.Equal(T.DefinitionHidden, Find<TextBlock>(page, "StoredStatus").Text);
        Assert.False(Find<Button>(page, "CopyStoredButton").IsEnabled);
        Assert.False(Find<Button>(page, "OpenStoredButton").IsEnabled);
        // What is known is shown.
        Assert.Contains(T.Name(StoredFactKind.Arguments), Texts(page));
        // The server does not say that there is a trigger, so neither does it say that there is none.
        Assert.Equal(T.NothingThatIsSeen, Assert.Single(await ExpandAsync(window, StoredKind.Trigger)).Name);
        Assert.Equal("", GroupOf(window, StoredKind.Trigger).Detail);
        Shoot(window, "r-hidden");
        // MySQL 8 has a permission for it. Before, and in MariaDB, it is to read the table that has them.
        await session.ChangeAsync([session.ServerVersion.StartsWith("MySQL 8", StringComparison.Ordinal) ? $"GRANT SHOW_ROUTINE ON *.* TO {connection.Profile.User}" : $"GRANT SELECT ON mysql.proc TO {connection.Profile.User}"], false, Timeout);
        // The permissions of a database are for who connects after.
        await window.Model.DisconnectAsync(connection);
        Click(page, "RefreshStoredButton");
        await Until(() => window.Model.SelectedTab is StoredTab { IsLoading: false, Details.Sql: not null });
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("SUM(total)", DefinitionOf(page));
        Assert.False(Find<Control>(page, "HiddenDefinition").IsEffectivelyVisible);
    }, async (session, account, password) =>
    {
        var schema = (await session.ListSchemasAsync(Timeout)).Single(name => account.StartsWith(name));
        await session.ChangeAsync([$"CREATE FUNCTION total_de_cliente (cliente INT) RETURNS DECIMAL(12,2) READS SQL DATA {TotalBody}", "CREATE TRIGGER pedidos_estado BEFORE INSERT ON pedidos FOR EACH ROW SET NEW.estado = 'Nuevo'",
            $"CREATE USER {account} IDENTIFIED BY '{password}'", $"GRANT SELECT ON {schema}.pedidos TO {account}", $"GRANT EXECUTE ON FUNCTION {schema}.total_de_cliente TO {account}"], false, Timeout);
    });

    [Fact]
    public Task FindsARoutineOfPostgreSqlByItsArguments() => InServer("postgresql", async (window, connection, session) =>
    {
        await session.ChangeAsync(
        [
            "CREATE FUNCTION total_de_cliente(cliente int) RETURNS numeric LANGUAGE sql STABLE AS $$\n  SELECT coalesce(sum(total), 0)\n  FROM pedidos\n  WHERE cliente_id = cliente\n$$",
            "CREATE FUNCTION total_de_cliente(cliente int, estado text DEFAULT 'Enviado') RETURNS numeric LANGUAGE sql STABLE AS $$\n  SELECT coalesce(sum(p.total), 0)\n  FROM pedidos p\n  WHERE p.cliente_id = cliente\n    AND p.estado = total_de_cliente.estado\n$$",
            "CREATE FUNCTION anota_total() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NEW; END'",
            "CREATE TRIGGER pedidos_total AFTER UPDATE OF total ON pedidos FOR EACH ROW WHEN (OLD.total IS DISTINCT FROM NEW.total) EXECUTE FUNCTION anota_total()",
            "CREATE SEQUENCE totales_facturas START 1000",
            "CREATE AGGREGATE total_maximo (numeric) (SFUNC = numeric_larger, STYPE = numeric)",
        ], false, Timeout);
        window.KeyPress(Key.P, HeadlessApp.MainKey, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        var palette = window.Overlay.GetControl<Palette>().Single();
        window.KeyTextInput("total_");
        List<string> Found() => [.. palette.GetControl<Border>().Where(row => row.Classes.Contains("entry")).Select(row => Avalonia.Automation.AutomationProperties.GetName(row)!.Trim())];
        await Until(() => Found().Count == 3);
        // Two functions with the same name are seen apart.
        Assert.Equal(
        [
            $"total_de_cliente(integer) {T.Name(FoundKind.Function)} · public", $"total_de_cliente(integer, text) {T.Name(FoundKind.Function)} · public", $"total_maximo(numeric) {T.Name(FoundKind.Aggregate)} · public",
        ], Found());
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.None, null);
        await Until(() => Found().Count == 7);
        Assert.Contains($"pedidos_total {T.FoundIn(T.Name(FoundKind.Trigger), "pedidos", "public")}", Found());
        Shoot(window, "r-find");
        window.KeyTextInput("_de");
        await Until(() => Found().Count == 2);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        var second = new StoredObject("public", "total_de_cliente", StoredKind.Function, "integer, text");
        var page = await ReadAsync(window, second);
        Assert.Contains("p.estado = total_de_cliente.estado", DefinitionOf(page));
        Assert.Equal("total_de_cliente(integer, text)", window.Model.SelectedTab!.Title);

        await window.Model.Explorer.ExpandAsync(window.Model.Explorer.Rows[0]);
        await ExpandSchemaAsync(window, "public");
        var functions = await ExpandAsync(window, StoredKind.Function);
        Assert.Equal(["anota_total()", "total_de_cliente(integer)", "total_de_cliente(integer, text)", "total_maximo(numeric)"], functions.Select(row => row.Name));
        Assert.Equal(T.ShortName(StoredKind.Aggregate), functions[3].Detail);
        // The explorer shows which one is open.
        await window.Model.OpenStoredAsync(connection, functions[1].Stored!);
        Assert.Equal(functions[1], window.Model.Explorer.Selected);
        await window.Model.OpenStoredAsync(connection, second);
        await ReadAsync(window, second);
        Shoot(window, "r-function");

        var trigger = Assert.Single(await ExpandAsync(window, StoredKind.Trigger));
        await window.Model.OpenStoredAsync(connection, trigger.Stored!);
        page = await ReadAsync(window, trigger.Stored!);
        Shoot(window, "r-trigger");
        page.GetControl<Button>().Single(button => Equals(ToolTip.GetTip(button), "public.anota_total()")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await ReadAsync(window, functions[0].Stored!);
        var sequence = Assert.Single(await ExpandAsync(window, StoredKind.Sequence));
        await window.Model.OpenStoredAsync(connection, sequence.Stored!);
        page = await ReadAsync(window, sequence.Stored!);
        Assert.Contains(T.NoneYet, page.GetControl<SelectableTextBlock>().Select(text => text.Text));
    });

    /// <summary>Another session has what is asked, so the answer waits until somebody stops it.</summary>
    [Fact]
    public Task StopsReadingAList() => InServer("postgresql", async (window, connection, session) =>
    {
        await ExpandSchemaAsync(window, "public");
        var server = TestServer.From("KINSQL_TEST_POSTGRESQL")!;
        await using var other = new Npgsql.NpgsqlConnection(new Npgsql.NpgsqlConnectionStringBuilder { Host = server.Host, Port = server.Port, Username = server.User, Password = server.Password, Database = connection.Profile.Database, Pooling = false }.ConnectionString);
        await other.OpenAsync(Timeout);
        await using var transaction = await other.BeginTransactionAsync(Timeout);
        await using (var block = new Npgsql.NpgsqlCommand("LOCK TABLE pg_catalog.pg_trigger IN ACCESS EXCLUSIVE MODE", other, transaction)) await block.ExecuteNonQueryAsync(Timeout);
        var group = GroupOf(window, StoredKind.Trigger);
        PressOn(window, group, Key.Right);
        Assert.True(group.IsLoading);
        PressOn(window, group, Key.Left);
        await Until(() => !group.IsLoading);
        Assert.False(group.IsExpanded);

        var item = new StoredObject("public", "no", StoredKind.Trigger, Table: "pedidos");
        var opening = window.Model.OpenStoredAsync(connection, item);
        await Until(() => window.Page.Content is StoredPage page && Has(page, "StopReadingButton"));
        Click((Control)window.Page.Content!, "StopReadingButton");
        await opening;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(T.Stopped, Texts((Control)window.Page.Content!));
        await transaction.RollbackAsync(Timeout);
        // And the connection is as good as before.
        Assert.Equal(T.NothingHere, Assert.Single(await ExpandAsync(window, StoredKind.Trigger)).Name);
    });
}
