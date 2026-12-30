using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Desktop.Transfer;

public enum ExportFormat { Csv, Json, Xlsx, Sql }

/// <summary>What can be exported.</summary>
/// <param name="Table">Where its rows could be inserted later, as it is written in SQL.</param>
public sealed record ExportRequest(string Name, string Table, SqlDialect Dialect)
{
    /// <summary>The rows that are already here, or null.</summary>
    public ResultStore? Loaded { get; init; }
    /// <summary>The result ended well, so they are all its rows.</summary>
    public bool IsComplete { get; init; }
    /// <summary>It only reads, so it can run again.</summary>
    public bool CanRunAgain { get; init; } = true;
    public bool HasEdits { get; init; }
}

/// <summary>How the user wants a file.</summary>
/// <param name="Mark">So that Excel knows that it is UTF-8.</param>
/// <param name="Table">Where the rows are inserted, as it is written in SQL. Only for SQL.</param>
/// <param name="Point">What separates the decimals. Only for CSV.</param>
/// <param name="Nothing">What is written for NULL. Only for CSV.</param>
/// <param name="OnlyLoaded">The rows that are already here, without running the query again.</param>
public sealed record ExportChoice(string Path, ExportFormat Format, char Separator = ',', bool Header = true, bool Mark = false, string Table = "", char Point = '.', string Nothing = "", bool OnlyLoaded = false)
{
    public RowFile Open(SqlDialect dialect) => Format == ExportFormat.Xlsx ? new XlsxFile(Path, Header) : Open(Path, dialect);

    /// <summary>As text, for a few rows.</summary>
    public string Preview(ResultStore rows, int count, SqlDialect dialect)
    {
        using var file = Open(null, dialect);
        file.Start(rows.Columns);
        for (var i = 0; i < count && rows.TryRead(i, out var row); i++) file.Add(row);
        return file.Text();
    }

    private RowFile Open(string? path, SqlDialect dialect) => Format switch
    {
        ExportFormat.Json => new JsonFile(path),
        ExportFormat.Sql => new SqlFile(path, dialect, Table),
        _ => new CsvFile(path, Separator, Header, Mark, Point, Nothing),
    };
}

/// <summary>A CSV and the table where it goes.</summary>
/// <param name="Target">As it is written in SQL.</param>
public sealed record CsvRequest(string Path, string Schema, string Name, string Target, TableInfo Table, SqlDialect Dialect, string Connection, bool IsProduction);

/// <summary>How to read a CSV and where its values go.</summary>
/// <param name="Columns">For each value of a row, the column of the table, or null if it is left out.</param>
/// <param name="Style">How it writes dates and numbers. Without it, the values are sent as they are.</param>
/// <param name="SkipsWrong">The rows that the table does not admit are left out before anything is sent.</param>
public sealed record CsvChoice(char Separator, bool IsLatin, bool HasHeader, bool EmptyIsNull, IReadOnlyList<TableColumn?> Columns, ImportPolicy Policy, ValueStyle? Style = null, bool SkipsWrong = false);
