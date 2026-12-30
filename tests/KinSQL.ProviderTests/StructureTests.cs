using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Structure;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>What a table has, and how it changes.</summary>
public abstract partial class ProviderTests
{
    private TableWriter Tables => Provider.Tables;
    private SchemaObject Table(string name) => new(Schema, name, ObjectKind.Table);

    private TableDraft Orders => new(Schema, "orders",
    [
        new("id", Tables.KeyType, false, IsPrimary: true, IsAuto: true, Comment: HasComments ? "The number" : ""),
        new("t_id", Tables.KeyType == "INTEGER" ? "INTEGER" : "int", false),
        new("Total amount", "decimal(12,2)", false, "0"),
        new("state", "varchar(20)", true, "'it''s new'"),
        new("made", Provider.Id == "postgresql" ? "timestamptz" : "datetime", false, "CURRENT_TIMESTAMP"),
    ])
    {
        Comment = HasComments ? "What was \\ sold" : "",
        ForeignKeys = [new(Provider.IsFile ? "" : "orders_t_fk", ["t_id"], new(Schema, "t", ["id"], "NO ACTION", "CASCADE"))],
        Indexes = [new("orders_state", [new("state"), new("made", IsDescending: true)]), new("orders_t", [new("t_id")])],
    };

    [Fact]
    public async Task MakesATableAndSaysWhatItHas()
    {
        await using var session = await OpenToWrite();
        await session.ChangeAsync(Tables.Create(Orders), Tables.ChangesTogether, Timeout);
        await Admin("CREATE VIEW sold AS SELECT id, state FROM orders");
        await Admin("CREATE TABLE order_lines (id INT PRIMARY KEY, order_id " + (Provider.IsFile ? "INTEGER" : "BIGINT") + " NOT NULL, FOREIGN KEY (order_id) REFERENCES orders (id))");

        var orders = await session.InspectAsync(Table("orders"), Timeout);
        Assert.Equal(Orders.Columns.Select(column => column.Name), orders.Columns.Select(column => column.Name));
        Assert.Equal([true, false, false, false, false], orders.Columns.Select(column => column.IsAuto));
        Assert.Equal([false, false, false, true, false], orders.Columns.Select(column => column.IsNullable));
        Assert.StartsWith("'it''s new'", orders.Columns[3].Default);
        Assert.Null(orders.Columns[1].Default);
        Assert.Equal(Orders.Comment, orders.Comment);
        Assert.Equal(Orders.Columns[0].Comment, orders.Columns[0].Comment);

        var index = Assert.Single(orders.Indexes, index => index.Name == "orders_state");
        Assert.Equal([new("state"), new("made", IsDescending: Provider.Id != "mysql" || !session.ServerVersion.StartsWith("MySQL 5"))], index.Parts);
        Assert.False(index.IsUnique || index.IsPrimary || index.IsOfConstraint);
        // In SQLite the key is the row itself.
        Assert.Equal(!Provider.IsFile, orders.Indexes.Any(i => i.IsPrimary));

        Assert.Equal(["id"], Assert.Single(orders.Constraints, constraint => constraint.Kind == ConstraintKind.Primary).Columns);
        var foreign = Assert.Single(orders.Constraints, constraint => constraint.Kind == ConstraintKind.Foreign);
        Assert.Equal(["t_id"], foreign.Columns);
        Assert.Equal((Schema, "t", "id", "NO ACTION", "CASCADE"), (foreign.Target!.Schema, foreign.Target.Table, Assert.Single(foreign.Target.Columns), foreign.Target.OnUpdate.Replace("RESTRICT", "NO ACTION"), foreign.Target.OnDelete));
        Assert.StartsWith("FOREIGN KEY", foreign.Definition);

        Assert.Equal([new(Schema, "sold", ObjectKind.View)], orders.Dependents);
        Assert.Equal([Table("order_lines")], orders.ReferencedBy);
        var view = await session.InspectAsync(new(Schema, "sold", ObjectKind.View), Timeout);
        Assert.Equal([Table("orders")], view.DependsOn);
        Assert.Equal(["id", "state"], view.Columns.Select(column => column.Name));
        await StillWorks(session);
    }

