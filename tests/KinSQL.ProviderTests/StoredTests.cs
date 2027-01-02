using System.Diagnostics;
using KinSQL.Core.Connections;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Shows routines, triggers, sequences and events without running or changing them. Every session here only reads.</summary>
public abstract partial class ProviderTests
{
    /// <summary>Makes a trigger that does nothing of interest.</summary>
    protected abstract Task MakeTrigger(string name, string table);

    private static readonly string[] OddNames = ["100% real", "a_b", "axb", "Mayúscula Ñandú", "it's", "\"both\"", "back`tick", "slash\\name", "日本語", "semi;colon -- x"];

    [Fact]
    public async Task ShowsATrigger()
    {
        await MakeTrigger("first_one", "t");
        await using var session = await Open();
        Assert.Contains(StoredKind.Trigger, session.StoredKinds);
        var trigger = Assert.Single(await session.ListStoredAsync(Schema, StoredKind.Trigger, Timeout));
        Assert.Equal(new(Schema, "first_one", StoredKind.Trigger, Table: "t"), trigger);
        var details = await session.InspectStoredAsync(trigger, Timeout);
        Assert.Equal(new(Schema, "t", ObjectKind.Table), details?.Table);
        Assert.StartsWith("CREATE ", details?.Sql);
        Assert.Contains("first_one", details?.Sql);
        // What is shown is all of it: it makes the same one.
        await Remake(session, trigger, $"DROP TRIGGER first_one{(Provider.Id == "postgresql" ? " ON t" : "")}");
        Assert.Null(await session.InspectStoredAsync(trigger with { Name = "second_one" }, Timeout));
        await StillWorks(session);
    }

    /// <summary>Drops something, makes it again with the SQL that was shown, and looks at it again.</summary>
    protected async Task Remake(SqlSession session, StoredObject item, string drop)
    {
        var before = await session.InspectStoredAsync(item, Timeout);
        Assert.NotNull(before?.Sql);
        await Admin(drop);
        Assert.Null(await session.InspectStoredAsync(item, Timeout));
        await Admin(before.Sql);
        var after = await session.InspectStoredAsync(item, Timeout);
        Assert.Equal(before.Sql, after?.Sql);
        static IEnumerable<StoredFact> Lasting(StoredDetails? details) => details!.Facts.Where(fact => fact.Kind is not (StoredFactKind.Created or StoredFactKind.Changed or StoredFactKind.LastValue or StoredFactKind.NextValue));
        Assert.Equal(Lasting(before), Lasting(after));
    }

    [Fact]
    public async Task ShowsATriggerWithAnyName()
    {
        await Admin($"CREATE TABLE {Quoted("odd table's %")} (id INT PRIMARY KEY, n INT)");
        foreach (var name in OddNames) await MakeTrigger(name, "odd table's %");
        await using var session = await Open();
        var all = await session.ListStoredAsync(Schema, StoredKind.Trigger, Timeout);
        Assert.Equal(OddNames.Order(StringComparer.Ordinal), all.Select(item => item.Name).Order(StringComparer.Ordinal));
        foreach (var name in OddNames)
        {
            var expected = new StoredObject(Schema, name, StoredKind.Trigger, Table: "odd table's %");
            Assert.Contains(expected, all);
            Assert.NotNull((await session.InspectStoredAsync(expected, Timeout))?.Sql);
            Assert.Equal((FoundKind.Trigger, expected), (await Search(session, name)).Select(item => (item.Kind, item.Stored!)).First());
        }
        Assert.Equal(["a_b"], (await Search(session, "A_B")).Select(item => item.Name));
    }

    [Fact]
    public async Task SaysThatAKindIsNotOfThisDatabase()
    {
        await using var session = await Open();
        var missing = Enum.GetValues<StoredKind>().Except(session.StoredKinds).ToList();
        Assert.NotEmpty(missing);
        // An empty list would say that there are none yet.
        foreach (var kind in missing) await Assert.ThrowsAsync<NotSupportedException>(() => session.ListStoredAsync(Schema, kind, Timeout));
        foreach (var kind in session.StoredKinds) Assert.DoesNotContain(await session.ListStoredAsync(Schema, kind, Timeout), item => item.Name != "change_it");
    }

    [Fact]
    public async Task CanStopReadingTheStoredObjects()
    {
        for (var i = 0; i < 150; i++) await MakeTrigger($"stop_{i}", "t");
        await using var session = await Open();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ListStoredAsync(Schema, StoredKind.Trigger, new CancellationToken(true)));
        var clock = Stopwatch.StartNew();
        var all = await session.ListStoredAsync(Schema, StoredKind.Trigger, Timeout);
        var whole = clock.Elapsed;
        for (var i = 0; i < 15; i++)
        {
            using var stop = new CancellationTokenSource();
            var reading = Task.Run(() => session.ListStoredAsync(Schema, StoredKind.Trigger, stop.Token), Timeout);
            await Task.Delay(whole * (i / 12.0), Timeout);
            await stop.CancelAsync();
            try
            {
                Assert.Equal(150, (await reading.WaitAsync(TimeSpan.FromSeconds(10), Timeout)).Count);
            }
            catch (OperationCanceledException)
            {
                // A part of them is never given as if it were all.
            }
            Assert.NotNull(await session.InspectStoredAsync(all[i], Timeout));
        }
        await StillWorks(session);
    }
}
