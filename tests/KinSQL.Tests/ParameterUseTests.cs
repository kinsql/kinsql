using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;
using KinSQL.ProviderTests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Uses parameters like a person would. The ones with a server need KINSQL_TEST_MYSQL or KINSQL_TEST_POSTGRESQL.</summary>
[Collection("window")]
public sealed class ParameterUseTests : IDisposable
{
    private const string Marker = "zqx-5521-private";
    private static readonly Texts T = Texts.Current;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly string _data;

    public ParameterUseTests()
    {
        Directory.CreateDirectory(_folder);
        (_database, _data) = (Path.Combine(_folder, "shop.db"), Path.Combine(_folder, "data"));
        Do("CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT, total REAL NOT NULL DEFAULT 1); INSERT INTO orders VALUES (1, 'Ana', 12.5), (2, NULL, 3), (3, 'Luis', 7)");
    }

    public void Dispose() => Finding.Delete(_folder);

    private static CancellationToken Timeout => TestContext.Current.CancellationToken;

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

    private Profile Shop(DatabaseEnvironment environment) => new() { Id = "shop", Name = "Shop", Provider = "sqlite", Database = _database, Environment = environment };

    private Task WithModel(Profile profile, Func<MainModel, Person, Task> use, string password = "") => HeadlessApp.Ui.Dispatch(async () =>
    {
        using (var data = new LocalData(_data)) data.Save(profile);
        var person = new Person();
        person.Passwords["password"] = password;
        var model = new MainModel(new LocalData(_data), new FakeSecrets { Saved = { [$"{profile.Id}/password"] = password } }, person);
        try
        {
            await use(model, person);
        }
        finally
        {
            await model.CloseAsync();
            Settings.Current = new();
        }
        return true;
    }, Timeout);

    private async Task WithServer(string engine, DatabaseEnvironment environment, Func<MainModel, Person, Task> use)
    {
        var server = TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL");
        if (server == null) Assert.Skip($"There is no server of {engine} for the tests");
        var provider = Desktop.Providers.Find(engine);
        var name = TestServer.NewDatabase();
        var settings = server.Settings with { CanWrite = true, Database = engine == "mysql" ? "" : "postgres" };
        await using (var admin = await provider.OpenAsync(settings, Timeout)) await admin.ChangeAsync([$"CREATE DATABASE {name}"], false, Timeout);
        try
        {
            await using (var session = await provider.OpenAsync(settings with { Database = name }, Timeout))
                await session.ChangeAsync(["CREATE TABLE orders (id INTEGER PRIMARY KEY, customer VARCHAR(80), total DECIMAL(10,2))", "INSERT INTO orders VALUES (1, 'Ana', 12.5), (2, NULL, 3), (3, 'Luis', 7)"], false, Timeout);
            await WithModel(new() { Id = "shop", Name = "Shop", Provider = engine, Host = server.Host, Port = server.Port, User = server.User, Database = name, Encryption = Encryption.Preferred, Environment = environment }, use, server.Password);
        }
        finally
        {
            await using var admin = await provider.OpenAsync(settings, CancellationToken.None);
            await admin.ChangeAsync([$"DROP DATABASE IF EXISTS {name}"], false, CancellationToken.None);
        }
    }

    /// <summary>Writes the values that are given, by name. The type is the one that is offered, unless it is said.</summary>
    private static Func<ParameterValue, ParameterValue> Values(params (string Name, string? Text, ParameterType? Type, bool IsSecret)[] values) => value =>
    {
        var found = values.Single(written => written.Name == value.Name);
        return value with { Text = found.Text, Type = found.Type ?? value.Type, IsSecret = found.IsSecret };
    };

    private static string? Cell(QueryTab tab, long row = 0, int column = 0, int result = 0)
    {
        Assert.True(tab.Results[result].Store!.TryRead(row, out var found));
        var cells = found.Cells();
        for (var i = 0; i <= column; i++) cells.Next();
        return cells.IsNull ? null : cells.Text();
    }