    [Fact]
    public async Task FiltersTheRowsOfATable()
    {
        await Admin($"CREATE TABLE things (id INT PRIMARY KEY, name VARCHAR(40), price DECIMAL(10,2), made {(Provider.Id == "postgresql" ? "timestamp" : "datetime")})");
        await Admin("INSERT INTO things VALUES (1, '100% cotton', 9.5, '2026-01-01 10:00:00'), (2, '100 grams', 20, '2026-02-01 10:00:00'), (3, 'a_b', 30.25, '2026-03-01 10:00:00'), (4, 'AXB', NULL, NULL), (5, 'it''s \"new\"', -1, '2026-03-01 10:00:00')");
        await using var session = await Open();
        var table = await session.InspectAsync(Table("things"), Timeout);

        await Finds("1", new RowFilter("id", FilterKind.Equal, "1"));
        await Finds("2,3,4,5", new RowFilter("id", FilterKind.NotEqual, "1"));
        await Finds("2,3", new RowFilter("price", FilterKind.Greater, "9.5"));
        await Finds("1,2,3", new RowFilter("price", FilterKind.GreaterOrEqual, "9.5"));
        await Finds("1,5", new RowFilter("price", FilterKind.Less, "20"));
        await Finds("1,2,5", new RowFilter("price", FilterKind.LessOrEqual, "20"));
        // What means something in LIKE is only text here, and capitals are the same.
        await Finds("1", new RowFilter("name", FilterKind.Contains, "100%"));
        await Finds("3", new RowFilter("name", FilterKind.StartsWith, "A_B"));
        await Finds("1,2", new RowFilter("name", FilterKind.StartsWith, "100"));
        await Finds("2", new RowFilter("id", FilterKind.StartsWith, "2"));
        await Finds("1,3", new RowFilter("id", FilterKind.OneOf, "1, 3, 9"));
        await Finds("4", new RowFilter("price", FilterKind.IsNull));
        await Finds("1,2,3,5", new RowFilter("price", FilterKind.IsNotNull));
        await Finds("5", new RowFilter("name", FilterKind.Equal, "it's \"new\""));
        await Finds("3,5", new RowFilter("made", FilterKind.Equal, "2026-03-01 10:00:00"));
        await Finds("3", new RowFilter("made", FilterKind.Greater, "2026-01-15"), new RowFilter("price", FilterKind.Greater, "25"));
        await Finds("", new RowFilter("name", FilterKind.Equal, "x' OR '1'='1"));

        var sorted = await Run(session, TableRows.Select(Provider.Dialect, Tables.NameOf(Schema, "things"), table.Columns, [new("made", FilterKind.IsNotNull)], new("made", true), ["id"], 2));
        Assert.Equal(["3", "5"], sorted.Rows.Select(row => row[0]));
        var second = await Run(session, TableRows.Select(Provider.Dialect, Tables.NameOf(Schema, "things"), table.Columns, [], null, ["id"], 2, 2));
        Assert.Equal(["3", "4"], second.Rows.Select(row => row[0]));

        async Task Finds(string ids, params RowFilter[] filters)
        {
            var (outcome, rows, _) = await Run(session, TableRows.Select(Provider.Dialect, Tables.NameOf(Schema, "things"), table.Columns, filters, null, ["id"], 100));
            Assert.Equal(QueryOutcome.Complete, outcome);
            Assert.Equal(ids, string.Join(',', rows.Select(row => row[0])));
        }
    }

    [Fact]
    public async Task WritesATableThatIsTheSame()
    {
        await using var session = await OpenToWrite();
        await session.ChangeAsync(Tables.Create(Orders), Tables.ChangesTogether, Timeout);
        await Admin("CREATE VIEW sold AS SELECT id, state FROM orders WHERE state <> 'a;b'");
        foreach (var item in new[] { Table("orders"), new(Schema, "sold", ObjectKind.View) })
        {
            var before = await session.DefineAsync(item, Timeout);
            Assert.NotEmpty(before);
            if (item.Name == "sold") await session.ChangeAsync(Tables.ReplaceView(Schema, "sold", before[0].Sql), Tables.ChangesTogether, Timeout);
            else
            {
                await Admin("DROP VIEW sold");
                await session.ChangeAsync([Tables.Drop(Schema, "orders", false), .. before.Where(part => part.Kind != DefinitionKind.Grant).Select(part => part.Sql)], Tables.ChangesTogether, Timeout);
                await Admin("CREATE VIEW sold AS SELECT id, state FROM orders WHERE state <> 'a;b'");
            }
            Assert.Equal(before, await session.DefineAsync(item, Timeout));
        }
    }

