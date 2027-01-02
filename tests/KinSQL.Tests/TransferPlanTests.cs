using System.Text;
using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>What is known of a transfer without any server: whether a type fits in another one, and each value.</summary>
public class TransferPlanTests
{
    private static SqlDialect DialectOf(string engine) => engine switch { "mysql" => MySqlDialect.Instance, "postgresql" => PostgreSqlDialect.Instance, _ => SqliteDialect.Instance };

    private static string Fit(string engine, string from, string to, bool isResult = false)
    {
        var dialect = DialectOf(engine);
        var fit = ColumnFit.Of(dialect.TypeOf(from, isResult), dialect.TypeOf(to));
        return $"{fit.Kind} {string.Join(' ', fit.Reasons)}".Trim();
    }

    [Theory]
    [InlineData("int(11)", "int", "Exact")]
    [InlineData("int(11)", "bigint(20)", "Exact")]
    [InlineData("bigint(20)", "int(11)", "MayFail Range")]
    [InlineData("int(11)", "int(10) unsigned", "MayFail Range")]
    [InlineData("int(10) unsigned", "int(11)", "MayFail Range")]
    [InlineData("bigint(20) unsigned", "decimal(20,0)", "Exact")]
    [InlineData("bigint(20)", "decimal(20,2)", "MayFail Range")]
    [InlineData("bigint(20)", "double", "Loses Precision")]
    [InlineData("int(11)", "double", "Exact")]
    [InlineData("decimal(10,2)", "decimal(12,2)", "Exact")]
    [InlineData("decimal(10,2)", "decimal(10,1)", "Loses Decimals")]
    [InlineData("decimal(10,2)", "decimal(9,2)", "MayFail Range")]
    [InlineData("decimal(10,2)", "int(11)", "Loses Decimals")]
    [InlineData("decimal(10,0)", "int(11)", "MayFail Range")]
    [InlineData("decimal(10,2)", "decimal(10,2) unsigned", "MayFail Range")]
    [InlineData("decimal(30,10)", "double", "Loses Precision")]
    [InlineData("double", "decimal(10,2)", "Loses Range Decimals")]
    [InlineData("float", "float", "Loses Precision")]
    [InlineData("varchar(20)", "varchar(20)", "Exact")]
    [InlineData("varchar(20)", "varchar(19)", "MayFail Length")]
    [InlineData("varchar(20)", "char(20)", "Loses Padding")]
    [InlineData("char(20)", "varchar(20)", "Exact")]
    [InlineData("varchar(20)", "text", "Exact")]
    [InlineData("varchar(20000)", "text", "MayFail Length")]
    [InlineData("longtext", "text", "MayFail Length")]
    [InlineData("int(11)", "varchar(11)", "Exact")]
    [InlineData("int(11)", "varchar(10)", "MayFail Length")]
    [InlineData("varchar(20)", "int(11)", "Loses Format Writing")]
    [InlineData("datetime(6)", "datetime", "Loses Fraction")]
    [InlineData("datetime", "date", "Loses Time")]
    [InlineData("date", "datetime", "Exact")]
    [InlineData("datetime", "timestamp", "Loses Range Zone")]
    [InlineData("timestamp", "timestamp", "Exact")]
    [InlineData("datetime", "int(11)", "Impossible")]
    [InlineData("enum('a','it''s')", "enum('it''s','b','a')", "Exact")]
    [InlineData("enum('a','c')", "enum('a','b')", "MayFail Choice")]
    [InlineData("varbinary(4)", "binary(4)", "Loses Padding")]
    [InlineData("blob", "varchar(20)", "Impossible")]
    [InlineData("varchar(20)", "blob", "Impossible")]
    [InlineData("json", "json", "Exact")]
    [InlineData("varchar(40)", "json", "Loses Writing Conversion")]
    public void SaysIfATypeOfMySqlFits(string from, string to, string expected) => Assert.Equal(expected, Fit("mysql", from, to));

