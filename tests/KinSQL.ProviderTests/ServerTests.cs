using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What every database with a server has to do when the network or the server fails.</summary>
public abstract class ServerTests : ProviderTests
{
    protected abstract TestServer Server { get; }
    protected abstract string SessionId { get; }
    protected abstract string Kill(string id);
    protected abstract Task<bool> CanEncrypt();

    private Task<SqlSession> OpenThrough(FailingProxy proxy) =>
        Provider.OpenAsync(Settings with { Host = proxy.Address.Host, Port = proxy.Address.Port }, Timeout);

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
