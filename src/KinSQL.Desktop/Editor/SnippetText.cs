using System.Diagnostics.CodeAnalysis;
using AvaloniaEdit.Snippets;

namespace KinSQL.Desktop.Editor;

/// <summary>The text of a snippet. Where it says ${name}, something has to be written.</summary>
internal static class SnippetText
{
    public const int MaxLength = 20_000;
    private const int MaxName = 60;

    /// <param name="IsPlace">It has to be filled, and the text is its name.</param>
    public readonly record struct Part(string Text, bool IsPlace);

    public static List<Part> Read(string text)
    {
        var parts = new List<Part>();
        var written = 0;
        for (var at = 0; (at = text.IndexOf("${", at, StringComparison.Ordinal)) >= 0;)
        {
            if (!TryReadName(text.AsSpan(at + 2), out var name))
            {
                // It is only text, like in a function that is written in another language.
                at += 2;
                continue;
            }
            if (at > written) parts.Add(new(text[written..at], false));
            parts.Add(new(name, true));
            at = written = at + name.Length + 3;
        }
        if (written < text.Length) parts.Add(new(text[written..], false));
        return parts;
    }

    private static bool TryReadName(ReadOnlySpan<char> text, [NotNullWhen(true)] out string? name)
    {
        name = null;
        var end = text[..Math.Min(text.Length, MaxName + 1)].IndexOf('}');
        if (end <= 0 || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[end - 1])) return false;
        foreach (var c in text[..end]) if (!(char.IsLetterOrDigit(c) || c is '_' or '-' or ' ')) return false;
        name = text[..end].ToString();
        return true;
    }

    /// <summary>What the editor inserts: a place that is repeated is filled only once.</summary>
    public static Snippet Build(string text)
    {
        var snippet = new Snippet();
        var places = new Dictionary<string, SnippetReplaceableTextElement>();
        foreach (var part in Read(text))
        {
            if (!part.IsPlace) snippet.Elements.Add(new SnippetTextElement { Text = part.Text });
            else if (places.TryGetValue(part.Text, out var first)) snippet.Elements.Add(new SnippetBoundElement { TargetElement = first });
            else snippet.Elements.Add(places[part.Text] = new SnippetReplaceableTextElement { Text = part.Text });
        }
        return snippet;
    }

    /// <summary>The start of it, in one line.</summary>
    public static string OneLine(string text, int length = 400) => string.Join(' ', (text.Length > length ? text[..length] + "…" : text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
