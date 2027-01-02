using System.Text;
using System.Text.Json;

namespace KinSQL.Core.Results;

/// <summary>
/// A JSON with each value in its line. Only the spaces between its pieces are different: numbers, texts, repeated names and
/// their order are the ones that are written, byte by byte, because nothing is made into a value of .NET.
/// </summary>
public sealed class JsonParts : ValueParts
{
    private const int Indent = 2;
    // Without a limit, a lot of brackets inside others would need more spaces than what fits in the memory.
    private const int MostIndent = 40;

    private readonly ReadOnlyMemory<byte> _json;
    private readonly List<Place> _starts = [];

    /// <summary>Where a part starts.</summary>
    /// <param name="Inside">A text or a number that is so long that it was cut.</param>
    private readonly record struct Place(int At, int Depth, MarkKind Inside = MarkKind.None);

    /// <param name="json">It has to be valid. <see cref="Check"/> says it.</param>
    public JsonParts(ReadOnlyMemory<byte> json, CancellationToken stop = default)
    {
        _json = json;
        var writer = new Writer(onlyMeasures: true);
        for (Place? next = new Place(SkipSpaces(json.Span, 0), 0); next is { } start;)
        {
            stop.ThrowIfCancellationRequested();
            _starts.Add(start);
            writer.Clear();
            next = Write(start, writer);
        }
    }

