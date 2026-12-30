using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using KinSQL.Core.Sql;

namespace KinSQL.Desktop.Editor;

internal sealed record SqlPalette(IBrush Keyword, IBrush Function, IBrush String, IBrush Number, IBrush Comment, IBrush Name, IBrush Statement)
{
    public static readonly SqlPalette Light = Make("#4348C4", "#7A3E9D", "#1B7F4B", "#B4540A", "#6B7288", "#15182C", "#0C5157D6");
    public static readonly SqlPalette Dark = Make("#A9AEFF", "#D9A8F5", "#7FD6A4", "#F2B279", "#969DB8", "#F3F4FA", "#16A9AEFF");

    public static SqlPalette For(StyledElement element) => element.ActualThemeVariant == ThemeVariant.Dark ? Dark : Light;

    private static SqlPalette Make(params string[] c)
    {
        var b = Array.ConvertAll(c, x => (IBrush)Brush.Parse(x).ToImmutable());
        return new(b[0], b[1], b[2], b[3], b[4], b[5], b[6]);
    }
}

/// <summary>Gives colors to the visible lines, with the same reader that separates the statements.</summary>
internal sealed class SqlColorizer(SqlEditor editor) : DocumentColorizingTransformer
{
    // A line this long is data, and its colors would make everything slow.
    private const int MaxLine = 20_000;

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length is 0 or > MaxLine || editor.Sql is not { } sql) return;
        var palette = SqlPalette.For(editor);
        var from = line.Offset;
        if (sql.Outline.Covers(from, out var end, out var kind))
        {
            Paint(from, Math.Min(end, line.EndOffset), Brush(kind, palette));
            from = end;
            if (from >= line.EndOffset) return;
        }
        var text = CurrentContext.Document.GetText(from, line.EndOffset - from);
        var scanner = new SqlScanner(text, sql.Dialect.Syntax);
        while (scanner.Next())
        {
            var brush = scanner.Kind == TokenKind.Word ? BrushOfWord(sql.Dialect, scanner.Text, text.AsSpan(scanner.End), palette) : Brush(scanner.Kind, palette);
            Paint(from + scanner.Start, from + scanner.End, brush);
        }
    }

    private static IBrush? BrushOfWord(SqlDialect dialect, ReadOnlySpan<char> word, ReadOnlySpan<char> after, SqlPalette palette) =>
        dialect.IsKeyword(word) ? palette.Keyword : after.TrimStart().StartsWith("(") ? palette.Function : null;

    private static IBrush? Brush(TokenKind kind, SqlPalette palette) => kind switch
    {
        TokenKind.Comment => palette.Comment,
        // The server runs it, so it does not look like a comment.
        TokenKind.ExecutableComment => palette.Number,
        TokenKind.String => palette.String,
        TokenKind.Number => palette.Number,
        _ => null,
    };

    private void Paint(int from, int to, IBrush? brush)
    {
        if (brush != null && to > from) ChangeLinePart(from, to, element => element.TextRunProperties.SetForegroundBrush(brush));
    }
}

/// <summary>Marks the statement that would run, when there are several.</summary>
internal sealed class CurrentStatement(SqlEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView view, DrawingContext context)
    {
        if (editor.Sql is not { Outline: { Statements.Count: > 1 } outline } || editor.SelectionLength > 0 || outline.At(editor.CaretOffset) is not { } current) return;
        view.EnsureVisualLines();
        if (view.VisualLines.Count == 0) return;
        var length = view.Document.TextLength;
        var first = view.Document.GetLineByOffset(Math.Min(current.Start, length)).LineNumber;
        var last = view.Document.GetLineByOffset(Math.Min(current.End, length)).LineNumber;
        double top = double.MaxValue, bottom = double.MinValue;
        foreach (var line in view.VisualLines)
        {
            if (line.LastDocumentLine.LineNumber < first || line.FirstDocumentLine.LineNumber > last) continue;
            top = Math.Min(top, line.VisualTop - view.ScrollOffset.Y);
            bottom = Math.Max(bottom, line.VisualTop + line.Height - view.ScrollOffset.Y);
        }
        if (bottom > top) context.FillRectangle(SqlPalette.For(editor).Statement, new Rect(0, top, view.Bounds.Width, bottom - top));
    }
}
