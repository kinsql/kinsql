using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Provider.MySql;
using MySqlConnector;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Needs a MySQL or MariaDB server in KINSQL_TEST_MYSQL, see <see cref="TestServer"/>.</summary>
public class MySqlTests : ServerTests
{
    private static readonly TestServer? TheServer = TestServer.From("KINSQL_TEST_MYSQL");
    private readonly string _database = TestServer.NewDatabase();
    private MySqlConnection _admin = null!;

    protected override DatabaseProvider Provider { get; } = new MySqlProvider();
    protected override TestServer Server => TheServer!;
    protected override ConnectionSettings Settings => Server.Settings with { Database = _database };
    protected override string Schema => _database;
    protected override string SessionId => "SELECT CONNECTION_ID()";
    protected override string Kill(string id) => $"KILL {id}";
    protected override string HiddenChange => "SELECT change_it()";

    protected override (string Type, string Value)[] Editable { get; } =
    [
        ("BIGINT UNSIGNED", "18446744073709551615"), ("DECIMAL(65,30)", "12345678901234567890123456789012345.123456789012345678901234567891"),
        ("DATETIME(6) NULL", "2026-12-29 01:02:03.00045"), ("DATE", "2024-02-29"), ("TIME(3)", "-838:59:58.5"), ("YEAR", "2026"), ("BIT(9)", "257"),
        ("LONGTEXT", "it's\n\\ \"línea\" 😀 \\' -- /* "), ("BLOB", "0x00FF27"), ("VARBINARY(5)", "0x"), ("DOUBLE", "0.1"), ("FLOAT", "1.1"),
        ("ENUM('x','ñ')", "ñ"), ("TINYINT(1)", "2"), ("CHAR(5)", "0x41"), ("VARCHAR(20)", "NULL"), ("POINT", "0x000000000101000000000000000000F03F0000000000000040"),
    ];

    protected override string EndlessWrite =>
        "INSERT INTO t SELECT 1000 + COUNT(*), 1 FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c";

    protected override string[] Endless { get; } =
    [
        $"SELECT SLEEP(60) AS {Mark}",
        $"SELECT a.TABLE_NAME AS {Mark}, b.COLUMN_NAME FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c",
    ];

