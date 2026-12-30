using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using Xunit;

namespace KinSQL.Tests;

public class SqlContextTests
{
    /// <summary>The caret is where the text has a |.</summary>
    private static SqlContext Read(string sql, SqlDialect? dialect = null)
    {
        var caret = sql.IndexOf('|');
        return SqlContext.Read(sql.Remove(caret, 1), caret, (dialect ?? PostgreSqlDialect.Instance).Syntax);
    }

    [Theory]
    [InlineData("select |", SqlPlace.Expression, "")]
    [InlineData("sel|", SqlPlace.Expression, "sel")]
    [InlineData("select * from |", SqlPlace.Table, "")]
    [InlineData("select * from or|", SqlPlace.Table, "or")]
    [InlineData("select * from orders o, cu|", SqlPlace.Table, "cu")]
    [InlineData("select a, | from orders", SqlPlace.Expression, "")]
    [InlineData("select * from orders where a in (1, |", SqlPlace.Expression, "")]
    [InlineData("select * from orders join |", SqlPlace.Table, "")]
    [InlineData("select 'a |", SqlPlace.Nothing, "")]
    [InlineData("select 1 -- a|", SqlPlace.Nothing, "")]
    [InlineData("select 'a'|", SqlPlace.Expression, "")]
    [InlineData("select 12|", SqlPlace.Nothing, "")]
    [InlineData("select * from \"Or|", SqlPlace.Table, "Or")]
    [InlineData("|", SqlPlace.Expression, "")]
    public void KnowsWhereTheCaretIs(string sql, SqlPlace place, string prefix)
    {
        var context = Read(sql);
        Assert.Equal((place, prefix), (context.Place, context.Prefix));
    }

    [Theory]
    [InlineData("select o.| from orders o", "o", "")]
    [InlineData("select o.na| from orders o", "o", "na")]
    [InlineData("select * from public.or|", "public", "or")]
    [InlineData("select \"My table\".|", "My table", "")]
    [InlineData("select a.b.|", "a/b", "")]
    public void KnowsWhatIsBeforeTheDot(string sql, string qualifier, string prefix)
    {
        var context = Read(sql);
        Assert.Equal(SqlPlace.Member, context.Place);
        Assert.Equal(qualifier, string.Join('/', context.Qualifier));
        Assert.Equal(prefix, context.Prefix);
    }

    [Theory]
    [InlineData("select | from orders", "orders")]
    [InlineData("select | from orders o, shop.customers as c where 1", "orders o, shop.customers c")]
    [InlineData("select | from orders left join lines l on l.a = orders.a join products using (b)", "orders, lines l, products")]
    [InlineData("update orders set |", "orders")]
    [InlineData("insert into orders (|)", "orders")]
    [InlineData("delete from orders where |", "orders")]
    [InlineData("select | from (select * from inside i) x, other", "inside i")]
    [InlineData("select | from generate_series(1, 2) g join orders on true", "orders")]
    [InlineData("select |", "")]
    [InlineData("select | from", "")]
    public void FindsTheTables(string sql, string tables) => Assert.Equal(tables, string.Join(", ",
        Read(sql).Tables.Select(t => $"{(t.Schema.Length > 0 ? t.Schema + "." : "")}{t.Name} {t.Alias}".TrimEnd())));

    [Fact]
    public void WritesQuotesOnlyWhereTheyAreNeeded()
    {
        Assert.Equal("orders_2", PostgreSqlDialect.Instance.Write("orders_2"));
        Assert.Equal("\"Orders\"", PostgreSqlDialect.Instance.Write("Orders"));
        Assert.Equal("\"order\"", PostgreSqlDialect.Instance.Write("order"));
        Assert.Equal("`a``b`", MySqlDialect.Instance.Write("a`b"));
        Assert.Equal("`2a`", MySqlDialect.Instance.Write("2a"));
        Assert.Equal("``", MySqlDialect.Instance.Write(""));
    }
}
