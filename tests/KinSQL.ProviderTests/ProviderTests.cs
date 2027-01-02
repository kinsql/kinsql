using System.Diagnostics;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What every database has to do. Each test has its own database, with a table t that has the row (1, 0).</summary>
public abstract partial class ProviderTests : IAsyncLifetime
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

    protected static async Task<(QueryOutcome Outcome, string?[][] Rows, QueryRun Run)> Run(SqlSession session, string sql, IReadOnlyList<ParameterValue>? parameters = null)
    {
        var run = session.Start(sql, mayChange: true, values: parameters);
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

    protected static async Task Ends(QueryRun run, QueryOutcome expected, int seconds = 25)
    {
        var outcome = await run.Completion.WaitAsync(TimeSpan.FromSeconds(seconds), Timeout);
        Assert.True(outcome == expected, $"Expected {expected}, but it ended as {outcome}: {run.Error}");
    }

    protected static async Task StillWorks(SqlSession session)
    {
        var (outcome, rows, run) = await Run(session, "SELECT id FROM t ORDER BY id");
        Assert.True(outcome == QueryOutcome.Complete, run.Error?.ToString());
        Assert.Equal("1", rows[0][0]);
    }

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

    protected static byte[] Cells(params string?[] values)
    {
        var row = new RowWriter();
        foreach (var value in values)
        {
            if (value == null) row.Null();
            else row.Text(value);
        }
        return row.Row.ToArray();
    }

    protected Task<SqlSession> OpenToWrite() => Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);

    private static async Task<QueryRun> Writes(SqlSession session, string sql, QueryOutcome expected = QueryOutcome.Complete)
    {
        var run = session.Start(sql, write: true);
        await Ends(run, expected);
        (await run.Store)?.Dispose();
        return run;
    }

    /// <summary>Only its parameters change between databases.</summary>
    private string Lock => Provider.IsFile ? "" : " FOR UPDATE";

    [Fact]
    public async Task WritesOnlyWhenItIsAsked()
    {
        await using (var reading = await Open())
        {
            Assert.Throws<QueryRefusedException>(() => reading.Start("DELETE FROM t", write: true));
            await Assert.ThrowsAsync<QueryRefusedException>(() => reading.BeginAsync(Timeout));
            await Assert.ThrowsAsync<QueryRefusedException>(() => reading.ApplyAsync([], Timeout));
        }
        await using var session = await OpenToWrite();
        Assert.Throws<QueryRefusedException>(() => session.Start("DELETE FROM t"));
        var refused = await Run(session, HiddenChange);
        Assert.True(session.NeedsWriting(refused.Run.Error!));
        Assert.Equal(0, await Count("SELECT n FROM t"));

        Assert.Equal(1, (await Writes(session, "UPDATE t SET n = 5")).Affected);
        Assert.Equal(5, await Count("SELECT n FROM t"));
        Assert.Equal(0, (await Writes(session, "DELETE FROM t WHERE id = 99")).Affected);
        // Afterwards it refuses changes again, also when it failed.
        Assert.False(session.NeedsWriting((await Writes(session, "INSERT INTO t VALUES (1, 1)", QueryOutcome.Failed)).Error!));
        Assert.Equal(QueryOutcome.Failed, (await Run(session, HiddenChange)).Outcome);
        Assert.Equal(5, await Count("SELECT n FROM t"));
        Assert.Throws<QueryRefusedException>(() => session.Start("DELETE FROM t; DELETE FROM t", write: true));
        Assert.Throws<QueryRefusedException>(() => session.Start("SAVEPOINT a", write: true));
    }

    [Fact]
    public async Task SavesATransactionOrNothing()
    {
        await using var session = await OpenToWrite();
        await session.BeginAsync(Timeout);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ListSchemasAsync(Timeout));
        await Writes(session, "INSERT INTO t VALUES (2, 2)");
        await Writes(session, "INSERT INTO t VALUES (2, 3)", QueryOutcome.Failed);
        await Writes(session, "INSERT INTO t VALUES (3, 3)");
        Assert.Equal("3", (await Run(session, "SELECT COUNT(*) FROM t")).Rows[0][0]);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        await session.CommitAsync(Timeout);
        Assert.Equal(TransactionState.None, session.Transaction);
        Assert.Equal(3, await Count("SELECT COUNT(*) FROM t"));

        await session.BeginAsync(Timeout);
        await Writes(session, "DELETE FROM t");
        Assert.True(await session.RollbackAsync(Timeout));
        Assert.Equal(3, await Count("SELECT COUNT(*) FROM t"));
        Assert.Equal(QueryOutcome.Failed, (await Run(session, HiddenChange)).Outcome);
        await StillWorks(session);

        // Closing is like undoing.
        await session.BeginAsync(Timeout);
        await Writes(session, "DELETE FROM t");
        await session.DisposeAsync();
        Assert.Equal(3, await Count("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public async Task EditsOnlyTheRowThatWasSeen()
    {
        await Admin("INSERT INTO t VALUES (2, 20)");
        await Admin("INSERT INTO t VALUES (3, NULL)");
        await using var session = await OpenToWrite();
        RowEdit Edit(int id, string? seen, string change) =>
            new(change, $"SELECT id, n FROM t WHERE id = {id}{Lock}", Cells($"{id}", seen), ["id", "n"]);
        async Task<EditConflictException> Conflicts(params RowEdit[] edits)
        {
            var before = await Count("SELECT SUM(id * 1000 + COALESCE(n, 0)) FROM t");
            var conflict = await Assert.ThrowsAsync<EditConflictException>(() => session.ApplyAsync(edits, Timeout));
            Assert.Equal(before, await Count("SELECT SUM(id * 1000 + COALESCE(n, 0)) FROM t"));
            return conflict;
        }

        var good = Edit(2, "20", "UPDATE t SET n = 21 WHERE id = 2");
        var conflict = await Conflicts(good, Edit(3, "5", "UPDATE t SET n = 6 WHERE id = 3"));
        Assert.Equal((1, ConflictReason.Changed, "n"), (conflict.Index, conflict.Reason, conflict.Detail));
        Assert.Equal(ConflictReason.Gone, (await Conflicts(good, Edit(9, "5", "DELETE FROM t WHERE id = 9"))).Reason);
        Assert.Equal(ConflictReason.NotOneRow, (await Conflicts(good, Edit(3, null, "DELETE FROM t"))).Reason);

        await session.ApplyAsync([good, Edit(3, null, "DELETE FROM t WHERE id = 3"), new("INSERT INTO t VALUES (4, 40)", null, default, [])], Timeout);
        Assert.Equal(61, await Count("SELECT SUM(n) FROM t"));

        // Inside a transaction, only the edits are undone.
        await session.BeginAsync(Timeout);
        await Writes(session, "UPDATE t SET n = 1 WHERE id = 1");
        await Assert.ThrowsAsync<EditConflictException>(() => session.ApplyAsync([Edit(2, "21", "UPDATE t SET n = 0 WHERE id = 2"), good], Timeout));
        await session.ApplyAsync([Edit(2, "21", "UPDATE t SET n = 22 WHERE id = 2")], Timeout);
        Assert.Equal(61, await Count("SELECT SUM(n) FROM t"));
        await session.CommitAsync(Timeout);
        Assert.Equal(63, await Count("SELECT SUM(n) FROM t"));
    }

    /// <summary>Types of columns and a value for each one, as the result shows it.</summary>
    protected abstract (string Type, string Value)[] Editable { get; }

    [Fact]
    public async Task EditsValuesOfEveryTypeWithoutChangingThem()
    {
        var types = Editable;
        var quote = Provider.Dialect.Quote("a")[0];
        await Admin($"CREATE TABLE {quote}Odd name{quote} (k1 INT, k2 VARCHAR(20), {string.Join(", ", types.Select((type, i) => $"c{i} {type.Type}"))}, PRIMARY KEY (k1, k2))");
        await Admin($"INSERT INTO {quote}Odd name{quote} (k1, k2) VALUES (1, 'it''s'), (2, 'other')");
        await using var session = await OpenToWrite();
        var sql = $"SELECT * FROM {quote}Odd name{quote} ORDER BY k1";

        async Task<(ResultStore Store, EditableTable Table)> Read()
        {
            var run = session.Start(sql);
            var store = (await run.Store)!;
            await Ends(run, QueryOutcome.Complete);
            var (table, reason) = await EditableTable.FindAsync(sql, session.Dialect, name => session.FindSchemaAsync(name, Timeout), store.Columns, (schema, name) => session.DescribeAsync(schema, name, Timeout));
            Assert.True(table != null, reason.ToString());
            return (store, table);
        }

        static string?[] Values(ResultStore store, long at)
        {
            Assert.True(store.TryRead(at, out var row));
            var cells = row.Cells();
            var values = new string?[store.Columns.Count];
            for (var i = 0; i < values.Length; i++)
            {
                cells.Next();
                values[i] = cells.IsNull ? null : cells.Text();
            }
            return values;
        }

        string?[] expected = ["1", "it's", .. types.Select(type => type.Value)];
        var (before, table) = await Read();
        using (before)
        {
            before.TryRead(0, out var row);
            await session.ApplyAsync([table.Update(row, types.Index().ToDictionary(type => type.Index + 2, type => (string?)type.Item.Value))], Timeout);
        }
        var (filled, _) = await Read();
        using (filled)
        {
            Assert.Equal(expected, Values(filled, 0));
            Assert.Equal(["2", "other", .. types.Select(_ => (string?)null)], Values(filled, 1));
            // Each original value is compared again, and the key can change.
            filled.TryRead(0, out var row);
            await session.ApplyAsync(
                [
                    table.Update(row, types.Index().ToDictionary(type => type.Index + 2, _ => (string?)null).Append(new(0, "7")).ToDictionary()),
                    table.Insert(expected.Index().ToDictionary(value => value.Index, value => value.Item)),
                ], Timeout);
        }
        var (after, _) = await Read();
        using (after)
        {
            Assert.Equal(3, after.RowCount);
            Assert.Equal(expected, Values(after, 0));
            Assert.Equal(["7", "it's", .. types.Select(_ => (string?)null)], Values(after, 2));
            after.TryRead(0, out var full);
            after.TryRead(2, out var empty);
            await session.ApplyAsync([table.Delete(full), table.Delete(empty)], Timeout);
        }
        var (left, _) = await Read();
        using (left) Assert.Equal("2", Values(left, 0)[0]);
    }

    [Fact]
    public async Task CancelsAWriteAndUndoesIt()
    {
        await using var session = await OpenToWrite();
        foreach (var inside in (bool[])[false, true])
        {
            if (inside) await session.BeginAsync(Timeout);
            var run = session.Start(EndlessWrite, write: true);
            await Task.Delay(700, Timeout);
            run.Cancel();
            // SQLite undoes the whole transaction, and it is told.
            var undoesAll = inside && Provider.IsFile;
            await Ends(run, undoesAll ? QueryOutcome.Failed : QueryOutcome.Canceled);
            Assert.Equal(undoesAll ? TransactionState.Lost : inside ? TransactionState.Open : TransactionState.None, session.Transaction);
            if (inside) await session.RollbackAsync(Timeout);
        }
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        await StillWorks(session);
    }

    /// <summary>An INSERT in t that takes more than a minute.</summary>
    protected abstract string EndlessWrite { get; }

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
        var run = session.Start(Endless[^1], maxResultBytes: 500_000);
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

    [Theory]
    [InlineData("SELECT id, numbr FROM t", ErrorKind.MissingColumn, "numbr")]
    [InlineData("SELECT x.numbr FROM t x", ErrorKind.MissingColumn, "numbr")]
    [InlineData("SELECT * FROM tt", ErrorKind.MissingTable, "tt")]
    [InlineData("SELECT id\nFROM t\nWHERE id = * 1", ErrorKind.Syntax, "*")]
    [InlineData("SELECT *\nFRM t", ErrorKind.Syntax, null)]
    public async Task SaysWhatAnErrorIsAbout(string sql, ErrorKind kind, string? marked)
    {
        await using var session = await Open();
        var run = session.Start(sql);
        await run.Completion;
        (await run.Store)?.Dispose();
        var error = session.Explain(run.Error!)!;
        Assert.Equal(kind, error.Kind);
        Assert.NotEqual("", error.Code);
        var place = error.Find(sql, Provider.Dialect.Syntax);
        Assert.NotNull(place);
        if (marked != null) Assert.StartsWith(marked, sql[place.Value.Start..]);
    }

    [Fact]
    public async Task EstimatesTheRowsOfATable()
    {
        await using var session = await Open();
        // The catalog may still not know, but it does not fail and it is never negative.
        Assert.True(await session.EstimateRowsAsync(Schema, "t", Timeout) is null or >= 0);
        Assert.Null(await session.EstimateRowsAsync(Schema, "missing", Timeout));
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
        Assert.DoesNotContain(table.Columns, column => column.IsAuto);
        await Admin(NumberedTable);
        var numbered = await session.DescribeAsync(Schema, "numbered", Timeout);
        Assert.Equal([true, false], numbered.Columns.Select(column => column.IsAuto));
        Assert.Equal(HasComments ? "What it is" : "", numbered.Columns[1].Comment);
        Assert.Contains("x", table.Columns[1].Default);
        Assert.Equal(["c", "a"], Assert.Single(table.Keys, k => k.IsPrimary).Columns);
        Assert.Equal(["d"], Assert.Single(table.Keys, k => !k.IsPrimary).Columns);
        await StillWorks(session);
    }

    /// <summary>A table called numbered, that gives its own numbers and has a comment if they exist.</summary>
    protected abstract string NumberedTable { get; }
    protected virtual bool HasComments => true;

    /// <summary>Where the tables of the test are.</summary>
    protected abstract string Schema { get; }

    protected static async Task<QueryOutcome> WriteOne(SqlSession session, string sql) => await session.Start(sql, write: true).Completion;

    protected async Task<EditableTable?> FindTable(SqlSession session, string sql)
    {
        var (_, _, run) = await Run(session, sql);
        Assert.Null(run.Error);
        return (await EditableTable.FindAsync(sql, session.Dialect, name => session.FindSchemaAsync(name, Timeout), (await run.Store)!.Columns, (schema, name) => session.DescribeAsync(schema, name, Timeout))).Table;
    }

    [Fact]
    public async Task ReadsDoNotChangeAnythingInsideATransaction()
    {
        await using var session = await OpenToWrite();
        await session.BeginAsync(Timeout);
        Assert.Equal(QueryOutcome.Complete, await WriteOne(session, "INSERT INTO t VALUES (2, 2)"));
        const string hidden = "WITH a AS (SELECT 1) DELETE FROM t WHERE id = 1";
        if (session.Dialect.RefuseToRead(hidden) == null)
        {
            var (outcome, _, run) = await Run(session, hidden);
            Assert.True(outcome == QueryOutcome.Failed && session.NeedsWriting(run.Error!), run.Error?.Message);
        }
        // The rest of the transaction goes on, and can still write.
        Assert.Equal([["2"]], (await Run(session, "SELECT COUNT(*) FROM t")).Rows);
        Assert.Equal(QueryOutcome.Complete, await WriteOne(session, "INSERT INTO t VALUES (3, 3)"));
        await session.CommitAsync(Timeout);
        Assert.Equal(3, await Count("SELECT COUNT(*) FROM t"));
    }

    /// <summary>Where the server cannot refuse what a function does, nothing runs as a read if nobody accepted it.</summary>
    [Fact]
    public async Task DoesNotCallAReadWhatTheServerCannotRefuse()
    {
        await using var session = await OpenToWrite();
        Assert.True(session.GuardsReads);
        await session.BeginAsync(Timeout);
        Assert.Equal(session.Dialect.GuardsReadsInTransactions, session.GuardsReads);
        if (session.GuardsReads)
        {
            var refused = session.Start(HiddenChange);
            await Ends(refused, QueryOutcome.Failed);
            Assert.True(session.NeedsWriting(refused.Error!), refused.Error?.Message);
        }
        else
        {
            foreach (var sql in (string[])[HiddenChange, "SELECT 1", "SELECT n FROM t"])
            {
                Assert.Equal(RefusalReason.NotGuarded, Assert.Throws<QueryRefusedException>(() => session.Start(sql)).Refusal.Reason);
                Assert.Equal(RefusalReason.NotGuarded, Assert.Throws<QueryRefusedException>(() => session.Export(sql, null!)).Refusal.Reason);
            }
            await Ends(session.Start(HiddenChange, mayChange: true), QueryOutcome.Complete);
        }
        Assert.Equal(TransactionState.Open, session.Transaction);
        await session.RollbackAsync(Timeout);
        Assert.Equal(0, await Count("SELECT n FROM t"));
        // Without the transaction, accepting it does not let it change anything.
        await Ends(session.Start(HiddenChange, mayChange: true), QueryOutcome.Failed);
        Assert.Equal(0, await Count("SELECT n FROM t"));
    }

    [Fact]
    public async Task SaysWhichValuesTheServerKeepsInAnotherWay()
    {
        await Admin("CREATE TABLE prices (id INT PRIMARY KEY, price NUMERIC(9,2), name VARCHAR(20))");
        await using var session = await OpenToWrite();
        var table = (await FindTable(session, "SELECT * FROM prices"))!;
        var kept = await session.ApplyAsync([table.Insert(new Dictionary<int, string?> { [0] = "1", [1] = "1.50", [2] = "a" }), table.Insert(new Dictionary<int, string?> { [0] = "2", [1] = "1.239" })], Timeout);
        if (Provider.IsFile) Assert.Empty(kept);
        else Assert.Equal([new(1, "price", "1.239", "1.24")], kept);
    }
}
