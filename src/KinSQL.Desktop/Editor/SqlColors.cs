using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using KinSQL.Core.Sql;

namespace KinSQL.Desktop.Editor;

/// <summary>The colors of the theme that the text uses.</summary>
internal sealed record SqlPalette(IBrush Keyword, IBrush Function, IBrush String, IBrush Number, IBrush Comment, IBrush Line, IBrush Wrong, IBrush Mark)
{
    private static readonly Dictionary<ThemeVariant, SqlPalette> Known = [];

    public static SqlPalette For(StyledElement element)
    {
        // It has none until it is in a window.
        var theme = element.ActualThemeVariant ?? ThemeVariant.Light;
        if (Known.TryGetValue(theme, out var known)) return known;
        var palette = new SqlPalette(Find("AccentInk"), Find("Ink2"), Find("CodeString"), Find("CodeString"), Find("InkMuted"), Find("SurfaceLine"), Find("DangerSoft"), Find("DangerInk"));
        if (palette.Keyword != Brushes.Gray) Known[theme] = palette;
        return palette;

        IBrush Find(string token) => element.TryFindResource(token, theme, out var found) && found is IBrush brush ? brush : Brushes.Gray;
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
            Paint(from + scanner.Start, from + scanner.End, BrushOf(sql.Dialect, scanner.Kind, scanner.Text, text.AsSpan(scanner.End), palette));
        }
    }

    /// <param name="after">What follows it. A word before a parenthesis is a function.</param>
    public static IBrush? BrushOf(SqlDialect dialect, TokenKind kind, ReadOnlySpan<char> text, ReadOnlySpan<char> after, SqlPalette palette) =>
        kind == TokenKind.Word ? BrushOfWord(dialect, text, after, palette) : Brush(kind, palette);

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

/// <summary>Marks what the server did not accept: its line, and a wave under the words.</summary>
internal sealed class ErrorMark(SqlEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView view, DrawingContext context)
    {
        if (editor.Marked is not { } mark || mark.Start + mark.Length > view.Document.TextLength || !view.VisualLinesValid) return;
        var palette = SqlPalette.For(editor);
        var number = view.Document.GetLineByOffset(mark.Start).LineNumber;
        if (view.VisualLines.FirstOrDefault(line => line.FirstDocumentLine.LineNumber <= number && line.LastDocumentLine.LineNumber >= number) is not { } at) return;
        context.FillRectangle(palette.Wrong, new Rect(0, at.VisualTop - view.ScrollOffset.Y, view.Bounds.Width, at.Height));
        var pen = new Pen(palette.Mark, 1.2);
        foreach (var part in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = mark.Start, Length = mark.Length }))
        {
            var wave = new StreamGeometry();
            using (var draw = wave.Open())
            {
                var y = part.Bottom - 4;
                draw.BeginFigure(new Point(part.Left, y), false);
                for (var (x, up) = (part.Left + 2, true); x <= part.Right; x += 2, up = !up) draw.LineTo(new Point(x, up ? y - 2 : y));
                draw.EndFigure(false);
            }
            context.DrawGeometry(null, pen, wave);
        }
    }
}

/// <summary>A line around each place of a snippet, while they are filled.</summary>
internal sealed class PlaceMarks(SqlEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView view, DrawingContext context)
    {
        if (!view.VisualLinesValid) return;
        var pen = new Pen(SqlPalette.For(editor).Keyword);
        foreach (var place in editor.Places)
        {
            foreach (var part in BackgroundGeometryBuilder.GetRectsForSegment(view, place)) context.DrawRectangle(null, pen, part.Deflate(new Thickness(0, 3)).Inflate(new Thickness(1, 0)), 3, 3);
        }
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
        if (bottom > top) context.FillRectangle(SqlPalette.For(editor).Line, new Rect(0, top, view.Bounds.Width, bottom - top));
    }
}
