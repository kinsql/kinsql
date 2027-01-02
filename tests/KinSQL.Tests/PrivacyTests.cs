using System.Text;
using KinSQL.Core.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Looks for a text in what the application shows and in the bytes of all its files.</summary>
[Collection("window")]
public sealed class PrivacyTests : IDisposable
{
    private const string Marker = "zqx-4417-private";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _data;
    private readonly string _database;

    public PrivacyTests()
    {
        Directory.CreateDirectory(_folder);
        (_data, _database) = (Path.Combine(_folder, "data"), Path.Combine(_folder, "shop.db"));
        using (var connection = new SqliteConnection($"Data Source={_database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT)";
            command.ExecuteNonQuery();
        }
        using var data = new LocalData(_data);
        data.Save(new Profile { Id = "shop", Name = "Shop", Provider = "sqlite", Database = _database });
    }

    public void Dispose() => Finding.Delete(_folder);

    /// <summary>Opens the application with the same folder, uses it and closes it.</summary>
    private Task WithModel(Func<MainModel, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var model = new MainModel(new LocalData(_data), new FakeSecrets(), new Person());
        try
        {
            await use(model);
        }
        finally
        {
            await model.CloseAsync();
        }
        return true;
    }, TestContext.Current.CancellationToken);

    private void Choose(int days, bool tabs)
    {
        using var data = new LocalData(_data);
        data.Save(new Settings { HistoryDays = days, KeepsTabs = tabs });
    }

