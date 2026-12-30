using System.Data.Common;
using KinSQL.Core.Admin;

namespace KinSQL.Provider.MySql;

internal sealed partial class MySqlSession
{
    private Version Release => Version.TryParse(ServerVersion.Split(' ')[^1], out var version) ? version : new(0, 0);

    public override bool HasGroups => IsMaria || Release >= new Version(8, 0);

    public override async Task<RoleList> ListRolesAsync(CancellationToken cancel = default)
    {
        var isPrivate = await ListAsync("SHOW SESSION STATUS LIKE 'Ssl_cipher'", [], cancel) is [[_, { Length: > 0 }]];
        List<string?[]> rows;
        try
        {
            rows = await ListAsync($"""
                SELECT User, Host, Super_priv, Create_priv, max_user_connections, password_expired, {(IsMaria ? "is_role = 'Y', default_role" : "account_locked = 'Y' AND password_expired = 'Y' AND authentication_string = '', ''")}
                FROM mysql.user ORDER BY LOWER(User), Host
                """, [], cancel);
        }
        catch (DbException) when (!cancel.IsCancellationRequested)
        {
            // Who cannot read the accounts can still know what is allowed to itself.
            var own = (await ListAsync("SELECT CURRENT_USER()", [], cancel))[0][0]!;
            var at = own.LastIndexOf('@');
            return new([new ServerRole(own[..at], own[(at + 1)..], RoleKind.Login)], false, isPrivate);
        }

        var members = new List<(string Member, string Role, bool IsActive)>();
        if (IsMaria)
        {
            var usual = rows.ToDictionary(row => Id(row[0], row[1]), row => row[7]);
            foreach (var row in await ListAsync("SELECT User, Host, Role FROM mysql.roles_mapping ORDER BY Role", [], cancel))
            {
                // Only the default one is active from the start. In a role, all of them are.
                var member = Id(row[0], row[1]);
                members.Add((member, row[2]!, row[1] is null or "" || usual.GetValueOrDefault(member) == row[2]));
            }
        }
        else if (HasGroups)
        {
            var all = await ListAsync("SELECT @@activate_all_roles_on_login", [], cancel) is [["1"]];
            var usual = (await ListAsync("SELECT USER, HOST, DEFAULT_ROLE_USER, DEFAULT_ROLE_HOST FROM mysql.default_roles", [], cancel)).Select(row => (Id(row[0], row[1]), Id(row[2], row[3]))).ToHashSet();
            var groups = rows.Where(row => row[6] == "1").Select(row => Id(row[0], row[1])).ToHashSet();
            foreach (var row in await ListAsync("SELECT TO_USER, TO_HOST, FROM_USER, FROM_HOST FROM mysql.role_edges ORDER BY FROM_USER", [], cancel))
            {
                var (member, role) = (Id(row[0], row[1]), Id(row[2], row[3]));
                members.Add((member, role, all || groups.Contains(member) || usual.Contains((member, role))));
            }
        }
        var sessions = (await ListAsync("SELECT USER, COUNT(*) FROM information_schema.PROCESSLIST GROUP BY USER", [], cancel)).ToDictionary(row => row[0]!, row => (int)(Integer(row[1]) ?? 0));
        return new(rows.ConvertAll(row =>
        {
            var isGroup = row[6] == "1";
            var id = Id(row[0], row[1]);
            var inherits = new List<string>();
            var pending = new Stack<string>([id]);
            while (pending.TryPop(out var next))
            {
                foreach (var (member, role, isActive) in members)
                {
                    if (member != next || !isActive || role == id || inherits.Contains(role)) continue;
                    inherits.Add(role);
                    pending.Push(role);
                }
            }
            return new ServerRole(row[0]!, row[1] ?? "", isGroup ? RoleKind.Group : row[2] == "Y" ? RoleKind.Super : RoleKind.Login)
            {
                CanCreateDatabases = row[3] == "Y",
                ConnectionLimit = Integer(row[4]) is > 0 and { } limit ? (int)limit : null,
                IsExpired = !isGroup && row[5] == "Y",
                MemberOf = [.. members.Where(member => member.Member == id).Select(member => member.Role)],
                Inherits = inherits,
                Sessions = isGroup ? 0 : sessions.GetValueOrDefault(row[0]!),
                IsOfTheSystem = row[0] is "mysql.sys" or "mysql.session" or "mysql.infoschema" or "mariadb.sys" || (IsMaria && isGroup && row[0] == "PUBLIC"),
            };
        }).OrderBy(role => role.IsOfTheSystem).ToList(), true, isPrivate);

        static string Id(string? user, string? host) => string.IsNullOrEmpty(host) ? user ?? "" : $"{user}@{host}";
    }

