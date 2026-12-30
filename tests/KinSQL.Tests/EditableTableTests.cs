using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using KinSQL.Provider.Sqlite;
using Xunit;

namespace KinSQL.Tests;

public class EditableTableTests
{
    private static readonly TableInfo Users = new(
        [new("id", "bigint", false, null, false), new("name", "varchar(20)", true, null, false), new("user", "text", true, null, false),
         new("code", "varchar(9)", false, null, false), new("full", "text", true, null, true)],
        [new("code", false, ["code"]), new("PRIMARY", true, ["id"])]);

    private static ResultColumn[] Header(string names) => [.. names.Split(',').Select(name => new ResultColumn(name, "", false))];

    private static Task<(EditableTable? Table, NotEditableReason Reason)> Find(string sql, string header, SqlDialect? dialect = null, TableInfo? table = null) =>
        EditableTable.FindAsync(sql, dialect ?? PostgreSqlDialect.Instance, _ => Task.FromResult<string?>("shop"), Header(header),
            (schema, name) => Task.FromResult(name == "users" && schema is "shop" or "public" ? table ?? Users : new TableInfo([], [])));

    [Theory]
    [InlineData("select * from users", "id,name,user,code,full", "id,name,user,code,full")]
    [InlineData("select u.* from shop.users as u where id > 5 order by name limit 10;", "id,name,user,code,full", "id,name,user,code,full")]
    [InlineData("select id, name as n, u.\"code\" c, upper(name), 1 from users u", "id,n,c,upper,?column?", "id,name,code,,")]
    [InlineData("select ID, id, name from USERS", "id,id,name", "id,,name")]
    [InlineData("select id, user, u.user from users u", "id,user,user", "id,,user")] // the first one is a function
    [InlineData("select id, name from users where exists (select 1 from a join b on true group by c)", "id,name", "id,name")]
    [InlineData("select code, name from users", "code,name", "code,name")]
    [InlineData("select id, 'name' from users", "id,name", "id,")]
    public async Task KnowsWhereEachCellComesFrom(string sql, string header, string expected)
    {
        var (table, _) = await Find(sql, header);
        Assert.NotNull(table);
        Assert.Equal(expected, string.Join(',', table.Columns.Select(column => column?.Name)));
    }

    [Theory]
    [InlineData("select * from users, orders", "id,name,user,code,full")]
    [InlineData("select u.* from users u join orders o on true", "id,name,user,code,full")]
    [InlineData("select distinct id from users", "id")]
    [InlineData("select id from users group by id", "id")]
    [InlineData("select id from users union select 1", "id")]
    [InlineData("select id from (select 1 id) users", "id")]
    [InlineData("with users as (select 1 id) select id from users", "id")]
    [InlineData("select * from users", "id,name")]
    [InlineData("select id as n from users", "id")] // the header is not the one of the text
    [InlineData("select id from other.users", "id")]
    [InlineData("select id from \"USERS\"", "id")]
    [InlineData("select id from f(1)", "id")]
    [InlineData("table users", "id,name,user,code,full")]
    public async Task DoesNotGuess(string sql, string header) => Assert.Equal((null, NotEditableReason.NotOneTable), await Find(sql, header));

    [Fact]
    public async Task NeedsAKey()
    {
        Assert.Equal(NotEditableReason.KeyNotShown, (await Find("select name from users", "name")).Reason);
        Assert.Equal(NotEditableReason.NoKey, (await Find("select * from users", "id,name,user,code,full", table: Users with { Keys = [] })).Reason);
        Assert.Equal(NotEditableReason.CannotUndo, (await Find("select * from users", "id,name,user,code,full", table: Users with { CanUndo = false })).Reason);
        Assert.Equal([0], (await Find("select * from users", "id,name,user,code,full")).Table!.Key);
        Assert.Equal([0], (await Find("select code from users", "code")).Table!.Key);
        Assert.False((await Find("select * from users", "id,name,user,code,full")).Table!.CanEdit(4));
    }

    [Fact]
    public async Task WritesTheSqlThatIsShown()
    {
        var writer = new RowWriter();
        writer.Text("7");
        writer.Null();
        var row = new RowView(writer.Row.ToArray());
        var table = (await Find("select id, name from users", "id,name")).Table!;
        var update = table.Update(row, new Dictionary<int, string?> { [1] = @"it's \ ""new""" });
        Assert.Equal("""UPDATE shop.users SET name = 'it''s \ "new"' WHERE id = 7""", update.Sql);
        Assert.Equal("SELECT id, name FROM shop.users WHERE id = 7 FOR UPDATE", update.Check);
        Assert.Equal("DELETE FROM shop.users WHERE id = 7", table.Delete(row).Sql);
        Assert.Equal("INSERT INTO shop.users (id, name) VALUES ('1; drop', NULL)", table.Insert(new Dictionary<int, string?> { [1] = null, [0] = "1; drop" }).Sql);
        Assert.Equal("INSERT INTO shop.users DEFAULT VALUES", table.Insert(new Dictionary<int, string?>()).Sql);
        writer.Clear();
        writer.Null();
        writer.Null();
        Assert.False(table.HasKey(new RowView(writer.Row.ToArray())));
    }

    [Theory]
    [InlineData("my", "a\\'b", "varchar(9)", "'a\\\\''b'")]
    [InlineData("my", "12.50", "decimal(9,2)", "12.50")]
    [InlineData("my", "1e3", "decimal(9,2)", "'1e3'")]
    [InlineData("my", "1 or 1", "int(11)", "'1 or 1'")]
    [InlineData("my", "0x00ff", "blob", "X'00ff'")]
    [InlineData("pg", "a\\'b", "text", "'a\\''b'")]
    [InlineData("pg", "0.1", "real", "'0.1'")]
    [InlineData("pg", "0x00ff", "bytea", "'\\x00ff'")]
    [InlineData("lite", "5", "", "5")]
    [InlineData("lite", "5", "TEXT", "'5'")]
    [InlineData("lite", "a\0b", "TEXT", "CAST(X'610062' AS TEXT)")]
    [InlineData("lite", "text", "BLOB", "'text'")]
    public void WritesValues(string name, string value, string type, string expected)
    {
        SqlDialect dialect = name switch { "my" => MySqlDialect.Instance, "pg" => PostgreSqlDialect.Instance, _ => SqliteDialect.Instance };
        Assert.Equal(expected, dialect.Literal(value, dialect.IsBinary(type, value), type));
    }

    [Theory]
    [InlineData("00ff")]
    [InlineData("0x0")]
    [InlineData("0x'); drop")]
    public void RefusesWrongBytes(string value) => Assert.Throws<FormatException>(() => MySqlDialect.Instance.Literal(value, true, "blob"));
}
