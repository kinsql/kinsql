using System.Diagnostics;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using KinSQL.Core.Results;
using KinSQL.Desktop.Results;
using Xunit;

namespace KinSQL.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Desktop.App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class ResultGridTests
{
    private static readonly HeadlessUnitTestSession Ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    private static Task OnUi(Action<Window, ResultGrid> test) => Ui.Dispatch(() =>
    {
        var grid = new ResultGrid();
        var window = new Window { Width = 1200, Height = 700, Content = grid };
        window.Show();
        try { test(window, grid); }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static ResultStore Rows(int count, int columns = 20)
    {
        var store = new ResultStore([.. Enumerable.Range(0, columns).Select(c => new ResultColumn($"c{c}", "X", false, c % 2 == 0))]);
        Add(store, 0, count);
        return store;
    }

    private static void Add(ResultStore store, int from, int count)
    {
        var row = new RowWriter();
        for (var r = from; r < from + count; r++)
        {
            row.Clear();
            for (var c = 0; c < store.Columns.Count; c++)
            {
                if (c % 2 == 0) row.Format((long)r * (c + 1));
                else row.Text($"text {r} {c}\nsecond line");
            }
            store.Add(row);
        }
    }

    private static void Draw(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task TheKeyboardReachesEveryCell() => OnUi((window, grid) =>
    {
        using var store = Rows(100_000);
        grid.Store = store;
        Draw(window);
        grid.View.Focus();
        window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
        window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
        Draw(window);
        Assert.Equal("text 99999 19\nsecond line", grid.View.SelectedText());
        Assert.Equal(grid.View.MaxTop, grid.View.Top);
        Assert.True(grid.View.Left > 0);
        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
        window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
        Assert.Equal("99998", grid.View.SelectedText());
        window.KeyPress(Key.Home, RawInputModifiers.Control, PhysicalKey.Home, null);
        Assert.Equal("0", grid.View.SelectedText());
        Assert.Equal((0, 0), (grid.View.Top, grid.View.Left));
    });

    [Fact]
    public Task NumbersAreNeverCut() => OnUi((window, grid) =>
    {
        using var store = Rows(100);
        grid.Store = store;
        Draw(window);
        var narrow = grid.View.WidthOf(0);
        Add(store, 100_000_000, 50);
        grid.Refresh();
        grid.View.Top = grid.View.MaxTop;
        Draw(window);
        // Nine digits of this font need more than what three did.
        Assert.True(grid.View.WidthOf(0) > narrow + 20, $"{narrow} -> {grid.View.WidthOf(0)}");
    });

    [Fact]
    public Task FollowsAResultThatGrowsAndOneThatIsReplaced() => OnUi((window, grid) =>
    {
        using var store = Rows(0);
        grid.Store = store;
        Draw(window);
        Assert.Null(grid.View.SelectedText());
        Add(store, 0, 1000);
        grid.Refresh();
        Draw(window);
        Assert.True(grid.View.MaxTop > 900);
        grid.View.Top = 500;
        using var other = Rows(3, 2);
        grid.Store = other;
        Draw(window);
        Assert.Equal(0, grid.View.MaxTop);
        grid.Store = null;
        Draw(window);
    });

    [Fact]
    public Task TellsScreenReadersTheSelectedCell() => OnUi((window, grid) =>
    {
        using var store = Rows(10);
        grid.Store = store;
        Draw(window);
        var peer = ControlAutomationPeer.CreatePeerForElement(grid.View);
        var value = Assert.IsAssignableFrom<IValueProvider>(peer);
        Assert.Equal("", value.Value);
        grid.View.Select(4, 2);
        Assert.Contains("5, c2: 12", value.Value);
        Assert.Contains("10", peer.GetHelpText());
    });

    [Fact]
    public Task DrawsAnyPartOfALargeResultQuickly() => OnUi((window, grid) =>
    {
        using var store = Rows(300_000);
        grid.Store = store;
        for (var i = 0; i < 10; i++) Draw(window);
        var random = new Random(1);
        List<double> jumps = [], steps = [];
        for (var i = 0; i < 100; i++)
        {
            var clock = Stopwatch.StartNew();
            grid.View.Top = random.NextDouble() * grid.View.MaxTop;
            Draw(window);
            jumps.Add(clock.Elapsed.TotalMilliseconds);
            clock.Restart();
            grid.View.Top += 3;
            Draw(window);
            steps.Add(clock.Elapsed.TotalMilliseconds);
        }
        jumps.Sort();
        steps.Sort();
        TestContext.Current.TestOutputHelper!.WriteLine($"jump: median {jumps[50]:0.0} ms, 95% {jumps[95]:0.0} ms; wheel: median {steps[50]:0.0} ms, 95% {steps[95]:0.0} ms");
        // Far from the usual time, to find only a serious change in any machine.
        Assert.InRange(jumps[50], 0, 200);
        Assert.InRange(steps[50], 0, 100);
    });
}
