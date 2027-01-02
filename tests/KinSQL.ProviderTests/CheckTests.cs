using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What is said of a transfer before it exists. Nothing of it may change the destination.</summary>
public abstract partial class ProviderTests
{
    /// <summary>A table called counted, with a number of its own in id, and a text in name.</summary>
    protected abstract string CountedTable { get; }

    /// <summary>The next number of it, or what says it.</summary>
    protected abstract string NextNumber { get; }

    /// <summary>A trigger of counted that writes a row in the table log for each one that is inserted.</summary>
    protected abstract Task MakeLoggingTrigger();

    /// <summary>A table with a column that the database calculates, called twice, from the column n.</summary>
    protected virtual string CalculatedTable => "CREATE TABLE calculated (n INT, twice INT GENERATED ALWAYS AS (n * 2) STORED)";

    private async Task<TransferPlan> PlanOf(SqlSession session, string from, string to, bool accepts = true, string? sql = null)
    {
        var target = await session.InspectTargetAsync(Table(to), Timeout);
        IReadOnlyList<TransferColumn> source;
        if (sql == null) source = [.. (await session.DescribeAsync(Schema, from, Timeout)).Columns.Select(TransferColumn.Of)];
        else
        {
            var run = session.Start(sql);
            using var store = await run.Store;
            await Ends(run, QueryOutcome.Complete);
            source = [.. store!.Columns.Select(TransferColumn.Of)];
        }
        return new(session.Dialect, source, target, TransferPlan.Match(source, target), [.. source.Select(_ => accepts)]);
    }

    private async Task<(TransferPlan Plan, TransferReport Report)> CheckCopy(string from, string to, int maxCompared = TransferCheck.MaxCompared)
    {
        await using var source = await Open();
        await using var target = await Open();
        var plan = await PlanOf(source, from, to);
        Assert.Equal(PlanProblem.None, plan.FindProblem().Problem);
        using var check = new TransferCheck(plan, maxCompared);
        var report = await check.RunAsync(source, plan.Select(Table(from)), null, target, null, Timeout);
        Assert.Null(report.Error);
        Assert.All(report.Keys, key => Assert.Null(key.Error));
        return (plan, report);
    }

    [Fact]
    public async Task SaysWhatWouldFailAndChangesNothing()
    {
        await Admin(CountedTable);
        await Admin("CREATE TABLE log (id INT)");
        await MakeLoggingTrigger();
        await Admin("INSERT INTO counted (name) VALUES ('one'), ('two')");
        await Admin("DELETE FROM log");
        await Admin("CREATE TABLE origin (id BIGINT, name VARCHAR(200), extra INT)");
        await Admin("INSERT INTO origin VALUES (1, 'taken', 1), (50, 'new', 2), (50, 'again', 3), (51, NULL, 4), (52, 'fine', 5), (2, 'taken too', 6), (50, NULL, 7)");
        var (rows, next) = (await Count("SELECT COUNT(*) FROM counted"), await Count(NextNumber));

        var (plan, report) = await CheckCopy("origin", "counted");
        Assert.Null(plan.Columns[2]);
        Assert.Single(plan.Target.Triggers, name => name.StartsWith("logs_it"));
        Assert.Equal((QueryOutcome.Complete, 7L, 2L, 3L), (report.Outcome, report.Rows, report.Wrong, report.FirstWrong));
        var name = report.Columns[1]!.Values;
        Assert.Equal((5L, 2L, CsvProblem.Missing), (name.Right, name.Wrong, name.Problem));
        Assert.Equal([4L, 7], name.Lines);
        // Row 7 does not go in because of its name, so its key is not repeated.
        var key = Assert.Single(report.Keys);
        Assert.Equal((true, 1L, 5L, true, 2L), (key.IsComplete, key.Repeated, key.Compared, key.ComparedAll, key.Existing));
        Assert.Equal([3L], key.Rows);
        // Two with a wrong name, two with a key that is already there, and the one that repeats another.
        Assert.Equal(5, report.Failing);

        Assert.Equal((rows, next, 0L), (await Count("SELECT COUNT(*) FROM counted"), await Count(NextNumber), await Count("SELECT COUNT(*) FROM log")));
        Assert.Equal(7, await Count("SELECT COUNT(*) FROM origin"));
    }

