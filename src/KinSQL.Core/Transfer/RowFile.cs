using System.Buffers;
using System.Buffers.Text;
using System.Text;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Transfer;

/// <summary>
/// Writes rows to a file while they arrive, so its size does not matter. The file has another name until it is
/// complete, so half a file never looks like a whole one.
/// </summary>
public abstract class RowFile : IDisposable
{
    private const int FlushAt = 256 * 1024;

    private readonly string _path = "";
    private readonly string _partial = "";
    private readonly Stream _file;
    private ArrayBufferWriter<byte> _buffer = new(FlushAt + 64 * 1024);
    private long _rows;
    private long _bytes;
    private bool _finished;

    /// <param name="path">If it is null, it is written in memory, for a few rows.</param>
    protected RowFile(string? path)
    {
        if (path == null)
        {
            _file = new MemoryStream();
            return;
        }
        _path = Path.GetFullPath(path);
        _partial = $"{_path}.{Guid.NewGuid().ToString("N")[..8]}.part";
        _file = new FileStream(_partial, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read, BufferSize = 0 });
    }

    public long Rows => Volatile.Read(ref _rows);
    public long Bytes => Volatile.Read(ref _bytes);

    protected IBufferWriter<byte> Output => _buffer;
    /// <summary>Where the bytes go. It can be a part of the file.</summary>
    protected virtual Stream Body => _file;
    protected Stream Whole => _file;
    protected IReadOnlyList<ResultColumn> Columns { get; private set; } = [];

    public void Start(IReadOnlyList<ResultColumn> columns)
    {
        Columns = columns;
        WriteStart();
    }

    public void Add(ReadOnlySpan<byte> row) => Add(new CellReader(row));
    public void Add(RowView row) => Add(row.Cells());

    private void Add(CellReader cells)
    {
        WriteRow(cells, _rows);
        Volatile.Write(ref _rows, _rows + 1);
        if (_buffer.WrittenCount >= FlushAt) Flush();
    }

    protected abstract void WriteStart();
    protected abstract void WriteRow(CellReader cells, long row);
    protected virtual void WriteEnd() { }

    /// <summary>What was written in memory.</summary>
    public string Text()
    {
        WriteEnd();
        Flush();
        var bytes = ((MemoryStream)_file).ToArray();
        return Encoding.UTF8.GetString(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes);
    }

    /// <summary>Gives the file its name. An existing one is replaced only now.</summary>
    public void Finish()
    {
        WriteEnd();
        Flush();
        if (_file is FileStream file) file.Flush(flushToDisk: true);
        _file.Dispose();
        File.Move(_partial, _path, overwrite: true);
        _finished = true;
    }

    protected void Flush()
    {
        Body.Write(_buffer.WrittenSpan);
        Volatile.Write(ref _bytes, _file.Position);
        // One huge row does not keep its memory.
        if (_buffer.Capacity > 16 * FlushAt) _buffer = new(FlushAt + 64 * 1024);
        else _buffer.ResetWrittenCount();
    }

    protected void Write(string text) => Encoding.UTF8.GetBytes(text, Output);

    /// <summary>Bytes are written like 0x00FF.</summary>
    protected void WriteHex(ReadOnlySpan<byte> value)
    {
        const int Part = 4096;
        for (var i = 0; i < value.Length; i += Part)
        {
            var part = value.Slice(i, Math.Min(Part, value.Length - i));
            var to = Output.GetSpan(part.Length * 2);
            Convert.TryToHexString(part, to, out var written);
            Output.Advance(written);
        }
    }

    /// <summary>If it was not finished, nothing is left.</summary>
    public void Dispose()
    {
        _file.Dispose();
        if (!_finished && _partial.Length > 0) File.Delete(_partial);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Values with commas, like RFC 4180. NULL is empty, and an empty text is between quotes, so they can be told apart.
/// </summary>
/// <param name="mark">Starts with the mark that Excel needs to know that it is UTF-8.</param>
/// <param name="point">What separates the decimals of the numbers.</param>
/// <param name="nothing">What is written for NULL.</param>
public sealed class CsvFile(string? path, char separator = ',', bool header = true, bool mark = false, char point = '.', string nothing = "") : RowFile(path)
{
    private readonly byte[] _nothing = Encoding.UTF8.GetBytes(nothing);
    private readonly SearchValues<byte> _special = SearchValues.Create([(byte)separator, (byte)'"', (byte)'\r', (byte)'\n']);

    protected override void WriteStart()
    {
        if (mark) Output.Write("\uFEFF"u8);
        if (!header) return;
        for (var i = 0; i < Columns.Count; i++)
        {
            if (i > 0) Separate();
            WriteText(Encoding.UTF8.GetBytes(Columns[i].Name));
        }
        Output.Write("\r\n"u8);
    }

    protected override void WriteRow(CellReader cells, long row)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            if (i > 0) Separate();
            if (cells.IsNull)
            {
                Output.Write(_nothing);
                continue;
            }
            if (cells.IsBinary)
            {
                Output.Write("0x"u8);
                WriteHex(cells.Value);
            }
            else if (point != '.' && Columns[i].IsNumber && cells.Value.IndexOf((byte)'.') is >= 0 and var at)
            {
                var number = cells.Value.ToArray();
                number[at] = (byte)point;
                WriteText(number);
            }
            // A text that is like the mark of NULL is told apart by its quotes.
            else if (_nothing.Length > 0 && cells.Value.SequenceEqual(_nothing)) WriteQuoted(cells.Value);
            else WriteText(cells.Value);
        }
        Output.Write("\r\n"u8);
    }

    private void Separate() => Output.Write([(byte)separator]);

    private void WriteText(ReadOnlySpan<byte> value)
    {
        if (value.Length > 0 && value.IndexOfAny(_special) < 0 && value[0] != ' ' && value[^1] != ' ')
        {
            Output.Write(value);
            return;
        }
        WriteQuoted(value);
    }

    private void WriteQuoted(ReadOnlySpan<byte> value)
    {
        Output.Write("\""u8);
        while (value.IndexOf((byte)'"') is >= 0 and var quote)
        {
            Output.Write(value[..(quote + 1)]);
            Output.Write("\""u8);
            value = value[(quote + 1)..];
        }
        Output.Write(value);
        Output.Write("\""u8);
    }
}

