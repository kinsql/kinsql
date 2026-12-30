namespace KinSQL.Core.Admin;

public enum ProcessState { Active, Idle, IdleInTransaction, Other }

/// <summary>A session of the server.</summary>
/// <param name="Id">The number that the server gives to it.</param>
/// <param name="Sql">What it runs, or the last thing that it ran.</param>
public sealed record ServerProcess(long Id, string User, string Application, ProcessState State, string Sql)
{
    /// <summary>As the server says it, when it is none of the known ones.</summary>
    public string StateText { get; init; } = "";
    public string Database { get; init; } = "";

    /// <summary>What it waits for. It is empty if it waits for nothing.</summary>
    public string Wait { get; init; } = "";
    public string WaitType { get; init; } = "";

    /// <summary>It waits for another session, and not only for its own work.</summary>
    public bool IsBlocked => BlockedBy.Count > 0;
    public IReadOnlyList<long> BlockedBy { get; init; } = [];
    public TimeSpan? InState { get; init; }
    public DateTimeOffset? QueryStart { get; init; }
    public string Client { get; init; } = "";

    /// <summary>It is the session that made this list.</summary>
    public bool IsOwn { get; init; }

    /// <summary>What says that it is still the same session and the same query, for the server.</summary>
    public string SessionMark { get; init; } = "";
    public string QueryMark { get; init; } = "";
}

/// <param name="Rows">The server guesses them, it does not count them.</param>
public sealed record TableSize(string Name, long? Rows, long? DataBytes, long? IndexBytes)
{
    public long Total => (DataBytes ?? 0) + (IndexBytes ?? 0);
}

/// <summary>How much a database takes and how busy it is. What the server does not say is null.</summary>
/// <param name="Tables">The biggest ones first.</param>
public sealed record DatabaseStatistics(IReadOnlyList<TableSize> Tables)
{
    public long? TotalBytes { get; init; }
    public long? DataBytes { get; init; }
    public long? IndexBytes { get; init; }

    /// <summary>What the file has and nothing uses, until it is compacted.</summary>
    public long? FreeBytes { get; init; }
    public int? Sessions { get; init; }
    public int? ActiveSessions { get; init; }

    /// <summary>From 0 to 1: how much of what was read was already in memory.</summary>
    public double? CacheHits { get; init; }
}

public sealed record ModelColumn(string Name, string Type, bool IsPrimary, bool IsForeign);
public sealed record ModelTable(string Name, IReadOnlyList<ModelColumn> Columns);

/// <param name="Table">The one that has the key.</param>
/// <param name="IsUnique">Each row of the other table has one here at most.</param>
public sealed record ModelLink(string Name, string Table, IReadOnlyList<string> Columns, Structure.ForeignTarget Target, bool IsUnique);

/// <summary>The tables of a schema and what joins them.</summary>
public sealed record SchemaModel(IReadOnlyList<ModelTable> Tables, IReadOnlyList<ModelLink> Links)
{
    /// <summary>Joins what each engine says of its tables.</summary>
    /// <param name="columns">Table, column, type and whether it is of the primary key.</param>
    /// <param name="links">Name, table, column, schema, table and column of the other side, and what is done on update and on delete. One for each column, in order.</param>
    /// <param name="unique">Table, name of the key and column.</param>
    public static SchemaModel Join(IReadOnlyList<(string Table, string Column, string Type, bool IsPrimary)> columns, IReadOnlyList<string[]> links, IReadOnlyList<(string Table, string Key, string Column)> unique)
    {
        var foreign = links.Select(link => (link[1], link[2])).ToHashSet();
        var keys = unique.GroupBy(row => (row.Table, row.Key)).ToLookup(key => key.Key.Table, key => key.Select(row => row.Column).ToHashSet());
        return new(
            [.. columns.GroupBy(column => column.Table).Select(table => new ModelTable(table.Key, [.. table.Select(column => new ModelColumn(column.Column, column.Type, column.IsPrimary, foreign.Contains((column.Table, column.Column))))]))],
            [.. links.GroupBy(link => (Table: link[1], Name: link[0])).Select(link =>
            {
                var first = link.First();
                List<string> own = [.. link.Select(row => row[2])];
                return new ModelLink(first[0], first[1], own, new(first[3], first[4], [.. link.Select(row => row[5])], first[6], first[7]), keys[first[1]].Any(key => key.IsSubsetOf(own)));
            })]);
    }
}