    [Fact]
    public async Task ChangesColumns()
    {
        await using var session = await OpenToWrite();
        await session.ChangeAsync(Tables.Create(Orders), Tables.ChangesTogether, Timeout);
        await Admin("INSERT INTO orders (t_id, state) VALUES (1, '12')");
        async Task Change(string name, Func<ColumnDraft, ColumnDraft> change)
        {
            var old = (await session.InspectAsync(Table("orders"), Timeout)).Columns.Single(column => column.Name == name);
            var statements = Tables.ChangeColumn(Schema, "orders", old, change(new(old.Name, old.Type, old.IsNullable, old.Default ?? "", old.Comment)));
            Assert.NotEmpty(statements);
            await session.ChangeAsync(statements, Tables.ChangesTogether, Timeout);
        }
        await Change("state", column => column with { Name = "Its state" });
        await session.ChangeAsync(Tables.AddColumn(Schema, "orders", new("extra", "varchar(10)", true, "'e'", HasComments ? "More" : "")), Tables.ChangesTogether, Timeout);
        await session.ChangeAsync([Tables.DropColumn(Schema, "orders", "Total amount")], Tables.ChangesTogether, Timeout);
        var orders = await session.InspectAsync(Table("orders"), Timeout);
        Assert.Equal(["id", "t_id", "Its state", "made", "extra"], orders.Columns.Select(column => column.Name));
        Assert.StartsWith("'it''s new'", orders.Columns[2].Default);
        Assert.Equal(HasComments ? "More" : "", orders.Columns[4].Comment);
        Assert.Empty(Tables.ChangeColumn(Schema, "orders", orders.Columns[3], new(orders.Columns[3].Name, orders.Columns[3].Type, orders.Columns[3].IsNullable, orders.Columns[3].Default ?? "")));
        if (!Tables.ChangesColumns) return;

        await Change("Its state", column => column with { Name = "code", Type = "bigint", IsNullable = false, Default = "7", Comment = "It's a number" });
        await Change("made", column => column with { Default = "" });
        orders = await session.InspectAsync(Table("orders"), Timeout);
        Assert.Equal(("code", false, "7", "It's a number"), (orders.Columns[2].Name, orders.Columns[2].IsNullable, orders.Columns[2].Default!.Trim('\''), orders.Columns[2].Comment));
        Assert.StartsWith("bigint", orders.Columns[2].Type);
        Assert.Null(orders.Columns[3].Default);
        Assert.Equal(12, await Count("SELECT code FROM orders"));

        await session.ChangeAsync([Tables.AddCheck(Schema, "orders", "code_check", "code > 0"), Tables.AddUnique(Schema, "orders", "code_once", ["code", "t_id"])], Tables.ChangesTogether, Timeout);
        orders = await session.InspectAsync(Table("orders"), Timeout);
        Assert.Contains(orders.Constraints, constraint => constraint is { Kind: ConstraintKind.Unique, Name: "code_once" });
        var mustCheck = !session.ServerVersion.StartsWith("MySQL 5");
        if (mustCheck) Assert.Equal(["code"], Assert.Single(orders.Constraints, constraint => constraint is { Kind: ConstraintKind.Check, Name: "code_check" }).Columns);
        await session.ChangeAsync([.. orders.Constraints.Where(constraint => constraint.Name.StartsWith("code_") || constraint.Kind == ConstraintKind.Foreign).Select(constraint => Tables.DropConstraint(Schema, "orders", constraint)),
            Tables.DropIndex(Schema, "orders", "orders_state"), Tables.CommentTable(Schema, "orders", "")], Tables.ChangesTogether, Timeout);
        orders = await session.InspectAsync(Table("orders"), Timeout);
        Assert.Equal(ConstraintKind.Primary, Assert.Single(orders.Constraints).Kind);
        Assert.Equal("", orders.Comment);
        Assert.DoesNotContain(orders.Indexes, index => index.Name == "orders_state");
    }

    [Fact]
    public async Task SaysHowManyChangesWereSaved()
    {
        await using var session = await OpenToWrite();
        var failed = await Assert.ThrowsAsync<ChangeFailedException>(() => session.ChangeAsync(["CREATE TABLE one (a INT)", "CREATE TABLE t (a INT)", "CREATE TABLE three (a INT)"], Tables.ChangesTogether, Timeout));
        Assert.Equal((1, Tables.ChangesTogether ? 0 : 1), (failed.Index, failed.Saved));
        Assert.Equal(Tables.ChangesTogether ? [Table("t")] : [Table("one"), Table("t")], await session.ListObjectsAsync(Schema, Timeout));
        Assert.Equal(TransactionState.None, session.Transaction);
        await using var reading = await Open();
        await Assert.ThrowsAnyAsync<Exception>(() => reading.ChangeAsync(["CREATE TABLE four (a INT)"], true, Timeout));
        await StillWorks(session);
    }

    [Fact]
    public async Task DropsATableAndWhatNeedsIt()
    {
        await Admin("CREATE VIEW seen AS SELECT * FROM t");
        await using var session = await OpenToWrite();
        if (Tables.TracksViews)
        {
            await Assert.ThrowsAsync<ChangeFailedException>(() => session.ChangeAsync([Tables.Drop(Schema, "t", false)], true, Timeout));
            Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
        }
        await session.ChangeAsync([Tables.Drop(Schema, "t", false, withDependents: Tables.TracksViews)], Tables.ChangesTogether, Timeout);
        Assert.DoesNotContain(Table("t"), await session.ListObjectsAsync(Schema, Timeout));
    }
}
