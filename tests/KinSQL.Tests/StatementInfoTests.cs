using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
using Xunit;

namespace KinSQL.Tests;

public class StatementInfoTests
{
    private static SqlDialect Dialect(string name) => name switch { "my" => MySqlDialect.Instance, "pg" => PostgreSqlDialect.Instance, _ => SqliteDialect.Instance };

    [Theory]
    [InlineData("my", "select 1", StatementKind.Read)]
    [InlineData("my", "begin", StatementKind.Begin)]
    [InlineData("my", "start transaction;", StatementKind.Begin)]
    [InlineData("pg", "BEGIN WORK", StatementKind.Begin)]
    [InlineData("pg", "/* now */ commit -- it", StatementKind.Commit)]
    [InlineData("pg", "end", StatementKind.Commit)]
    [InlineData("my", "rollback work", StatementKind.Rollback)]
    [InlineData("lite", "begin transaction", StatementKind.Begin)]
    [InlineData("my", "insert into t values (1)", StatementKind.Write)]
    [InlineData("my", "select 1 from t for update", StatementKind.Write)]
    [InlineData("my", "what is this", StatementKind.Write)]
    [InlineData("my", "begin not atomic delete from t; end", StatementKind.Write)]
    public void KnowsWhatItIs(string dialect, string sql, StatementKind kind)
    {
        var info = Dialect(dialect).Classify(sql);
        Assert.Null(info.Refusal);
        Assert.Equal(kind, info.Kind);
    }

    [Theory]
    [InlineData("my", "", RefusalReason.Empty)]
    [InlineData("my", "delete from t; delete from u", RefusalReason.SeveralStatements)]
    [InlineData("my", "commit and chain", RefusalReason.TransactionControl)]
    [InlineData("my", "commit /*! and chain */", RefusalReason.TransactionControl)]
    [InlineData("my", "rollback to a", RefusalReason.TransactionControl)]
    [InlineData("my", "start transaction read only", RefusalReason.TransactionControl)]
    [InlineData("my", "savepoint a", RefusalReason.TransactionControl)]
    [InlineData("my", "xa start 'a'", RefusalReason.TransactionControl)]
    [InlineData("my", "set autocommit = 0", RefusalReason.TransactionControl)]
    [InlineData("my", "set session transaction read write", RefusalReason.TransactionControl)]
    [InlineData("my", "lock tables t write", RefusalReason.NotSupported)]
    [InlineData("pg", "prepare transaction 'a'", RefusalReason.TransactionControl)]
    [InlineData("pg", "set default_transaction_read_only = off", RefusalReason.TransactionControl)]
    [InlineData("pg", "copy t from stdin", RefusalReason.NotSupported)]
    [InlineData("lite", "begin immediate", RefusalReason.TransactionControl)]
    public void RefusesWhatCannotBeFollowed(string dialect, string sql, RefusalReason reason) =>
        Assert.Equal(reason, Dialect(dialect).Classify(sql).Refusal?.Reason);

    [Theory]
    [InlineData("delete from t", true)]
    [InlineData("delete from t where id = 1", false)]
    [InlineData("update t set a = (select b from c where d = 1)", true)]
    [InlineData("update t set a = 1 where id = 1", false)]
    [InlineData("with a as (select 1 where true) delete from t", true)]
    [InlineData("insert into t values (1) on duplicate key update a = 1", false)]
    [InlineData("drop table t", true)]
    [InlineData("truncate t", true)]
    [InlineData("alter table t drop column a", true)]
    [InlineData("alter table t add column a int", false)]
    [InlineData("/*! delete from t where 1 */", true)]
    [InlineData("create or replace table t (a int)", true)]
    [InlineData("create or replace view t as select 1", false)]
    [InlineData("alter table t truncate partition p", true)]
    public void WarnsAboutBroadChanges(string sql, bool isBroad) => Assert.Equal(isBroad, MySqlDialect.Instance.Classify(sql).IsBroad);

    [Theory]
    [InlineData("my", "create table t (a int)", true, false)]
    [InlineData("my", "create temporary table t (a int)", false, true)]
    [InlineData("my", "insert into t values (1)", false, false)]
    [InlineData("my", "set password = 'x'", true, true)]
    [InlineData("my", "use shop", false, true)]
    [InlineData("my", "call p()", false, true)]
    [InlineData("my", "/*!40101 set names utf8 */", true, true)]
    [InlineData("pg", "create table t (a int)", false, false)]
    [InlineData("pg", "set search_path = a", false, true)]
    [InlineData("pg", "select set_config('search_path', 'a', false)", false, true)]
    [InlineData("my", "select get_lock('a', 1)", false, true)]
    public void KnowsWhatItLeaves(string dialect, string sql, bool commits, bool leavesState)
    {
        var info = Dialect(dialect).Classify(sql);
        Assert.Equal((commits, leavesState), (info.Commits, info.LeavesState));
    }

    [Theory]
    [InlineData("with a as (select 1) delete from t", StatementKind.Write)]
    [InlineData("with a as (select 1) update t set b = 1", StatementKind.Write)]
    [InlineData("with a as (select replace(b, 'x', 'y') from t) select insert(b, 1, 1, 'z') from a", StatementKind.Read)]
    public void KnowsWhatStartsLikeARead(string sql, StatementKind kind) => Assert.Equal(kind, MySqlDialect.Instance.Classify(sql).Kind);
}
