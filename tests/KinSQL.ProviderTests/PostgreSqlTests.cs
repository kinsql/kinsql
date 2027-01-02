using KinSQL.Core.Editing;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Transfer;
using KinSQL.Provider.PostgreSql;
using Npgsql;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Needs a PostgreSQL server in KINSQL_TEST_POSTGRESQL, see <see cref="TestServer"/>.</summary>
public class PostgreSqlTests : ServerTests
{
    private static readonly TestServer? TheServer = TestServer.From("KINSQL_TEST_POSTGRESQL");
    private readonly string _database = TestServer.NewDatabase();
    private NpgsqlConnection _admin = null!;

    protected override DatabaseProvider Provider { get; } = new PostgreSqlProvider();
    protected override TestServer Server => TheServer!;
    protected override ConnectionSettings Settings => Server.Settings with { Database = _database };
    protected override string NumberedTable => "CREATE TABLE numbered (id SERIAL PRIMARY KEY, name TEXT); COMMENT ON COLUMN numbered.name IS 'What it is'";
    protected override string Schema => "public";
    protected override string SessionId => "SELECT pg_backend_pid()";
    protected override string Kill(string id) => $"SELECT pg_terminate_backend({id})";
    protected override string HiddenChange => "WITH changed AS (UPDATE t SET n = 1 RETURNING n) SELECT * FROM changed";

    protected override (string Type, string Value)[] Editable { get; } =
    [
        ("bigint", "-9223372036854775808"), ("numeric", "NaN"), ("numeric(60,30)", "123456789012345678901234567890.123456789012345678901234567891"),
        ("timestamptz", "infinity"), ("timestamp", "2026-12-29 01:02:03.000451"), ("date", "0044-03-15 BC"), ("interval", "1 year 2 mons 3 days 04:05:06"),
        ("text", "it's\n\\ \"línea\" 😀 \\' $$ -- "), ("bytea", "0x00FF27"), ("double precision", "0.1"), ("real", "1.1"), ("boolean", "t"),
        ("json", "{\"b\":1,  \"a\": 12345678901234567890}"), ("jsonb", "{\"a\": 1}"), ("uuid", "6ccd780c-baba-1026-9564-5b8c656024db"),
        ("integer[]", "{1,NULL,3}"), ("varchar(20)", "NULL"), ("inet", "10.0.0.1"), ("text", ""),
    ];

    protected override string EndlessWrite => "INSERT INTO t SELECT 1000, 1 FROM pg_sleep(60)";

    protected override string[] Endless { get; } =
    [
        $"SELECT pg_sleep(60) AS {Mark}",
        $"SELECT generate_series(1, 1000000000) AS {Mark}, 'some text'",
    ];

