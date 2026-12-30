using System.Text;
using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using KinSQL.ProviderTests;
using Xunit;

namespace KinSQL.Tests;

/// <summary>Connects to a real server through a real tunnel, and looks for the passwords in everything that was written.</summary>
[Collection("window")]
public sealed class ConnectingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task AsksOnceAndWritesNoPassword()
    {
        var server = TestServer.From("KINSQL_TEST_MYSQL");
        var ssh = Environment.GetEnvironmentVariable("KINSQL_TEST_SSH")?.Split(';');
        if (server == null || ssh == null) Assert.Skip("There is no KINSQL_TEST_MYSQL and KINSQL_TEST_SSH");
        var profile = new Profile
        {
            Name = "Through",
            Provider = "mysql",
            Host = "127.0.0.1",
            Port = server.Port,
            User = server.User,
            Encryption = Encryption.Required,
            Options = new() { Hops = [new() { Host = ssh[0], Port = int.Parse(ssh[1]), User = ssh[2], KeyFile = Path.Combine(ssh[3], "locked") }] },
        };
        var secrets = new FakeSecrets();
        await HeadlessApp.Ui.Dispatch(async () =>
        {
            using (var data = new LocalData(_folder)) data.Save(profile);
            var person = new Person { Passwords = { ["password"] = "Wr0ng-Password", ["ssh0"] = "kinsql-test" } };
            var model = new MainModel(new LocalData(_folder), secrets, person);
            var connection = model.Connections[0];

            person.Accepts = false;
            Assert.False(await model.ConnectAsync(connection));
            Assert.Contains("SHA256:", Assert.Single(person.Questions));
            Assert.False(connection.IsConnected);

            person.Accepts = true;
            Assert.False(await model.ConnectAsync(connection));
            Assert.DoesNotContain("Wr0ng", person.Problems[^1]);
            Assert.Empty(secrets.Saved);

            person.Passwords["password"] = server.Password;
            Assert.True(await model.ConnectAsync(connection));
            Assert.True(connection.IsEncrypted);
            Assert.Equal(["password", "ssh0"], secrets.Saved.Keys.Select(name => name.Split('/')[1]).Order());
            var tab = model.Open(connection, "", "select 1");
            await tab.RunAllAsync();
            Assert.Equal(1, tab.Results[0].Store!.RowCount);

            // The program that makes copies also goes through the tunnel.
            var maker = connection.Provider.Backups;
            var program = maker.Choose(await ToolProcess.FindAsync(maker.Programs(false), "", maker.UsualFolders), connection.ServerVersion);
            if (program != null)
            {
                var path = Path.Combine(_folder, "copy.sql");
                var settings = await connection.SettingsAsync("", false, TestContext.Current.CancellationToken);
                await maker.CreateAsync(new(path, BackupContent.All, BackupFormat.Sql, "kinsql_test_tunnel", []), settings, program, null, null, TestContext.Current.CancellationToken);
                Assert.Contains("CREATE TABLE", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
            }
            await model.CloseAsync();

            // The next time nothing is asked.
            var later = new Person();
            model = new MainModel(new LocalData(_folder), secrets, later);
            Assert.True(await model.ConnectAsync(model.Connections[0]));
            Assert.Empty(later.Questions);
            Assert.Empty(later.Asked);

            // The key of the server is another one.
            await model.DisconnectAsync(model.Connections[0]);
            await model.ForgetSshHostsAsync(model.Connections[0]);
            await model.CloseAsync();
            using (var data = new LocalData(_folder)) data.Trust(new(ssh[0], int.Parse(ssh[1]), "ssh-ed25519", "AAAAC3NzaC1lZDI1NTE5AAAAIA=="));
            var warned = new Person { Passwords = { ["password"] = server.Password, ["ssh0"] = "kinsql-test" } };
            model = new MainModel(new LocalData(_folder), secrets, warned);
            Assert.False(await model.ConnectAsync(model.Connections[0]));
            Assert.Empty(warned.Questions);
            Assert.Contains(ssh[0], warned.Problems[0]);
            await model.DeleteConnectionAsync(model.Connections[0]);
            Assert.Empty(secrets.Saved);
            await model.CloseAsync();
            return true;
        }, TestContext.Current.CancellationToken);

        foreach (var file in Directory.GetFiles(_folder))
        {
            var written = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
            Assert.DoesNotContain(server.Password, written);
            Assert.DoesNotContain("Wr0ng", written);
        }
    }
}
