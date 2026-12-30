namespace KinSQL.Core.Connections;

public enum Encryption
{
    /// <summary>Encrypts and checks that the certificate belongs to the server.</summary>
    Verified,
    /// <summary>Encrypts and checks who gave the certificate, but not that it belongs to this server.</summary>
    Authority,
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
    /// <summary>Who is trusted to identify the server, in a PEM file. If it is empty, who the system trusts.</summary>
    public string AuthorityFile { get; init; } = "";
    /// <summary>The certificate of the user, in a PEM file, for servers that ask for it.</summary>
    public string CertificateFile { get; init; } = "";
    public string KeyFile { get; init; } = "";
    /// <summary>The name that the certificate has to have, if it is not the host. It is needed with a tunnel.</summary>
    public string ServerName { get; init; } = "";
    /// <summary>
    /// Lets the session change things, only when it is asked to. The rest of its queries still run in a
    /// transaction that only reads.
    /// </summary>
    public bool CanWrite { get; init; }
    /// <summary>Runs before each connection to the server, for example to open a tunnel.</summary>
    public Func<CancellationToken, Task>? BeforeOpen { get; init; }

    public string ExpectedName => ServerName.Length > 0 ? ServerName : Host;

    /// <summary>Without the password, so it can be shown.</summary>
    public override string ToString() => Host.Length > 0 ? $"{User}@{Host}:{Port}/{Database}" : Database;
}
