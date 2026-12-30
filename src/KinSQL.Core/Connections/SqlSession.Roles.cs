using KinSQL.Core.Admin;

namespace KinSQL.Core.Connections;

/// <summary>Who can come into the server, and what they are allowed to do.</summary>
public abstract partial class SqlSession
{
    public virtual Task<RoleList> ListRolesAsync(CancellationToken cancel = default) => throw new NotSupportedException();

    /// <summary>What a role can do with each table of a schema, and why.</summary>
    public virtual Task<RoleAccess> ReadAccessAsync(ServerRole role, string schema, CancellationToken cancel = default) => throw new NotSupportedException();

    /// <summary>The name of a role as it goes in a statement.</summary>
    protected virtual string Write(ServerRole role) => Dialect.Write(role.Name);

    /// <param name="canEnter">If not, the role is also allowed to use the schema.</param>
    public virtual IReadOnlyList<string> AccessStatements(ServerRole role, string schema, IReadOnlyList<AccessChange> changes, bool canEnter)
    {
        var statements = new List<string>();
        foreach (var group in changes.GroupBy(change => (change.Table, change.IsAllowed)))
        {
            var privileges = string.Join(", ", RoleAccess.Privileges.Where(privilege => group.Any(change => change.Privilege == privilege)));
            statements.Add($"{(group.Key.IsAllowed ? "GRANT" : "REVOKE")} {privileges} ON {Dialect.Write(schema)}.{Dialect.Write(group.Key.Table)} {(group.Key.IsAllowed ? "TO" : "FROM")} {Write(role)}");
        }
        return statements;
    }

    /// <summary>It can have roles that group permissions.</summary>
    public virtual bool HasGroups => true;

    /// <exception cref="ArgumentException">The password has letters that would not be the same for all the clients.</exception>
    public virtual IReadOnlyList<SecretStatement> CreateStatements(NewRole role, IReadOnlyList<ServerRole> known) => throw new NotSupportedException();

    /// <exception cref="ArgumentException">The password has letters that would not be the same for all the clients.</exception>
    public virtual SecretStatement PasswordStatement(ServerRole role, string password) => throw new NotSupportedException();
}
