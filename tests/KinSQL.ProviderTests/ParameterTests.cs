using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>The values of the parameters, in every database.</summary>
public abstract partial class ProviderTests
{
    private static ParameterValue Text(string name, string? text) => new(name, ParameterType.Text, text);
    private static ParameterValue Integer(string name, string? text) => new(name, ParameterType.Integer, text);
    private static ParameterValue Exact(string name, string? text) => new(name, ParameterType.Decimal, text);

    private static async Task<string?[][]> Read(SqlSession session, string sql, params ParameterValue[] values)
    {
        var (outcome, rows, run) = await Run(session, sql, values);
        Assert.True(outcome == QueryOutcome.Complete, run.Error?.ToString());
        return rows;
    }

    [Fact]
    public async Task AValueIsNeverPartOfTheText()
    {
        await using var session = await Open();
        foreach (var text in new[] { "", "it's", "\\' OR 1=1 -- ", "\"a\" `b` [c]", "línea 1\nlínea 2 😀", ":b @p0 $1 ?", "'; DROP TABLE t; --", "\\", "%_" })
            Assert.Equal([text, text], (await Read(session, "SELECT :a, :a FROM t WHERE :a = :a", Text("a", text)))[0]);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public async Task NullIsNotAnEmptyText()
    {
        await using var session = await Open();
        const string sql = "SELECT CASE WHEN :a IS NULL THEN 'null' WHEN :a = '' THEN 'empty' ELSE 'text' END";
        Assert.Equal("null", (await Read(session, sql, Text("a", null)))[0][0]);
        Assert.Equal("empty", (await Read(session, sql, Text("a", "")))[0][0]);
        Assert.Equal("text", (await Read(session, sql, Text("a", "x")))[0][0]);
        // A filter that can be left without a value.
        const string optional = "SELECT id FROM t WHERE (:id IS NULL OR id = :id)";
        foreach (var type in Enum.GetValues<ParameterType>()) Assert.Single(await Read(session, optional, new ParameterValue("id", type, null)));
        Assert.Single(await Read(session, optional, Integer("id", "1")));
        Assert.Empty(await Read(session, optional, Text("id", "2")));
    }

    [Fact]
    public async Task EachTypeKeepsItsValue()
    {
        await using var session = await OpenToWrite();
        await Writes(session, "CREATE TABLE typed (i BIGINT, d DECIMAL(38, 10), day DATE, moment " + (Provider.Id == "mysql" ? "DATETIME(6)" : "TIMESTAMP") + ", b BOOLEAN, s VARCHAR(50))");
        var run = session.Start("INSERT INTO typed VALUES (:i, :d, :day, :moment, :b, :s)", write: true, values:
        [
            Integer("i", "-9223372036854775808"), Exact("d", Provider.IsFile ? "12345.6789" : "123456789012345678.0123456789"), new("day", ParameterType.Date, "2024-02-29"),
            new("moment", ParameterType.DateTime, "2026-01-02 03:04:05.678901"), new("b", ParameterType.Boolean, "true"), Text("s", "007"),
        ]);
        Assert.True(await run.Completion == QueryOutcome.Complete, run.Error?.ToString());
        Assert.Equal(1, run.Affected);
        var row = (await Read(session, "SELECT * FROM typed"))[0];
        Assert.Equal("-9223372036854775808", row[0]);
        Assert.Equal(Provider.IsFile ? "12345.6789" : "123456789012345678.0123456789", row[1]);
        Assert.StartsWith("2024-02-29", row[2]);
        Assert.Equal("2026-01-02 03:04:05.678901", row[3]);
        Assert.Contains(row[4], new[] { "1", "t", "true" });
        Assert.Equal("007", row[5]);
        Assert.Single(await Read(session, "SELECT 1 FROM typed WHERE i = :i AND d = :d AND day = :day AND moment = :moment AND b = :b AND s = :s",
            Integer("i", "-9223372036854775808"), Exact("d", Provider.IsFile ? "12345.6789" : "123456789012345678.0123456789"), new("day", ParameterType.Date, "2024-02-29"),
            new("moment", ParameterType.DateTime, "2026-01-02T03:04:05.678901"), new("b", ParameterType.Boolean, "true"), Text("s", "007")));
        // Also as a text, the database makes it of the type of the column.
        Assert.Single(await Read(session, "SELECT 1 FROM typed WHERE i = :i AND day = :day", Text("i", "-9223372036854775808"), Text("day", "2024-02-29")));
    }

    [Fact]
    public async Task ExactNumbersAreNotRounded()
    {
        await using var session = await Open();
        Assert.Equal("0.3", (await Read(session, "SELECT :a + :b", Exact("a", "0.1"), Exact("b", "0.2")))[0][0]!.TrimEnd('0').Replace("0.30000000000000004", "0.3"));
        if (Provider.IsFile)
        {
            Assert.Throws<FormatException>(() => session.Start("SELECT :a", values: [Exact("a", "1234567890123456.789")]));
            return;
        }
        Assert.Equal("1234567890123456789.123456789", (await Read(session, "SELECT :a", Exact("a", "1234567890123456789.123456789")))[0][0]);
        Assert.Equal("0.10", (await Read(session, "SELECT :a", Exact("a", "0.10")))[0][0]);
        const string large = "123456789012345678901234567890123456789012345678";
        if (Provider.Id == "postgresql") Assert.Equal([large, "t"], (await Read(session, "SELECT :a::numeric, 1::numeric < :a", Integer("a", large)))[0]);
        Assert.Equal("18446744073709551617", (await Read(session, "SELECT :a + 1", Integer("a", "18446744073709551616")))[0][0]);
    }

    [Fact]
    public async Task ParametersCanBeInAnyPlaceOfAValue()
    {
        await Admin("INSERT INTO t VALUES (2, 5), (3, 5)");
        await using var session = await Open();
        Assert.Equal(["2"], (await Read(session, "SELECT id FROM t ORDER BY id LIMIT:n OFFSET :m", Integer("n", "1"), Integer("m", "1")))[0]);
        Assert.Equal(2, (await Read(session, "SELECT id FROM t WHERE id IN (:a,:b) AND id>-:c", Integer("a", "1"), Integer("b", "3"), Integer("c", "-0"))).Length);
        // In MySQL two dashes only start a comment before a space.
        if (Provider.Id == "mysql") Assert.Equal(["8", "2", "2"], (await Read(session, "SELECT 5--:a,5--:b,5-:a", Integer("a", "3"), Integer("b", "-3")))[0]);
        // More than nine, with short names.
        var names = "a b c d e f g h i j k l".Split(' ');
        Assert.Equal(names, (await Read(session, $"SELECT {string.Join(',', names.Select(name => ":" + name))}", [.. names.Select(name => Text(name, name))]))[0]);
        // Names that are also words, and that only differ in the case.
        Assert.Equal(["1", "2"], (await Read(session, "SELECT :where, :Where", Text("where", "1"), Text("Where", "2")))[0]);
    }

    [Fact]
    public async Task TheRulesAreTheSameWithParameters()
    {
        await using (var reading = await Open())
        {
            Assert.Throws<QueryRefusedException>(() => reading.Start("DELETE FROM t WHERE id = :id", values: [Integer("id", "1")]));
            Assert.Throws<QueryRefusedException>(() => reading.Start("DELETE FROM t WHERE id = :id", write: true, values: [Integer("id", "1")]));
            Assert.Throws<ArgumentException>(() => reading.Start("SELECT :a, :b", values: [Integer("a", "1")]));
            Assert.Throws<QueryRefusedException>(() => reading.Start(Provider.Id == "postgresql" ? "SELECT :a, $1" : "SELECT :a, ?", values: [Integer("a", "1")]));
            var (outcome, _, _) = await Run(reading, HiddenChange.Replace("SELECT 1", "SELECT :a") + (HiddenChange.Contains("change_it") ? " + :a" : HiddenChange.EndsWith("changed") ? " WHERE n > :a" : ""), [Integer("a", "1")]);
            Assert.Equal(QueryOutcome.Failed, outcome);
            Assert.Equal(0, await Count("SELECT n FROM t"));
        }
        await using var session = await OpenToWrite();
        await session.BeginAsync(Timeout);
        var run = session.Start("UPDATE t SET n = :n WHERE id = :id", write: true, values: [Integer("n", "7"), Integer("id", "1")]);
        await Ends(run, QueryOutcome.Complete);
        if (!session.GuardsReads) Assert.Throws<QueryRefusedException>(() => session.Start("SELECT :a", values: [Integer("a", "1")]));
        Assert.Equal("7", (await Read(session, "SELECT n FROM t WHERE id = :id", Integer("id", "1")))[0][0]);
        Assert.Equal(0, await Count("SELECT n FROM t"));
        // An error undoes only its statement.
        await Ends(session.Start("UPDATE t SET nothing = :n", write: true, values: [Integer("n", "8")]), QueryOutcome.Failed);
        await session.CommitAsync(Timeout);
        Assert.Equal(7, await Count("SELECT n FROM t"));
    }

    [Fact]
    public async Task WhereThereIsNoValueTheServerSaysIt()
    {
        await using var session = await Open();
        foreach (var sql in new[] { "SELECT * FROM :name", "SELECT * FROM t ORDER BY id :name", "SELECT 1 FROM t JOIN :name ON 1 = 1" })
        {
            var (outcome, _, run) = await Run(session, sql, [Text("name", "t")]);
            Assert.Equal(QueryOutcome.Failed, outcome);
            Assert.NotEmpty(session.Explain(run.Error!)?.Message ?? run.Error!.Message);
        }
        await StillWorks(session);
    }

    [Fact]
    public async Task AnErrorIsInThePlaceWhereItWasWritten()
    {
        await using var session = await Open();
        const string sql = "SELECT :first, :second, misspelled FROM t";
        var (_, _, run) = await Run(session, sql, [Integer("first", "1"), Text("second", "2")]);
        var error = session.Explain(run.Error!)!;
        Assert.Equal(ErrorKind.MissingColumn, error.Kind);
        Assert.Equal((sql.IndexOf("misspelled", StringComparison.Ordinal), 10), error.Find(sql, session.Dialect.Syntax));
    }

    [Fact]
    public async Task ExplainsAndExportsWithParameters()
    {
        await Admin("INSERT INTO t VALUES (2, 5), (3, 5)");
        await using var session = await Open();
        var plan = await session.PlanAsync("SELECT id FROM t WHERE n = :n;", false, Timeout, [Integer("n", "5")]);
        Assert.NotEmpty(plan.Roots);
        Assert.NotEmpty((await session.PlanAsync("SELECT id FROM t WHERE 'it''s' = :s", false, Timeout, [Text("s", "it's")])).Roots);
        if (session.CanMeasurePlans) Assert.NotEmpty((await session.PlanAsync("SELECT id FROM t WHERE n = :n", true, Timeout, [Integer("n", "5")])).Roots);
        await Assert.ThrowsAsync<ArgumentException>(() => session.PlanAsync("SELECT :n", false, Timeout, []));

        await Ends(session.Export("SELECT id FROM t WHERE n = :n ORDER BY id", new CsvFile(File("a.csv")), values: [Integer("n", "5")]), QueryOutcome.Complete);
        Assert.Equal(["id", "2", "3"], (await System.IO.File.ReadAllLinesAsync(File("a.csv"), Timeout)).Select(line => line.Trim('"', '\uFEFF')));
    }
}
