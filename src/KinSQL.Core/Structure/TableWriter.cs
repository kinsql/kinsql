using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Structure;

/// <param name="Type">SQL, like numeric(12,2).</param>
/// <param name="Default">SQL. It is empty if there is none.</param>
/// <param name="IsAuto">The database gives the next number.</param>
public sealed record ColumnDraft(string Name, string Type, bool IsNullable = true, string Default = "", string Comment = "", bool IsPrimary = false, bool IsAuto = false);

public sealed record ForeignKeyDraft(string Name, IReadOnlyList<string> Columns, ForeignTarget Target);

/// <param name="WithoutLocking">It takes longer, and the table can be written in the meantime.</param>
public sealed record IndexDraft(string Name, IReadOnlyList<IndexPart> Parts, bool IsUnique = false, string Method = "", bool WithoutLocking = false);

public sealed record TableDraft(string Schema, string Name, IReadOnlyList<ColumnDraft> Columns)
{
    public string Comment { get; init; } = "";
    public IReadOnlyList<ForeignKeyDraft> ForeignKeys { get; init; } = [];
    public IReadOnlyList<IndexDraft> Indexes { get; init; } = [];
}

/// <summary>
/// Writes the SQL that changes how a table is. It only writes: the user sees it before it runs. Types, default values
/// and conditions are SQL that the user wrote, so they are not changed.
/// </summary>
public abstract class TableWriter(SqlDialect dialect)
{
    protected SqlDialect Dialect { get; } = dialect;

    /// <summary>Whether several changes are made together or none of them.</summary>
    public virtual bool ChangesTogether => true;

    /// <summary>Whether the type, the NULL and the default value of a column can change.</summary>
    public virtual bool ChangesColumns => true;

    /// <summary>Whether a constraint can be added to a table that exists, or dropped from it.</summary>
    public virtual bool ChangesConstraints => true;

    public virtual bool HasComments => true;

    /// <summary>Whether the database makes an index for each foreign key.</summary>
    public virtual bool IndexesForeignKeys => false;

    /// <summary>Whether it refuses to drop a table that a view needs, unless it is told to drop both.</summary>
    public virtual bool TracksViews => false;

    /// <summary>Whether an index can be made while the table is written.</summary>
    public virtual bool HasIndexesWithoutLocking => false;

    /// <summary>Whether this version keeps the order of an index. The other ones accept it, and do nothing with it.</summary>
    public virtual bool OrdersIndexes(string serverVersion) => true;

    /// <summary>Whether this version applies the conditions of a table. The other ones accept them, and do nothing with them.</summary>
    public virtual bool AppliesChecks(string serverVersion) => true;

    /// <summary>The first one is the usual one. It is empty if there is nothing to choose.</summary>
    public virtual IReadOnlyList<string> IndexMethods => [];

    /// <summary>The types that are used the most.</summary>
    public abstract IReadOnlyList<string> Types { get; }

    /// <summary>The type of a new key.</summary>
    public abstract string KeyType { get; }

    public static IReadOnlyList<string> Actions { get; } = ["NO ACTION", "RESTRICT", "CASCADE", "SET NULL", "SET DEFAULT"];

    public string NameOf(string schema, string name) => schema.Length > 0 ? $"{Dialect.Write(schema)}.{Dialect.Write(name)}" : Dialect.Write(name);

    protected string List(IEnumerable<string> names) => string.Join(", ", names.Select(Dialect.Write));

    protected string Text(string text) => Dialect.Literal(text, false, "text");

    // Columns

    /// <summary>What follows the name of a new column.</summary>
    protected abstract string Describe(ColumnDraft column);

    public virtual IReadOnlyList<string> AddColumn(string schema, string table, ColumnDraft column) =>
        [$"ALTER TABLE {NameOf(schema, table)} ADD COLUMN {Dialect.Write(column.Name)} {Describe(column)}", .. CommentColumn(schema, table, column)];

    /// <summary>Only writes what is different. The name changes at the end.</summary>
    public abstract IReadOnlyList<string> ChangeColumn(string schema, string table, TableColumn old, ColumnDraft column);

    protected string RenameColumn(string schema, string table, string old, string name) => $"ALTER TABLE {NameOf(schema, table)} RENAME COLUMN {Dialect.Write(old)} TO {Dialect.Write(name)}";

    public string DropColumn(string schema, string table, string column) => $"ALTER TABLE {NameOf(schema, table)} DROP COLUMN {Dialect.Write(column)}";

    protected virtual IEnumerable<string> CommentColumn(string schema, string table, ColumnDraft column) => [];

    public abstract string CommentTable(string schema, string table, string comment);

