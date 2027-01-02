using KinSQL.Core.Editing;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Transfer;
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

    protected override string CountedTable => "CREATE TABLE counted (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL)";
    protected override string NextNumber => "SELECT seq FROM sqlite_sequence WHERE name = 'counted'";
    protected override Task MakeLoggingTrigger() => Admin("CREATE TRIGGER logs_it AFTER INSERT ON Counted BEGIN INSERT INTO log VALUES (NEW.id); END; CREATE TRIGGER updates_it AFTER UPDATE ON counted BEGIN SELECT 'insert'; END");

    protected override Task MakeTrigger(string name, string table) => Admin($"CREATE TRIGGER {Provider.Dialect.Quote(name)} AFTER INSERT ON {Provider.Dialect.Quote(table)} BEGIN SELECT 1; END");

    [Fact]
    public async Task KnowsWhatLimitsATableBeforeWritingInIt()
    {
        await Admin("CREATE TABLE limited (id INTEGER PRIMARY KEY, n INTEGER, r REAL, a TEXT UNIQUE COLLATE NOCASE) STRICT; CREATE VIRTUAL TABLE words USING fts5(text)");
        await using (var session = await Open())
        {
            var target = await session.InspectTargetAsync(Table("limited"), Timeout);
            Assert.Equal(TargetProblem.None, target.Problem);
            Assert.Equal([TypeFamily.Integer, TypeFamily.Integer, TypeFamily.Real, TypeFamily.Text], target.Types.Select(type => type.Family));
            Assert.Equal(["a"], target.LooseColumns);
            Assert.Equal(TargetProblem.NotATable, (await session.InspectTargetAsync(Table("words"), Timeout)).Problem);
        }
        System.IO.File.SetAttributes(_file, FileAttributes.ReadOnly);
        try
        {
            await using var session = await Open();
            Assert.Equal(TargetProblem.ReadOnlyServer, (await session.InspectTargetAsync(Table("limited"), Timeout)).Problem);
        }
        finally
        {
            System.IO.File.SetAttributes(_file, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task AStrictTableTakesOnlyItsTypes()
    {
        await Admin("CREATE TABLE strict_one (n INTEGER, b BLOB) STRICT; CREATE TABLE origin (n INTEGER, b BLOB); INSERT INTO origin VALUES (1, x'00'), (1.5, x'00'), ('text', x'00'), (2, 'text')");
        await using var source = await Open();
        await using var target = await Open();
        var inspected = await target.InspectTargetAsync(Table("strict_one"), Timeout);
        var plan = new TransferPlan(source.Dialect, [new("n", "INTEGER", true, true), new("b", "BLOB", true, true)], inspected, inspected.Table.Columns, [false, false]);
        Assert.Equal(PlanProblem.None, plan.FindProblem().Problem);
        using var check = new TransferCheck(plan);
        var report = await check.RunAsync(source, "SELECT n, b FROM origin", null, target, null, Timeout);
        Assert.Equal((4L, 3L, 2L), (report.Rows, report.Wrong, report.FirstWrong));
        Assert.Equal((CsvProblem.NotAnInteger, 2L), (report.Columns[0]!.Values.Problem, report.Columns[0]!.Values.Wrong));
        // And the file agrees.
        foreach (var row in (string[])["1.5, x'00'", "'text', x'00'", "2, 'text'"]) await Assert.ThrowsAsync<SqliteException>(() => Admin($"INSERT INTO strict_one VALUES ({row})"));
    }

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

    [Fact]
    public Task AKeyFindsExactlyItsRows() => FindsExactly(
        ("INTEGER", "9223372036854775807", "9223372036854775806"), ("REAL", "0.3", "0.30000000000000004"), ("REAL", "5e-324", "1.7976931348623157e308"), ("DECIMAL(10,2)", "5", "5.25"), ("TEXT", "'5'", "'05'"), ("TEXT", "'5.0'", "'5'"),
        ("TEXT", "'ñ'", "'n' || char(771)"), ("TEXT", "'2026-03-01 10:00:00.123456'", "'2026-03-01 10:00:00.123457'"), ("TEXT", "''", "' '"), ("BLOB", "x'0027FF'", "x'0027FE'"), ("BLOB", "'abc'", "'abd'"), ("", "'it''s'", "x'61'"), ("NUMERIC", "'text'", "'TEXT'"));

    private static readonly SchemaObject P = new("main", "p", ObjectKind.Table), C = new("main", "c", ObjectKind.Table);

    [Fact]
    public async Task AKeyWithoutNameNorColumnsGoesToThePrimaryKey()
    {
        // The name of the table is written with other capitals.
        await Admin("CREATE TABLE \"P\" (b INT, a INT, x TEXT, PRIMARY KEY (a, b)); CREATE TABLE c (id INT, k1 INT, k2 INT, FOREIGN KEY (k1, k2) REFERENCES p); INSERT INTO p VALUES (1, 2, 'x'), (2, 1, 'y'); INSERT INTO c VALUES (1, 1, 2), (2, 2, NULL)");
        await using var session = await Open();
        var link = await OnlyLink(session, C);
        Assert.Equal(("P", "", 0), (link.Target.Name, link.Name, link.To.Count));
        Assert.Equal("2", await Follow(session, C, link, "id = 1"));
        Assert.Equal("HasNull k2", await Follow(session, C, link, "id = 2"));
        var referring = await OnlyReferring(session, link.Target);
        Assert.Equal("a,b > k1,k2", $"{string.Join(',', referring.From)} > {string.Join(',', referring.To)}");
        Assert.Equal("1", await Follow(session, link.Target, referring, "x = 'y'"));
        Assert.Equal("", await Follow(session, link.Target, referring, "x = 'x'"));
    }

    [Fact]
    public async Task AKeyToATableThatIsNotThereIsNotFollowed()
    {
        await Admin("PRAGMA foreign_keys = OFF; CREATE TABLE c (id INT, k INT REFERENCES p (id)); INSERT INTO c VALUES (1, 1)");
        await using var session = await Open();
        Assert.Equal("NoTarget", await Follow(session, C, await OnlyLink(session, C), "id = 1"));
    }

    [Fact]
    public async Task AKeyCanHaveTheNamesWithOtherCapitals()
    {
        await Admin("CREATE TABLE p (Id INT, K TEXT COLLATE NOCASE UNIQUE); CREATE TABLE c (id INT, fk TEXT, FOREIGN KEY (FK) REFERENCES P (k)); INSERT INTO p VALUES (1, 'a'); INSERT INTO c VALUES (1, 'A')");
        await using var session = await Open();
        Assert.Equal("1", await Follow(session, C, await OnlyLink(session, C), "id = 1"));
        Assert.Equal("1", await Follow(session, P, await OnlyReferring(session, P), "id = 1"));
    }

    /// <summary>The database itself says that the two rows are joined: with its foreign keys on, it takes them.</summary>
    [Theory]
    [InlineData("INTEGER", "TEXT", "5", "'5'", "1", "1")]
    [InlineData("INTEGER", "TEXT", "5", "'05'", "1", "1")]
    [InlineData("TEXT", "INTEGER", "'5'", "5", "1", "NotExact k")]
    [InlineData("INTEGER", "BLOB", "5", "'5'", "1", "1")]
    [InlineData("TEXT", "BLOB", "'5'", "5", "1", "NotExact k")]
    [InlineData("TEXT", "BLOB", "'a'", "'a'", "1", "1")]
    [InlineData("BLOB", "BLOB", "5", "5", "NotExact k", "NotExact k")]
    [InlineData("BLOB", "INTEGER", "5", "5", "1", "NotExact k")]
    [InlineData("TEXT COLLATE NOCASE", "TEXT", "'Ab'", "'aB'", "1", "1")]
    [InlineData("TEXT", "TEXT COLLATE NOCASE", "'Ab'", "'Ab'", "1", "1")]
    public async Task AKeyOfOtherKindComparesLikeTheColumnThatItRefersTo(string parent, string child, string parentValue, string childValue, string follows, string refers)
    {
        await Admin($"PRAGMA foreign_keys = ON; CREATE TABLE p (id INT, k {parent} UNIQUE); CREATE TABLE c (id INT, k {child} REFERENCES p (k)); INSERT INTO p VALUES (1, {parentValue}), (2, 'zz'); INSERT INTO c VALUES (1, {childValue})");
        await using var session = await Open();
        Assert.Equal(follows, await Follow(session, C, await OnlyLink(session, C), "id = 1"));
        Assert.Equal(refers, await Follow(session, P, await OnlyReferring(session, P), "id = 1"));
    }

    [Fact]
    public async Task AKeyDoesNotJoinWhatOnlyLooksTheSame()
    {
        // The child takes capitals as the same, and the table that it refers to does not.
        await Admin("PRAGMA foreign_keys = OFF; CREATE TABLE p (id INT, k TEXT UNIQUE); CREATE TABLE c (id INT, k TEXT COLLATE NOCASE REFERENCES p (k)); INSERT INTO p VALUES (1, 'Ab'); INSERT INTO c VALUES (1, 'ab'), (2, 'Ab')");
        await using var session = await Open();
        Assert.Equal("2", await Follow(session, P, await OnlyReferring(session, P), "id = 1"));
        Assert.Equal("", await Follow(session, C, await OnlyLink(session, C), "id = 1"));
    }
}
