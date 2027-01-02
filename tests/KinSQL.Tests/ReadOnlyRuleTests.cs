using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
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

    [Theory]
    [InlineData("select 'a\\'")]
    [InlineData("select E'\\'; drop table a; --'")]
    [InlineData("select $$; drop table a$$")]
    [InlineData("/* a /* b */ ; drop table a */ select 1")]
    [InlineData("table orders")]
    [InlineData("select \"for\", 'pg_terminate_backend' from t")]
    [InlineData("select u \"a name\" from t")]
    [InlineData("select u&\"b\" from t")]
    public void AllowsInPostgreSql(string sql) => Assert.Null(PostgreSqlDialect.Instance.RefuseToRead(sql));

    [Theory]
    [InlineData("select 'a\\'; drop table a; --'")]
    [InlineData("select 1 -- x\r; drop table a")]
    [InlineData("select 1 # x\n; drop table a")]
    [InlineData("/* a /* b */ select 1; */ drop table a")]
    [InlineData("copy t to program 'rm x'")]
    [InlineData("do $$ begin delete from t; end $$")]
    [InlineData("begin")]
    [InlineData("select pg_catalog . \"pg_terminate_backend\" (1)")]
    [InlineData("select lo_export(1, 'x')")]
    [InlineData("select query_to_xml('select pg_terminate_backend(1)', true, true, '')")]
    [InlineData("select * from ts_stat('select to_tsvector(pg_terminate_backend(1)::text)')")]
    [InlineData("select U&\"pg\\005fterminate_backend\"(1)")]
    [InlineData("select u&\"pg!005fterminate_backend\" uescape '!' (1)")]
    [InlineData("select * from t for no key update")]
    public void RefusesInPostgreSql(string sql) => Assert.NotNull(PostgreSqlDialect.Instance.RefuseToRead(sql));

    [Theory]
    [InlineData("select [a;b], `c;d`, \"e;f\" from t")]
    [InlineData("pragma table_info('t')")]
    [InlineData("pragma main.index_list(t)")]
    [InlineData("pragma journal_mode")]
    [InlineData("explain query plan select 1")]
    public void AllowsInSqlite(string sql) => Assert.Null(SqliteDialect.Instance.RefuseToRead(sql));

    [Theory]
    [InlineData("pragma query_only = 0")]
    [InlineData("pragma query_only(0)")]
    [InlineData("pragma writable_schema")]
    [InlineData("pragma table_info = 1")]
    [InlineData("pragma")]
    [InlineData("attach 'a.db' as a")]
    [InlineData("vacuum into 'a.db'")]
    [InlineData("select load_extension('a')")]
    [InlineData("select [a]; drop table t")]
    public void RefusesInSqlite(string sql) => Assert.NotNull(SqliteDialect.Instance.RefuseToRead(sql));
}