    [Theory]
    [InlineData("integer", "bigint", "Exact")]
    [InlineData("numeric(5,2)", "numeric", "Exact")]
    [InlineData("numeric", "numeric(5,2)", "Loses Range Decimals")]
    [InlineData("double precision", "numeric", "Exact")]
    [InlineData("real", "double precision", "Exact")]
    [InlineData("double precision", "real", "Loses Range Precision")]
    [InlineData("text", "character varying(5)", "MayFail Length")]
    [InlineData("timestamp(3) with time zone", "timestamp(3) with time zone", "Exact")]
    [InlineData("timestamp with time zone", "timestamp without time zone", "Loses Zone")]
    [InlineData("timestamp without time zone", "timestamp(0) without time zone", "Loses Fraction")]
    [InlineData("json", "jsonb", "Loses Conversion")]
    [InlineData("uuid", "uuid", "Exact")]
    [InlineData("uuid", "character varying(36)", "Exact")]
    [InlineData("integer[]", "integer[]", "Exact")]
    [InlineData("numeric(5,2)[]", "integer[]", "Loses Conversion")]
    [InlineData("boolean", "boolean", "Exact")]
    [InlineData("boolean", "integer", "Impossible")]
    public void SaysIfATypeOfPostgreSqlFits(string from, string to, string expected) => Assert.Equal(expected, Fit("postgresql", from, to));

    [Theory]
    [InlineData("INTEGER", "INTEGER", "Exact")]
    [InlineData("VARCHAR(20)", "VARCHAR(5)", "Exact")]
    [InlineData("TEXT", "INTEGER", "Loses Writing")]
    [InlineData("INTEGER", "TEXT", "Exact")]
    [InlineData("INTEGER", "REAL", "Loses Precision")]
    [InlineData("REAL", "INTEGER", "Exact")]
    [InlineData("BLOB", "BLOB", "Exact")]
    [InlineData("", "NUMERIC", "Loses Writing")]
    public void SaysIfATypeOfSqliteFits(string from, string to, string expected) => Assert.Equal(expected, Fit("sqlite", from, to));

    [Fact]
    public void AResultDoesNotSayItsLengths()
    {
        Assert.Equal("MayFail Length", Fit("mysql", "VARCHAR", "varchar(20)", isResult: true));
        Assert.Equal("Loses Fraction", Fit("mysql", "DATETIME", "datetime", isResult: true));
        Assert.Equal("Loses Range Decimals", Fit("mysql", "DECIMAL", "decimal(10,2)", isResult: true));
        Assert.Equal("MayFail Length", Fit("postgresql", "character varying", "character varying(20)", isResult: true));
    }

    private static string Check(string engine, string from, string to, string? value, Func<ColumnType, ColumnType>? change = null)
    {
        var dialect = DialectOf(engine);
        var row = new RowWriter();
        if (value == null) row.Null();
        else if (dialect.IsBinary(from, value)) row.Bytes(Convert.FromHexString(value.AsSpan(2)));
        else row.Text(value);
        var cell = new CellReader(row.Row);
        cell.Next();
        var type = dialect.TypeOf(to);
        var (problem, changes) = new ValueCheck(dialect.TypeOf(from), change == null ? type : change(type), needsValue: true).Check(cell);
        return changes ? "Changes" : problem.ToString();
    }

