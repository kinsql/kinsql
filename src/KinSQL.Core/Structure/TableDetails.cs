using KinSQL.Core.Connections;

namespace KinSQL.Core.Structure;

/// <param name="Text">The name of the column, or the expression.</param>
public sealed record IndexPart(string Text, bool IsExpression = false, bool IsDescending = false);

/// <param name="Method">Like btree. It is empty if the database has only one.</param>
/// <param name="Bytes">How much it takes, if the server says it.</param>
/// <param name="Reads">How many times it was used, if the server counts it.</param>
/// <param name="Condition">It only has the rows that meet it. It is empty if it has all.</param>
/// <param name="IsOfConstraint">It exists because of a key, so it is dropped with it.</param>
public sealed record TableIndex(string Name, IReadOnlyList<IndexPart> Parts, string Method, bool IsPrimary, bool IsUnique, long? Bytes = null, long? Reads = null, string Condition = "", bool IsOfConstraint = false, bool IsValid = true);

public enum ConstraintKind { Primary, Unique, Foreign, Check, Other }

/// <summary>Where a foreign key goes.</summary>
/// <param name="OnUpdate">Like NO ACTION or CASCADE.</param>
public sealed record ForeignTarget(string Schema, string Table, IReadOnlyList<string> Columns, string OnUpdate, string OnDelete);

/// <param name="Columns">The ones that it is about, if they are known.</param>
/// <param name="Definition">As it is written in SQL, without its name.</param>
/// <param name="IsValid">If not, the rows that were there before may not meet it.</param>
public sealed record TableConstraint(string Name, ConstraintKind Kind, IReadOnlyList<string> Columns, string Definition, ForeignTarget? Target = null, bool IsValid = true);

/// <summary>What a table or a view has, to show it whole.</summary>
/// <param name="Columns">Their default values are SQL.</param>
public sealed record TableDetails(IReadOnlyList<TableColumn> Columns)
{
    public string Comment { get; init; } = "";
    public IReadOnlyList<TableIndex> Indexes { get; init; } = [];
    public IReadOnlyList<TableConstraint> Constraints { get; init; } = [];

    /// <summary>The views that read it.</summary>
    public IReadOnlyList<SchemaObject> Dependents { get; init; } = [];

    /// <summary>The tables with a foreign key to it.</summary>
    public IReadOnlyList<SchemaObject> ReferencedBy { get; init; } = [];

    /// <summary>What a view reads.</summary>
    public IReadOnlyList<SchemaObject> DependsOn { get; init; } = [];

    /// <summary>Since when the reads of the indexes are counted, as the server says it.</summary>
    public string CountedSince { get; init; } = "";

    /// <summary>It is a view that keeps its rows, or something else that cannot be replaced.</summary>
    public bool IsMaterialized { get; init; }
}

public enum DefinitionKind { Object, Index, Comment, Trigger, Grant }

/// <summary>A part of the SQL that makes a table again.</summary>
public sealed record DefinitionPart(DefinitionKind Kind, string Sql);

/// <param name="Scope">Where it is allowed: the object, its schema or the whole server.</param>
public sealed record Grant(string Grantee, IReadOnlyList<string> Privileges, GrantScope Scope, bool CanGrant = false);

public enum GrantScope { Object, Schema, Server }
