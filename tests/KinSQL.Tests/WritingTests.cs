using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Changes data like a person would, with a SQLite database.</summary>
[Collection("window")]
public sealed class WritingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _database;

    public WritingTests()
    {
        Directory.CreateDirectory(_folder);
        _database = Path.Combine(_folder, "shop.db");
        Do("CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT, total REAL NOT NULL DEFAULT 1); INSERT INTO orders VALUES (1, 'Ana', 12.5), (2, NULL, 3), (3, 'Luis', 7)");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private object? Do(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private string Data() => (string)Do("SELECT group_concat(id || ':' || coalesce(customer, '-') || ':' || total, ' ') FROM (SELECT * FROM orders ORDER BY id)")!;
    private const string Start = "1:Ana:12.5 2:-:3.0 3:Luis:7.0";

    private void Save(DatabaseEnvironment environment)
    {
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(new Profile { Id = "shop", Name = "Shop", Provider = "sqlite", Database = _database, Environment = environment });
    }

    private Task WithModel(DatabaseEnvironment environment, Func<MainModel, Person, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        Save(environment);
        var person = new Person();
        var model = new MainModel(new LocalData(Path.Combine(_folder, "data")), new FakeSecrets(), person);
        await use(model, person);
        await model.CloseAsync();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ConfirmsEachChangeInProduction() => WithModel(DatabaseEnvironment.Production, async (model, person) =>
    {
        var connection = model.Connections[0];
        var tab = model.Open(connection);
        await tab.RunAsync(0, "delete from orders where id = 1");
        Assert.Empty(person.Questions);

        person.Accepts = false;
        await model.AllowWritingAsync(connection, true);
        Assert.False(connection.CanWrite);
        person.Accepts = true;
        await model.AllowWritingAsync(connection, true);
        Assert.True(connection.CanWrite);

        person.Accepts = false;
        await tab.RunAsync(0, "select 1; delete from orders where id = 1; update orders set total = 5 where id = 2");
        Assert.Equal("delete from orders where id = 1;\n\nupdate orders set total = 5 where id = 2;", person.Shown[^1]);
        Assert.Empty(tab.Results);
        // It looks like a read.
        await tab.RunAsync(0, "with a as (select 1) delete from orders");
        Assert.Equal(2, person.Shown.Count);
        Assert.Equal(Start, Data());

        person.Accepts = true;
        await tab.RunAsync(0, "with a as (select 1) delete from orders where id = 1");
        Assert.Equal("2:-:3.0 3:Luis:7.0", Data());
        Assert.False(tab.Results[0].HasProblem, tab.Status);
    });

    [Fact]
    public async Task RemembersTheModeOnlyInDevelopment()
    {
        foreach (var environment in Enum.GetValues<DatabaseEnvironment>())
        {
            await WithModel(environment, async (model, _) =>
            {
                Assert.False(model.Connections[0].CanWrite);
                await model.AllowWritingAsync(model.Connections[0], true);
            });
            await HeadlessApp.Ui.Dispatch(async () =>
            {
                var model = new MainModel(new LocalData(Path.Combine(_folder, "data")), new FakeSecrets(), new Person());
                Assert.Equal(environment == DatabaseEnvironment.Development, model.Connections[0].CanWrite);
                await model.CloseAsync();
                return true;
            }, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public Task AsksOnlyForWholeTablesInDevelopment() => WithModel(DatabaseEnvironment.Development, async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0]);
        await tab.RunAsync(0, "update orders set total = 5 where id = 2");
        Assert.Empty(person.Questions);
        Assert.Equal("1:Ana:12.5 2:-:5.0 3:Luis:7.0", Data());
        person.Accepts = false;
        await tab.RunAsync(0, "update orders set total = 0");
        Assert.Equal("update orders set total = 0;", Assert.Single(person.Shown));
        Assert.Equal("1:Ana:12.5 2:-:5.0 3:Luis:7.0", Data());
    });

    [Fact]
    public Task KeepsATransactionUntilTheUserDecides() => WithModel(DatabaseEnvironment.Development, async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0]);
        await tab.RunAsync(0, "begin; delete from orders where id = 1; select count(*) from orders");
        Assert.True(tab.IsTransactionOpen);
        Assert.Equal(3, tab.Results.Count);
        Assert.Equal(Start, Data());
        await tab.CommitCommand.ExecuteAsync(null);
        Assert.False(tab.IsTransactionOpen);
        Assert.Equal("2:-:3.0 3:Luis:7.0", Data());

        await tab.BeginCommand.ExecuteAsync(null);
        await tab.RunAsync(0, "delete from orders where id = 2");
        // Closing it would undo what was done.
        person.Accepts = false;
        await model.CloseTabCommand.ExecuteAsync(tab);
        Assert.Contains(tab, model.Tabs);
        await model.AllowWritingAsync(model.Connections[0], false);
        Assert.True(model.Connections[0].CanWrite);
        Assert.NotNull(model.UnsavedWork());
        person.Accepts = true;
        await model.CloseTabCommand.ExecuteAsync(tab);
        Assert.Equal("2:-:3.0 3:Luis:7.0", Data());
    });

    [Fact]
    public Task RunsNothingAfterItsTabWasClosed() => WithModel(DatabaseEnvironment.Development, async (model, _) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        // It is still connecting when the tab is closed, or when the connection is.
        foreach (var close in (Func<QueryTab, Task>[])[tab => model.CloseTabCommand.ExecuteAsync(tab), _ => model.DisconnectAsync(model.Connections[0])])
        {
            var tab = model.Open(model.Connections[0]);
            var running = tab.RunAsync(0, "delete from orders where id = 1");
            Assert.True(tab.IsRunning);
            await close(tab);
            await running;
            Assert.Equal(Start, Data());
            Assert.Equal(KinSQL.Desktop.Localization.Texts.Current.Stopped, tab.Status);
            await model.DisconnectAsync(model.Connections[0]);
            Assert.False(model.Connections[0].IsConnected);
        }
    });

    [Fact]
    public Task DoesNotTakeTheEditsToAnotherConnection() => WithModel(DatabaseEnvironment.Development, async (model, person) =>
    {
        var connection = model.Connections[0];
        var other = new Connection(connection.Profile with { Id = "other", Name = "Other" });
        model.Connections.Add(other);
        await model.AllowWritingAsync(connection, true);
        var tab = model.Open(connection);
        await tab.RunAsync(0, "select * from orders");
        tab.Results[0].Edits!.Set(0, 1, "Eva");
        person.Accepts = false;
        await tab.MoveAsync(other, "");
        Assert.Same(connection, tab.Connection);
        Assert.Equal(1, tab.EditCount);
        person.Accepts = true;
        await tab.MoveAsync(other, "");
        Assert.Same(other, tab.Connection);
        Assert.Null(tab.Results[0].Edits);
        await tab.SaveEditsAsync();

        await tab.MoveAsync(connection, "");
        await tab.RunAsync(0, "begin; delete from orders");
        person.Accepts = false;
        await tab.MoveAsync(other, "");
        Assert.True(tab.IsTransactionOpen);
        Assert.Same(connection, tab.Connection);
        Assert.Equal(Start, Data());
    });

    [Fact]
    public Task EditsRowsInTheGrid() => HeadlessApp.Ui.Dispatch(async () =>
    {
        Save(DatabaseEnvironment.Staging);
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        var model = window.Model;
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0], "", "select * from orders order by id");
        await tab.RunAllAsync();
        Dispatcher.UIThread.RunJobs();
        var grid = window.GetVisualDescendants().OfType<ResultGrid>().Single();
        var edits = tab.Results[0].Edits!;
        Assert.NotNull(edits);

        // Writing on a cell starts to edit it.
        grid.View.Select(0, 1);
        grid.View.Focus();
        window.KeyTextInput("E");
        window.KeyTextInput("va");
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        window.KeyTextInput("99.5");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(1, edits.Count);
        // Escape leaves it as it was.
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        window.KeyTextInput("5");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(1, edits.Count);
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        grid.AddRow();
        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        window.KeyTextInput("it's new");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(3, edits.Count);
        MainWindowTests.Shoot(window, "edits");
        Assert.Equal(Start, Data());

        // Somebody changes a row in the meantime: nothing is saved, and nothing is lost.
        Do("UPDATE orders SET total = 13 WHERE id = 1");
        var saving = tab.SaveEditsAsync();
        await Accept(window, "save");
        await saving;
        Assert.Contains("total", tab.Status);
        Assert.Equal("1:Ana:13.0 2:-:3.0 3:Luis:7.0", Data());
        Assert.Equal(3, tab.EditCount);

        Do("UPDATE orders SET total = 12.5 WHERE id = 1");
        saving = tab.SaveEditsAsync();
        await Accept(window, null);
        await saving;
        Assert.Equal("1:Eva:99.5 2:-:3.0 3:it's new:1.0", Data());
        Assert.Equal(0, tab.EditCount);
        Assert.Equal(3, tab.Results[0].Store!.RowCount);
        Dispatcher.UIThread.RunJobs();
        MainWindowTests.Shoot(window, "edited");

        // Without its key a row cannot be edited, and it is said.
        await tab.RunAsync(0, "select customer from orders");
        Assert.Null(tab.Results[0].Edits);
        Assert.NotEmpty(tab.Results[0].EditProblem);
        await model.CloseAsync();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task MovesATableThroughFiles() => WithModel(DatabaseEnvironment.Development, async (model, person) =>
    {
        var connection = model.Connections[0];
        await model.AllowWritingAsync(connection, true);
        await model.ConnectAsync(connection);
        var row = new ExplorerRow(ExplorerKind.Table, new ExplorerRow(ExplorerKind.Connection, null, "Shop") { Connection = connection }, "orders") { Object = new("main", "orders", ObjectKind.Table) };
        string At(string name) => Path.Combine(_folder, name);

        person.Export = new(At("orders.csv"), ExportFormat.Csv);
        await model.ExportTableAsync(row);
        Assert.Contains("3 ", model.SelectedTab!.Status);
        Assert.Equal("id,customer,total\r\n1,Ana,12.5\r\n2,,3.0\r\n3,Luis,7.0\r\n", File.ReadAllText(At("orders.csv")));

        // The ones that are there are not accepted, and are left in another file.
        File.AppendAllText(At("orders.csv"), "4,\"it's, new\",8\r\n");
        person.File = At("orders.csv");
        person.Csv = table => new(',', false, true, true, [.. table.Columns], ImportPolicy.KeepGood);
        await model.ImportCsvAsync(row);
        Assert.Equal(Start + " 4:it's, new:8.0", Data());
        Assert.Contains("orders.rejected.csv", model.SelectedTab!.Status);
        Assert.Equal(3, File.ReadAllLines(At("orders.rejected.csv")).Length);
        Assert.StartsWith("\"2\",,\"3.0\",\"3: ", File.ReadAllLines(At("orders.rejected.csv"))[1]);
        person.Csv = table => new(',', false, true, true, [.. table.Columns], ImportPolicy.AllOrNothing);
        await model.ImportCsvAsync(row);
        Assert.Equal(Start + " 4:it's, new:8.0", Data());

        person.Export = new(At("orders.sql"), ExportFormat.Sql);
        await model.ExportTableAsync(row);
        File.WriteAllText(At("orders.sql"), "DELETE FROM orders;\n" + File.ReadAllText(At("orders.sql")));
        person.File = At("orders.sql");
        // Nothing runs if the question is not answered.
        await model.RunFileAsync(row.Parent!);
        Assert.Contains("2", person.Questions[^1]);
        Do("INSERT INTO orders VALUES (5, 'other', 1)");
        person.Policy = ImportPolicy.AllOrNothing;
        await model.RunFileAsync(row.Parent!);
        Assert.Equal(Start + " 4:it's, new:8.0", Data());

        // Neither half a file, nor a file for a query that fails.
        person.Export = new(At("missing.json"), ExportFormat.Json);
        await model.SelectedTab!.ExportAsync("select * from missing", person.Export);
        Assert.Contains("missing", model.SelectedTab.Status);
        Assert.Equal(3, Directory.GetFiles(_folder, "orders*").Length);
        Assert.False(File.Exists(At("missing.json")));
    });

    [Fact]
    public Task AsksHowToReadACsv() => HeadlessApp.Ui.Dispatch(async () =>
    {
        Save(DatabaseEnvironment.Production);
        File.WriteAllText(Path.Combine(_folder, "a.csv"), "id;Customer;note\n7;Ana;first\n8;;\"second\nline\"\n");
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        var table = new TableInfo([new("id", "INTEGER", false, null, false), new("customer", "TEXT", true, null, false), new("total", "REAL", true, null, false)], []);
        var asking = window.AskCsvAsync("PRODUCTION. a.csv → main.orders", Path.Combine(_folder, "a.csv"), table, isDanger: true);
        await Accept(window, "csv");
        var choice = (await asking)!;
        Assert.Equal((';', true, ImportPolicy.AllOrNothing), (choice.Separator, choice.HasHeader, choice.Policy));
        Assert.Equal(["id", "customer", null], choice.Columns.Select(column => column?.Name));

        var policy = window.AskPolicyAsync("dump.sql has 12 statements.", canUndo: false, isDanger: false);
        await Accept(window, "script");
        Assert.Equal(ImportPolicy.KeepGood, await policy);
        var export = window.AskExportAsync("orders", "main.orders");
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        MainWindowTests.Shoot(window.OwnedWindows[0], "export");
        window.OwnedWindows[0].Close();
        Assert.Null(await export);
        window.FindControl<Button>("AboutButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Accept(window, "about");
        await window.Model.CloseAsync();
        return true;
    }, TestContext.Current.CancellationToken);

    private static async Task Accept(Window window, string? shot)
    {
        for (var i = 0; i < 500 && window.OwnedWindows.Count == 0; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        var dialog = window.OwnedWindows[0];
        Dispatcher.UIThread.RunJobs();
        if (shot != null) MainWindowTests.Shoot(dialog, shot);
        var button = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AcceptButton");
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    }
}
