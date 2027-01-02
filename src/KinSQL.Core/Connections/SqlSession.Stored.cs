namespace KinSQL.Core.Connections;

/// <summary>What a database keeps besides tables and views. The order is the one in which they are shown.</summary>
public enum StoredKind { Function, Aggregate, WindowFunction, Procedure, Trigger, Sequence, Event }

/// <summary>A routine, a trigger, a sequence or an event. All of it is needed to say which one it is.</summary>
/// <param name="Name">Exactly as the server writes it.</param>
/// <param name="Arguments">The types that it takes, where others can have the same name. If not, it is null.</param>
/// <param name="Table">Only of a trigger. In PostgreSQL, each table can have one with the same name.</param>
public sealed record StoredObject(string Schema, string Name, StoredKind Kind, string? Arguments = null, string Table = "")
{
    /// <summary>The name with its arguments, like total(integer, text).</summary>
    public string Label => Arguments == null ? Name : $"{Name}({Arguments})";
}

public enum StoredFactKind
{
    Moment, State, Scheduler, Schedule, Starts, Ends, LastRun, Completion, TimeZone,
    Arguments, Returns, Language, Behavior, DataAccess, Security,
    DataType, Start, Increment, Minimum, Maximum, Cache, Cycle, LastValue, NextValue, Column,
    Owner, Created, Changed, Comment,
}

/// <param name="Value">As the server writes it. It is null if the account cannot see it, and empty if there is none yet.</param>
public sealed record StoredFact(StoredFactKind Kind, string? Value);

/// <param name="Sql">What makes it again. It is null if the server says that it exists and does not let this account see its text.</param>
public sealed record StoredDetails(string? Sql, IReadOnlyList<StoredFact> Facts)
{
    /// <summary>The table or the view of a trigger, or the table with the column that a sequence gives numbers to.</summary>
    public SchemaObject? Table { get; init; }

    /// <summary>The function that a trigger calls, if it is apart.</summary>
    public StoredObject? Calls { get; init; }
}

/// <summary>The part that reads routines, triggers, sequences and events. It never changes or runs them.</summary>
public abstract partial class SqlSession
{
    /// <summary>The kinds that this server has. The special functions come with the functions, so they are not here.</summary>
    public abstract IReadOnlyList<StoredKind> StoredKinds { get; }

    /// <summary>The server leaves out of its lists what the account cannot use, without saying it.</summary>
    public virtual bool HidesForbidden => false;

    /// <param name="kind">One of <see cref="StoredKinds"/>.</param>
    /// <exception cref="NotSupportedException">This server does not have them. An empty list would say that there are none yet.</exception>
    public async Task<IReadOnlyList<StoredObject>> ListStoredAsync(string schema, StoredKind kind, CancellationToken cancel = default)
    {
        if (!StoredKinds.Contains(kind)) throw new NotSupportedException($"{ServerVersion} has no {kind}");
        var found = await ReadStoredAsync(schema, kind, cancel);
        // MariaDB can answer with a part of a list, or with an empty one, and without an error when it is told to stop.
        cancel.ThrowIfCancellationRequested();
        return found;
    }

    protected abstract Task<IReadOnlyList<StoredObject>> ReadStoredAsync(string schema, StoredKind kind, CancellationToken cancel);

    /// <returns>Null if it is not there, or if the server does not say that it is.</returns>
    public async Task<StoredDetails?> InspectStoredAsync(StoredObject item, CancellationToken cancel = default)
    {
        var details = await ReadStoredAsync(item, cancel);
        cancel.ThrowIfCancellationRequested();
        return details;
    }

    protected abstract Task<StoredDetails?> ReadStoredAsync(StoredObject item, CancellationToken cancel);

    /// <summary>Leaves out what the server does not say.</summary>
    protected static List<StoredFact> Facts(params ReadOnlySpan<(StoredFactKind Kind, string? Value)> facts)
    {
        var known = new List<StoredFact>();
        foreach (var (kind, value) in facts)
        {
            if (!string.IsNullOrEmpty(value)) known.Add(new(kind, value));
        }
        return known;
    }
}
