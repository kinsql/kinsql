namespace KinSQL.Core.Connections;

public enum ObjectKind { Table, View }

public sealed record SchemaObject(string Schema, string Name, ObjectKind Kind);

/// <param name="IsAuto">If no value is given, the database gives the next number.</param>
/// <param name="Comment">What whoever made the table wrote about it.</param>
public sealed record TableColumn(string Name, string Type, bool IsNullable, string? Default, bool IsGenerated, bool IsAuto = false, string Comment = "")
{
    /// <summary>How the server writes what follows its name, if a change needs to say it all again.</summary>
    public string Source { get; init; } = "";
}

/// <param name="IsPrimary">If not, it is a unique key.</param>
public sealed record TableKey(string Name, bool IsPrimary, IReadOnlyList<string> Columns);

/// <param name="CanUndo">If not, its engine saves each change at once, also inside a transaction.</param>
public sealed record TableInfo(IReadOnlyList<TableColumn> Columns, IReadOnlyList<TableKey> Keys, bool CanUndo = true);
