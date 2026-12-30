using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Transfer;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What every database with a server has to do when the network or the server fails.</summary>
public abstract partial class ServerTests : ProviderTests
{
    protected abstract TestServer Server { get; }
    protected abstract string SessionId { get; }
    protected abstract string Kill(string id);
    protected abstract Task<bool> CanEncrypt();

    private Task<SqlSession> OpenThrough(FailingProxy proxy, bool write = false) =>
        Provider.OpenAsync(Settings with { CanWrite = write, Host = proxy.Address.Host, Port = proxy.Address.Port }, Timeout);

    [Fact]
    public async Task ConnectsAgainAfterLosingTheConnection()
    {
        await using var session = await Open();
        var id = (await Run(session, SessionId)).Rows[0][0]!;
        var slow = session.Start(Endless[0]);
        await Task.Delay(300, Timeout);
        await Admin(Kill(id));
        await Ends(slow, QueryOutcome.Failed);
        (await slow.Store)?.Dispose();
        await StillWorks(session);
        // The new connection is protected as well.
        Assert.Equal(QueryOutcome.Failed, (await Run(session, HiddenChange)).Outcome);
        Assert.Equal(0, await Count("SELECT n FROM t"));
    }

    private enum Told { Saved, NotSaved, Unknown }

    /// <summary>
    /// Cuts the connection at each thing that is sent to the server, before it arrives and before its answer, and checks
    /// that what the user is told is what happened.
    /// </summary>
    private async Task CutsEverywhere(Func<SqlSession, int, Task<Told>> change, int rows)
    {
        using var proxy = new FailingProxy(Server);
        var id = 1000;
        var told = new List<Told>();
        foreach (var arrives in (bool[])[false, true])
        {
            for (var request = 1; ; request++)
            {
                id += 10;
                await using var session = await OpenThrough(proxy, write: true);
                proxy.CutAt(request, arrives);
                var result = await change(session, id).WaitAsync(TimeSpan.FromSeconds(30), Timeout);
                var ended = proxy.IsWaitingToCut;
                proxy.DoNotCut();
                // The server can take a moment to notice that nobody is there.
                var found = -1L;
                for (var i = 0; i < 50 && found != 0; i++)
                {
                    var now = await Count($"SELECT COUNT(*) FROM t WHERE id BETWEEN {id} AND {id + 9} AND n > 0");
                    if (now == found && i > 3) break;
                    found = now;
                    await Task.Delay(20, Timeout);
                }
                var where = $"request {request}, {(arrives ? "arrives" : "does not arrive")}: {result}, {found} rows";
                Assert.True(result switch { Told.Saved => found == rows, Told.NotSaved => found == 0, _ => found == 0 || found == rows }, where);
                told.Add(result);
                // Nothing was left open, and the session works or says why not.
                if (session.Transaction != TransactionState.None) await session.RollbackAsync(Timeout);
                await StillWorks(session);
                Assert.Equal(found, await Count($"SELECT COUNT(*) FROM t WHERE id BETWEEN {id} AND {id + 9} AND n > 0"));
                if (ended)
                {
                    Assert.Equal(Told.Saved, result);
                    break;
                }
            }
        }
        // If not, the test does not cut where it matters.
        Assert.Contains(Told.NotSaved, told);
        Assert.Contains(Told.Unknown, told);
    }

    private static async Task<Told> Tell(Func<Task> save)
    {
        try
        {
            await save();
            return Told.Saved;
        }
        catch (OutcomeUnknownException)
        {
            return Told.Unknown;
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            return Told.NotSaved;
        }
    }

    private static async Task Write(SqlSession session, string sql)
    {
        var run = session.Start(sql, write: true);
        var outcome = await run.Completion;
        (await run.Store)?.Dispose();
        if (outcome != QueryOutcome.Complete) throw run.Error ?? new InvalidOperationException(outcome.ToString());
    }

    [Fact]
    public Task TellsTheTruthWhenAWriteIsCut() =>
        CutsEverywhere((session, id) => Tell(() => Write(session, $"INSERT INTO t VALUES ({id}, 1)")), 1);

    [Fact]
    public Task TellsTheTruthWhenATransactionIsCut() => CutsEverywhere((session, id) => Tell(async () =>
    {
        await session.BeginAsync(Timeout);
        await Write(session, $"INSERT INTO t VALUES ({id}, 1)");
        await Write(session, $"INSERT INTO t VALUES ({id + 1}, 1)");
        await session.CommitAsync(Timeout);
    }), 2);