    [Fact]
    public Task AsksForTheValuesBeforeRunning() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        var tab = model.Open(model.Connections[0], "", "select customer from orders where id = :id limit :n;\nselect :id, ':not', customer from orders where total > :total");
        // Going back runs nothing.
        await tab.RunAllAsync();
        Assert.Empty(tab.Results);
        Assert.Equal(["id", "n", "total"], person.Requests.Single().Known.Select(value => value.Name));
        // What says how many rows can only be a number.
        Assert.Equal([ParameterType.Text, ParameterType.Integer, ParameterType.Text], person.Requests[0].Known.Select(value => value.Type));

        person.Writes = Values(("id", "3", ParameterType.Integer, false), ("n", "10", null, false), ("total", "5", ParameterType.Decimal, false));
        await tab.RunAllAsync();
        Assert.Equal([QueryOutcome.Complete, QueryOutcome.Complete], tab.Results.Select(result => result.Outcome!.Value));
        Assert.Equal("Luis", Cell(tab));
        Assert.Equal(["3", ":not", "Ana"], [Cell(tab, 0, 0, 1), Cell(tab, 0, 1, 1), Cell(tab, 0, 2, 1)]);

        // The next time, what was written is there. Only what runs is asked.
        await tab.RunAsync(0, "");
        Assert.Equal([new("id", ParameterType.Integer, "3"), new("n", ParameterType.Integer, "10")], person.Requests[^1].Known);
        // A tab does not know the values of another one.
        var other = model.Open(model.Connections[0], "", "select :id");
        await other.RunAllAsync();
        Assert.Equal("", person.Requests[^1].Known.Single().Text);

