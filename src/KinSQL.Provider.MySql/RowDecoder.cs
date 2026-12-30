using KinSQL.Core.Results;
using MySqlConnector;

namespace KinSQL.Provider.MySql;

/// <summary>Writes the values of a row as text, the way the server shows them.</summary>
internal sealed class RowDecoder
{
    private delegate void Decode(MySqlDataReader reader, int column, RowWriter row);

    private readonly MySqlDataReader _reader;
    private readonly Decode[] _decoders;

    public RowDecoder(MySqlDataReader reader)
    {
        _reader = reader;
        var columns = reader.GetColumnSchema().Cast<MySqlDbColumn>().ToArray();
        _decoders = Array.ConvertAll(columns, c => Decoder(c.ProviderType));
        Columns = Array.ConvertAll(columns, c => new ResultColumn(
            c.ColumnName, reader.GetDataTypeName(c.ColumnOrdinal ?? 0),
            _decoders[c.ColumnOrdinal ?? 0] == Bytes, IsNumber(c.ProviderType)));
    }

    public IReadOnlyList<ResultColumn> Columns { get; }

    public void Read(RowWriter row)
    {
        for (var i = 0; i < _decoders.Length; i++)
        {
            if (_reader.IsDBNull(i)) row.Null();
            else _decoders[i](_reader, i, row);
        }
    }

    private static bool IsNumber(MySqlDbType type) => type is
        MySqlDbType.Byte or MySqlDbType.Int16 or MySqlDbType.Int24 or MySqlDbType.Int32 or MySqlDbType.Int64 or
        MySqlDbType.UByte or MySqlDbType.UInt16 or MySqlDbType.UInt24 or MySqlDbType.UInt32 or MySqlDbType.UInt64 or
        MySqlDbType.Decimal or MySqlDbType.NewDecimal or MySqlDbType.Float or MySqlDbType.Double or
        MySqlDbType.Year or MySqlDbType.Bit;

    private static Decode Decoder(MySqlDbType type) => type switch
    {
        MySqlDbType.Byte or MySqlDbType.Int16 or MySqlDbType.Int24 or MySqlDbType.Int32 or MySqlDbType.Int64 or MySqlDbType.Year
            => static (reader, i, row) => row.Format(reader.GetInt64(i)),
        MySqlDbType.UByte or MySqlDbType.UInt16 or MySqlDbType.UInt24 or MySqlDbType.UInt32 or MySqlDbType.UInt64 or MySqlDbType.Bit
            => static (reader, i, row) => row.Format(reader.GetUInt64(i)),
        // The decimal of .NET has fewer digits than the one of MySQL.
        MySqlDbType.Decimal or MySqlDbType.NewDecimal => static (reader, i, row) => row.Text(reader.GetMySqlDecimal(i).ToString()),
        MySqlDbType.Float => static (reader, i, row) => row.Format(reader.GetFloat(i)),
        MySqlDbType.Double => static (reader, i, row) => row.Format(reader.GetDouble(i)),
        MySqlDbType.Date or MySqlDbType.Newdate => static (reader, i, row) => Date(reader.GetMySqlDateTime(i), false, row),
        MySqlDbType.DateTime or MySqlDbType.Timestamp => static (reader, i, row) => Date(reader.GetMySqlDateTime(i), true, row),
        MySqlDbType.Time => static (reader, i, row) => Time(reader.GetTimeSpan(i), row),
        MySqlDbType.VarString or MySqlDbType.VarChar or MySqlDbType.String or MySqlDbType.TinyText or MySqlDbType.Text or
            MySqlDbType.MediumText or MySqlDbType.LongText or MySqlDbType.JSON or MySqlDbType.Enum or MySqlDbType.Set
            => static (reader, i, row) => row.Text(reader.GetString(i)),
        _ => Bytes,
    };

    private static void Bytes(MySqlDataReader reader, int i, RowWriter row)
    {
        switch (reader.GetValue(i))
        {
            case byte[] bytes: row.Bytes(bytes); break;
            case ReadOnlyMemory<byte> memory: row.Bytes(memory.Span); break;
            case var other: throw new NotSupportedException($"The type {reader.GetDataTypeName(i)} cannot be shown ({other.GetType().Name})");
        }
    }

    private static void Date(MySqlDateTime value, bool hasTime, RowWriter row)
    {
        Span<char> text = stackalloc char[40];
        text.TryWrite($"{value.Year:0000}-{value.Month:00}-{value.Day:00}", out var length);
        if (hasTime)
        {
            text[length..].TryWrite($" {value.Hour:00}:{value.Minute:00}:{value.Second:00}", out var more);
            length += more;
            length += Fraction(text[length..], value.Microsecond);
        }
        row.Text(text[..length]);
    }

    private static void Time(TimeSpan value, RowWriter row)
    {
        Span<char> text = stackalloc char[40];
        var positive = value.Duration();
        text.TryWrite($"{(value < TimeSpan.Zero ? "-" : "")}{(int)positive.TotalHours:00}:{positive.Minutes:00}:{positive.Seconds:00}", out var length);
        length += Fraction(text[length..], positive.Milliseconds * 1000 + positive.Microseconds);
        row.Text(text[..length]);
    }

    private static int Fraction(Span<char> text, int microseconds)
    {
        if (microseconds == 0) return 0;
        text.TryWrite($".{microseconds:000000}", out var length);
        return text[..length].TrimEnd('0').Length;
    }
}
