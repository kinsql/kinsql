using System.Text;
using System.Text.Json;

namespace KinSQL.Core.Results;

/// <summary>What a value is, to show it whole.</summary>
public enum ValueKind { Null, Empty, Spaces, Text, Json, Binary }

/// <summary>One value of a result, without copying it: the page of its row stays in memory while this is used.</summary>
/// <param name="Bytes">A text is in UTF-8.</param>
public readonly record struct CellValue(ReadOnlyMemory<byte> Bytes, bool IsNull = false, bool IsBinary = false)
{
    /// <summary>A value that is not saved yet, as it was written. Null is NULL.</summary>
    /// <param name="wasBinary">The one before was binary, so 0x00FF are two bytes, as when it is saved.</param>
    public static CellValue Of(string? text, bool wasBinary = false)
    {
        if (text == null) return new(default, IsNull: true);
        if (wasBinary && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && text.Length % 2 == 0 && !text.AsSpan(2).ContainsAnyExcept(Hexadecimal)) return new(Convert.FromHexString(text.AsSpan(2)), IsBinary: true);
        return new(Encoding.UTF8.GetBytes(text));
    }

    private static readonly System.Buffers.SearchValues<char> Hexadecimal = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>The code points of a text, like the function of the servers that counts them.</summary>
    public long CountCharacters()
    {
        var count = 0L;
        foreach (var part in Bytes.Span) count += (part & 0xC0) != 0x80 ? 1 : 0;
        return count;
    }

    /// <summary>The value as the grid copies it: a text without any change, and bytes like 0x00FF.</summary>
    public string Text() => IsBinary ? "0x" + Convert.ToHexString(Bytes.Span) : Encoding.UTF8.GetString(Bytes.Span);

    /// <summary>Says what it is. A JSON is read whole, so this takes time with a large one.</summary>
    /// <param name="type">The one of its column.</param>
    /// <param name="problem">Where it stops being a JSON, if it should be one.</param>
    public ValueKind Recognize(string type, out JsonProblem? problem, CancellationToken stop = default)
    {
        problem = null;
        var bytes = Bytes.Span;
        if (IsNull) return ValueKind.Null;
        if (IsBinary) return ValueKind.Binary;
        if (bytes.IsEmpty) return ValueKind.Empty;
        if (IsOnlySpaces(bytes)) return ValueKind.Spaces;
        var isDeclared = type.Contains("json", StringComparison.OrdinalIgnoreCase) && !type.EndsWith("[]", StringComparison.Ordinal);
        // In the other types, only an object or a list says that somebody saved a JSON. The lists of PostgreSQL are also between braces.
        if (!isDeclared && (type.EndsWith("[]", StringComparison.Ordinal) || bytes.TrimStart(" \t\r\n"u8) is not [(byte)'{' or (byte)'[', ..])) return ValueKind.Text;
        if (JsonParts.Check(bytes, stop) is not { } found) return ValueKind.Json;
        // A note like "[1] call them" is not a wrong JSON.
        if (isDeclared || LooksLikeJson(bytes)) problem = found;
        return ValueKind.Text;
    }

    private static bool IsOnlySpaces(ReadOnlySpan<byte> text)
    {
        while (!text.IsEmpty)
        {
            Rune.DecodeFromUtf8(text, out var rune, out var length);
            if (!Rune.IsWhiteSpace(rune)) return false;
            text = text[length..];
        }
        return true;
    }

    private static bool LooksLikeJson(ReadOnlySpan<byte> text)
    {
        text = text.TrimStart(" \t\r\n"u8);
        var inside = text[1..].TrimStart(" \t\r\n"u8);
        return text[0] switch
        {
            (byte)'{' => inside.StartsWith("\""u8) || inside.StartsWith("}"u8),
            (byte)'[' => !inside.IsEmpty && (inside[0] is (byte)'{' or (byte)'[' or (byte)'"' or (byte)']'),
            _ => false,
        };
    }
}

/// <summary>Where a text stops being a JSON.</summary>
/// <param name="Line">The first one is 1.</param>
public sealed record JsonProblem(long Line, long Byte);