    [Fact]
    public async Task ACheckNeedsSessionsThatOnlyRead()
    {
        await Admin("CREATE TABLE other (id INT PRIMARY KEY, n INT)");
        await using var reading = await Open();
        await using var writing = await OpenToWrite();
        var plan = await PlanOf(reading, "t", "other");
        using var check = new TransferCheck(plan);
        await Assert.ThrowsAsync<InvalidOperationException>(() => check.RunAsync(writing, plan.Select(Table("t")), null, reading, null, Timeout));
        await Assert.ThrowsAsync<InvalidOperationException>(() => check.RunAsync(reading, plan.Select(Table("t")), null, writing, null, Timeout));
        // What changes something by another way is refused too, by KinSQL or by the server.
        await Assert.ThrowsAsync<QueryRefusedException>(() => check.RunAsync(reading, "DELETE FROM t", null, reading, null, Timeout));
        var report = await check.RunAsync(reading, HiddenChange, null, reading, null, Timeout);
        Assert.Equal(QueryOutcome.Failed, report.Outcome);
        Assert.Equal(0, await Count("SELECT n FROM t"));
        await StillWorks(reading);
        await StillWorks(writing);
    }

    [Fact]
    public async Task ChecksAQueryWithItsValues()
    {
        await Admin("CREATE TABLE other (id INT PRIMARY KEY, n INT NOT NULL); INSERT INTO t VALUES (2, 20), (3, 30), (4, NULL)");
        await using var session = await Open();
        await using var target = await Open();
        const string sql = "SELECT id, n FROM t WHERE id >= :least";
        IReadOnlyList<ParameterValue> values = [new("least", ParameterType.Integer, "3")];
        var plan = await PlanOf(session, "", "other", sql: "SELECT id, n FROM t WHERE id >= 3");
        using var check = new TransferCheck(plan);
        var report = await check.RunAsync(session, sql, values, target, null, Timeout);
        Assert.True(report.Outcome == QueryOutcome.Complete, report.Error?.ToString());
        Assert.Equal((2L, 1L, 2L), (report.Rows, report.Wrong, report.FirstWrong));

        // If the columns are not the ones of the plan, nothing is said about the rows.
        using var later = new TransferCheck(plan);
        var changed = await later.RunAsync(session, "SELECT n, id FROM t", null, target, null, Timeout);
        Assert.Equal((QueryOutcome.Failed, 0L), (changed.Outcome, changed.Rows));
        Assert.False(changed.IsWhole);
    }

    [Fact]
    public async Task FindsTheKeysOfSeveralColumns()
    {
        await Admin("CREATE TABLE pairs (a INT NOT NULL, b VARCHAR(40) NOT NULL, c INT, PRIMARY KEY (a, b), UNIQUE (c))");
        await Admin("CREATE TABLE origin (b VARCHAR(40), a INT, c INT)");
        await Admin("INSERT INTO pairs VALUES (1, 'it''s', 1), (1, 'other', 2), (2, 'it''s', NULL)");
        // Only the whole pair is a key. In c, two NULL are not the same.
        await Admin("INSERT INTO origin VALUES ('it''s', 1, NULL), ('it''s', 3, NULL), ('other', 2, 2), ('\"漢\" 😀 %', 7, 9), ('\"漢\" 😀 %', 7, 9)");
        var (_, report) = await CheckCopy("origin", "pairs");
        var (pair, c) = (report.Keys.Single(key => key.Key.IsPrimary), report.Keys.Single(key => !key.Key.IsPrimary));
        Assert.Equal((1L, 1L, 5L, "1, it's"), (pair.Repeated, pair.Existing, pair.Compared, pair.Example));
        Assert.Equal((1L, 1L, 3L), (c.Repeated, c.Existing, c.Compared));
        // They can be the same rows in both of them, so they are not added.
        Assert.Equal((0L, 2L, 5L), (report.Wrong, report.Failing, report.FirstWrong));
    }

    [Fact]
    public async Task SaysIfNotAllTheKeysWereLookedFor()
    {
        await Admin("CREATE TABLE other (id INT PRIMARY KEY, n INT); CREATE TABLE origin (id INT, n INT)");
        await Admin($"INSERT INTO origin VALUES {string.Join(", ", Enumerable.Range(1, 900).Select(i => $"({i}, 0)"))}");
        await Admin("INSERT INTO other VALUES (1, 0), (350, 0), (899, 0)");
        var (_, report) = await CheckCopy("origin", "other", maxCompared: 500);
        var key = Assert.Single(report.Keys);
        Assert.Equal((500L, false, 2L, 0L), (key.Compared, key.ComparedAll, key.Existing, key.Repeated));
        Assert.Equal(900, report.Rows);
        Assert.Equal((900L, true, 3L), (await CheckCopy("origin", "other")).Report.Keys[0] is var all ? (all.Compared, all.ComparedAll, all.Existing) : default);
    }

    [Fact]
    public async Task AKeyThatIsLookedForTwiceIsCountedOnce()
    {
        await Admin("CREATE TABLE other (id INT PRIMARY KEY, n INT); CREATE TABLE origin (id INT, n INT); INSERT INTO other VALUES (1, 0)");
        // They are so far apart that they are not asked for together.
        await Admin($"INSERT INTO origin VALUES {string.Join(", ", Enumerable.Range(1, 900).Append(1).Select(i => $"({i}, 0)"))}");
        var (_, report) = await CheckCopy("origin", "other");
        Assert.Equal((1L, 1L, 2L), (report.Keys[0].Existing, report.Keys[0].Repeated, report.Failing));
    }

