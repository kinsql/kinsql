using System.Diagnostics;
using System.Text;
using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using Xunit;

namespace KinSQL.Tests;

public class SqlScriptTests
{
    private static readonly SqlSyntax MySql = MySqlDialect.Instance.Syntax;
    private static readonly SqlSyntax Postgres = new() { EscapeStrings = true, DollarStrings = true, NestedComments = true, ReturnEndsComment = true };

    private static string[] Split(string sql, SqlSyntax syntax) => [.. SqlScript.Split(sql, syntax).Select(s => s.In(sql))];

    [Fact]
    public void SeparatesStatements()
    {
        Assert.Equal(["select 1", "select ';'", "select 3"], Split("select 1; -- a; b\nselect ';';;\n select 3 -- end;", MySql));
        const string quoted = "select \"a;b\", `c;d` # x;\n, 'it''s; \\'; '";
        Assert.Equal([quoted], Split(quoted + " ;", MySql));
        Assert.Empty(Split(" ; -- nothing\n ;", MySql));
    }

    [Fact]
    public void KnowsTheStringsAndCommentsOfPostgreSql()
    {
        Assert.Equal(["select $$a;b$$", "select $x$ $$;$x$", "select E'\\';'", "select 'a\\'", "select 2"],
            Split("select $$a;b$$; select $x$ $$;$x$; select E'\\';'; select 'a\\'; /* a /* ; */ ; */ select 2", Postgres));
        Assert.Equal(["select a$b$c", "select $1"], Split("select a$b$c; select $1", Postgres));
        // In PostgreSQL a carriage return also ends a comment.
        Assert.Equal(["select 1", "delete from t"], Split("select 1 -- x\r; delete from t", Postgres));
    }

    [Fact]
    public void KeepsARoutineTogether()
    {
        const string trigger = "create trigger a before insert on t for each row begin if new.a > 1 then set new.a = case when 1 then 2 else 3 end; end if; while x do set x = 1; end while; end";
        Assert.Equal([trigger, "select 1"], Split(trigger + "; select 1", MySql));
        const string atomic = "create function f() returns int begin atomic select 1; select case 1 when 1 then 2 end; end";
        Assert.Equal([atomic, "select 1"], Split(atomic + "; select 1", Postgres));
        const string block = "begin not atomic delete from t; delete from u; end";
        Assert.Equal([block, "select 1"], Split(block + "; select 1", MySql));
        Assert.Equal(["begin", "delete from t", "commit"], Split("begin; delete from t; commit;", MySql));
    }

    [Fact]
    public void FollowsTheDelimiterOfMySql()
    {
        const string sql = "select 1;\nDELIMITER $$\ncreate procedure p() begin select 1; select 2; end$$\ncreate procedure q() select 3 $$\ndelimiter ;\nselect 4; select 5";
        Assert.Equal(["select 1", "create procedure p() begin select 1; select 2; end", "create procedure q() select 3", "select 4", "select 5"], Split(sql, MySql));
    }

    [Fact]
    public void FindsTheStatementOfTheCaret()
    {
        const string sql = "select 1;  select 2;";
        var all = SqlScript.Split(sql, MySql);
        Assert.Equal("select 1", SqlScript.At(all, 0)?.In(sql));
        Assert.Equal("select 1", SqlScript.At(all, 9)?.In(sql));
        Assert.Equal("select 2", SqlScript.At(all, 11)?.In(sql));
        Assert.Equal("select 2", SqlScript.At(all, 20)?.In(sql));
        Assert.Null(SqlScript.At([], 0));
    }

    [Theory]
    [InlineData("select 'open")]
    [InlineData("select /* open")]
    [InlineData("select $a$ open")]
    [InlineData("`")]
    [InlineData("'\\")]
    [InlineData("1e+5.2.0x1e-3")]
    [InlineData("\ud83d ñ $ \0 @@a.b")]
    public void AcceptsAnyText(string sql)
    {
        foreach (var syntax in new[] { MySql, Postgres })
        {
            var scanner = new SqlScanner(sql, syntax);
            var end = 0;
            while (scanner.Next())
            {
                Assert.Equal(end, scanner.Start);
                Assert.True(scanner.End > scanner.Start);
                end = scanner.End;
            }
            Assert.Equal(sql.Length, end);
        }
    }

    [Fact]
    public void SeparatesALargeScriptQuickly()
    {
        var sql = new StringBuilder();
        while (sql.Length < 10_000_000) sql.Append("insert into orders (id, name) values (").Append(sql.Length).Append(", 'some text; with \\' everything');\n");
        var text = sql.ToString();
        var clock = Stopwatch.StartNew();
        var statements = SqlScript.Split(text, MySql);
        TestContext.Current.TestOutputHelper!.WriteLine($"{statements.Count} statements in {clock.ElapsedMilliseconds} ms");
        Assert.InRange(statements.Count, 100_000, 200_000);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 10_000);
    }

    [Fact]
    public void DoesNotTakeATableForARoutine()
    {
        const string table = "create table calendar (id int, event text, begin timestamptz, finish timestamptz)";
        Assert.Equal([table, "drop table old"], Split(table + "; drop table old;", Postgres));
        Assert.Equal(["alter table t add event int, add begin int", "select 1"], Split("alter table t add event int, add begin int; select 1", MySql));
    }

    [Fact]
    public void ReadsAFileInPieces()
    {
        const string sql = "select 1; -- a; b\nselect ';';;\nDELIMITER $$\ncreate procedure p() begin select 'a''b'; select 2; end$$\ndelimiter ;\n/*!40101 set a = 1 */;\ninsert into t values ('x\\'y');\nselect 5";
        var expected = Split(sql, MySql);
        Assert.Equal(6, expected.Length);
        for (var size = 1; size < sql.Length; size++)
        {
            string delimiter = ";", rest = sql[size..];
            var (text, position) = (sql[..size], 0);
            var found = new List<string>();
            while (true)
            {
                if (SqlScript.TryNext(text, MySql, ref delimiter, ref position, rest.Length == 0, out var statement)) found.Add(statement.In(text));
                else if (rest.Length == 0) break;
                else
                {
                    var next = Math.Min(size, rest.Length);
                    (text, position, rest) = (text[position..] + rest[..next], 0, rest[next..]);
                }
            }
            Assert.Equal(expected, found);
        }
    }
}
