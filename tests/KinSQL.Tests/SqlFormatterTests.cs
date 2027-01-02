using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using Xunit;

namespace KinSQL.Tests;

public sealed class SqlFormatterTests
{
    private static string Format(string sql, WordCase words = WordCase.Upper) => SqlFormatter.Format(sql, PostgreSqlDialect.Instance, 2, words);

    [Fact]
    public void PutsEachClauseInItsLine() => Assert.Equal("""
        SELECT
          c.name,
          sum(o.total) AS sold
        FROM shop.customers AS c
        LEFT JOIN shop.orders AS o ON o.customer_id = c.id
        WHERE o.total >= 20.5
          AND (c.city = 'Cali' OR c.city IS NULL)
          AND o.day BETWEEN '2026-01-01' AND '2026-12-31'
        GROUP BY c.name
        ORDER BY sold DESC
        LIMIT 100;
        """.ReplaceLineEndings("\n"), Format("select c.name, sum(o.total) as sold from shop.customers as c left join shop.orders as o on o.customer_id=c.id where o.total>=20.5 and (c.city='Cali' or c.city is null) " +
            "and o.day between '2026-01-01' and '2026-12-31' group by c.name order by sold desc limit 100;"));

    [Fact]
    public void TheNamesOfTheParametersStayAsTheyAre() => Assert.Equal("""
        SELECT a
        FROM t
        WHERE a >= :from
          AND b = :Select::text
        LIMIT :limit
        """.ReplaceLineEndings("\n"), Format("select a from t where a >= :from and b = :Select::text limit :limit"));

    [Fact]
    public void KeepsWhatIsInsideAnotherQuery() => Assert.Equal("""
        WITH big AS (
          SELECT id
          FROM orders
          WHERE total > 100
        )
        SELECT count(*)
        FROM big
        """.ReplaceLineEndings("\n"), Format("with big as (select id from orders where total > 100) select count(*) from big"));

    [Theory]
    [InlineData("select a::text, b->>'x', -1, a - -1, $1, x[1] from t where a @> '{1}' -- the end\nand b", false)]
    [InlineData("select 'It''s  two   spaces', \"Mixed Name\" from \"T\"", false)]
    [InlineData("insert into t (a, b) values (1, 'x'), (2, $$ a  b $$) on conflict (a) do update set b = excluded.b returning a", false)]
    [InlineData("select /*! straight_join */ `a b`, @x := 1, left(a, 2) from t # comment\nwhere a = 0x1F for update", true)]
    [InlineData("update t set a = case when b > 1 then 'x' else 'y' end, c = 2 where id in (select id from u)", true)]
    public void ChangesOnlySpacesAndTheCaseOfTheWords(string sql, bool isMySql)
    {
        SqlDialect dialect = isMySql ? MySqlDialect.Instance : PostgreSqlDialect.Instance;
        var formatted = SqlFormatter.Format(sql, dialect);
        Assert.NotEqual(sql, formatted);
        Assert.Equal(Pieces(sql, dialect), Pieces(formatted, dialect));
        // Twice is the same as once.
        Assert.Equal(formatted, SqlFormatter.Format(formatted, dialect));
    }

    private static List<string> Pieces(string sql, SqlDialect dialect)
    {
        var pieces = new List<string>();
        var scanner = new SqlScanner(sql, dialect.Syntax);
        while (scanner.Next())
        {
            if (scanner.Kind != TokenKind.Space) pieces.Add(scanner.Kind == TokenKind.Word ? scanner.Text.ToString().ToLowerInvariant() : scanner.Text.ToString().TrimEnd());
        }
        return pieces;
    }

    [Fact]
    public void LeavesRoutinesAsTheyAre()
    {
        const string sql = "create function f() returns int as $$ begin return   1; end $$ language plpgsql";
        Assert.Equal(sql, Format(sql));
    }

    [Fact]
    public void WritesTheWordsAsTheUserWants()
    {
        Assert.Equal("select 1\nfrom t", Format("SELECT 1 From t", WordCase.Lower));
        Assert.Equal("SELECT 1\nFrom t", Format("SELECT 1 From t", WordCase.AsWritten));
    }

    [Fact]
    public void KeepsTheCaseOfNamesThatAreAlsoWords() =>
        Assert.Equal("SELECT\n  status,\n  user.offset\nFROM status AS end\nJOIN user ON end.date = user.key", SqlFormatter.Format("select status, user.offset from status as end join user on end.date = user.key", MySqlDialect.Instance));

    [Fact]
    public void FormatsOnlyWhatItUnderstands()
    {
        // A statement that is not understood does not stop the others.
        Assert.Equal("SELECT 1;\n-- note\ncreate table  t(a int);\nSELECT 2", Format("select 1;\n-- note\ncreate table  t(a int);\nselect 2"));
    }
}
