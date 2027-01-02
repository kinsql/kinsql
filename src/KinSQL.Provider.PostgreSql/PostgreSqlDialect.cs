using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Provider.PostgreSql;

public sealed class PostgreSqlDialect : SqlDialect
{
    /// <summary>
    /// Functions that change the server and that a read-only transaction lets run. An account can
    /// have others, so this only avoids accidents: what protects a server is an account that can only read.
    /// </summary>
    private static readonly HashSet<string> Effects =
    [
        "pg_terminate_backend", "pg_cancel_backend", "pg_reload_conf", "pg_rotate_logfile", "pg_promote", "pg_switch_wal",
        "pg_create_restore_point", "pg_backup_start", "pg_backup_stop", "pg_drop_replication_slot", "pg_create_physical_replication_slot",
        "pg_create_logical_replication_slot", "pg_logical_emit_message", "pg_wal_replay_pause", "pg_wal_replay_resume",
        "pg_stat_reset", "pg_stat_reset_shared", "pg_stat_statements_reset", "pg_log_backend_memory_contexts",
        "lo_export", "lo_import", "pg_file_write", "pg_file_unlink", "pg_file_rename", "pg_execute_server_program",
        "dblink", "dblink_exec", "dblink_connect", "set_config", "pg_advisory_lock", "pg_advisory_lock_shared",
        // They run the SQL of a text, where the other ones would not be seen.
        "query_to_xml", "query_to_xmlschema", "query_to_xml_and_xmlschema", "ts_stat", "ts_rewrite",
    ];

    public static PostgreSqlDialect Instance { get; } = new();

    // The session turns on the mode in which a backslash is a normal character.
    public override SqlSyntax Syntax { get; } = new()
    {
        EscapeStrings = true,
        DollarStrings = true,
        NestedComments = true,
        ReturnEndsComment = true,
        ValueMark = '$',
    };

    protected override IReadOnlySet<string> Reads { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "select", "with", "values", "table", "show", "explain",
    };

    public override IReadOnlyList<string> OwnKeywords { get; } =
    [
        "ARRAY", "BOTH", "CONCURRENTLY", "COPY", "DO", "EXTENSION", "FETCH", "FILTER", "FREEZE", "ILIKE", "INITIALLY", "LATERAL", "LEADING",
        "MATERIALIZED", "NOTNULL", "ONLY", "PLACING", "REFRESH", "SEQUENCE", "SIMILAR", "SOME", "TABLESAMPLE", "TRAILING", "TYPE", "USER", "VACUUM", "VERBOSE",
    ];

    protected override IReadOnlySet<string> Reserved { get; } = new HashSet<string>((
        "analyse analyze any array asymmetric authorization binary both cast collate collation column concurrently constraint cross current_catalog " +
        "current_date current_role current_schema current_time current_timestamp current_user default deferrable do end except false fetch for foreign freeze " +
        "from full grant ilike initially inner intersect into isnull lateral leading localtime localtimestamp natural notnull offset only overlaps placing " +
        "primary references returning right session_user similar some symmetric system_user table tablesample then to trailing true unique user using variadic " +
        "verbose when window").Split(' '));

    public override IReadOnlyList<string> OwnFunctions { get; } =
    [
        "AGE", "ARRAY_AGG", "ARRAY_LENGTH", "DATE_PART", "DATE_TRUNC", "EXTRACT", "FORMAT", "GENERATE_SERIES", "GREATEST", "JSONB_AGG",
        "JSONB_BUILD_OBJECT", "JSON_AGG", "LEAST", "LPAD", "MD5", "NOW", "PG_SIZE_PRETTY", "PG_TOTAL_RELATION_SIZE", "POSITION", "RANDOM",
        "REGEXP_REPLACE", "SPLIT_PART", "STRING_AGG", "TO_CHAR", "TO_DATE", "TO_NUMBER", "TO_TIMESTAMP", "UNNEST",
    ];

    // The rows of COPY … FROM STDIN are not SQL.
    protected override bool IsNotFollowed(IReadOnlyList<string> words) => words[0] == "copy" && (words.Contains("stdin") || words.Contains("stdout"));

