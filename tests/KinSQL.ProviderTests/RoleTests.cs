using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using Xunit;

namespace KinSQL.ProviderTests;

public abstract partial class ProviderTests
{
    /// <summary>Deletes a role and all that was given to it.</summary>
    protected virtual Task Forget(string role, bool isPerson) => Task.CompletedTask;

    [Fact]
    public async Task CreatesARoleAndSaysWhatItCanDo()
    {
        if (!Provider.HasSessions) return;
        await MakeAShop();
        await using var session = await OpenToWrite();
        if (!session.HasGroups) return;
        // Roles are of the whole server, so they are deleted even if it fails.
        var mark = Guid.NewGuid().ToString("N")[..8];
        var (person, group) = ($"kinsql_test_p{mark}", $"kinsql_test_g{mark}");
        const string secret = "it's \\ a \"secret\"";
        try
        {
            await Make(new(group, "", false, "", "", false));
            var groupId = (await session.ListRolesAsync(Timeout)).Roles.Single(role => role.Name == group).Id;
            await Make(new(person, "", true, secret, groupId, false));

            var all = await session.ListRolesAsync(Timeout);
            Assert.True(all.IsComplete);
            Assert.Contains(all.Roles, role => role.Kind == RoleKind.Super && role.Sessions > 0);
            var given = all.Roles.Single(role => role.Name == group);
            var role = all.Roles.Single(role => role.Name == person);
            Assert.Equal((RoleKind.Group, RoleKind.Login), (given.Kind, role.Kind));
            Assert.Equal([groupId], role.MemberOf);
            Assert.Equal([groupId], role.Inherits);
            Assert.Equal((false, null, null), (role.CanCreateDatabases, role.ConnectionLimit, role.Expires));

            // The group reads, and the person also writes.
            await Change(given, new("clients", "SELECT", true), new("sales", "SELECT", true));
            await Change(role, new("sales", "UPDATE", true), new("sales", "INSERT", true), new("sales", "SELECT", true));
            var access = await session.ReadAccessAsync(role, Schema, Timeout);
            Assert.True(access.CanEnter);
            Assert.Equal(["cards", "clients", "sales", "t"], access.Tables.Select(table => table.Table));
            Assert.Empty(access.Tables[0].Sources);
            Assert.Equal([new(AccessKind.Role, groupId)], access.Tables[1].Of("SELECT"));
            Assert.Equal([new(AccessKind.Direct), new(AccessKind.Role, groupId)], access.Tables[2].Of("SELECT"));
            Assert.Equal([new(AccessKind.Direct)], access.Tables[2].Of("UPDATE"));
            Assert.Empty(access.Tables[2].Of("DELETE"));

            // It is really like that, with that password.
            Assert.Equal("3", await As(secret, "SELECT COUNT(*) FROM clients"));
            await Assert.ThrowsAnyAsync<Exception>(() => As(secret, "SELECT COUNT(*) FROM cards"));
            await Assert.ThrowsAnyAsync<Exception>(() => As("other", "SELECT COUNT(*) FROM clients"));

            await Change(role, new AccessChange("sales", "UPDATE", false));
            Assert.Empty((await session.ReadAccessAsync(role, Schema, Timeout)).Tables[2].Of("UPDATE"));

            var password = session.PasswordStatement(role, "another one");
            Assert.DoesNotContain("another one", password.Shown + password);
            await session.ChangeAsync([password.Sql], false, Timeout);
            await Assert.ThrowsAnyAsync<Exception>(() => As(secret, "SELECT COUNT(*) FROM clients"));
            Assert.Equal("3", await As("another one", "SELECT COUNT(*) FROM clients"));
            Assert.Throws<ArgumentException>(() => session.PasswordStatement(role, "contraseña"));

            // The one that can do everything.
            var super = all.Roles.First(known => known.Kind == RoleKind.Super && known.Sessions > 0);
            access = await session.ReadAccessAsync(super, Schema, Timeout);
            Assert.All(access.Tables, table => Assert.All(RoleAccess.Privileges, privilege => Assert.NotEmpty(table.Of(privilege))));

            // Someone who is not allowed to see the others.
            await using var own = await OpenAs("another one");
            var seen = await own.ListRolesAsync(Timeout);
            Assert.Contains(seen.Roles, known => known.Name == person);
            Assert.Equal(seen.IsComplete, Provider.Id == "postgresql");
        }
        finally
        {
            await Forget(person, true);
            await Forget(group, false);
        }

        async Task Make(NewRole role)
        {
            var statements = session.CreateStatements(role, (await session.ListRolesAsync(Timeout)).Roles);
            Assert.All(statements, statement => Assert.DoesNotContain("secret", statement.Shown));
            await session.ChangeAsync([.. statements.Select(statement => statement.Sql)], false, Timeout);
        }

        async Task Change(ServerRole role, params AccessChange[] changes) =>
            await session.ChangeAsync(session.AccessStatements(role, Schema, changes, (await session.ReadAccessAsync(role, Schema, Timeout)).CanEnter), Provider.Tables.ChangesTogether, Timeout);

        Task<SqlSession> OpenAs(string password) => Provider.OpenAsync(Settings with { User = person, Password = password }, Timeout);

        async Task<string?> As(string password, string sql)
        {
            await using var other = await OpenAs(password);
            var (outcome, rows, run) = await Run(other, sql);
            return outcome == QueryOutcome.Complete ? rows[0][0] : throw run.Error!;
        }
    }
}
