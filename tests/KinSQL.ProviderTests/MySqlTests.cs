using KinSQL.Core.Editing;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Structure;
using KinSQL.Core.Transfer;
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
    protected override string NumberedTable => "CREATE TABLE numbered (id INT AUTO_INCREMENT PRIMARY KEY, name TEXT COMMENT 'What it is')";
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
        // MySQL 5.7 has another answer if it is ordering the rows.
        $"SELECT s.n AS {Mark} FROM (SELECT 1 AS n UNION ALL SELECT 2 UNION ALL SELECT 3) s ORDER BY BENCHMARK(200000000, MD5(s.n))",
        $"SELECT a.TABLE_NAME AS {Mark}, b.COLUMN_NAME FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c",
    ];

    // SLEEP ends as if nothing had happened.
    protected override string Stoppable => $"SELECT COUNT(*) AS {Mark} FROM information_schema.COLUMNS a, information_schema.COLUMNS b, information_schema.COLUMNS c";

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
        DeleteFiles();
        GC.SuppressFinalize(this);
    }

    protected override Task Forget(string role, bool isPerson) => Admin($"DROP {(isPerson ? "USER" : "ROLE")} IF EXISTS {role}");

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

    protected override string CountedTable => "CREATE TABLE counted (id INT AUTO_INCREMENT PRIMARY KEY, name VARCHAR(100) NOT NULL)";
    protected override string NextNumber => $"SELECT AUTO_INCREMENT FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{_database}' AND TABLE_NAME = 'counted'";
    protected override Task MakeLoggingTrigger() => Admin("CREATE TRIGGER logs_it AFTER INSERT ON counted FOR EACH ROW INSERT INTO log VALUES (NEW.id); CREATE TRIGGER updates_it BEFORE UPDATE ON counted FOR EACH ROW SET NEW.name = 'x'");

    protected override Task MakeTrigger(string name, string table) => Admin($"CREATE TRIGGER {Provider.Dialect.Quote(name)} BEFORE INSERT ON {Provider.Dialect.Quote(table)} FOR EACH ROW SET NEW.n = 1");

    private static Dictionary<StoredFactKind, string?> FactsOf(StoredDetails? details) => details!.Facts.ToDictionary(fact => fact.Kind, fact => fact.Value);

    [Fact]
    public async Task KnowsWhatLimitsATableBeforeWritingInIt()
    {
        var user = $"kinsql_{Guid.NewGuid():N}"[..20];
        await Admin("CREATE TABLE limited (id INT PRIMARY KEY, a VARCHAR(20) CHARACTER SET latin1, b VARCHAR(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin, c VARBINARY(20), e ENUM('x','it''s'), d DATE)");
        await Admin($"CREATE USER {user}@'%' IDENTIFIED BY 'kinsql-test'; GRANT SELECT ON {_database}.* TO {user}@'%'");
        try
        {
            await using (var session = await Open())
            {
                var target = await session.InspectTargetAsync(Table("limited"), Timeout);
                Assert.Equal(TargetProblem.None, target.Problem);
                Assert.Equal(["", "windows-1252", "", "", "", ""], target.Types.Select((type, i) => i == 4 ? "" : type.Encoding));
                Assert.Equal(["x", "it's"], target.Types[4].Choices);
                Assert.Superset(new HashSet<string> { "a", "b" }, target.LooseColumns.ToHashSet());
                Assert.DoesNotContain("c", target.LooseColumns);
                Assert.Empty(target.ClosedColumns);
                Assert.Contains($"{Server.User}@", target.Place.Account);
            }
            await using (var session = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout))
                Assert.Equal(TargetProblem.NoPermission, (await session.InspectTargetAsync(Table("limited"), Timeout)).Problem);
            await Admin($"GRANT INSERT (id, b) ON {_database}.limited TO {user}@'%'");
            await using (var session = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout))
            {
                var target = await session.InspectTargetAsync(Table("limited"), Timeout);
                Assert.Equal(TargetProblem.None, target.Problem);
                Assert.Equal(["a", "c", "d", "e"], target.ClosedColumns.Order());
            }
        }
        finally
        {
            await Admin($"DROP USER {user}@'%'");
        }
    }

    [Fact]
    public async Task ARepeatedKeyIsTheOneThatTheTableTakesAsEqual()
    {
        await Admin("CREATE TABLE named (name VARCHAR(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci PRIMARY KEY); INSERT INTO named VALUES ('ANA')");
        await Admin("CREATE TABLE origin (name VARCHAR(20) CHARACTER SET utf8mb4); INSERT INTO origin VALUES ('ana'), ('bea'), ('Bea')");
        await using var source = await Open();
        await using var target = await Open();
        var inspected = await target.InspectTargetAsync(Table("named"), Timeout);
        var columns = new[] { TransferColumn.Of(inspected.Table.Columns[0]) };
        using var check = new TransferCheck(new(source.Dialect, columns, inspected, inspected.Table.Columns, [false]));
        var key = Assert.Single((await check.RunAsync(source, "SELECT name FROM origin", null, target, null, Timeout)).Keys);
        // The server finds its own. Among the rows that arrive, only the ones that are the same text are sure.
        Assert.Equal((1L, 0L), (key.Existing, key.Repeated));
        Assert.Contains("name", inspected.LooseColumns);
    }

    [Fact]
    public async Task ShowsRoutinesAndEvents()
    {
        const string body = "BEGIN\n  -- it's 100%\n  IF a > 1 THEN SET b = 2; END IF;\nEND";
        await Admin($"CREATE PROCEDURE `do it` (IN a INT, INOUT b DECIMAL(10,2)) SQL SECURITY INVOKER COMMENT 'It''s ñ' {body}");
        await Admin("CREATE FUNCTION `do it` (x INT, y VARCHAR(20)) RETURNS VARCHAR(30) DETERMINISTIC RETURN CONCAT(x, y)");
        await Admin("CREATE EVENT `every night` ON SCHEDULE EVERY 1 DAY STARTS '2037-01-01 03:00:00' DISABLE COMMENT 'Cleans' DO DELETE FROM t WHERE id < 0");
        await using var session = await Open();
        // The same name is a function and a procedure.
        var function = Assert.Single(await session.ListStoredAsync(_database, StoredKind.Function, Timeout), item => item.Name != "change_it");
        var procedure = Assert.Single(await session.ListStoredAsync(_database, StoredKind.Procedure, Timeout));
        Assert.Equal((new(_database, "do it", StoredKind.Function), new(_database, "do it", StoredKind.Procedure)), (function, procedure));
        var seen = await session.InspectStoredAsync(procedure, Timeout);
        Assert.EndsWith(body, seen?.Sql);
        var facts = FactsOf(seen);
        Assert.Equal(("IN a int, INOUT b decimal(10,2)", "INVOKER", "It's ñ", "NOT DETERMINISTIC"),
            (facts[StoredFactKind.Arguments]!.Replace("int(11)", "int"), facts[StoredFactKind.Security], facts[StoredFactKind.Comment], facts[StoredFactKind.Behavior]));
        Assert.False(facts.ContainsKey(StoredFactKind.Returns));
        facts = FactsOf(await session.InspectStoredAsync(function, Timeout));
        Assert.Equal(("varchar(30)", "DETERMINISTIC"), (facts[StoredFactKind.Returns], facts[StoredFactKind.Behavior]));

        var night = Assert.Single(await session.ListStoredAsync(_database, StoredKind.Event, Timeout));
        facts = FactsOf(await session.InspectStoredAsync(night, Timeout));
        Assert.Equal(("DISABLED", "EVERY 1 DAY", "", "Cleans"), (facts[StoredFactKind.State], facts[StoredFactKind.Schedule], facts[StoredFactKind.LastRun], facts[StoredFactKind.Comment]));
        Assert.Contains(facts[StoredFactKind.Scheduler], new[] { "ON", "OFF", "DISABLED" });

        Assert.Equal([FoundKind.Function, FoundKind.Procedure], (await session.SearchAsync("DO IT", 0, 1000, Timeout)).Items.Where(item => item.Owner.Schema == _database).Select(item => item.Kind));
        Assert.Equal(night, (await session.SearchAsync("y night", 0, 1000, Timeout)).Items.Single(item => item.Owner.Schema == _database).Stored);
        await Remake(session, procedure, "DROP PROCEDURE `do it`");
        await Remake(session, function, "DROP FUNCTION `do it`");
        await Remake(session, night, "DROP EVENT `every night`");
    }

    [Fact]
    public async Task ASequenceIsNotATable()
    {
        await using var session = await Open();
        if (!session.StoredKinds.Contains(StoredKind.Sequence))
        {
            // MySQL has none, and it is not the same as an empty list.
            Assert.DoesNotContain("MariaDB", session.ServerVersion);
            await Assert.ThrowsAsync<NotSupportedException>(() => session.ListStoredAsync(_database, StoredKind.Sequence, Timeout));
            return;
        }
        await Admin("CREATE SEQUENCE `bill's %` START WITH 10 INCREMENT BY 5 MAXVALUE 1000 CACHE 20 CYCLE; CREATE TABLE minimum_value (cache_size INT, t_value INT)");
        var sequence = Assert.Single(await session.ListStoredAsync(_database, StoredKind.Sequence, Timeout));
        Assert.Equal(["minimum_value", "t"], (await session.ListObjectsAsync(_database, Timeout)).Select(item => item.Name));
        Assert.Equal(["minimum_value", "t"], (await session.MeasureAsync(_database, Timeout)).Tables.Select(table => table.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["minimum_value", "t"], (await session.ReadModelAsync(_database, Timeout)).Tables.Select(table => table.Name).Order(StringComparer.Ordinal));
        Assert.Equal(sequence, (await session.SearchAsync("BILL'S %", 0, 50, Timeout)).Items.Single(item => item.Owner.Schema == _database).Stored);
        // The columns of a sequence are not of a table, and the ones of a table with the same names are.
        foreach (var text in new[] { "cache_s", "_value", "minimum_value" })
            Assert.All((await session.SearchAsync(text, 0, 1000, Timeout)).Items.Where(item => item.Owner.Schema == _database), item => Assert.Equal("minimum_value", item.Owner.Name));
        var facts = FactsOf(await session.InspectStoredAsync(sequence, Timeout));
        Assert.Equal(("10", "5", "1000", "20", "YES"), (facts[StoredFactKind.NextValue], facts[StoredFactKind.Increment], facts[StoredFactKind.Maximum], facts[StoredFactKind.Cache], facts[StoredFactKind.Cycle]));
        // To look at it takes no number.
        Assert.Equal(10, await Count("SELECT NEXTVAL(`bill's %`)"));
        Assert.Equal("110", FactsOf(await session.InspectStoredAsync(sequence, Timeout))[StoredFactKind.NextValue]);
        await Remake(session, sequence, "DROP SEQUENCE `bill's %`");
    }

    /// <summary>The names of routines are compared apart from the ones of columns, and nobody has to notice.</summary>
    [Fact]
    public async Task FindsARoutineWithTheSameTextAsAColumn()
    {
        string[] names = ["Año_1", "ANO 1", "straße", "çé%", "a\\b", "[x]^{y}~", "日本語", "zz_año_1", "Ωmega", "it's"];
        foreach (var name in names) await Admin($"CREATE PROCEDURE {Provider.Dialect.Quote(name)} () SELECT 1");
        await Admin($"CREATE TABLE named ({string.Join(", ", names.Select(name => $"{Provider.Dialect.Quote(name)} INT"))})");
        await using var session = await Open();
        foreach (var text in names.Concat(["ano", "AÑO_1", "1", "_", "%", "STRAS", "CE", "\\", "ωM", "本", "O_", "^{Y", "@"]))
        {
            // The server can have many other databases.
            var all = (await session.SearchAsync(text, 0, 1_000_000, Timeout)).Items;
            var found = all.Where(item => item.Owner.Schema == _database).ToList();
            Assert.Equal(found.Where(item => item.Kind == FoundKind.Column && item.Owner.Name == "named").Select(item => item.Name), found.Where(item => item.Kind == FoundKind.Procedure).Select(item => item.Name));
        }

        // By pages they are the same ones, each one once. A text that only this test has, because others make databases at the same time.
        var mark = $"x{Guid.NewGuid():N}"[..11];
        await Admin($"CREATE TABLE {mark}_t ({mark} INT, b_{mark} INT, {mark}_c INT, INDEX {mark}_i (b_{mark}))");
        foreach (var name in new[] { mark, $"a_{mark}", $"{mark}_z", $"{mark}_b" }) await Admin($"CREATE PROCEDURE `{name}` () SELECT 1; CREATE FUNCTION `{name}` () RETURNS INT DETERMINISTIC RETURN 1");
        session.ForgetSearch();
        var pages = new List<FoundObject>();
        for (var more = true; more;)
        {
            var page = await session.SearchAsync(mark, pages.Count, 2, Timeout);
            pages.AddRange(page.Items);
            more = page.HasMore;
        }
        Assert.Equal(
        [
            (FoundKind.Column, mark), (FoundKind.Function, mark), (FoundKind.Procedure, mark),
            (FoundKind.Table, $"{mark}_t"), (FoundKind.Column, $"{mark}_c"), (FoundKind.Index, $"{mark}_i"), (FoundKind.Function, $"{mark}_b"), (FoundKind.Function, $"{mark}_z"), (FoundKind.Procedure, $"{mark}_b"), (FoundKind.Procedure, $"{mark}_z"),
            (FoundKind.Column, $"b_{mark}"), (FoundKind.Function, $"a_{mark}"), (FoundKind.Procedure, $"a_{mark}"),
        ], pages.Select(item => (item.Kind, item.Name)));
    }

    [Fact]
    public async Task FindsANewRoutineAfterAChange()
    {
        await using var session = await Open();
        Assert.Empty((await session.SearchAsync("brand_new", 0, 50, Timeout)).Items);
        await Admin("CREATE PROCEDURE brand_new () SELECT 1");
        session.ForgetSearch();
        Assert.Single((await session.SearchAsync("brand_new", 0, 50, Timeout)).Items);
    }

    [Fact]
    public async Task SaysWhenTheAccountCannotSeeADefinition()
    {
        var user = $"kinsql_{Guid.NewGuid():N}"[..20];
        await Admin($"CREATE FUNCTION hidden_sum (a INT) RETURNS INT DETERMINISTIC RETURN a + 1; CREATE PROCEDURE hidden_work (a INT) SELECT a; CREATE PROCEDURE not_mine () SELECT 1");
        await MakeTrigger("hidden_trigger", "t");
        await Admin($"CREATE EVENT hidden_event ON SCHEDULE EVERY 1 DAY DISABLE DO DELETE FROM t; CREATE USER {user}@'%' IDENTIFIED BY 'kinsql-test'");
        await Admin($"GRANT SELECT ON {_database}.t TO {user}@'%'; GRANT EXECUTE ON FUNCTION {_database}.hidden_sum TO {user}@'%'; GRANT EXECUTE ON PROCEDURE {_database}.hidden_work TO {user}@'%'");
        try
        {
            StoredObject trigger = new(_database, "hidden_trigger", StoredKind.Trigger, Table: "t"), night = new(_database, "hidden_event", StoredKind.Event);
            await using (var session = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout))
            {
                Assert.True(session.HidesForbidden);
                foreach (var kind in new[] { StoredKind.Function, StoredKind.Procedure })
                {
                    // It is there, it can be run, and its text is not said.
                    var details = await session.InspectStoredAsync(Assert.Single(await session.ListStoredAsync(_database, kind, Timeout)), Timeout);
                    Assert.NotNull(details);
                    Assert.Null(details.Sql);
                    Assert.Contains("a int", FactsOf(details)[StoredFactKind.Arguments]);
                }
                Assert.Equal(["hidden_sum", "hidden_work"], (await session.SearchAsync("hidden", 0, 50, Timeout)).Items.Select(item => item.Name));
                // The server does not say that these exist.
                foreach (var kind in new[] { StoredKind.Trigger, StoredKind.Event }) Assert.Empty(await session.ListStoredAsync(_database, kind, Timeout));
                Assert.Null(await session.InspectStoredAsync(trigger, Timeout));
                Assert.Null(await session.InspectStoredAsync(night, Timeout));
                await StillWorks(session);
            }
            await Admin($"GRANT TRIGGER, EVENT ON {_database}.* TO {user}@'%'");
            await using var later = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout);
            Assert.NotNull((await later.InspectStoredAsync(trigger, Timeout))?.Sql);
            Assert.NotNull((await later.InspectStoredAsync(night, Timeout))?.Sql);
            if (!later.StoredKinds.Contains(StoredKind.Sequence)) return;
            // Its definition can be seen without the permission to read its numbers.
            await Admin($"CREATE SEQUENCE hidden_numbers; GRANT INSERT ON {_database}.hidden_numbers TO {user}@'%'");
            await using var last = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout);
            var sequence = await last.InspectStoredAsync(Assert.Single(await last.ListStoredAsync(_database, StoredKind.Sequence, Timeout)), Timeout);
            Assert.NotNull(sequence?.Sql);
            Assert.Null(FactsOf(sequence)[StoredFactKind.NextValue]);
        }
        finally
        {
            await Admin($"DROP USER {user}@'%'");
        }
    }

    [Fact]
    public async Task FindsTheSameNameInEachDatabase()
    {
        var other = TestServer.NewDatabase();
        await Admin($"CREATE TABLE orders_here (total_here INT); CREATE DATABASE {other}; CREATE VIEW {other}.orders_here AS SELECT 1 AS total_here");
        try
        {
            await using var session = await Open();
            SchemaObject[] owners = [new(_database, "orders_here", ObjectKind.Table), new(other, "orders_here", ObjectKind.View)];
            foreach (var text in (string[])["orders_here", "total_here"])
            {
                var found = (await session.SearchAsync(text, 0, 1000, Timeout)).Items.Where(item => item.Owner.Schema == _database || item.Owner.Schema == other).ToList();
                Assert.Equal(owners.OrderBy(owner => owner.Schema, StringComparer.Ordinal), found.Select(item => item.Owner).OrderBy(owner => owner.Schema, StringComparer.Ordinal));
            }
            // The ones of the system are not looked at.
            Assert.DoesNotContain((await session.SearchAsync("TABLE_NAME", 0, 1000, Timeout)).Items, item => item.Owner.Schema is "information_schema" or "mysql" or "sys");
        }
        finally
        {
            await Admin($"DROP DATABASE {other}");
        }
    }

    [Fact]
    public async Task FindsOnlyWhatTheAccountCanSee()
    {
        var user = $"kinsql_{Guid.NewGuid():N}"[..20];
        await Admin($"CREATE TABLE seen_one (seen_id INT PRIMARY KEY, seen_a INT, seen_b INT, INDEX seen_index (seen_a)); CREATE TABLE seen_two (seen_c INT); CREATE USER {user}@'%' IDENTIFIED BY 'kinsql-test'; GRANT SELECT (seen_a) ON {_database}.seen_one TO {user}@'%'");
        try
        {
            await using var session = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout);
            var found = (await session.SearchAsync("seen", 0, 50, Timeout)).Items;
            Assert.Contains(found, item => item is { Kind: FoundKind.Table, Name: "seen_one" });
            Assert.Contains(found, item => item is { Kind: FoundKind.Column, Name: "seen_a" });
            Assert.DoesNotContain(found, item => item.Name is "seen_two" or "seen_b" or "seen_c");
            // With an account that reads everything there is nothing missing in MariaDB. MySQL says by itself what it shows.
            await Admin($"CREATE TABLE seen_three (seen_d INT PRIMARY KEY, seen_e INT, CONSTRAINT seen_link FOREIGN KEY (seen_e) REFERENCES seen_one (seen_id)); GRANT SELECT ON {_database}.* TO {user}@'%'");
            await using var later = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout);
            found = (await later.SearchAsync("seen_", 0, 50, Timeout)).Items;
            Assert.Contains(found, item => item is { Kind: FoundKind.Index, Name: "seen_index" });
            if (session.ServerVersion.StartsWith("MariaDB")) Assert.Contains(found, item => item is { Kind: FoundKind.ForeignKey, Name: "seen_link" });
        }
        finally
        {
            await Admin($"DROP USER {user}@'%'");
        }
    }

    [Fact]
    public async Task FindsTheRestWhenAViewIsBroken()
    {
        await Admin("CREATE TABLE gone (lost INT); CREATE VIEW broken_view AS SELECT lost FROM gone; DROP TABLE gone; CREATE TABLE broken_arm (broken_bone INT)");
        await using var session = await Open();
        Assert.Equal(["broken_arm", "broken_bone", "broken_view"], (await session.SearchAsync("broken", 0, 1000, Timeout)).Items.Where(item => item.Owner.Schema == _database).Select(item => item.Name).Order(StringComparer.Ordinal));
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

    [Fact]
    public async Task RunsAFileOfMySqlDump()
    {
        const string dump = """
            -- MySQL dump 10.13
            /*!40101 SET @OLD_CHARACTER_SET_CLIENT=@@CHARACTER_SET_CLIENT */;
            /*!40101 SET NAMES utf8 */;
            /*!40014 SET @OLD_FOREIGN_KEY_CHECKS=@@FOREIGN_KEY_CHECKS, FOREIGN_KEY_CHECKS=0 */;
            /*!40101 SET @OLD_SQL_MODE=@@SQL_MODE, SQL_MODE='NO_AUTO_VALUE_ON_ZERO' */;
            SET AUTOCOMMIT = 0;
            DROP TABLE IF EXISTS `dumped`;
            CREATE TABLE `dumped` (`id` int NOT NULL AUTO_INCREMENT, `name` varchar(50), PRIMARY KEY (`id`)) ENGINE=InnoDB;
            LOCK TABLES `dumped` WRITE;
            /*!40000 ALTER TABLE `dumped` DISABLE KEYS */;
            INSERT INTO `dumped` VALUES (0,'zero'),(2,'it\'s; ñ');
            /*!40000 ALTER TABLE `dumped` ENABLE KEYS */;
            UNLOCK TABLES;
            DELIMITER ;;
            CREATE PROCEDURE two() BEGIN SELECT 1; SELECT 2; END ;;
            DELIMITER ;
            /*!40101 SET SQL_MODE=@OLD_SQL_MODE */;
            COMMIT;
            """;
        await using var session = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        ScriptReader Script() => new(new StringReader(dump), session.Dialect.Syntax, false);
        var summary = ScriptSummary.Read(Script(), session.Dialect, Timeout);
        Assert.True(summary is { Statements: 12, Committing: > 0 }, summary.ToString());
        Assert.Equal(ImportOutcome.Failed, (await session.ImportAsync(Script(), ImportPolicy.AllOrNothing, new(), Timeout)).Outcome);
        var result = await session.ImportAsync(Script(), ImportPolicy.KeepGood, new(), Timeout);
        Assert.True(result.Outcome == ImportOutcome.Complete, result.ToString());
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM dumped WHERE id = 0"));
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM dumped WHERE name = 'it''s; ñ'"));
    }

    [Fact]
    public async Task DoesNotSaveWhatAProcedureLeftHalfDone()
    {
        await Admin("CREATE PROCEDURE fails() BEGIN START TRANSACTION; INSERT INTO t VALUES (50, 1); INSERT INTO t VALUES (1, 1); COMMIT; END");
        await Admin("CREATE PROCEDURE turns_off() BEGIN SET autocommit = 0; INSERT INTO t VALUES (51, 1); INSERT INTO t VALUES (1, 1); END");
        await Admin("CREATE PROCEDURE leaves() BEGIN START TRANSACTION; INSERT INTO t VALUES (52, 1); END");
        await using var session = await OpenToWrite();
        foreach (var name in (string[])["fails", "turns_off"])
        {
            var run = session.Start($"CALL {name}()", write: true);
            Assert.Equal(QueryOutcome.Failed, await run.Completion);
            Assert.False(run.WasUndone);
            Assert.Equal(TransactionState.None, session.Transaction);
            await StillWorks(session);
            Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        }

        // It is not saved yet, so the user decides.
        Assert.Equal(QueryOutcome.Complete, await WriteOne(session, "CALL leaves()"));
        Assert.Equal(TransactionState.Open, session.Transaction);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        await session.RollbackAsync(Timeout);
        await WriteOne(session, "CALL leaves()");
        await session.CommitAsync(Timeout);
        Assert.Equal(2, await Count("SELECT COUNT(*) FROM t"));
        Assert.Equal(QueryOutcome.Failed, (await Run(session, HiddenChange)).Outcome);
    }

    [Fact]
    public async Task DoesNotSaveTheTransactionByItself()
    {
        await Admin("CREATE PROCEDURE turns_off() SET autocommit = 0");
        await Admin("CREATE PROCEDURE another() BEGIN COMMIT; START TRANSACTION READ WRITE; INSERT INTO t VALUES (60, 1); END");
        await using var session = await OpenToWrite();
        await session.BeginAsync(Timeout);
        await WriteOne(session, "DELETE FROM t");
        Assert.Equal(QueryOutcome.Complete, await WriteOne(session, "CALL turns_off()"));
        Assert.Equal(TransactionState.Open, session.Transaction);
        Assert.True(await session.RollbackAsync(Timeout));
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        Assert.Equal([["1"]], (await Run(session, "SELECT @@autocommit")).Rows);

        // The one that the procedure left open is undone when the user knows it.
        await session.BeginAsync(Timeout);
        await WriteOne(session, "CALL another()");
        Assert.Equal(TransactionState.Ended, session.Transaction);
        await session.RollbackAsync(Timeout);
        await StillWorks(session);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public async Task KeepsTheLettersThatWereWritten()
    {
        await Admin("CREATE TABLE names (id INT PRIMARY KEY, name VARCHAR(20)) CHARACTER SET utf8mb4");
        await using var session = await OpenToWrite();
        foreach (var name in (string[])["latin1", "utf8", "utf8mb4"])
        {
            Assert.Equal(QueryOutcome.Complete, await WriteOne(session, $"SET NAMES {name}"));
            await WriteOne(session, "REPLACE INTO names VALUES (1, 'José 😀')");
            Assert.Equal([["José 😀"]], (await Run(session, "SELECT name FROM names")).Rows);
            Assert.Equal(1, await Count("SELECT COUNT(*) FROM names WHERE HEX(name) = '4A6F73C3A920F09F9880'"));
        }
    }

    [Fact]
    public async Task DoesNotSayThatItWasUndoneIfItIsNotKnown()
    {
        await Admin("CREATE TABLE old (id INT PRIMARY KEY) ENGINE = MyISAM");
        await Admin("CREATE TRIGGER logs AFTER INSERT ON t FOR EACH ROW INSERT INTO old VALUES (NEW.id)");
        await using var session = await OpenToWrite();
        var run = session.Start("INSERT INTO old VALUES (1), (2), (2)", write: true);
        Assert.Equal(QueryOutcome.Failed, await run.Completion);
        Assert.Null(run.WasUndone);

        await session.BeginAsync(Timeout);
        run = session.Start("UPDATE t SET id = NULL", write: true);
        await run.Completion;
        Assert.True(run.WasUndone);
        run = session.Start("INSERT INTO t VALUES (7, 1), (1, 1)", write: true);
        Assert.Equal(QueryOutcome.Failed, await run.Completion);
        Assert.False(run.WasUndone);
        await session.RollbackAsync(Timeout);
        await Assert.ThrowsAsync<NotUndoneException>(() => session.ApplyAsync([new("INSERT INTO t VALUES (8, 1)", null, default, []), new("INSERT INTO t VALUES (1, 1)", null, default, [])], Timeout));
    }

    // MySQL 5.7 has no WITH RECURSIVE.
    protected override string ManyRows(long count)
    {
        var digits = string.Join(" UNION ALL ", Enumerable.Range(1, 9).Select(i => $"SELECT {i}").Prepend("SELECT 0 AS d"));
        var number = string.Join(" + ", Enumerable.Range(0, 8).Select(i => $"t{i}.d * {(long)Math.Pow(10, i)}"));
        var tables = string.Join(", ", Enumerable.Range(0, 8).Select(i => $"({digits}) t{i}"));
        return $"SELECT {number} AS k, REPEAT(MD5(t0.d), 31) AS a FROM {tables} LIMIT {count}";
    }

    [Fact]
    public async Task KeepsWhatAColumnHasWhenItChanges()
    {
        await Admin("CREATE TABLE kept (id INT PRIMARY KEY, a VARCHAR(20) CHARACTER SET latin1 COLLATE latin1_bin NOT NULL DEFAULT 'x' COMMENT 'old', b DATETIME(3) NULL DEFAULT CURRENT_TIMESTAMP(3) ON UPDATE CURRENT_TIMESTAMP(3), c INT GENERATED ALWAYS AS (id + 1) STORED)");
        await using var session = await OpenToWrite();
        var item = new SchemaObject(Schema, "kept", ObjectKind.Table);
        var before = (await session.InspectAsync(item, Timeout)).Columns;
        foreach (var column in before.Skip(1))
            await session.ChangeAsync(Provider.Tables.ChangeColumn(Schema, "kept", column, new(column.Name, column.Type, column.IsNullable, column.Default ?? "", "new")), false, Timeout);
        var after = (await session.InspectAsync(item, Timeout)).Columns;
        string Without(string source) => source.Replace(" COMMENT 'old'", "").Replace(" COMMENT 'new'", "");
        Assert.Equal(before.Select(column => Without(column.Source)), after.Select(column => Without(column.Source)));
        Assert.Equal(["", "new", "new", "new"], after.Select(column => column.Comment));
        // Another type cannot keep the letters of a text.
        await session.ChangeAsync(Provider.Tables.ChangeColumn(Schema, "kept", after[1], new("a", "int", true)), false, Timeout);
        Assert.StartsWith("int", (await session.InspectAsync(item, Timeout)).Columns[1].Type);
    }

    [Fact]
    public Task AKeyFindsExactlyItsRows() => FindsExactly(
        ("bigint unsigned", "18446744073709551615", "18446744073709551614"), ("decimal(40,20)", "12345678901234567890.12345678901234567890", "12345678901234567890.12345678901234567891"),
        ("double", "0.3", "0.30000000000000004"), ("double", "1e-300", "-1.7976931348623157e308"), ("datetime(6)", "'2026-03-01 10:00:00.123456'", "'2026-03-01 10:00:00.123457'"), ("date", "'2026-03-01'", "'2026-03-02'"),
        ("time(6)", "'-838:59:58.000001'", "'-838:59:58.000002'"), ("year", "2026", "1999"), ("varbinary(16)", "x'0027FF'", "x'0027FE'"), ("binary(4)", "x'01'", "x'0100FF'"), ("bit(40)", "b'1000000000000000000000000000000000000001'", "b'1000000000000000000000000000000000000000'"),
        ("char(36)", "'00000000-0000-0000-0000-0000000000ff'", "'00000000-0000-0000-0000-0000000000fe'"), ("varchar(40) COLLATE utf8mb4_bin", "'ñ'", "'Ñ'"), ("varchar(40) COLLATE utf8mb4_bin", "'👩 \\\\ ''x'''", "'👨 \\\\ ''x'''"), ("enum('one', 'it''s')", "'one'", "'it''s'"));

    [Fact]
    public async Task AKeyOfAValueThatIsShownWithLessIsNotFollowed()
    {
        await Admin("""
            CREATE TABLE p (id int PRIMARY KEY, f float UNIQUE, m timestamp(6) NULL UNIQUE, e enum('a', 'b') UNIQUE);
            CREATE TABLE c (id int PRIMARY KEY, f float, m timestamp(6) NULL, e enum('b', 'a'), FOREIGN KEY (f) REFERENCES p (f), FOREIGN KEY (m) REFERENCES p (m), FOREIGN KEY (e) REFERENCES p (e));
            INSERT INTO p VALUES (1, 16777216, '2026-03-01 10:00:00.5', 'a'); INSERT INTO c VALUES (1, 16777216, '2026-03-01 10:00:00.5', 'b');
            """);
        await using var session = await Open();
        var (links, referring) = (RowLink.Of(await session.InspectAsync(Table("c"), Timeout)), await session.ListReferringAsync(Table("p"), Timeout));
        Assert.Equal((3, 3), (links.Count, referring.Count));
        foreach (var link in links) Assert.Equal($"NotExact {link.From[0]}", await Follow(session, Table("c"), link, "id = 1"));
        foreach (var link in referring) Assert.Equal($"NotExact {link.From[0]}", await Follow(session, Table("p"), link, "id = 1"));
    }

    [Fact]
    public async Task ATableWithAnAccentIsNotTheOneWithoutIt()
    {
        await Admin("CREATE TABLE cafe (id int PRIMARY KEY); CREATE TABLE café (id int PRIMARY KEY); CREATE TABLE uses (id int PRIMARY KEY, c int, FOREIGN KEY (c) REFERENCES café (id))");
        await using var session = await Open();
        Assert.Equal("uses", (await OnlyReferring(session, Table("café"))).Target.Name);
        Assert.Empty(await session.ListReferringAsync(Table("cafe"), Timeout));
    }

    [Fact]
    public async Task FollowsAKeyToAnotherDatabaseAndWithItsCollation()
    {
        var other = TestServer.NewDatabase();
        await Admin($"CREATE DATABASE `{other}`");
        try
        {
            await Admin($"""
                CREATE TABLE `{other}`.`or ders` (id int PRIMARY KEY, a varchar(20) COLLATE utf8mb4_general_ci, b int, UNIQUE (a, b));
                CREATE TABLE `or lines` (id int PRIMARY KEY, a varchar(20) COLLATE utf8mb4_general_ci, b int, CONSTRAINT `to ord` FOREIGN KEY (a, b) REFERENCES `{other}`.`or ders` (a, b));
                INSERT INTO `{other}`.`or ders` VALUES (1, 'Lucia', 1), (2, 'Lucia', 2);
                INSERT INTO `or lines` VALUES (1, 'LUCÍA', 1), (2, 'lucia', 1), (3, 'lucia', NULL);
                """);
            await using var session = await Open();
            var lines = Table("or lines");
            var link = await OnlyLink(session, lines);
            Assert.Equal((other, "to ord"), (link.Target.Schema, link.Name));
            Assert.Equal("1", await Follow(session, lines, link, "id = 1"));
            Assert.Equal("HasNull b", await Follow(session, lines, link, "id = 3"));
            var referring = await OnlyReferring(session, link.Target);
            Assert.Equal((lines, "to ord"), (referring.Target, referring.Name));
            Assert.Equal("1,2", await Follow(session, link.Target, referring, "id = 1"));
            Assert.Equal("", await Follow(session, link.Target, referring, "id = 2"));
        }
        finally
        {
            await Admin($"DROP TABLE IF EXISTS `or lines`; DROP DATABASE `{other}`");
        }
    }
}