    public override async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(TheServer == null, "KINSQL_TEST_MYSQL is not set");
        _admin = new MySqlConnection(new MySqlConnectionStringBuilder
        {
            Server = Server.Host,
            Port = (uint)Server.Port,
            UserID = Server.User,
            Password = Server.Password,
            Pooling = false,
            TlsCipherSuites = MySqlSession.Ciphers,
        }.ConnectionString);
        await _admin.OpenAsync(Timeout);
        await Admin($"CREATE DATABASE {_database} CHARACTER SET utf8mb4; USE {_database}; {CreateTable}");
        await Admin("CREATE FUNCTION change_it() RETURNS INT DETERMINISTIC MODIFIES SQL DATA BEGIN UPDATE t SET n = 1; RETURN 1; END");
    }

    public override async ValueTask DisposeAsync()
    {
        if (_admin == null) return;
        await Admin($"DROP DATABASE IF EXISTS {_database}");
        await _admin.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override async Task Admin(string sql)
    {
        await using var command = new MySqlCommand(sql, _admin);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    protected override async Task<long> Count(string sql)
    {
        await using var command = new MySqlCommand(sql, _admin);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Timeout));
    }

    protected override Task<long> CountRunning(string mark) => Count(
        $"SELECT COUNT(*) FROM information_schema.PROCESSLIST WHERE DB = '{_database}' AND INFO LIKE '%{mark}%' AND ID <> CONNECTION_ID()");

    protected override async Task<string> RunningId() => (await Count(
        $"SELECT MAX(ID) FROM information_schema.PROCESSLIST WHERE DB = '{_database}' AND INFO LIKE '%{Mark}%' AND ID <> CONNECTION_ID()")).ToString();

    protected override async Task<bool> CanEncrypt()
    {
        // This connection is encrypted if the server can do it.
        await using var command = new MySqlCommand("SHOW SESSION STATUS LIKE 'Ssl_cipher'", _admin);
        await using var reader = await command.ExecuteReaderAsync(Timeout);
        return await reader.ReadAsync(Timeout) && reader.GetString(1).Length > 0;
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
    public async Task TellsWhatDoesNotFollowTheTransaction()
    {
        await Admin("CREATE TABLE old (id INT PRIMARY KEY) ENGINE = MyISAM");
        await Admin("CREATE PROCEDURE saves() BEGIN INSERT INTO t VALUES (50, 1); COMMIT; END");
        await using var session = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        Task<QueryOutcome> Write(string sql) => session.Start(sql, write: true).Completion;

        await session.BeginAsync(Timeout);
        Assert.Throws<QueryRefusedException>(() => session.Start("CREATE TABLE other (id INT)", write: true));
        Assert.Equal(QueryOutcome.Complete, await Write("INSERT INTO old VALUES (1)"));
        Assert.False(await session.RollbackAsync(Timeout));
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM old"));

        await session.BeginAsync(Timeout);
        Assert.Equal(QueryOutcome.Complete, await Write("CALL saves()"));
        Assert.Equal(TransactionState.Ended, session.Transaction);
        Assert.Throws<TransactionLostException>(() => session.Start("DELETE FROM t", write: true));
        await session.RollbackAsync(Timeout);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t WHERE id = 50"));
    }

    [Fact]
    public async Task KeepsTheModesThatKinSqlNeeds()
    {
        await using var session = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        async Task Write(string sql) => Assert.Equal(QueryOutcome.Complete, await session.Start(sql, write: true).Completion);

        await Write("SET sql_mode = 'NO_BACKSLASH_ESCAPES,NO_ENGINE_SUBSTITUTION'");
        Assert.DoesNotContain("BACKSLASH", (await Run(session, "SELECT @@sql_mode")).Rows[0][0]);
        await Write("USE information_schema");
        Assert.Equal("information_schema", session.DefaultSchema);
        await Write($"USE {_database}");
        await Admin("CREATE TABLE small (id INT PRIMARY KEY, name VARCHAR(3))");
        // The mode of the session would cut it.
        await Assert.ThrowsAsync<MySqlException>(() => session.ApplyAsync([new("INSERT INTO small VALUES (1, 'long')", null, default, [])], Timeout));
        Assert.Equal("NO_ENGINE_SUBSTITUTION", (await Run(session, "SELECT @@sql_mode")).Rows[0][0]!.Trim(','));
        Assert.Equal(0, await Count("SELECT COUNT(*) FROM small"));
    }

    [Fact]
    public async Task ADeadlockLosesTheTransaction()
    {
        await Admin("INSERT INTO t VALUES (2, 0)");
        await using var one = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        await using var two = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        await one.BeginAsync(Timeout);
        await two.BeginAsync(Timeout);
        await one.Start("UPDATE t SET n = 1 WHERE id = 1", write: true).Completion;
        await two.Start("UPDATE t SET n = 2 WHERE id = 2", write: true).Completion;
        var first = one.Start("UPDATE t SET n = 1 WHERE id = 2", write: true);
        await Task.Delay(300, Timeout);
        var second = two.Start("UPDATE t SET n = 2 WHERE id = 1", write: true);
        var outcomes = await Task.WhenAll(first.Completion, second.Completion);
        var (loser, winner) = outcomes[0] == QueryOutcome.Failed ? (one, two) : (two, one);
        Assert.Contains(QueryOutcome.Failed, outcomes);
        Assert.Equal(TransactionState.Lost, loser.Transaction);
        await Assert.ThrowsAsync<TransactionLostException>(() => loser.CommitAsync(Timeout));
        await winner.CommitAsync(Timeout);
        Assert.Equal(winner == one ? 2 : 4, await Count("SELECT SUM(n) FROM t"));
    }
}
