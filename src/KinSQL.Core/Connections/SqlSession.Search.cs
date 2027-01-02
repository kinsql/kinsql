using KinSQL.Core.Editing;

namespace KinSQL.Core.Connections;

/// <summary>The order is the one in which they are shown when their names are as good as each other.</summary>
public enum FoundKind { Table, View, Column, PrimaryKey, UniqueKey, ForeignKey, Index }

/// <param name="Owner">The table or the view where it is. For those two, it is what was found.</param>
/// <param name="Name">Exactly as the server writes it.</param>
public sealed record FoundObject(SchemaObject Owner, FoundKind Kind, string Name);

/// <param name="HasMore">There are others after these.</param>
public sealed record FoundPage(IReadOnlyList<FoundObject> Items, bool HasMore);

/// <summary>The part that finds objects by their name.</summary>
public abstract partial class SqlSession
{
    /// <summary>
    /// Finds tables, views, columns, keys and indexes of all the schemas, except the ones of the system, by a part of their name. Upper and
    /// lower case are the same. First the ones with exactly that name, then the ones that start with it, then the others, always in the same order.
    /// </summary>
    /// <param name="offset">How many to leave out, because they are already known.</param>
    public abstract Task<FoundPage> SearchAsync(string text, int offset, int limit, CancellationToken cancel = default);

    /// <summary>What a search looks for: the text, and the patterns of what has it and of what starts with it, as @p0, @p1 and @p2.</summary>
    protected static string[] Wanted(string text) => [text, $"%{TableRows.Escape(text)}%", $"{TableRows.Escape(text)}%"];

    /// <param name="rows">The number of the kind, the name, the schema, the table and whether it is a view. One more than the limit, if there is.</param>
    protected static FoundPage PageOf(List<string?[]> rows, int limit) => new(
        [.. rows.Take(limit).Select(row => new FoundObject(new(row[2]!, row[3]!, row[4] == "1" ? ObjectKind.View : ObjectKind.Table), (FoundKind)(row[0]![0] - '0'), row[1]!))],
        rows.Count > limit);
}
