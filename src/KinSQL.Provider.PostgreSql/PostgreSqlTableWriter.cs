using KinSQL.Core.Connections;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.PostgreSql;

internal sealed class PostgreSqlTableWriter() : TableWriter(PostgreSqlDialect.Instance)
{
    public override bool TracksViews => true;
    public override bool HasIndexesWithoutLocking => true;
    public override IReadOnlyList<string> IndexMethods { get; } = ["btree", "hash", "gin", "gist", "brin"];
    public override IReadOnlyList<string> Types { get; } =
        ["bigint", "integer", "smallint", "numeric(12,2)", "text", "varchar(255)", "boolean", "date", "timestamptz", "timestamp", "time", "uuid", "jsonb", "bytea", "double precision", "real", "inet", "interval"];
    public override string KeyType => "bigint";

    protected override string Describe(ColumnDraft column) =>
        column.Type + (column.IsAuto ? " GENERATED ALWAYS AS IDENTITY" : "") + (column.IsNullable || column.IsPrimary ? "" : " NOT NULL") + (column.Default.Length > 0 && !column.IsAuto ? $" DEFAULT {column.Default}" : "");

    public override IReadOnlyList<string> ChangeColumn(string schema, string table, TableColumn old, ColumnDraft column)
    {
        var name = Dialect.Write(old.Name);
        var was = old.Default ?? "";
        var changesType = column.Type != old.Type;
        var changesDefault = column.Default != was;
        var actions = new List<string>();
        // The old default value may not fit in the new type.
        if (was.Length > 0 && (changesType || (changesDefault && column.Default.Length == 0))) actions.Add($"ALTER COLUMN {name} DROP DEFAULT");
        if (changesType) actions.Add($"ALTER COLUMN {name} TYPE {column.Type} USING {name}::{column.Type}");
        if (column.Default.Length > 0 && (changesDefault || changesType)) actions.Add($"ALTER COLUMN {name} SET DEFAULT {column.Default}");
        if (column.IsNullable != old.IsNullable) actions.Add($"ALTER COLUMN {name} {(column.IsNullable ? "DROP" : "SET")} NOT NULL");
        var statements = new List<string>();
        if (actions.Count > 0) statements.Add($"ALTER TABLE {NameOf(schema, table)}\n  {string.Join(",\n  ", actions)}");
        if (column.Comment != old.Comment) statements.Add(Comment(schema, table, old.Name, column.Comment));
        if (column.Name != old.Name) statements.Add(RenameColumn(schema, table, old.Name, column.Name));
        return statements;
    }

    private string Comment(string schema, string table, string column, string comment) => $"COMMENT ON COLUMN {NameOf(schema, table)}.{Dialect.Write(column)} IS {(comment.Length > 0 ? Text(comment) : "NULL")}";

    protected override IEnumerable<string> CommentColumn(string schema, string table, ColumnDraft column)
    {
        if (column.Comment.Length > 0) yield return Comment(schema, table, column.Name, column.Comment);
    }

    public override string CommentTable(string schema, string table, string comment) => $"COMMENT ON TABLE {NameOf(schema, table)} IS {(comment.Length > 0 ? Text(comment) : "NULL")}";

    public override string CreateIndex(string schema, string table, IndexDraft index) =>
        $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX {(index.WithoutLocking ? "CONCURRENTLY " : "")}{Dialect.Write(index.Name)} ON {NameOf(schema, table)} {(index.Method is { Length: > 0 } and not "btree" ? $"USING {index.Method} " : "")}({Parts(index)})";

    public override string DropIndex(string schema, string table, string index) => $"DROP INDEX {NameOf(schema, index)}";
}