    [Theory]
    [InlineData("bigint", "tinyint(4)", "127", "None")]
    [InlineData("bigint", "tinyint(4)", "128", "OutOfRange")]
    [InlineData("bigint", "tinyint(4)", "-128", "None")]
    [InlineData("bigint", "tinyint(4)", "-129", "OutOfRange")]
    [InlineData("bigint unsigned", "bigint unsigned", "18446744073709551615", "None")]
    [InlineData("bigint unsigned", "bigint", "9223372036854775808", "OutOfRange")]
    [InlineData("bigint", "int unsigned", "-1", "OutOfRange")]
    [InlineData("decimal(10,2)", "tinyint(4)", "12.50", "Changes")]
    [InlineData("decimal(10,2)", "tinyint(4)", "12.00", "None")]
    [InlineData("decimal(10,2)", "tinyint(4)", "127.50", "OutOfRange")]
    [InlineData("decimal(10,2)", "tinyint(4)", "127.40", "Changes")]
    [InlineData("decimal(65,30)", "decimal(4,2)", "99.990000000000000000000000000000", "None")]
    [InlineData("decimal(65,30)", "decimal(4,2)", "99.994000000000000000000000000000", "Changes")]
    [InlineData("decimal(65,30)", "decimal(4,2)", "99.995000000000000000000000000000", "OutOfRange")]
    [InlineData("decimal(65,30)", "decimal(2,2)", "0.099000000000000000000000000000", "Changes")]
    [InlineData("decimal(65,30)", "decimal(4,2)", "-100", "OutOfRange")]
    [InlineData("decimal(5,2)", "decimal(5,2) unsigned", "-0.01", "OutOfRange")]
    [InlineData("double", "decimal(10,2)", "1E+20", "OutOfRange")]
    [InlineData("double", "decimal(10,2)", "1.5E+2", "None")]
    [InlineData("double", "decimal(10,2)", "1E-05", "Changes")]
    [InlineData("bigint", "double", "9007199254740993", "Changes")]
    [InlineData("bigint", "double", "9007199254740992", "None")]
    [InlineData("double", "float", "0.1", "None")]
    [InlineData("double", "float", "0.123456789", "Changes")]
    [InlineData("double", "float", "1E+300", "OutOfRange")]
    [InlineData("varchar(20)", "int(11)", "12a", "NotANumber")]
    [InlineData("varchar(20)", "int(11)", "", "NotANumber")]
    [InlineData("varchar(20)", "int(11)", "007", "None")]
    [InlineData("varchar(20)", "varchar(3)", "ñ漢😀", "None")]
    [InlineData("varchar(20)", "varchar(3)", "ñ漢😀.", "TooLong")]
    [InlineData("varchar(20)", "char(5)", "ab ", "Changes")]
    [InlineData("varchar(20)", "char(5)", "ab", "None")]
    [InlineData("varbinary(20)", "varbinary(2)", "0x000102", "TooLong")]
    [InlineData("varbinary(20)", "binary(4)", "0x0001", "Changes")]
    [InlineData("datetime", "date", "2026-01-02 00:00:00", "None")]
    [InlineData("datetime", "date", "2026-01-02 00:00:01", "Changes")]
    [InlineData("datetime(6)", "datetime(3)", "2026-01-02 00:00:01.123", "None")]
    [InlineData("datetime(6)", "datetime(3)", "2026-01-02 00:00:01.1234", "Changes")]
    [InlineData("datetime", "timestamp", "1969-12-31 00:00:00", "OutOfRange")]
    [InlineData("date", "timestamp", "2026-01-01", "None")]
    [InlineData("date", "timestamp", "1950-01-01", "OutOfRange")]
    [InlineData("varchar(20)", "date", "2026-02-30", "NotADate")]
    [InlineData("varchar(20)", "enum('a','b')", "A", "NotAChoice")]
    [InlineData("varchar(20)", "set('a','b')", "b,a", "None")]
    [InlineData("varchar(20)", "set('a','b')", "b,c", "NotAChoice")]
    [InlineData("varchar(20)", "varchar(20)", null, "Missing")]
    public void SaysIfAValueOfMySqlFits(string from, string to, string? value, string expected) => Assert.Equal(expected, Check("mysql", from, to, value));

