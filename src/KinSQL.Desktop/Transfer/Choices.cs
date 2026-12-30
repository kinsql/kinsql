using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Desktop.Transfer;

public enum ExportFormat { Csv, Json, Sql }

/// <summary>How the user wants a file.</summary>
/// <param name="Mark">So that Excel knows that it is UTF-8.</param>
/// <param name="Table">Where the rows are inserted, as it is written in SQL. Only for SQL.</param>
public sealed record ExportChoice(string Path, ExportFormat Format, char Separator = ',', bool Header = true, bool Mark = false, string Table = "")
{
    public RowFile Open(SqlDialect dialect) => Format switch
    {
        ExportFormat.Csv => new CsvFile(Path, Separator, Header, Mark),
        ExportFormat.Json => new JsonFile(Path),
        _ => new SqlFile(Path, dialect, Table),
    };
}

/// <summary>How to read a CSV and where its values go.</summary>
/// <param name="Columns">For each value of a row, the column of the table, or null if it is left out.</param>
public sealed record CsvChoice(char Separator, bool IsLatin, bool HasHeader, bool EmptyIsNull, IReadOnlyList<TableColumn?> Columns, ImportPolicy Policy);
