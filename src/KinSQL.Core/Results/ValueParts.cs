using System.Text;

namespace KinSQL.Core.Results;

/// <summary>What a piece of the text is, to give it a color.</summary>
public enum MarkKind { None, Name, String, Number, Word, Sign, Place }

/// <summary>A piece of a value, as it is read.</summary>
/// <param name="First">The first byte of the value that is in it.</param>
/// <param name="End">The byte after the last one.</param>
/// <param name="EndsLine">What comes after it is in another line.</param>
public sealed record ValuePart(string Text, IReadOnlyList<(int Start, int End, MarkKind Kind)> Marks, long First, long End, bool EndsLine);

/// <summary>
/// A large value to be read by parts, so the interface never has the whole one as a text.
/// Only where each part starts is kept.
/// </summary>
public abstract class ValueParts
{
    /// <summary>More or less the characters of a part. What is shown at once has to be ready in an instant.</summary>
    protected const int PartSize = 32 * 1024;
    /// <summary>A line with more goes on in the next part: placing its characters takes much longer than the ones of many lines.</summary>
    protected const int LineSize = 8 * 1024;

    public abstract int Count { get; }
    public abstract ValuePart Read(int part);

    /// <summary>The value as it is seen, whole. It can be many times larger.</summary>
    /// <returns>Null if it has more characters than these.</returns>
    public string? All(int most, CancellationToken stop = default)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            var part = Read(i);
            if (text.Length + part.Text.Length >= most) return null;
            text.Append(part.Text);
            if (part.EndsLine && i < Count - 1) text.Append('\n');
        }
        return text.ToString();
    }

    /// <summary>A place to cut that does not leave a half of a character, nor an accent without its letter.</summary>
    protected static int CutBefore(ReadOnlySpan<byte> text, int at)
    {
        // What goes with a letter comes after it and is never one of these, except the second half of a line break.
        const int Near = 200;
        for (var i = at; i > at - Near && i > 0; i--)
        {
            if (text[i] < 0x80 && !(text[i] == '\n' && text[i - 1] == '\r')) return i;
        }
        while (at > 1 && (text[at] & 0xC0) == 0x80) at--;
        return at;
    }
}

/// <summary>A text as it is.</summary>
public sealed class TextParts : ValueParts
{
    private readonly ReadOnlyMemory<byte> _text;
    private readonly List<int> _starts = [0];

    public TextParts(ReadOnlyMemory<byte> text)
    {
        _text = text;
        var bytes = text.Span;
        for (var (start, line) = (0, 0); bytes.Length - line > LineSize;)
        {
            // Each part has whole lines, if they are not too long.
            var length = bytes.Slice(line, LineSize).IndexOfAny((byte)'\n', (byte)'\r');
            if (length >= 0)
            {
                line += length + (bytes[(line + length)..].StartsWith("\r\n"u8) ? 2 : 1);
                if (line - start < PartSize) continue;
            }
            else line = CutBefore(bytes, line + LineSize);
            start = line;
            _starts.Add(start);
        }
    }

    public override int Count => _starts.Count;

    public override ValuePart Read(int part)
    {
        var (first, end) = (_starts[part], part + 1 < _starts.Count ? _starts[part + 1] : _text.Length);
        return new(Encoding.UTF8.GetString(_text.Span[first..end]), [], first, end, false);
    }
}

/// <summary>Bytes in hexadecimal: where they are, what they are and the characters that they would be.</summary>
/// <param name="width">How many go in each line.</param>
public sealed class HexParts(ReadOnlyMemory<byte> bytes, int width) : ValueParts
{
    private const int Lines = 512;

    public override int Count => Math.Max(1, (int)((bytes.Length + (long)Lines * width - 1) / (Lines * width)));

    public override ValuePart Read(int part)
    {
        var first = part * Lines * width;
        var data = bytes.Span[first..Math.Min(bytes.Length, first + Lines * width)];
        var text = new StringBuilder(data.Length * 5);
        var marks = new List<(int, int, MarkKind)>();
        for (var at = 0; at < data.Length; at += width)
        {
            if (at > 0) text.Append('\n');
            var line = data[at..Math.Min(data.Length, at + width)];
            marks.Add((text.Length, text.Length + 8, MarkKind.Place));
            text.Append($"{first + at:X8} ");
            for (var i = 0; i < width; i++)
            {
                if (i % 8 == 0) text.Append(' ');
                if (i < line.Length) text.Append($"{line[i]:X2} ");
                else text.Append("   ");
            }
            text.Append(' ');
            marks.Add((text.Length, text.Length + line.Length, MarkKind.String));
            // Only the ones that are a letter by themselves. The others would be a guess.
            foreach (var one in line) text.Append(one is >= 0x20 and < 0x7F ? (char)one : '.');
        }
        return new(text.ToString(), marks, first, first + data.Length, true);
    }
}
