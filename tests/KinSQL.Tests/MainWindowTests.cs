using Avalonia.VisualTree;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Explorer;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Uses the window like a person would, with a SQLite database.</summary>
[Collection("window")]
public sealed class MainWindowTests : IDisposable
{
    private const int Tables = 1000;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly Profile _profile;
    private readonly FakeSecrets _secrets = new();

    public MainWindowTests()
    {
        Directory.CreateDirectory(_folder);
        _database = Path.Combine(_folder, "shop.db");
        using (var connection = new SqliteConnection($"Data Source={_database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "BEGIN; CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT, total REAL); INSERT INTO orders VALUES (1, 'Ana', 12.5), (2, NULL, 3);" +
                "CREATE VIEW big_orders AS SELECT * FROM orders;" + string.Concat(Enumerable.Range(1, Tables).Select(i => $"CREATE TABLE t{i:0000} (id INTEGER);")) + "COMMIT";
            command.ExecuteNonQuery();
        }
        _profile = new Profile { Name = "Shop", Provider = "sqlite", Database = _database, Environment = DatabaseEnvironment.Production };
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(_profile);
    }

    public void Dispose() => Finding.Delete(_folder);

    private Task InWindow(Func<MainWindow, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], _secrets);
        window.Show();
        await use(window);
        await window.Model.CloseAsync();
        return true;
    }, TestContext.Current.CancellationToken);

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

    /// <summary>To look at it by hand: KINSQL_SHOTS is a folder.</summary>
    internal static void Shoot(TopLevel window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame();
        // Whoever uses a screen reader hears what each control is, in all the screens.
        var unnamed = window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is ListBoxItem or Button or TextBox or ComboBox or ListBox && control is { IsEffectivelyVisible: true, TemplatedParent: null })
            .Select(control => (control, name: ControlAutomationPeer.CreatePeerForElement(control).GetName() ?? ""))
            .Where(found => found.name.Length == 0 || found.name.Contains("KinSQL.") || found.name.Contains(" { "))
            .Select(found => $"{found.control.GetType().Name} {found.control.Name} «{found.name}»").Distinct().ToList();
        Assert.True(unnamed.Count == 0, $"{name}: {string.Join(" | ", unnamed)}");
        if (Environment.GetEnvironmentVariable("KINSQL_SHOTS") is { Length: > 0 } folder) frame?.Save(Path.Combine(folder, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Fact]
    public Task KeepsTheTunnelAndTheCertificatesOfAConnection() => HeadlessApp.Ui.Dispatch(() =>
    {
        var file = Path.Combine(_folder, "key.pem");
        File.WriteAllText(file, "");
        var profile = _profile with
        {
            Provider = "postgresql",
            Host = "db",
            Port = 5432,
            User = "me",
            Encryption = Encryption.Verified,
            Options = new() { Hops = [new() { Host = "jump", User = "me", Login = SshLogin.Agent }, new() { Host = "inside", Port = 2222, User = "me", KeyFile = file }], AuthorityFile = file },
        };
        var form = new ConnectionForm(profile);
        var window = new Window { Content = new Border { Padding = new(20), Child = form }, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        Shoot(window, "connection");
        Assert.Null(form.Problem());
        Assert.Equivalent(profile, form.ToProfile(), strict: true);
        File.Delete(file);
        Assert.Contains(file, form.Problem());
        window.Close();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ExploresAThousandTables() => InWindow(async window =>
    {
        var explorer = window.Model.Explorer;
        await explorer.ExpandAsync(explorer.Rows[0]);
        // The connection, its schema, the groups of tables, views and triggers, and the tables.
        Assert.Equal(Tables + 1 + 5, explorer.Rows.Count);
        Assert.Equal("1", explorer.Rows.Single(row => row.Kind == ExplorerKind.Views).Detail);
        Shoot(window, "explorer");
        var list = window.Explorer.Rows.GetControl<ListBoxItem>();
        Assert.InRange(list.Count, 5, 100);

        var orders = explorer.Rows.Single(row => row.Name == "orders");
        await explorer.ExpandAsync(orders);
        Assert.Equal(["id", "customer", "total"], explorer.Rows.Where(row => row.Parent == orders).Select(row => row.Name));
        explorer.Filter = "ORDER";
        Assert.Equal(["orders", "id", "customer", "total"], explorer.Rows.Where(row => row.Kind is ExplorerKind.Table or ExplorerKind.Key or ExplorerKind.Column).Select(row => row.Name));
        Assert.InRange(explorer.Rows.Count, 8, 10);
        explorer.Collapse(orders);
        explorer.Filter = "";
        Assert.Equal(Tables + 1 + 5, explorer.Rows.Count);

        await window.Model.DisconnectAsync(window.Model.Connections[0]);
        Assert.Single(explorer.Rows);
    });

    [Fact]
    public Task RunsAScriptAndRemembersIt() => InWindow(async window =>
    {
        var tab = window.Model.Open(window.Model.Connections[0], "", "select * from orders;\nselect count(*) n from orders;\nselect * from missing;\nselect 4");
        await tab.RunAllAsync();
        Assert.Equal(3, tab.Results.Count);
        Assert.Equal([false, false, true], tab.Results.Select(result => result.HasProblem));
        Assert.Contains("missing", tab.Status);
        tab.Selected = tab.Results[0];
        Shoot(window, "script");
        Assert.Equal(2, tab.Results[0].Store!.RowCount);

        await tab.RunAsync(caret: 25, selection: "");
        Assert.Equal("select count(*) n from orders", Assert.Single(tab.Results).Sql);
        await tab.RunAsync(0, "delete from orders");
        Assert.Contains("delete", tab.Status, StringComparison.OrdinalIgnoreCase);

        // It is written in the background.
        for (var i = 0; i < 100 && (await window.Model.ReadHistoryAsync()).Count < 4; i++) await Task.Delay(20);
        Assert.Equal(4, (await window.Model.ReadHistoryAsync()).Count);
        Assert.Equal(2, (await window.Model.ReadHistoryAsync("count(*)")).Count);
        Assert.Empty(await window.Model.ReadHistoryAsync("", "another"));
    });

    [Fact]
    public async Task RestoresTheTabsWithoutRunningAnything()
    {
        await InWindow(async window =>
        {
            window.Model.Open(window.Model.Connections[0], "", "select 'one'");
            window.Model.Open(null, "", "alter user a identified by 'x1'");
            await Task.CompletedTask;
        });
        await InWindow(async window =>
        {
            Assert.Equal(["select 'one'", "alter user a identified by '***'"], window.Model.Queries.Select(tab => tab.Document.Text.Text));
            Assert.Equal("Shop", window.Model.Tabs[0].Connection!.Name);
            Assert.False(window.Model.Connections[0].IsConnected);
            Assert.All(window.Model.Queries, tab => Assert.Empty(tab.Results));
            await window.Model.CloseTabCommand.ExecuteAsync(window.Model.Tabs[0]);
        });
        await InWindow(window =>
        {
            Assert.Single(window.Model.Tabs);
            return Task.CompletedTask;
        });
        foreach (var file in Directory.GetFiles(Path.Combine(_folder, "data"), "kinsql.db*"))
            Assert.DoesNotContain("x1", File.ReadAllText(file));
    }

    [Fact]
    public Task SuggestsWhatTheServerHas() => InWindow(async window =>
    {
        var connection = window.Model.Connections[0];
        await window.Model.ConnectAsync(connection);
        async Task<string[]> Names(string sql)
        {
            var caret = sql.IndexOf('|');
            var document = new SqlDocument(connection.Provider.Dialect, sql.Remove(caret, 1));
            var (statement, start) = Suggestions.StatementAt(document, caret);
            var (_, prefix, items) = await Suggestions.FindAsync(statement, caret - start, document.Dialect, connection.Catalog, "");
            return [.. items.Where(item => item.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(item => item.Name)];
        }
        Assert.Equal(["big_orders"], await Names("select 1; select * from big|"));
        Assert.Equal(["id", "customer", "total"], await Names("select o.| from orders o; select 2"));
        Assert.Contains("customer", await Names("select | from orders"));
        Assert.Contains("orders", await Names("select * from main.|"));
        Assert.DoesNotContain("customer", await Names("select * from orders; select |"));
        Assert.Contains("SELECT", await Names("sel|"));
        Assert.Empty(await Names("select 'orders|"));
    });

    [Fact]
    public Task KeepsThePlaceOfEachTab() => InWindow(async window =>
    {
        var first = window.Model.Open(window.Model.Connections[0], "", "select * from orders");
        await first.RunAllAsync();
        await Until(() => window.Query.Results.Store == first.Results[0].Store);
        window.Query.Editor.CaretOffset = 7;
        window.Query.Results.View.Select(1, 2);
        var second = window.Model.Open(null, "", "select 2");
        await Until(() => window.Query.Editor.Document == second.Document.Text);
        Assert.Null(window.Query.Results.Store);
        window.Model.SelectedTab = first;
        await Until(() => window.Query.Editor.Document == first.Document.Text);
        Assert.Equal(7, window.Query.Editor.CaretOffset);
        Assert.Equal("3.0", window.Query.Results.View.SelectedText());
    });

    [Fact]
    public Task EditsALongScriptWithoutWaiting() => InWindow(async window =>
    {
        var line = "insert into orders (id, name) values (1, 'some text');\n";
        window.Model.Open(null, "", string.Concat(Enumerable.Repeat(line, 10_000_000 / line.Length)));
        await Until(() => window.Query.Editor.Document.LineCount > 1000);
        var editor = window.Query.Editor;
        editor.CaretOffset = 5_000_000;
        var times = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            editor.TextArea.PerformTextInput("x");
            Dispatcher.UIThread.RunJobs();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        TestContext.Current.SendDiagnosticMessage($"A key takes {times[20]:0} ms");
        Assert.True(times[20] < 100, $"{times[20]:0} ms");
        Shoot(window, "long");
    });
}

internal static class Finding
{
    /// <summary>In Windows an antivirus can still be reading a file that was just closed. One that stays open is an error.</summary>
    public static void Delete(string folder)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(folder, true);
                return;
            }
            catch (IOException) when (i < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    public static List<T> GetControl<T>(this Control control) where T : Control => [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(control).OfType<T>()];
}

/// <summary>Remembers the secrets only while the test lasts.</summary>
internal sealed class FakeSecrets : SecretStore
{
    public Dictionary<string, string> Saved { get; } = [];
    public override string? Read(string name) => Saved.GetValueOrDefault(name);
    public override bool Save(string name, string secret) { Saved[name] = secret; return true; }
    public override void Delete(string name) => Saved.Remove(name);
}