/// <summary>
/// A list with an object for each row. Numbers are written with all their digits. What JSON has no number for, like NaN, is a text.
/// </summary>
public sealed class JsonFile(string? path) : RowFile(path)
{
    private byte[][] _names = [];

    protected override void WriteStart()
    {
        // Two columns can have the same name, and in an object one of them would be lost.
        var used = new HashSet<string>();
        _names = [.. Columns.Select(column =>
        {
            var name = column.Name;
            for (var i = 2; !used.Add(name); i++) name = $"{column.Name}_{i}";
            var writer = new ArrayBufferWriter<byte>();
            WriteText(writer, Encoding.UTF8.GetBytes(name));
            return writer.WrittenSpan.ToArray();
        })];
        Output.Write("["u8);
    }

    protected override void WriteRow(CellReader cells, long row)
    {
        Output.Write(row == 0 ? "\n{"u8 : ",\n{"u8);
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            if (i > 0) Output.Write(", "u8);
            Output.Write(_names[i]);
            Output.Write(": "u8);
            if (cells.IsNull) Output.Write("null"u8);
            else if (cells.IsBinary)
            {
                Output.Write("\"0x"u8);
                WriteHex(cells.Value);
                Output.Write("\""u8);
            }
            else if (Columns[i].IsNumber && IsJsonNumber(cells.Value)) Output.Write(cells.Value);
            else if (Columns[i].TypeName is "boolean" && cells.Value is [var truth]) Output.Write(truth == 't' ? "true"u8 : "false"u8);
            else WriteText(Output, cells.Value);
        }
        Output.Write("}"u8);
    }

    protected override void WriteEnd() => Output.Write("\n]\n"u8);

    /// <summary>-?(0|[1-9][0-9]*)(.[0-9]+)?([eE][+-]?[0-9]+)?</summary>
    private static bool IsJsonNumber(ReadOnlySpan<byte> value)
    {
        var at = value.StartsWith("-"u8) ? 1 : 0;
        var whole = Digits(value, ref at);
        if (whole == 0 || (whole > 1 && value[at - whole] == '0')) return false;
        if (at < value.Length && value[at] == '.')
        {
            at++;
            if (Digits(value, ref at) == 0) return false;
        }
        if (at < value.Length && value[at] is (byte)'e' or (byte)'E')
        {
            at++;
            if (at < value.Length && value[at] is (byte)'+' or (byte)'-') at++;
            if (Digits(value, ref at) == 0) return false;
        }
        return at == value.Length;
    }

    private static int Digits(ReadOnlySpan<byte> value, ref int at)
    {
        var start = at;
        while (at < value.Length && value[at] is >= (byte)'0' and <= (byte)'9') at++;
        return at - start;
    }

    private static readonly SearchValues<byte> Special = SearchValues.Create([.. Enumerable.Range(0, 32).Select(i => (byte)i), (byte)'"', (byte)'\\']);

    private static void WriteText(IBufferWriter<byte> output, ReadOnlySpan<byte> value)
    {
        output.Write("\""u8);
        while (value.IndexOfAny(Special) is >= 0 and var special)
        {
            output.Write(value[..special]);
            switch (value[special])
            {
                case (byte)'"': output.Write("\\\""u8); break;
                case (byte)'\\': output.Write("\\\\"u8); break;
                case (byte)'\n': output.Write("\\n"u8); break;
                case (byte)'\r': output.Write("\\r"u8); break;
                case (byte)'\t': output.Write("\\t"u8); break;
                case var other:
                    output.Write("\\u00"u8);
                    Utf8Formatter.TryFormat(other, output.GetSpan(2), out var written, new StandardFormat('x', 2));
                    output.Advance(written);
                    break;
            }
            value = value[(special + 1)..];
        }
        output.Write(value);
        output.Write("\""u8);
    }
}

