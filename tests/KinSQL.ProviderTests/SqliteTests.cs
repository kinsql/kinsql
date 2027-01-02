using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Provider.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.ProviderTests;

public class SqliteTests : ProviderTests
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), TestServer.NewDatabase() + ".db");
    private SqliteConnection _admin = null!;

    protected override DatabaseProvider Provider { get; } = new SqliteProvider();
    protected override ConnectionSettings Settings => new() { Database = _file };
    protected override string NumberedTable => "CREATE TABLE numbered (id INTEGER PRIMARY KEY, name TEXT)";
    protected override bool HasComments => false;
    protected override string Schema => "main";
    protected override string HiddenChange => "WITH a AS (SELECT 1) UPDATE t SET n = 1";

    protected override (string Type, string Value)[] Editable { get; } =
    [
        ("INTEGER", "-9223372036854775808"), ("REAL", "0.1"), ("REAL", "1E+300"), ("REAL", "2.0"), ("NUMERIC", "5"), ("TEXT", "it's\n\\ \"línea\" 😀 -- "),
        ("TEXT", "a\0b"), ("TEXT", "007"), ("BLOB", "0x00FF27"), ("BLOB", "0x"), ("BLOB", "text"), ("", "5"), ("", "some"), ("INTEGER", "not a number"),
    ];

    protected override string EndlessWrite => "INSERT INTO t " + Endless[0].Replace("SELECT COUNT(*)", "SELECT x + 1000, 1") + " WHERE x < 0 OR x > 1e12";

    protected override string[] Endless { get; } =
    [
        "WITH RECURSIVE a(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM a) SELECT COUNT(*) FROM a",
        "WITH RECURSIVE a(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM a) SELECT x, 'some text' FROM a",
    ];

    public override async ValueTask InitializeAsync()
    {
        _admin = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _file, Pooling = false }.ConnectionString);
        await _admin.OpenAsync(Timeout);
        await Admin("PRAGMA journal_mode = WAL");
        await Admin(CreateTable);
    }

    public override async ValueTask DisposeAsync()
    {
        await _admin.DisposeAsync();
        DeleteFiles();
        foreach (var end in new[] { "", "-wal", "-shm" }) File.Delete(_file + end);
        GC.SuppressFinalize(this);
    }

    protected override async Task Admin(string sql)
    {
        await using var command = new SqliteCommand(sql, _admin);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    protected override async Task<long> Count(string sql)
    {
        await using var command = new SqliteCommand(sql, _admin);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Timeout));
    }

    // There is no server: when the query ends, nothing is running.
    protected override Task<long> CountRunning(string mark) => Task.FromResult(0L);

    [Fact]
    public async Task ShowsValuesAsTheFileHasThem()
    {
        await Admin("CREATE TABLE v (a INTEGER, b, c TEXT)");
        await Admin("INSERT INTO v VALUES (-9223372036854775808, 0.1, 'línea 1' || char(10) || 'línea 2 😀'), ('text', x'00ff', NULL), (1.0, 9007199254740993, ''), (9e999, 1e300, 'a' || char(0) || 'b')");
        await using var session = await Open();
        var (_, rows, run) = await Run(session, "SELECT * FROM v");
        Assert.Null(run.Error);
        Assert.Equal(["-9223372036854775808", "0.1", "línea 1\nlínea 2 😀"], rows[0]);
        Assert.Equal(["text", "0x00FF", null], rows[1]);
        Assert.Equal(["1", "9007199254740993", ""], rows[2]);
        Assert.Equal(["Infinity", "1E+300", "a\0b"], rows[3]);
    }

    [Fact]
    public async Task RefusesToWriteAndToOpenWhatIsNotADatabase()
    {
        await using var session = await Open();
        Assert.Throws<QueryRefusedException>(() => session.Start("PRAGMA query_only = 0"));
        Assert.Throws<QueryRefusedException>(() => session.Start("PRAGMA main.journal_mode(delete)"));
        Assert.Throws<QueryRefusedException>(() => session.Start("ATTACH 'other.db' AS o"));
        Assert.Equal("id", (await Run(session, "PRAGMA table_info(t)")).Rows[0][1]);
        Assert.Equal("wal", (await Run(session, "PRAGMA journal_mode")).Rows[0][0]);

        await Assert.ThrowsAsync<FileNotFoundException>(() => Provider.OpenAsync(new() { Database = _file + "x" }, Timeout));
        Assert.False(File.Exists(_file + "x"));
        await File.WriteAllTextAsync(_file + "x", new string('x', 5000), Timeout);
        try { await Assert.ThrowsAsync<SqliteException>(() => Provider.OpenAsync(new() { Database = _file + "x" }, Timeout)); }
        finally { File.Delete(_file + "x"); }
    }

    [Fact]
    public async Task DoesNotEditTheTableThatATemporaryOneHides()
    {
        await using var session = await OpenToWrite();
        Assert.NotNull(await FindTable(session, "SELECT * FROM t"));
        await WriteOne(session, "CREATE TEMP TABLE T AS SELECT * FROM t");
        Assert.Null(await FindTable(session, "SELECT * FROM t"));
        Assert.NotNull(await FindTable(session, "SELECT * FROM main.t"));
    }

    protected override Task MakeTrigger(string name, string table) => Admin($"CREATE TRIGGER {Provider.Dialect.Quote(name)} AFTER INSERT ON {Provider.Dialect.Quote(table)} BEGIN SELECT 1; END");

    [Fact]
    public async Task ShowsTheTriggerOfAView()
    {
        await Admin("CREATE VIEW seen AS SELECT id FROM t; CREATE TRIGGER seen_change INSTEAD OF INSERT ON Seen BEGIN UPDATE t SET n = 1; UPDATE t SET n = 2; END");
        await using var session = await Open();
        Assert.Equal([StoredKind.Trigger], session.StoredKinds);
        var found = Assert.Single((await session.SearchAsync("seen_ch", 0, 50, Timeout)).Items);
        Assert.Equal(ObjectKind.View, found.Owner.Kind);
        var details = await session.InspectStoredAsync(found.Stored!, Timeout);
        Assert.Equal(ObjectKind.View, details?.Table?.Kind);
        Assert.EndsWith("UPDATE t SET n = 2; END", details?.Sql);
    }

    [Fact]
    public async Task FindsTheRestWhenAViewIsBroken()
    {
        await Admin("CREATE TABLE gone (lost INT); CREATE VIEW \"broken 'view'\" AS SELECT lost FROM gone; DROP TABLE gone; CREATE TABLE broken_arm (broken_bone INT)");
        await using var session = await Open();
        Assert.Equal(["broken_arm", "broken 'view'", "broken_bone"], (await session.SearchAsync("broken", 0, 50, Timeout)).Items.Select(item => item.Name));
    }

    [Fact]
    public async Task KeepsATextThatLooksLikeANumber()
    {
        await Admin("CREATE TABLE free (id INTEGER PRIMARY KEY, a)");
        await using var session = await OpenToWrite();
        var table = (await FindTable(session, "SELECT * FROM free"))!;
        string[] values = ["007", "12345678901234567890", "1.50", "5", "1.5", "-2.0"];
        Assert.Empty(await session.ApplyAsync([.. values.Select((value, i) => table.Insert(new Dictionary<int, string?> { [0] = $"{i}", [1] = value }))], Timeout));
        Assert.Equal([["text"], ["text"], ["text"], ["integer"], ["real"], ["real"]], (await Run(session, "SELECT typeof(a) FROM free ORDER BY id")).Rows);
        Assert.Equal(values, (await Run(session, "SELECT a FROM free ORDER BY id")).Rows.Select(row => row[0]));
    }

    protected override string ManyRows(long count) =>
        $"WITH RECURSIVE a(k) AS (SELECT 1 UNION ALL SELECT k + 1 FROM a WHERE k < {count}) SELECT k, printf('%0992d', k) AS a FROM a";
}
