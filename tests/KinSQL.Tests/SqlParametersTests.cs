using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
using Xunit;

namespace KinSQL.Tests;

public sealed class SqlParametersTests
{
    private static readonly SqlDialect[] All = [MySqlDialect.Instance, PostgreSqlDialect.Instance, SqliteDialect.Instance];

    private static SqlDialect Dialect(string name) => name switch { "my" => All[0], "pg" => All[1], _ => All[2] };

    private static string Names(SqlDialect dialect, string sql) => string.Join(' ', SqlParameters.Find(sql, dialect.Syntax).Select(mark => mark.Name(sql)));

    [Theory]
    [InlineData("SELECT * FROM t WHERE a = :a AND b > :b_2 OR c <> :ñandú", "a b_2 ñandú")]
    [InlineData("select :a", "a")]
    [InlineData("SELECT f(:a, :b), a+:c, -:d", "a b c d")]
    [InlineData("SELECT * FROM t WHERE a IN (:a,:b,:a)", "a b a")]
    [InlineData("SELECT * FROM t WHERE a=:a::int LIMIT :n OFFSET:m", "a n m")]
    [InlineData("SELECT * FROM t WHERE a BETWEEN :from AND :to", "from to")]
    [InlineData("SELECT * FROM t WHERE a LIKE :a ESCAPE :e", "a e")]
    [InlineData("SELECT CASE :a WHEN :b THEN :c ELSE :d END", "a b c d")]
    [InlineData("INSERT INTO t (a, b) VALUES (:a, :b)", "a b")]
    [InlineData("UPDATE t SET a = :a WHERE b IS NOT DISTINCT FROM :b", "a b")]
    [InlineData("SELECT /* one */ :a -- two\n, :b", "a b")]
    [InlineData("SELECT * FROM :table", "table")]
    public void FindsThemWhereThereCanBeAValue(string sql, string names)
    {
        foreach (var dialect in All) Assert.Equal(names, Names(dialect, sql));
    }

    /// <summary>All of it is sent as it was before there were parameters.</summary>
    [Theory]
    [InlineData("SELECT ':a', 'it''s :a', \":a\" -- :a\n/* :a */")]
    [InlineData("SELECT '10:30', a::text, 1::int, a::numeric(10,2)")]
    [InlineData("SELECT :1, : a, :")]
    [InlineData("SELECT a:b, t.a:b, 1:b, 'a':b, (a):b")]
    [InlineData("SELECT :a:b, :a:=1")]
    [InlineData(":a")]
    [InlineData("CREATE PROCEDURE p() BEGIN other: LOOP SELECT :a; END LOOP; END")]
    [InlineData("CREATE OR REPLACE FUNCTION f() RETURNS int BEGIN ATOMIC SELECT :a; END")]
    [InlineData("CREATE TRIGGER g AFTER INSERT ON t FOR EACH ROW BEGIN SELECT :a; END")]
    [InlineData("BEGIN NOT ATOMIC SELECT :a; END")]
    public void NothingElseIsTakenByMistake(string sql)
    {
        foreach (var dialect in All) Assert.Equal("", Names(dialect, sql));
    }

    [Theory]
    [InlineData("pg", "SELECT $$ :a $$, $x$ :b $x$, E'\\' :c', U&\":d\"")]
    [InlineData("pg", "SELECT a[1:2], a[:n], a[n:], a[1:n], a[:], a[f(1):n], a[x+1:n][:m], (a)[:n], array_agg(b)[ :n ]")]
    [InlineData("pg", "SELECT t.array[where :n]")]
    [InlineData("pg", "SELECT j ? 'a', j ?| array['a'], j ?& b, j @> '{\"a\": 1}', j @? '$.a', j @@ '$.a', j #>> '{a}', j->'a', j->>'a'")]
    [InlineData("pg", "SELECT f(a := 1, b := c), f(a => 1)")]
    [InlineData("pg", "SELECT json_object(a:b, value:c, set :d, 'e':f, lower(g):h, i||value:j), JSON_OBJECTAGG(k:v)")]
    [InlineData("my", "SET @a := 1, @b:=@a")]
    [InlineData("my", "SELECT @a:=b, @@global.x, @':a', @`:a`, `:a`, \"\\\" :a\" # :a")]
    [InlineData("my", "SELECT 1 /*! :a */ /*!40101 = :a */")]
    [InlineData("lite", "SELECT [:a], `:a`, ?, ?1, @a, $a, $a::b(c)")]
    public void WhatEachDatabaseWritesIsNotAParameter(string dialect, string sql) => Assert.Equal("", Names(Dialect(dialect), sql));

