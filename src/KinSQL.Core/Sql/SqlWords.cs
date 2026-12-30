namespace KinSQL.Core.Sql;

/// <summary>Words that are the same in the databases that KinSQL knows. They are only for colors and suggestions.</summary>
public static class SqlWords
{
    public static IReadOnlyList<string> Keywords { get; } =
    [
        "ADD", "ALL", "ALTER", "ANALYZE", "AND", "ANY", "AS", "ASC", "BEGIN", "BETWEEN", "BY", "CASCADE", "CASE", "CAST", "CHECK", "COLLATE",
        "COLUMN", "COMMIT", "CONSTRAINT", "CREATE", "CROSS", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "DATABASE", "DEFAULT",
        "DELETE", "DESC", "DESCRIBE", "DISTINCT", "DROP", "ELSE", "END", "ESCAPE", "EXCEPT", "EXISTS", "EXPLAIN", "FALSE", "FOR", "FOREIGN",
        "FROM", "FULL", "FUNCTION", "GRANT", "GROUP", "HAVING", "IF", "IN", "INDEX", "INNER", "INSERT", "INTERSECT", "INTERVAL", "INTO", "IS",
        "JOIN", "KEY", "LEFT", "LIKE", "LIMIT", "NATURAL", "NOT", "NULL", "OFFSET", "ON", "OR", "ORDER", "OUTER", "OVER", "PARTITION",
        "PRIMARY", "PROCEDURE", "RECURSIVE", "REFERENCES", "RENAME", "REPLACE", "RETURNING", "REVOKE", "RIGHT", "ROLLBACK", "ROW", "ROWS",
        "SAVEPOINT", "SCHEMA", "SELECT", "SET", "SHOW", "TABLE", "TEMPORARY", "THEN", "TO", "TRANSACTION", "TRIGGER", "TRUE", "TRUNCATE",
        "UNION", "UNIQUE", "UPDATE", "USING", "VALUES", "VIEW", "WHEN", "WHERE", "WINDOW", "WITH",
    ];

    public static IReadOnlyList<string> Functions { get; } =
    [
        "ABS", "AVG", "COALESCE", "CONCAT", "COUNT", "DENSE_RANK", "FIRST_VALUE", "LAG", "LAST_VALUE", "LEAD", "LENGTH", "LOWER", "LTRIM",
        "MAX", "MIN", "NULLIF", "RANK", "ROUND", "ROW_NUMBER", "RTRIM", "SUBSTR", "SUBSTRING", "SUM", "TRIM", "UPPER",
    ];
}
