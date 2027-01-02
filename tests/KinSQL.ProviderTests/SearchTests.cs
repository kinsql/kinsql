using System.Diagnostics;
using KinSQL.Core.Connections;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Finds tables, columns, keys and indexes without having seen them before.</summary>
public abstract partial class ProviderTests
{
    private string Quoted(string name) => Provider.Dialect.Quote(name);

    /// <summary>In a server with other databases, only what the test made.</summary>
    private async Task<List<FoundObject>> Search(SqlSession session, string text) =>
        [.. (await session.SearchAsync(text, 0, 1000, Timeout)).Items.Where(item => item.Owner.Schema == Schema)];

    private FoundObject Found(string table, FoundKind kind, string name, ObjectKind owner = ObjectKind.Table) => new(new(Schema, table, owner), kind, name);

    [Fact]
    public async Task FindsObjectsByAPartOfTheirName()
    {
        await Admin("CREATE TABLE zebra_herds (id INT PRIMARY KEY, zebra INT, mother INT, tag VARCHAR(20), CONSTRAINT own_zebra_tag UNIQUE (tag), CONSTRAINT zebra_mother FOREIGN KEY (mother) REFERENCES zebra_herds (id))");
        await Admin("CREATE INDEX by_zebra ON zebra_herds (zebra, tag)");
        await Admin("CREATE VIEW my_zebras AS SELECT id AS zebra_id FROM zebra_herds");
        await using var session = await Open();

        List<FoundObject> expected =
        [
            Found("zebra_herds", FoundKind.Column, "zebra"),
            Found("zebra_herds", FoundKind.Table, "zebra_herds"),
            Found("my_zebras", FoundKind.Column, "zebra_id", ObjectKind.View),
            Found("zebra_herds", FoundKind.ForeignKey, "zebra_mother"),
            Found("my_zebras", FoundKind.View, "my_zebras", ObjectKind.View),
            Found("zebra_herds", FoundKind.UniqueKey, "own_zebra_tag"),
            Found("zebra_herds", FoundKind.Index, "by_zebra"),
        ];
        // SQLite does not say the names of the keys.
        if (Provider.IsFile) expected.RemoveAll(item => item.Kind is FoundKind.ForeignKey or FoundKind.UniqueKey);
        var found = await Search(session, "zebra");
        // MySQL makes an index for each foreign key that has none, with its name. PostgreSQL gives a name to the primary key.
        found.RemoveAll(item => item is { Kind: FoundKind.Index, Name: "zebra_mother" } or { Kind: FoundKind.PrimaryKey });
        Assert.Equal(expected, found);
        Assert.Equal(expected[0], (await Search(session, "ZEBRA"))[0]);
        Assert.Equal(expected[1], (await Search(session, "bra_herd"))[0]);
        Assert.Empty(await Search(session, "zebras_herd"));
        if (!Provider.IsFile) Assert.Contains(await Search(session, Provider.Id == "mysql" ? "PRIMARY" : "zebra_herds_pkey"), item => item.Kind == FoundKind.PrimaryKey && item.Owner.Name == "zebra_herds");
        await StillWorks(session);
    }

    [Fact]
    public async Task FindsNamesWithAnyLetter()
    {
        string[] names = ["100% real", "a_b", "axb", "Mayúscula Ñandú", "it's", "\"both\"", "back`tick", "slash\\name", "日本語", "semi;colon -- x"];
        await Admin($"CREATE TABLE {Quoted("odd table's")} (id INT PRIMARY KEY, {string.Join(", ", names.Select(name => $"{Quoted(name)} INT"))})");
        await using var session = await Open();
        foreach (var name in names) Assert.Equal(Found("odd table's", FoundKind.Column, name), (await Search(session, name))[0]);

        // What means something in a pattern is only a letter here.
        Assert.Equal(["100% real"], (await Search(session, "%")).Select(item => item.Name));
        Assert.Equal(["a_b"], (await Search(session, "A_B")).Select(item => item.Name));
        Assert.Equal(["slash\\name"], (await Search(session, "\\")).Select(item => item.Name));
        Assert.Equal(["it's", "odd table's"], (await Search(session, "'")).Where(item => item.Kind != FoundKind.PrimaryKey).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Select(item => item.Name));
        // Also the letters with accents are the same in capitals.
        Assert.Equal(["Mayúscula Ñandú"], (await Search(session, "MAYÚSCULA ñANDÚ")).Select(item => item.Name));
        Assert.Equal(names.Length + 1, (await session.InspectAsync((await Search(session, "ODD table"))[0].Owner, Timeout)).Columns.Count);
    }

    [Fact]
    public async Task GivesTheResultsByPages()
    {
        // No other test has this name.
        var mark = "p" + Guid.NewGuid().ToString("N")[..10];
        for (var i = 0; i < 4; i++) await Admin($"CREATE TABLE {mark}_{i} (id INT PRIMARY KEY, x_{mark} INT, y_{mark} INT, {(i == 3 ? mark : "z")} INT)");
        await using var session = await Open();
        var all = (await session.SearchAsync(mark, 0, 100, Timeout)).Items;
        // The exact one, the four tables, and two columns in each one. PostgreSQL gives names to the primary keys too.
        Assert.Equal((Provider.Id == "postgresql" ? 4 : 0) + 13, all.Count);
        Assert.Equal((FoundKind.Column, mark), (all[0].Kind, all[0].Name));
        Assert.Equal(Enumerable.Range(0, 4).Select(i => $"{mark}_{i}"), all.Skip(1).Take(4).Select(item => item.Name));

        var pages = new List<FoundObject>();
        for (var more = true; more;)
        {
            var page = await session.SearchAsync(mark, pages.Count, 5, Timeout);
            Assert.InRange(page.Items.Count, 1, 5);
            pages.AddRange(page.Items);
            more = page.HasMore;
            Assert.Equal(pages.Count < all.Count, more);
        }
        Assert.Equal(all, pages);
        // There is nothing after a page that is exactly full.
        Assert.False((await session.SearchAsync(mark, 0, all.Count, Timeout)).HasMore);
    }

    [Fact]
    public async Task CanStopASearch()
    {
        await Admin(string.Join("; ", Enumerable.Range(0, 60).Select(i => $"CREATE TABLE stop_{i} (id INT PRIMARY KEY, {string.Join(", ", Enumerable.Range(0, 40).Select(c => $"stop_{i}_{c} INT"))})")));
        await using var session = await Open();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SearchAsync("stop", 0, 50, new CancellationToken(true)));
        var clock = Stopwatch.StartNew();
        await session.SearchAsync("stop", 0, 50, Timeout);
        var whole = clock.Elapsed;
        var stopped = 0;
        // At any moment of it, also when it is about to end.
        for (var i = 0; i < 25; i++)
        {
            using var stop = new CancellationTokenSource();
            var search = Task.Run(() => session.SearchAsync("stop", 0, 50, stop.Token), Timeout);
            await Task.Delay(whole * (i / 20.0), Timeout);
            await stop.CancelAsync();
            try
            {
                Assert.Equal(50, (await search.WaitAsync(TimeSpan.FromSeconds(10), Timeout)).Items.Count);
            }
            catch (OperationCanceledException)
            {
                stopped++;
            }
            // The next one is not the one that was stopped.
            Assert.Equal("stop_7", (await Search(session, "stop_7"))[0].Name);
        }
        Assert.True(stopped > 0);
        await StillWorks(session);
    }
}
