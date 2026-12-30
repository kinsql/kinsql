using System.Diagnostics;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What every database has to do. Each test has its own database, with a table t that has the row (1, 0).</summary>
public abstract class ProviderTests : IAsyncLifetime
{
    protected const string CreateTable = "CREATE TABLE t (id INT PRIMARY KEY, n INT); INSERT INTO t VALUES (1, 0)";
    protected const string Mark = "kinsql_cancel_mark";

    protected static CancellationToken Timeout => TestContext.Current.CancellationToken;

    protected abstract DatabaseProvider Provider { get; }
    protected abstract ConnectionSettings Settings { get; }

    /// <summary>Queries that never end: one that does not give rows, and one that does.</summary>
    protected abstract string[] Endless { get; }

    /// <summary>A function or query that starts like one that reads, and that only the server can refuse.</summary>
    protected abstract string HiddenChange { get; }

    public abstract ValueTask InitializeAsync();
    public abstract ValueTask DisposeAsync();

    /// <summary>Runs in another connection, that can write.</summary>
    protected abstract Task Admin(string sql);
    protected abstract Task<long> Count(string sql);
    protected abstract Task<long> CountRunning(string mark);

    protected Task<SqlSession> Open() => Provider.OpenAsync(Settings, Timeout);

    protected static async Task<(QueryOutcome Outcome, string?[][] Rows, QueryRun Run)> Run(SqlSession session, string sql)
    {
        var run = session.Start(sql);
        using var store = await run.Store;
        var outcome = await run.Completion;
        var rows = new List<string?[]>();
        for (long r = 0; store != null && r < store.RowCount; r++)
        {
            store.TryRead(r, out var row);
            var cells = row.Cells();
            var values = new string?[store.Columns.Count];
            for (var c = 0; c < values.Length; c++)
            {
                cells.Next();
                values[c] = cells.IsNull ? null : cells.Text();
            }
            rows.Add(values);
        }
        return (outcome, [.. rows], run);
    }

    protected static async Task Ends(QueryRun run, QueryOutcome expected)
    {
        var outcome = await run.Completion.WaitAsync(TimeSpan.FromSeconds(25), Timeout);
        Assert.True(outcome == expected, $"Expected {expected}, but it ended as {outcome}: {run.Error}");
    }

    protected static async Task StillWorks(SqlSession session) =>
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);

    [Fact]
    public async Task TheServerRefusesChanges()
    {
        await using var session = await Open();
        var (outcome, _, run) = await Run(session, HiddenChange);
        Assert.Equal(QueryOutcome.Failed, outcome);
        Assert.IsNotType<OutcomeUnknownException>(run.Error);
        Assert.Equal(0, await Count("SELECT n FROM t"));
        Assert.Throws<QueryRefusedException>(() => session.Start("DELETE FROM t"));
        Assert.Throws<QueryRefusedException>(() => session.Start("SELECT 1; DELETE FROM t"));
        await StillWorks(session);
    }

    [Fact]
    public async Task CancelStopsTheServerAndKeepsTheConnection()
    {
        await using var session = await Open();
        foreach (var sql in Endless)
        {
            var run = session.Start(sql);
            await Task.Delay(700, Timeout);
            var clock = Stopwatch.StartNew();
            run.Cancel();
            await Ends(run, QueryOutcome.Canceled);
            Assert.InRange(clock.ElapsedMilliseconds, 0, 1500);
            Assert.Equal(0, await CountRunning(Mark));
            (await run.Store)?.Dispose();
        }
        await StillWorks(session);
    }

    [Fact]
    public async Task StopsWhenTheResultIsTooLarge()
    {
        await using var session = await Open();
        var run = session.Start(Endless[^1], 500_000);
        using var store = await run.Store;
        await Ends(run, QueryOutcome.TooLarge);
        Assert.True(store!.RowCount > 1000);
        await StillWorks(session);
    }

    [Fact]
    public async Task ReportsErrorsAndKeepsTheConnection()
    {
        await using var session = await Open();
        var (outcome, _, run) = await Run(session, "SELECT * FROM missing");
        Assert.Equal(QueryOutcome.Failed, outcome);
        Assert.Contains("missing", run.Error!.Message);
        await StillWorks(session);
    }

    [Fact]
    public async Task DescribesTables()
    {
        await Admin("CREATE TABLE \"an odd 'name\" (a INT NOT NULL, b VARCHAR(20) DEFAULT 'x', c INT NOT NULL, d INT, PRIMARY KEY (c, a), UNIQUE (d))".Replace('"', Provider.Dialect.Quote("a")[0]));
        await Admin("CREATE VIEW seen AS SELECT * FROM t");
        await using var session = await Open();
        Assert.Equal(Schema, session.DefaultSchema);
        Assert.Contains(Schema, await session.ListSchemasAsync(Timeout));
        Assert.Equal(
            [new(Schema, "an odd 'name", ObjectKind.Table), new(Schema, "seen", ObjectKind.View), new(Schema, "t", ObjectKind.Table)],
            (await session.ListObjectsAsync(Schema, Timeout)).OrderBy(o => o.Name, StringComparer.Ordinal));
        var table = await session.DescribeAsync(Schema, "an odd 'name", Timeout);
        Assert.Equal(["a", "b", "c", "d"], table.Columns.Select(c => c.Name));
        Assert.Equal([false, true, false, true], table.Columns.Select(c => c.IsNullable));
        Assert.Contains("20", table.Columns[1].Type);
        Assert.Contains("x", table.Columns[1].Default);
        Assert.Equal(["c", "a"], Assert.Single(table.Keys, k => k.IsPrimary).Columns);
        Assert.Equal(["d"], Assert.Single(table.Keys, k => !k.IsPrimary).Columns);
        await StillWorks(session);
    }

    /// <summary>Where the tables of the test are.</summary>
    protected abstract string Schema { get; }
}
