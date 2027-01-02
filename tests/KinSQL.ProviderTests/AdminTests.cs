using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What the tools ask about a database.</summary>
public abstract partial class ProviderTests
{
    private async Task MakeAShop()
    {
        await Admin("CREATE TABLE clients (id INT PRIMARY KEY, name VARCHAR(40) NOT NULL)");
        await Admin("CREATE TABLE sales (id INT PRIMARY KEY, client_id INT NOT NULL, total INT, FOREIGN KEY (client_id) REFERENCES clients (id) ON DELETE CASCADE)");
        await Admin("CREATE TABLE cards (client_id INT PRIMARY KEY, code VARCHAR(20), FOREIGN KEY (client_id) REFERENCES clients (id))");
        await Admin("INSERT INTO clients VALUES (1, 'Ana'), (2, 'Bea'), (3, 'Coco')");
        await Admin("INSERT INTO sales VALUES (1, 1, 10), (2, 1, 20), (3, 2, 30), (4, 3, 5), (5, 3, 40)");
    }

    [Fact]
    public async Task ExplainsAQuery()
    {
        await MakeAShop();
        await using var session = await OpenToWrite();
        const string sql = "SELECT c.name, SUM(s.total) FROM clients c JOIN sales s ON s.client_id = c.id WHERE s.total > 5 GROUP BY c.name ORDER BY c.name;";
        var plan = await session.PlanAsync(sql, false, Timeout);
        Assert.False(plan.IsMeasured);
        Assert.NotEqual("", plan.Text);
        var nodes = plan.Roots.SelectMany(root => root.All()).ToList();
        Assert.Contains(nodes, node => node.Kind is PlanKind.Scan or PlanKind.IndexScan && node.Table.Length > 0);
        Assert.All(nodes, node => Assert.Null(node.Time));

        // A change is explained, and it is not made.
        if (Provider.Id != "mysql") Assert.NotEmpty((await session.PlanAsync("DELETE FROM sales WHERE total > 5", false, Timeout)).Text);
        await Assert.ThrowsAsync<ArgumentException>(() => session.PlanAsync("SELECT 1; DELETE FROM sales", false, Timeout));
        await Assert.ThrowsAsync<QueryRefusedException>(() => session.PlanAsync("DELETE FROM sales", true, Timeout));
        await Assert.ThrowsAnyAsync<Exception>(() => session.PlanAsync("ANALYZE DELETE FROM sales", false, Timeout));
        await Assert.ThrowsAnyAsync<Exception>(() => session.PlanAsync(HiddenChange, true, Timeout));
        Assert.Equal(5, await Count("SELECT COUNT(*) FROM sales"));

        Assert.Equal(!Provider.IsFile && !session.ServerVersion.StartsWith("MySQL 5"), session.CanMeasurePlans);
        if (session.CanMeasurePlans)
        {
            plan = await session.PlanAsync(sql, true, Timeout);
            Assert.True(plan.IsMeasured);
            Assert.True(plan.Execution >= 0, plan.Text);
            nodes = [.. plan.Roots.SelectMany(root => root.All())];
            Assert.True(nodes.Any(node => node.Rows is 4 && node.Loops is 1), plan.Text);
            Assert.Contains(nodes, node => node.EstimatedRows > 0);
        }
        await StillWorks(session);
    }

    [Fact]
    public async Task MeasuresTheDatabase()
    {
        await MakeAShop();
        await using var session = await Open();
        var found = await session.MeasureAsync(Schema, Timeout);
        Assert.Equal(["cards", "clients", "sales", "t"], found.Tables.Select(table => table.Name).Order());
        Assert.True(found.TotalBytes > 0);
        Assert.Equal(Provider.IsFile, found.FreeBytes != null);
        if (!Provider.IsFile)
        {
            Assert.True(found.DataBytes > 0);
            Assert.All(found.Tables, table => Assert.True(table.Total > 0 || table.Name == "cards", table.ToString()));
            Assert.Equal(found.Tables.Select(table => table.Total).OrderDescending(), found.Tables.Select(table => table.Total));
            Assert.True(found is { Sessions: >= 2, ActiveSessions: >= 1, CacheHits: > 0 and <= 1 }, found.ToString());
        }
        await StillWorks(session);
    }

