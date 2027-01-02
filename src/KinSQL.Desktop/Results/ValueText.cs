using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using KinSQL.Core.Results;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;

namespace KinSQL.Desktop.Results;

/// <summary>Shows a part of a value with its colors. It can be selected, and not changed.</summary>
internal sealed class ValueText : TextEditor
{
    private ValuePart? _part;

    public ValueText()
    {
        IsReadOnly = true;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.AllowScrollBelowDocument = false;
        Options.LineHeightFactor = 1.4;
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        Padding = new(12, 8);
        FontSize = 12;
        this[!FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CodeFont");
        this.Paint(ForegroundProperty, "Ink");
        TextArea.Paint(AvaloniaEdit.Editing.TextArea.SelectionBrushProperty, "AccentSoft").Paint(AvaloniaEdit.Editing.TextArea.CaretBrushProperty, "Mark");
        TextArea.SelectionForeground = null;
        TextArea.TextView.LineTransformers.Add(new Colors(this));
        ActualThemeVariantChanged += (_, _) => TextArea.TextView.Redraw();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    /// <summary>Somebody asked to copy, and nothing is selected.</summary>
    public event Action? CopyAsked;

    /// <summary>Somebody went on reading after the end of the part, or before its start.</summary>
    public event Action<int>? PartAsked;

    /// <param name="wraps">A long line goes on below.</param>
    /// <param name="showsSpaces">A text that only has spaces would look empty.</param>
    public void Show(ValuePart? part, bool wraps = true, bool showsSpaces = false)
    {
        _part = part;
        WordWrap = wraps;
        Options.ShowSpaces = Options.ShowTabs = Options.ShowEndOfLine = showsSpaces;
        Document = new TextDocument(part?.Text ?? "");
        ScrollToHome();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var isMain = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        switch (e.Key)
        {
            case Key.C or Key.Insert when isMain:
                // The usual way changes the end of the lines for the ones of the system.
                if (SelectionLength > 0) _ = CopyAsync(Document.GetText(SelectionStart, SelectionLength));
                else CopyAsked?.Invoke();
                break;
            case Key.PageDown when e.KeyModifiers == KeyModifiers.None && VerticalOffset + ViewportHeight >= ExtentHeight - 1: PartAsked?.Invoke(1); break;
            case Key.PageUp when e.KeyModifiers == KeyModifiers.None && VerticalOffset <= 0: PartAsked?.Invoke(-1); break;
            case Key.Tab:
                // Nothing can be written here, so it goes on to the next control.
                Avalonia.Controls.TopLevel.GetTopLevel(this)?.FocusManager?.TryMoveFocus(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? NavigationDirection.Previous : NavigationDirection.Next);
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <returns>Whether it is in the clipboard.</returns>
    public async Task<bool> CopyAsync(string text)
    {
        if (Avalonia.Controls.TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return false;
        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception)
        {
            // Another program has the clipboard open.
            return false;
        }
    }

    private sealed class Colors(ValueText owner) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (owner._part is not { Marks: { Count: > 0 } marks } || line.Length == 0) return;
            var palette = SqlPalette.For(owner);
            int low = 0, high = marks.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (marks[middle].End <= line.Offset) low = middle + 1;
                else high = middle;
            }
            for (; low < marks.Count && marks[low].Start < line.EndOffset; low++)
            {
                var (start, end, kind) = marks[low];
                IBrush? brush = kind switch
                {
                    MarkKind.Name => palette.Keyword,
                    MarkKind.String => palette.String,
                    MarkKind.Word => palette.Function,
                    MarkKind.Sign or MarkKind.Place => palette.Comment,
                    _ => null,
                };
                if (brush != null) ChangeLinePart(Math.Max(start, line.Offset), Math.Min(end, line.EndOffset), element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }
    }
}
