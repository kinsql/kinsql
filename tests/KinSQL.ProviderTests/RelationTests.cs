using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>From a row to the ones that a foreign key joins to it, in both directions.</summary>
public abstract partial class ProviderTests
{
    private string Q(string name) => Provider.Dialect.Quote(name);

    /// <summary>Follows a key from the first row that meets the condition.</summary>
    /// <returns>The first column of the rows that are found, or why nothing is looked for.</returns>
    protected async Task<string> Follow(SqlSession session, SchemaObject from, RowLink link, string where)
    {
        var (source, target) = (await session.InspectAsync(from, Timeout), await session.InspectAsync(link.Target, Timeout));
        var run = session.Start($"SELECT * FROM {Tables.NameOf(from.Schema, from.Name)} WHERE {where}");
        using var store = await run.Store;
        await Ends(run, QueryOutcome.Complete);
        Assert.True(store!.TryRead(0, out var row));
        var (values, problem, column) = link.Read(Provider.Dialect, row, store.Columns);
        if (problem != LinkProblem.None) return $"{problem} {column}";
        (var filters, problem, column) = link.Find(Provider.Dialect, values, source, target);
        if (problem != LinkProblem.None) return $"{problem} {column}".Trim();
        var (outcome, rows, found) = await Run(session, TableRows.Select(Provider.Dialect, Tables.NameOf(link.Target.Schema, link.Target.Name), target.Columns, filters, null, [target.Columns[0].Name], 100));
        Assert.True(outcome == QueryOutcome.Complete, found.Error?.ToString());
        return string.Join(',', rows.Select(cells => cells[0]));
    }

    protected async Task<RowLink> OnlyLink(SqlSession session, SchemaObject table) => Assert.Single(RowLink.Of(await session.InspectAsync(table, Timeout)));
    protected async Task<RowLink> OnlyReferring(SqlSession session, SchemaObject table) => Assert.Single(await session.ListReferringAsync(table, Timeout));

