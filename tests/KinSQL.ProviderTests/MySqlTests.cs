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
}
