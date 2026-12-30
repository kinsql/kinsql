using KinSQL.Provider.MySql;
using Xunit;

namespace KinSQL.Tests;

public class ReadOnlyRuleTests
{
    [Theory]
    [InlineData("select * from orders limit 1000000")]
    [InlineData("  SELECT 1 ; ")]
    [InlineData("select 1; -- the end")]
    [InlineData("/* a; b */ select 1")]
    [InlineData("-- delete from orders;\nselect 1")]
    [InlineData("select 'a;b', \"c;d\", `e;f` from t")]
    [InlineData("select 'it''s; ok'")]
    [InlineData("(select 1) union (select 2)")]
    [InlineData("with a as (select 1) select * from a")]
    [InlineData("show tables")]
    [InlineData("explain select 1")]
    [InlineData("select 'into outfile'")]
    [InlineData("select 1--1")]
    public void Allows(string sql) => Assert.Null(MySqlDialect.Instance.RefuseToRead(sql));

    [Theory]
    [InlineData("")]
    [InlineData(" ; ")]
    [InlineData("-- only a comment")]
    [InlineData("delete from orders")]
    [InlineData("select 1; delete from orders")]
    [InlineData("commit; drop table orders")]
    [InlineData("select 1;;drop table orders")]
    [InlineData("select 1 /*! ; drop table orders */")]
    [InlineData("select 1 /*M! ; drop table orders */")]
    [InlineData("/*!50000 drop table orders */")]
    [InlineData("set session transaction read write")]
    [InlineData("kill 5")]
    [InlineData("call something()")]
    [InlineData("begin not atomic delete from orders; end")]
    [InlineData("analyze delete from orders")]
    [InlineData("select * from orders into outfile '/tmp/a'")]
    [InlineData("select * from orders into /* x */ dumpfile '/tmp/a'")]
    [InlineData("select * from orders for update")]
    [InlineData("select * from orders lock in  share mode")]
    [InlineData("select '\\'; drop table orders; -- '")] // two statements if a backslash does not escape
    [InlineData("select '\\''; drop table orders; -- '")] // two if it does
    [InlineData("select 1 --\u007f ' \n; drop table orders -- '")]
    [InlineData("select 1\0; drop table orders")]
    public void Refuses(string sql) => Assert.NotNull(MySqlDialect.Instance.RefuseToRead(sql));
}
