using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using Xunit;

namespace KinSQL.Tests;

public sealed class ConnectionProfileTests
{
    [Fact]
    public void ReadsTheConnectionsOfOtherPrograms()
    {
        var dbeaver = ConnectionFiles.Parse("""
            {"folders":{},"connections":{
              "a":{"provider":"postgresql","name":"Shop","configuration":{"host":"db","port":"6432","database":"shop","user":"me","type":"test",
                "handlers":{"ssh_tunnel":{"type":"TUNNEL","enabled":true,"user":"deploy","properties":{"host":"bastion","port":2222,"authType":"PUBLIC_KEY","keyPath":"/k"}}}}},
              "b":{"provider":"mariadb","name":"Old","configuration":{"host":"old","port":"3306","type":"dev"}},
              "c":{"provider":"oracle","name":"No","configuration":{"host":"o"}},
              "d":{"provider":"sqlite","name":"","configuration":{"database":"/data/a.db"}}}}
            """);
        Assert.Equal(1, dbeaver.Skipped);
        Assert.Equal([("Shop", "db", 6432, DatabaseEnvironment.Staging), ("Old", "old", 3306, DatabaseEnvironment.Development), ("a.db", "", 0, DatabaseEnvironment.Production)],
            dbeaver.Profiles.Select(p => (p.Name, p.Host, p.Port, p.Environment)));
        Assert.Equal(new SshHop { Host = "bastion", Port = 2222, User = "deploy", KeyFile = "/k" }, Assert.Single(dbeaver.Profiles[0].Options.Hops));

        var pgAdmin = Assert.Single(ConnectionFiles.Parse("""{"Servers":{"1":{"Name":"Main","Group":"S","Host":"db","Port":5433,"MaintenanceDB":"postgres","Username":"me"}}}""").Profiles);
        Assert.Equal(("Main", 5433, "me", "postgres"), (pgAdmin.Name, pgAdmin.Port, pgAdmin.User, pgAdmin.Database));

        var workbench = Assert.Single(ConnectionFiles.Parse("""
            <?xml version="1.0"?><data><value type="list"><value type="object" struct-name="db.mgmt.Connection" id="1">
              <value type="dict" key="parameterValues"><value type="string" key="hostName">db</value><value type="int" key="port">3307</value><value type="string" key="userName">me</value>
              <value type="string" key="sshHost">jump:2200</value><value type="string" key="sshUserName">you</value><value type="string" key="sshKeyFile"></value></value>
              <value type="string" key="name">Local</value></value></value></data>
            """).Profiles);
        Assert.Equal(("Local", "mysql", 3307), (workbench.Name, workbench.Provider, workbench.Port));
        Assert.Equal(("jump", 2200, SshLogin.Password), (workbench.Options.Hops[0].Host, workbench.Options.Hops[0].Port, workbench.Options.Hops[0].Login));

        var services = ConnectionFiles.Parse("# mine\n[one]\nhost=db\nport=5433\nuser=me\ndbname=shop\nsslmode=verify-ca\n\n[two]\nhost=other\n").Profiles;
        Assert.Equal([("one", "db", 5433, Encryption.Authority), ("two", "other", 5432, Encryption.Verified)], services.Select(p => (p.Name, p.Host, p.Port, p.Encryption)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{}")]
    [InlineData("{\"connections\":[1]}")]
    [InlineData("<a/>")]
    [InlineData("<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///c:/windows/win.ini\">]><a>&b;</a>")]
    public void RefusesWhatIsNotAFileOfConnections(string text) => Assert.Throws<FormatException>(() => ConnectionFiles.Parse(text));

    [Fact]
    public void KeepsASecretOnlyForItsServer()
    {
        var hop = new SshHop { Host = "jump", User = "me" };
        var profile = new Profile { Provider = "mysql", Host = "db", Port = 3306, User = "me", Options = new() { Hops = [hop] } };
        Assert.True(Connection.IsSameLogin(profile, profile with { Name = "Other", Database = "b", Options = new() { Hops = [hop with { }] } }, "password"));
        Assert.False(Connection.IsSameLogin(profile, profile with { Host = "evil" }, "password"));
        Assert.False(Connection.IsSameLogin(profile, profile with { User = "you" }, "password"));
        // The same name can be another machine from another place.
        Assert.False(Connection.IsSameLogin(profile, profile with { Options = new() }, "password"));
        Assert.True(Connection.IsSameLogin(profile, profile with { Host = "evil" }, "ssh0"));
        Assert.False(Connection.IsSameLogin(profile, profile with { Options = new() { Hops = [hop with { Host = "evil" }] } }, "ssh0"));
        Assert.False(Connection.IsSameLogin(profile, profile with { Options = new() }, "ssh0"));
    }

    [Fact]
    public Task DoesNotSendASavedPasswordToAnotherServer() => HeadlessApp.Ui.Dispatch(async () =>
    {
        var folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
        var profile = new Profile { Id = "a", Name = "A", Provider = "mysql", Host = "127.0.0.1", Port = 1, User = "me" };
        var data = new LocalData(folder);
        data.Save(profile);
        var secrets = new FakeSecrets { Saved = { ["a/password"] = "s3cret" } };
        var person = new Person();
        var model = new MainModel(data, secrets, person);
        person.Edits = request =>
        {
            Assert.Equal(["password"], request.Saved);
            Assert.Equal("", request.Password);
            return Task.FromResult<ProfileAnswer?>(new(profile with { Name = "B" }, new Dictionary<string, string>(), true, false));
        };
        await model.EditConnectionAsync(model.Connections[0]);
        Assert.Equal("s3cret", secrets.Saved["a/password"]);
        person.Edits = _ => Task.FromResult<ProfileAnswer?>(new(profile with { Host = "elsewhere" }, new Dictionary<string, string>(), true, false));
        await model.EditConnectionAsync(model.Connections[0]);
        Assert.Empty(secrets.Saved);
        await model.CloseAsync();
        Finding.Delete(folder);
        return true;
    }, TestContext.Current.CancellationToken);
}
