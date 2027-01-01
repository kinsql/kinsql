using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Finds an object without opening the explorer, only with the keyboard.</summary>
[Collection("window")]
public sealed class ObjectSearchTests : IDisposable
{
    private static readonly Texts T = Texts.Current;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _database;

    public ObjectSearchTests()
    {
        Directory.CreateDirectory(_folder);
        _database = Path.Combine(_folder, "comercio.db");
        Execute(""""
            CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL, correo TEXT);
            CREATE TABLE pedidos (id INTEGER PRIMARY KEY, cliente_id INTEGER, estado TEXT, estado_pago TEXT, total REAL);
            CREATE TABLE "Envíos ""urgentes""" (id INTEGER PRIMARY KEY, estado TEXT, "Estado %" TEXT);
            CREATE INDEX pedidos_estado_idx ON pedidos (estado, total);
            CREATE VIEW ventas_por_estado AS SELECT estado, sum(total) AS vendido FROM pedidos GROUP BY estado;
            INSERT INTO pedidos VALUES (1, 1, 'Enviado', 'Pagado', 10.5), (2, 1, 'Pendiente', 'Sin pagar', 20);
            """" + $"CREATE TABLE ancha ({string.Join(", ", Enumerable.Range(0, 120).Select(i => $"medida_{i:000} REAL"))})");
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

    private Task InWindow(Func<MainWindow, Task> use, bool connects = true) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        window.Model.Settings.Theme = ColorTheme.Light;
        try
        {
            if (connects) await window.Model.ConnectAsync(window.Model.Connections[0]);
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

    private static void Press(MainWindow window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static Palette Open(MainWindow window)
    {
        Press(window, Key.P, HeadlessApp.MainKey);
        return window.Overlay.GetControl<Palette>().Single();
    }

    private static void Write(MainWindow window, string text)
    {
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static ListBox ListOf(Palette palette) => palette.GetControl<ListBox>().Single();
    private static string NoteOf(Palette palette) => palette.GetControl<TextBlock>().Single(note => note.Name == "PaletteNote") is { IsVisible: true, Text: { } text } ? text : "";

    /// <summary>What a screen reader says of each result.</summary>
    private static List<string> Shown(Palette palette) => [.. palette.GetControl<Border>().Where(row => row.Classes.Contains("entry")).Select(row => Avalonia.Automation.AutomationProperties.GetName(row)!.Trim())];

    [Fact]
    public Task FindsAColumnAndGoesBackWithTheKeyboard() => InWindow(async window =>
    {
        var model = window.Model;
        var query = model.Open(model.Connections[0], "", "SELECT 1", "Pedidos recientes");
        await Until(() => window.Query.Editor.TextArea.IsFocused);
        var palette = Open(window);
        Assert.Equal(T.WriteAName, NoteOf(palette));
        Write(window, "ESTADO");
        await Until(() => NoteOf(palette) == T.FoundCount(7, false));
        Dispatcher.UIThread.RunJobs();
        // Which table each one is of.
        Assert.Equal(
        [
            $"estado {T.FoundIn("Column", "Envíos \"urgentes\"", "main")}", $"estado {T.FoundIn("Column", "pedidos", "main")}", $"estado {T.FoundIn("Column", "ventas_por_estado", "main")}",
            $"Estado % {T.FoundIn("Column", "Envíos \"urgentes\"", "main")}", $"estado_pago {T.FoundIn("Column", "pedidos", "main")}", $"ventas_por_estado {T.ViewWord} · main", $"pedidos_estado_idx {T.FoundIn(T.IndexWord, "pedidos", "main")}",
        ], Shown(palette).Select(name => name.Replace(T.Name(FoundKind.Column), "Column")));
        Shoot(window, "s-find-objects");

        Press(window, Key.Down);
        Press(window, Key.Enter);
        await Until(() => (window.Page.Content as TablePage)?.Current is StructurePart);
        var tab = Assert.IsType<TableTab>(model.SelectedTab);
        Assert.Equal(new(new("main", "pedidos", ObjectKind.Table), TablePart.Structure), (tab.Item, tab.Part));
        var list = window.Page.GetControl<ListBox>().Single(list => list.Name == "ColumnList");
        await Until(() => list is { SelectedItem: ColumnRow { Now.Name: "estado" }, IsKeyboardFocusWithin: true });
        Shoot(window, "s-find-column");

        // The same key comes and goes.
        Press(window, Key.Left, RawInputModifiers.Alt | (OperatingSystem.IsMacOS() ? HeadlessApp.MainKey : RawInputModifiers.None));
        Assert.Equal(query, model.SelectedTab);
        await Until(() => window.Query.Editor.TextArea.IsFocused);
        model.GoBack();
        Assert.Equal(tab, model.SelectedTab);

        // After closing the one before, there is nowhere to go back to.
        await model.CloseTabAsync(query);
        Assert.False(model.CanGoBack);
    });

    [Fact]
    public Task ClosingItGoesBackToTheSamePlace() => InWindow(async window =>
    {
        window.Model.Open(window.Model.Connections[0], "", "SELECT 1");
        await Until(() => window.Query.Editor.TextArea.IsFocused);
        var palette = Open(window);
        var canceled = new TaskCompletionSource();
        palette.Find = async (_, _, _, cancel) =>
        {
            await using var registration = cancel.Register(canceled.SetResult);
            await Task.Delay(Timeout.Infinite, cancel);
            return new([], false);
        };
        Write(window, "estado");
        await Until(() => NoteOf(palette) == T.Searching);
        Press(window, Key.Escape);
        Assert.False(window.Overlay.IsVisible);
        Assert.True(window.Query.Editor.TextArea.IsFocused);
        // Nobody waits for it any more, so the server is told to stop.
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // From the box of the explorer, with what was already written in it.
        window.Explorer.FilterBox.Focus();
        Write(window, "correo");
        Assert.True(window.Explorer.SearchButton.IsEffectivelyVisible);
        Shoot(window, "s-find-explorer");
        Press(window, Key.Enter);
        palette = window.Overlay.GetControl<Palette>().Single();
        await Until(() => NoteOf(palette) == T.FoundCount(1, false));
        Press(window, Key.Escape);
        Assert.True(window.Explorer.FilterBox.IsKeyboardFocusWithin);
    });

    [Fact]
    public Task OpensExactlyWhatWasChosen() => InWindow(async window =>
    {
        var model = window.Model;
        // A name that is the same except for the schema, the capitals or the spaces is another object.
        FoundObject[] found =
        [
            new(new("main", "orders", ObjectKind.Table), FoundKind.Table, "orders"), new(new("other", "orders", ObjectKind.Table), FoundKind.Table, "orders"),
            new(new("main", "orders", ObjectKind.View), FoundKind.View, "orders"), new(new("main", "Orders", ObjectKind.Table), FoundKind.Table, "Orders"),
            new(new("main", " \"orders\" ", ObjectKind.Table), FoundKind.Table, " \"orders\" "),
        ];
        for (var i = 0; i < found.Length; i++)
        {
            var palette = Open(window);
            palette.Find = (_, _, _, _) => Task.FromResult(new FoundPage(found, false));
            Write(window, "orders");
            await Until(() => ListOf(palette).ItemCount == found.Length);
            for (var down = 0; down < i; down++) Press(window, Key.Down);
            Press(window, Key.Enter);
            Assert.Equal(found[i].Owner, Assert.IsType<TableTab>(model.SelectedTab).Item);
            Assert.Equal(i + 1, model.Tabs.Count);
        }

        // An index is shown among the indexes, and a strange name is opened as it is.
        await FindAndOpen(window, "pedidos_estado_idx");
        var list = await ListIn(window, "IndexList");
        Assert.Equal("pedidos_estado_idx", (list.SelectedItem as Core.Structure.TableIndex)?.Name);
        await FindAndOpen(window, "estado %");
        list = await ListIn(window, "ColumnList");
        Assert.Equal(("Envíos \"urgentes\"", "Estado %"), (((TableTab)model.SelectedTab!).Item.Name, (list.SelectedItem as ColumnRow)?.Now.Name));
        Shoot(window, "s-find-strange");
        // A view has no structure to change, so its rows are shown.
        await FindAndOpen(window, "vendido");
        Assert.Equal(("ventas_por_estado", TablePart.Data), (model.SelectedTab!.Title, ((TableTab)model.SelectedTab).Part));
        await Until(() => window.Page.GetControl<DataPart>().SingleOrDefault()?.Rows.Grid.View.IsFocused == true);
    });

    private static async Task FindAndOpen(MainWindow window, string name)
    {
        var palette = Open(window);
        Write(window, name);
        // It is not necessary to wait for the answer.
        Press(window, Key.Enter);
        await Until(() => !window.Overlay.IsVisible);
        Assert.Null(palette.Parent?.Parent);
    }

    private static async Task<ListBox> ListIn(MainWindow window, string name)
    {
        ListBox? list = null;
        await Until(() => (list = window.Page.GetControl<ListBox>().SingleOrDefault(list => list.Name == name)) is { SelectedItem: not null, IsKeyboardFocusWithin: true });
        return list!;
    }

    [Fact]
    public Task FindsAColumnThatIsNewerThanWhatIsShown() => InWindow(async window =>
    {
        await FindAndOpen(window, "correo");
        await ListIn(window, "ColumnList");
        Execute("ALTER TABLE clientes ADD COLUMN telefono TEXT");
        await FindAndOpen(window, "telefono");
        await Until(() => window.Page.GetControl<ListBox>().Single(list => list.Name == "ColumnList").SelectedItem is ColumnRow { Now.Name: "telefono" });
        Assert.Single(window.Model.Tabs);
    });

    [Fact]
    public Task AnOldAnswerNeverReplacesANewOne() => InWindow(async window =>
    {
        var palette = Open(window);
        var answers = new Dictionary<string, TaskCompletionSource<FoundPage>>();
        // Like a server that does not listen when it is told to stop.
        palette.Find = (_, text, _, _) => (answers[text] = new()).Task;
        Write(window, "a");
        await Until(() => answers.ContainsKey("a"));
        Write(window, "b");
        await Until(() => answers.ContainsKey("ab"));
        answers["ab"].SetResult(Page("ab"));
        await Until(() => ListOf(palette).ItemCount == 1);
        answers["a"].SetResult(Page("a", "a2"));
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("ab", Shown(palette).Single().Split(' ')[0]);

        // Nor an old error, and what is shown while the server thinks is not opened by mistake.
        Write(window, "c");
        await Until(() => answers.ContainsKey("abc"));
        Press(window, Key.Enter);
        Assert.Empty(window.Model.Tabs);
        Write(window, "d");
        await Until(() => answers.ContainsKey("abcd"));
        answers["abc"].SetException(new InvalidOperationException("late"));
        answers["abcd"].SetResult(new([], false));
        await Until(() => NoteOf(palette) == T.NoObjectFound("Comercio local", false));
        Assert.Empty(window.Model.Tabs);
        Shoot(window, "s-find-nothing");

        // An error of now is said.
        Write(window, "e");
        await Until(() => answers.ContainsKey("abcde"));
        answers["abcde"].SetException(new InvalidOperationException("The server went away"));
        await Until(() => NoteOf(palette).Contains("The server went away"));

        static FoundPage Page(params string[] names) => new([.. names.Select(name => new FoundObject(new("main", name, ObjectKind.Table), FoundKind.Table, name))], false);
    });

    [Fact]
    public Task SaysThatThereAreMoreAndGivesThem() => InWindow(async window =>
    {
        var palette = Open(window);
        var list = ListOf(palette);
        Write(window, "medida");
        await Until(() => NoteOf(palette) == T.FoundCount(50, true));
        Assert.Equal(51, list.ItemCount);
        // The one before the first is the last, and it asks for more.
        Press(window, Key.Up);
        Shoot(window, "s-find-more");
        Press(window, Key.Enter);
        await Until(() => NoteOf(palette) == T.FoundCount(100, true));
        // It goes on where it was.
        Assert.Equal((101, 50), (list.ItemCount, list.SelectedIndex));
        Press(window, Key.Up);
        Press(window, Key.Down);
        for (var i = 0; i < 50; i++) Press(window, Key.Down);
        Press(window, Key.Enter);
        await Until(() => NoteOf(palette) == T.FoundCount(120, false));
        Assert.Equal(120, list.ItemCount);
        Press(window, Key.Enter);
        Assert.Equal("medida_100", (((await ListIn(window, "ColumnList")).SelectedItem as ColumnRow)?.Now.Name));
    });

    [Fact]
    public Task ConnectsBeforeSearching() => InWindow(async window =>
    {
        var palette = Open(window);
        Write(window, "correo");
        await Until(() => NoteOf(palette) == T.NotConnectedYet && ListOf(palette).ItemCount == 1);
        Press(window, Key.Enter);
        await Until(() => window.Model.Connections[0].IsConnected && window.Overlay.IsVisible);
        palette = window.Overlay.GetControl<Palette>().Single();
        await Until(() => NoteOf(palette) == T.FoundCount(1, false));
    }, connects: false);

    [Fact]
    public Task DoesNotTakeTheKeysOfSomethingElse() => InWindow(window =>
    {
        var used = window.Actions.Where(action => action.Keys.Length > 0).GroupBy(action => action.Keys).Where(group => group.Count() > 1).Select(group => group.Key);
        Assert.Empty(used);
        // Somebody already gave them to another action, with a version that did not have this one.
        window.Model.Settings.Shortcuts = new() { ["history"] = "Ctrl+P" };
        Press(window, Key.P, HeadlessApp.MainKey);
        Assert.False(window.Overlay.IsVisible);
        Assert.Equal(PageKind.History, Assert.IsType<PageTab>(window.Model.SelectedTab).Kind);
        window.Model.Settings.Shortcuts = new() { ["history"] = "Ctrl+P", ["find-object"] = "Ctrl+J" };
        Press(window, Key.J, HeadlessApp.MainKey);
        Assert.True(window.Overlay.IsVisible);
        return Task.CompletedTask;
    });
}
