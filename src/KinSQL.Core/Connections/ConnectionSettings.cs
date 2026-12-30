namespace KinSQL.Core.Connections;

public enum Encryption
{
    /// <summary>Encrypts and checks that the certificate belongs to the server.</summary>
    Verified,
    /// <summary>Encrypts, without checking who answers.</summary>
    Required,
    /// <summary>Encrypts if the server can.</summary>
    Preferred,
}

public sealed record ConnectionSettings
{
    public string Host { get; init; } = "";
    public int Port { get; init; }
    public string User { get; init; } = "";
    public string Password { get; init; } = "";
    /// <summary>The name of the database, or the path of its file.</summary>
    public string Database { get; init; } = "";
    /// <summary>
    /// Where a table is looked for if its schema is not written. If it is empty, the server decides. In
    /// MySQL a schema is a database.
    /// </summary>
    public string Schema { get; init; } = "";
    public Encryption Encryption { get; init; }

    /// <summary>Without the password, so it can be shown.</summary>
    public override string ToString() => Host.Length > 0 ? $"{User}@{Host}:{Port}/{Database}" : Database;
}
