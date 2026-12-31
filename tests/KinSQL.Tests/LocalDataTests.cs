using KinSQL.Core.Connections;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

public sealed class LocalDataTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Finding.Delete(_folder);
    }

    [Fact]
    public void LeavesTheFileWhenItIsClosed()
    {
        using (var data = new LocalData(_folder))
        {
            data.Add(new("a", "Shop", "", "select 1", DateTimeOffset.UnixEpoch, TimeSpan.Zero, 1, "Complete"));
            data.KeepDrafts(["a", "b"]);
            // What was not closed until here is forgotten, and SQLite cannot close it either.
            GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        }
        // SQLite deletes this one when it really closes the file.
        Assert.False(File.Exists(Path.Combine(_folder, "kinsql.db-wal")));
    }

    [Fact]
    public void RemembersEverythingAfterClosing()
    {
        var profile = new Profile
        {
            Name = "Shop",
            Provider = "mysql",
            Host = "db",
            Port = 3306,
            User = "me",
            Database = "shop",
            Encryption = Encryption.Verified,
            Environment = DatabaseEnvironment.Production,
            Options = new() { Hops = [new() { Host = "jump", User = "me", Login = SshLogin.Agent }, new() { Host = "inside", Port = 2222, User = "me", KeyFile = "id" }], AuthorityFile = "ca.pem" }
        };
        using (var data = new LocalData(_folder))
        {
            data.Save(profile);
            data.Save(profile with { Name = "Shop 2" });
            data.Trust(new("jump", 22, "ssh-ed25519", "BBBB"));
            data.Trust(new("jump", 22, "ssh-ed25519", "AAAA"));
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
            Assert.Equivalent(new[] { profile with { Name = "Shop 2" } }, data.Profiles(), strict: true);
            Assert.Equal([new HostKey("jump", 22, "ssh-ed25519", "AAAA")], data.SshHosts());
            data.ForgetSshHost("jump", 22);
            Assert.Empty(data.SshHosts());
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
    public void OpensTheDataOfTheFirstVersion()
    {
        Directory.CreateDirectory(_folder);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_folder, "kinsql.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE connections (id TEXT PRIMARY KEY, name TEXT NOT NULL, provider TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL,
                    user TEXT NOT NULL, database TEXT NOT NULL, encryption TEXT NOT NULL, environment TEXT NOT NULL) STRICT;
                CREATE TABLE history (id INTEGER PRIMARY KEY, connection_id TEXT NOT NULL, connection TEXT NOT NULL, schema TEXT NOT NULL, text TEXT NOT NULL,
                    started INTEGER NOT NULL, milliseconds INTEGER NOT NULL, rows INTEGER NOT NULL, outcome TEXT NOT NULL) STRICT;
                INSERT INTO history VALUES (1, 'a', 'Old', '', 'select 1', 1, 5, 1, 'Complete');
                INSERT INTO connections VALUES ('a', 'Old', 'mysql', 'db', 3306, 'me', '', 'What', 'Is this');
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }
        using var data = new LocalData(_folder);
        var profile = Assert.Single(data.Profiles());
        Assert.Equal(("Old", 0), (profile.Name, profile.Options.Hops.Count));
        Assert.Null(profile.LastUsed);
        var entry = Assert.Single(data.History());
        Assert.Equal(("select 1", "", null), (entry.Text, entry.User, entry.FirstRow));
        // What is not understood is taken as the safest.
        Assert.Equal((Encryption.Verified, DatabaseEnvironment.Production), (profile.Encryption, profile.Environment));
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
