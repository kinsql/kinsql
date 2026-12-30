namespace KinSQL.Core.Connections;

public enum ObjectKind { Table, View }

public sealed record SchemaObject(string Schema, string Name, ObjectKind Kind);

public sealed record TableColumn(string Name, string Type, bool IsNullable, string? Default, bool IsGenerated);

/// <param name="IsPrimary">If not, it is a unique key.</param>
public sealed record TableKey(string Name, bool IsPrimary, IReadOnlyList<string> Columns);

/// <param name="CanUndo">If not, its engine saves each change at once, also inside a transaction.</param>
public sealed record TableInfo(IReadOnlyList<TableColumn> Columns, IReadOnlyList<TableKey> Keys, bool CanUndo = true);
