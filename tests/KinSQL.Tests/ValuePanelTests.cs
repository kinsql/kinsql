using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using KinSQL.ProviderTests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The panel with the whole value of the selected cell, and the whole record of its row.</summary>
[Collection("window")]
public sealed class ValuePanelTests : IDisposable
{
    private const string Json = """{"cliente":"Lucía Torres","cliente":"repetido","total":123456789012345678901234567890,"precio":10.50,"etiquetas":["nuevo","envío 👩‍👩‍👧"],"activo":true,"nota":null,"vacío":{}}""";
    private static readonly Texts T = Texts.Current;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public ValuePanelTests()
    {
        Directory.CreateDirectory(_folder);
        var database = Path.Combine(_folder, "comercio.db");
        using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE valores (id INTEGER PRIMARY KEY, nombre TEXT, valor ANY);
                INSERT INTO valores VALUES (1, 'json', $json), (2, 'nulo', NULL), (3, 'vacío', ''), (4, 'espacios', '   '), (5, 'largo', $long), (6, 'binario', $binary), (7, 'mal', '{"a": 1,}'),
                    (8, 'unicode', $unicode), (9, 'control', $control), (10, 'nada', x'');
                CREATE TABLE ancha (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL, ciudad TEXT, notas TEXT, datos JSON, foto BLOB, total REAL, creado_en DATETIME, pais TEXT DEFAULT 'ES', telefono TEXT, correo TEXT, codigo TEXT);
                INSERT INTO ancha VALUES (1, 'Lucía Torres', NULL, 'Una nota que no cabe en su celda y que sigue en la línea de abajo hasta que se acaba de leer entera', $json, $binary, 1185.5, '2026-12-29 11:42', '', '  ', 'lucia@example.com', $long), (2, 'Mateo Ruiz', 'Sevilla', '', '[]', NULL, 76, NULL, 'ES', NULL, NULL, '');
                """;
            command.Parameters.AddWithValue("$json", Json);
            command.Parameters.AddWithValue("$long", string.Concat(Enumerable.Range(1, 20_000).Select(i => $"Línea {i} de un texto largo\n")));
            command.Parameters.AddWithValue("$binary", Enumerable.Range(0, 1000).Select(i => (byte)(i < 20 ? 0 : i)).ToArray());
            command.Parameters.AddWithValue("$unicode", "e\u0301 👩‍👩‍👧 🏳️‍🌈 ñ 漢字 مرحبا");
            command.Parameters.AddWithValue("$control", "a\u0000b\u0007c\td\r\ne\nf");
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
        for (var i = 0; i < 1500; i++)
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
    private static void Click(Control inside, string name)
    {
        var button = Find<Button>(inside, name);
        Assert.True(button.IsEffectivelyEnabled && button.IsEffectivelyVisible, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static string TextOf(ValuePanel panel) => panel.GetControl<ValueText>().SingleOrDefault()?.Text ?? "";
    private static string Labels(ValuePanel panel) => string.Join(" | ", panel.GetControl<TextBlock>().Where(text => text.IsEffectivelyVisible && text.Text is { Length: > 0 }).Select(text => text.Text));

    private static async Task<(ResultGrid Grid, ValuePanel Panel)> OpenAsync(MainWindow window, string sql = "select * from valores")
    {
        var tab = window.Model.Open(window.Model.Connections[0], "", sql);
        await tab.RunAllAsync();
        Dispatcher.UIThread.RunJobs();
        window.Query.Results.View.Select(0, 2);
        Press(window, Key.I, HeadlessApp.MainKey);
        await Until(() => window.Query.Value.Panel is { } panel && Labels(panel).Contains(T.RowNumber(1)));
        return (window.Query.Results, window.Query.Value.Panel!);
    }

    [Fact]
    public Task EachKindOfValueSaysWhatItIs() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        await Until(() => TextOf(panel).StartsWith('{'));
        Assert.Contains("\"total\": 123456789012345678901234567890,\n", TextOf(panel));
        Assert.Contains("\"cliente\": \"Lucía Torres\",\n  \"cliente\": \"repetido\",\n", TextOf(panel));
        Assert.Contains("JSON", Labels(panel));
        Assert.Contains("valor", Labels(panel));
        Shoot(window, "value-json");
        Find<ListBox>(panel, "JsonShape").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Json, TextOf(panel));
        Find<ListBox>(panel, "JsonShape").SelectedIndex = 0;

        foreach (var (row, name, label) in new[] { (1, "null", "NULL"), (2, "empty", T.EmptyText), (3, "spaces", T.OnlySpaces), (4, "long", T.LongText), (5, "binary", T.Binary), (6, "wrong", T.NotJson), (7, "unicode", T.PlainText), (8, "control", T.PlainText), (9, "nobytes", T.EmptyBinary) })
        {
            grid.View.Select(row, 2);
            await Until(() => Labels(panel).Contains(T.RowNumber(row + 1)) && Labels(panel).Contains(label));
            Shoot(window, $"value-{name}");
            // Only one of them is said.
            Assert.Equal(row is 1, Labels(panel).Contains("NULL |"));
            if (row == 3) Assert.Equal("   ", TextOf(panel));
            if (row == 5) Assert.StartsWith("00000000  00 00 00 00 00 00 00 00  ........\n", TextOf(panel));
            if (row == 6)
            {
                Assert.Equal("{\"a\": 1,}", TextOf(panel));
                Assert.Contains(T.NotJsonText(1, 9), Labels(panel));
            }
            if (row == 7) Assert.Equal("e\u0301 👩‍👩‍👧 🏳️‍🌈 ñ 漢字 مرحبا", TextOf(panel));
        }
    });

    [Fact]
    public Task TheValueIsCopiedAndSavedWithoutChanges() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        var clipboard = TopLevel.GetTopLevel(panel)!.Clipboard!;
        await Until(() => TextOf(panel).StartsWith('{'));
        await panel.CopyAsync(asSeen: false);
        Assert.Equal(Json, await clipboard.TryGetTextAsync());
        await panel.CopyAsync(asSeen: true);
        Assert.Equal(TextOf(panel), await clipboard.TryGetTextAsync());

        await SelectAsync(4);
        await panel.CopyAsync(asSeen: false);
        // It is the whole one, and not the part that is seen.
        Assert.EndsWith("Línea 20000 de un texto largo\n", await clipboard.TryGetTextAsync());

        await SelectAsync(8);
        await panel.CopyAsync(asSeen: false);
        Assert.Equal("a\0b\u0007c\td\r\ne\nf", await clipboard.TryGetTextAsync());
        Assert.Contains(T.CopiedWithNul, Labels(panel));
        // What is selected with the keyboard keeps its lines as they are.
        var text = Find<ValueText>(panel, "ValueText");
        text.TextArea.Focus();
        text.Select(4, 6);
        Press(window, Key.C, HeadlessApp.MainKey);
        await Until(() => clipboard.TryGetTextAsync().Result == text.Document.GetText(4, 6));

        await SelectAsync(5);
        await panel.CopyAsync(asSeen: false);
        Assert.Equal("0x" + Convert.ToHexString(Bytes), await clipboard.TryGetTextAsync());
        var file = Path.Combine(_folder, "value.bin");
        File.WriteAllText(file, "the one before");
        await panel.SaveAsync(file);
        Assert.Equal(Bytes, File.ReadAllBytes(file));
        // Nothing with another name is left.
        Assert.Single(Directory.GetFiles(_folder, "value.bin*"));
        await SelectAsync(7);
        await panel.SaveAsync(file);
        Assert.Equal("e\u0301 👩‍👩‍👧 🏳️‍🌈 ñ 漢字 مرحبا"u8.ToArray(), File.ReadAllBytes(file));
        await panel.SaveAsync(Path.Combine(_folder, "missing", "value.bin"));
        Assert.Contains("missing", Labels(panel));

        await SelectAsync(1);
        Assert.False(Find<Button>(panel, "CopyValueButton").IsEffectivelyEnabled);

        async Task SelectAsync(int row)
        {
            grid.View.Select(row, 2);
            await Until(() => Labels(panel).Contains(T.RowNumber(row + 1)));
        }
    });

    private static byte[] Bytes => [.. Enumerable.Range(0, 1000).Select(i => (byte)(i < 20 ? 0 : i))];

    [Fact]
    public Task ItIsUsedWithTheKeyboardAndGoesBackToTheSameCell() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        Assert.True(window.Model.Settings.ShowsValue);
        var text = Find<ValueText>(panel, "ValueText");
        await Until(() => TextOf(panel).StartsWith('{') && panel.IsKeyboardFocusWithin);
        // The arrows are for the text, and the cell is the same.
        Press(window, Key.Down);
        Assert.Equal((0L, 2), (grid.SelectedRow, grid.SelectedColumn));
        Press(window, Key.Escape);
        Assert.True(grid.View.IsFocused);
        Assert.NotNull(window.Query.Value.Panel);
        Press(window, Key.Down);
        Assert.Equal((1L, 2), (grid.SelectedRow, grid.SelectedColumn));
        await Until(() => Labels(panel).Contains(T.NullHelp));

        // Each control is reached with the key Tab, also after the text.
        grid.View.Select(4, 2);
        await Until(() => Labels(panel).Contains(T.LongText));
        text.TextArea.Focus();
        Press(window, Key.Tab);
        Assert.Equal("ValuePart", (window.FocusManager!.GetFocusedElement() as Control)?.Name);
        Press(window, Key.Tab, RawInputModifiers.Shift);
        Assert.True(text.TextArea.IsFocused);

        // The other parts, with the same keys that go on reading.
        Assert.StartsWith("Línea 1 de", TextOf(panel));
        Press(window, Key.End, HeadlessApp.MainKey);
        Press(window, Key.PageDown);
        Assert.DoesNotContain("Línea 1 de", TextOf(panel));
        Assert.Contains(T.PartRange(1, 1, 1).Split(' ')[0], Labels(panel));
        Press(window, Key.Home, HeadlessApp.MainKey);
        Press(window, Key.PageUp);
        Assert.StartsWith("Línea 1 de", TextOf(panel));
        var number = Find<TextBox>(panel, "ValuePart");
        number.Focus();
        number.Text = "999";
        Press(window, Key.Enter);
        Assert.EndsWith("Línea 20000 de un texto largo\n", TextOf(panel));

        Press(window, Key.I, HeadlessApp.MainKey);
        Assert.Null(window.Query.Value.Panel);
        Assert.False(window.Model.Settings.ShowsValue);
        Assert.True(grid.View.IsFocused);
        Assert.Equal((4L, 2), (grid.SelectedRow, grid.SelectedColumn));
        // It is in the list of the ones that can be changed.
        Assert.Contains(window.Actions, action => action is { Id: "value", Keys: "Ctrl+I" });
        Assert.Equal(window.Actions.Count(action => action.Keys.Length > 0), window.Actions.Where(action => action.Keys.Length > 0).Select(action => action.Keys).Distinct().Count());
    });

    [Fact]
    public Task TheRecordFollowsTheGridAndTheGridFollowsTheRecord() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window, "select * from ancha");
        Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 1;
        await Until(() => Labels(panel).Contains("Lucía Torres") && panel.GetControl<ListBoxItem>().Count > 5);
        Shoot(window, "record");
        Assert.Contains("NULL", Labels(panel));
        Find<ListBox>(panel, "RecordList").ScrollIntoView(11);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains($"pais: {T.EmptyText}", Names());
        Assert.Contains(Names(), name => name.StartsWith($"telefono: {T.OnlySpaces}"));
        var list = Find<ListBox>(panel, "RecordList");
        Assert.Equal(2, list.SelectedIndex);
        list.ScrollIntoView(0);
        grid.View.Select(1, 1);
        await Until(() => Labels(panel).Contains("Mateo Ruiz"));
        Assert.DoesNotContain("Lucía Torres", Labels(panel));
        Assert.Equal(1, list.SelectedIndex);

        panel.FocusContent();
        Press(window, Key.Down);
        Press(window, Key.Down);
        Assert.Equal((1L, 3), (grid.SelectedRow, grid.SelectedColumn));
        Press(window, Key.Down);
        Press(window, Key.Enter);
        await Until(() => TextOf(panel) == "[]");
        Assert.Contains("datos", Labels(panel));

        List<string> Names() => [.. panel.GetControl<ListBoxItem>().Select(item => AutomationProperties.GetName(item) ?? "")];
    });

    [Fact]
    public Task AnEditedCellShowsWhatWasWrittenAndSaysIt() => InWindow(async window =>
    {
        await window.Model.AllowWritingAsync(window.Model.Connections[0], true);
        var (grid, panel) = await OpenAsync(window, "select * from ancha");
        await Until(() => grid.Edits != null && Labels(panel).Contains(T.NullHelp));
        grid.Edits!.Set(0, 2, "Cádiz");
        await Until(() => TextOf(panel) == "Cádiz");
        Assert.Contains(T.NotSavedYet, Labels(panel));
        Shoot(window, "value-edited");
        grid.View.Select(0, 5);
        await Until(() => TextOf(panel).StartsWith("00000000"));
        Assert.DoesNotContain(T.NotSavedYet, Labels(panel));
        grid.Edits.Set(0, 5, "0x4B69");
        await Until(() => TextOf(panel).EndsWith("Ki"));
        grid.Edits.Set(0, 5, null);
        await Until(() => Labels(panel).Contains(T.NullHelp) && Labels(panel).Contains(T.NotSavedYet));

        // A new row has what the server will write, and it is not a value.
        grid.AddRow();
        grid.View.Select(grid.SelectedRow, 8);
        await Until(() => Labels(panel).Contains(T.NoValueYet));
        Assert.Contains("'ES'", Labels(panel));
        Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 1;
        await Until(() => panel.GetControl<ListBoxItem>().Count > 5);
        grid.View.Select(grid.SelectedRow, 1);
        grid.Edits.Set(grid.SelectedRow, 1, "Nuevo");
        await Until(() => Labels(panel).Contains("Nuevo"));
        window.Query.Results.Edits!.Clear();
        await Until(() => !Labels(panel).Contains("Nuevo"));
    });

    /// <summary>The types of each server, as they arrive in the window.</summary>
    [Theory]
    [InlineData("mysql")]
    [InlineData("postgresql")]
    public async Task TheTypesOfTheServerAreRecognized(string engine)
    {
        var server = TestServer.From(engine == "mysql" ? "KINSQL_TEST_MYSQL" : "KINSQL_TEST_POSTGRESQL");
        if (server == null) Assert.Skip($"There is no server of {engine} for the tests");
        var timeout = TestContext.Current.CancellationToken;
        var provider = Desktop.Providers.Find(engine);
        var name = TestServer.NewDatabase();
        await using (var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = engine == "mysql" ? "" : "postgres" }, timeout))
            await admin.ChangeAsync([$"CREATE DATABASE {name}"], false, timeout);
        try
        {
            const string Large = """{"n":123456789012345678901234567890,"n":1.50}""";
            const string Pretty = "{\n  \"n\": 123456789012345678901234567890,\n  \"n\": 1.50\n}";
            const string Hex = "00000000  00 FF 00 27 ";
            await using (var session = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = name }, timeout))
                await session.ChangeAsync(engine == "mysql"
                    ? ["CREATE TABLE v (j json, l longtext, b longblob, c binary(4), e varchar(9), s char(5), t varchar(40) CHARACTER SET utf8mb4, n json, d decimal(40,10)) CHARACTER SET utf8mb4",
                       $"INSERT INTO v VALUES ('{Large}', '{Large}', x'00FF0027', x'00FF0027', '', NULL, 'é 👩‍👩‍👧', NULL, 123456789012345678901234567890.5)"]
                    : ["CREATE TABLE v (j json, l text, b bytea, c jsonb, e text, s text, t text, n json, a text[], i int[], d numeric, ja jsonb[])",
                       $"INSERT INTO v VALUES ('{Large}', '{Large}', '\\x00FF0027', '{Large}', '', NULL, 'é 👩‍👩‍👧', 'null', ARRAY['uno', 'do\"s', NULL], ARRAY[1, 2], 123456789012345678901234567890.5, ARRAY['{{}}'::jsonb])"], false, timeout);
            using (var data = new LocalData(Path.Combine(_folder, "data")))
                data.Save(new Profile { Id = "server", Name = "Servidor", Provider = engine, Host = server.Host, Port = server.Port, User = server.User, Database = name, Encryption = Encryption.Preferred, Environment = DatabaseEnvironment.Development });
            await InWindow(async window =>
            {
                var connection = window.Model.Connections.Single(connection => connection.Profile.Id == "server");
                await window.Model.Open(connection, "", "select * from v").RunAllAsync();
                Dispatcher.UIThread.RunJobs();
                var grid = window.Query.Results;
                Assert.True(grid.Store is { RowCount: 1 });
                window.Model.Settings.ShowsValue = true;
                var panel = window.Query.Value.Panel!;
                await Expect("j", "JSON", Pretty);
                await Expect("l", "JSON", Pretty);
                await Expect("b", T.Binary, Hex);
                await Expect("e", T.EmptyText, null);
                await Expect("s", "NULL", null);
                await Expect("t", T.PlainText, "é 👩‍👩‍👧");
                await Expect("d", "", "123456789012345678901234567890.5");
                if (engine == "mysql")
                {
                    await Expect("c", T.Binary, Hex);
                    await Expect("n", "NULL", null);
                }
                else
                {
                    // The server keeps only the last of the repeated keys.
                    await Expect("c", "JSON", "{\n  \"n\": 1.50\n}");
                    // It is a value, and not that there is none.
                    await Expect("n", "JSON", "null");
                    await Expect("a", T.PlainText, "{uno,\"do\\\"s\",NULL}");
                    await Expect("i", "", "{1,2}");
                    await Expect("ja", T.PlainText, "{\"{}\"}");
                }
                Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 1;
                await Until(() => panel.GetControl<ListBoxItem>().Count > 4);
                Shoot(window, $"record-{engine}");

                async Task Expect(string column, string kind, string? start)
                {
                    grid.View.Select(0, grid.Store!.Columns.ToList().FindIndex(one => one.Name == column));
                    await Until(() => panel.GetControl<TextBlock>().Any(text => text.Name == "ValueName" && text.Text == column && text.IsEffectivelyVisible));
                    Assert.Contains(kind, Labels(panel));
                    Assert.DoesNotContain(T.NotJson, Labels(panel));
                    if (start == null) Assert.Empty(TextOf(panel));
                    else Assert.StartsWith(start, TextOf(panel));
                }
            }, server.Password);
        }
        finally
        {
            await using var admin = await provider.OpenAsync(server.Settings with { CanWrite = true, Database = engine == "mysql" ? "" : "postgres" }, CancellationToken.None);
            await admin.ChangeAsync([$"DROP DATABASE IF EXISTS {name}"], false, CancellationToken.None);
        }
    }

    /// <summary>The ones that take long are never shown when they arrive late.</summary>
    [Fact]
    public Task AnOldValueNeverTakesThePlaceOfANewOne() => InWindow(async window =>
    {
        var (_, panel) = await OpenAsync(window);
        using var store = new ResultStore([new("id", "int", true), new("valor", "text", false)]);
        var row = new RowWriter();
        for (var i = 0; i < 60; i++)
        {
            row.Clear();
            row.Format(i);
            row.Text(i % 2 == 0 ? $"[{i}{string.Concat(Enumerable.Repeat(",[1]", 400_000))}]" : $"short {i}");
            store.Add(row);
        }
        var grid = window.Query.Results;
        grid.Store = store;
        var random = new Random(3);
        for (var i = 0; i < 150; i++)
        {
            var next = random.Next(60);
            grid.View.Select(next, 1);
            for (var j = random.Next(4); j > 0; j--) await Task.Delay(1);
            Dispatcher.UIThread.RunJobs();
            // What is seen is one value, with its own row, or none.
            var number = Find<TextBlock>(panel, "ValueDetails") is { IsEffectivelyVisible: true, Text: { } details } ? int.Parse(details.Split(' ')[1]) - 1 : -1;
            if (number >= 0 && number % 2 == 1) Assert.Equal($"short {number}", TextOf(panel));
            else if (number >= 0) Assert.StartsWith($"[\n  {number},", TextOf(panel));
        }
        grid.View.Select(7, 1);
        await Until(() => TextOf(panel) == "short 7");
        await Task.Delay(200);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("short 7", TextOf(panel));

        // The result is closed while one is being read.
        for (var i = 0; i < 10; i++)
        {
            var large = new ResultStore(store.Columns);
            row.Clear();
            row.Format(1);
            row.Text($"[0{string.Concat(Enumerable.Repeat(",[1]", 2_000_000))}]");
            for (var j = 0; j < 3; j++) large.Add(row);
            grid.Store = large;
            grid.View.Select(0, 1);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(i * 3);
            grid.Store = null;
            large.Dispose();
            await Until(() => Labels(panel).Contains(T.NoCell));
        }
    });

    [Fact]
    public Task ClosingTheTabWhileAValueIsReadForgetsIt() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        var tab = window.Model.Open(window.Model.Connections[0], "", "select 1, '[0' || replace(hex(zeroblob(3000000)), '00', ',1') || ']' as valor");
        await tab.RunAllAsync();
        Dispatcher.UIThread.RunJobs();
        grid.View.Select(0, 1);
        Dispatcher.UIThread.RunJobs();
        await window.Model.CloseTabCommand.ExecuteAsync(tab);
        await Until(() => window.Model.SelectedTab != tab && Labels(panel).Contains("nombre") || Labels(panel).Contains("Lucía") || Labels(panel).Contains("JSON") || Labels(panel).Contains(T.NoCell));
        Assert.DoesNotContain("[\n  0,", TextOf(panel));
    });

    [Fact]
    public Task TheTableHasThePanelTooWithItsWidth() => InWindow(async window =>
    {
        var (model, connection) = (window.Model, window.Model.Connections[0]);
        await model.ConnectAsync(connection);
        var item = (await connection.Catalog!.ObjectsAsync("main")).Single(item => item.Name == "ancha");
        await model.OpenTableAsync(connection, item, TablePart.Data);
        var page = (TablePage)window.Page.Content!;
        await Until(() => page.Current is DataPart { Rows.Grid.Store.RowCount: 2 });
        var part = (DataPart)page.Current!;
        // Closed, it does not exist.
        Assert.Null(part.Value.Panel);
        Assert.Empty(window.GetControl<ValuePanel>());
        part.Rows.Grid.View.Select(0, 4);
        Click(part, "ValueButton");
        await Until(() => part.Value.Panel is { } panel && TextOf(panel).StartsWith('{'));
        Shoot(window, "value-table");

        var panel = part.Value.Panel!;
        var width = panel.Bounds.Width;
        Assert.Equal(model.Settings.ValueWidth, width);
        var line = part.Value.GetControl<GridSplitter>().Single();
        var from = line.TranslatePoint(new(2, 100), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from.WithX(from.X - 290));
        window.MouseUp(from.WithX(from.X - 290), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(width + 290, panel.Bounds.Width);
        Assert.Equal(width + 290, model.Settings.ValueWidth);
        part.Rows.Grid.View.Select(0, 5);
        // With more room there are more bytes in each line.
        await Until(() => TextOf(panel).StartsWith("00000000  00 00 00 00 00 00 00 00  00"));
        Shoot(window, "value-wide");

        // The next query has it as it was left.
        await model.Open(connection, "", "select * from valores").RunAllAsync();
        await Until(() => window.Query.Value.Panel is { } other && other.Bounds.Width == width + 290);
        Assert.Null(part.Value.Panel);
    });

    [Fact]
    public Task InASmallWindowItTakesThePlaceOfTheRows() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        foreach (var (width, height, scale) in new[] { (820.0, 520.0, 100), (1280.0, 824.0, 150), (820.0, 520.0, 150) })
        {
            (window.Width, window.Height, window.Model.Settings.Scale) = (width, height, scale);
            for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Find<ListBox>(panel, "ValueOrRecord").SelectedIndex = 0;
            await Until(() => TextOf(panel).StartsWith('{'));
            Shoot(window, $"value-small-{width}-{scale}");
            Assert.True(panel.Bounds.Width >= 280, $"{panel.Bounds.Width}");
            Assert.True(panel.Bounds.Right <= window.Query.Value.Bounds.Width + 1, $"{panel.Bounds} in {window.Query.Value.Bounds}");
            Assert.Equal((width, scale) == (820, 150), !grid.IsEffectivelyVisible);
        }
        // There is no room for both, so the same key shows the rows again.
        panel.FocusContent();
        Press(window, Key.Escape);
        Assert.Null(window.Query.Value.Panel);
        Assert.True(grid.View.IsFocused);
    });

    /// <summary>The numbers are for the report. The limits are wide, to find only a serious change in any machine.</summary>
    [Fact]
    public Task AValueOf50MegabytesIsReadByPartsWithoutStoppingTheWindow() => InWindow(async window =>
    {
        var (grid, panel) = await OpenAsync(window);
        const int Size = 50_000_000;
        var item = """{"id":123456789012345678901234567890,"nombre":"Lucía Torres","activo":true,"total":10.50},""";
        foreach (var (name, type, write) in new (string, string, Func<string>)[]
        {
            ("text", "longtext", () => string.Concat(Enumerable.Repeat("Una línea de un texto largo, con su ñ y su 👍.\n", Size / 52))),
            ("text in one line", "longtext", () => string.Concat(Enumerable.Repeat("Un texto sin líneas, con su ñ y su 👍. ", Size / 44))),
            ("JSON", "json", () => $"[{string.Concat(Enumerable.Repeat(item, Size / 94)).TrimEnd(',')}]"),
            ("JSON with one text", "json", () => $"{{\"datos\":\"{new string('x', Size)}\"}}"),
        })
        {
            using var store = new ResultStore([new("id", "int", true), new("valor", type, false)]);
            Fill(store, write);
            var before = Memory();
            grid.Store = store;
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()?.Dispose();
            var (clock, longest) = (Stopwatch.StartNew(), 0.0);
            grid.View.Select(0, 1);
            while (!Labels(panel).Contains(T.PartsCount(1).Split(' ')[0] + " ") || !Labels(panel).Contains(T.RowNumber(1)))
            {
                var step = Stopwatch.StartNew();
                Dispatcher.UIThread.RunJobs();
                longest = Math.Max(longest, step.Elapsed.TotalMilliseconds);
                await Task.Delay(1);
                Assert.True(clock.Elapsed.TotalSeconds < 60);
            }
            var first = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            window.CaptureRenderedFrame()?.Dispose();
            var draw = clock.Elapsed.TotalMilliseconds;
            var times = new List<double>();
            var number = Find<TextBox>(panel, "ValuePart");
            for (var i = 0; i < 20; i++)
            {
                clock.Restart();
                number.Text = $"{100 + i * 20}";
                number.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame()?.Dispose();
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            var after = Memory();
            TestContext.Current.TestOutputHelper!.WriteLine($"{name}: seen after {first:0} ms, the window stops at most {longest:0} ms, first drawing {draw:0} ms, another part {times[10]:0} ms (at most {times[^1]:0}), memory {(after - before) / 1e6:0} MB more, {Find<TextBlock>(panel, "ValueDetails").Text}");
            Assert.True(TextOf(panel).Length < 100_000);
            Assert.InRange(longest, 0, 1500);
            Assert.InRange(times[10], 0, 1500);
            // The page of its row, and never the whole text again for the interface.
            Assert.InRange(after - before, 0, 90_000_000);
            if (name == "JSON") Shoot(window, "value-50mb");
            grid.Store = null;
            await Until(() => Labels(panel).Contains(T.NoCell));
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Fill(ResultStore store, Func<string> write)
        {
            var row = new RowWriter();
            row.Format(1);
            row.Text(write());
            store.Add(row);
            row.Clear();
            row.Format(2);
            row.Text("short");
            store.Add(row);
        }

        static long Memory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return GC.GetTotalMemory(true);
        }
    });
}