    [Fact]
    public Task TellsTheTruthWhenAnEditIsCut() => CutsEverywhere(async (session, id) =>
    {
        await Admin($"INSERT INTO t VALUES ({id}, 0)");
        return await Tell(() => session.ApplyAsync(
            [
                new($"UPDATE t SET n = 5 WHERE id = {id}", $"SELECT id, n FROM t WHERE id = {id} FOR UPDATE", Cells($"{id}", "0"), ["id", "n"]),
                new($"INSERT INTO t VALUES ({id + 1}, 1)", null, default, []),
            ], Timeout));
    }, 2);

    [Theory]
    [InlineData(ImportPolicy.AllOrNothing)]
    [InlineData(ImportPolicy.KeepGood)]
    public Task TellsTheTruthWhenAnImportIsCut(ImportPolicy policy) => CutsEverywhere(async (session, id) =>
    {
        var script = new ScriptReader(new StringReader($"INSERT INTO t VALUES ({id}, 1); INSERT INTO t VALUES ({id + 1}, 1);"), session.Dialect.Syntax, false);
        var result = await session.ImportAsync(script, policy, new(), Timeout);
        var found = await Count($"SELECT COUNT(*) FROM t WHERE id BETWEEN {id} AND {id + 1}");
        Assert.InRange(found, result.Saved, result.Saved + result.Doubtful);
        if (policy == ImportPolicy.AllOrNothing) Assert.True(found is 0 or 2, $"{found} rows");
        else if (result.Outcome != ImportOutcome.Complete)
        {
            // What was saved is known, and the test counts all or none.
            await Admin($"DELETE FROM t WHERE id BETWEEN {id} AND {id + 1}");
            return result.Outcome == ImportOutcome.Unknown ? Told.Unknown : Told.NotSaved;
        }
        return result.Outcome switch { ImportOutcome.Complete => Told.Saved, ImportOutcome.Unknown => Told.Unknown, _ => Told.NotSaved };
    }, 2);

    [Fact]
    public async Task WhatWasGivenUpDoesNotTouchTheNextTransaction()
    {
        using var proxy = new FailingProxy(Server);
        await using var session = await OpenThrough(proxy, write: true);
        await session.BeginAsync(Timeout);
        proxy.Forget();
        var run = session.Start("INSERT INTO t VALUES (70, 1)", write: true);
        await Task.Delay(500, Timeout);
        run.Cancel();
        await Ends(run, QueryOutcome.Unknown);
        Assert.Equal(TransactionState.Lost, session.Transaction);
        await session.RollbackAsync(Timeout);

        await session.BeginAsync(Timeout);
        await Write(session, "INSERT INTO t VALUES (71, 1)");
        // Now the driver finds out that the old one is lost.
        proxy.CutForgotten();
        await Task.Delay(1000, Timeout);
        Assert.Equal(TransactionState.Open, session.Transaction);
        await session.CommitAsync(Timeout);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t WHERE id IN (70, 71)"));
    }

    [Fact]
    public async Task DoesNotGoOnInAnotherConnection()
    {
        await using var session = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        await session.BeginAsync(Timeout);
        var id = (await Run(session, SessionId)).Rows[0][0]!;
        await Write(session, "UPDATE t SET n = 7");
        await Admin(Kill(id));
        await Task.Delay(300, Timeout);
        await Assert.ThrowsAsync<TransactionLostException>(() => Write(session, "INSERT INTO t VALUES (2, 2)"));
        // Not even if it is tried again.
        Assert.Throws<TransactionLostException>(() => session.Start("INSERT INTO t VALUES (2, 2)", write: true));
        Assert.Throws<TransactionLostException>(() => session.Start("SELECT n FROM t"));
        await Assert.ThrowsAsync<TransactionLostException>(() => session.CommitAsync(Timeout));
        await session.RollbackAsync(Timeout);
        Assert.Equal(0, await Count("SELECT SUM(n) FROM t"));

        // A temporary table is lost with the connection.
        await Write(session, "CREATE TEMPORARY TABLE mine (id INT)");
        await Admin(Kill((await Run(session, SessionId)).Rows[0][0]!));
        await Task.Delay(300, Timeout);
        Assert.IsType<StateLostException>((await Run(session, "SELECT 1")).Run.Error);
        await StillWorks(session);
    }

