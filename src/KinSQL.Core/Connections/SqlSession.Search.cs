using System.Globalization;
using KinSQL.Core.Editing;

namespace KinSQL.Core.Connections;

/// <summary>The order is the one in which they are shown when their names are as good as each other.</summary>
public enum FoundKind
{
    Table, View, Column, PrimaryKey, UniqueKey, ForeignKey, Index,
    // In the order of StoredKind.
    Function, Aggregate, WindowFunction, Procedure, Trigger, Sequence, Event,
}

/// <param name="Owner">The table or the view where it is. For those two, it is what was found. What is in no table only has its schema and its name here.</param>
/// <param name="Name">Exactly as the server writes it.</param>
public sealed record FoundObject(SchemaObject Owner, FoundKind Kind, string Name)
{
    /// <summary>What was found, if it is a routine, a trigger, a sequence or an event.</summary>
    public StoredObject? Stored { get; init; }
}

/// <param name="HasMore">There are others after these.</param>
public sealed record FoundPage(IReadOnlyList<FoundObject> Items, bool HasMore);

/// <summary>The part that finds objects by their name.</summary>
public abstract partial class SqlSession
{
    /// <summary>
    /// Finds tables, views, columns, keys, indexes, routines, triggers, sequences and events of all the schemas, except the ones of the system,
    /// by a part of their name. Upper and lower case are the same. First the ones with exactly that name, then the ones that start with it, then the others, always in the same order.
    /// </summary>
    /// <param name="offset">How many to leave out, because they are already known.</param>
    public abstract Task<FoundPage> SearchAsync(string text, int offset, int limit, CancellationToken cancel = default);

    /// <summary>Reads what the next searches need and takes long to read. Without it, the first one does it.</summary>
    public virtual Task PrepareSearchAsync(CancellationToken cancel = default) => Task.CompletedTask;

    /// <summary>Something changed, so what was read for the next searches is not good any more.</summary>
    public virtual void ForgetSearch() { }

    /// <summary>What a search looks for: the text, and the patterns of what has it and of what starts with it, as @p0, @p1 and @p2.</summary>
    protected static string[] Wanted(string text) => [text, $"%{TableRows.Escape(text)}%", $"{TableRows.Escape(text)}%"];

    /// <param name="rows">
    /// The number of the kind, the name, the schema, the table, whether it is a view and, if it is known, the arguments. One more than the limit, if there is.
    /// </param>
    protected static FoundPage PageOf(List<string?[]> rows, int limit) => new([.. rows.Take(limit).Select(Found)], rows.Count > limit);

    private static FoundObject Found(string?[] row)
    {
        var kind = (FoundKind)int.Parse(row[0]!, CultureInfo.InvariantCulture);
        var (name, schema, table) = (row[1]!, row[2]!, row[3]!);
        return new(new(schema, table, row[4] == "1" ? ObjectKind.View : ObjectKind.Table), kind, name)
        {
            Stored = kind < FoundKind.Function ? null : new(schema, name, kind - FoundKind.Function + StoredKind.Function, row.Length > 5 ? row[5] : null, kind == FoundKind.Trigger ? table : ""),
        };
    }

    /// <summary>The number of the kind in the results of a search.</summary>
    protected static int FoundNumber(StoredKind kind) => (int)FoundKind.Function + (int)kind;
}