    [Fact]
    public async Task AKeyThatIsNotWholeIsNotLookedFor()
    {
        await Admin("CREATE TABLE pairs (a INT DEFAULT 1, b INT, UNIQUE (a, b)); CREATE TABLE origin (b INT); INSERT INTO origin VALUES (1), (1)");
        var key = Assert.Single((await CheckCopy("origin", "pairs")).Report.Keys);
        Assert.Equal((false, null), (key.IsComplete, key.Repeated));
    }

    [Fact]
    public async Task ACheckCanBeStoppedAndSaysWhatItRead()
    {
        await Admin("CREATE TABLE large (k BIGINT, a TEXT)");
        await using var source = await Open();
        await using var target = await Open();
        var plan = await PlanOf(source, "", "large", sql: ManyRows(1));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Timeout);
        using var check = new TransferCheck(plan);
        var running = check.RunAsync(source, ManyRows(50_000_000), null, target, null, stop.Token);
        await Wait(() => check.Rows > 1000, running);
        await stop.CancelAsync();
        var report = await running.WaitAsync(TimeSpan.FromSeconds(25), Timeout);
        Assert.Equal((QueryOutcome.Canceled, false, false), (report.Outcome, report.IsWhole, report.IsTimedOut));
        Assert.InRange(report.Rows, 1001, 49_999_999);
        await StillWorks(source);

        // The same with the limit of time, that says it.
        using var slow = new TransferCheck(plan);
        var limited = await slow.RunAsync(source, ManyRows(50_000_000), null, target, TimeSpan.FromMilliseconds(700), Timeout).WaitAsync(TimeSpan.FromSeconds(25), Timeout);
        Assert.Equal((QueryOutcome.Canceled, true), (limited.Outcome, limited.IsTimedOut));
        await StillWorks(source);
        Assert.Equal(0, await Count("SELECT COUNT(*) FROM large"));
    }

    private static async Task Wait(Func<bool> until, Task running)
    {
        var start = Environment.TickCount64;
        while (!until() && !running.IsCompleted && Environment.TickCount64 - start < 20_000) await Task.Delay(10, Timeout);
        Assert.True(until(), $"It did not happen. Running: {running.Status}");
    }

    [Fact]
    public async Task AMillionRowsDoNotStayInMemory()
    {
        const int count = 1_000_000;
        await Admin("CREATE TABLE large (k BIGINT PRIMARY KEY, a TEXT)");
        await using var source = await Open();
        await using var target = await Open();
        // Each one is twice, so a list of the keys that were seen would have all of them.
        var half = $"SELECT k, a FROM ({ManyRows(count / 2)}) half";
        var plan = await PlanOf(source, "", "large", sql: ManyRows(1));
        using var check = new TransferCheck(plan, maxCompared: 1000);
        var (before, most) = (GC.GetTotalMemory(forceFullCollection: true), 0L);
        var running = check.RunAsync(source, $"{half} UNION ALL {half}", null, target, null, Timeout);
        while (!running.IsCompleted)
        {
            most = Math.Max(most, GC.GetTotalMemory(forceFullCollection: true) - before);
            await Task.WhenAny(running, Task.Delay(200, Timeout));
        }
        var report = await running;
        Assert.True(report.Outcome == QueryOutcome.Complete, report.Error?.ToString());
        Assert.Equal((count, 0L, count / 2), (report.Rows, report.Wrong, report.Keys[0].Repeated));
        // The rows are about a thousand bytes each.
        Assert.InRange(most, 0, 40_000_000);
        Assert.Equal(0, await Count("SELECT COUNT(*) FROM large"));
    }

    [Fact]
    public async Task SaysWhatCannotBeADestination()
    {
        await Admin("CREATE VIEW seen AS SELECT id FROM t");
        await Admin(CalculatedTable);
        await using var session = await Open();
        Assert.Equal(TargetProblem.View, (await session.InspectTargetAsync(new(Schema, "seen", ObjectKind.View), Timeout)).Problem);
        var target = await session.InspectTargetAsync(Table("calculated"), Timeout);
        Assert.Equal(TargetProblem.None, target.Problem);
        Assert.Equal([true, false], target.Table.Columns.Select(target.CanTake));
    }

    [Fact]
    public async Task KnowsWhenTwoConnectionsAreTheSamePlace()
    {
        await using var one = await Open();
        await using var two = await Open();
        var (first, second) = (await one.ReadPlaceAsync(Timeout), await two.ReadPlaceAsync(Timeout));
        Assert.NotEmpty(first.Server);
        Assert.True(first.IsSame(second));
        Assert.Equal(first, (await one.InspectTargetAsync(Table("t"), Timeout)).Place with { Started = first.Started });
    }
}
