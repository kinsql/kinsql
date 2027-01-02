using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Editing;

public enum FilterKind { Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual, Contains, StartsWith, OneOf, IsNull, IsNotNull }

/// <param name="Value">As the user writes it. For <see cref="FilterKind.OneOf"/>, separated by commas.</param>
public sealed record RowFilter(string Column, FilterKind Kind, string Value = "")
{
    public bool NeedsValue => Kind is not (FilterKind.IsNull or FilterKind.IsNotNull);

    /// <summary>The exact value in SQL, if it was not written by the user. Then <see cref="Value"/> only shows it.</summary>
    public string? Literal { get; init; }
}

public sealed record RowOrder(string Column, bool IsDescending = false);

/// <summary>Writes the query that shows a part of a table.</summary>
public static class TableRows
{
    /// <param name="limit">Null is all of them.</param>
    /// <param name="key">What says which row it is. Without an order, two pages could have the same row.</param>
    public static string Select(SqlDialect dialect, string name, IReadOnlyList<TableColumn> columns, IReadOnlyList<RowFilter> filters, RowOrder? order, IReadOnlyList<string> key, int? limit, long offset = 0)
    {
        var sql = $"SELECT * FROM {name}";
        if (filters.Count > 0) sql += $"\nWHERE {string.Join("\n  AND ", filters.Select(filter => Condition(dialect, columns, filter)))}";
        List<string> sorted = order == null ? [] : [dialect.Write(order.Column) + (order.IsDescending ? " DESC" : "")];
        sorted.AddRange(key.Where(column => column != order?.Column).Select(dialect.Write));
        if (sorted.Count > 0) sql += $"\nORDER BY {string.Join(", ", sorted)}";
        return limit == null ? sql : $"{sql}\nLIMIT {limit}{(offset > 0 ? $" OFFSET {offset}" : "")}";
    }

    /// <exception cref="FormatException">The value cannot be of the column.</exception>
    public static string Condition(SqlDialect dialect, IReadOnlyList<TableColumn> columns, RowFilter filter)
    {
        var column = dialect.Write(filter.Column);
        var type = columns.FirstOrDefault(known => known.Name == filter.Column)?.Type ?? "";
        if (filter.Literal is { } exact) return $"{column} = {exact}";
        string Literal(string value) => dialect.Literal(value, dialect.IsBinary(type, value), type);
        return filter.Kind switch
        {
            FilterKind.IsNull => $"{column} IS NULL",
            FilterKind.IsNotNull => $"{column} IS NOT NULL",
            FilterKind.Contains => dialect.Like(column, $"%{Escape(filter.Value)}%"),
            FilterKind.StartsWith => dialect.Like(column, $"{Escape(filter.Value)}%"),
            FilterKind.OneOf => $"{column} IN ({string.Join(", ", filter.Value.Split(',', StringSplitOptions.TrimEntries).Select(Literal))})",
            _ => $"{column} {Sign(filter.Kind)} {Literal(filter.Value)}",
        };
    }

    public static string Sign(FilterKind kind) => kind switch
    {
        FilterKind.Equal => "=",
        FilterKind.NotEqual => "<>",
        FilterKind.Greater => ">",
        FilterKind.GreaterOrEqual => ">=",
        FilterKind.Less => "<",
        FilterKind.LessOrEqual => "<=",
        _ => "",
    };

    /// <summary>In a pattern, leaves a text as only letters.</summary>
    internal static string Escape(string text) => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
