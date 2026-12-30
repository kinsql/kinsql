using System.Text;

namespace KinSQL.Core.Transfer;

/// <summary>The text is not a CSV that can be understood.</summary>
public sealed class CsvException(long line, string message) : Exception($"Line {line}: {message}")
{
    public long Line { get; } = line;
}

/// <summary>Reads a CSV row by row, so the size of the file does not matter.</summary>
public sealed class CsvReader(TextReader reader, char separator)
{
    /// <summary>A quote that is not closed would take the rest of the file as one value.</summary>
    private const int MaxValue = 64 * 1024 * 1024;

    private readonly char[] _buffer = new char[64 * 1024];
    private readonly StringBuilder _value = new();
    private int _at;
    private int _length;
    private long _line = 1;

    /// <summary>The line where the last row starts, from 1.</summary>
    public long Line { get; private set; }

    private int Peek()
    {
        if (_at < _length) return _buffer[_at];
        _length = reader.ReadBlock(_buffer);
        _at = 0;
        return _length == 0 ? -1 : _buffer[0];
    }

    /// <returns>False at the end of the file.</returns>
    public bool Read(List<string?> values)
    {
        values.Clear();
        // Lines without anything are not rows.
        while (Peek() is '\r' or '\n') Skip();
        if (Peek() < 0) return false;
        Line = _line;
        while (true)
        {
            values.Add(ReadValue());
            var next = Peek();
            if (next == separator)
            {
                _at++;
                continue;
            }
            if (next >= 0) SkipEndOfLine();
            return true;
        }
    }

    private void Skip()
    {
        if (_buffer[_at++] == '\n') _line++;
    }

    private void SkipEndOfLine()
    {
        if (Peek() == '\r') _at++;
        if (Peek() == '\n') Skip();
        else _line++;
    }

    private string? ReadValue()
    {
        _value.Clear();
        if (Peek() != '"')
        {
            while (Peek() is var c && c >= 0 && c != separator && c is not ('\r' or '\n'))
            {
                _value.Append((char)c);
                _at++;
                if (_value.Length > MaxValue) throw new CsvException(Line, "The value is too long");
            }
            return _value.Length == 0 ? null : _value.ToString();
        }
        _at++;
        while (true)
        {
            var c = Peek();
            if (c < 0) throw new CsvException(Line, "A quote is not closed");
            if (c == '"')
            {
                _at++;
                if (Peek() != '"') break;
            }
            _value.Append((char)c);
            if (_value.Length > MaxValue) throw new CsvException(Line, "A quote is not closed, or the value is too long");
            Skip();
        }
        if (Peek() is var after && after >= 0 && after != separator && after is not ('\r' or '\n')) throw new CsvException(Line, "There is something after a closing quote");
        return _value.ToString();
    }

    /// <summary>The separator that the first line has more times outside of quotes.</summary>
    public static char Guess(string firstLines)
    {
        ReadOnlySpan<char> candidates = [',', ';', '\t', '|'];
        var counts = new int[candidates.Length];
        var quoted = false;
        foreach (var c in firstLines)
        {
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c == '\n') break;
            if (candidates.IndexOf(c) is >= 0 and var i) counts[i]++;
        }
        return candidates[Array.IndexOf(counts, counts.Max())];
    }

    /// <summary>A text that is not what it says stops the reading, so no letter is changed for another.</summary>
    public static StreamReader Open(Stream file, bool isLatin) =>
        new(file, isLatin ? Encoding.Latin1 : new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true, 64 * 1024);
}
