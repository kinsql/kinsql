using System.Diagnostics;
using KinSQL.Core.Queries;
using KinSQL.Provider.MySql;
using MySqlConnector;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Needs a MySQL or MariaDB server in KINSQL_TEST_MYSQL, see <see cref="TestServer"/>.</summary>
public class MySqlSessionTests : IAsyncLifetime
{
    private static readonly TestServer? Server = TestServer.From("KINSQL_TEST_MYSQL");
    private readonly string _database = TestServer.NewDatabase();
    private MySqlConnection _admin = null!;

    private static CancellationToken Timeout => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(Server == null, "KINSQL_TEST_MYSQL is not set");
        _admin = new MySqlConnection(new MySqlConnectionStringBuilder
        {
            Server = Server!.Host,
            Port = Server.Port,
            UserID = Server.User,
            Password = Server.Password,
            Pooling = false,
            TlsCipherSuites = MySqlSession.Ciphers,
        }.ConnectionString);
        await _admin.OpenAsync(Timeout);
        await Admin($"CREATE DATABASE {_database} CHARACTER SET utf8mb4; USE {_database}; CREATE TABLE t (id INT PRIMARY KEY, n INT); INSERT INTO t VALUES (1, 0)");
    }

    public async ValueTask DisposeAsync()
    {
        if (_admin == null) return;
        await Admin($"DROP DATABASE IF EXISTS {_database}");
        await _admin.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private async Task Admin(string sql)
    {
        await using var command = new MySqlCommand(sql, _admin);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private async Task<long> Count(string sql)
    {
        await using var command = new MySqlCommand(sql, _admin);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Timeout));
    }

    private Task<MySqlSession> Open(Encryption encryption = Encryption.Preferred, TestServer? through = null)
    {
        var server = through ?? Server!;
        return MySqlSession.OpenAsync(new MySqlSettings(server.Host, server.Port, server.User, server.Password, _database, encryption), Timeout);
    }

    private static async Task<(QueryOutcome Outcome, string?[][] Rows, QueryRun Run)> Run(MySqlSession session, string sql)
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
                values[c] = cells.IsNull ? null : cells.Text(store.Columns[c].IsBinary);
            }
            rows.Add(values);
        }
        return (outcome, [.. rows], run);
    }

    private static async Task Ends(QueryRun run, QueryOutcome expected)
    {
        var outcome = await run.Completion.WaitAsync(TimeSpan.FromSeconds(25), Timeout);
        Assert.True(outcome == expected, $"Expected {expected}, but it ended as {outcome}: {run.Error}");
    }

    [Fact]
    public async Task ShowsValuesAsTheServerHasThem()
    {
        await Admin("SET SESSION sql_mode = ''");
        await Admin("""
            CREATE TABLE v (a TINYINT(1), b BIGINT UNSIGNED, c DECIMAL(65,30), d DATETIME(6), e DATE, f TIME(3), g YEAR, h BIT(9),
              i CHAR(36), j LONGTEXT, k BLOB, l DOUBLE, m JSON, n ENUM('x','ñ'), o FLOAT, p BINARY(3), q GEOMETRY, r DATETIME)
            """);
        await Admin("""
            INSERT INTO v VALUES (2, 18446744073709551615, 12345678901234567890123456789012345.123456789012345678901234567891,
              '2026-12-29 01:02:03.000450', '0000-00-00', '-838:59:58.5', 2026, b'100000001', '6ccd780c-baba-1026-9564-5b8c656024db',
              'línea 1\nlínea 2 😀', x'00ff', 0.1, '{"a": 12345678901234567890}', 'ñ', 1.5, x'010203', POINT(1,2), '2026-02-00 00:00:00'),
              (NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL)
            """);
        await using var session = await Open();
        var (outcome, rows, run) = await Run(session, "SELECT * FROM v");
        Assert.Null(run.Error);
        Assert.Equal(QueryOutcome.Complete, outcome);
        Assert.Equal(
            ["2", "18446744073709551615", "12345678901234567890123456789012345.123456789012345678901234567891",
             "2026-12-29 01:02:03.00045", "0000-00-00", "-838:59:58.5", "2026", "257", "6ccd780c-baba-1026-9564-5b8c656024db",
             "línea 1\nlínea 2 😀", "0x00FF", "0.1", """{"a": 12345678901234567890}""", "ñ", "1.5", "0x010203",
             "0x000000000101000000000000000000F03F0000000000000040", "2026-02-00 00:00:00"], rows[0]);
        Assert.All(rows[1], Assert.Null);
    }

    [Fact]
    public async Task TheServerRefusesChanges()
    {
        await Admin("CREATE FUNCTION change_it() RETURNS INT DETERMINISTIC MODIFIES SQL DATA BEGIN UPDATE t SET n = 1; RETURN 1; END");
        await using var session = await Open();
        // It starts like a query that reads, so only the server can stop it.
        var (outcome, _, run) = await Run(session, "SELECT change_it()");
        Assert.Equal(QueryOutcome.Failed, outcome);
        Assert.Equal(MySqlErrorCode.CannotExecuteInReadOnlyTransaction, Assert.IsType<MySqlException>(run.Error).ErrorCode);
        Assert.Equal(0, await Count("SELECT n FROM t"));
        Assert.Throws<QueryRefusedException>(() => session.Start("DELETE FROM t"));
        Assert.Throws<QueryRefusedException>(() => session.Start("SELECT 1; DELETE FROM t"));
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);
    }

    [Fact]
    public async Task CancelStopsTheServerAndKeepsTheConnection()
    {
        await using var session = await Open();
        const string mark = "kinsql_cancel_mark";
        foreach (var sql in new[]
        {
            $"SELECT SLEEP(60) AS {mark}",
            $"SELECT a.TABLE_NAME AS {mark}, b.COLUMN_NAME FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c",
        })
        {
            var run = session.Start(sql);
            await Task.Delay(700, Timeout);
            var clock = Stopwatch.StartNew();
            run.Cancel();
            await Ends(run, QueryOutcome.Canceled);
            Assert.InRange(clock.ElapsedMilliseconds, 0, 1500);
            Assert.Equal(0, await Count($"SELECT COUNT(*) FROM information_schema.PROCESSLIST WHERE INFO LIKE '%{mark}%' AND ID <> CONNECTION_ID()"));
            (await run.Store)?.Dispose();
        }
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);
    }

    [Fact]
    public async Task StopsWhenTheResultIsTooLarge()
    {
        await using var session = await Open();
        var run = session.Start("SELECT a.TABLE_NAME, b.COLUMN_NAME FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c", 500_000);
        using var store = await run.Store;
        await Ends(run, QueryOutcome.TooLarge);
        Assert.True(store!.RowCount > 1000);
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);
    }

    [Fact]
    public async Task ReportsErrorsAndConnectsAgainAfterLosingTheConnection()
    {
        await using var session = await Open();
        var (outcome, _, run) = await Run(session, "SELECT * FROM missing");
        Assert.Equal(QueryOutcome.Failed, outcome);
        Assert.Contains("missing", run.Error!.Message);

        var id = (await Run(session, "SELECT CONNECTION_ID()")).Rows[0][0];
        var slow = session.Start("SELECT SLEEP(30)");
        await Task.Delay(300, Timeout);
        await Admin($"KILL {id}");
        await Ends(slow, QueryOutcome.Failed);
        (await slow.Store)?.Dispose();
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);
        // The new connection is protected as well.
        var protection = (await Run(session, "SHOW SESSION VARIABLES WHERE Variable_name IN ('tx_read_only', 'transaction_read_only')")).Rows;
        Assert.NotEmpty(protection);
        Assert.All(protection, row => Assert.Equal("ON", row[1]));
    }

    [Fact]
    public async Task DoesNotSayThatItWasCanceledIfTheServerDidNotAnswer()
    {
        using var proxy = new FailingProxy(Server!);
        await using var session = await Open(through: proxy.Address);
        var run = session.Start("SELECT SLEEP(20)");
        await Task.Delay(500, Timeout);
        proxy.GoSilent();
        run.Cancel();
        await Ends(run, QueryOutcome.Unknown);
        Assert.NotNull(run.Error);
        (await run.Store)?.Dispose();
    }

    [Fact]
    public async Task ReportsACutAndWorksAfterIt()
    {
        using var proxy = new FailingProxy(Server!);
        await using var session = await Open(through: proxy.Address);
        var run = session.Start("SELECT SLEEP(20)");
        await Task.Delay(500, Timeout);
        proxy.Cut();
        await Ends(run, QueryOutcome.Failed);
        (await run.Store)?.Dispose();
        Assert.Equal("1", (await Run(session, "SELECT id FROM t")).Rows[0][0]);
    }

    [Fact]
    public async Task EncryptsWhenRequiredOrDoesNotConnect()
    {
        await using var command = new MySqlCommand("SHOW SESSION STATUS LIKE 'Ssl_cipher'", _admin);
        await using (var reader = await command.ExecuteReaderAsync(Timeout))
        {
            // The other connection is encrypted if the server can do it.
            if (!await reader.ReadAsync(Timeout) || reader.GetString(1).Length == 0)
            {
                await Assert.ThrowsAsync<MySqlException>(() => Open(Encryption.Required));
                return;
            }
        }
        await using var session = await Open(Encryption.Required);
        Assert.True(session.IsEncrypted);
        Assert.NotEqual("", session.ServerVersion);
    }
}