    public override async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(TheServer == null, "KINSQL_TEST_POSTGRESQL is not set");
        await InPostgres($"CREATE DATABASE {_database}");
        _admin = await Connect(_database);
        await Admin(CreateTable);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_admin == null) return;
        await _admin.DisposeAsync();
        DeleteFiles();
        await InPostgres($"DROP DATABASE IF EXISTS {_database}");
        GC.SuppressFinalize(this);
    }

    private async Task<NpgsqlConnection> Connect(string database)
    {
        var builder = new NpgsqlSlimDataSourceBuilder(new NpgsqlConnectionStringBuilder
        {
            Host = Server.Host,
            Port = Server.Port,
            Username = Server.User,
            Password = Server.Password,
            Database = database,
            Pooling = false,
        }.ConnectionString);
        builder.EnableTransportSecurity();
        return await builder.Build().OpenConnectionAsync(Timeout);
    }

    protected override async Task MakeTrigger(string name, string table)
    {
        await Admin("CREATE OR REPLACE FUNCTION does_nothing() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NEW; END'");
        await Admin($"CREATE TRIGGER {Provider.Dialect.Quote(name)} BEFORE INSERT ON {Provider.Dialect.Quote(table)} FOR EACH ROW EXECUTE FUNCTION does_nothing()");
    }

    private static Dictionary<StoredFactKind, string?> FactsOf(StoredDetails? details) => details!.Facts.ToDictionary(fact => fact.Kind, fact => fact.Value);

    [Fact]
    public async Task FunctionsWithTheSameNameAreNotMixed()
    {
        await Admin("""
            CREATE SCHEMA sales; CREATE SCHEMA "Sales"; CREATE TYPE sales.state AS ENUM ('a'); CREATE TYPE "Sales".state AS ENUM ('b');
            CREATE FUNCTION public.total() RETURNS int LANGUAGE sql AS 'SELECT 0';
            CREATE FUNCTION public.total(a int) RETURNS int LANGUAGE sql AS 'SELECT 1';
            CREATE FUNCTION public.total(a int, VARIADIC b text[] DEFAULT '{}') RETURNS SETOF int LANGUAGE sql STABLE SECURITY DEFINER AS 'SELECT 2';
            CREATE FUNCTION public.total(a sales.state) RETURNS int LANGUAGE sql AS 'SELECT 3';
            CREATE FUNCTION public.total(a "Sales".state) RETURNS int LANGUAGE sql AS 'SELECT 4';
            CREATE PROCEDURE public.total(a text, INOUT b int) LANGUAGE sql AS 'SELECT 5';
            CREATE FUNCTION "Sales"."Total's %"("it's a" int) RETURNS int LANGUAGE sql AS $$SELECT 6 -- it's$$;
            CREATE FUNCTION sales.total(a int) RETURNS int LANGUAGE sql AS 'SELECT 7';
            COMMENT ON FUNCTION public.total(int) IS 'It''s one';
            """);
        await using var session = await Open();
        var functions = await session.ListStoredAsync("public", StoredKind.Function, Timeout);
        Assert.Equal(["total(\"Sales\".state)", "total()", "total(integer)", "total(integer, text[])", "total(sales.state)"], functions.Select(item => item.Label).Order(StringComparer.Ordinal));
        foreach (var (arguments, body) in new[] { ("", "SELECT 0"), ("integer", "SELECT 1"), ("integer, text[]", "SELECT 2"), ("sales.state", "SELECT 3"), ("\"Sales\".state", "SELECT 4") })
            Assert.Contains(body, (await session.InspectStoredAsync(functions.Single(item => item.Arguments == arguments), Timeout))?.Sql);
        var facts = FactsOf(await session.InspectStoredAsync(functions.Single(item => item.Arguments == "integer, text[]"), Timeout));
        Assert.Equal(("SETOF integer", "STABLE", "DEFINER", "sql"), (facts[StoredFactKind.Returns], facts[StoredFactKind.Behavior], facts[StoredFactKind.Security], facts[StoredFactKind.Language]));
        Assert.Contains("VARIADIC b text[] DEFAULT", facts[StoredFactKind.Arguments]);
        Assert.Equal("It's one", FactsOf(await session.InspectStoredAsync(functions.Single(item => item.Arguments == "integer"), Timeout))[StoredFactKind.Comment]);
        var procedure = Assert.Single(await session.ListStoredAsync("public", StoredKind.Procedure, Timeout));
        Assert.Contains("SELECT 5", (await session.InspectStoredAsync(procedure, Timeout))?.Sql);

        // A search says the same ones, each one once, also if it is read by pages.
        var found = new List<FoundObject>();
        for (var more = true; more;)
        {
            var page = await session.SearchAsync("TOTAL", found.Count, 2, Timeout);
            found.AddRange(page.Items);
            more = page.HasMore;
        }
        var odd = Assert.Single(await session.ListStoredAsync("Sales", StoredKind.Function, Timeout));
        Assert.Equal("Total's %", odd.Name);
        Assert.Equal(functions.Append(procedure).Append(odd).Append(new("sales", "total", StoredKind.Function, "integer")).Select(item => $"{item.Schema}.{item.Label}").Order(StringComparer.Ordinal),
            found.Select(item => $"{item.Stored!.Schema}.{item.Stored.Label}").Order(StringComparer.Ordinal));
        await Remake(session, odd, "DROP FUNCTION \"Sales\".\"Total's %\"(int)");
        await Remake(session, procedure, "DROP PROCEDURE public.total(text, int)");
    }

    [Fact]
    public async Task ShowsAggregatesAndWindowFunctions()
    {
        await Admin("""
            CREATE FUNCTION add_up(numeric, numeric) RETURNS numeric LANGUAGE sql IMMUTABLE AS 'SELECT $1 + $2';
            CREATE FUNCTION take_away(numeric, numeric) RETURNS numeric LANGUAGE sql IMMUTABLE AS 'SELECT $1 - $2';
            CREATE FUNCTION finish(numeric) RETURNS text LANGUAGE sql IMMUTABLE AS 'SELECT $1::text';
            CREATE AGGREGATE "Sum it" (numeric) (SFUNC = add_up, STYPE = numeric, FINALFUNC = finish, INITCOND = '0', COMBINEFUNC = add_up, MSFUNC = add_up, MINVFUNC = take_away, MSTYPE = numeric, MINITCOND = '0', MFINALFUNC = finish, PARALLEL = SAFE);
            CREATE AGGREGATE biggest (int) (SFUNC = int4larger, STYPE = int, SORTOP = >);
            CREATE AGGREGATE how_many (*) (SFUNC = int8inc, STYPE = bigint, INITCOND = '0');
            CREATE AGGREGATE middle (float8 ORDER BY anyelement) (SFUNC = ordered_set_transition, STYPE = internal, FINALFUNC = percentile_disc_final, FINALFUNC_EXTRA);
            CREATE AGGREGATE my_rank (VARIADIC "any" ORDER BY VARIADIC "any") (SFUNC = ordered_set_transition_multi, STYPE = internal, FINALFUNC = rank_final, FINALFUNC_EXTRA, HYPOTHETICAL);
            CREATE FUNCTION my_row() RETURNS bigint LANGUAGE internal WINDOW IMMUTABLE AS 'window_row_number';
            """);
        await using var session = await Open();
        var all = await session.ListStoredAsync("public", StoredKind.Function, Timeout);
        Assert.Equal(5, all.Count(item => item.Kind == StoredKind.Aggregate));
        Assert.Equal(new("public", "my_row", StoredKind.WindowFunction, ""), all.Single(item => item.Kind == StoredKind.WindowFunction));
        Assert.Equal(3, all.Count(item => item.Kind == StoredKind.Function));
        Assert.Equal(all.Single(item => item.Name == "Sum it"), (await session.SearchAsync("sum it", 0, 50, Timeout)).Items.Single().Stored);
        foreach (var item in all.Where(item => item.Kind == StoredKind.Aggregate))
        {
            // The server does not give its text, so this is how it is known that nothing is missing.
            var made = await Aggregates(item.Name);
            var arguments = (await Text($"SELECT pg_get_function_identity_arguments(oid) FROM pg_proc WHERE proname = '{item.Name}' AND pronamespace = 'public'::regnamespace")) is { Length: > 0 } text ? text : "*";
            await Remake(session, item, $"DROP AGGREGATE \"{item.Name}\" ({arguments})");
            Assert.Equal(made, await Aggregates(item.Name));
        }
        await Remake(session, all.Single(item => item.Kind == StoredKind.WindowFunction), "DROP FUNCTION my_row()");

        Task<string> Aggregates(string name) => Text($"SELECT (to_jsonb(a) - 'aggfnoid')::text || p.proparallel::text FROM pg_aggregate a JOIN pg_proc p ON p.oid = a.aggfnoid WHERE p.proname = '{name}' AND p.pronamespace = 'public'::regnamespace");
    }

    private async Task<string> Text(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _admin) { AllResultTypesAreUnknown = true };
        return await command.ExecuteScalarAsync(Timeout) as string ?? "";
    }

    [Fact]
    public async Task ShowsOnlyTheRoutinesThatSomebodyWrote()
    {
        // The type brings its own functions, and the extension too.
        await Admin("CREATE TYPE span AS RANGE (subtype = float8); CREATE FUNCTION mine() RETURNS int LANGUAGE sql AS 'SELECT 1'");
        if (await Count("SELECT count(*) FROM pg_available_extensions WHERE name = 'pgcrypto'") > 0) await Admin("CREATE EXTENSION pgcrypto");
        await using var session = await Open();
        Assert.Equal("mine", Assert.Single(await session.ListStoredAsync("public", StoredKind.Function, Timeout)).Name);
        Assert.Empty((await session.SearchAsync("span", 0, 50, Timeout)).Items);
        Assert.Empty((await session.SearchAsync("gen_salt", 0, 50, Timeout)).Items);
        // The ones of the system are in its schema.
        var system = await session.ListStoredAsync("pg_catalog", StoredKind.Function, Timeout);
        Assert.NotNull((await session.InspectStoredAsync(system.Single(item => item.Label == "lower(text)"), Timeout))?.Sql);
    }

    [Fact]
    public async Task ATriggerBelongsToItsTable()
    {
        await Admin("CREATE SCHEMA other; CREATE TABLE a (id int, n int); CREATE TABLE other.a (id int); CREATE VIEW seen AS SELECT id FROM a; CREATE TABLE parts (id int) PARTITION BY RANGE (id); CREATE TABLE part_1 PARTITION OF parts FOR VALUES FROM (0) TO (9)");
        await MakeTrigger("touch", "t");
        await MakeTrigger("touch", "a");
        // Before version 13, a table with partitions only takes one that runs after.
        await Admin("CREATE TRIGGER whole AFTER INSERT ON parts FOR EACH ROW EXECUTE FUNCTION does_nothing()");
        await MakeTrigger("only_here", "part_1");
        await Admin("""
            CREATE TRIGGER touch AFTER UPDATE OF id OR DELETE ON other.a FOR EACH STATEMENT EXECUTE FUNCTION does_nothing();
            CREATE TRIGGER touch INSTEAD OF INSERT ON seen FOR EACH ROW EXECUTE FUNCTION does_nothing();
            ALTER TABLE a DISABLE TRIGGER touch; COMMENT ON TRIGGER touch ON a IS 'Off for now';
            CREATE TABLE child (t_id int REFERENCES t (id));
            """);
        await using var session = await Open();
        var all = await session.ListStoredAsync("public", StoredKind.Trigger, Timeout);
        // Not the ones that the server makes: of a foreign key, or in each partition for the trigger of the whole table.
        Assert.Equal([("only_here", "part_1"), ("touch", "a"), ("touch", "seen"), ("touch", "t"), ("whole", "parts")], all.Select(item => (item.Name, item.Table)));
        var details = await session.InspectStoredAsync(all[1], Timeout);
        var facts = FactsOf(details);
        Assert.Equal(("DISABLED", "Off for now", "BEFORE INSERT FOR EACH ROW"), (facts[StoredFactKind.State], facts[StoredFactKind.Comment], facts[StoredFactKind.Moment]));
        Assert.Equal(new("public", "does_nothing", StoredKind.Function, ""), details?.Calls);
        // There can be another table with that name, and where it is copied to is not known.
        Assert.Contains(" ON public.a ", details?.Sql);
        Assert.NotNull(await session.InspectStoredAsync(details!.Calls!, Timeout));
        details = await session.InspectStoredAsync(all[2], Timeout);
        Assert.Equal((new("public", "seen", ObjectKind.View), "INSTEAD OF INSERT FOR EACH ROW"), (details?.Table, FactsOf(details)[StoredFactKind.Moment]));
        var found = (await session.SearchAsync("touch", 0, 50, Timeout)).Items.Select(item => item.Stored!).ToList();
        Assert.Equal([("other", "a"), ("public", "a"), ("public", "seen"), ("public", "t")], found.Select(item => (item.Schema, item.Table)));
        facts = FactsOf(await session.InspectStoredAsync(found[0], Timeout));
        Assert.Equal(("ENABLED", "AFTER UPDATE OR DELETE FOR EACH STATEMENT"), (facts[StoredFactKind.State], facts[StoredFactKind.Moment]));
        Assert.Single((await session.SearchAsync("whole", 0, 50, Timeout)).Items);
    }

    [Fact]
    public async Task ShowsSequencesWithoutTakingANumber()
    {
        await Admin("""
            CREATE SEQUENCE "Bill's %" AS smallint START WITH 10 INCREMENT BY 5 MAXVALUE 100 CACHE 3 CYCLE; COMMENT ON SEQUENCE "Bill's %" IS 'Numbers';
            CREATE TABLE "Bills" (id serial, "other Id" int GENERATED ALWAYS AS IDENTITY (START WITH 7));
            """);
        await using var session = await Open();
        var all = await session.ListStoredAsync("public", StoredKind.Sequence, Timeout);
        Assert.Equal(["Bill's %", "Bills_id_seq", "Bills_other Id_seq"], all.Select(item => item.Name).Order(StringComparer.Ordinal));
        var own = all.Single(item => item.Name == "Bill's %");
        var facts = FactsOf(await session.InspectStoredAsync(own, Timeout));
        Assert.Equal(("", "smallint", "10", "5", "100", "3", "YES", "Numbers"), (facts[StoredFactKind.LastValue], facts[StoredFactKind.DataType], facts[StoredFactKind.Start], facts[StoredFactKind.Increment],
            facts[StoredFactKind.Maximum], facts[StoredFactKind.Cache], facts[StoredFactKind.Cycle], facts[StoredFactKind.Comment]));
        Assert.Equal(10, await Count("SELECT nextval('\"Bill''s %\"')"));
        Assert.Equal("20", FactsOf(await session.InspectStoredAsync(own, Timeout))[StoredFactKind.LastValue]);
        await Admin("COMMENT ON SEQUENCE \"Bill's %\" IS NULL");
        await Remake(session, own, "DROP SEQUENCE \"Bill's %\"");

        var serial = await session.InspectStoredAsync(all.Single(item => item.Name == "Bills_id_seq"), Timeout);
        Assert.Equal((new("public", "Bills", ObjectKind.Table), "id"), (serial?.Table, FactsOf(serial)[StoredFactKind.Column]));
        Assert.Contains("OWNED BY public.\"Bills\".id", serial?.Sql);
        // It cannot be made apart from its column.
        await Remake(session, all.Single(item => item.Name == "Bills_other Id_seq"), "ALTER TABLE \"Bills\" ALTER \"other Id\" DROP IDENTITY");
        Assert.Equal(own, (await session.SearchAsync("bill's", 0, 50, Timeout)).Items.Single().Stored);
    }

    [Fact]
    public async Task SaysWhenTheAccountCannotSeeTheNumberOfASequence()
    {
        var user = $"kinsql_test_{Guid.NewGuid():N}"[..24];
        await Admin($"CREATE SEQUENCE hidden_numbers; SELECT nextval('hidden_numbers'); CREATE FUNCTION hidden_sum() RETURNS int LANGUAGE sql AS 'SELECT 42'; REVOKE ALL ON FUNCTION hidden_sum() FROM PUBLIC; CREATE ROLE {user} LOGIN PASSWORD 'kinsql-test'; GRANT SELECT ON t TO {user}");
        try
        {
            await using var session = await Provider.OpenAsync(Settings with { User = user, Password = "kinsql-test" }, Timeout);
            var details = await session.InspectStoredAsync(new("public", "hidden_numbers", StoredKind.Sequence), Timeout);
            Assert.NotNull(details?.Sql);
            Assert.Null(FactsOf(details)[StoredFactKind.LastValue]);
            // PostgreSQL shows the text of a function also to who cannot run it.
            Assert.False(session.HidesForbidden);
            Assert.Contains("SELECT 42", (await session.InspectStoredAsync(new("public", "hidden_sum", StoredKind.Function, ""), Timeout))?.Sql);
            await Admin($"GRANT USAGE ON SEQUENCE hidden_numbers TO {user}");
            Assert.Equal("1", FactsOf(await session.InspectStoredAsync(new("public", "hidden_numbers", StoredKind.Sequence), Timeout))[StoredFactKind.LastValue]);
            await StillWorks(session);
        }
        finally
        {
            await Admin($"DROP OWNED BY {user}; DROP ROLE {user}");
        }
    }

    [Fact]
    public async Task FindsTheSameNameInEachSchema()
    {
        await Admin("CREATE SCHEMA sales; CREATE SCHEMA \"Sales\"; CREATE TABLE sales.orders (total INT); CREATE TABLE \"Sales\".\"Orders\" (total INT); CREATE TABLE \"Sales\".orders (total INT); CREATE VIEW public.orders AS SELECT 1 AS total");
        await using var session = await Open();
        var found = (await session.SearchAsync("orders", 0, 50, Timeout)).Items;
        // First the ones with the same capitals.
        Assert.Equal([("Sales", "orders"), ("sales", "orders"), ("public", "orders"), ("Sales", "Orders")], found.Select(item => (item.Owner.Schema, item.Name)));
        Assert.Equal(ObjectKind.View, found[2].Owner.Kind);
        Assert.Equal([("Sales", "Orders"), ("Sales", "orders"), ("public", "orders"), ("sales", "orders")], (await session.SearchAsync("TOTAL", 0, 50, Timeout)).Items.Select(item => (item.Owner.Schema, item.Owner.Name)));
        // The ones of the system are not looked at.
        Assert.Empty((await session.SearchAsync("pg_class", 0, 50, Timeout)).Items);
    }

    [Fact]
    public async Task StopsASearchThatTheServerKeepsWaiting()
    {
        await using var session = await Open();
        await session.SearchAsync("t", 0, 50, Timeout);
        await Admin("BEGIN; LOCK TABLE pg_catalog.pg_constraint IN ACCESS EXCLUSIVE MODE");
        using var stop = new CancellationTokenSource();
        var search = session.SearchAsync("t", 0, 50, stop.Token);
        for (var i = 0; i < 500 && !await IsRunning(); i++) await Task.Delay(10, Timeout);
        Assert.False(search.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search.WaitAsync(TimeSpan.FromSeconds(5), Timeout));
        Assert.False(await IsRunning());
        await Admin("ROLLBACK");
        Assert.Equal("t", (await session.SearchAsync("t", 0, 50, Timeout)).Items[0].Name);

        async Task<bool> IsRunning()
        {
            // Inside a transaction, the server always gives the first answer.
            await Admin("SELECT pg_catalog.pg_stat_clear_snapshot()");
            return await CountRunning("relispartition") > 0;
        }
    }

    private async Task InPostgres(string sql)
    {
        await using var connection = await Connect("postgres");
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    protected override Task Forget(string role, bool isPerson) =>
        Admin($"DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = '{role}') THEN DROP OWNED BY {role}; DROP ROLE {role}; END IF; END $$");

    protected override async Task Admin(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _admin);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    protected override async Task<long> Count(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _admin);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Timeout));
    }

    private const string Running = "FROM pg_stat_activity WHERE datname = current_database() AND state = 'active' AND pid <> pg_backend_pid() AND query LIKE ";

    protected override Task<long> CountRunning(string mark) => Count($"SELECT COUNT(*) {Running}'%{mark}%'");

    protected override async Task<string> RunningId() => (await Count($"SELECT COALESCE(MAX(pid), 0) {Running}'%{Mark}%'")).ToString();

    protected override async Task<bool> CanEncrypt() => await Count("SELECT COUNT(*) FROM pg_settings WHERE name = 'ssl' AND setting = 'on'") == 1;

    [Fact]
    public async Task ShowsValuesAsTheServerHasThem()
    {
        await Admin("CREATE TYPE mood AS ENUM ('sad', 'ñ'); CREATE TYPE pair AS (a int, b text)");
        await Admin("""
            CREATE TABLE v (a bigint, b numeric, c double precision, d real, e timestamptz, f timestamp, g date, h interval, i bytea, j jsonb,
              k int[], l mood, m pair, n uuid, o inet, p tsrange, q money, r bool, s text, t time, u numeric, v date, w bit(3), x json)
            """);
        await Admin("""
            INSERT INTO v VALUES (-9223372036854775808, 123456789012345678901234567890123456789.12345678901234567890123456789, 0.1, 1.5,
              '2026-12-29 01:02:03.000450+00', '4713-01-01 00:00:00 BC', 'infinity', '1 year 2 days 03:04:05.5', '\x00ff', '{"b": 1, "a": 12345678901234567890.10}',
              '{1,NULL,3}', 'ñ', '(1,"x, y")', '6ccd780c-baba-1026-9564-5b8c656024db', '10.0.0.1/8', '[2026-01-01,2026-01-02)', 12.5, true,
              E'línea 1\nlínea 2 😀', '24:00:00', 'NaN', '5874897-12-31', B'101', '{"b":1,  "b":2}')
            """);
        await Admin("INSERT INTO v DEFAULT VALUES");
        await Admin($"ALTER DATABASE {_database} SET timezone = 'America/Bogota'; ALTER DATABASE {_database} SET lc_monetary = 'C'");
        await using var session = await Open();
        var (outcome, rows, run) = await Run(session, "SELECT * FROM v");
        Assert.Null(run.Error);
        Assert.Equal(QueryOutcome.Complete, outcome);
        Assert.Equal(
            ["-9223372036854775808", "123456789012345678901234567890123456789.12345678901234567890123456789", "0.1", "1.5",
             "2026-12-28 20:02:03.00045-05", "4713-01-01 00:00:00 BC", "infinity", "1 year 2 days 03:04:05.5", "0x00FF",
             """{"a": 12345678901234567890.10, "b": 1}""", "{1,NULL,3}", "ñ", "(1,\"x, y\")", "6ccd780c-baba-1026-9564-5b8c656024db", "10.0.0.1/8",
             "[\"2026-01-01 00:00:00\",\"2026-01-02 00:00:00\")", "$12.50", "t", "línea 1\nlínea 2 😀", "24:00:00", "NaN", "5874897-12-31", "101",
             """{"b":1,  "b":2}"""], rows[0]);
        Assert.All(rows[1], Assert.Null);
    }

    [Fact]
    public async Task RefusesWhatAReadOnlyTransactionAllows()
    {
        await using var session = await Open();
        Assert.Throws<QueryRefusedException>(() => session.Start("SELECT pg_terminate_backend(1)"));
        Assert.Throws<QueryRefusedException>(() => session.Start("SELECT pg_catalog.\"pg_cancel_backend\"(1)"));
        Assert.Throws<QueryRefusedException>(() => session.Start("COPY t TO '/tmp/x'"));
        Assert.Equal(QueryOutcome.Failed, (await Run(session, "SELECT * INTO u FROM t")).Outcome);
    }

    [Fact]
    public async Task RunsAFileOfPgDump()
    {
        const string dump = """
            --
            -- PostgreSQL database dump
            --

            \restrict abc

            SET statement_timeout = 0;
            SET transaction_timeout = 0;
            SET default_transaction_read_only = off;
            SET client_encoding = 'UTF8';
            SELECT pg_catalog.set_config('search_path', '', false);
            CREATE TABLE public.dumped (id integer NOT NULL, name text);
            COPY public.dumped (id, name) FROM stdin;
            1	it's; "one"
            2	\N
            3	a\nb; DROP TABLE t;
            \.
            ALTER TABLE ONLY public.dumped ADD CONSTRAINT dumped_pkey PRIMARY KEY (id);
            CREATE FUNCTION public.two() RETURNS integer LANGUAGE sql AS $$ SELECT 1; SELECT 2; $$;
            \unrestrict abc
            """;
        await using var session = await Provider.OpenAsync(Settings with { CanWrite = true }, Timeout);
        ScriptReader Script(string text) => new(new StringReader(text), session.Dialect.Syntax, hasClientCommands: true);
        // transaction_timeout is of version 17.
        var text = dump.ReplaceLineEndings("\n").Replace("SET transaction_timeout = 0;\n", "");
        Assert.Equal(new ScriptSummary(7, 0, 0), ScriptSummary.Read(Script(text), session.Dialect, Timeout));
        var result = await session.ImportAsync(Script(text), ImportPolicy.AllOrNothing, new(), Timeout);
        Assert.True(result.Outcome == ImportOutcome.Complete, result.ToString());
        Assert.Equal(3, await Count("SELECT count(*) FROM dumped"));
        Assert.Equal(1, await Count("SELECT count(*) FROM dumped WHERE name = E'a\\nb; DROP TABLE t;'"));
        Assert.Equal(2, await Count("SELECT two()"));

        result = await session.ImportAsync(Script("COPY t FROM stdin;\n5\t5\nwrong\n\\.\n"), ImportPolicy.KeepGood, new(), Timeout);
        Assert.Equal((ImportOutcome.Failed, 0L), (result.Outcome, result.Saved));
        Assert.Equal(1, await Count("SELECT count(*) FROM t"));
        await Assert.ThrowsAsync<ScriptException>(() => Task.FromResult(ScriptSummary.Read(Script("\\connect other\n"), session.Dialect, Timeout)));
    }

    [Fact]
    public async Task EditsOnlyTheTableThatWasRead()
    {
        await Admin("CREATE SCHEMA a; CREATE SCHEMA b; CREATE TABLE b.t (id INT PRIMARY KEY, n INT)");
        await using var session = await OpenToWrite();
        Assert.Equal("public", (await FindTable(session, "SELECT * FROM t"))!.Schema);
        await WriteOne(session, "SET search_path = a, b, public");
        Assert.Equal("b", (await FindTable(session, "SELECT * FROM t"))!.Schema);
        await WriteOne(session, "CREATE TEMP TABLE t AS SELECT * FROM public.t");
        Assert.Null(await FindTable(session, "SELECT * FROM t"));
        Assert.NotNull(await FindTable(session, "SELECT * FROM public.t"));
        // A name without schema can be found also inside a transaction.
        await session.BeginAsync(Timeout);
        Assert.Null(await session.FindSchemaAsync("t", Timeout));
        Assert.Equal(TransactionState.Open, session.Transaction);
    }

    [Fact]
    public async Task DoesNotRoundAWholeNumber()
    {
        await using var session = await OpenToWrite();
        var table = (await FindTable(session, "SELECT * FROM t"))!;
        await Assert.ThrowsAsync<PostgresException>(() => session.ApplyAsync([table.Insert(new Dictionary<int, string?> { [0] = "9", [1] = "1.5" })], Timeout));
        Assert.Equal(1, await Count("SELECT count(*) FROM t"));
    }

    protected override string ManyRows(long count) => $"SELECT g AS k, repeat(md5(g::text), 31) AS a FROM generate_series(1, {count}) g";

    [Fact]
    public async Task AKeyFindsExactlyItsRows()
    {
        await Admin("CREATE TYPE mood AS ENUM ('sad', 'so ''happy'''); CREATE DOMAIN code AS varchar(10)");
        await FindsExactly(
            ("bigint", "9223372036854775807", "9223372036854775806"), ("numeric", "12345678901234567890.1234567890123456789", "12345678901234567890.1234567890123456788"), ("numeric", "'NaN'", "-0.5"),
            ("double precision", "0.3", "0.30000000000000004"), ("double precision", "5e-324", "'Infinity'"), ("real", "0.1", "0.10000001"),
            ("timestamp", "'2026-03-01 10:00:00.123456'", "'2026-03-01 10:00:00.123457'"), ("timestamptz", "'2026-10-25 02:30:00+02'", "'2026-10-25 02:30:00+01'"), ("date", "'infinity'", "'0044-03-15 BC'"),
            ("time", "'10:00:00.000001'", "'10:00:00.000002'"), ("interval", "'1 mon -2 days 00:00:00.000001'", "'-1 mon'"), ("uuid", "'00000000-0000-0000-0000-0000000000ff'", "'00000000-0000-0000-0000-0000000000fe'"),
            ("bytea", "'\\x0027ff'", "'\\x0027fe'"), ("boolean", "true", "false"), ("char(5)", "'ab'", "'ab c'"), ("text", "'ñ'", "'n' || chr(771)"), ("text", "'a'", "'a '"), ("text", "''", "E'line\\n\\ttab\\\\'"),
            ("inet", "'10.0.0.1'", "'10.0.0.1/24'"), ("mood", "'sad'", "'so ''happy'''"), ("code", "'x'", "'X'"), ("int[]", "'{1,2}'", "'{1,NULL}'"));
    }

    private static async Task<int> Major(SqlSession session) => int.Parse((await Run(session, "SHOW server_version_num")).Rows[0][0]!) / 10000;

    private static readonly SchemaObject P = new("public", "p", ObjectKind.Table), C = new("public", "c", ObjectKind.Table);

    [Fact]
    public async Task AKeyWithAnotherTypeComparesLikeTheServer()
    {
        await Admin("""
            CREATE TABLE p (id int PRIMARY KEY, big bigint UNIQUE, n numeric UNIQUE, r double precision UNIQUE, x text UNIQUE);
            CREATE TABLE c (id int PRIMARY KEY, big int REFERENCES p (big), n int REFERENCES p (n), r real REFERENCES p (r), x varchar(9) REFERENCES p (x));
            INSERT INTO p VALUES (1, -7, 5.000, 0.1::real, 'a '), (2, 8000000000, 5.1, 0.1, 'a');
            INSERT INTO c VALUES (1, -7, 5, 0.1, 'a '), (2, NULL, NULL, NULL, 'a');
            """);
        await using var session = await Open();
        foreach (var link in RowLink.Of(await session.InspectAsync(C, Timeout))) Assert.Equal("1", await Follow(session, C, link, "id = 1"));
        var referring = await session.ListReferringAsync(P, Timeout);
        Assert.Equal(4, referring.Count);
        foreach (var link in referring)
        {
            Assert.Equal("1", await Follow(session, P, link, "id = 1"));
            // A number that does not fit in the other column is not an error.
            Assert.Equal(link.From[0] == "x" ? "2" : "", await Follow(session, P, link, "id = 2"));
        }
    }

    [Fact]
    public async Task FollowsAKeyToAnotherSchemaAndOneThatIsAllOrNothing()
    {
        await Admin("""
            CREATE SCHEMA "Ven tas"; CREATE SCHEMA other;
            CREATE TABLE "Ven tas"."Orders" (id int UNIQUE, a int, b int, PRIMARY KEY (b, a));
            CREATE TABLE "Orders" (id int, a int, b int);
            CREATE TABLE other.lines (id int PRIMARY KEY, a int, b int, CONSTRAINT "to ord" FOREIGN KEY (a, b) REFERENCES "Ven tas"."Orders" (a, b) MATCH FULL);
            INSERT INTO "Ven tas"."Orders" VALUES (12, 1, 2), (21, 2, 1);
            INSERT INTO "Orders" VALUES (99, 1, 2);
            INSERT INTO other.lines VALUES (1, 1, 2), (2, NULL, NULL);
            """);
        await using var session = await Open();
        var (orders, lines) = (new SchemaObject("Ven tas", "Orders", ObjectKind.Table), new SchemaObject("other", "lines", ObjectKind.Table));
        var link = await OnlyLink(session, lines);
        Assert.Equal((orders, "to ord"), (link.Target, link.Name));
        Assert.Equal("12", await Follow(session, lines, link, "id = 1"));
        Assert.Equal("HasNull a", await Follow(session, lines, link, "id = 2"));
        var referring = await OnlyReferring(session, orders);
        Assert.Equal((lines, "to ord"), (referring.Target, referring.Name));
        Assert.Equal("1", await Follow(session, orders, referring, "id = 12"));
        Assert.Equal("", await Follow(session, orders, referring, "id = 21"));
        Assert.Empty(await session.ListReferringAsync(Table("Orders"), Timeout));
    }

    [Fact]
    public async Task AKeyOfTablesWithPartitionsIsOnlyOnce()
    {
        await Admin("""
            CREATE TABLE whole (id int PRIMARY KEY) PARTITION BY RANGE (id);
            CREATE TABLE whole_1 PARTITION OF whole FOR VALUES FROM (0) TO (10); CREATE TABLE whole_2 PARTITION OF whole FOR VALUES FROM (10) TO (20);
            CREATE TABLE uses (id int, w int REFERENCES whole (id)) PARTITION BY RANGE (id);
            CREATE TABLE uses_1 PARTITION OF uses FOR VALUES FROM (0) TO (10); CREATE TABLE uses_2 PARTITION OF uses FOR VALUES FROM (10) TO (20);
            INSERT INTO whole VALUES (1), (11); INSERT INTO uses VALUES (1, 11), (11, 11), (2, 1);
            """);
        await using var session = await Open();
        Assert.Equal("11", await Follow(session, Table("uses"), await OnlyLink(session, Table("uses")), "id = 1"));
        var referring = await OnlyReferring(session, Table("whole"));
        Assert.Equal(Table("uses"), referring.Target);
        Assert.Equal("1,11", await Follow(session, Table("whole"), referring, "id = 11"));
        // A partition has the key of its table.
        Assert.Equal(Table("whole"), (await OnlyLink(session, Table("uses_1"))).Target);
    }

    [Fact]
    public async Task AKeyComparesTextsInTheWayOfTheTableThatItRefersTo()
    {
        await using var session = await Open();
        // Since version 18 the two columns have to compare in the same way.
        await Admin($"""
            CREATE COLLATION "no case" (provider = icu, locale = 'und-u-ks-level2', deterministic = false);
            CREATE TABLE p (id int PRIMARY KEY, x text COLLATE "no case" UNIQUE);
            CREATE TABLE c (id int PRIMARY KEY, x text COLLATE "{(await Major(session) < 18 ? "C" : "no case")}" REFERENCES p (x));
            INSERT INTO p VALUES (1, 'Lucía'); INSERT INTO c VALUES (1, 'LUCÍA'), (2, 'lucía');
            """);
        Assert.Equal("1", await Follow(session, C, await OnlyLink(session, C), "id = 1"));
        Assert.Equal("1,2", await Follow(session, P, await OnlyReferring(session, P), "id = 1"));
    }

    [Fact]
    public async Task AKeyOfPeriodsIsNotFollowed()
    {
        await using var session = await Open();
        // The ones before do not have them.
        if (await Major(session) < 18) return;
        await Admin("""
            CREATE TABLE p (id int4range, during daterange, PRIMARY KEY (id, during WITHOUT OVERLAPS));
            CREATE TABLE c (id int4range, during daterange, FOREIGN KEY (id, PERIOD during) REFERENCES p (id, PERIOD during));
            INSERT INTO p VALUES ('[1,2)', '[2026-01-01,2027-01-01)'); INSERT INTO c VALUES ('[1,2)', '[2026-02-01,2026-03-01)');
            """);
        Assert.Equal("NotExact during", await Follow(session, C, await OnlyLink(session, C), "true"));
        Assert.Equal("NotExact during", await Follow(session, P, await OnlyReferring(session, P), "true"));
    }
}