    [Fact]
    public async Task ReadsHowTheTablesAreJoined()
    {
        await MakeAShop();
        await using var session = await Open();
        var model = await session.ReadModelAsync(Schema, Timeout);
        Assert.Equal(["cards", "clients", "sales", "t"], model.Tables.Select(table => table.Name));
        Assert.Equal([("id", true, false), ("client_id", false, true), ("total", false, false)], model.Tables[2].Columns.Select(column => (column.Name, column.IsPrimary, column.IsForeign)));
        Assert.Equal(("client_id", true, true), model.Tables[0].Columns.Select(column => (column.Name, column.IsPrimary, column.IsForeign)).First());
        var sales = Assert.Single(model.Links, link => link.Table == "sales");
        Assert.Equal((Schema, "clients", "id", "CASCADE", false), (sales.Target.Schema, sales.Target.Table, Assert.Single(sales.Target.Columns), sales.Target.OnDelete, sales.IsUnique));
        Assert.Equal(["client_id"], sales.Columns);
        Assert.True(Assert.Single(model.Links, link => link.Table == "cards").IsUnique);
        await StillWorks(session);
    }
}

public abstract partial class ServerTests
{
    /// <summary>A long query that ends with an error when another session stops it.</summary>
    protected virtual string Stoppable => Endless[0];

    private static async Task<ServerProcess> Find(SqlSession session, Func<ServerProcess, bool> which)
    {
        for (var i = 0; ; i++)
        {
            var all = await session.ListProcessesAsync(Timeout);
            if (all.FirstOrDefault(which) is { } found) return found;
            Assert.True(i < 50, string.Join('\n', all));
            await Task.Delay(100, Timeout);
        }
    }

    [Fact]
    public async Task ListsTheSessionsAndStopsThem()
    {
        await using var session = await OpenToWrite();
        await using var other = await Open();
        var own = await Find(session, process => process.IsOwn);
        Assert.Equal(session.ProcessId, own.Id);
        Assert.Equal(Server.User, own.User);
        Assert.Equal(ProcessState.Active, own.State);
        var idle = await Find(session, process => process.Id == other.ProcessId);
        Assert.Equal(ProcessState.Idle, idle.State);

        var run = other.Start(Stoppable);
        // It has just started, and the server still notes down when.
        await Find(session, process => process.Sql.Contains(Mark, StringComparison.Ordinal) && !process.IsOwn);
        await Task.Delay(500, Timeout);
        var busy = await Find(session, process => process.Sql.Contains(Mark, StringComparison.Ordinal) && !process.IsOwn);
        Assert.Equal(other.ProcessId, busy.Id);
        Assert.Equal(ProcessState.Active, busy.State);
        Assert.NotNull(busy.QueryStart);
        Assert.Contains(busy.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), session.StopStatement(busy, false));
        // What was seen is not what it runs now, or who has that number now.
        Assert.False(await session.StopAsync(idle, false, Timeout));
        Assert.False(await session.StopAsync(busy with { SessionMark = Provider.Id == "postgresql" ? "2020-01-01" : "nobody@nowhere" }, true, Timeout));
        // A connection that only reads sees it, and cannot stop it.
        await using (var reading = await Open())
        {
            Assert.Equal(busy.Id, (await Find(reading, process => process.Id == busy.Id)).Id);
            foreach (var ends in (bool[])[false, true])
            {
                var refused = await Assert.ThrowsAsync<QueryRefusedException>(() => reading.StopAsync(busy, ends, Timeout));
                Assert.Equal(RefusalReason.ReadOnlyConnection, refused.Refusal.Reason);
            }
        }
        Assert.False(run.Completion.IsCompleted);
        Assert.True(await session.StopAsync(busy, false, Timeout));
        await Ends(run, QueryOutcome.Failed);
        (await run.Store)?.Dispose();
        await StillWorks(other);
        Assert.Equal(busy.Id, other.ProcessId);

        Assert.True(await session.StopAsync(await Find(session, process => process.Id == other.ProcessId), true, Timeout));
        await Ends(other.Start("SELECT 1"), QueryOutcome.Failed);
        await StillWorks(other);
        Assert.NotEqual(busy.Id, other.ProcessId);
        Assert.False(await session.StopAsync(busy, true, Timeout));
        await StillWorks(session);
    }

    [Fact]
    public async Task SaysWhoBlocksASession()
    {
        await using var session = await Open();
        await using var first = await OpenToWrite();
        await using var second = await OpenToWrite();
        await first.BeginAsync(Timeout);
        await Write(first, "UPDATE t SET n = 5 WHERE id = 1");
        var waits = Write(second, "UPDATE t SET n = 6 WHERE id = 1");
        // The server knows who blocks it a moment before it says that it waits.
        var blocked = await Find(session, process => process.Id == second.ProcessId && process is { IsBlocked: true, WaitType.Length: > 0 });
        Assert.Equal([first.ProcessId], blocked.BlockedBy);
        Assert.Equal("Lock", blocked.WaitType);
        Assert.NotEqual("", blocked.Wait);
        Assert.Equal(ProcessState.IdleInTransaction, (await Find(session, process => process.Id == first.ProcessId)).State);
        await first.RollbackAsync(Timeout);
        await waits;
        Assert.Equal(6, await Count("SELECT n FROM t WHERE id = 1"));
    }
}
