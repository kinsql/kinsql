using KinSQL.Core.Sql;

namespace KinSQL.Core.Transfer;

public sealed class ScriptException(long line, string message) : Exception($"Line {line}: {message}")
{
    public long Line { get; } = line;
}

/// <summary>Reads the statements of a file one by one. Only the current one is in memory.</summary>
public sealed class ScriptReader(TextReader reader, SqlSyntax syntax, bool hasClientCommands)
{
    /// <summary>In characters. A string that is not closed would take the rest of the file.</summary>
    private const int MaxStatement = 256 * 1024 * 1024;

    private char[] _buffer = new char[256 * 1024];
    private int _start;
    private int _end;
    private bool _isWhole;
    private string _delimiter = ";";
    private long _line = 1;

    public string Text { get; private set; } = "";

    /// <summary>The line where the current statement starts, from 1.</summary>
    public long Line { get; private set; }

    /// <summary>It is an order for the program psql, like \connect, and not SQL.</summary>
    public bool IsClientCommand { get; private set; }

    /// <returns>False at the end of the file.</returns>
    public bool Read()
    {
        IsClientCommand = false;
        while (true)
        {
            if (hasClientCommands && SkipToStatement() && _buffer[_start] == '\\')
            {
                Line = _line;
                Text = ReadLine() ?? "";
                IsClientCommand = true;
                return true;
            }
            var position = 0;
            var text = _buffer.AsSpan(_start, _end - _start);
            if (SqlScript.TryNext(text, syntax, ref _delimiter, ref position, _isWhole, out var statement))
            {
                Line = _line + text[..statement.Start].Count('\n');
                Text = text.Slice(statement.Start, statement.Length).ToString();
                Skip(position);
                return true;
            }
            Skip(position);
            if (_isWhole) return false;
            Fill();
        }
    }

    /// <summary>Goes over spaces and comments.</summary>
    /// <returns>False if there is nothing more.</returns>
    private bool SkipToStatement()
    {
        while (true)
        {
            var scanner = new SqlScanner(_buffer.AsSpan(_start, _end - _start), syntax);
            var length = 0;
            while (scanner.Next())
            {
                if (!_isWhole && scanner.End == _end - _start) break;
                if (scanner.Kind is not (TokenKind.Space or TokenKind.Comment or TokenKind.Semicolon))
                {
                    Skip(length);
                    return true;
                }
                length = scanner.End;
            }
            Skip(length);
            if (_isWhole) return _start < _end;
            Fill();
        }
    }

    /// <summary>A whole line without its end, for data that is not SQL. It is null at the end of the file.</summary>
    public string? ReadLine()
    {
        var searched = 0;
        while (true)
        {
            var text = _buffer.AsSpan(_start, _end - _start);
            var length = text[searched..].IndexOf('\n');
            if (length >= 0)
            {
                var line = text[..(searched + length)].TrimEnd('\r').ToString();
                Skip(searched + length + 1);
                return line;
            }
            if (_isWhole)
            {
                if (text.Length == 0) return null;
                var last = text.ToString();
                Skip(text.Length);
                return last;
            }
            searched = text.Length;
            Fill();
        }
    }

    private void Skip(int length)
    {
        _line += _buffer.AsSpan(_start, length).Count('\n');
        _start += length;
    }

    private void Fill()
    {
        var length = _end - _start;
        if (length > _buffer.Length / 2)
        {
            // It grows to the double, so a long statement is not read again too many times.
            if (_buffer.Length >= MaxStatement) throw new ScriptException(_line, "The statement is too long, or a quote is not closed");
            var larger = new char[_buffer.Length * 2];
            _buffer.AsSpan(_start, length).CopyTo(larger);
            _buffer = larger;
        }
        else _buffer.AsSpan(_start, length).CopyTo(_buffer);
        (_start, _end) = (0, length);
        var read = reader.ReadBlock(_buffer, _end, _buffer.Length - _end);
        _end += read;
        _isWhole = read == 0 || _end < _buffer.Length;
    }
}
