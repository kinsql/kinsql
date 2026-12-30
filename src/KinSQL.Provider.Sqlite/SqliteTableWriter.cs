using KinSQL.Core.Connections;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.Sqlite;

/// <summary>SQLite can add, drop and rename columns, and nothing else of a table that exists.</summary>
internal sealed class SqliteTableWriter() : TableWriter(SqliteDialect.Instance)
{
    public override bool ChangesColumns => false;
    public override bool ChangesConstraints => false;
    public override bool HasComments => false;
    public override IReadOnlyList<string> Types { get; } = ["INTEGER", "TEXT", "REAL", "NUMERIC", "BLOB", "DATE", "DATETIME", "BOOLEAN"];
    public override string KeyType => "INTEGER";

    // Any other type of key can be empty, and it does not get the next number.
    protected override bool DescribesKey(ColumnDraft column) => column.Type.Equals("INTEGER", StringComparison.OrdinalIgnoreCase);

    protected override string Describe(ColumnDraft column)
    {
        if (column.IsPrimary && DescribesKey(column)) return $"{column.Type} PRIMARY KEY{(column.IsAuto ? " AUTOINCREMENT" : "")}";
        // A function needs them.
        var value = column.Default.Contains('(') && !column.Default.StartsWith('(') ? $"({column.Default})" : column.Default;
        return $"{column.Type}{(column.IsNullable ? "" : " NOT NULL")}{(value.Length > 0 ? $" DEFAULT {value}" : "")}".TrimStart();
    }

    // The other table is always in the same file.
    protected override string Describe(ForeignKeyDraft key, string schema) => base.Describe(key with { Target = key.Target with { Schema = "" } }, schema);

    public override IReadOnlyList<string> ChangeColumn(string schema, string table, TableColumn old, ColumnDraft column) =>
        column.Name == old.Name ? [] : [RenameColumn(schema, table, old.Name, column.Name)];

    public override string CommentTable(string schema, string table, string comment) => throw new NotSupportedException();

    public override string CreateIndex(string schema, string table, IndexDraft index) =>
        $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX {NameOf(schema, index.Name)} ON {Dialect.Write(table)} ({Parts(index)})";

    public override string DropIndex(string schema, string table, string index) => $"DROP INDEX {NameOf(schema, index)}";

    // It has no CREATE OR REPLACE.
    public override IReadOnlyList<string> ReplaceView(string schema, string name, string sql) => [$"DROP VIEW {NameOf(schema, name)}", sql];
}