    [Fact]
    public async Task FollowsAKeyOfSeveralColumnsWithAnyName()
    {
        // It refers to a unique key that is not the primary one, and the columns are in another order in each table.
        var (parent, child) = (Table("pa rent \"ñ\" `x`"), Table("hijo's 漢"));
        await Admin($"CREATE TABLE {Q(parent.Name)} (id INT PRIMARY KEY, {Q("Ñ \"n\"")} BIGINT NOT NULL, {Q("A b")} VARCHAR(60) NOT NULL, UNIQUE ({Q("A b")}, {Q("Ñ \"n\"")}))");
        await Admin($"CREATE TABLE {Q(child.Name)} (id INT PRIMARY KEY, {Q("Ref n")} BIGINT, {Q("ref`A")} VARCHAR(60), FOREIGN KEY ({Q("ref`A")}, {Q("Ref n")}) REFERENCES {Q(parent.Name)} ({Q("A b")}, {Q("Ñ \"n\"")}))");
        var text = Provider.Dialect.Literal("O'Lucía 漢字 👩‍👩‍👧 \\ % _ \"x\"", false, "varchar(60)");
        await Admin($"INSERT INTO {Q(parent.Name)} VALUES (1, 9007199254740992, {text}), (2, 9007199254740993, {text}), (3, 9007199254740993, 'other')");
        await Admin($"INSERT INTO {Q(child.Name)} VALUES (10, 9007199254740993, {text}), (11, 9007199254740993, {text}), (12, 9007199254740992, {text}), (13, NULL, {text}), (14, 9007199254740993, NULL), (15, NULL, NULL)");
        await using var session = await Open();

        var link = await OnlyLink(session, child);
        Assert.Equal(parent, link.Target);
        Assert.Equal("ref`A,Ref n > A b,Ñ \"n\" False", ColumnsOf(link));
        Assert.Equal("2", await Follow(session, child, link, "id = 10"));
        Assert.Equal("1", await Follow(session, child, link, "id = 12"));
        // One NULL is enough to refer to nothing.
        Assert.Equal("HasNull Ref n", await Follow(session, child, link, "id = 13"));
        Assert.Equal("HasNull ref`A", await Follow(session, child, link, "id = 14"));
        Assert.Equal("HasNull ref`A", await Follow(session, child, link, "id = 15"));

        var referring = await OnlyReferring(session, parent);
        Assert.Equal(child, referring.Target);
        Assert.Equal("A b,Ñ \"n\" > ref`A,Ref n True", ColumnsOf(referring));
        Assert.Equal("10,11", await Follow(session, parent, referring, "id = 2"));
        Assert.Equal("12", await Follow(session, parent, referring, "id = 1"));
        Assert.Equal("", await Follow(session, parent, referring, "id = 3"));
        Assert.Empty(await session.ListReferringAsync(child, Timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ListReferringAsync(parent, new CancellationToken(true)));
        await StillWorks(session);

        static string ColumnsOf(RowLink link) => $"{string.Join(',', link.From)} > {string.Join(',', link.To)} {link.IsReferring}";
    }

    [Fact]
    public async Task FollowsAKeyToItsOwnTableAndSeveralOfOneColumn()
    {
        await Admin("CREATE TABLE people (id INT PRIMARY KEY, boss INT, FOREIGN KEY (boss) REFERENCES people (id))");
        await Admin("INSERT INTO people VALUES (1, NULL), (2, 1), (3, 1), (4, 3)");
        await Admin("CREATE TABLE staff (id INT PRIMARY KEY, FOREIGN KEY (id) REFERENCES people (id), FOREIGN KEY (id) REFERENCES t (id))");
        await Admin("INSERT INTO staff VALUES (1)");
        await using var session = await Open();
        var boss = await OnlyLink(session, Table("people"));
        Assert.Equal("3", await Follow(session, Table("people"), boss, "id = 4"));
        Assert.Equal("HasNull boss", await Follow(session, Table("people"), boss, "id = 1"));

        var referring = await session.ListReferringAsync(Table("people"), Timeout);
        Assert.Equal(["people", "staff"], referring.Select(link => link.Target.Name));
        Assert.Equal("2,3", await Follow(session, Table("people"), referring[0], "id = 1"));
        Assert.Equal("1", await Follow(session, Table("people"), referring[1], "id = 1"));

        var both = RowLink.Of(await session.InspectAsync(Table("staff"), Timeout));
        Assert.Equal(["people", "t"], both.Select(link => link.Target.Name).Order());
        foreach (var link in both) Assert.Equal("1", await Follow(session, Table("staff"), link, "id = 1"));
    }

    [Fact]
    public async Task AKeyIsFollowedOnlyIfAllOfItIsInTheRow()
    {
        await Admin("CREATE TABLE uses (id INT PRIMARY KEY, t_id INT, FOREIGN KEY (t_id) REFERENCES t (id))");
        await Admin("INSERT INTO uses VALUES (1, 1)");
        await using var session = await Open();
        var link = await OnlyLink(session, Table("uses"));
        Assert.Equal("NotShown gone", await Follow(session, Table("uses"), link with { From = ["gone"] }, "id = 1"));
        var (source, target) = (await session.InspectAsync(Table("uses"), Timeout), await session.InspectAsync(Table("t"), Timeout));
        Assert.Equal(LinkProblem.NoTarget, link.Find(Provider.Dialect, [new("1"u8.ToArray())], source, target with { Columns = [] }).Problem);
        // It is not a value of the table, but what was put in the place of what could not be read.
        Assert.Equal(LinkProblem.NotExact, link.Find(Provider.Dialect, [new("a\uFFFD"u8.ToArray())], source, target).Problem);
    }

    /// <summary>For each type, two values that are almost the same. Each one finds only its own rows, in both directions.</summary>
    protected async Task FindsExactly(params (string Type, string First, string Second)[] kinds)
    {
        for (var i = 0; i < kinds.Length; i++)
        {
            var (type, first, second) = kinds[i];
            await Admin($"CREATE TABLE p_{i} (id INT PRIMARY KEY, k {type} NOT NULL, UNIQUE (k))");
            await Admin($"CREATE TABLE c_{i} (id INT PRIMARY KEY, k {type}, FOREIGN KEY (k) REFERENCES p_{i} (k))");
            await Admin($"INSERT INTO p_{i} VALUES (1, {first}), (2, {second})");
            await Admin($"INSERT INTO c_{i} VALUES (11, {first}), (12, {first}), (21, {second})");
        }
        await using var session = await Open();
        for (var i = 0; i < kinds.Length; i++)
        {
            var (link, referring) = (await OnlyLink(session, Table($"c_{i}")), await OnlyReferring(session, Table($"p_{i}")));
            var found = string.Join(" | ", await Follow(session, Table($"c_{i}"), link, "id = 11"), await Follow(session, Table($"c_{i}"), link, "id = 21"), await Follow(session, Table($"p_{i}"), referring, "id = 1"), await Follow(session, Table($"p_{i}"), referring, "id = 2"));
            Assert.Equal($"{kinds[i].Type}: 1 | 2 | 11,12 | 21", $"{kinds[i].Type}: {found}");
        }
    }
}
