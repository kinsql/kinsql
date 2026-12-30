using KinSQL.Core.Backups;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Core.Connections;

/// <summary>A kind of database that KinSQL can use.</summary>
public abstract class DatabaseProvider
{
    /// <summary>Written in saved connections, so it never changes.</summary>
    public abstract string Id { get; }
    public abstract string Name { get; }
    public sealed override string ToString() => Name;
    /// <summary>Zero if the database is a file.</summary>
    public abstract int DefaultPort { get; }
    public abstract SqlDialect Dialect { get; }

    /// <summary>Writes the SQL that changes tables.</summary>
    public abstract TableWriter Tables { get; }

    /// <summary>Makes copies of a whole database.</summary>
    public abstract BackupMaker Backups { get; }

    public bool IsFile => DefaultPort == 0;

    /// <summary>It has other sessions, that can be seen and stopped.</summary>
    public bool HasSessions => !IsFile;

    /// <exception cref="UnsafeServerException">The server cannot refuse changes.</exception>
    public abstract Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel = default);

    /// <summary>What an error is about, or null if the server did not send it.</summary>
    public abstract ServerError? Explain(Exception error);
}

/// <summary>The server cannot refuse changes, so no connection was made.</summary>
public sealed class UnsafeServerException(bool isTooOld) : Exception(isTooOld
    ? "The server is too old to refuse changes."
    : "The server does not refuse changes in a read-only transaction.")
{
    public bool IsTooOld { get; } = isTooOld;
}

/// <summary>A text that is not allowed was going to run.</summary>
public sealed class QueryRefusedException(Refusal refusal) : Exception($"The query was refused: {refusal.Reason} {refusal.Word}".TrimEnd())
{
    public Refusal Refusal { get; } = refusal;
}
