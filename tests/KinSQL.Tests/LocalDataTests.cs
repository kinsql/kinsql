using KinSQL.Core.Connections;
using KinSQL.Desktop.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

public sealed class LocalDataTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void RemembersEverythingAfterClosing()
    {
        var profile = new Profile { Name = "Shop", Provider = "mysql", Host = "db", Port = 3306, User = "me", Database = "shop", Encryption = Encryption.Verified, Environment = DatabaseEnvironment.Production };
        using (var data = new LocalData(_folder))
        {
            data.Save(profile);
            data.Save(profile with { Name = "Shop 2" });
            data.Save(new Draft("a", profile.Id, "shop", "Query 1", "select 'ñ😀'", 3));
            data.Save(new Draft("b", "", "", "Query 2", "select 2", 0));
            data.Save(new Draft("c", "", "", "Query 3", "select 3", 0));
            data.KeepDrafts(["b", "a"]);
            data.Save(new SavedQuery("q", "Daily", profile.Id, "select 1"));
            data.Add(new(profile.Id, "Shop", "", "select 1", DateTimeOffset.UnixEpoch, TimeSpan.FromSeconds(2), 5, "Complete"));
            data.Add(new(profile.Id, "Shop", "", "select 100% of_it", DateTimeOffset.UnixEpoch, TimeSpan.Zero, 0, "Failed"));
        }
        using (var data = new LocalData(_folder))
        {
            Assert.Equal([profile with { Name = "Shop 2" }], data.Profiles());
            Assert.Equal(["b", "a"], data.Drafts().Select(draft => draft.Id));
            Assert.Equal("select 'ñ😀'", data.Drafts()[1].Text);
            Assert.Equal("Daily", Assert.Single(data.SavedQueries()).Name);
            Assert.Equal(["select 100% of_it", "select 1"], data.History().Select(entry => entry.Text));
            Assert.Equal(TimeSpan.FromSeconds(2), data.History("SELECT 1")[1].Elapsed);
            Assert.Single(data.History("% OF_"));
            data.DeleteProfile(profile.Id);
            data.DeleteSavedQuery("q");
            data.ClearHistory();
            Assert.Empty(data.Profiles());
            Assert.Empty(data.SavedQueries());
            Assert.Empty(data.History());
        }
    }

    [Fact]
    public void OnlyOneWindowHasTheTabs()
    {
        using var first = new LocalData(_folder);
        first.Save(new Draft("a", "", "", "Query 1", "select 1", 0));
        using var second = new LocalData(_folder);
        Assert.True(first.OwnsTabs);
        Assert.False(second.OwnsTabs);
        Assert.Empty(second.Drafts());
        second.KeepDrafts([]);
        second.Save(new Draft("b", "", "", "Query 2", "select 2", 0));
        Assert.Equal("a", Assert.Single(first.Drafts()).Id);
    }

    [Fact]
    public void DoesNotTouchDataOfALaterVersion()
    {
        new LocalData(_folder).Dispose();
        var path = Path.Combine(_folder, "kinsql.db");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999";
            command.ExecuteNonQuery();
        }
        Assert.Throws<NewerDataException>(() => new LocalData(_folder));
        File.WriteAllText(path, "this is not a database, and it is long enough to look like one");
        Assert.Throws<SqliteException>(() => new LocalData(_folder));
        Assert.StartsWith("this is not", File.ReadAllText(path));
    }
}
