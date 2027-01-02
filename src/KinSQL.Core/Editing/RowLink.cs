using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Core.Editing;

/// <summary>Why a row cannot be followed.</summary>
public enum LinkProblem
{
    None,
    /// <summary>A key with any NULL refers to nothing, whatever its other columns have.</summary>
    HasNull,
    /// <summary>A column of the key is not in the rows, like one that the server hides.</summary>
    NotShown,
    /// <summary>The other table does not exist, or the account cannot see it.</summary>
    NoTarget,
    /// <summary>The value that is seen is not enough to find exactly the same rows as the server.</summary>
    NotExact,
}

/// <summary>A foreign key, seen from one of its two tables.</summary>
/// <param name="Target">The other table.</param>
/// <param name="From">The columns of this one.</param>
/// <param name="To">The ones of the other, in the same order. Empty is its primary key, because SQLite lets it be left out.</param>
public sealed record RowLink(SchemaObject Target, IReadOnlyList<string> From, IReadOnlyList<string> To)
{
    /// <summary>It is empty if it has none, like in SQLite.</summary>
    public string Name { get; init; } = "";

    /// <summary>The other table is the one that has the key, so any number of its rows can refer to this one.</summary>
    public bool IsReferring { get; init; }

    /// <summary>For each column, how its texts are compared if it is not the way of the column of the other table. It is written in SQL.</summary>
    public IReadOnlyList<string> Collations { get; init; } = [];

    /// <summary>It joins the rows whose periods meet, and not the ones that are equal. Only PostgreSQL 18 has it.</summary>
    public bool IsOfPeriod { get; init; }

    /// <summary>The foreign keys that a table has.</summary>
    public static IReadOnlyList<RowLink> Of(TableDetails table) =>
        [.. table.Constraints.Where(constraint => constraint is { Kind: ConstraintKind.Foreign, Target: not null })
            .Select(constraint => new RowLink(new(constraint.Target!.Schema, constraint.Target.Table, ObjectKind.Table), constraint.Columns, constraint.Target.Columns) { Name = constraint.Name, IsOfPeriod = constraint.Definition.Contains(", PERIOD ", StringComparison.Ordinal) })];

    /// <summary>The values of its columns in a row, or why they say nothing.</summary>
    public (IReadOnlyList<CellValue> Values, LinkProblem Problem, string Column) Read(SqlDialect dialect, RowView row, IReadOnlyList<ResultColumn> shown)
    {
        var values = new List<CellValue>();
        foreach (var name in From)
        {
            var at = PlaceOf(dialect, name, shown.Count, i => shown[i].Name);
            if (at < 0) return ([], LinkProblem.NotShown, name);
            values.Add(row.Cell(at));
        }
        var empty = values.FindIndex(value => value.IsNull);
        return empty < 0 ? (values, LinkProblem.None, "") : ([], LinkProblem.HasNull, From[empty]);
    }

    /// <summary>What the rows of the other table have to meet.</summary>
    /// <param name="values">The ones of <see cref="Read"/>.</param>
    public (IReadOnlyList<RowFilter> Filters, LinkProblem Problem, string Column) Find(SqlDialect dialect, IReadOnlyList<CellValue> values, TableDetails source, TableDetails target)
    {
        if (target.Columns.Count == 0) return ([], LinkProblem.NoTarget, "");
        var to = To.Count > 0 ? To : target.Constraints.FirstOrDefault(constraint => constraint.Kind == ConstraintKind.Primary)?.Columns ?? [];
        if (to.Count != From.Count) return ([], LinkProblem.NoTarget, "");
        if (IsOfPeriod) return ([], LinkProblem.NotExact, From[^1]);
        var filters = new List<RowFilter>();
        for (var i = 0; i < From.Count; i++)
        {
            if (Column(target, to[i]) is not { } column || Column(source, From[i]) is not { } own) return ([], LinkProblem.NoTarget, "");
            if (Exactly(dialect, values[i], own.Type, column.Type) is not { } literal) return ([], LinkProblem.NotExact, From[i]);
            if (i < Collations.Count && Collations[i].Length > 0) literal += $" COLLATE {Collations[i]}";
            filters.Add(new(column.Name, FilterKind.Equal, Short(values[i])) { Literal = literal });
        }
        return (filters, LinkProblem.None, "");

        TableColumn? Column(TableDetails table, string name) => PlaceOf(dialect, name, table.Columns.Count, i => table.Columns[i].Name) is >= 0 and var at ? table.Columns[at] : null;
    }

    /// <summary>In some databases the key can have the name of a column with other capitals.</summary>
    private static int PlaceOf(SqlDialect dialect, string name, int count, Func<int, string> nameOf)
    {
        for (var i = 0; i < count; i++) if (nameOf(i) == name) return i;
        for (var i = 0; i < count && dialect.ColumnsIgnoreCase; i++) if (nameOf(i).Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private string? Exactly(SqlDialect dialect, CellValue value, string from, string to)
    {
        var text = value.Text();
        // It takes the place of what was not a character, so the value was another one.
        if (!value.IsBinary && text.Contains('\uFFFD')) return null;
        // What cannot be written in a query that only reads, like a control character, cannot be looked for.
        return dialect.KeyLiteral(text, value.IsBinary, from, to, IsReferring) is { } literal && dialect.RefuseToRead($"SELECT {literal}") == null ? literal : null;
    }

    /// <summary>Only to show it.</summary>
    private static string Short(CellValue value)
    {
        const int Most = 100;
        var text = value.Bytes.Length > Most * 4 ? new CellValue(value.Bytes[..(Most * 4)], IsBinary: value.IsBinary).Text() : value.Text();
        return text.Length > Most ? text[..(char.IsHighSurrogate(text[Most - 1]) ? Most - 1 : Most)] + "…" : text;
    }
}