    public override bool HasClientCommands => true;

    public override bool IsCopyFromFile(string sql)
    {
        var words = new List<string>();
        var scanner = new SqlScanner(sql, Syntax);
        while (scanner.Next())
        {
            if (scanner.Kind == TokenKind.Word) words.Add(scanner.Text.ToString().ToLowerInvariant());
        }
        return words is ["copy", ..] && words.IndexOf("stdin") is > 0 and var at && words[at - 1] == "from" && !words.Contains("binary");
    }

    // It only accepts texts.
    public override string Like(string column, string pattern) => $"{column}::text ILIKE {TextLiteral(pattern)}";

    public override bool ColumnsIgnoreCase => false;
    public override string Resolve(string name, bool isQuoted) => isQuoted ? name : name.ToLowerInvariant();

    // As a text, 1.5 is refused by a column of integers. As a number, it is rounded.
    protected override bool IsNumeric(string type, string text) => type is "integer" or "bigint" or "smallint" && !text.Contains('.');
    // With its own type, the server compares two different ones like the key does, and it converts nothing that cannot be.
    public override string? KeyLiteral(string text, bool isBinary, string from, string to, bool isReferred) =>
        from == to ? Literal(text, isBinary, to) : $"{(isBinary ? Literal(text, true, from) : TextLiteral(text))}::{from}";

    public override bool IsBinary(string type, string value) => type == "bytea";
    public override ColumnType TypeOf(string type, bool isResult = false)
    {
        var (name, numbers) = ColumnType.Split(type);
        var first = numbers.Length > 0 ? numbers[0] : (int?)null;
        return name switch
        {
            "smallint" => new(TypeFamily.Integer, name) { Min = short.MinValue, Max = short.MaxValue },
            "integer" => new(TypeFamily.Integer, name) { Min = int.MinValue, Max = int.MaxValue },
            "bigint" => new(TypeFamily.Integer, name) { Min = long.MinValue, Max = long.MaxValue },
            "numeric" => first is { } digits ? new(TypeFamily.Decimal, name) { Digits = digits, Scale = numbers.Length > 1 ? numbers[1] : 0 } : new(TypeFamily.Decimal, name),
            "real" => new(TypeFamily.Real, name) { IsSingle = true },
            "double precision" => new(TypeFamily.Real, name),
            "boolean" => new(TypeFamily.Boolean, name),
            "text" or "character varying" => new(TypeFamily.Text, name) { Length = first ?? long.MaxValue },
            "character" => new(TypeFamily.Text, name) { Length = first ?? long.MaxValue, IsPadded = true },
            "bytea" => new(TypeFamily.Bytes, name),
            "date" => new(TypeFamily.Date, name),
            "timestamp without time zone" or "timestamp with time zone" => new(TypeFamily.Moment, name) { Fraction = first ?? 6, HasZone = name.Contains(" with ") },
            "time without time zone" or "time with time zone" => new(TypeFamily.Time, name) { Fraction = first ?? 6, HasZone = name.Contains(" with ") },
            _ => new(TypeFamily.Other, type),
        };
    }

    protected override string BytesLiteral(ReadOnlySpan<char> hex) => $@"'\x{hex}'";

    public override string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    protected override Refusal? RefuseToRead(IReadOnlyList<string> words)
    {
        foreach (var word in words)
        {
            var name = word.StartsWith('"') ? word.Trim('"') : word;
            if (Effects.Contains(name)) return new(RefusalReason.HasEffects, name);
        }
        // U&"pg\005fcancel_backend" is another way to write a name, that would hide it.
        for (var i = 2; i < words.Count; i++)
        {
            if (words[i - 2] == "u" && words[i - 1].Length == 0 && words[i].StartsWith('"') && (words[i].Contains('\\') || words.Contains("uescape"))) return new(RefusalReason.NotSupported, "U&\"…\"");
        }
        if (HasSequence(words, "for", "update") || HasSequence(words, "for", "share") ||
            HasSequence(words, "for", "no", "key", "update") || HasSequence(words, "for", "key", "share"))
            return new(RefusalReason.LocksRows);
        return null;
    }
}
