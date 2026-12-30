using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using KinSQL.Core.Results;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Results;

/// <summary>Where the user is in a result, to come back to it later.</summary>
internal sealed record GridPlace(double[] Widths, bool[] SetByUser, double Top, double Left, long Row, int Column);

/// <summary>
/// Shows a result of any size. There are no controls for the cells: only the
/// text of the visible ones exists, and it is drawn directly.
/// </summary>
public sealed class ResultGrid : Grid
{
    private readonly Cells _cells = new();
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };

    public ResultGrid()
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        SetColumn(_vertical, 1);
        SetRow(_horizontal, 1);
        Children.AddRange([_cells, _vertical, _horizontal]);
        _vertical.ValueChanged += (_, e) => _cells.Top = e.NewValue;
        _horizontal.ValueChanged += (_, e) => _cells.Left = e.NewValue;
        _cells.Scrolled += UpdateBars;
    }

    public ResultStore? Store
    {
        get => _cells.Store;
        set => _cells.Store = value;
    }

    /// <summary>Has to be called when the result has more rows.</summary>
    public void Refresh() => _cells.Refresh();

    internal Cells View => _cells;

    internal GridPlace? Place
    {
        get => _cells.Place;
        set => _cells.Place = value;
    }

    private void UpdateBars()
    {
        _vertical.Maximum = _cells.MaxTop;
        _vertical.ViewportSize = _cells.VisibleRows;
        _vertical.SmallChange = 1;
        _vertical.LargeChange = Math.Max(1, _cells.VisibleRows - 1);
        _vertical.Value = _cells.Top;
        _horizontal.Maximum = _cells.MaxLeft;
        _horizontal.ViewportSize = _cells.Bounds.Width;
        _horizontal.SmallChange = 40;
        _horizontal.LargeChange = Math.Max(40, _cells.Bounds.Width / 2);
        _horizontal.Value = _cells.Left;
    }

    internal sealed class Cells : Control
    {
        private const double RowHeight = 24;
        private const double HeaderHeight = 28;
        private const double CellPadding = 8;
        private const double MinColumnWidth = 48;
        private const double FirstMaxWidth = 360;
        private const double GripWidth = 5;
        private const int SampleRows = 60;
        private const double FontSize = 12.5;
        // Enough to fill the widest column that fits in a screen.
        private const int MaxShownText = 600;

        private static readonly Typeface Regular = new(FontFamily.Default);
        private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        private static readonly Typeface Italic = new(FontFamily.Default, FontStyle.Italic);
        private static readonly Cursor Resize = new(StandardCursorType.SizeWestEast);

        private ResultStore? _store;
        private double[] _widths = [];
        private bool[] _setByUser = [];
        private bool _sized;
        private bool _grew;
        private long _rows;
        private double _top;
        private double _left;
        private long _selectedRow = -1;
        private int _selectedColumn;
        private int _resizing = -1;
        private double _resizeFrom;
        // The texts of the last frame, to be used again in the next one.
        private Dictionary<(long Row, int Column), FormattedText> _texts = [];
        private Dictionary<(long Row, int Column), FormattedText> _nextTexts = [];
        private Palette _palette = Palette.Light;

        public Cells()
        {
            Focusable = true;
            ClipToBounds = true;
            ActualThemeVariantChanged += (_, _) => { _texts.Clear(); InvalidateVisual(); };
        }

        public event Action? Scrolled;

        public ResultStore? Store
        {
            get => _store;
            set
            {
                _store = value;
                _texts.Clear();
                _widths = value == null ? [] : [.. value.Columns.Select(c => WidthOf(c.Name, Bold))];
                _setByUser = new bool[_widths.Length];
                _sized = false;
                _rows = 0;
                _top = _left = 0;
                _selectedRow = -1;
                _selectedColumn = 0;
                Refresh();
            }
        }

        /// <summary>It has to be set after its result.</summary>
        public GridPlace? Place
        {
            get => _store == null ? null : new([.. _widths], [.. _setByUser], _top, _left, _selectedRow, _selectedColumn);
            set
            {
                if (value == null || value.Widths.Length != _widths.Length) return;
                (_widths, _setByUser, _selectedRow, _selectedColumn) = ([.. value.Widths], [.. value.SetByUser], value.Row, value.Column);
                (_top, _left, _sized) = (value.Top, value.Left, true);
                Refresh();
            }
        }

        public double VisibleRows => Math.Max(0, (Bounds.Height - HeaderHeight) / RowHeight);
        public double MaxTop => Math.Max(0, _rows - Math.Floor(VisibleRows));
        public double MaxLeft => Math.Max(0, GutterWidth + _widths.Sum() - Bounds.Width);

        public double Top
        {
            get => _top;
            set => ScrollTo(value, _left);
        }

        public double Left
        {
            get => _left;
            set => ScrollTo(_top, value);
        }

        private double GutterWidth => Math.Max(3, _rows.ToString(CultureInfo.InvariantCulture).Length) * 7.5 + 2 * CellPadding;

        public void Refresh()
        {
            _rows = _store?.RowCount ?? 0;
            if (!_sized && _rows > 0) SizeColumns();
            ScrollTo(_top, _left);
            Scrolled?.Invoke();
            InvalidateVisual();
        }

        private void ScrollTo(double top, double left)
        {
            top = Math.Clamp(top, 0, MaxTop);
            left = Math.Clamp(left, 0, MaxLeft);
            if (top == _top && left == _left) return;
            (_top, _left) = (top, left);
            Scrolled?.Invoke();
            InvalidateVisual();
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            Refresh();
        }

        /// <summary>Makes the columns as wide as what the first rows need.</summary>
        private void SizeColumns()
        {
            var count = (int)Math.Min(_rows, SampleRows);
            for (var r = 0; r < count; r++)
            {
                if (!_store!.TryRead(r, out var row)) break;
                var cells = row.Cells();
                for (var c = 0; c < _widths.Length; c++)
                {
                    cells.Next();
                    if (cells.IsNull || _setByUser[c] || _widths[c] >= FirstMaxWidth) continue;
                    _widths[c] = Math.Min(FirstMaxWidth, Math.Max(_widths[c], WidthOf(Shown(cells, c, 80), Regular)));
                }
            }
            // With less, the later rows may need more.
            _sized = count == SampleRows;
        }

        private static double WidthOf(string text, Typeface typeface) =>
            Math.Clamp(Math.Ceiling(Layout(text, typeface, Brushes.Black).Width) + 2 * CellPadding + 4, MinColumnWidth, FirstMaxWidth);

        private static FormattedText Layout(string text, Typeface typeface, IBrush brush) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, brush);

        private string Shown(in CellReader cell, int column, int maxLength)
        {
            var text = cell.Text(maxLength);
            foreach (var c in text)
            {
                // A line break would draw over the next rows.
                if (char.IsControl(c)) return string.Create(text.Length, text, static (to, from) =>
                {
                    for (var i = 0; i < to.Length; i++) to[i] = char.IsControl(from[i]) ? ' ' : from[i];
                });
            }
            return text;
        }

        public override void Render(DrawingContext context)
        {
            _palette = ActualThemeVariant == ThemeVariant.Dark ? Palette.Dark : Palette.Light;
            context.FillRectangle(_palette.Background, new Rect(Bounds.Size));
            if (_store is not { } store) return;

            var gutter = GutterWidth;
            var (firstColumn, firstX) = (0, gutter - _left);
            while (firstColumn < _widths.Length && firstX + _widths[firstColumn] <= gutter) firstX += _widths[firstColumn++];
            var firstRow = (long)_top;

            using (context.PushClip(new Rect(0, HeaderHeight, Bounds.Width, Math.Max(0, Bounds.Height - HeaderHeight))))
            {
                var y = HeaderHeight - (_top - firstRow) * RowHeight;
                for (var r = firstRow; r < _rows && y < Bounds.Height; r++, y += RowHeight)
                {
                    if (!store.TryRead(r, out var row)) break;
                    DrawRow(context, r, row, y, gutter, firstColumn, firstX);
                }
            }
            DrawHeader(context, store, gutter, firstColumn, firstX);

            (_texts, _nextTexts) = (_nextTexts, _texts);
            _nextTexts.Clear();
            if (!_grew) return;
            // This frame was drawn with some columns still narrow.
            _grew = false;
            Dispatcher.UIThread.Post(() => { _texts.Clear(); Refresh(); });
        }

        private void DrawRow(DrawingContext context, long r, RowView row, double y, double gutter, int firstColumn, double firstX)
        {
            if (r % 2 == 1) context.FillRectangle(_palette.Stripe, new Rect(0, y, Bounds.Width, RowHeight));
            using (context.PushClip(new Rect(gutter, y, Math.Max(0, Bounds.Width - gutter), RowHeight)))
            {
                var cells = row.Cells();
                for (var c = 0; c < firstColumn; c++) cells.Next();
                var x = firstX;
                for (var c = firstColumn; c < _widths.Length && x < Bounds.Width; x += _widths[c++])
                {
                    cells.Next();
                    if (r == _selectedRow && c == _selectedColumn)
                        context.FillRectangle(_palette.Selection, new Rect(x, y, _widths[c], RowHeight));
                    var text = Text(r, c, cells);
                    var isNumber = _store!.Columns[c].IsNumber && !cells.IsNull;
                    var at = isNumber ? x + _widths[c] - CellPadding - text.Width : x + CellPadding;
                    context.DrawText(text, new Point(at, y + (RowHeight - text.Height) / 2));
                    context.FillRectangle(_palette.Line, new Rect(x + _widths[c] - 1, y, 1, RowHeight));
                }
            }
            var number = Text(r, -1, default);
            context.DrawText(number, new Point(gutter - CellPadding - number.Width, y + (RowHeight - number.Height) / 2));
        }

        private FormattedText Text(long row, int column, in CellReader cell)
        {
            var key = (row, column);
            if (!_texts.TryGetValue(key, out var text))
            {
                if (column < 0) text = Layout((row + 1).ToString(CultureInfo.InvariantCulture), Regular, _palette.Faint);
                else
                {
                    text = cell.IsNull ? Layout("NULL", Italic, _palette.Faint) : Layout(Shown(cell, column, MaxShownText), Regular, _palette.Text);
                    if (_store!.Columns[column].IsNumber && !cell.IsNull) FitNumber(column, text);
                    text.MaxTextWidth = Math.Max(1, _widths[column] - 2 * CellPadding);
                    text.MaxLineCount = 1;
                    text.Trimming = TextTrimming.CharacterEllipsis;
                }
            }
            _nextTexts[key] = text;
            return text;
        }

        /// <summary>Part of a number would look like another number, so its column grows until it fits.</summary>
        private void FitNumber(int column, FormattedText text)
        {
            var needed = Math.Ceiling(text.Width) + 2 * CellPadding + 1;
            if (needed <= _widths[column] || _setByUser[column]) return;
            _widths[column] = needed;
            _grew = true;
        }

        private void DrawHeader(DrawingContext context, ResultStore store, double gutter, int firstColumn, double firstX)
        {
            context.FillRectangle(_palette.Header, new Rect(0, 0, Bounds.Width, HeaderHeight));
            using (context.PushClip(new Rect(gutter, 0, Math.Max(0, Bounds.Width - gutter), HeaderHeight)))
            {
                var x = firstX;
                for (var c = firstColumn; c < _widths.Length && x < Bounds.Width; x += _widths[c++])
                {
                    var key = (-1L, c);
                    if (!_texts.TryGetValue(key, out var text))
                    {
                        text = Layout(store.Columns[c].Name, Bold, _palette.Text);
                        text.MaxTextWidth = Math.Max(1, _widths[c] - 2 * CellPadding);
                        text.MaxLineCount = 1;
                        text.Trimming = TextTrimming.CharacterEllipsis;
                    }
                    _nextTexts[key] = text;
                    context.DrawText(text, new Point(x + CellPadding, (HeaderHeight - text.Height) / 2));
                    context.FillRectangle(_palette.Line, new Rect(x + _widths[c] - 1, 0, 1, HeaderHeight));
                }
            }
            context.FillRectangle(_palette.Line, new Rect(0, HeaderHeight - 1, Bounds.Width, 1));
            context.FillRectangle(_palette.Line, new Rect(gutter - 1, 0, 1, Bounds.Height));
        }

        private int ColumnAt(double x, out double end)
        {
            end = GutterWidth - _left;
            if (x < GutterWidth) return -1;
            for (var c = 0; c < _widths.Length; c++)
            {
                end += _widths[c];
                if (x < end) return c;
            }
            return -1;
        }

        /// <summary>The column whose right border is under the pointer.</summary>
        private int GripAt(Point point)
        {
            if (point.Y >= HeaderHeight) return -1;
            var column = ColumnAt(point.X - GripWidth, out var end);
            return column >= 0 && Math.Abs(point.X - end) <= GripWidth ? column
                : (column = ColumnAt(point.X, out end)) >= 0 && end - point.X <= GripWidth ? column : -1;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var point = e.GetPosition(this);
            if (GripAt(point) is >= 0 and var grip)
            {
                _resizing = grip;
                _resizeFrom = _widths[grip] - point.X;
                e.Pointer.Capture(this);
                return;
            }
            var row = (long)(_top + (point.Y - HeaderHeight) / RowHeight);
            if (point.Y < HeaderHeight || row >= _rows || ColumnAt(point.X, out _) is not (>= 0 and var column)) return;
            Select(row, column);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var point = e.GetPosition(this);
            if (_resizing < 0)
            {
                Cursor = GripAt(point) >= 0 ? Resize : null;
                return;
            }
            _setByUser[_resizing] = true;
            _widths[_resizing] = Math.Max(MinColumnWidth, _resizeFrom + point.X);
            _texts.Clear();
            Refresh();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _resizing = -1;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            var sideways = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : e.Delta.X;
            var down = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0 : e.Delta.Y;
            ScrollTo(_top - down * 3, _left - sideways * 60);
            e.Handled = true;
        }

        protected override async void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_rows == 0 || e.Handled) return;
            var control = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
            var page = Math.Max(1, (long)VisibleRows - 1);
            var (row, column) = (Math.Max(0, _selectedRow), _selectedColumn);
            switch (e.Key)
            {
                case Key.C when control:
                    e.Handled = true;
                    if (SelectedText() is { } text && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                    {
                        try { await clipboard.SetTextAsync(text); }
                        catch (Exception) { /* Another program has the clipboard open. */ }
                    }
                    return;
                case Key.Up: row--; break;
                case Key.Down: row++; break;
                case Key.PageUp: row -= page; break;
                case Key.PageDown: row += page; break;
                case Key.Left: column--; break;
                case Key.Right: column++; break;
                case Key.Home when control: row = 0; break;
                case Key.End when control: row = _rows - 1; break;
                case Key.Home: column = 0; break;
                case Key.End: column = _widths.Length - 1; break;
                default: return;
            }
            e.Handled = true;
            Select(Math.Clamp(row, 0, _rows - 1), Math.Clamp(column, 0, _widths.Length - 1));
        }

        internal double WidthOf(int column) => _widths[column];

        protected override AutomationPeer OnCreateAutomationPeer() => new CellsPeer(this);

        /// <summary>What a screen reader says of the selected cell.</summary>
        internal string Describe()
        {
            if (SelectedText(MaxShownText) is not { } value) return "";
            return Texts.Current.Cell(_selectedRow + 1, _store!.Columns[_selectedColumn].Name, value);
        }

        /// <summary>The whole value of the selected cell. NULL gives an empty text.</summary>
        public string? SelectedText(int maxLength = int.MaxValue)
        {
            if (_selectedRow < 0 || _store is not { } store || !store.TryRead(_selectedRow, out var row)) return null;
            var cells = row.Cells();
            for (var c = 0; c <= _selectedColumn; c++) cells.Next();
            return cells.IsNull ? "" : cells.Text(maxLength);
        }

        public void Select(long row, int column)
        {
            var before = Describe();
            (_selectedRow, _selectedColumn) = (row, column);
            (ControlAutomationPeer.FromElement(this) as CellsPeer)?.SelectionChanged(before);
            var full = Math.Max(1, Math.Floor(VisibleRows));
            var top = row < _top ? row : row >= _top + full ? row - full + 1 : _top;
            var start = _widths.Take(column).Sum();
            var room = Bounds.Width - GutterWidth;
            var left = start < _left ? start : start + _widths[column] > _left + room ? Math.Min(start, start + _widths[column] - room) : _left;
            ScrollTo(top, left);
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Tells screen readers the size of the result and the selected cell. Avalonia
    /// has no way to describe a table to them.
    /// </summary>
    private sealed class CellsPeer(Cells owner) : ControlAutomationPeer(owner), IValueProvider
    {
        public bool IsReadOnly => true;
        public string Value => owner.Describe();
        public void SetValue(string? value) => throw new InvalidOperationException("The results are read-only");

        public void SelectionChanged(string before) => RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, Value);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;
        protected override string GetNameCore() => Texts.Current.Results;
        protected override string GetHelpTextCore() => owner.Store is { } store ? Texts.Current.ResultsSize(store.RowCount, store.Columns.Count) : "";
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }

    private sealed record Palette(IBrush Background, IBrush Stripe, IBrush Header, IBrush Line, IBrush Text, IBrush Faint, IBrush Selection)
    {
        public static readonly Palette Light = Make("#FFFFFF", "#F9F9FD", "#F3F4FA", "#D8DAE6", "#15182C", "#6B7288", "#D9DCFF");
        public static readonly Palette Dark = Make("#1B1F36", "#20243D", "#272C48", "#363C5C", "#F3F4FA", "#969DB8", "#3D438F");

        private static Palette Make(params string[] c)
        {
            var b = Array.ConvertAll(c, x => (IBrush)Brush.Parse(x).ToImmutable());
            return new Palette(b[0], b[1], b[2], b[3], b[4], b[5], b[6]);
        }
    }
}