/// <summary>INSERT statements with several rows each, that the same database can run.</summary>
/// <param name="table">As it is written in SQL.</param>
public sealed class SqlFile(string? path, SqlDialect dialect, string table) : RowFile(path)
{
    private const int MaxRows = 500;
    // Servers refuse a statement that is too long. The smallest limit by default is 4 MB.
    private const int MaxBytes = 512 * 1024;

    private string _insert = "";
    private int _rowsInStatement;
    private long _bytesInStatement;

    protected override void WriteStart() =>
        _insert = $"INSERT INTO {table} ({string.Join(", ", Columns.Select(column => dialect.Write(column.Name)))}) VALUES\n";

    protected override void WriteRow(CellReader cells, long row)
    {
        if (_rowsInStatement == MaxRows || _bytesInStatement > MaxBytes)
        {
            Write(";\n");
            _rowsInStatement = 0;
            _bytesInStatement = 0;
        }
        Write(_rowsInStatement++ == 0 ? _insert + "(" : ",\n(");
        for (var i = 0; i < Columns.Count; i++)
        {
            cells.Next();
            _bytesInStatement += cells.Value.Length + 4;
            if (i > 0) Write(", ");
            Write(cells.IsNull ? "NULL" : dialect.Literal(cells.Text(), cells.IsBinary, Columns[i].TypeName));
        }
        Write(")");
    }

    protected override void WriteEnd()
    {
        if (_rowsInStatement > 0) Write(";\n");
    }
}
