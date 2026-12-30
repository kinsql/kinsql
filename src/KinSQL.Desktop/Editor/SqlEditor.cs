using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using KinSQL.Desktop.Connections;

namespace KinSQL.Desktop.Editor;

/// <summary>Edits SQL, with colors and suggestions.</summary>
public sealed class SqlEditor : TextEditor
{
    private SqlDocument? _sql;
    private CompletionWindow? _window;
    private int _asked;

    public SqlEditor()
    {
        ShowLineNumbers = true;
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 2;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.AllowScrollBelowDocument = false;
        TextArea.TextView.LineTransformers.Add(new SqlColorizer(this));
        TextArea.TextView.BackgroundRenderers.Add(new CurrentStatement(this));
        TextArea.TextEntered += (_, e) => OnTextEntered(e.Text);
        TextArea.Caret.PositionChanged += (_, _) => TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
        TextArea.SelectionChanged += (_, _) => TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
        ActualThemeVariantChanged += (_, _) => TextArea.TextView.Redraw();
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    public SqlDocument? Sql
    {
        get => _sql;
        set
        {
            if (_sql == value) return;
            _window?.Close();
            if (_sql != null) _sql.OutlineChanged -= OnOutlineChanged;
            _sql = value;
            Document = value?.Text ?? new TextDocument();
            if (value != null) value.OutlineChanged += OnOutlineChanged;
        }
    }

    /// <summary>What is known of the server, to suggest names. It can be null.</summary>
    public Func<Catalog?>? Catalog { get; set; }
    public string Schema { get; set; } = "";

    private void OnOutlineChanged()
    {
        // With several lines, a change in one can give other colors to the next ones.
        TextArea.TextView.Redraw();
    }

    private void OnTextEntered(string? text)
    {
        if (_window != null || text is not { Length: 1 }) return;
        var c = text[0];
        if (c == '.' || ((char.IsLetter(c) || c == '_') && !IsInsideWord())) _ = SuggestAsync(asked: false);
    }

    /// <summary>Suggestions open with the first letter. Later the user has already said no to them.</summary>
    private bool IsInsideWord() => CaretOffset >= 2 && Document.GetCharAt(CaretOffset - 2) is var before && (char.IsLetterOrDigit(before) || before is '_' or '$');

    /// <param name="asked">The user asked for them, so they are shown even if nothing is written.</param>
    public async Task SuggestAsync(bool asked)
    {
        if (_sql is not { } sql) return;
        var number = ++_asked;
        var caret = CaretOffset;
        var (statement, start) = Suggestions.StatementAt(sql, caret);
        List<Suggestion> items;
        int from;
        try
        {
            (from, _, items) = await Suggestions.FindAsync(statement, caret - start, sql.Dialect, Catalog?.Invoke(), Schema);
        }
        catch (Exception)
        {
            // Without the server there are no suggestions, and whoever writes does not need to know why.
            return;
        }
        from += start;
        // While the server answered, the user could write more or go to another place.
        if (number != _asked || sql != _sql || items.Count == 0 || CaretOffset < from || !IsVisible) return;
        var written = Document.GetText(from, CaretOffset - from);
        if (written.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '$' or '"' or '`' or '['))) return;
        Show(items, from, written.TrimStart('"', '`', '['), asked);
    }

    private void Show(List<Suggestion> items, int from, string written, bool asked)
    {
        _window?.Close();
        var window = new CompletionWindow(TextArea) { StartOffset = from, EndOffset = CaretOffset, CloseAutomatically = true, MinWidth = 260, Width = 380 };
        foreach (var item in items) window.CompletionList.CompletionData.Add(new Completion(item));
        if (written.Length > 0 || !asked) window.CompletionList.SelectItem(written);
        if (window.CompletionList.ListBox is { ItemCount: 0 }) return;
        window.Closed += (_, _) => { if (_window == window) _window = null; };
        _window = window;
        window.Show();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = SuggestAsync(asked: true);
        }
        else if (e.Key is Key.Divide or Key.OemQuestion or Key.Oem2 && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            e.Handled = true;
            ToggleComment();
        }
        base.OnKeyDown(e);
    }

    /// <summary>Makes the selected lines a comment, or takes it away if all of them are.</summary>
    public void ToggleComment()
    {
        var first = Document.GetLineByOffset(SelectionStart).LineNumber;
        var last = Document.GetLineByOffset(SelectionStart + SelectionLength).LineNumber;
        var lines = Enumerable.Range(first, last - first + 1).Select(Document.GetLineByNumber).Where(line => Document.GetText(line).Trim().Length > 0).ToList();
        var remove = lines.Count > 0 && lines.All(line => Document.GetText(line).TrimStart().StartsWith("--"));
        using (Document.RunUpdate())
        {
            foreach (var line in Enumerable.Reverse(lines))
            {
                var text = Document.GetText(line);
                var at = line.Offset + text.Length - text.TrimStart().Length;
                if (!remove) Document.Insert(at, "-- ");
                else Document.Remove(at, text.TrimStart().StartsWith("-- ") ? 3 : 2);
            }
        }
    }

    private sealed class Completion(Suggestion item) : ICompletionData
    {
        public IImage? Image => null;
        public string Text => item.Name;
        public object Description => null!;
        // Columns of the tables of the query are what is usually looked for.
        public double Priority => 10 - (int)item.Kind;

        // It is made only for the visible ones.
        public object Content
        {
            get
            {
                var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                text.Inlines!.Add(new Run(item.Name));
                var detail = item.Detail.Length > 0 ? item.Detail : item.Kind is SuggestionKind.Keyword or SuggestionKind.Column ? "" : Localization.Texts.Current.Kind(item.Kind);
                if (detail.Length > 0) text.Inlines.Add(new Run("   " + detail) { Foreground = Brushes.Gray, FontSize = 11 });
                return text;
            }
        }

        public void Complete(TextArea textArea, ISegment segment, EventArgs e)
        {
            // A closing quote that was already there would be repeated.
            var end = segment.EndOffset;
            var document = textArea.Document;
            if (end < document.TextLength && segment.Length > 0 && document.GetCharAt(segment.Offset) is var open and ('"' or '`' or '[')
                && document.GetCharAt(end) == (open == '[' ? ']' : open)) end++;
            document.Replace(segment.Offset, end - segment.Offset, item.Text);
        }
    }
}