        // Nothing is asked if there are none.
        var asked = person.Requests.Count;
        await tab.RunAsync(0, "select 'a:b', ':a' -- :c");
        Assert.Equal((asked, "a:b"), (person.Requests.Count, Cell(tab)));
    });

    [Fact]
    public Task CanBeTurnedOff() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        model.Settings.UsesParameters = false;
        person.Writes = _ => throw new InvalidOperationException();
        var tab = model.Open(model.Connections[0], "", "select :id");
        await tab.RunAllAsync();
        // SQLite says by itself that there is no value.
        Assert.Equal(QueryOutcome.Failed, tab.Results.Single().Outcome);
        Assert.Empty(person.Requests);
    });

    [Fact]
    public Task WhatIsRefusedDoesNotAsk() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        var tab = model.Open(model.Connections[0]);
        await tab.RunAsync(0, "delete from orders where id = :id");
        await tab.RunAsync(0, "select :a, ?");
        Assert.Equal(T.Refused(new(RefusalReason.OtherMarks, "?")), tab.Status);
        Assert.Empty(person.Requests);
        Assert.Empty(tab.Results);
        Assert.Equal(Start, Data());
    });

    [Fact]
    public Task AConfirmationShowsTheValues() => WithModel(Shop(DatabaseEnvironment.Production), async (model, person) =>
    {
        var connection = model.Connections[0];
        await model.AllowWritingAsync(connection, true);
        var tab = model.Open(connection);
        const string sql = "update orders set customer = :name, total = :total where id = :id";
        var line = string.Join("\n", "o'neil", "delete from orders; --");
        person.Writes = Values(("name", line, null, false), ("total", "9.50", ParameterType.Decimal, true), ("id", "2", ParameterType.Integer, false));
        person.Accepts = false;
        await tab.RunAsync(0, sql);
        Assert.Equal($"-- :name = 'o'neil↵delete from orders; --'  ({T.Name(ParameterType.Text)})\n-- :total = •••  ({T.Name(ParameterType.Decimal)}, {T.ConfidentialValue})\n-- :id = 2  ({T.Name(ParameterType.Integer)})\n\n{sql};", person.Shown[^1]);
        Assert.Equal(Start, Data());
        Assert.Empty(tab.Results);

        person.Accepts = true;
        await tab.RunAsync(0, sql);
        Assert.Equal($"1:Ana:12.5 2:{line}:9.5 3:Luis:7.0", Data());

        // It looks like a read, and the file refuses it. The values are seen also there.
        person.Writes = Values(("id", null, null, false), ("where", "", null, false));
        await tab.RunAsync(0, "with a as (select 1) update orders set customer = :id where id = 1 and '' = :where");
        Assert.Contains($"-- :id = NULL\n-- :where = ''  ({T.EmptyValue})\n\n", person.Shown[^1]);
        Assert.StartsWith("1:-:12.5", Data());
    });

    /// <summary>The name of a parameter does not hide that there is no condition.</summary>
    [Fact]
    public Task AWholeTableIsAskedWithAnyName() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        person.Writes = Values(("where", "0", ParameterType.Integer, false));
        person.Accepts = false;
        await model.Open(model.Connections[0]).RunAsync(0, "update orders set total = :where");
        Assert.StartsWith("-- :where = 0", Assert.Single(person.Shown));
        Assert.Equal(Start, Data());
    });

    [Fact]
    public Task EditsExportsAndExplainsWithTheSameValues() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0], "", "select id, customer, total from orders where total < :most order by id");
        person.Writes = Values(("most", "10", ParameterType.Integer, false));
        await tab.RunAllAsync();
        var result = tab.Results.Single();
        Assert.Equal(2, result.Store!.RowCount);
        Assert.NotNull(result.Edits);

        // The rows are read again with the values of this result, and nobody is asked.
        person.Writes = Values(("most", "100", ParameterType.Integer, false));
        result.Edits!.Set(0, 1, "Eva");
        await tab.SaveEditsAsync();
        Assert.Equal("1:Ana:12.5 2:Eva:3.0 3:Luis:7.0", Data());
        Assert.Equal((2L, "Eva"), (result.Store!.RowCount, Cell(tab, 0, 1)));
        Assert.Single(person.Requests);

        var file = Path.Combine(_folder, "orders.csv");
        person.Export = new(file, ExportFormat.Csv);
        await model.ExportCommand.ExecuteAsync(null);
        Assert.Equal(3, File.ReadAllLines(file).Length);
        Assert.Single(person.Requests);

        await tab.AnalyzeAsync(0, "");
        Assert.NotNull(tab.Plan);
        Assert.Equal(2, person.Requests.Count);
        person.Writes = null;
        await tab.AnalyzeAsync(0, "");
        Assert.Null(tab.Plan);
    });

    [Fact]
    public Task AFileWithParametersDoesNotRun() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var file = Path.Combine(_folder, "changes.sql");
        File.WriteAllText(file, "delete from orders where id = 1;\n\ndelete from orders where id = :id;");
        person.Policy = Core.Transfer.ImportPolicy.AllOrNothing;
        var tab = model.Open(model.Connections[0]);
        await tab.RunFileAsync(file);
        Assert.Equal(T.FileHasParameters("id", 3), tab.Status);
        Assert.Equal(Start, Data());
    });

    /// <summary>Everything that is written in the disk, while it is open and after it closes.</summary>
    [Fact]
    public async Task TheValuesAreNeverSaved()
    {
        await WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
        {
            await model.AllowWritingAsync(model.Connections[0], true);
            var tab = model.Open(model.Connections[0], "", "select customer, :seen from orders where id = :id");
            person.Writes = value => value with { Text = value.Name == "id" ? "1" : $"{Marker} value", IsSecret = value.Name == "hidden" };
            await tab.RunAllAsync();
            Assert.Equal($"{Marker} value", Cell(tab, 0, 1));
            await tab.RunAsync(0, "select :seen from missing");
            await tab.RunAsync(0, "insert into orders (customer) values (:seen), (:hidden)");
            Assert.Equal(QueryOutcome.Complete, tab.Results.Single().Outcome);
            await tab.AnalyzeAsync(0, "select * from orders where customer = :hidden");
            await model.SaveQueryCommand.ExecuteAsync(null);
            for (var i = 0; i < 500 && (await model.ReadHistoryAsync()).Count < 3; i++) await Task.Delay(10);
            var history = await model.ReadHistoryAsync();
            Assert.Equal(3, history.Count);
            Assert.All(history, entry => Assert.Contains(":seen", entry.Text));
            Assert.DoesNotContain(Marker, AllFiles());
        });
        Assert.DoesNotContain(Marker, AllFiles());
        // The search works: the text of the tabs is there.
        Assert.Contains("where id = :id", AllFiles());
        await WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
        {
            await model.Queries.First().RunAllAsync();
            Assert.All(person.Requests.Single().Known, value => Assert.Equal("", value.Text));
        });
    }

    private string AllFiles()
    {
        var all = new StringBuilder();
        foreach (var path in Directory.GetFiles(_data, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(path) == "tabs.lock") continue;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            all.Append(Encoding.UTF8.GetString(bytes)).Append(Encoding.Unicode.GetString(bytes));
        }
        return all.ToString();
    }

    [Theory]
    [InlineData("o'neil123", "Duplicate entry 'o'neil123' for key", "Duplicate entry '•••' for key")]
    [InlineData("o'neil123", @"near 'x = 'o\'neil123' at line 1", "near 'x = '•••' at line 1")]
    [InlineData("o'neil123", "near ''o''nei' at line 1", "near ''•••' at line 1")]
    [InlineData("7", "the value 7 of 70 rows, 17", "the value ••• of 70 rows, 17")]
    [InlineData("table1", "The table does not exist", "The table does not exist")]
    [InlineData("", "nothing", "nothing")]
    public void AConfidentialValueIsTakenOutOfAText(string value, string text, string expected)
    {
        Assert.Equal(expected, ParameterTexts.Hide(text, [new("a", ParameterType.Text, value, true)]));
        Assert.Equal(text, ParameterTexts.Hide(text, [new("a", ParameterType.Text, value)]));
    }

    [Fact]
    public Task AClosedTabForgetsTheValues() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        person.Writes = value => value with { Text = "1" };
        var tab = model.Open(model.Connections[0], "", "select :id");
        await tab.RunAllAsync();
        var result = tab.Results.Single();
        Assert.NotNull(result.Values);
        await model.CloseTabCommand.ExecuteAsync(tab);
        Assert.Null(result.Values);
    });

    // With a server

    /// <summary>MySQL cannot refuse what a function changes inside a transaction, so each read is confirmed, and its values are seen.</summary>
    [Fact]
    public Task AReadInATransactionOfProductionShowsItsValues() => WithServer("mysql", DatabaseEnvironment.Production, async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0]);
        person.Writes = Values(("id", "2", ParameterType.Integer, false), ("total", "4.25", ParameterType.Decimal, false));
        await tab.RunAsync(0, "begin; update orders set total = :total where id = :id");
        Assert.Equal(TransactionState.Open, tab.Transaction);
        var questions = person.Questions.Count;
        person.Accepts = false;
        await tab.RunAsync(0, "select total from orders where id = :id");
        Assert.Equal(questions + 1, person.Questions.Count);
        Assert.Equal($"-- :id = 2  ({T.Name(ParameterType.Integer)})\n\nselect total from orders where id = :id;", person.Shown[^1]);
        person.Accepts = true;
        await tab.RunAsync(0, "select total from orders where id = :id");
        Assert.Equal("4.25", Cell(tab));
        // It is asked also before it is written to a file.
        person.Export = new(Path.Combine(_folder, "a.csv"), ExportFormat.Csv);
        person.Shown.Clear();
        await model.ExportCommand.ExecuteAsync(null);
        Assert.StartsWith("-- :id = 2", Assert.Single(person.Shown));
        await tab.RollbackCommand.ExecuteAsync(null);
    });

    [Theory]
    [InlineData("mysql")]
    [InlineData("postgresql")]
    public Task WhatTheServerRepeatsIsHidden(string engine) => WithServer(engine, DatabaseEnvironment.Development, async (model, person) =>
    {
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0]);
        // MariaDB does not write double quotes well in the JSON of a plan, and then there is no plan.
        var secret = engine == "mysql" ? "zqx'5521\\private" : "zqx'5521\\\"private";
        person.Writes = value => value with { Text = secret, IsSecret = true };
        // A wrong number, a syntax error next to the value, and a plan.
        var wrong = engine == "mysql" ? "select cast(:a as time), :a from orders oops where oops.missing = :a" : "select id from orders where id = :a";
        foreach (var sql in new[] { wrong, "select * from :a", "select 1 from orders where customer = :a and" })
        {
            await tab.RunAsync(0, sql);
            var result = tab.Results.Single();
            Assert.Equal(QueryOutcome.Failed, result.Outcome);
            Assert.DoesNotContain("5521", result.Message + tab.Status + result.Failure);
        }
        await tab.AnalyzeAsync(0, "select id from orders where customer = :a");
        Assert.True(tab.Plan != null, tab.PlanProblem);
        Assert.DoesNotContain("5521", tab.Plan.Text + string.Join("", tab.Plan.Roots.SelectMany(root => root.All())));
        Assert.Contains(ParameterTexts.Hidden, tab.Plan.Text);
        // Without the mark, it is what the server said.
        person.Writes = value => value with { Text = "visible", IsSecret = false };
        await tab.AnalyzeAsync(0, "select id from orders where customer = :a");
        Assert.Contains("visible", tab.Plan!.Text);
    });

    /// <summary>Looking for the parameters of 10 MB is done away from the window.</summary>
    [Fact]
    public Task ALongScriptWithParametersDoesNotStopTheWindow() => WithModel(Shop(DatabaseEnvironment.Development), async (model, person) =>
    {
        const string line = "insert into orders (customer, total) values ('at 10:30', :total);\n";
        var tab = model.Open(model.Connections[0], "", string.Concat(Enumerable.Repeat(line, 10_000_000 / line.Length)));
        await model.AllowWritingAsync(model.Connections[0], true);
        // It goes back, so nothing runs.
        person.Writes = null;
        // The best of some, because the computer can be busy with something else.
        var shortest = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var running = tab.RunAllAsync();
            var longest = 0.0;
            while (!running.IsCompleted)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Task.Delay(5, Timeout);
                longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds);
            }
            await running;
            shortest = Math.Min(shortest, longest);
        }
        Assert.Equal(["total"], person.Requests[0].Known.Select(value => value.Name));
        Assert.Equal(Start, Data());
        TestContext.Current.SendDiagnosticMessage($"The window waited {shortest:0} ms");
        Assert.True(shortest < 400, $"{shortest:0} ms");
    });

    // The dialog

    private Task InWindow(Func<MainWindow, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        using (var data = new LocalData(_data)) data.Save(Shop(DatabaseEnvironment.Production));
        var window = new MainWindow(_data, [], new FakeSecrets());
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
    }, Timeout);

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

    private static T2 Find<T2>(Control inside, string name) where T2 : Control => inside.GetControl<T2>().Single(control => control.Name == name);

    private static void Shoot(MainWindow window, string name)
    {
        MainWindowTests.Shoot(window, name);
        window.Model.Settings.Theme = ColorTheme.Dark;
        MainWindowTests.Shoot(window, $"{name}-dark");
        window.Model.Settings.Theme = ColorTheme.Light;
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task TheDialogChecksEachValue() => InWindow(async window =>
    {
        var model = window.Model;
        var tab = model.Open(model.Connections[0], "", "SELECT id, customer, total\nFROM orders\nWHERE total > :minimum\n  AND (customer = :customer OR :customer IS NULL)\n  AND id <> :id AND :api_token <> ''");
        var running = tab.RunAllAsync();
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        Assert.Equal(T.ParametersTitle, dialog.Title);
        await Until(() => Find<TextBox>(dialog, "ParameterBox0").IsFocused);
        window.KeyTextInput("10.5");
        // A name like this one is confidential unless it is said that it is not.
        Assert.True(Find<CheckBox>(dialog, "ParameterSecret3").IsChecked);
        Assert.Equal('●', Find<TextBox>(dialog, "ParameterBox3").PasswordChar);
        Find<TextBox>(dialog, "ParameterBox3").Text = "abc";
        Find<ComboBox>(dialog, "ParameterType0").SelectedIndex = (int)ParameterType.Integer;
        Find<ComboBox>(dialog, "ParameterType2").SelectedIndex = (int)ParameterType.Integer;
        Find<TextBox>(dialog, "ParameterBox2").Text = "2";
        Find<CheckBox>(dialog, "ParameterNull1").IsChecked = true;
        Assert.False(Find<TextBox>(dialog, "ParameterBox1").IsEnabled);

        // Enter accepts it from a value, and the one that is wrong keeps it open.
        Find<TextBox>(dialog, "ParameterBox2").Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Until(() => Find<TextBox>(dialog, "ParameterBox0").IsFocused);
        Assert.Contains(T.WrongValue("minimum", ParameterType.Integer), dialog.GetControl<SelectableTextBlock>().Select(text => text.Text));
        Shoot(window, "g-parameters-problem");
        Find<ComboBox>(dialog, "ParameterType0").SelectedIndex = (int)ParameterType.Decimal;
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await running;
        Assert.Equal(QueryOutcome.Complete, tab.Results.Single().Outcome);
        Assert.Equal(1, tab.Results[0].Store!.RowCount);

        // What was confidential is not shown by taking the mark away.
        running = tab.RunAllAsync();
        await Until(() => window.Asking != null && window.Asking != dialog);
        dialog = window.Asking!;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("10.5", Find<TextBox>(dialog, "ParameterBox0").Text);
        Shoot(window, "g-parameters");
        Find<CheckBox>(dialog, "ParameterSecret3").IsChecked = false;
        Assert.Equal("", Find<TextBox>(dialog, "ParameterBox3").Text);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await running;
        Assert.Single(tab.Results);
    });

    /// <summary>A text that is pasted keeps its lines.</summary>
    [Fact]
    public Task AValueCanHaveSeveralLines() => InWindow(async window =>
    {
        var tab = window.Model.Open(window.Model.Connections[0], "", "select :a");
        var running = tab.RunAllAsync();
        await Until(() => window.Asking != null);
        await Until(() => Find<TextBox>(window.Asking!, "ParameterBox0").IsFocused);
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(window.Clipboard!, "one\ntwo");
        Find<TextBox>(window.Asking!, "ParameterBox0").Paste();
        await Until(() => Find<TextBox>(window.Asking!, "ParameterBox0").Text is { Length: > 0 });
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await running;
        Assert.Equal("one\ntwo", Cell(tab)!.ReplaceLineEndings("\n"));
    });

    [Fact]
    public Task TheConfirmationOfProductionIsSeen() => InWindow(async window =>
    {
        var model = window.Model;
        var allowing = model.AllowWritingAsync(model.Connections[0], true);
        await Until(() => window.Asking != null);
        window.Asking!.Close(true);
        await allowing;
        var tab = model.Open(model.Connections[0], "", "UPDATE orders\nSET customer = :customer, total = :total\nWHERE id = :id AND :access_token <> ''");
        var running = tab.RunAllAsync();
        await Until(() => window.Asking is { } asking && asking.Title == T.ParametersTitle);
        var dialog = window.Asking!;
        Dispatcher.UIThread.RunJobs();
        Find<TextBox>(dialog, "ParameterBox0").Text = "Lucía Torres";
        Find<ComboBox>(dialog, "ParameterType1").SelectedIndex = (int)ParameterType.Decimal;
        Find<TextBox>(dialog, "ParameterBox1").Text = "1234.50";
        Find<ComboBox>(dialog, "ParameterType2").SelectedIndex = (int)ParameterType.Integer;
        Find<TextBox>(dialog, "ParameterBox2").Text = "3";
        Find<TextBox>(dialog, "ParameterBox3").Text = Marker;
        Find<Button>(dialog, "AcceptButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.Asking is { } asking && asking != dialog);
        Dispatcher.UIThread.RunJobs();
        var shown = window.Asking!.GetControl<TextBox>().Single().Text!;
        Assert.Contains("-- :total = 1234.50", shown);
        Assert.DoesNotContain(Marker, shown);
        Shoot(window, "g-parameters-confirm");
        window.Asking!.Close(false);
        await running;
        Assert.Equal(Start, Data());
    });
}