    /// <returns>Where the text stops being a JSON, or null if it is one.</returns>
    public static JsonProblem? Check(ReadOnlySpan<byte> json, CancellationToken stop = default)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = int.MaxValue });
        try
        {
            for (var i = 0; reader.Read(); i++)
            {
                if (i % 4096 == 0) stop.ThrowIfCancellationRequested();
            }
            return null;
        }
        catch (JsonException error)
        {
            return new((error.LineNumber ?? 0) + 1, (error.BytePositionInLine ?? 0) + 1);
        }
    }

    public override int Count => _starts.Count;

    public override ValuePart Read(int part)
    {
        var writer = new Writer(onlyMeasures: false);
        var next = Write(_starts[part], writer);
        return new(writer.ToString(), writer.Marks, _starts[part].At, next?.At ?? _json.Length, next is not { Inside: not MarkKind.None });
    }

    /// <summary>Writes a part.</summary>
    /// <returns>Where the next one starts, or null if this is the last one.</returns>
    private Place? Write(Place from, Writer to)
    {
        var json = _json.Span;
        var (at, depth, inside) = from;
        if (inside == MarkKind.None) to.Spaces(depth);
        while (true)
        {
            at = inside == MarkKind.None ? SkipSpaces(json, at) : at;
            if (at >= json.Length) return null;
            var hasValue = false;
            switch (inside != MarkKind.None ? (byte)0 : json[at])
            {
                case (byte)'{' or (byte)'[':
                    to.Add(json.Slice(at, 1), MarkKind.Sign);
                    at = SkipSpaces(json, at + 1);
                    if (json[at] is (byte)'}' or (byte)']') break;
                    depth++;
                    if (!to.NewLine(depth)) return new(at, depth);
                    break;
                case (byte)'}' or (byte)']':
                    to.Add(json.Slice(at++, 1), MarkKind.Sign);
                    hasValue = true;
                    break;
                case (byte)',':
                    to.Add(","u8, MarkKind.Sign);
                    at = SkipSpaces(json, at + 1);
                    if (!to.NewLine(depth)) return new(at, depth);
                    break;
                case (byte)':':
                    to.Add(": "u8, MarkKind.Sign);
                    at++;
                    break;
                default:
                    var (end, isWhole) = EndOf(json, at, inside);
                    var kind = inside != MarkKind.None ? inside : KindOf(json, at, isWhole ? end : json.Length);
                    to.Add(json[at..end], kind);
                    if (!isWhole) return new(end, depth, kind);
                    (at, inside) = (end, MarkKind.None);
                    hasValue = kind != MarkKind.Name;
                    break;
            }
            if (!hasValue) continue;
            at = SkipSpaces(json, at);
            if (at >= json.Length || json[at] is not ((byte)'}' or (byte)']')) continue;
            depth--;
            if (!to.NewLine(depth)) return new(at, depth);
        }
    }

    /// <summary>Where a text, a number or a word ends, or where it has to be cut.</summary>
    /// <param name="inside">What it is, if it started in the part before.</param>
    private static (int End, bool IsWhole) EndOf(ReadOnlySpan<byte> json, int at, MarkKind inside)
    {
        var limit = (int)Math.Min(json.Length, (long)at + LineSize);
        if (inside is MarkKind.Number or MarkKind.Word || (inside == MarkKind.None && json[at] != '"'))
        {
            var length = json[at..limit].IndexOfAny(" \t\r\n,]}"u8);
            return length >= 0 ? (at + length, true) : (limit, limit == json.Length);
        }
        for (var i = inside == MarkKind.None ? at + 1 : at; i < limit;)
        {
            var next = json[i..limit].IndexOfAny((byte)'"', (byte)'\\');
            if (next < 0) break;
            i += next;
            if (json[i] == '"') return (i + 1, true);
            // What follows it is not the end, also if it is a quote.
            i += 2;
        }
        var cut = CutBefore(json, limit);
        var slashes = 0;
        while (cut - slashes > at && json[cut - slashes - 1] == '\\') slashes++;
        return (slashes % 2 == 1 ? cut - 1 : cut, false);
    }

    private static MarkKind KindOf(ReadOnlySpan<byte> json, int at, int end)
    {
        if (json[at] != '"') return json[at] is (byte)'t' or (byte)'f' or (byte)'n' ? MarkKind.Word : MarkKind.Number;
        end = SkipSpaces(json, end);
        return end < json.Length && json[end] == ':' ? MarkKind.Name : MarkKind.String;
    }

    private static int SkipSpaces(ReadOnlySpan<byte> json, int at)
    {
        while (at < json.Length && json[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
        return at;
    }

    /// <param name="onlyMeasures">To know where the parts start, their text is not needed.</param>
    private sealed class Writer(bool onlyMeasures)
    {
        private char[] _text = onlyMeasures ? [] : new char[PartSize * 2];
        private int _length;
        // In bytes, because counting the characters takes as long as writing them.
        private int _size;

        public List<(int Start, int End, MarkKind Kind)> Marks { get; } = [];

        public void Clear()
        {
            _length = _size = 0;
            Marks.Clear();
        }

        public void Add(ReadOnlySpan<byte> piece, MarkKind kind)
        {
            _size += piece.Length;
            if (onlyMeasures) return;
            Grow(piece.Length);
            var start = _length;
            _length += Encoding.UTF8.GetChars(piece, _text.AsSpan(_length));
            if (Marks is [.., var last] && last.Kind == kind && last.End == start) Marks[^1] = (last.Start, _length, kind);
            else Marks.Add((start, _length, kind));
        }

        public void Spaces(int depth)
        {
            var count = Math.Min(depth, MostIndent) * Indent;
            _size += count;
            if (onlyMeasures) return;
            Grow(count);
            _text.AsSpan(_length, count).Fill(' ');
            _length += count;
        }

        /// <returns>False if the part is full, and the line has to be the first one of the next.</returns>
        public bool NewLine(int depth)
        {
            if (_size >= PartSize) return false;
            _size++;
            if (!onlyMeasures)
            {
                Grow(1);
                _text[_length++] = '\n';
            }
            Spaces(depth);
            return true;
        }

        private void Grow(int more)
        {
            if (_length + more > _text.Length) Array.Resize(ref _text, Math.Max(_text.Length * 2, _length + more));
        }

        public override string ToString() => new(_text, 0, _length);
    }
}
