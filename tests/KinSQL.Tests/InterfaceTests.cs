using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The screens, one by one, with a small shop in SQLite.</summary>
[Collection("window")]
public sealed class InterfaceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public InterfaceTests()
    {
        Directory.CreateDirectory(_folder);
        var database = Path.Combine(_folder, "comercio.db");
        using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL, ciudad TEXT);
                CREATE TABLE pedidos (id INTEGER PRIMARY KEY, cliente TEXT NOT NULL, estado TEXT NOT NULL DEFAULT 'Pendiente', total REAL, creado_en DATETIME);
                CREATE TABLE productos (id INTEGER PRIMARY KEY, nombre TEXT);
                CREATE TABLE inventario (id INTEGER PRIMARY KEY, cantidad INTEGER);
                CREATE VIEW ventas AS SELECT * FROM pedidos;
                INSERT INTO pedidos VALUES (1048, 'Lucía Torres', 'Entregado', 128.5, '2026-12-29 11:42'), (1047, 'Mateo Ruiz', 'Enviado', 76, '2026-12-29 09:18'), (1046, 'Sofía Martín', 'Pendiente', 249.9, '2026-12-28 16:05'),
                    (1045, 'Diego Navarro', 'Entregado', 54.25, '2026-12-27 13:37'), (1044, 'Valentina Vega', 'Entregado', 1185, '2026-12-26 10:21'), (1043, 'Emma Gil', 'Enviado', NULL, '2026-12-24 15:52');
                """;
            command.ExecuteNonQuery();
        }
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(new Profile { Id = "shop", Name = "Comercio local", Provider = "sqlite", Database = database, Environment = DatabaseEnvironment.Staging });
    }

    public void Dispose() => Finding.Delete(_folder);

    private Task InWindow(Func<MainWindow, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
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

    private static Button Find(Control window, string name) => window.GetControl<Button>().Single(button => button.Name == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private const string Recent = "-- Pedidos de los últimos 30 días\nSELECT\n  id, cliente, estado, total, creado_en\nFROM main.pedidos\nWHERE creado_en >= date('now', '-300 days')\nORDER BY creado_en DESC\nLIMIT 100;";

    [Fact]
    public Task ShowsRowsAndFindsAmongThem() => InWindow(async window =>
    {
        var model = window.Model;
        Shoot(window, "s-welcome");
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        var tab = model.Open(model.Connections[0], "", Recent, "Pedidos recientes");
        Shoot(window, "s-empty");
        await tab.RunAllAsync();
        Shoot(window, "s-workspace");
        var grid = window.Query.Results;
        Assert.Equal((1, 6, 6), grid.Range);

        window.Query.ResultFilter.Text = "ENTREG";
        await Until(() => grid.Range.All == 3);
        // The rows are the ones of the result, also to copy and to edit them.
        grid.View.Focus();
        window.KeyPress(Key.Home, HeadlessApp.MainKey, PhysicalKey.Home, null);
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Assert.Equal("1045", grid.View.SelectedText());
        Assert.Equal(3, grid.SelectedRow);
        window.Query.ResultFilter.Text = "nobody";
        await Until(() => grid.Range.All == 0);
        window.Query.ResultFilter.Text = "";
        await Until(() => grid.Range.All == 6);

        await tab.RunAsync(0, "select * from pedidos where total < 0");
        Dispatcher.UIThread.RunJobs();
        Shoot(window, "s-norows");
        Assert.NotNull(window.Query.Message.Content);
    });

    [Fact]
    public Task ExplainsAnErrorAndCorrectsIt() => InWindow(async window =>
    {
        const string sql = "SELECT 1;\nSELECT\n  id, estdo\nFROM pedidos;";
        var tab = window.Model.Open(window.Model.Connections[0], "", sql);
        await tab.RunAsync(20, "");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("estado", "pedidos"), (tab.Results[0].Failure!.Suggestion, tab.Results[0].Failure!.Owner));
        Assert.Equal((sql.IndexOf("estdo", StringComparison.Ordinal), 5), window.Query.Editor.Marked);
        Shoot(window, "s-error");
        Click(Find(window.Query, "CorrectButton"));
        Assert.Equal(sql.Replace("estdo", "estado"), tab.Document.Text.Text);
        Assert.Null(window.Query.Editor.Marked);

        await tab.RunAsync(0, "select * from pedido");
        Assert.Equal("pedidos", tab.Results[0].Failure!.Suggestion);
        await tab.RunAsync(0, "select * frm pedidos");
        Assert.Equal(ErrorKind.Syntax, tab.Results[0].Failure!.Error.Kind);
        Assert.NotNull(tab.Results[0].Failure!.Place);
    });

    /// <summary>The rows were read before the changes were allowed, and they are the ones that somebody wants to change.</summary>
    [Fact]
    public Task EditsTheRowsThatWereAlreadyRead() => InWindow(async window =>
    {
        var (model, connection) = (window.Model, window.Model.Connections[0]);
        var tab = model.Open(connection, "", "select * from pedidos");
        await tab.RunAllAsync();
        window.Query.ResultFilter.Text = "1045";
        await Until(() => window.Query.Results.Range.All == 1);
        var grid = window.Query.Results;
        grid.View.Focus();
        window.KeyPress(Key.Home, HeadlessApp.MainKey, PhysicalKey.Home, null);
        // Until then, it is said why nothing can be written.
        Assert.False(window.Query.EditBar.IsVisible);
        window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.Query.EditBar.IsVisible);
        Shoot(window, "s-readonly");
        Click(window.Query.AllowButton);
        await Until(() => connection.CanWrite && tab.Selected!.Edits != null);
        Assert.False(window.Query.AllowButton.IsVisible);
        Assert.Equal(1, grid.Range.All);

        tab.Selected!.Edits!.Set(grid.SelectedRow, 2, "Devuelto");
        var saving = tab.SaveEditsAsync();
        await Until(() => window.Asking != null);
        Click(Find(window.Asking!, "AcceptButton"));
        await saving;
        Assert.False(tab.HasEdits, tab.Status);
        await tab.RunAsync(0, "select * from pedidos where id = 1045 and estado = 'Devuelto'");
        Assert.Equal(1, tab.Selected!.Store!.RowCount);

        // What was read with another connection to the server may be of another table.
        await model.DisconnectAsync(connection);
        await model.AllowWritingAsync(connection, false);
        await model.AllowWritingAsync(connection, true);
        Assert.Null(tab.Selected!.Edits);
        Assert.NotEmpty(tab.Selected.EditProblem);
    });

    [Fact]
    public Task TheButtonsOfTheWindowReachTheCorner() => InWindow(async window =>
    {
        window.Model.Open(window.Model.Connections[0]);
        Dispatcher.UIThread.RunJobs();
        if (OperatingSystem.IsMacOS()) return;
        var corner = window.CloseButton.TranslatePoint(new(window.CloseButton.Bounds.Width, 0), window)!.Value;
        Assert.Equal(new Point(window.Bounds.Width, 0), corner);
        Assert.Equal(new Size(46, 49), window.CloseButton.Bounds.Size);
        // The panel that it shows is under it, and the button stays when there is no panel.
        var place = window.SideButton.TranslatePoint(default, window)!.Value;
        Assert.InRange(place.X, 0, window.Side.Bounds.Width);
        window.MouseMove(new(corner.X - 1, 1));
        Shoot(window, "s-close");
        Click(window.SideButton);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.Side.IsVisible);
        Assert.Equal(place, window.SideButton.TranslatePoint(default, window)!.Value);
        Shoot(window, "s-noside");
        await Task.CompletedTask;
    });

    [Fact]
    public Task TheMenusSayWhatCannotBeDone() => InWindow(async window =>
    {
        var (model, tree) = (window.Model, window.Explorer);
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        await Until(() => model.Explorer.Rows.Any(row => row.Name == "pedidos"));
        model.Explorer.Selected = model.Explorer.Rows.First(row => row.Name == "pedidos");
        foreach (var canWrite in new[] { false, true })
        {
            if (canWrite) await model.AllowWritingAsync(model.Connections[0], true);
            Dispatcher.UIThread.RunJobs();
            var row = tree.Rows.ContainerFromIndex(model.Explorer.Rows.ToList().FindIndex(row => row.Name == "pedidos"))!;
            var place = row.TranslatePoint(new(40, 10), window)!.Value;
            window.MouseDown(place, MouseButton.Right);
            window.MouseUp(place, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            var items = tree.Menu.Items.OfType<MenuItem>().ToList();
            Assert.All(items, item => Assert.NotNull(item.Icon));
            var drop = items[^1];
            Assert.Equal((canWrite, true), (drop.IsEnabled, drop.Classes.Contains("danger")));
            Assert.Equal(!canWrite, Avalonia.Automation.AutomationProperties.GetName(drop)!.Contains(Texts.Current.ReadOnly));
            // Never two lines together, nor one at an end.
            Assert.DoesNotContain(tree.Menu.Items.Zip(tree.Menu.Items.Skip(1)), pair => pair is (Separator, Separator));
            Assert.IsNotType<Separator>(tree.Menu.Items[0]);
            foreach (var theme in new[] { ColorTheme.Dark, ColorTheme.Light })
            {
                model.Settings.Theme = theme;
                MainWindowTests.Shoot(TopLevel.GetTopLevel(drop)!, $"s-menu{(canWrite ? "" : "-readonly")}{(theme == ColorTheme.Dark ? "-dark" : "")}");
            }
            tree.Menu.Close();
        }
    });

    [Fact]
    public Task TheResultsTakeTheHeightThatTheyAreGiven() => InWindow(async window =>
    {
        var tab = window.Model.Open(window.Model.Connections[0], "", "select * from pedidos");
        await tab.RunAllAsync();
        Dispatcher.UIThread.RunJobs();
        var (bar, grid, splitter) = (window.Query.ResultBar, window.Query.Results, window.Query.Splitter);
        var (barHeight, gridHeight) = (bar.Bounds.Height, grid.Bounds.Height);
        Move(-120);
        Assert.Equal((barHeight, gridHeight + 120), (bar.Bounds.Height, grid.Bounds.Height));
        // Neither part can be lost.
        Move(-900);
        Assert.InRange(window.Query.Editor.Bounds.Height, 60, 61);
        Assert.Equal(barHeight, bar.Bounds.Height);
        Shoot(window, "s-split");
        Move(900);
        Assert.InRange(grid.Bounds.Height, 60, 61);
        Assert.Equal(barHeight, bar.Bounds.Height);

        void Move(double by)
        {
            var from = splitter.TranslatePoint(new(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from.WithY(from.Y + by));
            window.MouseUp(from.WithY(from.Y + by), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    });

    [Fact]
    public Task ShowsThatItIsWorking() => InWindow(async window =>
    {
        var tab = window.Model.Open(window.Model.Connections[0], "", "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 3000000000)\nSELECT count(*) FROM n");
        var running = tab.RunAllAsync();
        await Until(() => tab.IsQuerying && window.Query.Message.Content != null && window.Query.Moving.IsVisible);
        await Task.Delay(300);
        Shoot(window, "s-running");
        window.KeyPress(Key.OemPeriod, HeadlessApp.MainKey, PhysicalKey.Period, null);
        await running;
        Assert.Equal(QueryOutcome.Canceled, tab.Results[0].Outcome);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.Query.Moving.IsVisible);

        // The limit of the preferences stops it as well.
        window.Model.Settings.Timeout = 1;
        await tab.RunAllAsync();
        Assert.Equal(QueryOutcome.Canceled, tab.Results[0].Outcome);
        Assert.Contains("1", tab.Status);
        Assert.False(tab.IsStopping);
    });

    [Fact]
    public Task RunsInATransactionWhatChangesAWholeTable() => InWindow(async window =>
    {
        var model = window.Model;
        await model.AllowWritingAsync(model.Connections[0], true);
        var tab = model.Open(model.Connections[0], "", "UPDATE pedidos\nSET estado = 'Cancelado'");
        var running = tab.RunAllAsync();
        await Until(() => window.Asking != null);
        Shoot(window, "s-nowhere");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await running;
        Assert.Empty(tab.Results);

        running = tab.RunAllAsync();
        await Until(() => window.Asking != null);
        Click(Find(window.Asking!, "AcceptButton"));
        await running;
        Assert.True(tab.IsTransactionOpen);
        Assert.True(tab.IsDirty);
        Shoot(window, "s-transaction");
        await tab.RollbackCommand.ExecuteAsync(null);
        await tab.RunAsync(0, "select count(*) from pedidos where estado = 'Cancelado'");
        window.Query.Results.View.Select(0, 0);
        await Until(() => window.Query.Results.View.SelectedText() == "0");

        // If the user does not want each statement saved, a transaction starts by itself.
        model.Settings.SavesEachStatement = false;
        await tab.RunAsync(0, "update pedidos set total = 1 where id = 1048");
        Assert.True(tab.IsTransactionOpen);
        // A session takes time to close. What runs meanwhile goes to another one, where no transaction is open.
        var closing = tab.CloseSessionAsync();
        Assert.False(tab.IsTransactionOpen);
        await tab.RunAsync(0, "update pedidos set total = 1 where id = 1048");
        Assert.True(tab.IsTransactionOpen);
        await closing;
        await tab.RollbackCommand.ExecuteAsync(null);
    });

    [Fact]
    public Task SaysThatTheConnectionWasLost() => InWindow(async window =>
    {
        var model = window.Model;
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        var tab = model.Open(model.Connections[0], "", Recent);
        await tab.RunAllAsync();
        model.Lost(model.Connections[0]);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.Query.LostBar.IsVisible);
        Assert.False(window.Query.RunButton.IsEnabled);
        Shoot(window, "s-lost");
        model.StopReconnecting(model.Connections[0]);
        Assert.True(model.Connections[0].IsLost);
        await model.ReconnectAsync(model.Connections[0], now: true);
        Assert.False(model.Connections[0].IsLost);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.Query.RunButton.IsEnabled);
    });

    [Fact]
    public Task FindsAnythingWithThePalette() => InWindow(async window =>
    {
        var model = window.Model;
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        model.Open(model.Connections[0], "", Recent, "Pedidos recientes");
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.K, HeadlessApp.MainKey, PhysicalKey.K, null);
        await Until(() => window.Overlay.IsVisible);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("ped");
        var list = window.Overlay.GetControl<ListBox>().Single(list => list.Name == "PaletteList");
        await Until(() => list.ItemCount == 2);
        Shoot(window, "s-palette");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Until(() => !window.Overlay.IsVisible && model.Tabs.Count == 2);
        Assert.Equal("pedidos", model.SelectedTab!.Title);
    });

    [Fact]
    public Task RemembersWhatRan() => InWindow(async window =>
    {
        var model = window.Model;
        var tab = model.Open(model.Connections[0], "", Recent);
        await tab.RunAllAsync();
        await tab.RunAsync(0, "select * from pedido");
        await tab.RunAsync(0, "select count(*) from clientes");
        for (var i = 0; i < 100 && (await model.ReadHistoryAsync()).Count < 3; i++) await Task.Delay(20);
        window.KeyPress(Key.H, HeadlessApp.MainKey, PhysicalKey.H, null);
        await Until(() => window.Page.GetControl<ListBoxItem>().Count > 3);
        Shoot(window, "s-history");
        // It is the same page, not another one.
        model.OpenPage(PageKind.History);
        Assert.Equal(2, model.Tabs.Count);
        model.OpenHistory((await model.ReadHistoryAsync())[1]);
        Assert.Equal("select * from pedido", model.SelectedQuery!.Document.Text.Text);
    });

    [Fact]
    public async Task KeepsThePreferences()
    {
        await InWindow(async window =>
        {
            string[] parts = ["appearance", "editor", "shortcuts", "privacy", "updates", "about"];
            foreach (var part in parts)
            {
                window.Model.OpenPage(PageKind.Preferences, part: part);
                Dispatcher.UIThread.RunJobs();
                Shoot(window, $"s-pref-{part}");
            }
            var settings = window.Model.Settings;
            (settings.Density, settings.NullText, settings.EditorSize) = (Density.Compact, "∅", 15);

            // Another combination of keys, and one that is taken.
            window.Model.OpenPage(PageKind.Preferences, part: "shortcuts");
            Dispatcher.UIThread.RunJobs();
            var change = window.Page.GetControl<Button>().First(button => button.Classes.Contains("small"));
            Click(change);
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.K, HeadlessApp.MainKey, PhysicalKey.K, null);
            Assert.Empty(settings.Shortcuts);
            Assert.False(window.Overlay.IsVisible);
            window.KeyPress(Key.R, HeadlessApp.MainKey, PhysicalKey.R, null);
            Assert.Equal("Ctrl+R", settings.Shortcuts["run"]);
            Assert.False(window.IsListening);
            await Task.CompletedTask;
        });
        await InWindow(window =>
        {
            var settings = window.Model.Settings;
            Assert.Equal((Density.Compact, "∅", 15), (settings.Density, settings.NullText, settings.EditorSize));
            Assert.Equal("Ctrl+R", settings.Shortcuts["run"]);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task SuggestsWhatCanBeWritten() => InWindow(async window =>
    {
        var model = window.Model;
        await model.ConnectAsync(model.Connections[0]);
        model.Open(model.Connections[0], "", "SELECT p.total\nFROM pedidos AS p\nWHERE p.");
        Dispatcher.UIThread.RunJobs();
        var editor = window.Query.Editor;
        editor.CaretOffset = editor.Document.TextLength;
        editor.TextArea.Focus();
        window.KeyTextInput("c");
        await editor.SuggestAsync(asked: true);
        await Until(() => editor.HasSuggestions);
        Shoot(window, "d-suggestions");
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Assert.Matches("WHERE p\\.c\\w+$", editor.Document.Text);
    });

    [Fact]
    public Task ExportsWhatIsSeen() => InWindow(async window =>
    {
        var model = window.Model;
        var tab = model.Open(model.Connections[0], "", Recent, "Pedidos recientes");
        await tab.RunAllAsync();
        var asking = model.ExportCommand.ExecuteAsync(null);
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        Dispatcher.UIThread.RunJobs();
        var boxes = dialog.GetControl<ComboBox>().ToList();
        (boxes[0].SelectedIndex, boxes[1].SelectedIndex, boxes[2].SelectedIndex) = (1, 1, 1);
        Shoot(window, "d-export");
        Assert.Contains("1048;Lucía Torres;Entregado;128,5;", dialog.GetControl<SelectableTextBlock>().Single(text => text.IsEffectivelyVisible && text.Text?.StartsWith("id;") == true).Text);
        var formats = dialog.GetControl<ListBox>().First();
        formats.SelectedIndex = 2;
        Shoot(window, "d-export-excel");
        formats.SelectedIndex = 3;
        Shoot(window, "d-export-sql");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await asking;

        // Without asking the server again: a row that is added now is not in it.
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_folder, "comercio.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO pedidos VALUES (2000, 'Otra', 'Enviado', 1, '2026-12-30 11:42')";
            command.ExecuteNonQuery();
        }
        var path = Path.Combine(_folder, "seen.csv");
        await tab.ExportLoadedAsync(tab.Results[0].Store!, new(path, ExportFormat.Csv, OnlyLoaded: true));
        Assert.Equal(7, File.ReadAllLines(path).Length);
        await tab.ExportAsync(Recent, new(path, ExportFormat.Csv));
        Assert.Equal(8, File.ReadAllLines(path).Length);
    });

    [Fact]
    public Task ImportsACsvStepByStep() => InWindow(async window =>
    {
        var model = window.Model;
        var path = Path.Combine(_folder, "pedidos_tienda.csv");
        File.WriteAllText(path, "num;id;cliente;total;creado_en\nT-00412;1;Lucía Torres;128,50;29/12/2026\nT-00413;2;Mateo Ruiz;76;31/11/2026\nT-00414;3;Sofía Martín;249,90;28/12/2026 16:05\n");
        await model.AllowWritingAsync(model.Connections[0], true);
        await model.ConnectAsync(model.Connections[0]);
        var tab = model.Open(model.Connections[0]);
        var importing = tab.ImportCsvAsync(path, "main", "pedidos");
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        await Until(() => Find(dialog, "AcceptButton").Content is "Revisar 2 filas");
        Shoot(window, "d-csv-columns");
        Click(Find(dialog, "AcceptButton"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Importar 2 filas", Find(dialog, "AcceptButton").Content);
        Shoot(window, "d-csv-review");
        Click(Find(dialog, "StepBackButton"));
        Click(Find(dialog, "StepBackButton"));
        Dispatcher.UIThread.RunJobs();
        Shoot(window, "d-csv-file");
        for (var i = 0; i < 3; i++) Click(Find(dialog, "AcceptButton"));
        await importing;
        Assert.Contains("pedidos_tienda.rejected.csv", tab.Status);
        Assert.Contains("\"31/11/2026\"", File.ReadAllText(Path.Combine(_folder, "pedidos_tienda.rejected.csv")));
        await tab.RunAsync(0, "select id, total, creado_en, estado from pedidos where id < 10 order by id");
        Assert.True(tab.Results[^1].Store!.TryRead(1, out var row));
        var cells = row.Cells();
        var values = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            cells.Next();
            values.Add(cells.Text());
        }
        Assert.Equal(["3", "249.9", "2026-12-28 16:05", "Pendiente"], values);
    });

    private Profile Shop => new() { Name = "Comercio de pruebas", Provider = "postgresql", Host = "127.0.0.1", Port = 5432, User = "kin_dev", Database = "comercio_pruebas", Encryption = Encryption.Verified };

    [Fact]
    public Task WritesAConnection() => InWindow(async window =>
    {
        var model = window.Model;
        var adding = model.NewConnectionAsync(new(Shop, "s3cret-word"));
        await Until(() => window.Asking != null);
        var dialog = window.Asking!;
        T Box<T>(string name) where T : Control => dialog.GetControl<T>().Single(control => control.Name == name);
        Dispatcher.UIThread.RunJobs();
        Shoot(window, "c-general");
        var tabs = dialog.GetControl<ListBox>().First(list => list.Classes.Contains("sub"));
        tabs.SelectedIndex = 1;
        Shoot(window, "c-ssl");
        tabs.SelectedIndex = 2;
        Box<ToggleSwitch>("SshBox").IsChecked = true;
        Shoot(window, "c-ssh");
        // What is missing is said, in its part.
        tabs.SelectedIndex = 0;
        Click(Find(dialog, "TestButton"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, tabs.SelectedIndex);
        Box<ToggleSwitch>("SshBox").IsChecked = false;

        // Nobody answers in a port that was just closed.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        Box<TextBox>("PortBox").Text = port.ToString();
        Click(Find(dialog, "AcceptButton"));
        await Until(() => Box<TextBox>("HostBox").Classes.Contains("wrong"));
        Shoot(window, "c-error");
        Assert.NotNull(window.Asking);
        Assert.Single(model.Connections);

        // It can be saved for later, and the password is not kept if it is not asked for.
        Click(Find(dialog, "OnlySaveButton"));
        await adding;
        var connection = model.Connections.Single(connection => connection.Name == "Comercio de pruebas");
        Assert.Equal((port, false), (connection.Profile.Port, connection.IsConnected));
        Assert.False(await model.HasPasswordAsync(connection));
    });

    [Fact]
    public Task ConnectsToWhatWasWritten() => InWindow(async window =>
    {
        var model = window.Model;
        var file = Path.Combine(_folder, "comercio.db");
        var adding = model.NewConnectionAsync(new(new Profile { Name = "Otra", Provider = "sqlite", Database = file }, ""));
        await Until(() => window.Asking != null);
        Dispatcher.UIThread.RunJobs();
        Click(Find(window.Asking!, "TestButton"));
        await Until(() => window.Asking!.GetControl<Border>().Any(border => border.Classes.Contains("note") && border.Classes.Contains("ok")));
        Shoot(window, "c-file");
        Click(Find(window.Asking!, "AcceptButton"));
        await adding;
        Assert.True(model.Connections.Single(connection => connection.Name == "Otra").IsConnected);
    });

    [Fact]
    public Task ManagesTheConnections() => InWindow(async window =>
    {
        var model = window.Model;
        await model.AddConnectionsAsync([Shop with { Environment = DatabaseEnvironment.Production, LastUsed = DateTimeOffset.Now.AddDays(-1) }, Shop with { Id = "b", Name = "Réplica", Host = "replica.example", Environment = DatabaseEnvironment.Production }]);
        await model.ConnectAsync(model.Connections[1]);
        Click(Find(window, "ConnectionsButton"));
        await Until(() => window.Page.GetControl<ListBoxItem>().Count >= 3);
        var page = (KinSQL.Desktop.Connections.ConnectionsPage)window.Page.Content!;
        var list = page.GetControl<ListBox>().Single(list => list.Classes.Contains("tall"));
        list.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Shoot(window, "c-list");
        // In production it cannot be turned off.
        Assert.False(page.GetControl<ToggleSwitch>().Single(control => control.Name == "ConfirmSwitch").IsEnabled);

        list.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var shop = model.Connections[1];
        page.GetControl<ToggleSwitch>().Single(control => control.Name == "ConfirmSwitch").IsChecked = true;
        await Until(() => shop.Profile.Options.ConfirmsWrites);
        Assert.True(shop.IsConnected);
        page.GetControl<ToggleSwitch>().Single(control => control.Name == "ReadOnlySwitch").IsChecked = false;
        await Until(() => shop.CanWrite);
        // Now it asks for any change, as in production.
        var tab = model.Open(shop);
        var running = tab.RunAsync(0, "update pedidos set total = 1 where id = 1048");
        await Until(() => window.Asking != null);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await running;
        Assert.Empty(tab.Results);

        var copy = await model.DuplicateConnectionAsync(shop);
        Assert.NotEqual(shop.Profile.Id, copy.Profile.Id);
        Assert.Equal(4, model.Connections.Count);
    });

    /// <summary>The window shows the image of the icon as it is, and does not draw its own.</summary>
    [Fact]
    public Task ShowsTheIconOfTheFiles() => InWindow(window =>
    {
        Assert.Equal([24, 24, 32, 40, 48, 128, 128], new[] { 16, 24, 30, 36, 48, 125, 300 }.Select(pixels => Desktop.Design.AppIcon.SizeFor(pixels)));
        var icon = window.GetControl<Desktop.Design.AppIcon>().First();
        using var frame = window.CaptureRenderedFrame()!;
        using var file = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://KinSQL/Assets/kinsql-24.png")));
        var at = icon.TranslatePoint(default, window)!.Value;
        Assert.Equal((at.X, at.Y), (Math.Round(at.X), Math.Round(at.Y)));
        // The corners let see what is behind.
        var middle = new PixelRect(4, 4, 16, 16);
        Assert.Equal(Read(file, middle), Read(frame, middle.Translate(new((int)at.X, (int)at.Y))));
        foreach (var scale in new[] { 125, 150, 200 })
        {
            window.Model.Settings.Scale = scale;
            Shoot(window, $"icon-{scale}");
            // At any scale, what is in the side does not cover the rest.
            var tools = window.Explorer.Tools;
            Assert.True(tools.TranslatePoint(new(0, tools.Bounds.Height), window)!.Value.Y <= window.Explorer.PreferencesItem.TranslatePoint(default, window)!.Value.Y, $"The tools cover the preferences at {scale} %");
        }
        window.Model.Settings.Scale = 100;
        return Task.CompletedTask;

        static byte[] Read(Avalonia.Media.Imaging.Bitmap image, PixelRect part)
        {
            var pixels = new byte[part.Width * part.Height * 4];
            var held = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            image.CopyPixels(part, held.AddrOfPinnedObject(), pixels.Length, part.Width * 4);
            held.Free();
            if (image.Format == Avalonia.Platform.PixelFormat.Rgba8888) for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            return pixels;
        }
    });

    [Fact]
    public Task DeletesTheLocalData() => InWindow(async window =>
    {
        var model = window.Model;
        await model.Open(model.Connections[0], "", "select 1").RunAllAsync();
        await model.ForgetEverythingAsync();
        Assert.Empty(model.Connections);
        Assert.Empty(await model.ReadHistoryAsync());
        // The database is still there.
        Assert.True(File.Exists(Path.Combine(_folder, "comercio.db")));
        Shoot(window, "s-first");
    });
}