    // Tables

    public virtual IReadOnlyList<string> Create(TableDraft table)
    {
        var statements = new List<string> { $"CREATE TABLE {NameOf(table.Schema, table.Name)} (\n  {string.Join(",\n  ", Body(table))}\n){Options(table)}" };
        statements.AddRange(table.Indexes.Select(index => CreateIndex(table.Schema, table.Name, index)));
        if (HasComments && Options(table).Length == 0 && table.Comment.Length > 0) statements.Add(CommentTable(table.Schema, table.Name, table.Comment));
        foreach (var column in table.Columns) statements.AddRange(CommentColumn(table.Schema, table.Name, column));
        return statements;
    }

    /// <summary>What follows the columns.</summary>
    protected virtual string Options(TableDraft table) => "";

    /// <summary>The columns with their types aligned, and then the keys.</summary>
    private IEnumerable<string> Body(TableDraft table)
    {
        var width = table.Columns.Select(column => Dialect.Write(column.Name).Length).DefaultIfEmpty().Max();
        foreach (var column in table.Columns) yield return $"{Dialect.Write(column.Name).PadRight(width)}  {Describe(column)}";
        // SQLite only gives the next number if the key is written with its column.
        if (table.Columns.Where(column => column.IsPrimary).ToList() is { Count: > 0 } key && !(key is [var only] && DescribesKey(only))) yield return $"PRIMARY KEY ({List(key.Select(column => column.Name))})";
        foreach (var foreign in table.ForeignKeys) yield return $"{(foreign.Name.Length > 0 ? $"CONSTRAINT {Dialect.Write(foreign.Name)} " : "")}{Describe(foreign, table.Schema)}";
    }

    /// <summary>Whether <see cref="Describe(ColumnDraft)"/> already says that it is the key.</summary>
    protected virtual bool DescribesKey(ColumnDraft column) => false;

    protected virtual string Describe(ForeignKeyDraft key, string schema)
    {
        var target = key.Target;
        var text = $"FOREIGN KEY ({List(key.Columns)}) REFERENCES {NameOf(target.Schema, target.Table)} ({List(target.Columns)})";
        if (target.OnUpdate is { Length: > 0 } and not "NO ACTION") text += $" ON UPDATE {target.OnUpdate}";
        return target.OnDelete is { Length: > 0 } and not "NO ACTION" ? $"{text} ON DELETE {target.OnDelete}" : text;
    }

    /// <param name="withDependents">Drops also the views that need it.</param>
    public string Drop(string schema, string name, bool isView, bool isMaterialized = false, bool withDependents = false) =>
        $"DROP {(isMaterialized ? "MATERIALIZED VIEW" : isView ? "VIEW" : "TABLE")} {NameOf(schema, name)}{(withDependents ? " CASCADE" : "")}";

    // Indexes and constraints

    public virtual string CreateIndex(string schema, string table, IndexDraft index) =>
        $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX {Dialect.Write(index.Name)} ON {NameOf(schema, table)} ({Parts(index)})";

    protected string Parts(IndexDraft index) => string.Join(", ", index.Parts.Select(part => $"{(part.IsExpression ? $"({part.Text})" : Dialect.Write(part.Text))}{(part.IsDescending ? " DESC" : "")}"));

    public abstract string DropIndex(string schema, string table, string index);

    public string AddForeignKey(string schema, string table, ForeignKeyDraft key) => AddConstraint(schema, table, key.Name, Describe(key, schema));
    public string AddUnique(string schema, string table, string name, IReadOnlyList<string> columns) => AddConstraint(schema, table, name, $"UNIQUE ({List(columns)})");
    public string AddPrimary(string schema, string table, IReadOnlyList<string> columns) => AddConstraint(schema, table, "", $"PRIMARY KEY ({List(columns)})");
    public string AddCheck(string schema, string table, string name, string condition) => AddConstraint(schema, table, name, $"CHECK ({condition})");

    private string AddConstraint(string schema, string table, string name, string definition) =>
        $"ALTER TABLE {NameOf(schema, table)} ADD {(name.Length > 0 ? $"CONSTRAINT {Dialect.Write(name)} " : "")}{definition}";

    public virtual string DropConstraint(string schema, string table, TableConstraint constraint) => $"ALTER TABLE {NameOf(schema, table)} DROP CONSTRAINT {Dialect.Write(constraint.Name)}";

    // Views

    /// <summary>What has to run for a view to be like the text says.</summary>
    /// <param name="sql">It starts with CREATE, and it has the name of the view.</param>
    public virtual IReadOnlyList<string> ReplaceView(string schema, string name, string sql) => [sql];
}