    [Theory]
    [InlineData("numeric", "numeric(5,2)", "NaN", "None")]
    [InlineData("numeric", "integer", "NaN", "OutOfRange")]
    [InlineData("double precision", "numeric", "1e-300", "None")]
    [InlineData("date", "date", "0044-03-15 BC", "None")]
    [InlineData("date", "timestamp without time zone", "12345-01-02", "None")]
    [InlineData("timestamp without time zone", "date", "12345-01-02 00:00:00", "None")]
    [InlineData("timestamp without time zone", "date", "infinity", "None")]
    [InlineData("timestamp with time zone", "date", "2026-01-02 00:00:00+05:30", "None")]
    [InlineData("time without time zone", "time(0) without time zone", "10:00:00.5", "Changes")]
    [InlineData("text", "boolean", "Yes", "None")]
    [InlineData("text", "boolean", "maybe", "NotAChoice")]
    public void SaysIfAValueOfPostgreSqlFits(string from, string to, string value, string expected) => Assert.Equal(expected, Check("postgresql", from, to, value));

    [Theory]
    [InlineData("TEXT", "INTEGER", "007", "Changes")]
    [InlineData("TEXT", "INTEGER", "7", "None")]
    [InlineData("TEXT", "INTEGER", "seven", "None")]
    [InlineData("TEXT", "INTEGER", "1e3", "Changes")]
    [InlineData("INTEGER", "REAL", "9007199254740993", "Changes")]
    [InlineData("INTEGER", "REAL", "5", "None")]
    [InlineData("REAL", "INTEGER", "1.5", "None")]
    public void SaysIfAValueOfSqliteFits(string from, string to, string value, string expected) => Assert.Equal(expected, Check("sqlite", from, to, value));

    [Theory]
    [InlineData("ascii", "ñ", "NotInEncoding")]
    [InlineData("windows-1252", "ñ€", "None")]
    [InlineData("iso-8859-1", "€", "NotInEncoding")]
    [InlineData("windows-1252", "漢", "NotInEncoding")]
    [InlineData("utf8mb3", "漢", "None")]
    [InlineData("utf8mb3", "😀", "NotInEncoding")]
    [InlineData("", "😀", "None")]
    public void SaysIfTheEncodingHasTheLetters(string encoding, string value, string expected) =>
        Assert.Equal(expected, Check("mysql", "varchar(20)", "varchar(20)", value, type => type with { Encoding = encoding }));

    [Fact]
    public void AnEncodingThatIsNotKnownIsSaid()
    {
        var dialect = MySqlDialect.Instance;
        var fit = ColumnFit.Of(dialect.TypeOf("varchar(20)"), dialect.TypeOf("varchar(20)") with { Encoding = "sjis" });
        Assert.Equal(FitKind.MayFail, fit.Kind);
        Assert.False(fit.CanCheck);
    }

    [Fact]
    public void ZeroDatesAreRefusedOnlyIfTheServerDoes()
    {
        foreach (var value in (string[])["0000-00-00", "2026-00-00", "2026-01-00"])
        {
            Assert.Equal("None", Check("mysql", "date", "date", value));
            Assert.Equal("NotADate", Check("mysql", "date", "date", value, type => type with { RefusesZeroDates = true }));
        }
    }

    [Theory]
    [InlineData("1.50", "15e-1", true)]
    [InlineData("+007", "7", true)]
    [InlineData("-0.0", "0", true)]
    [InlineData("1e3", "1000", true)]
    [InlineData("0.05", "5E-2", true)]
    [InlineData("0.05", "0.5", false)]
    [InlineData("5", "-5", false)]
    [InlineData("9007199254740993", "9007199254740992", false)]
    public void ComparesNumbersByTheirDigits(string one, string two, bool areEqual)
    {
        Assert.True(NumberText.TryRead(Encoding.UTF8.GetBytes(one), new byte[40], out var first));
        Assert.True(NumberText.TryRead(Encoding.UTF8.GetBytes(two), new byte[40], out var second));
        Assert.Equal(areEqual, first.Equals(second));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData("1.2.3")]
    [InlineData("e5")]
    [InlineData("1e")]
    [InlineData("NaN")]
    [InlineData("0x10")]
    public void ATextThatIsNotANumberIsNotRead(string text) => Assert.False(NumberText.TryRead(Encoding.UTF8.GetBytes(text), new byte[40], out _));