    [Fact]
    public async Task DoesNotKnowIfItWasSavedWhenTheServerDoesNotAnswer()
    {
        using var proxy = new FailingProxy(Server);
        await using var session = await OpenThrough(proxy, write: true);
        await session.BeginAsync(Timeout);
        await Write(session, "UPDATE t SET n = 7");
        proxy.GoSilent();
        using var cancel = new CancellationTokenSource(500);
        await Assert.ThrowsAsync<TransactionLostException>(() => session.CommitAsync(cancel.Token));
        await session.RollbackAsync(Timeout);
        proxy.Cut();
        await Task.Delay(300, Timeout);
        Assert.Equal(0, await Count("SELECT n FROM t WHERE id = 1"));
    }

    [Fact]
    public async Task DoesNotSayThatItWasCanceledIfTheServerDidNotAnswer()
    {
        using var proxy = new FailingProxy(Server);
        await using var session = await OpenThrough(proxy);
        var run = session.Start(Endless[0]);
        await Task.Delay(500, Timeout);
        proxy.GoSilent();
        run.Cancel();
        await Ends(run, QueryOutcome.Unknown);
        Assert.NotNull(run.Error);
        (await run.Store)?.Dispose();
        await Admin(Kill(await RunningId()));
    }

    /// <summary>The connection that runs an endless query.</summary>
    protected abstract Task<string> RunningId();

    [Fact]
    public async Task ReportsACutAndWorksAfterIt()
    {
        using var proxy = new FailingProxy(Server);
        await using var session = await OpenThrough(proxy);
        var run = session.Start(Endless[0]);
        await Task.Delay(500, Timeout);
        proxy.Cut();
        await Ends(run, QueryOutcome.Failed);
        (await run.Store)?.Dispose();
        await StillWorks(session);
        await Admin(Kill(await RunningId()));
    }

    [Fact]
    public async Task NoticesThatTheNetworkForgotTheConnection()
    {
        using var proxy = new FailingProxy(Server);
        await using var session = await OpenThrough(proxy);
        session.CheckAfter = TimeSpan.Zero;
        await StillWorks(session);
        // Like a computer that slept. Later connections work.
        proxy.Forget();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await StillWorks(session);
        Assert.InRange(clock.Elapsed.TotalSeconds, 4, 15);
    }

    [Fact]
    public async Task ChecksWhoTheServerIs()
    {
        // The certificate of the test server, which has the name kinsql-test.
        var authority = Environment.GetEnvironmentVariable("KINSQL_TEST_CA");
        if (string.IsNullOrEmpty(authority)) Assert.Skip("There is no KINSQL_TEST_CA");
        var verified = Settings with { Encryption = Encryption.Verified, AuthorityFile = authority, ServerName = "kinsql-test" };
        await using (var session = await Provider.OpenAsync(verified, Timeout)) Assert.True(session.IsEncrypted);
        await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(verified with { ServerName = "" }, Timeout));
        await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(verified with { ServerName = "kinsql-test.example.com" }, Timeout));
        await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(verified with { AuthorityFile = "" }, Timeout));
        // The authority is the right one, but the certificate is of another server.
        await using (var session = await Provider.OpenAsync(verified with { Encryption = Encryption.Authority, ServerName = "another" }, Timeout)) Assert.True(session.IsEncrypted);
        await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(verified with { Encryption = Encryption.Authority, AuthorityFile = "" }, Timeout));
    }

    [Fact]
    public async Task SaysWhyItDoesNotConnect()
    {
        var wrong = await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(Settings with { Password = "wr0ng" }, Timeout));
        Assert.Equal(ErrorKind.WrongLogin, Said(wrong).Kind);
        Assert.DoesNotContain("wr0ng", wrong.ToString());
        var missing = await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(Settings with { Database = "kinsql_missing" }, Timeout));
        Assert.Equal(ErrorKind.MissingDatabase, Said(missing).Kind);

        ServerError Said(Exception? error)
        {
            var first = error;
            for (; error != null; error = error.InnerException)
            {
                if (Provider.Explain(error) is { } said) return said;
            }
            throw new Xunit.Sdk.XunitException("It was not the server: " + first);
        }
    }

    [Fact]
    public async Task EncryptsWhenRequiredOrDoesNotConnect()
    {
        var required = Settings with { Encryption = Encryption.Required };
        if (!await CanEncrypt())
        {
            await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(required, Timeout));
            return;
        }
        await using var session = await Provider.OpenAsync(required, Timeout);
        Assert.True(session.IsEncrypted);
        Assert.NotEqual("", session.ServerVersion);
        // Nobody signed the certificate of a test server.
        await Assert.ThrowsAnyAsync<Exception>(() => Provider.OpenAsync(Settings with { Encryption = Encryption.Verified }, Timeout));
    }
}
