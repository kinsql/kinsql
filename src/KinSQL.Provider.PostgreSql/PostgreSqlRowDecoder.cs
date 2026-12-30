using System.Data.Common;
using KinSQL.Core.Connections;
using KinSQL.Core.Results;
using Npgsql;

namespace KinSQL.Provider.PostgreSql;

/// <summary>
/// The server sends every value as text. So any type can be shown, also the ones of an extension,
/// and none loses digits or range on its way through .NET.
/// </summary>
internal sealed class PostgreSqlRowDecoder : RowDecoder
{
    private const uint Bytea = 17;

    private static readonly HashSet<uint> Numbers =
    [
        20, 21, 23, 26, // bigint, smallint, integer, oid
        700, 701, 1700, 790, // real, double precision, numeric, money
    ];

    private readonly NpgsqlDataReader _reader;
    private readonly bool[] _isBinary;
    private byte[] _bytes = [];

    public PostgreSqlRowDecoder(DbDataReader reader)
    {
        _reader = (NpgsqlDataReader)reader;
        var columns = new ResultColumn[_reader.FieldCount];
        _isBinary = new bool[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            var type = _reader.GetPostgresType(i);
            _isBinary[i] = _reader.GetDataTypeOID(i) == Bytea;
            columns[i] = new ResultColumn(_reader.GetName(i), type.DisplayName, Numbers.Contains(_reader.GetDataTypeOID(i)));
        }
        Columns = columns;
    }

    public override IReadOnlyList<ResultColumn> Columns { get; }

    public override void Read(RowWriter row)
    {
        for (var i = 0; i < _isBinary.Length; i++)
        {
            if (_reader.IsDBNull(i)) row.Null();
            else if (_isBinary[i]) Binary(_reader.GetString(i), row);
            else row.Text(_reader.GetString(i));
        }
    }

    /// <summary>The server writes bytes like \x0aff.</summary>
    private void Binary(string hex, RowWriter row)
    {
        var length = hex.Length / 2 - 1;
        if (_bytes.Length < length) _bytes = new byte[length];
        if (Convert.FromHexString(hex.AsSpan(2), _bytes, out _, out var written) != System.Buffers.OperationStatus.Done)
            throw new FormatException("The server did not send bytes in hexadecimal");
        row.Bytes(_bytes.AsSpan(0, written));
    }
}
