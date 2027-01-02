using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Snippets;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;

namespace KinSQL.Desktop.Editor;

/// <summary>Edits SQL, with colors and suggestions.</summary>
public sealed class SqlEditor : TextEditor
{
    private static readonly Localization.Texts T = Localization.Texts.Current;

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
        TextArea.TextView.BackgroundRenderers.Add(new ErrorMark(this));
        TextArea.TextView.BackgroundRenderers.Add(new PlaceMarks(this));
        Options.HighlightCurrentLine = true;
        Options.LineHeightFactor = 1.5;
        Padding = new(0, 13, 0, 0);
        PaintTheme();
        // The numbers have a line at their right, and some room before the text.
        foreach (var margin in TextArea.LeftMargins)
        {
            if (margin is LineNumberMargin numbers) (numbers.MinWidth, numbers.Margin) = (40, new(0, 0, 10, 0));
            else if (margin is Avalonia.Controls.Shapes.Line line)
            {
                line.StrokeDashArray = [];
                line.Margin = new(0, -13, 12, 0);
                line.Paint(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Line");
            }
        }
        TextArea.TextEntered += (_, e) => OnTextEntered(e.Text);
        TextArea.Caret.PositionChanged += (_, _) => TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
        TextArea.SelectionChanged += (_, _) => TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
        ActualThemeVariantChanged += (_, _) => { PaintTheme(); TextArea.TextView.Redraw(); };
        AttachedToVisualTree += (_, _) => PaintTheme();
    }

    private void PaintTheme()
    {
        var palette = SqlPalette.For(this);
        TextArea.TextView.CurrentLineBackground = palette.Line;
        TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        LineNumbersForeground = palette.Comment;
        this.Paint(ForegroundProperty, "Ink");
        TextArea.Paint(TextArea.SelectionBrushProperty, "AccentSoft").Paint(TextArea.CaretBrushProperty, "Mark");
        TextArea.SelectionForeground = null;
    }

