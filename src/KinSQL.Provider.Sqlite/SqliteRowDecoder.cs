using System.Data.Common;
using System.Globalization;
using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using Microsoft.Data.Sqlite;
using static SQLitePCL.raw;

namespace KinSQL.Provider.Sqlite;

/// <summary>In SQLite the type belongs to each value and not to its column, so it is looked at in each row.</summary>
internal sealed class SqliteRowDecoder : RowDecoder
{
    private readonly SqliteDataReader _reader;

    public SqliteRowDecoder(DbDataReader reader)
    {
        _reader = (SqliteDataReader)reader;
        var columns = new ResultColumn[_reader.FieldCount];
        for (var i = 0; i < columns.Length; i++)
        {
            var type = _reader.GetDataTypeName(i);
            columns[i] = new ResultColumn(_reader.GetName(i), type, IsNumber(type));
        }
        Columns = columns;
    }

    public override IReadOnlyList<ResultColumn> Columns { get; }

    public override void Read(RowWriter row)
    {
        var statement = _reader.Handle!;
        for (var i = 0; i < Columns.Count; i++)
        {
            switch (sqlite3_column_type(statement, i))
            {
                case SQLITE_NULL: row.Null(); break;
                case SQLITE_INTEGER: row.Format(sqlite3_column_int64(statement, i)); break;
                case SQLITE_FLOAT: Real(sqlite3_column_double(statement, i), row); break;
                case SQLITE_BLOB: row.Bytes(sqlite3_column_blob(statement, i)); break;
                default: row.Text(_reader.GetString(i)); break;
            }
        }
    }

    /// <summary>With a decimal point, so it is not taken for an integer.</summary>
    private static void Real(double value, RowWriter row)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        row.Text(double.IsFinite(value) && !text.AsSpan().ContainsAny('.', 'E') ? text + ".0" : text);
    }

    private static bool IsNumber(string type)
    {
        foreach (var word in (ReadOnlySpan<string>)["INT", "REAL", "FLOA", "DOUB", "NUMERIC", "DECIMAL"])
        {
            if (type.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