    [Theory]
    [InlineData(1000)]
    [InlineData(7)]
    public void FindsRepeatedKeysInSeveralParts(int partSize)
    {
        using var keys = new RepeatedKeys(partSize);
        // Rows 1 to 100 have the keys 0 to 99, and the last ones repeat 5, 5, 99 and 0.
        var row = 0L;
        foreach (var key in Enumerable.Range(0, 100).Concat([5, 5, 99, 0])) keys.Add((UInt128)key * 7919 % 1009, ++row);
        var (count, rows) = keys.Find(3, TestContext.Current.CancellationToken);
        Assert.Equal(4, count);
        Assert.Equal([101L, 102, 103], rows);
    }

    [Fact]
    public void TheColumnsOfAKeyAreNotMixed()
    {
        using var key = new IncrementalKey();
        Assert.NotEqual(Of("ab", "c"), Of("a", "bc"));
        Assert.Equal(Of("ab", "c"), Of("ab", "c"));

        UInt128 Of(params string[] parts)
        {
            foreach (var part in parts) key.Add(4, Encoding.UTF8.GetBytes(part), 0);
            return key.Finish();
        }
    }

    private static TransferTarget Target(params TableColumn[] columns) => new(new("s", "t", ObjectKind.Table), new("", "", ""), new(columns, []), new(columns), [.. columns.Select(column => PostgreSqlDialect.Instance.TypeOf(column.Type))]) { ClosedColumns = new HashSet<string> { "closed" } };

    [Fact]
    public void AsksForADecisionBeforeAnythingIsLost()
    {
        var target = Target(new("id", "integer", false, null, false), new("Total", "numeric(5,0)", true, null, false), new("made", "integer", true, null, true), new("closed", "integer", false, null, false), new("needed", "text", false, null, false), new("usual", "text", false, "'x'", false));
        TransferColumn[] source = [new("ID", "integer", false, true), new("total", "numeric(5,2)", true, true), new("made", "integer", true, true), new("closed", "integer", true, true), new("other", "boolean", true, true)];
        var columns = TransferPlan.Match(source, target);
        Assert.Equal(["id", "Total", null, null, null], columns.Select(column => column?.Name));

        Assert.Equal((PlanProblem.LossNotAccepted, "Total"), Plan(columns).FindProblem());
        Assert.Equal((PlanProblem.None, ""), Plan(columns, 1).FindProblem() is var (problem, column) ? (problem, column ?? "") : default);
        Assert.Equal((PlanProblem.NoColumns, ""), Plan([null, null, null, null, null]).FindProblem());
        Assert.Equal((PlanProblem.ColumnTwice, "id"), Plan([columns[0], columns[0], null, null, null]).FindProblem());
        Assert.Equal((PlanProblem.ColumnIsClosed, "made"), Plan([columns[0], null, target.Table.Columns[2], null, null]).FindProblem());
        Assert.Equal((PlanProblem.ColumnIsClosed, "closed"), Plan([columns[0], null, null, target.Table.Columns[3], null]).FindProblem());
        Assert.Equal((PlanProblem.CannotConvert, "id"), Plan([null, null, null, null, columns[0]]).FindProblem());
        Assert.Equal(["needed"], Plan(columns).Others.Where(other => TransferTarget.IsMissed(other) && target.CanTake(other)).Select(other => other.Name));
        // A column that is left out is not read, and the others keep their place.
        Assert.Equal("""SELECT "ID", total, NULL AS made, NULL AS closed, NULL AS other FROM sales.orders""", Plan(columns).Select(new("sales", "orders", ObjectKind.Table)));

        TransferPlan Plan(IReadOnlyList<TableColumn?> chosen, params int[] accepted) => new(PostgreSqlDialect.Instance, source, target, chosen, [.. source.Select((_, i) => accepted.Contains(i))]);
    }
}
