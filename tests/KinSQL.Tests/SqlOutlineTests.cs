using System.Text;
using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using Xunit;

namespace KinSQL.Tests;

public class SqlOutlineTests
{
    private static readonly SqlSyntax Syntax = PostgreSqlDialect.Instance.Syntax;

    [Fact]
    public void FindsWhatHasSeveralLines()
    {
        const string sql = "select 1; /* a\nb */ select 'c\nd'; -- e\nselect $$\nf$$";
        var outline = SqlOutline.Read(sql, Syntax);
        Assert.Equal(3, outline.Statements.Count);
        Assert.True(outline.Covers(sql.IndexOf('b'), out var end, out var kind));
        Assert.Equal((sql.IndexOf("*/", StringComparison.Ordinal) + 2, TokenKind.Comment), (end, kind));
        Assert.True(outline.Covers(sql.IndexOf("d'", StringComparison.Ordinal), out _, out kind));
        Assert.Equal(TokenKind.String, kind);
        Assert.True(outline.Covers(sql.IndexOf('f'), out _, out _));
        Assert.False(outline.Covers(sql.IndexOf("select $", StringComparison.Ordinal), out _, out _));
        Assert.False(outline.Covers(0, out _, out _));
    }

    [Fact]
    public void FollowsChangesUntilItIsReadAgain()
    {
        const string first = "select 1;\n", second = "select '2\n2';\n", third = "select 3";
        const string sql = first + second + third;
        foreach (var (offset, removed, text) in new[] { (0, 0, "-- a\n"), (3, 2, ""), (first.Length + 2, 0, "abc"), (first.Length, 0, "x"), (sql.Length, 0, "0") })
        {
            var outline = SqlOutline.Read(sql, Syntax);
            outline.Move(offset, removed, text.Length);
            var changed = sql.Remove(offset, removed).Insert(offset, text);
            var last = outline.Statements[2];
            Assert.StartsWith("select 3", changed.Substring(last.Start, last.Length));
            Assert.True(outline.Covers(changed.IndexOf("2';", StringComparison.Ordinal), out _, out _));
        }
        var whole = SqlOutline.Read(sql, Syntax);
        whole.Move(0, sql.Length, 0);
        Assert.All(whole.Statements, statement => Assert.Equal((0, 0), (statement.Start, statement.Length)));
    }

    [Theory]
    [InlineData("update users set `UserPassword` = 'x1' where id = 1", "update users set `UserPassword` = '***' where id = 1")]
    [InlineData("alter user a identified by 'x1'", "alter user a identified by '***'")]
    [InlineData("alter user a identified with sha2 by 'x1' require ssl", "alter user a identified with sha2 by '***' require ssl")]
    [InlineData("set password for a = password('x1')", "set password for a = password('***')")]
    [InlineData("create role a password 'x1' valid until '2027'", "create role a password '***' valid until '2027'")]
    [InlineData("select * from dblink('host=a password=x1', 'select 1')", "select * from dblink('***', 'select 1')")]
    [InlineData("create subscription s connection 'postgres://a:x1@b/c' publication p", "create subscription s connection '***' publication p")]
    [InlineData("-- alter user a identified by 'x1'\nselect 1", "/* *** */\nselect 1")]
    [InlineData("select password from t; select 'a'", "select password from t; select 'a'")]
    [InlineData("select 'a' from t", "select 'a' from t")]
    public void HidesPasswords(string sql, string expected)
    {
        Assert.Equal(expected, SqlSecrets.Hide(sql, Syntax));
        Assert.DoesNotContain("x1", SqlSecrets.Hide(sql, MySqlDialect.Instance.Syntax));
    }

    [Fact]
    public void ReadsALongScriptFast()
    {
        var sql = new StringBuilder();
        while (sql.Length < 10_000_000) sql.Append("insert into orders (id, name) values (1, 'some text');\n");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var outline = SqlOutline.Read(sql.ToString(), Syntax);
        outline.Move(0, 0, 1);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"{clock.Elapsed}");
        Assert.Equal(sql.Length / 55, outline.Statements.Count);
    }

    [Fact]
    public void HidesTheValuesOfARowWithAPassword()
    {
        var syntax = MySqlDialect.Instance.Syntax;
        Assert.Equal("INSERT INTO users (id, a, b, c, d, e, f, `Password`) VALUES ('***', '***', '***')",
            SqlSecrets.HideValues("INSERT INTO users (id, a, b, c, d, e, f, `Password`) VALUES (1, 'a', 'x1')", syntax));
        Assert.Equal("INSERT INTO users (id) VALUES (1)", SqlSecrets.HideValues("INSERT INTO users (id) VALUES (1)", syntax));
    }
}
