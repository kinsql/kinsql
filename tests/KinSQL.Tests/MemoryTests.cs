using System.Runtime.CompilerServices;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>What was closed is not kept: a day of work opens hundreds of pages.</summary>
[Collection("window")]
public sealed class MemoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public MemoryTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Finding.Delete(_folder);

    [Fact]
    public Task ForgetsWhatWasClosed() => HeadlessApp.Ui.Dispatch(async () =>
    {
        var file = Path.Combine(_folder, "shop.db");
        using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE a (id INTEGER PRIMARY KEY, name TEXT); INSERT INTO a VALUES (1, 'one'), (2, 'two'); CREATE TABLE b (id INTEGER PRIMARY KEY, a_id INTEGER REFERENCES a (id)); CREATE TRIGGER c AFTER INSERT ON a BEGIN SELECT 1; END";
            command.ExecuteNonQuery();
        }
        using (var data = new LocalData(Path.Combine(_folder, "data"))) data.Save(new Profile { Id = "shop", Name = "Shop", Provider = "sqlite", Database = file });
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        var model = window.Model;
        await model.Explorer.ExpandAsync(model.Explorer.Rows[0]);
        await Until(() => model.Explorer.Rows.Any(row => row.Name == "a"));

        var closed = new List<(string Name, WeakReference Tab, WeakReference Page)>();
        foreach (var part in Enum.GetValues<TablePart>()) await OpenAndCloseAsync(window, $"table {part}", () => model.OpenTableAsync(model.Explorer.Rows.First(row => row.Name == "a"), part), closed);
        foreach (var kind in Enum.GetValues<PageKind>().Where(kind => kind != PageKind.Plan)) await OpenAndCloseAsync(window, kind.ToString(), () => { model.OpenPage(kind); return Task.CompletedTask; }, closed);
        await OpenAndCloseAsync(window, "query", () => model.Open(model.Connections[0], "", "select * from a").RunAllAsync(), closed);
        await OpenAndCloseAsync(window, "new table", () => { model.NewTable(model.Connections[0], "main"); return Task.CompletedTask; }, closed);
        await OpenAndCloseAsync(window, "trigger", () => model.OpenStoredAsync(model.Connections[0], new("main", "c", Core.Connections.StoredKind.Trigger, Table: "a")), closed);
        // The window remembers the last box that had the keyboard, and with it its page. It is only one.
        window.Explorer.FilterBox.Focus();

        for (var i = 0; i < 20 && closed.Any(one => one.Tab.IsAlive || one.Page.IsAlive); i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.CaptureFrame();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50);
        }
        var kept = closed.Where(one => one.Tab.IsAlive || one.Page.IsAlive).Select(one => $"{one.Name}: {(one.Tab.IsAlive ? "tab " : "")}{(one.Page.IsAlive ? "page" : "")}").ToList();
        await model.CloseAsync();
        Assert.True(kept.Count == 0, string.Join("\n", kept));
        return true;
    }, TestContext.Current.CancellationToken);

    // Apart, so that nothing of this method stays in the stack of the other one.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task OpenAndCloseAsync(MainWindow window, string name, Func<Task> open, List<(string, WeakReference, WeakReference)> closed)
    {
        var before = window.Model.Tabs.Count;
        await open();
        for (var i = 0; i < 15; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        window.CaptureFrame();
        if (window.Model.Tabs.Count == before) return;
        closed.Add((name, new(window.Model.SelectedTab), new(window.Page.Content ?? window.Model.SelectedTab)));
        var closing = window.Model.CloseTabCommand.ExecuteAsync(window.Model.SelectedTab);
        for (var i = 0; i < 500 && !closing.IsCompleted; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.Asking?.Close(true);
            await Task.Delay(10);
        }
        Assert.True(closing.IsCompleted, $"It did not close: {name}");
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(condition());
    }
}

internal static class Frames
{
    public static void CaptureFrame(this MainWindow window) => Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Dispose();
}