    internal void Apply(Storage.Settings settings)
    {
        FontSize = Math.Clamp(settings.EditorSize, 9, 28);
        if (settings.EditorFont.Length > 0) FontFamily = new(settings.EditorFont);
        else this[!FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CodeFont");
        Options.IndentationSize = Math.Clamp(settings.Indent, 1, 8);
        _suggests = settings.Suggests;
    }

    private bool _suggests = true;

    internal bool HasSuggestions => _window != null;

    /// <summary>What the server did not accept.</summary>
    internal (int Start, int Length)? Marked { get; private set; }

    /// <summary>It stays until something is written.</summary>
    internal void Mark((int Start, int Length)? place)
    {
        if (Marked == place) return;
        Marked = place;
        TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    public SqlDocument? Sql
    {
        get => _sql;
        set
        {
            if (_sql == value) return;
            _window?.Close();
            StopFilling();
            if (_sql != null) _sql.OutlineChanged -= OnOutlineChanged;
            _sql = value;
            Document = value?.Text ?? new TextDocument();
            if (value != null) value.OutlineChanged += OnOutlineChanged;
        }
    }

    /// <summary>What is known of the server, to suggest names. It can be null.</summary>
    public Func<Catalog?>? Catalog { get; set; }
    public string Schema { get; set; } = "";

    /// <summary>The pieces of SQL that can be written here.</summary>
    internal Func<IEnumerable<Storage.Snippet>>? Snippets { get; set; }
    private InsertionContext? _filling;
    private List<SnippetReplaceableTextElement> _places = [];

    /// <summary>What is still to be filled of the last snippet.</summary>
    internal IEnumerable<ISegment> Places => _filling is { } filling ? _places.Select(place => filling.GetActiveElement(place)?.Segment).OfType<ISegment>() : [];

    private void OnOutlineChanged()
    {
        Mark(null);
        // With several lines, a change in one can give other colors to the next ones.
        TextArea.TextView.Redraw();
    }

    private void OnTextEntered(string? text)
    {
        if (_window != null || !_suggests || text is not { Length: 1 }) return;
        var c = text[0];
        if (c == '.' || ((char.IsLetter(c) || c == '_') && !IsInsideWord() && !IsParameter())) _ = SuggestAsync(asked: false);
    }

    /// <summary>Suggestions open with the first letter. Later the user has already said no to them.</summary>
    private bool IsInsideWord() => CaretOffset >= 2 && Document.GetCharAt(CaretOffset - 2) is var before && (char.IsLetterOrDigit(before) || before is '_' or '$');

    /// <summary>The name of a parameter is new, and a suggestion would change it. After ::, a type can be one.</summary>
    private bool IsParameter() => CaretOffset >= 2 && Document.GetCharAt(CaretOffset - 2) == ':' && !(CaretOffset >= 3 && Document.GetCharAt(CaretOffset - 3) == ':');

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
            (from, _, items) = await Suggestions.FindAsync(statement, caret - start, sql.Dialect, Catalog?.Invoke(), Schema, Snippets?.Invoke());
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
        var window = new CompletionWindow(TextArea) { StartOffset = from, EndOffset = CaretOffset, CloseAutomatically = true, MinWidth = 260, Width = 430 };
        foreach (var item in items) window.CompletionList.CompletionData.Add(new Completion(this, item, written));
        if (written.Length > 0 || !asked) window.CompletionList.SelectItem(written);
        if (window.CompletionList.ListBox is { ItemCount: 0 }) return;
        window.Closed += (_, _) => { if (_window == window) _window = null; };
        _window = window;
        if (window.CompletionList.ListBox is { } list)
        {
            // The usual one keeps room for a picture, and does not use the whole width.
            list.ItemTemplate = Ui.Template<ICompletionData>(data => (Control)data.Content);
            list.Background = Brushes.Transparent;
        }
        window.CompletionList.Background = Brushes.Transparent;
        // What was written about it, and the keys.
        var comment = Ui.Text("", "small ink2");
        var foot = new Border
        {
            Padding = new(13, 8),
            BorderThickness = new(0, 1, 0, 0),
            Child = Ui.Column(6, comment, Ui.Row(8, Ui.Key("Tab"), Ui.Line(T.ToInsert, "small ink2"), Ui.Key("Esc"), Ui.Line(T.ToClose, "small ink2"))),
        }.Paint(Border.BorderBrushProperty, "Line");
        window.Child = null;
        window.Child = new Border
        {
            CornerRadius = new(5),
            BorderThickness = new(1),
            ClipToBounds = true,
            Child = new DockPanel { Children = { foot.Docked(Dock.Bottom), window.CompletionList } },
        }.With("suggestions").Paint(Border.BackgroundProperty, "Surface").Paint(Border.BorderBrushProperty, "Line");
        window.MaxHeight = 340;
        window.CompletionList.MaxHeight = 246;
        window.CompletionList.SelectionChanged += (_, _) => Describe();
        Describe();
        window.Show();

        void Describe()
        {
            comment.Text = (window.CompletionList.SelectedItem as Completion)?.Comment;
            comment.IsVisible = comment.Text is { Length: > 0 };
        }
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

    /// <summary>Writes it instead of a part of the text. The key Tab goes through its places. It never runs.</summary>
    internal void InsertSnippet(string text, int start, int length)
    {
        StopFilling();
        using (Document.RunUpdate())
        {
            if (length > 0) Document.Remove(start, length);
            TextArea.ClearSelection();
            CaretOffset = start;
        }
        var filling = new InsertionContext(TextArea, start);
        _filling = filling;
        filling.Deactivated += (_, _) =>
        {
            if (_filling != filling) return;
            _filling = null;
            TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
        };
        var snippet = SnippetText.Build(text);
        var renderers = TextArea.TextView.BackgroundRenderers;
        var usual = renderers.ToList();
        using (Document.RunUpdate())
        {
            snippet.Insert(filling);
            filling.RaiseInsertionCompleted(EventArgs.Empty);
        }
        // The ones of the editor are green in every theme.
        foreach (var added in renderers.Except(usual).ToList()) renderers.Remove(added);
        _places = [.. snippet.Elements.OfType<SnippetReplaceableTextElement>()];
        TextArea.Caret.BringCaretToView();
    }

    private void StopFilling() => _filling?.Deactivate(new SnippetEventArgs(DeactivateReason.Unknown));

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

    private sealed class Completion(SqlEditor editor, Suggestion item, string written) : ICompletionData
    {
        public IImage? Image => null;
        public string Text => item.Name;
        public object Description => null!;
        public string Comment => item.Comment;
        // What a screen reader says of its line.
        public override string ToString() => item.Kind == SuggestionKind.Keyword ? item.Name : $"{item.Name}, {T.Kind(item.Kind)}";
        // Columns of the tables of the query are what is usually looked for.
        public double Priority => 10 - (int)item.Kind;

        // It is made only for the visible ones.
        public object Content
        {
            get
            {
                var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }.With("mono");
                var at = written.Length > 0 ? item.Name.IndexOf(written, StringComparison.OrdinalIgnoreCase) : -1;
                if (at < 0) name.Text = item.Name;
                else name.Inlines!.AddRange([new Run(item.Name[..at]), new Run(item.Name.Substring(at, written.Length)) { FontWeight = FontWeight.Bold }, new Run(item.Name[(at + written.Length)..])]);
                var detail = item.Kind == SuggestionKind.Column ? item.Owner : item.Detail.Length > 0 ? item.Detail : item.Kind == SuggestionKind.Keyword ? "" : T.Kind(item.Kind);
                var icon = Ui.Icon(item.Kind switch
                {
                    SuggestionKind.Column => IconKind.Columns3,
                    SuggestionKind.Table or SuggestionKind.Alias => IconKind.PanelsTopLeft,
                    SuggestionKind.View => IconKind.Eye,
                    SuggestionKind.Schema => IconKind.Layers,
                    SuggestionKind.Function => IconKind.CodeXml,
                    SuggestionKind.Snippet => IconKind.SquarePen,
                    _ => IconKind.Text,
                }, "ink2");
                icon.Margin = new(0, 0, 9, 0);
                var row = new DockPanel { Height = 30, Children = { icon.Docked(Dock.Left), Ui.Line(detail, "small ink2").Docked(Dock.Right), Ui.Line(item.Kind == SuggestionKind.Column ? item.Detail : "", "small mono muted").Docked(Dock.Right), name } };
                row.Children[1].Margin = row.Children[2].Margin = new(16, 0, 0, 0);
                return row;
            }
        }

        public void Complete(TextArea textArea, ISegment segment, EventArgs e)
        {
            // A closing quote that was already there would be repeated.
            var end = segment.EndOffset;
            var document = textArea.Document;
            if (end < document.TextLength && segment.Length > 0 && document.GetCharAt(segment.Offset) is var open and ('"' or '`' or '[')
                && document.GetCharAt(end) == (open == '[' ? ']' : open)) end++;
            if (item.Kind == SuggestionKind.Snippet) editor.InsertSnippet(item.Text, segment.Offset, end - segment.Offset);
            else document.Replace(segment.Offset, end - segment.Offset, item.Text);
        }
    }
}