    /// <summary>The files of the local data that have the text, also in the pages that SQLite does not use.</summary>
    private List<string> FilesWithMarker()
    {
        var found = new List<string>();
        foreach (var path in Directory.GetFiles(_data, "*", SearchOption.AllDirectories))
        {
            // It is always empty, and nobody else can read it while the application is open.
            if (Path.GetFileName(path) == "tabs.lock" && new FileInfo(path).Length == 0) continue;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            if (bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Marker)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Marker)) >= 0) found.Add(Path.GetFileName(path));
        }
        return found;
    }

    /// <summary>Writes in the background, so it is not there at once.</summary>
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 1000; i++)
        {
            try
            {
                if (condition()) return;
            }
            catch (IOException)
            {
                // SQLite is using a part of the file now.
            }
            await Task.Delay(10);
        }
        Assert.Fail($"It did not happen in time: {what}");
    }

    /// <summary>One that ends well, one that fails, one that is canceled and a text that never runs.</summary>
    private static async Task UseAsync(MainModel model)
    {
        var tab = model.Open(model.Connections[0]);
        tab.Document.Text.Text = $"select '{Marker} run'";
        await tab.RunAllAsync();
        Assert.Equal(QueryOutcome.Complete, Assert.Single(tab.Results).Outcome);
        await tab.RunAsync(0, $"select '{Marker} failed' from missing");
        Assert.Equal(QueryOutcome.Failed, Assert.Single(tab.Results).Outcome);
        var running = tab.RunAsync(0, $"with recursive n(i) as (select 1 union all select i + 1 from n) select i, '{Marker} canceled' from n");
        await Until(() => tab is { IsRunning: true, Results: [{ Store.RowCount: > 0 }] }, "the query has rows");
        tab.CancelCommand.Execute(null);
        await running;
        Assert.Equal(QueryOutcome.Canceled, Assert.Single(tab.Results).Outcome);
        model.Open(model.Connections[0], "", $"-- {Marker} written");
    }

    [Fact]
    public async Task LeavesNothingWithoutHistoryAndTabs()
    {
        // The same use leaves all of it with the usual preferences, so the search works.
        await WithModel(UseAsync);
        Assert.Equal(["kinsql.db"], FilesWithMarker());
        await WithModel(async model =>
        {
            Assert.Equal(["canceled", "failed", "run"], (await model.ReadHistoryAsync(Marker)).Select(entry => entry.Text.Contains("canceled") ? "canceled" : entry.Text.Contains("failed") ? "failed" : "run"));
            Assert.Equal(2, model.Queries.Count());
        });

        Finding.Delete(_data);
        using (var data = new LocalData(_data)) data.Save(new Profile { Id = "shop", Name = "Shop", Provider = "sqlite", Database = _database });
        Choose(days: 0, tabs: false);
        await WithModel(async model =>
        {
            await UseAsync(model);
            Assert.Empty(FilesWithMarker());
        });
        Assert.Empty(FilesWithMarker());
        await WithModel(async model =>
        {
            Assert.Empty(model.Tabs);
            Assert.Empty(await model.ReadHistoryAsync());
            Assert.Empty(model.SavedQueries);
        });
        Assert.Empty(FilesWithMarker());
    }

    [Fact]
    public async Task ForgetsWhatWasThereWhenThePreferencesChange()
    {
        await WithModel(async model =>
        {
            await UseAsync(model);
            await Until(() => FilesWithMarker().Count > 0, "it is saved");
            model.KeepHistory(0);
            model.KeepTabs(false);
            // At once, and not when the application is closed.
            await Until(() => FilesWithMarker().Count == 0, "it is not in any file");
            Assert.Empty(await model.ReadHistoryAsync());
            // They are still open, and they are not written again.
            Assert.Equal(2, model.Queries.Count());
        });
        Assert.Empty(FilesWithMarker());
        await WithModel(async model =>
        {
            Assert.Empty(model.Tabs);
            Assert.Empty(await model.ReadHistoryAsync());
        });
    }

    /// <summary>It was closed by force after choosing, or another window had the tabs.</summary>
    [Fact]
    public async Task ForgetsWhenItStartsWhatShouldNotBeThere()
    {
        await WithModel(UseAsync);
        Choose(days: 0, tabs: false);
        Assert.NotEmpty(FilesWithMarker());
        await WithModel(model => Until(() => FilesWithMarker().Count == 0, "it is not in any file"));
        Assert.Empty(FilesWithMarker());
    }

    [Fact]
    public async Task KeepsTheQueriesThatTheUserSaved()
    {
        await WithModel(async model =>
        {
            var tab = model.Open(model.Connections[0], "", $"select '{Marker} saved'", "Daily");
            await model.SaveQueryCommand.ExecuteAsync(null);
            await tab.RunAllAsync();
            model.KeepHistory(0);
            model.KeepTabs(false);
        });
        await WithModel(async model =>
        {
            Assert.Empty(model.Tabs);
            Assert.Empty(await model.ReadHistoryAsync());
            Assert.Equal(("Daily", $"select '{Marker} saved'"), (Assert.Single(model.SavedQueries).Name, model.SavedQueries[0].Text));
            await model.DeleteSavedAsync(model.SavedQueries[0]);
            Assert.Empty(FilesWithMarker());
        });
    }

    [Fact]
    public Task ForgetsAtOnceWhatTheUserDeletes() => WithModel(async model =>
    {
        // Only the history and the saved queries have it: the text of the tab is empty.
        var tab = model.Open(model.Connections[0]);
        await tab.RunAsync(0, $"select '{Marker}'");
        await Until(() => FilesWithMarker().Count > 0, "it is saved");
        await model.ClearHistoryAsync();
        Assert.Empty(FilesWithMarker());

        await tab.RunAsync(0, $"select '{Marker}'");
        await model.SaveTextAsync($"select '{Marker}'", "shop");
        Assert.NotEmpty(FilesWithMarker());
        await model.ForgetEverythingAsync();
        Assert.Empty(FilesWithMarker());
    });

    /// <summary>SQLite moves rows from a page to another one, and the old place keeps a copy that no row has.</summary>
    [Fact]
    public void AShorterHistoryLeavesNoPieces()
    {
        for (var seed = 0; seed < 5; seed++)
        {
            var random = new Random(seed);
            using var data = new LocalData(Path.Combine(_data, $"{seed}"));
            for (var i = 0; i < 600; i++)
            {
                var isOld = i < 300;
                data.Add(new("shop", "Shop", "", Text(isOld), DateTimeOffset.UtcNow.AddDays(isOld ? -20 : 0), TimeSpan.Zero, 1, "Complete"));
                data.Save(new SavedQuery($"{random.Next(200)}", "a", "", Text(random.Next(2) == 0)));
            }
            foreach (var query in data.SavedQueries().Where(query => query.Text.StartsWith(Marker))) data.DeleteSavedQuery(query.Id);
            data.ForgetHistory(7);
            data.Clean();
            Assert.Equal(300, data.History(limit: 1000).Count);
            Assert.Empty(FilesWithMarker());

            string Text(bool isPrivate) => string.Concat(Enumerable.Repeat(isPrivate ? Marker : "select 1 from t;", random.Next(1, 100)));
        }
    }

    [Fact]
    public void WithoutHistoryItForgetsAlsoWhatHasTheSameTimeOrALaterOne()
    {
        using var data = new LocalData(_data);
        data.Add(new("shop", "Shop", "", "select 1", DateTimeOffset.UtcNow.AddHours(1), TimeSpan.Zero, 1, "Complete"));
        data.ForgetHistory(0);
        Assert.Empty(data.History());
    }
}