    /// <summary>As the catalog writes it.</summary>
    private static string Grantee(string id)
    {
        var at = id.LastIndexOf('@');
        return at < 0 ? $"'{id}'@''" : $"'{id[..at]}'@'{id[(at + 1)..]}'";
    }

    public override async Task<RoleAccess> ReadAccessAsync(ServerRole role, string schema, CancellationToken cancel = default)
    {
        var givers = new Dictionary<string, AccessSource?> { [Grantee(role.Id)] = null };
        foreach (var other in role.Inherits) givers[Grantee(other)] = new(AccessKind.Role, other);
        foreach (var name in new[] { "PUBLIC", "'PUBLIC'@''", "'PUBLIC'" })
            if (IsMaria && role.Name != "PUBLIC") givers[name] = new(AccessKind.Everyone);
        var list = string.Join(", ", Enumerable.Range(1, givers.Count).Select(i => $"@p{i}"));
        // The name of a database can be a pattern, where _ is any letter.
        var rows = await ListAsync($"""
            SELECT 'd', GRANTEE, PRIVILEGE_TYPE, TABLE_NAME FROM information_schema.TABLE_PRIVILEGES WHERE TABLE_SCHEMA = @p0 AND GRANTEE IN ({list})
            UNION ALL SELECT 's', GRANTEE, PRIVILEGE_TYPE, NULL FROM information_schema.SCHEMA_PRIVILEGES WHERE @p0 LIKE TABLE_SCHEMA AND GRANTEE IN ({list})
            UNION ALL SELECT 'g', GRANTEE, PRIVILEGE_TYPE, NULL FROM information_schema.USER_PRIVILEGES WHERE GRANTEE IN ({list})
            """, [schema, .. givers.Keys], cancel);
        var tables = await ListAsync("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = @p0 ORDER BY LOWER(TABLE_NAME), TABLE_NAME", [schema], cancel);
        var found = tables.Select(row => (row[0]!, (string?)null, default(AccessSource))).ToList();
        foreach (var row in rows.Where(row => RoleAccess.Privileges.Contains(row[2]!)))
        {
            var source = givers.GetValueOrDefault(row[1]!) ?? new AccessSource(row[0] switch { "d" => AccessKind.Direct, "s" => AccessKind.Schema, _ => AccessKind.Server });
            if (row[3] is { } table) found.Add((table, row[2], source));
            else found.AddRange(tables.Select(known => (known[0]!, row[2], source)));
        }
        // What is allowed on a table that does not exist any more is still kept.
        var names = tables.Select(row => row[0]!).ToHashSet();
        return new(true, RoleAccess.Group(found.Where(row => names.Contains(row.Item1))));
    }

    private string Text(string text) => Dialect.Literal(text, false, "varchar");

    private string Account(string name, string host) => host.Length > 0 ? $"{Text(name)}@{Text(host)}" : Text(name);

    protected override string Write(ServerRole role) => Account(role.Name, role.Host);

    public override IReadOnlyList<SecretStatement> CreateStatements(NewRole role, IReadOnlyList<ServerRole> known)
    {
        var host = !role.CanLogin ? "" : role.Host.Length > 0 ? role.Host : "%";
        var name = Account(role.Name, host);
        var statements = new List<SecretStatement>();
        if (role.CanLogin) statements.Add(new($"CREATE USER {name} IDENTIFIED BY {Text(Checked(role.Password))}", $"CREATE USER {name} IDENTIFIED BY '{SecretStatement.Hidden}'"));
        else statements.Add($"CREATE ROLE {name}");
        if (known.FirstOrDefault(other => other.Id == role.MemberOf) is { } group)
        {
            statements.Add($"GRANT {Write(group)} TO {name}");
            // Without this, it would have to ask for the role each time.
            if (role.CanLogin) statements.Add($"SET DEFAULT ROLE {Write(group)} {(IsMaria ? "FOR" : "TO")} {name}");
        }
        if (role.CanCreateDatabases) statements.Add($"GRANT CREATE ON *.* TO {name}");
        return statements;
    }

    public override SecretStatement PasswordStatement(ServerRole role, string password)
    {
        // It keeps the way in which the account proves who it is.
        var start = $"SET PASSWORD FOR {Write(role)} = ";
        return IsMaria ? new($"{start}PASSWORD({Text(Checked(password))})", $"{start}PASSWORD('{SecretStatement.Hidden}')") : new($"{start}{Text(Checked(password))}", $"{start}'{SecretStatement.Hidden}'");
    }

    private static string Checked(string password) =>
        password.Length == 0 || password.Any(letter => letter is < ' ' or > '~') ? throw new ArgumentException("Only ASCII letters", nameof(password)) : password;
}