    [Theory]
    [InlineData("SELECT a[f(:n)], a[(:m):(:k)], ARRAY[:a, :b], ARRAY[[:c], [:d, x[1:n]]], j ? :key, j -> :i", "n m k a b c d key i")]
    [InlineData("SELECT json_object('a': :a, 'b' VALUE :b, k: f(:c), 'd': CASE WHEN :d THEN 1 END)", "a b c d")]
    [InlineData("SELECT pg_catalog.json_object(:a)", "a")]
    [InlineData("SELECT :a::timestamptz AT TIME ZONE :zone, substring(x FROM :b FOR :c)", "a zone b c")]
    public void PostgreSqlHasThemNextToItsOwnDots(string sql, string names) => Assert.Equal(names, Names(Dialect("pg"), sql));

    [Fact]
    public void TheSameNameIsOneParameter()
    {
        const string sql = "SELECT :b, :a, :b, :A";
        Assert.Equal(["b", "a", "A"], SqlParameters.Names(sql, SqlParameters.Find(sql, All[0].Syntax)));
    }

    /// <summary>The name of a parameter must not change what the statement looks like.</summary>
    [Theory]
    [InlineData("UPDATE t SET a = :where")]
    [InlineData("DELETE FROM t ORDER BY :where LIMIT:where")]
    [InlineData("WITH x AS (SELECT 1) DELETE FROM t RETURNING :where")]
    public void AChangeOfAWholeTableIsSeenWithAnyName(string sql)
    {
        foreach (var dialect in All)
        {
            var query = SqlQuery.Read(sql, dialect.Syntax, [new("where", ParameterType.Integer, "1")]);
            Assert.Equal(sql.Length, query.Masked.Length);
            Assert.True(dialect.Classify(query.Masked).IsBroad);
            Assert.False(dialect.Classify(sql).IsBroad);
        }
    }

    [Fact]
    public void ANameLikeAWordThatWritesDoesNotRefuseARead()
    {
        const string sql = "SELECT a FROM t WHERE b = :into AND c = :update";
        foreach (var dialect in All) Assert.Null(dialect.RefuseToRead(SqlQuery.Read(sql, dialect.Syntax, [new("into", ParameterType.Text, ""), new("update", ParameterType.Text, null)]).Masked));
    }

    [Fact]
    public void AMissingValueIsNeverSent()
    {
        Assert.Throws<ArgumentException>(() => SqlQuery.Read("SELECT :a, :b", All[0].Syntax, [new("a", ParameterType.Text, "")]));
        Assert.Throws<FormatException>(() => SqlQuery.Read("SELECT :a", All[0].Syntax, [new("a", ParameterType.Integer, "x")]));
        // Without parameters, the text is the same one.
        Assert.Equal("SELECT :a", SqlQuery.Read("SELECT :a", All[0].Syntax, null).Write(_ => "?"));
    }

    [Theory]
    [InlineData("my", "SELECT ?, 0", "?")]
    [InlineData("my", "SELECT '?', `?`, 0 -- ?", null)]
    [InlineData("lite", "SELECT ?1, 0", "?")]
    [InlineData("pg", "SELECT j ? 'a', '$1', $$ $1 $$, a$1", null)]
    [InlineData("pg", "SELECT 0, $12", "$12")]
    public void TheMarksOfTheDatabaseAreSeen(string dialect, string sql, string? mark) => Assert.Equal(mark, SqlParameters.OtherMark(sql, Dialect(dialect).Syntax));

