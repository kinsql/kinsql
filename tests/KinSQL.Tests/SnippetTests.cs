using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The pieces of SQL that are saved with a name.</summary>
[Collection("window")]
public sealed class SnippetTests : IDisposable
{
    private static readonly Texts T = Texts.Current;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _data;

    public SnippetTests()
    {
        Directory.CreateDirectory(_folder);
        _data = Path.Combine(_folder, "data");
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_folder, "shop.db")};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT); INSERT INTO orders VALUES (1, 'Ana')";
        command.ExecuteNonQuery();
    }

    public void Dispose() => Finding.Delete(_folder);

    private static CancellationToken Timeout => TestContext.Current.CancellationToken;

    private void Save(params IReadOnlyList<Snippet> snippets)
    {
        using var data = new LocalData(_data);
        data.Save(new Profile { Id = "shop", Name = "Shop", Provider = "sqlite", Database = Path.Combine(_folder, "shop.db") });
        foreach (var snippet in snippets) data.Save(snippet);
    }

    private Task WithModel(Func<MainModel, Person, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var person = new Person();
        var model = new MainModel(new LocalData(_data), new FakeSecrets(), person);
        try
        {
            await use(model, person);
        }
        finally
        {
            await model.CloseAsync();
        }
        return true;
    }, Timeout);

    private Task InWindow(Func<MainWindow, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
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

    private static void Press(MainWindow window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Shoot(MainWindow window, string name)
    {
        MainWindowTests.Shoot(window, name);
        window.Model.Settings.Theme = ColorTheme.Dark;
        MainWindowTests.Shoot(window, $"{name}-dark");
        window.Model.Settings.Theme = ColorTheme.Light;
        Dispatcher.UIThread.RunJobs();
    }

    [Theory]
    [InlineData("SELECT * FROM ${table} WHERE ${column} = 1", "table column")]
    [InlineData("${a}${b}", "a b")]
    [InlineData("${table name}", "table name")]
    [InlineData("SELECT $${ 1 }$$, '$', '${}', ${a", "")]
    [InlineData("SELECT '${a.b}', ${x\ny}, $ {z}", "")]
    public void FindsThePlacesToFill(string text, string places)
    {
        var parts = SnippetText.Read(text);
        Assert.Equal(places, string.Join(' ', parts.Where(part => part.IsPlace).Select(part => part.Text)));
        Assert.Equal(text, string.Concat(parts.Select(part => part.IsPlace ? $"${{{part.Text}}}" : part.Text)));
    }

    /// <summary>The data of the version before this one gets a place for them, and keeps what it has.</summary>
    [Fact]
    public void DataOfTheVersionBeforeCanHaveThem()
    {
        Save();
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_data, "kinsql.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE snippets; PRAGMA user_version = 4";
            command.ExecuteNonQuery();
        }
        using var data = new LocalData(_data);
        Assert.Equal("Shop", Assert.Single(data.Profiles()).Name);
        Assert.Empty(data.Snippets());
        data.Save(new Snippet("a", "one", "", "select 1"));
        Assert.Equal(new Snippet("a", "one", "", "select 1"), Assert.Single(data.Snippets()));
    }

    [Fact]
    public Task AreMadeEditedAndDeleted() => WithModel(async (model, person) =>
    {
        person.Snippet = snippet => snippet with { Name = "latest", Provider = "mysql", Text = "select ${what}" };
        await model.NewSnippetAsync();
        person.Snippet = snippet => snippet with { Name = "last", Provider = "" };
        await model.EditSnippetAsync(model.Snippets.Single());
        Assert.Equal(("last", "", "select ${what}"), (model.Snippets.Single().Name, model.Snippets.Single().Provider, model.Snippets.Single().Text));
        using (var data = new LocalData(_data)) Assert.Equal(model.Snippets, data.Snippets());

        person.Accepts = false;
        await model.DeleteSnippetAsync(model.Snippets[0]);
        Assert.Single(model.Snippets);
        person.Accepts = true;
        await model.DeleteSnippetAsync(model.Snippets[0]);
        Assert.Empty(model.Snippets);
        using (var data = new LocalData(_data)) Assert.Empty(data.Snippets());
        // Not even the file has it.
        foreach (var file in Directory.GetFiles(_data, "kinsql.db*")) Assert.DoesNotContain("select ${what}", Read(file));

        static string Read(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            return reader.ReadToEnd();
        }
    });

    [Fact]
    public Task AreNotSavedIfSomethingIsMissingOrSecret() => WithModel(async (model, person) =>
    {
        model.Snippets.Add(new("a", "one", "mysql", "select 1"));
        foreach (var (name, provider, text, problem) in new[]
        {
            ("", "", "select 1", T.NameNeeded),
            ("two", "", " \n", T.SnippetNeedsText),
            ("two", "", new string('a', SnippetText.MaxLength + 1), T.SnippetTooLong(SnippetText.MaxLength)),
            ("ONE", "mysql", "select 1", T.SnippetExists("ONE")),
            ("two", "", "CREATE USER a IDENTIFIED BY 'zqx'", T.SnippetHasSecret),
            ("two", "sqlite", "ALTER ROLE a PASSWORD 'zqx'", T.SnippetHasSecret),
        })
        {
            person.Snippet = snippet => snippet with { Name = name, Provider = provider, Text = text };
            await model.NewSnippetAsync();
            Assert.Equal(problem, person.Problems[^1]);
        }
        using var data = new LocalData(_data);
        Assert.Empty(data.Snippets());
    });

    [Fact]
    public Task DeletingEverythingAlsoDeletesThem() => WithModel(async (model, person) =>
    {
        person.Snippet = snippet => snippet with { Name = "one", Text = "select 1" };
        await model.NewSnippetAsync();
        Assert.Single(model.Snippets);
        await model.ForgetEverythingAsync();
        Assert.Empty(model.Snippets);
        using var data = new LocalData(_data);
        Assert.Empty(data.Snippets());
    });

    [Fact]
    public async Task OnlyTheOnesOfTheEngineAreOffered()
    {
        Save(new("a", "top", "", "all"), new("b", "top", "sqlite", "own"), new("c", "other", "mysql", "x"), new("d", "mine", "sqlite", "y"));
        await WithModel((model, _) =>
        {
            Assert.Equal(["mine y", "top own"], model.SnippetsFor(Providers.Find("sqlite")).Select(snippet => $"{snippet.Name} {snippet.Text}"));
            Assert.Equal(["top all"], model.SnippetsFor(null).Select(snippet => $"{snippet.Name} {snippet.Text}"));
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("la", true)]
    [InlineData("SELECT 1 WHERE la", true)]
    [InlineData("SELECT o.la", false)]
    [InlineData("SELECT 'la", false)]
    [InlineData("-- la", false)]
    public async Task AreSuggestedWhereSqlIsWritten(string sql, bool isOffered)
    {
        var (_, _, items) = await Suggestions.FindAsync(sql, sql.Length, Providers.Find("sqlite").Dialect, null, "", [new("a", "last orders", "", "SELECT *\nFROM orders")]);
        var found = items.Where(item => item.Kind == SuggestionKind.Snippet).ToList();
        Assert.Equal(isOffered ? ["last orders"] : [], found.Select(item => item.Name));
        if (isOffered) Assert.Equal("SELECT * FROM orders", found[0].Comment);
    }

    /// <summary>It is written from the suggestions, its places are filled with the keyboard, and nothing runs.</summary>
    [Fact]
    public async Task ItsPlacesAreFilledWithTheKeyboard()
    {
        Save(new Snippet("a", "latest", "sqlite", "SELECT ${column}, count(*)\nFROM ${table}\nGROUP BY ${column}"), new Snippet("b", "latex", "mysql", "SELECT 2"));
        await InWindow(async window =>
        {
            var model = window.Model;
            await model.ConnectAsync(model.Connections[0]);
            model.Open(model.Connections[0]);
            Dispatcher.UIThread.RunJobs();
            var editor = window.Query.Editor;
            editor.TextArea.Focus();
            window.KeyTextInput("l");
            window.KeyTextInput("a");
            window.KeyTextInput("t");
            await Until(() => editor.HasSuggestions);
            Shoot(window, "g-snippet-suggested");
            Press(window, Key.Tab, PhysicalKey.Tab);
            await Until(() => !editor.HasSuggestions);
            Assert.Equal("SELECT column, count(*)\nFROM table\nGROUP BY column", Text());
            Assert.Equal("column", editor.SelectedText);

            window.KeyTextInput("customer");
            await Until(() => Text().EndsWith("GROUP BY customer"));
            Press(window, Key.Escape, PhysicalKey.Escape);
            Assert.StartsWith("SELECT customer,", Text());

            string Text() => editor.Document.Text.ReplaceLineEndings("\n");
        });
        await InWindow(async window =>
        {
            var model = window.Model;
            var tab = model.Open(model.Connections[0], "", "  xx");
            Dispatcher.UIThread.RunJobs();
            var editor = window.Query.Editor;
            editor.Select(2, 2);
            // The suggestions are another way, and here they would be in the middle.
            model.Settings.Suggests = false;
            window.InsertSnippet(model.Snippets.Single(snippet => snippet.Name == "latest"));
            await Until(() => editor.SelectedText == "column");
            Shoot(window, "g-snippet-places");
            window.KeyTextInput("customer");
            Press(window, Key.Tab, PhysicalKey.Tab);
            Assert.Equal("table", editor.SelectedText);
            window.KeyTextInput("orders");
            Press(window, Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Equal("customer", editor.SelectedText);
            Press(window, Key.Enter, PhysicalKey.Enter);
            // The lines keep the place where it was written.
            Assert.Equal("  SELECT customer, count(*)\n  FROM orders\n  GROUP BY customer", editor.Document.Text.ReplaceLineEndings("\n"));
            Assert.Empty(tab.Results);
            Assert.False(tab.IsRunning);
            Assert.False(tab.Connection!.IsConnected);
            Assert.Empty(await model.ReadHistoryAsync());

            // Another tab while it is being filled does not get what is written here.
            window.InsertSnippet(model.Snippets.Single(snippet => snippet.Name == "latest"));
            await Until(() => editor.SelectedText == "column");
            var other = model.Open(model.Connections[0], "", "one\ttwo");
            Dispatcher.UIThread.RunJobs();
            editor.TextArea.Focus();
            editor.CaretOffset = 0;
            window.KeyTextInput("x");
            Assert.Equal("xone\ttwo", other.Document.Text.Text);
        });

    }

    [Fact]
    public async Task IsFoundInThePalette()
    {
        Save(new Snippet("a", "latest orders", "", "SELECT *\nFROM orders"), new Snippet("b", "latest mysql", "mysql", "SELECT 2"));
        await InWindow(async window =>
        {
            var model = window.Model;
            window.OpenPalette();
            Dispatcher.UIThread.RunJobs();
            window.KeyTextInput("latest");
            var list = window.Overlay.GetControl<ListBox>().Single(list => list.Name == "PaletteList");
            await Until(() => list.ItemCount == 1);
            Shoot(window, "g-snippet-palette");
            Press(window, Key.Enter, PhysicalKey.Enter);
            // There was no query, so it makes one.
            await Until(() => model.SelectedQuery?.Document.Text.TextLength > 0);
            Assert.Equal("SELECT *\nFROM orders", model.SelectedQuery!.Document.Text.Text.ReplaceLineEndings("\n"));
            Assert.Empty(model.SelectedQuery.Results);
            Assert.False(model.SelectedQuery.IsRunning);
        });
    }

    [Fact]
    public async Task ThePageHasThem()
    {
        Save();
        await InWindow(async window =>
        {
            var model = window.Model;
            model.Open(model.Connections[0], "", "SELECT id\nFROM orders\nWHERE customer = :customer\nORDER BY id DESC");
            model.OpenPage(PageKind.History);
            Dispatcher.UIThread.RunJobs();
            // It is the same page that was already open.
            model.OpenPage(PageKind.History, part: "snippets");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, model.Tabs.Count);
            Shoot(window, "g-snippets-none");

            Find<Button>(window.Page, "NewSnippetButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.Asking != null);
            var dialog = window.Asking!;
            await Until(() => Find<TextBox>(dialog, "SnippetName").IsFocused);
            window.KeyTextInput("newest");
            Find<TextBox>(dialog, "SnippetText").Text = "SELECT *\nFROM ${table}\nORDER BY ${column} DESC\nLIMIT 50";
            Find<ComboBox>(dialog, "SnippetEngine").SelectedIndex = 2;
            Shoot(window, "g-snippet-dialog");
            Find<Button>(dialog, "AcceptButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => model.Snippets.Count == 1 && window.Asking == null);
            Assert.Equal(("newest", "postgresql"), (model.Snippets[0].Name, model.Snippets[0].Provider));

            // What is written in a query can be one, with its engine.
            model.SelectedTab = model.Tabs[0];
            Dispatcher.UIThread.RunJobs();
            window.Actions.Single(action => action.Id == "save-snippet").Run!();
            await Until(() => window.Asking != null);
            dialog = window.Asking!;
            await Until(() => Find<TextBox>(dialog, "SnippetName").IsFocused);
            window.KeyTextInput("orders of a customer");
            Press(window, Key.Enter, PhysicalKey.Enter);
            await Until(() => model.Snippets.Count == 2 && window.Asking == null);
            var saved = model.Snippets.Single(snippet => snippet.Name == "orders of a customer");
            Assert.Equal(("sqlite", "SELECT id\nFROM orders\nWHERE customer = :customer\nORDER BY id DESC"), (saved.Provider, saved.Text.ReplaceLineEndings("\n")));

            window.Actions.Single(action => action.Id == "snippets").Run!();
            Dispatcher.UIThread.RunJobs();
            var rows = window.Page.GetControl<ListBox>().Single(list => list is { IsVisible: true, ItemCount: 2 });
            rows.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Shoot(window, "g-snippets");
        });
    }
}
