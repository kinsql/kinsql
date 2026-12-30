using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KinSQL.Core.Admin;

namespace KinSQL.Provider.PostgreSql;

internal sealed partial class PostgreSqlSession
{
    public override async Task<RoleList> ListRolesAsync(CancellationToken cancel = default)
    {
        var rows = await ListAsync("""
            SELECT r.rolname, r.rolsuper, r.rolcanlogin, r.rolcreatedb, r.rolconnlimit, CASE WHEN isfinite(r.rolvaliduntil) THEN to_char(r.rolvaliduntil, 'YYYY-MM-DD HH24:MI') END, COALESCE(r.rolvaliduntil < now(), false),
              (SELECT string_agg(g.rolname, chr(31) ORDER BY g.rolname) FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles g ON g.oid = m.roleid WHERE m.member = r.oid),
              CASE WHEN NOT r.rolsuper THEN (SELECT string_agg(g.rolname, chr(31) ORDER BY g.rolname) FROM pg_catalog.pg_roles g WHERE g.oid <> r.oid AND pg_catalog.pg_has_role(r.oid, g.oid, 'USAGE')) END,
              (SELECT count(*) FROM pg_catalog.pg_stat_activity a WHERE a.usesysid = r.oid AND a.backend_type = 'client backend'), r.oid < 16384 AND r.rolname LIKE 'pg\_%'
            FROM pg_catalog.pg_roles r ORDER BY 11, lower(r.rolname)
            """, [], cancel);
        return new(rows.ConvertAll(row => new ServerRole(row[0]!, "", row[1] == "t" ? RoleKind.Super : row[2] == "t" ? RoleKind.Login : RoleKind.Group)
        {
            CanCreateDatabases = row[3] == "t" || row[1] == "t",
            ConnectionLimit = Integer(row[4]) is >= 0 and { } limit ? (int)limit : null,
            Expires = row[5],
            IsExpired = row[6] == "t",
            MemberOf = Split(row[7]),
            Inherits = Split(row[8]),
            Sessions = (int)(Integer(row[9]) ?? 0),
            IsOfTheSystem = row[10] == "t",
        }), true, true);
    }

    public override async Task<RoleAccess> ReadAccessAsync(ServerRole role, string schema, CancellationToken cancel = default)
    {
        var enters = await ListAsync("SELECT pg_catalog.has_schema_privilege(r.oid, n.oid, 'USAGE') FROM pg_catalog.pg_roles r, pg_catalog.pg_namespace n WHERE r.rolname = @p0 AND n.nspname = @p1", [role.Name, schema], cancel);
        var rows = await ListAsync("""
            SELECT c.relname, g.privilege_type, CASE WHEN g.grantee = 0 THEN 'e' WHEN g.grantee <> r.oid THEN 'r' WHEN r.oid = c.relowner THEN 'o' ELSE 'd' END, pg_catalog.pg_get_userbyid(g.grantee)
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace JOIN pg_catalog.pg_roles r ON r.rolname = @p0
              LEFT JOIN LATERAL (SELECT * FROM pg_catalog.aclexplode(COALESCE(c.relacl, pg_catalog.acldefault('r', c.relowner))) a
                WHERE a.privilege_type IN ('SELECT', 'INSERT', 'UPDATE', 'DELETE') AND (a.grantee = 0 OR a.grantee = r.oid OR (NOT r.rolsuper AND pg_catalog.pg_has_role(r.oid, a.grantee, 'USAGE')))) g ON true
            WHERE n.nspname = @p1 AND c.relkind IN ('r', 'p', 'v', 'm', 'f') ORDER BY lower(c.relname), c.relname
            """, [role.Name, schema], cancel);
        var found = rows.Select(row => (row[0]!, row[1], row[2] switch
        {
            "e" => new AccessSource(AccessKind.Everyone),
            "r" => new AccessSource(AccessKind.Role, row[3]!),
            "o" => new AccessSource(AccessKind.Owner),
            _ => new AccessSource(AccessKind.Direct),
        }));
        // Nothing is asked to one that can do everything.
        if (role.Kind == RoleKind.Super) found = found.Concat(rows.Select(row => row[0]!).Distinct().SelectMany(table => RoleAccess.Privileges.Select(privilege => (table, (string?)privilege, new AccessSource(AccessKind.Super)))));
        return new(enters is [["t"]], RoleAccess.Group(found));
    }

    public override IReadOnlyList<string> AccessStatements(ServerRole role, string schema, IReadOnlyList<AccessChange> changes, bool canEnter)
    {
        var statements = base.AccessStatements(role, schema, changes, canEnter);
        return canEnter || !changes.Any(change => change.IsAllowed) ? statements : [$"GRANT USAGE ON SCHEMA {Dialect.Write(schema)} TO {Write(role)}", .. statements];
    }

    public override IReadOnlyList<SecretStatement> CreateStatements(NewRole role, IReadOnlyList<ServerRole> known)
    {
        var start = $"CREATE ROLE {Dialect.Write(role.Name)}{(role.CanLogin ? " LOGIN" : "")}{(role.CanCreateDatabases ? " CREATEDB" : "")}{(role.MemberOf.Length > 0 ? $" IN ROLE {Dialect.Write(role.MemberOf)}" : "")}";
        return [role.CanLogin ? new SecretStatement($"{start} PASSWORD '{Verifier(role.Password)}'", $"{start} PASSWORD '{SecretStatement.Hidden}'") : start];
    }

    public override SecretStatement PasswordStatement(ServerRole role, string password) =>
        new($"ALTER ROLE {Write(role)} PASSWORD '{Verifier(password)}'", $"ALTER ROLE {Write(role)} PASSWORD '{SecretStatement.Hidden}'");

    /// <summary>What the server keeps to know a password. This way, the password does not go to the server nor to its log.</summary>
    internal static string Verifier(string password, byte[]? salt = null)
    {
        const int Rounds = 4096;
        // The others have to be prepared in a way that not all the clients do.
        if (password.Length == 0 || password.Any(letter => letter is < ' ' or > '~')) throw new ArgumentException("Only ASCII letters", nameof(password));
        salt ??= RandomNumberGenerator.GetBytes(16);
        var salted = Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(password), salt, Rounds, HashAlgorithmName.SHA256, 32);
        var stored = SHA256.HashData(HMACSHA256.HashData(salted, "Client Key"u8));
        var server = HMACSHA256.HashData(salted, "Server Key"u8);
        return string.Create(CultureInfo.InvariantCulture, $"SCRAM-SHA-256${Rounds}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(stored)}:{Convert.ToBase64String(server)}");
    }
}
