using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.MySql;

internal sealed class MySqlTableWriter() : TableWriter(MySqlDialect.Instance)
{
    // The server saves each change of a table at once.
    public override bool ChangesTogether => false;
    public override bool IndexesForeignKeys => true;
    public override IReadOnlyList<string> IndexMethods { get; } = ["BTREE", "FULLTEXT", "SPATIAL"];
    public override IReadOnlyList<string> Types { get; } =
        ["bigint", "int", "smallint", "tinyint(1)", "decimal(12,2)", "varchar(255)", "char(36)", "text", "longtext", "date", "datetime", "timestamp", "time", "json", "blob", "double", "float", "enum('a','b')"];
    public override string KeyType => "bigint";

    protected override string Describe(ColumnDraft column) => string.Join(' ', new[]
    {
        column.Type,
        // Without it, the first column with the type timestamp does not accept NULL.
        column.IsPrimary ? "" : column.IsNullable ? "NULL" : "NOT NULL",
        column.IsAuto ? "AUTO_INCREMENT" : DefaultClause(column.Default),
        column.Comment.Length > 0 ? $"COMMENT {Text(column.Comment)}" : "",
    }.Where(part => part.Length > 0));

    private static string DefaultClause(string value)
    {
        if (value.Length == 0) return "";
        // An expression needs parentheses, and the time of now does not accept them in 5.7.
        var isExpression = value.Contains('(') && !value.StartsWith('(') && !value.StartsWith('\'')
            && !value.StartsWith("current_timestamp", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("now(", StringComparison.OrdinalIgnoreCase);
        return $"DEFAULT {(isExpression ? $"({value})" : value)}";
    }

    protected override string Options(TableDraft table) => table.Comment.Length > 0 ? $" COMMENT = {Text(table.Comment)}" : "";

    public override string CommentTable(string schema, string table, string comment) => $"ALTER TABLE {NameOf(schema, table)} COMMENT = {Text(comment)}";

    // What a column has

    private static readonly HashSet<string> Starts = new(StringComparer.OrdinalIgnoreCase)
    {
        "CHARACTER", "COLLATE", "GENERATED", "AS", "NOT", "NULL", "DEFAULT", "ON", "AUTO_INCREMENT", "COMMENT", "CHECK", "INVISIBLE", "STORAGE", "COLUMN_FORMAT", "REF_SYSTEM_ID", "SRID", "WITHOUT", "WITH", "COMPRESSED",
    };

    /// <summary>
    /// The parts of what follows the name of a column, as SHOW CREATE TABLE writes them. The first one is the type, and
    /// it has no word.
    /// </summary>
    internal static List<(string Word, string Text)> Clauses(string source)
    {
        var clauses = new List<(string, string)>();
        var pieces = SqlParts.Pieces(source, MySqlDialect.Instance.Syntax);
        var (word, start) = ("", 0);
        for (var i = 1; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var isStart = piece.Kind == TokenKind.ExecutableComment || (piece.Kind == TokenKind.Word && Starts.Contains(piece.Text)
                // NOT NULL, DEFAULT NULL and GENERATED ALWAYS AS are each one part.
                && !(piece.Is("NULL") && (pieces[i - 1].Is("NOT") || pieces[i - 1].Is("DEFAULT"))) && !(piece.Is("AS") && word == "GENERATED"));
            if (!isStart) continue;
            clauses.Add((word, source[start..piece.Start].Trim()));
            (word, start) = (piece.Kind == TokenKind.ExecutableComment ? "/*" : piece.Text.ToUpperInvariant(), piece.Start);
        }
        clauses.Add((word, source[start..].Trim()));
        return clauses;
    }

    /// <summary>The default value as it is written in SQL, or null.</summary>
    internal static string? DefaultOf(List<(string Word, string Text)> clauses) =>
        clauses.FirstOrDefault(clause => clause.Word == "DEFAULT").Text is { } text && text[7..].Trim() is var value && !value.Equals("NULL", StringComparison.OrdinalIgnoreCase) ? value : null;

    /// <summary>MySQL forgets what is not said again, so it is written from what the column has now.</summary>
    public override IReadOnlyList<string> ChangeColumn(string schema, string table, TableColumn old, ColumnDraft column)
    {
        if (old.Source.Length == 0) throw new ArgumentException("It is not known what the column has", nameof(old));
        var was = Clauses(old.Source);
        var isSame = column.Type == old.Type && column.IsNullable == old.IsNullable && column.Default == (old.Default ?? "") && column.Comment == old.Comment;
        if (isSame && column.Name == old.Name) return [];
        var isGenerated = was.Exists(clause => clause.Word is "GENERATED" or "AS");
        var parts = new List<string> { column.Type == old.Type ? was[0].Text : column.Type };
        foreach (var (word, text) in was.Skip(1))
        {
            switch (word)
            {
                // The new type may not have texts.
                case "CHARACTER" or "COLLATE" when column.Type != old.Type && !IsText(column.Type): continue;
                case "NULL": continue;
                case "NOT" when !isGenerated: continue;
                case "DEFAULT" or "COMMENT": continue;
                default: parts.Add(text); break;
            }
        }
        // They go after the type and its letters, and before what else there is.
        var at = 1 + was.Skip(1).TakeWhile(clause => clause.Word is "CHARACTER" or "COLLATE").Count(clause => parts.Contains(clause.Text));
        if (!isGenerated) parts.InsertRange(at, new[] { column.IsNullable ? "NULL" : "NOT NULL", DefaultClause(column.Default) }.Where(part => part.Length > 0));
        if (column.Comment.Length > 0) parts.Insert(parts.FindIndex(part => part.StartsWith("CHECK", StringComparison.OrdinalIgnoreCase)) is >= 0 and var check ? check : parts.Count, $"COMMENT {Text(column.Comment)}");
        var change = column.Name == old.Name ? $"MODIFY COLUMN {Dialect.Write(old.Name)}" : $"CHANGE COLUMN {Dialect.Write(old.Name)} {Dialect.Write(column.Name)}";
        return [$"ALTER TABLE {NameOf(schema, table)} {change} {string.Join(' ', parts)}"];
    }

    private static bool IsText(string type) => type.Contains("char", StringComparison.OrdinalIgnoreCase) || type.Contains("text", StringComparison.OrdinalIgnoreCase)
        || type.StartsWith("enum", StringComparison.OrdinalIgnoreCase) || type.StartsWith("set", StringComparison.OrdinalIgnoreCase);

    // Indexes and constraints

    public override bool OrdersIndexes(string serverVersion) => IsAtLeast(serverVersion, new(8, 0), new(10, 8));

    public override bool AppliesChecks(string serverVersion) => IsAtLeast(serverVersion, new(8, 0, 16), new(10, 2, 1));

    private static bool IsAtLeast(string serverVersion, Version mySql, Version maria) =>
        Version.TryParse(serverVersion.Split(' ')[^1], out var version) && version >= (serverVersion.StartsWith("MariaDB", StringComparison.Ordinal) ? maria : mySql);

    public override string CreateIndex(string schema, string table, IndexDraft index) =>
        $"CREATE {(index.IsUnique ? "UNIQUE " : index.Method is "FULLTEXT" or "SPATIAL" ? index.Method + " " : "")}INDEX {Dialect.Write(index.Name)} ON {NameOf(schema, table)} ({Parts(index)})";

    public override string DropIndex(string schema, string table, string index) => $"ALTER TABLE {NameOf(schema, table)} DROP INDEX {Dialect.Write(index)}";

    public override string DropConstraint(string schema, string table, TableConstraint constraint) => $"ALTER TABLE {NameOf(schema, table)} " + constraint.Kind switch
    {
        ConstraintKind.Primary => "DROP PRIMARY KEY",
        ConstraintKind.Unique => $"DROP INDEX {Dialect.Write(constraint.Name)}",
        ConstraintKind.Foreign => $"DROP FOREIGN KEY {Dialect.Write(constraint.Name)}",
        _ => $"DROP CONSTRAINT {Dialect.Write(constraint.Name)}",
    };
}
