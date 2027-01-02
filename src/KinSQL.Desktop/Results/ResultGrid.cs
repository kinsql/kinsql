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
using Avalonia.Threading;
using KinSQL.Core.Results;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Results;

/// <summary>Where the user is in a result, to come back to it later.</summary>
internal sealed record GridPlace(double[] Widths, bool[] SetByUser, double Top, double Left, long Row, int Column);

/// <summary>
/// Shows a result that does not fit in memory. There are no controls for the cells: only the
/// text of the visible ones exists, and it is drawn directly.
/// </summary>
public sealed class ResultGrid : Grid
{
    private readonly Cells _cells = new();
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };

    private readonly TextBox _editor = new() { IsVisible = false, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, MinHeight = 0, Padding = new(11, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = default };
    private (long Row, int Column) _editing;

    /// <summary>Longer values are not edited in a cell.</summary>
    private const int MaxEditedText = 1_000_000;

    public ResultGrid()
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        SetColumn(_vertical, 1);
        SetRow(_horizontal, 1);
        Children.AddRange([_cells, _vertical, _horizontal, _editor]);
        AutomationProperties.SetName(_editor, Texts.Current.EditCell);
        _vertical.ValueChanged += (_, e) => _cells.Top = e.NewValue;
        _horizontal.ValueChanged += (_, e) => _cells.Left = e.NewValue;
        _cells.Scrolled += () => { UpdateBars(); Seen?.Invoke(); };
        _cells.Moved += () => CloseEditor(true);
        _cells.EditAsked += BeginEdit;
        _editor.AddHandler(KeyDownEvent, OnEditorKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _editor.LostFocus += (_, _) => CloseEditor(true);
        _cells.ContextRequested += OnMenu;
        _cells.Chosen += () => Chosen?.Invoke();
    }

    /// <summary>Another cell is selected, or its value is another one.</summary>
    internal event Action? Chosen;

    /// <summary>Somebody wants to see the whole value of the selected cell.</summary>
    internal event Action? ValueAsked;

    /// <summary>Other rows are seen, or there are more.</summary>
    public event Action? Seen;

    /// <summary>The first and the last row that are seen, and how many there are.</summary>
    public (long First, long Last, long All) Range => _cells.Range;

    /// <summary>Only the rows that have this text are shown. It only looks in the ones that were read.</summary>
    public string Filter { get => _cells.Filter; set => _cells.Filter = value; }

    /// <summary>There are too many rows with the text, and only the first ones are shown.</summary>
    public bool IsFilterCut => _cells.IsFilterCut;

    public void MovePage(int by) => _cells.Top += by * Math.Max(1, Math.Floor(_cells.VisibleRows));

    internal void Apply(Settings settings)
    {
        CloseEditor(true);
        _cells.RowHeight = settings.Density switch { Density.Compact => 25, Density.Wide => 38, _ => 31 };
    }

    /// <summary>Whether the user can change the rows now.</summary>
    public bool CanEdit { get; set; } = true;

    /// <summary>The changes that are not saved. If it is null, nothing can be edited.</summary>
    public RowEdits? Edits
    {
        get => _cells.Edits;
        set
        {
            CloseEditor(false);
            _cells.Edits = value;
        }
    }

    public long SelectedRow => _cells.SelectedRow;
    public int SelectedColumn => _cells.SelectedColumn;

    /// <summary>Adds a row over the others, where the user can write.</summary>
    public void AddRow()
    {
        if (!CanEdit || Edits is not { } edits) return;
        CloseEditor(true);
        var row = edits.Add();
        var column = Enumerable.Range(0, edits.Table.Columns.Count).FirstOrDefault(edits.Table.CanEdit);
        _cells.Select(row, column);
        _cells.Focus();
    }

    /// <summary>Takes the value of the selected cell away.</summary>
    public void SetNull()
    {
        CloseEditor(false);
        var (row, column) = (_cells.SelectedRow, _cells.SelectedColumn);
        if (CanEdit && row >= 0 && Edits is { } edits && edits.CanEdit(row, column) && edits.Table.Columns[column]!.IsNullable) edits.Set(row, column, null);
    }

    public void DeleteRow()
    {
        CloseEditor(false);
        if (CanEdit && Edits is { } edits && _cells.SelectedRow >= 0) edits.Delete(_cells.SelectedRow);
    }

    /// <param name="typed">What the user wrote to start, which takes the place of the value.</param>
    /// <summary>Somebody tried to write in a cell, and nothing here can be changed.</summary>
    public event Action? EditRefused;

    private void BeginEdit(string? typed)
    {
        var (row, column) = (_cells.SelectedRow, _cells.SelectedColumn);
        if (Edits == null) EditRefused?.Invoke();
        if (!CanEdit || Edits is not { } edits || row < 0 || !edits.CanEdit(row, column) || _cells.CellBounds(row, column) is not { } bounds) return;
        var text = _cells.CurrentText(row, column) ?? "";
        if (text.Length > MaxEditedText) return;
        _editing = (row, column);
        _editor.Text = typed ?? text;
        _editor.Margin = new(bounds.X, bounds.Y, 0, 0);
        _editor.Width = Math.Max(bounds.Width, 120);
        _editor.Height = text.Contains('\n') ? Math.Min(180, Math.Max(24, Bounds.Height - bounds.Y - 20)) : bounds.Height;
        _editor.IsVisible = true;
        _editor.Focus();
        if (typed == null) _editor.SelectAll();
        else _editor.CaretIndex = typed.Length;
    }

    /// <returns>Whether the editor was open.</returns>
    public bool CloseEditor(bool keep)
    {
        if (!_editor.IsVisible) return false;
        var hadFocus = _editor.IsKeyboardFocusWithin;
        // Hiding it takes its focus away, and that comes back here.
        _editor.IsVisible = false;
        var text = _editor.Text ?? "";
        // An empty box that was NULL stays NULL.
        if (keep && Edits is { } edits && (text.Length > 0 || _cells.CurrentText(_editing.Row, _editing.Column) != null)) edits.Set(_editing.Row, _editing.Column, text);
        if (hadFocus) _cells.Focus();
        return true;
    }

    private void OnEditorKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: CloseEditor(false); break;
            case Key.Enter when !e.KeyModifiers.HasFlag(KeyModifiers.Shift): CloseEditor(true); break;
            case Key.Tab:
                CloseEditor(true);
                var next = _cells.SelectedColumn + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                if (next >= 0 && next < (Store?.Columns.Count ?? 0))
                {
                    _cells.Select(_cells.SelectedRow, next);
                    BeginEdit(null);
                }
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>What else can be done with the selected cell.</summary>
    internal Func<IReadOnlyList<MenuItem>>? MoreActions { get; set; }

    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        var t = Texts.Current;
        if (_cells.SelectedRow < 0) return;
        var menu = new ContextMenu();
        var (row, column) = (_cells.SelectedRow, _cells.SelectedColumn);
        Add(t.Copy, IconKind.Copy, true, () => _ = _cells.CopyAsync());
        if (ValueAsked is { } see) Add(t.SeeWholeValue, IconKind.Eye, true, see);
        if (_cells.HeaderPressed is { } sort && Store is { } store) Add(t.SortBy(store.Columns[column].Name), IconKind.ArrowDownWideNarrow, true, () => sort(column));
        if (MoreActions?.Invoke() is { Count: > 0 } more)
        {
            menu.Items.Add(new Separator());
            foreach (var item in more) menu.Items.Add(item);
        }
        if (Edits is { } edits)
        {
            menu.Items.Add(new Separator());
            var canEdit = edits.CanEdit(row, column);
            Add(t.EditCell, IconKind.Pencil, canEdit, () => BeginEdit(null));
            Add(t.SetNull, IconKind.Minus, canEdit && edits.Table.Columns[column]!.IsNullable, () => edits.Set(row, column, null));
            Add(t.AddRow, IconKind.Plus, true, AddRow);
            menu.Items.Add(new Separator());
            var isDeleted = edits.State(row) == RowState.Deleted;
            Add(isDeleted ? t.KeepRow : t.DeleteRow, isDeleted ? IconKind.Undo2 : IconKind.Trash2, true, DeleteRow, !isDeleted);
        }
        menu.Open(_cells);
        e.Handled = true;

        void Add(string text, IconKind icon, bool isEnabled, Action run, bool isDanger = false) => menu.Items.Add(Ui.Item(text, icon, run, isEnabled, isDanger: isDanger));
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
        _vertical.IsVisible = _cells.MaxTop > 0;
        _horizontal.IsVisible = _cells.MaxLeft > 0;
        _horizontal.Maximum = _cells.MaxLeft;
        _horizontal.ViewportSize = _cells.Bounds.Width;
        _horizontal.SmallChange = 40;
        _horizontal.LargeChange = Math.Max(40, _cells.Bounds.Width / 2);
        _horizontal.Value = _cells.Left;
    }

    internal sealed class Cells : Control
    {
        private const double HeaderHeight = 33;
        private const double CellPadding = 12;
        private const double MinColumnWidth = 48;
        // More would take what is in one column too far from the next one.
        private const double MostStretch = 2.5;
        private const double FirstMaxWidth = 360;
        private const double GripWidth = 5;
        private const int SampleRows = 60;
        private const double FontSize = 12;
        /// <summary>The room for the icon of a key.</summary>
        private const double KeyWidth = 24;
        /// <summary>The room for the sign of a cell that can be followed.</summary>
        private const double LinkWidth = 20;
        private const int MaxMatches = 1_000_000;
        // Enough to fill the widest column that fits in a screen.
        private const int MaxShownText = 600;

        private static readonly Typeface Regular = new(FontFamily.Default);
        private static readonly Typeface Mono = new(new FontFamily("avares://KinSQL/Assets/Fonts#DM Mono"));
        private static readonly Typeface Italic = new(FontFamily.Default, FontStyle.Italic);
        private static readonly Cursor Hand = new(StandardCursorType.Hand);
        private static readonly Cursor Resize = new(StandardCursorType.SizeWestEast);

        private ResultStore? _store;
        private double[] _widths = [];
        // The same, or more if there is room left.
        private double[] _shown = [];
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
        private Palette? _palette;

        public Cells()
        {
            Focusable = true;
            ClipToBounds = true;
            ActualThemeVariantChanged += (_, _) => { _palette = null; _texts.Clear(); InvalidateVisual(); };
        }

        public event Action? Scrolled;
        /// <summary>The cells are in another place of the screen.</summary>
        public event Action? Moved;
        public event Action<string?>? EditAsked;
        public event Action? Chosen;

        private RowEdits? _edits;
        private double _rowHeight = 31;

        public double RowHeight
        {
            get => _rowHeight;
            set
            {
                // The texts can be shown in another way too.
                _rowHeight = value;
                _texts.Clear();
                Refresh();
            }
        }

        // Where each row is. The new ones are over the others, and with a filter only some are shown.

        private string _filter = "";
        private List<long>? _matches;
        private long _looked;
        private CancellationTokenSource? _looking;

        public bool IsFilterCut => _matches is { Count: >= MaxMatches };

        public string Filter
        {
            get => _filter;
            set
            {
                if (_filter == value) return;
                _filter = value;
                LookAgain();
                _top = 0;
                Refresh();
            }
        }

        private void LookAgain()
        {
            _looking?.Cancel();
            _looking = null;
            _looked = 0;
            _matches = _filter.Length > 0 ? [] : null;
        }

        /// <summary>Looks for the text in the rows that it has not seen yet, without making the window wait.</summary>
        private async void Look()
        {
            if (_matches is not { } matches || _looking != null || _store is not { } store || _looked >= store.RowCount || IsFilterCut) return;
            var stop = _looking = new CancellationTokenSource();
            var text = _filter;
            try
            {
                while (_looked < store.RowCount && matches.Count < MaxMatches)
                {
                    var from = _looked;
                    var (found, next) = await Task.Run(() => Find(store, text, from, stop.Token));
                    if (stop.IsCancellationRequested) return;
                    matches.AddRange(found);
                    _looked = next;
                    ShowMore();
                }
            }
            catch (Exception)
            {
                // The result was closed while it was being read.
            }
            finally
            {
                if (_looking == stop) _looking = null;
            }
        }

        private static (List<long> Found, long Next) Find(ResultStore store, string text, long from, CancellationToken stop)
        {
            var found = new List<long>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var row = from;
            for (; store.TryRead(row, out var view) && !stop.IsCancellationRequested; row++)
            {
                var cells = view.Cells();
                for (var c = 0; c < store.Columns.Count; c++)
                {
                    cells.Next();
                    if (cells.IsNull || !cells.Text(MaxFilteredText).Contains(text, StringComparison.CurrentCultureIgnoreCase)) continue;
                    found.Add(row);
                    break;
                }
                if (clock.ElapsedMilliseconds > 100) return (found, row + 1);
            }
            return (found, row);
        }

        private const int MaxFilteredText = 100_000;

        private long RowAt(long at)
        {
            var added = _edits?.Added ?? 0;
            return at < added ? _store!.RowCount + at : _matches is { } matches ? matches[(int)(at - added)] : at - added;
        }

        /// <returns>-1 if it is not shown.</returns>
        private long PlaceOf(long row)
        {
            if (row < 0 || _store is not { } store) return -1;
            if (row >= store.RowCount) return row - store.RowCount;
            var added = _edits?.Added ?? 0;
            if (_matches is not { } matches) return row + added;
            var at = matches.BinarySearch(row);
            return at < 0 ? -1 : at + added;
        }

        public (long First, long Last, long All) Range =>
            _rows == 0 ? (0, 0, 0) : ((long)_top + 1, Math.Min(_rows, (long)Math.Floor(_top + Math.Max(1, VisibleRows))), _rows);

        public RowEdits? Edits
        {
            get => _edits;
            set
            {
                if (_edits != null) _edits.Changed -= OnEdited;
                _edits = value;
                if (_edits != null)
                {
                    _edits.Changed += OnEdited;
                    MakeRoom();
                }
                OnEdited();
            }
        }

        public long SelectedRow => _selectedRow;
        public int SelectedColumn => _selectedColumn;

        private void OnEdited()
        {
            _texts.Clear();
            Refresh();
            var count = (_store?.RowCount ?? 0) + (_edits?.Added ?? 0);
            if (_selectedRow >= count) _selectedRow = count - 1;
            Chosen?.Invoke();
        }

        /// <summary>Where a cell is, if it can be seen.</summary>
        public Rect? CellBounds(long row, int column)
        {
            var x = GutterWidth - _left + _shown.Take(column).Sum();
            var at = PlaceOf(row);
            var y = HeaderHeight + (at - _top) * RowHeight;
            return at < 0 || y < HeaderHeight - 1 || y > Bounds.Height - RowHeight / 2 || x > Bounds.Width ? null : new Rect(Math.Max(x, GutterWidth), y, _shown[column], RowHeight);
        }

        /// <summary>The value of a cell with its changes. Null is NULL, or the default of a new row.</summary>
        public string? CurrentText(long row, int column)
        {
            if (_edits != null && _edits.TryGet(row, column, out var value)) return value;
            if (_store is not { } store || !store.TryRead(row, out var view)) return null;
            var cells = view.Cells();
            for (var c = 0; c <= column; c++) cells.Next();
            return cells.IsNull ? null : cells.Text();
        }

        public async Task CopyAsync()
        {
            if (SelectedText() is not { } text || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(text); }
            catch (Exception) { /* Another program has the clipboard open. */ }
        }

        public ResultStore? Store
        {
            get => _store;
            set
            {
                _store = value;
                _texts.Clear();
                _widths = value == null ? [] : [.. value.Columns.Select(c => WidthOf(c.Name, Mono))];
                _setByUser = new bool[_widths.Length];
                _shown = [.. _widths];
                _sized = false;
                Order = null;
                MakeRoom();
                LookAgain();
                _rows = 0;
                _top = _left = 0;
                _selectedRow = -1;
                _selectedColumn = 0;
                Refresh();
                Chosen?.Invoke();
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
                Chosen?.Invoke();
            }
        }

        public double VisibleRows => Math.Max(0, (Bounds.Height - HeaderHeight) / RowHeight);
        public double MaxTop => Math.Max(0, _rows - Math.Floor(VisibleRows));
        public double MaxLeft => Math.Max(0, GutterWidth + _shown.Sum() - Bounds.Width);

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

        private double GutterWidth => Math.Max(3, _rows.ToString(CultureInfo.InvariantCulture).Length) * 7.3 + 2 * CellPadding + 2;

        public void Refresh()
        {
            Look();
            ShowMore();
        }

        private void ShowMore()
        {
            _rows = (_matches?.Count ?? _store?.RowCount ?? 0) + (_edits?.Added ?? 0);
            if (!_sized && _store is { RowCount: > 0 }) SizeColumns();
            Stretch();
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
            Moved?.Invoke();
            InvalidateVisual();
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            Refresh();
        }

        /// <summary>Shares the room that is left among the columns, the wide ones more.</summary>
        private void Stretch()
        {
            var (total, room) = (_widths.Sum(), Bounds.Width - GutterWidth);
            double[] shown = total <= 0 || total >= room || _setByUser.Contains(true) ? [.. _widths] : [.. _widths.Select(width => Math.Floor(width * Math.Min(MostStretch, room / total)))];
            if (shown.AsSpan().SequenceEqual(_shown)) return;
            _shown = shown;
            _texts.Clear();
        }

        /// <summary>Makes the columns as wide as what the first rows need.</summary>
        private void SizeColumns()
        {
            var count = (int)Math.Min(_store!.RowCount, SampleRows);
            for (var r = 0; r < count; r++)
            {
                if (!_store.TryRead(r, out var row)) break;
                var cells = row.Cells();
                for (var c = 0; c < _widths.Length; c++)
                {
                    cells.Next();
                    if (cells.IsNull || _setByUser[c] || _widths[c] >= FirstMaxWidth) continue;
                    _widths[c] = Math.Min(FirstMaxWidth, Math.Max(_widths[c], WidthOf(Shown(c, cells, 80), FaceOf(c)) + RoomOf(c)));
                }
            }
            // With less, the later rows may need more.
            _sized = count == SampleRows;
        }

        private static double WidthOf(string text, Typeface typeface) =>
            Math.Clamp(Math.Ceiling(Layout(text, typeface, Brushes.Black).Width) + 2 * CellPadding + 4, MinColumnWidth, FirstMaxWidth);

        private static FormattedText Layout(string text, Typeface typeface, IBrush brush) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, brush);

        private string Shown(int column, in CellReader cell, int maxLength)
        {
            var text = OneLine(cell.Text(maxLength));
            return _store!.Columns[column].IsNumber ? Numbers.Show(text, Settings.Current.Numbers) : text;
        }

        /// <summary>Numbers and dates are read better if all their digits are as wide.</summary>
        private Typeface FaceOf(int column) => _store!.Columns[column] is { IsNumber: true } or { IsDate: true } ? Mono : Regular;

        public static string OneLine(string text)
        {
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
            _palette ??= Palette.Of(this);
            context.FillRectangle(_palette.Background, new Rect(Bounds.Size));
            if (_store is not { } store) return;

            var gutter = GutterWidth;
            var (firstColumn, firstX) = (0, gutter - _left);
            while (firstColumn < _shown.Length && firstX + _shown[firstColumn] <= gutter) firstX += _shown[firstColumn++];
            var firstRow = (long)_top;

            using (context.PushClip(new Rect(0, HeaderHeight, Bounds.Width, Math.Max(0, Bounds.Height - HeaderHeight))))
            {
                var y = HeaderHeight - (_top - firstRow) * RowHeight;
                for (var at = firstRow; at < _rows && y < Bounds.Height; at++, y += RowHeight)
                {
                    var r = RowAt(at);
                    RowView row = default;
                    if (r < store.RowCount && !store.TryRead(r, out row)) break;
                    DrawRow(context, at, r, row, y, gutter, firstColumn, firstX);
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

        private void DrawRow(DrawingContext context, long at, long r, RowView row, double y, double gutter, int firstColumn, double firstX)
        {
            var state = _edits?.State(r) ?? RowState.Same;
            var isStored = r < _store!.RowCount;
            var end = Math.Min(Bounds.Width, firstX + _shown.Skip(firstColumn).Sum());
            var back = state == RowState.Added ? _palette!.Added : state == RowState.Deleted ? _palette!.Deleted : r == _selectedRow ? _palette!.Selection : at % 2 == 1 ? _palette!.Stripe : null;
            if (back != null) context.FillRectangle(back, new Rect(0, y, Bounds.Width, RowHeight));
            context.FillRectangle(_palette!.SoftLine, new Rect(0, y + RowHeight - 1, Bounds.Width, 1));
            using (context.PushClip(new Rect(gutter, y, Math.Max(0, Bounds.Width - gutter), RowHeight)))
            {
                var cells = row.Cells();
                for (var c = 0; c < firstColumn && isStored; c++) cells.Next();
                var x = firstX;
                for (var c = firstColumn; c < _shown.Length && x < Bounds.Width; x += _shown[c++])
                {
                    if (isStored) cells.Next();
                    string? changed = null;
                    var isChanged = _edits != null && _edits.TryGet(r, c, out changed);
                    if (isChanged && isStored) context.FillRectangle(_palette.Changed, new Rect(x, y, _shown[c] - 1, RowHeight - 1));
                    var text = isChanged || !isStored ? NewText(r, c, isChanged, changed) : Text(r, c, cells);
                    var isNumber = _store.Columns[c].IsNumber && (isChanged ? changed != null : isStored && !cells.IsNull);
                    var from = isNumber ? x + _shown[c] - CellPadding - RoomOf(c) - text.Width : x + CellPadding;
                    context.DrawText(text, new Point(from, y + (RowHeight - text.Height) / 2));
                    if (isStored && !isChanged && !cells.IsNull && LinkOf(c) != null)
                        Icon.Draw(context, IconKind.ExternalLink, LinkBounds(x + _shown[c], y), _overLink == (r, c) || r == _selectedRow && c == _selectedColumn ? _palette.Accent : _palette.Faint, size: 11);
                    context.FillRectangle(_palette.SoftLine, new Rect(x + _shown[c] - 1, y, 1, RowHeight));
                    if (r == _selectedRow && c == _selectedColumn)
                        context.DrawRectangle(null, new Pen(isChanged && isStored ? _palette.Warning : _palette.Accent), new Rect(x + 0.5, y + 0.5, _shown[c] - 2, RowHeight - 2));
                }
            }
            if (state == RowState.Deleted) context.FillRectangle(_palette.Danger, new Rect(gutter + CellPadding, y + RowHeight / 2, Math.Max(0, end - gutter - 2 * CellPadding), 1));
            // What was done to the row takes the place of its number.
            var mark = state switch { RowState.Added => IconKind.Plus, RowState.Deleted => IconKind.Minus, RowState.Changed => IconKind.Pencil, _ => IconKind.None };
            if (mark != IconKind.None)
            {
                Icon.Draw(context, mark, new Rect(0, y, gutter, RowHeight), state == RowState.Added ? _palette.Positive : state == RowState.Deleted ? _palette.Danger : _palette.Warning, size: 13);
                return;
            }
            var number = Text(r, -1, default);
            context.DrawText(number, new Point((gutter - number.Width) / 2, y + (RowHeight - number.Height) / 2));
        }

        /// <summary>A value that is not saved yet, or the default one of a new row.</summary>
        private FormattedText NewText(long row, int column, bool isSet, string? value)
        {
            var key = (row, column);
            if (!_texts.TryGetValue(key, out var text))
            {
                text = value != null ? Layout(OneLine(value.Length > MaxShownText ? value[..MaxShownText] + "…" : value), FaceOf(column), _palette!.Text)
                    : isSet ? Layout(Settings.Current.NullText, Italic, _palette!.Faint) : Layout(DefaultOf(column), Regular, _palette!.Faint);
                if (_store!.Columns[column].IsNumber && value != null) FitNumber(column, text);
                Cut(text, column);
            }
            _nextTexts[key] = text;
            return text;
        }

        /// <summary>What the server writes if nothing is given.</summary>
        public string DefaultOf(int column) => _edits?.Table.Columns[column] switch
        {
            { IsAuto: true } => Texts.Current.Automatic,
            { Default: { Length: > 0 } value } => OneLine(value.Length > 80 ? value[..80] : value),
            { IsNullable: true } => Settings.Current.NullText,
            // It has to be written, or the server refuses the row.
            { IsGenerated: false } => Texts.Current.Required,
            _ => Texts.Current.DefaultValue,
        };

        private void Cut(FormattedText text, int column)
        {
            text.MaxTextWidth = Math.Max(1, _shown[column] - 2 * CellPadding - RoomOf(column));
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
        }

        private FormattedText Text(long row, int column, in CellReader cell)
        {
            var key = (row, column);
            if (!_texts.TryGetValue(key, out var text))
            {
                if (column < 0) text = Layout((row + 1).ToString(CultureInfo.InvariantCulture), Mono, _palette!.Faint);
                else
                {
                    text = cell.IsNull ? Layout(Settings.Current.NullText, Italic, _palette!.Faint) : Layout(Shown(column, cell, MaxShownText), FaceOf(column), _palette!.Text);
                    if (_store!.Columns[column].IsNumber && !cell.IsNull) FitNumber(column, text);
                    Cut(text, column);
                }
            }
            _nextTexts[key] = text;
            return text;
        }

        /// <summary>Part of a number would look like another number, so its column grows until it fits.</summary>
        private void FitNumber(int column, FormattedText text)
        {
            var needed = Math.Ceiling(text.Width) + 2 * CellPadding + 1 + RoomOf(column);
            if (needed <= _widths[column] || _setByUser[column]) return;
            _widths[column] = needed;
            _grew = true;
        }

        private void DrawHeader(DrawingContext context, ResultStore store, double gutter, int firstColumn, double firstX)
        {
            context.FillRectangle(_palette!.Header, new Rect(0, 0, Bounds.Width, HeaderHeight));
            var corner = Layout("#", Mono, _palette.Header2);
            context.DrawText(corner, new Point((gutter - corner.Width) / 2, (HeaderHeight - corner.Height) / 2));
            using (context.PushClip(new Rect(gutter, 0, Math.Max(0, Bounds.Width - gutter), HeaderHeight)))
            {
                var x = firstX;
                for (var c = firstColumn; c < _shown.Length && x < Bounds.Width; x += _shown[c++])
                {
                    var key = (-1L, c);
                    if (!_texts.TryGetValue(key, out var text))
                    {
                        text = Layout(store.Columns[c].Name, Mono, _palette.Header2);
                        text.MaxTextWidth = Math.Max(1, _shown[c] - 2 * CellPadding - (MarkOf(c) != IconKind.None ? KeyWidth : 0) - (Order?.Column == c ? KeyWidth : 0));
                        text.MaxLineCount = 1;
                        text.Trimming = TextTrimming.CharacterEllipsis;
                    }
                    _nextTexts[key] = text;
                    var start = x + CellPadding;
                    var isSorted = Order?.Column == c;
                    if (MarkOf(c) is not IconKind.None and var mark)
                    {
                        Icon.Draw(context, mark, new Rect(start, 0, 13, HeaderHeight), _palette.Accent, size: 13);
                        start += KeyWidth;
                    }
                    // A key also goes over its numbers.
                    if (store.Columns[c].IsNumber) start = Math.Max(start, x + _shown[c] - CellPadding - text.Width - (isSorted ? KeyWidth - 6 : 0));
                    if (isSorted) Icon.Draw(context, Order!.Value.IsDescending ? IconKind.ArrowDown : IconKind.ArrowUp, new Rect(start + text.Width + 7, 0, 12, HeaderHeight), _palette.Accent, size: 12);
                    context.DrawText(text, new Point(start, (HeaderHeight - text.Height) / 2));
                    context.FillRectangle(_palette.Line, new Rect(x + _shown[c] - 1, 0, 1, HeaderHeight));
                }
            }
            context.FillRectangle(_palette.Line, new Rect(0, HeaderHeight - 1, Bounds.Width, 1));
            context.FillRectangle(_palette.Line, new Rect(gutter - 1, 0, 1, Bounds.Height));
        }

        private bool IsKey(int column) => _edits?.Table.Key.Contains(column) == true;

        private IconKind MarkOf(int column) => _marks != null && _marks.TryGetValue(_store!.Columns[column].Name, out var mark) ? mark : IsKey(column) ? IconKind.Key : IconKind.None;

        private IReadOnlyDictionary<string, IconKind>? _marks;

        /// <summary>The icons that go before the names of some columns.</summary>
        public IReadOnlyDictionary<string, IconKind>? Marks
        {
            get => _marks;
            set
            {
                _marks = value;
                MakeRoom();
                _texts.Clear();
                Refresh();
            }
        }

        // The cells that can be followed

        private IReadOnlyDictionary<string, string>? _links;
        private (long Row, int Column)? _overLink, _pressedLink;

        /// <summary>The columns of a foreign key, and what is said of following it.</summary>
        public IReadOnlyDictionary<string, string>? Links
        {
            get => _links;
            set
            {
                _links = value;
                // They need more room than before.
                if (value is { Count: > 0 }) _sized = false;
                _texts.Clear();
                Refresh();
            }
        }

        /// <summary>The sign of a cell was pressed. The cell is already the selected one.</summary>
        public Action<int>? LinkPressed { get; set; }

        internal string? LinkOf(int column) => _links?.GetValueOrDefault(_store!.Columns[column].Name);

        private double RoomOf(int column) => LinkOf(column) != null ? LinkWidth : 0;

        private Rect LinkBounds(double end, double y) => new(end - LinkWidth - 6, y, LinkWidth, RowHeight);

        /// <summary>NULL refers to nothing, and a value that is not saved is not in the key yet.</summary>
        internal bool CanFollow(long row, int column)
        {
            if (row < 0 || _store is not { } store || row >= store.RowCount || LinkOf(column) == null || _edits?.TryGet(row, column, out _) == true || !store.TryRead(row, out var view)) return false;
            return !view.Cell(column).IsNull;
        }

        /// <summary>The cell whose sign is under the pointer.</summary>
        private (long Row, int Column)? LinkAt(Point point)
        {
            if (_links is not { Count: > 0 } || point.Y < HeaderHeight || ColumnAt(point.X, out var end) is not (>= 0 and var column) || LinkOf(column) == null || !LinkBounds(end, point.Y).Contains(point)) return null;
            var place = (long)(_top + (point.Y - HeaderHeight) / RowHeight);
            return place < _rows && RowAt(place) is var row && CanFollow(row, column) ? (row, column) : null;
        }

        private void OverLink((long Row, int Column)? cell)
        {
            if (_overLink == cell) return;
            _overLink = cell;
            ToolTip.SetTip(this, cell is { } over ? LinkOf(over.Column) : null);
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            OverLink(null);
        }

        /// <summary>Makes the names fit with their icons.</summary>
        private void MakeRoom()
        {
            for (var c = 0; c < _widths.Length; c++)
            {
                var extra = (MarkOf(c) != IconKind.None ? KeyWidth : 0) + (Order?.Column == c ? KeyWidth : 0);
                if (extra > 0 && !_setByUser[c]) _widths[c] = Math.Max(_widths[c], WidthOf(_store!.Columns[c].Name, Mono) + extra);
            }
        }

        /// <summary>The rows are sorted by this column.</summary>
        public (int Column, bool IsDescending)? Order
        {
            get;
            set
            {
                field = value;
                MakeRoom();
                _texts.Clear();
                Refresh();
            }
        }

        /// <summary>If it is not null, the names of the columns can be pressed.</summary>
        public Action<int>? HeaderPressed { get; set; }

        private int ColumnAt(double x, out double end)
        {
            end = GutterWidth - _left;
            if (x < GutterWidth) return -1;
            for (var c = 0; c < _widths.Length; c++)
            {
                end += _shown[c];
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
                _resizeFrom = _shown[grip] - point.X;
                e.Pointer.Capture(this);
                return;
            }
            if (point.Y < HeaderHeight && ColumnAt(point.X, out _) is >= 0 and var header && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                HeaderPressed?.Invoke(header);
                return;
            }
            var place = (long)(_top + (point.Y - HeaderHeight) / RowHeight);
            if (point.Y < HeaderHeight || place >= _rows || ColumnAt(point.X, out _) is not (>= 0 and var column)) return;
            Select(RowAt(place), column);
            _pressedLink = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? LinkAt(point) : null;
            if (_pressedLink != null) return;
            if (e.ClickCount == 2 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                e.Handled = true;
                EditAsked?.Invoke(null);
            }
        }

        protected override void OnTextInput(TextInputEventArgs e)
        {
            base.OnTextInput(e);
            if (e.Handled || _edits == null || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            e.Handled = true;
            EditAsked?.Invoke(e.Text);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var point = e.GetPosition(this);
            if (_resizing < 0)
            {
                OverLink(LinkAt(point));
                Cursor = GripAt(point) >= 0 ? Resize : _overLink != null ? Hand : HeaderPressed != null && point.Y < HeaderHeight && ColumnAt(point.X, out _) >= 0 ? Hand : null;
                return;
            }
            // From here on the user decides, so nothing moves by itself.
            if (!_setByUser.Contains(true)) _widths = [.. _shown];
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
            var pressed = _pressedLink;
            _pressedLink = null;
            if (pressed is { } cell && LinkAt(e.GetPosition(this)) == cell) LinkPressed?.Invoke(cell.Column);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            var sideways = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : e.Delta.X;
            var down = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0 : e.Delta.Y;
            ScrollTo(_top - down * 3, _left - sideways * 60);
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_rows == 0 || e.Handled) return;
            var control = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
            var page = Math.Max(1, (long)VisibleRows - 1);
            var (row, column) = (Math.Max(0, PlaceOf(_selectedRow)), _selectedColumn);
            switch (e.Key)
            {
                case Key.C when control:
                    e.Handled = true;
                    _ = CopyAsync();
                    return;
                case Key.F2 or Key.Enter when _selectedRow >= 0 && e.KeyModifiers == KeyModifiers.None:
                    e.Handled = true;
                    EditAsked?.Invoke(null);
                    return;
                case Key.Delete when _edits != null && _selectedRow >= 0:
                    e.Handled = true;
                    _edits.Delete(_selectedRow);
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
            Select(RowAt(Math.Clamp(row, 0, _rows - 1)), Math.Clamp(column, 0, _widths.Length - 1));
        }

        internal double WidthOf(int column) => _shown[column];

        protected override AutomationPeer OnCreateAutomationPeer() => new CellsPeer(this);

        /// <summary>What a screen reader says of the selected cell.</summary>
        internal string Describe()
        {
            if (SelectedText(MaxShownText) is not { } value) return "";
            var cell = Texts.Current.Cell(_selectedRow + 1, _store!.Columns[_selectedColumn].Name, value);
            return CanFollow(_selectedRow, _selectedColumn) ? $"{cell}. {LinkOf(_selectedColumn)}" : cell;
        }

        /// <summary>The whole value of the selected cell. NULL gives an empty text.</summary>
        public string? SelectedText(int maxLength = int.MaxValue)
        {
            if (_selectedRow < 0 || _store is not { } store) return null;
            if (_edits != null && (_edits.TryGet(_selectedRow, _selectedColumn, out var changed) || _selectedRow >= store.RowCount)) return changed ?? "";
            if (!store.TryRead(_selectedRow, out var row)) return null;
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
            var at = Math.Max(0, PlaceOf(row));
            var top = at < _top ? at : at >= _top + full ? at - full + 1 : _top;
            var start = _shown.Take(column).Sum();
            var room = Bounds.Width - GutterWidth;
            var left = start < _left ? start : start + _shown[column] > _left + room ? Math.Min(start, start + _shown[column] - room) : _left;
            ScrollTo(top, left);
            InvalidateVisual();
            Chosen?.Invoke();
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

    /// <summary>The colors of the theme that are used.</summary>
    private sealed record Palette(IBrush Background, IBrush Stripe, IBrush Header, IBrush Header2, IBrush Line, IBrush SoftLine, IBrush Text, IBrush Faint, IBrush Accent, IBrush Selection,
        IBrush Changed, IBrush Warning, IBrush Added, IBrush Positive, IBrush Deleted, IBrush Danger)
    {
        public static Palette Of(Control control)
        {
            return new(Find("Surface"), Find("SurfaceSubtle"), Find("SurfaceApp"), Find("Ink2"), Find("Line"), Find("LineSoft"), Find("Ink"), Find("InkMuted"), Find("AccentInk"), Find("AccentSoft"),
                Find("WarningSoft"), Find("WarningInk"), Find("PositiveSoft"), Find("PositiveInk"), Find("DangerSoft"), Find("DangerInk"));

            IBrush Find(string token) => control.TryFindResource(token, control.ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;
        }
    }
}
