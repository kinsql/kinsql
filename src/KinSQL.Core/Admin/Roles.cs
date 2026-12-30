namespace KinSQL.Core.Admin;

public enum RoleKind { Super, Login, Group }

/// <summary>A role of PostgreSQL, or an account or role of MySQL and MariaDB.</summary>
/// <param name="Host">From where it can come in, in the engines where that is part of its name.</param>
public sealed record ServerRole(string Name, string Host, RoleKind Kind)
{
    public string Id => Host.Length > 0 ? $"{Name}@{Host}" : Name;

    /// <summary>The ones that it was added to.</summary>
    public IReadOnlyList<string> MemberOf { get; init; } = [];

    /// <summary>All the ones whose permissions it has from the start, also through others.</summary>
    public IReadOnlyList<string> Inherits { get; init; } = [];

    public int Sessions { get; init; }

    /// <summary>Null if there is no limit.</summary>
    public int? ConnectionLimit { get; init; }

    /// <summary>When its password stops working, or null if it never does.</summary>
    public string? Expires { get; init; }
    public bool IsExpired { get; init; }
    public bool CanCreateDatabases { get; init; }

    /// <summary>The server made it, for its own use.</summary>
    public bool IsOfTheSystem { get; init; }
}

/// <param name="IsComplete">If not, this user is only allowed to see its own account.</param>
/// <param name="IsPrivate">A new password cannot be read on its way to the server.</param>
public sealed record RoleList(IReadOnlyList<ServerRole> Roles, bool IsComplete, bool IsPrivate);

public enum AccessKind
{
    /// <summary>It was given to the role, on that table.</summary>
    Direct,
    Owner,
    Super,
    /// <summary>Another role has it, and this one is a member.</summary>
    Role,
    Everyone,
    Schema,
    Server,
}

/// <param name="Role">The one that gives it, if it is another.</param>
public readonly record struct AccessSource(AccessKind Kind, string Role = "");

/// <param name="Sources">What gives each privilege. One that is not here is not allowed.</param>
public sealed record TableAccess(string Table, IReadOnlyDictionary<string, IReadOnlyList<AccessSource>> Sources)
{
    public IReadOnlyList<AccessSource> Of(string privilege) => Sources.GetValueOrDefault(privilege) ?? [];
}

/// <param name="CanEnter">Without this, what it is allowed to do with the tables is useless.</param>
public sealed record RoleAccess(bool CanEnter, IReadOnlyList<TableAccess> Tables)
{
    /// <summary>The ones that are about the rows.</summary>
    public static readonly IReadOnlyList<string> Privileges = ["SELECT", "INSERT", "UPDATE", "DELETE"];

    /// <summary>Puts together the rows of a catalog.</summary>
    public static List<TableAccess> Group(IEnumerable<(string Table, string? Privilege, AccessSource Source)> rows) =>
        [.. rows.GroupBy(row => row.Table).Select(table => new TableAccess(table.Key, table.Where(row => row.Privilege != null).GroupBy(row => row.Privilege!)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<AccessSource>)[.. group.Select(row => row.Source).Distinct().OrderBy(source => source.Kind)])))];
}

public readonly record struct AccessChange(string Table, string Privilege, bool IsAllowed);

/// <param name="Password">Empty for the ones that cannot log in.</param>
public sealed record NewRole(string Name, string Host, bool CanLogin, string Password, string MemberOf, bool CanCreateDatabases);

/// <summary>A statement that may have a password.</summary>
/// <param name="Shown">The same without it. It is the only one that is shown or kept.</param>
public sealed record SecretStatement(string Sql, string Shown)
{
    public const string Hidden = "••••••••";

    public static implicit operator SecretStatement(string sql) => new(sql, sql);

    /// <summary>Some servers repeat a part of the statement in their errors.</summary>
    public string Hide(string message)
    {
        if (Sql == Shown) return message;
        var (start, end) = (0, 0);
        while (start < Shown.Length && start < Sql.Length && Sql[start] == Shown[start]) start++;
        while (end < Shown.Length - start && end < Sql.Length - start && Sql[^(end + 1)] == Shown[^(end + 1)]) end++;
        var secret = Sql[start..^end];
        for (var i = 0; i < secret.Length; i++)
        {
            // It can be cut on both sides. Less than that says nothing.
            for (var length = secret.Length - i; length >= Math.Min(4, secret.Length); length--)
            {
                if (message.Contains(secret.Substring(i, length), StringComparison.Ordinal)) message = message.Replace(secret.Substring(i, length), Hidden, StringComparison.Ordinal);
            }
        }
        return message;
    }

    // So that it is never written by accident.
    public override string ToString() => Shown;
}
