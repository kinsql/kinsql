using System.Buffers;
using System.Text;

namespace KinSQL.Core.Results;

/// <summary>
/// Encodes one row. Each cell is a varint and then its bytes. The varint is zero
/// for NULL, and if not, one plus twice the length, plus one more for a binary value.
/// </summary>
public sealed class RowWriter
{
    private const int UsualSize = 64 * 1024;
    private ArrayBufferWriter<byte> _buffer = new(1024);

    public ReadOnlySpan<byte> Row => _buffer.WrittenSpan;

    public void Clear()
    {
        // One huge row does not keep its memory for the rest of the query.
        if (_buffer.Capacity > UsualSize) _buffer = new(1024);
        else _buffer.ResetWrittenCount();
    }

    public void Null() => WriteLength(0);

    /// <summary>A binary value.</summary>
    public void Bytes(ReadOnlySpan<byte> value)
    {
        WriteLength(((uint)value.Length << 1) + 2);
        _buffer.Write(value);
    }

    /// <summary>A text that is already in UTF-8.</summary>
    public void Utf8(ReadOnlySpan<byte> value)
    {
        WriteLength(((uint)value.Length << 1) + 1);
        _buffer.Write(value);
    }

    public void Text(ReadOnlySpan<char> value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        WriteLength(((uint)length << 1) + 1);
        _buffer.Advance(Encoding.UTF8.GetBytes(value, _buffer.GetSpan(length)));
    }

    /// <summary>Formats numbers and dates without creating a string for each.</summary>
    public void Format<T>(T value, ReadOnlySpan<char> format = default) where T : IUtf8SpanFormattable
    {
        Span<byte> text = stackalloc byte[128];
        if (!value.TryFormat(text, out var length, format, null)) throw new FormatException("The value is too long");
        Utf8(text[..length]);
    }

    private void WriteLength(uint value)
    {
        var span = _buffer.GetSpan(5);
        var i = 0;
        for (; value >= 0x80; value >>= 7) span[i++] = (byte)(value | 0x80);
        span[i++] = (byte)value;
        _buffer.Advance(i);
    }
}