    [Theory]
    [InlineData(ParameterType.Text, "", "")]
    [InlineData(ParameterType.Text, " 1 ", " 1 ")]
    [InlineData(ParameterType.Integer, " -9223372036854775808 ", long.MinValue)]
    [InlineData(ParameterType.Integer, "+7", 7L)]
    [InlineData(ParameterType.Integer, "", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Integer, "1.0", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Integer, "1,000", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Integer, "1e3", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Decimal, "1,5", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Decimal, ".5", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Decimal, "1.", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Decimal, "0.00000000000000000000000000001", ValueProblem.TooManyDigits)]
    [InlineData(ParameterType.Decimal, "99999999999999999999999999999999", ValueProblem.TooManyDigits)]
    [InlineData(ParameterType.Date, "2026-02-30", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Date, "01/02/2026", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.DateTime, "2026-02-03", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.DateTime, "2026-02-03 04:05:06.1234567", ValueProblem.WrongFormat)]
    [InlineData(ParameterType.Boolean, "TRUE", true)]
    [InlineData(ParameterType.Boolean, "1", ValueProblem.WrongFormat)]
    public void AValueIsReadOnlyIfItIsExact(ParameterType type, string text, object expected)
    {
        var value = new ParameterValue("a", type, text);
        if (expected is ValueProblem) Assert.Equal(expected, value.Problem);
        else Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void NumbersAndDatesKeepEverything()
    {
        Assert.Equal("-0.10", ((decimal)new ParameterValue("a", ParameterType.Decimal, "-0.10").Value!).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1234567890123456789.123456789m, new ParameterValue("a", ParameterType.Decimal, "+001234567890123456789.123456789").Value);
        Assert.Equal(System.Numerics.BigInteger.Parse("18446744073709551616"), new ParameterValue("a", ParameterType.Integer, "18446744073709551616").Value);
        Assert.Equal(new DateOnly(2026, 2, 3), new ParameterValue("a", ParameterType.Date, "2026-02-03").Value);
        Assert.Equal(new DateTime(2026, 2, 3, 4, 5, 6).AddMicroseconds(123456), new ParameterValue("a", ParameterType.DateTime, "2026-02-03T04:05:06.123456").Value);
        Assert.Null(new ParameterValue("a", ParameterType.Integer, null).Value);
    }

    [Fact]
    public void SqliteRefusesTheDigitsThatItWouldLose()
    {
        ValueProblem? Check(ParameterType type, string text) => SqliteDialect.Instance.Check(new("a", type, text));
        Assert.Null(Check(ParameterType.Decimal, "0.1"));
        Assert.Null(Check(ParameterType.Decimal, "-1234567.89"));
        Assert.Equal(ValueProblem.TooManyDigits, Check(ParameterType.Decimal, "1234567890123456.789"));
        Assert.Equal(ValueProblem.TooManyDigits, Check(ParameterType.Integer, "9223372036854775808"));
        Assert.Null(MySqlDialect.Instance.Check(new("a", ParameterType.Integer, "9223372036854775808")));
    }

    [Fact]
    public void AValueIsNotInItsText() => Assert.DoesNotContain("hidden", new ParameterValue("a", ParameterType.Text, "hidden").ToString());

    [Fact]
    public void ALongTextIsReadOnce()
    {
        // 10 MB. It would take minutes if it went back for each one.
        var sql = "SELECT 1 WHERE a IN (" + string.Join(", ", Enumerable.Repeat(":name, 'some text: :a'", 420_000)) + ")";
        var time = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(420_000, SqlParameters.Find(sql, PostgreSqlDialect.Instance.Syntax).Count);
        Assert.InRange(time.Elapsed.TotalSeconds, 0, 20);
    }
}
