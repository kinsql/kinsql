using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KinSQL.Core.Results;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Results;

/// <summary>
/// The selected cell whole, or all the columns of its row. It only reads what the result has: nothing is asked to the server.
/// The value is read in the background, and the interface only has the part that is seen.
/// </summary>
internal sealed class ValuePanel : Grid
{
    private static readonly Texts T = Texts.Current;

    /// <summary>More would need several times the memory of the value, twice: here and in the program where it is pasted.</summary>
    internal const int MostCopied = 100_000_000;
    // Less is not noticed, and showing it would only blink.
    private const int UntilItSaysLoading = 150;
    /// <summary>The start of each value of a record.</summary>
    private const int MostOfField = 400;

    /// <summary>What has to be shown. Two that are equal look the same.</summary>
    /// <param name="Column">It is -1 for the whole record.</param>
    /// <param name="Edited">The value that is not saved.</param>
    private sealed record Wanted(ResultStore Store, long Row, int Column, bool IsEdited, string? Edited, bool IsNew);

    /// <summary>What was read of it.</summary>
    private sealed record Read(Wanted Asked)
    {
        public RowView Row { get; init; }
        public CellValue Value { get; init; }
        public ValueKind Kind { get; init; }
        /// <summary>A new row that has nothing here, so the server writes its default value.</summary>
        public bool IsUnset { get; init; }
        public JsonProblem? NotJson { get; init; }
        public long Characters { get; init; }
        public ValueParts? Original { get; init; }
        public ValueParts? Indented { get; init; }
        public string Problem { get; init; } = "";
    }

    private readonly ResultGrid _grid;
    private readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ValueText _text = new ValueText { Name = "ValueText" };
    private readonly ListBox _chooser;
    private readonly Border _shape, _info, _foot;
    private readonly Button _copy, _copySeen, _save, _previous, _next;
    private readonly TextBlock _name = new TextBlock { Name = "ValueName", TextTrimming = TextTrimming.CharacterEllipsis }.With("bold");
    private readonly TextBlock _details = new TextBlock { Name = "ValueDetails", TextTrimming = TextTrimming.CharacterEllipsis }.With("small ink2");
    private readonly StackPanel _badges = Ui.Row(6);
    private readonly TextBlock _help = new TextBlock { Name = "ValueHelp", TextWrapping = TextWrapping.Wrap }.With("small warn");
    private readonly TextBox _number = new TextBox { Name = "ValuePart", Width = 62, MinHeight = 24, Height = 24, Padding = new(6, 0), HorizontalContentAlignment = HorizontalAlignment.Right }.With("mono").Named(T.PartWord);
    private readonly TextBlock _count = Ui.Line("", "small mono ink2"), _range = Ui.Line("", "small mono ink2");
    private readonly TextBlock _status = new TextBlock { Name = "ValueStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false }.With("small ink2");
    private readonly StackPanel _parts;
    private ListBox? _record;

    private Read? _shown;
    private ValueParts? _seen;
    private int _part;
    private bool _wantsOriginal;
    private bool _isRecord;
    private bool _following;
    private bool _isStopped;
    private bool _isReading;
    private CancellationTokenSource? _reading;

    public ValuePanel(ResultGrid grid, Action close)
    {
        _grid = grid;
        Name = "ValuePanel";
        ClipToBounds = true;
        var chooser = Ui.Segmented(T.ValueOrRecord, [T.Value, T.RecordWord], 0, chosen => ShowRecord(chosen == 1));
        _chooser = (ListBox)chooser.Child!;
        _chooser.Name = "ValueOrRecord";
        _copy = Ui.Button(T.CopyExact, () => _ = CopyAsync(asSeen: false), IconKind.Copy, "ghost sq", "CopyValueButton");
        _copySeen = Ui.Button(T.CopyAsSeen, () => _ = CopyAsync(asSeen: true), IconKind.AlignLeft, "ghost sq", "CopySeenButton");
        _save = Ui.Button(T.SaveValue, () => _ = SaveAsync(), IconKind.Save, "ghost sq", "SaveValueButton");
        var tools = Ui.Row(0, _copy, _copySeen, _save, Ui.Button(T.CloseValue, close, IconKind.X, "ghost sq", "CloseValueButton"));
        var bar = new DockPanel { Children = { chooser.Docked(Dock.Left), tools } };
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        chooser.VerticalAlignment = tools.VerticalAlignment = VerticalAlignment.Center;

        _shape = Ui.Segmented(T.JsonShape, [T.Indented, T.AsReceived], 0, chosen =>
        {
            _wantsOriginal = chosen == 1;
            ShowParts();
        });
        ((ListBox)_shape.Child!).Name = "JsonShape";
        _shape.VerticalAlignment = _badges.VerticalAlignment = _name.VerticalAlignment = VerticalAlignment.Center;
        _shape.Margin = new(8, 0, 0, 0);
        _badges.Margin = new(8, 0, 0, 0);
        // What is at the right is always whole. A long name is the one that is cut, and it is also in its tip.
        var title = new DockPanel { MinHeight = 22, Children = { _shape.Docked(Dock.Right), new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { _badges.Docked(Dock.Right), _name } } } };
        _info = new Border { Padding = new(12, 7), BorderThickness = new(0, 0, 0, 1), Child = Ui.Column(3, title, _details, _help) }.Paint(Border.BorderBrushProperty, "LineSoft");

        _previous = Ui.Button(T.PreviousPart, () => GoTo(_part - 1), IconKind.ChevronLeft, "ghost small", "PreviousPartButton");
        _next = Ui.Button(T.NextPart, () => GoTo(_part + 1), IconKind.ChevronRight, "ghost small", "NextPartButton");
        _parts = Ui.Column(2, Ui.Row(6, Ui.Line(T.PartWord, "small ink2"), _number, _count, _previous, _next), _range);
        _foot = new Border { Padding = new(12, 5), BorderThickness = new(0, 1, 0, 0), Child = Ui.Column(3, _status, _parts) }.Paint(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _number.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Up or Key.Down)) return;
            e.Handled = true;
            if (e.Key != Key.Enter) GoTo(_part + (e.Key == Key.Up ? -1 : 1));
            else if (long.TryParse(_number.Text, out var number)) GoTo((int)Math.Clamp(number, 1, _seen?.Count ?? 1) - 1);
            else ShowNumber();
        };
        _number.LostFocus += (_, _) => ShowNumber();

        // The key Tab follows this order.
        RowDefinitions = new("Auto,Auto,*,Auto");
        Children.Add(new Border { Height = 44, Padding = new(12, 0, 4, 0), BorderThickness = new(0, 0, 0, 1), Child = bar }.Paint(Border.BorderBrushProperty, "Line"));
        Children.AddRange([_info.At(0, 1), _content.At(0, 2), _foot.At(0, 3)]);
        this.Paint(BackgroundProperty, "Surface");

        _text.CopyAsked += () => _ = CopyAsync(asSeen: false);
        _text.PartAsked += by => GoTo(_part + by, atEnd: by < 0);
        _grid.Chosen += Follow;
        ShowNothing();
        Follow();
    }

    /// <summary>It is closed, or its page is not seen. Nothing of the result is kept.</summary>
    public void Stop()
    {
        _isStopped = true;
        _grid.Chosen -= Follow;
        _reading?.Cancel();
        _shown = null;
        _seen = null;
        _text.Show(null);
    }

    public void FocusContent()
    {
        if (_isRecord && _record is { ItemCount: > 0 } record) (record.ContainerFromIndex(Math.Max(0, record.SelectedIndex)) ?? record).Focus();
        else if (_content.Content == _text) _text.TextArea.Focus();
        else if ((_chooser.ContainerFromIndex(_chooser.SelectedIndex) ?? _chooser) is { } chosen) chosen.Focus();
    }

    // Reading it

    private Wanted? Want()
    {
        var (row, column) = (_grid.SelectedRow, _grid.SelectedColumn);
        if (_isStopped || _grid.Store is not { } store || row < 0 || column >= store.Columns.Count || row >= store.RowCount + (_grid.Edits?.Added ?? 0)) return null;
        var isNew = row >= store.RowCount;
        if (_isRecord) return new(store, row, -1, false, null, isNew);
        string? edited = null;
        var isEdited = _grid.Edits is { } edits && edits.TryGet(row, column, out edited);
        return new(store, row, column, isEdited, edited, isNew);
    }

    /// <summary>
    /// Shows what is selected now. Only one is read at a time: with the next one, the one before stops, and what it gives is not shown.
    /// </summary>
    private async void Follow()
    {
        if (_isRecord && _shown is { Problem.Length: 0 } same && Want() == same.Asked)
        {
            ShowFields();
            return;
        }
        if (_isReading)
        {
            _reading?.Cancel();
            return;
        }
        _isReading = true;
        try
        {
            while (Want() is { } wanted)
            {
                if (wanted == _shown?.Asked) return;
                using var stop = _reading = new CancellationTokenSource();
                var reading = Task.Run(() => ReadIt(wanted, stop.Token));
                if (await Task.WhenAny(reading, Task.Delay(UntilItSaysLoading)) != reading) ShowNothing(T.Loading);
                var read = await reading;
                _reading = null;
                if (read != null && Want() == wanted) Show(read);
            }
            if (!_isStopped) ShowNothing();
        }
        finally
        {
            (_isReading, _reading) = (false, null);
        }
    }

    /// <returns>Null if it was told to stop.</returns>
    private static Read? ReadIt(Wanted wanted, CancellationToken stop)
    {
        try
        {
            RowView row = default;
            if (!wanted.IsNew && !wanted.Store.TryRead(wanted.Row, out row)) return new(wanted) { Problem = T.ValueNotRead };
            if (wanted.Column < 0) return new(wanted) { Row = row };
            if (wanted.IsNew && !wanted.IsEdited) return new(wanted) { IsUnset = true };
            var value = wanted.IsEdited ? CellValue.Of(wanted.Edited, !wanted.IsNew && row.Cell(wanted.Column).IsBinary) : row.Cell(wanted.Column);
            var kind = value.Recognize(wanted.Store.Columns[wanted.Column].TypeName, out var problem, stop);
            stop.ThrowIfCancellationRequested();
            return new(wanted)
            {
                Value = value,
                Kind = kind,
                NotJson = problem,
                Characters = value.IsBinary ? 0 : value.CountCharacters(),
                Original = value.IsBinary ? null : new TextParts(value.Bytes),
                Indented = kind == ValueKind.Json ? new JsonParts(value.Bytes, stop) : null,
            };
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or OutOfMemoryException)
        {
            // The result was closed while it was being read, or its file cannot be read.
            return new(wanted) { Problem = error.Message };
        }
    }

    // Showing it

    private void ShowNothing(string title = "")
    {
        (_shown, _seen) = (null, null);
        _text.Show(null);
        _info.IsVisible = _foot.IsVisible = false;
        _copy.IsEnabled = _copySeen.IsVisible = _save.IsEnabled = false;
        _copy.IsVisible = _save.IsVisible = !_isRecord;
        _content.Content = title.Length > 0 ? Ui.Empty(title) : Ui.Empty(T.NoCell, T.NoCellText);
    }

    private void Show(Read read)
    {
        _shown = read;
        Say("");
        if (read.Problem.Length > 0)
        {
            ShowNothing();
            _shown = read;
            _content.Content = Ui.Empty(T.ValueNotRead, read.Problem == T.ValueNotRead ? "" : read.Problem);
            return;
        }
        if (_isRecord)
        {
            ShowWholeRecord();
            return;
        }
        var column = read.Asked.Store.Columns[read.Asked.Column];
        var size = read.Value.Bytes.Length;
        var details = new List<string> { T.RowNumber(read.Asked.Row + 1), column.TypeName.Length > 0 ? column.TypeName : "–" };
        if (!read.IsUnset && read.Kind != ValueKind.Null)
        {
            if (!read.Value.IsBinary) details.Add(T.Characters(read.Characters));
            details.Add(size < 10_000 ? T.ByteCount(size) : T.Measure(size));
        }
        _name.Text = column.Name;
        _details.Text = string.Join("  ·  ", details);
        ToolTip.SetTip(_name, column.Name);
        ToolTip.SetTip(_details, read.Value.Bytes.IsEmpty ? _details.Text : $"{_details.Text}  ·  {T.ByteCount(size)}");
        _badges.Children.Clear();
        if (KindOf(read, column) is { Length: > 0 } kind) _badges.Children.Add(Ui.Badge(kind, read.Kind is ValueKind.Json ? "info" : ""));
        if (read.NotJson != null) _badges.Children.Add(Ui.Badge(T.NotJson, "warn", IconKind.TriangleAlert));
        if (read.Asked.IsEdited) _badges.Children.Add(Ui.Badge(T.NotSavedYet, "warn", IconKind.Pencil));
        _badges.IsVisible = _badges.Children.Count > 0;
        _help.Text = string.Join("\n", new[] { read.Asked.IsEdited ? T.NotSavedHelp : "", read.NotJson is { } wrong ? T.NotJsonText(wrong.Line, wrong.Byte) : "" }.Where(line => line.Length > 0));
        _help.IsVisible = _help.Text.Length > 0;
        _shape.IsVisible = read.Kind == ValueKind.Json;
        _info.IsVisible = true;
        _copy.IsVisible = _save.IsVisible = true;
        _copy.IsEnabled = _save.IsEnabled = !read.IsUnset && read.Kind != ValueKind.Null;
        ShowParts();
    }

    private string KindOf(Read read, ResultColumn column) => read.IsUnset ? "" : read.Kind switch
    {
        ValueKind.Null => "NULL",
        ValueKind.Empty => T.EmptyText,
        ValueKind.Spaces => T.OnlySpaces,
        ValueKind.Json => "JSON",
        ValueKind.Binary => read.Value.Bytes.IsEmpty ? T.EmptyBinary : T.Binary,
        // The type already says it.
        _ => column.IsNumber || column.IsDate ? "" : read.Original!.Count > 1 ? T.LongText : T.PlainText,
    };

    private void ShowParts()
    {
        if (_shown is not { } read || _isRecord) return;
        _seen = read.Kind switch
        {
            ValueKind.Null or ValueKind.Empty => null,
            ValueKind.Json when !_wantsOriginal => read.Indented,
            ValueKind.Binary => read.Value.Bytes.IsEmpty ? null : new HexParts(read.Value.Bytes, BytesInLine),
            _ => read.Original,
        };
        if (read.IsUnset) _seen = null;
        _copySeen.IsVisible = _seen is JsonParts or HexParts;
        if (_seen == null)
        {
            _text.Show(null);
            _content.Content = read.IsUnset ? Ui.Empty(_grid.View.DefaultOf(read.Asked.Column), T.NoValueYet)
                : read.Kind == ValueKind.Null ? Ui.Empty("NULL", T.NullHelp)
                : read.Value.IsBinary ? Ui.Empty(T.EmptyBinary, T.EmptyBinaryHelp) : Ui.Empty(T.EmptyText, T.EmptyTextHelp);
            _parts.IsVisible = false;
            ShowFoot();
            return;
        }
        if (_content.Content != _text) _content.Content = _text;
        _text.Named(T.Cell(read.Asked.Row + 1, _name.Text ?? "", _details.Text ?? ""));
        GoTo(0);
    }

    private int _bytesInLine;

    /// <summary>Half of the usual ones if they do not fit.</summary>
    private int BytesInLine => _bytesInLine = Bounds.Width is > 0 and < 610 ? 8 : 16;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_seen is not HexParts || _bytesInLine == BytesInLine) return;
        // The same bytes go on being seen.
        Dispatcher.UIThread.Post(() =>
        {
            if (_seen is not HexParts seen || _shown is not { } read) return;
            var first = seen.Read(_part).First;
            _seen = new HexParts(read.Value.Bytes, BytesInLine);
            var part = 0;
            while (part + 1 < _seen.Count && _seen.Read(part + 1).First <= first) part++;
            GoTo(part);
        });
    }

    private void GoTo(int part, bool atEnd = false)
    {
        if (_seen is not { } parts || part < 0 || part >= parts.Count) return;
        _part = part;
        var read = parts.Read(part);
        _text.Show(read, wraps: parts is not HexParts, showsSpaces: _shown!.Kind == ValueKind.Spaces);
        if (atEnd) _text.ScrollToEnd();
        _parts.IsVisible = parts.Count > 1;
        _count.Text = T.PartsCount(parts.Count);
        _range.Text = T.PartRange(read.First + 1, read.End, _shown.Value.Bytes.Length);
        (_previous.IsEnabled, _next.IsEnabled) = (part > 0, part < parts.Count - 1);
        ShowNumber();
        ShowFoot();
    }

    private void ShowNumber() => _number.Text = (_part + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void Say(string text, string kind = "ink2")
    {
        _status.Text = text;
        _status.IsVisible = text.Length > 0;
        foreach (var one in new[] { "ink2", "ok", "bad", "warn" }) _status.Classes.Set(one, one == kind);
        ShowFoot();
    }

    private void ShowFoot() => _foot.IsVisible = _status.IsVisible || (!_isRecord && _parts.IsVisible);

    // Taking it somewhere else

    internal async Task CopyAsync(bool asSeen)
    {
        if (_shown is not { IsUnset: false, Kind: not ValueKind.Null, Problem.Length: 0 } read || _isRecord) return;
        var (value, seen) = (read.Value, _seen);
        string? text = null;
        try
        {
            text = await Task.Run(() => asSeen && seen != null ? seen.All(MostCopied) : value.Bytes.Length * (value.IsBinary ? 2L : 1) > MostCopied ? null : value.Text());
        }
        catch (OutOfMemoryException)
        {
            // It is said below.
        }
        // What it says has to be about what is seen.
        if (_shown != read) return;
        if (text == null) Say(T.TooLongToCopy, "warn");
        else if (!await _text.CopyAsync(text)) Say(T.NotCopied, "bad");
        else if (text.Contains('\0')) Say(T.CopiedWithNul, "warn");
        else Say(T.Copied, "ok");
    }

    private async Task SaveAsync()
    {
        if (_shown is not { } read || TopLevel.GetTopLevel(this) is not { } top) return;
        var extension = read.Kind switch { ValueKind.Json => "json", ValueKind.Binary => "bin", _ => "txt" };
        var name = string.Join('_', _name.Text!.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T.SaveValue,
            SuggestedFileName = $"{(name.Length > 0 ? name : "value")}.{extension}",
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is { } path) await SaveAsync(read, path);
    }

    internal Task SaveAsync(string path) => _shown is { } read ? SaveAsync(read, path) : Task.CompletedTask;

    private async Task SaveAsync(Read read, string path)
    {
        Say(T.Saving);
        var problem = "";
        try
        {
            await Task.Run(() => ValueFile.Save(path, read.Value));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problem = error.Message;
        }
        Say(problem.Length > 0 ? problem : T.ValueSaved(path), problem.Length > 0 ? "bad" : "ok");
    }

    // The record

    private void ShowRecord(bool isRecord)
    {
        if (_isRecord == isRecord) return;
        _isRecord = isRecord;
        ShowNothing(T.Loading);
        Follow();
    }

    private void ShowWholeRecord()
    {
        _seen = null;
        _text.Show(null);
        _info.IsVisible = true;
        _name.Text = T.RowNumber(_shown!.Asked.Row + 1);
        ToolTip.SetTip(_name, null);
        ToolTip.SetTip(_details, null);
        _details.Text = T.ColumnCount(_shown.Asked.Store.Columns.Count);
        _badges.IsVisible = _help.IsVisible = _shape.IsVisible = _parts.IsVisible = _copySeen.IsVisible = false;
        _copy.IsVisible = _save.IsVisible = false;
        ShowFoot();
        var columns = _shown.Asked.Store.Columns;
        if (_record == null)
        {
            _record = new ListBox { Name = "RecordList", ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<int>((column, _) => new Field(this, column)) }.With("fields").Named(T.RecordWord);
            _record.SelectionChanged += (_, _) => { if (!_following && _record.SelectedIndex >= 0 && _shown is { } read) _grid.View.Select(read.Asked.Row, _record.SelectedIndex); };
            _record.DoubleTapped += (_, _) => SeeField();
            // The list would take the key first.
            _record.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                SeeField();
            }, RoutingStrategies.Tunnel);
        }
        // Their numbers, because two columns can be the same.
        if (_record.ItemCount != columns.Count) _record.ItemsSource = Enumerable.Range(0, columns.Count).ToArray();
        _content.Content = _record;
        ShowFields();
    }

    /// <summary>The value of the selected column whole.</summary>
    private void SeeField()
    {
        _chooser.SelectedIndex = 0;
        Dispatcher.UIThread.Post(FocusContent, DispatcherPriority.Background);
    }

    /// <summary>Writes again the fields that are seen. They are the only ones that have a control.</summary>
    private void ShowFields()
    {
        if (_record is not { } record || _shown == null) return;
        _following = true;
        if (record.SelectedIndex != _grid.SelectedColumn)
        {
            record.SelectedIndex = _grid.SelectedColumn;
            record.ScrollIntoView(_grid.SelectedColumn);
        }
        _following = false;
        foreach (var container in record.GetRealizedContainers()) container.FindDescendantOfType<Field>()?.Show();
    }

    /// <summary>A column of the record: its name, its type and the start of its value.</summary>
    private sealed class Field : DockPanel
    {
        private readonly ValuePanel _panel;
        private readonly int _index;
        private readonly TextBlock _name = Ui.Line("", "small mono ink2"), _type = Ui.Line("", "small muted");
        private readonly TextBlock _value = new() { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 4 };
        private readonly Icon _edited = Ui.Icon(IconKind.Pencil, "warn", 11);
        private readonly Button _follow;

        public Field(ValuePanel panel, int index)
        {
            (_panel, _index) = (panel, index);
            _type.Margin = new(10, 0, 0, 0);
            _edited.Margin = new(6, 0, 0, 0);
            ToolTip.SetTip(_edited, T.NotSavedYet);
            _follow = Ui.Button(T.FollowKey, Follow, IconKind.ExternalLink, "ghost small");
            // With the keyboard, each field would need two steps, and there is already a key to follow it.
            (_follow.Focusable, _follow.Margin, _follow.MinHeight, _follow.Height) = (false, new(4, -3, -4, -3), 0, 20);
            Children.Add(new DockPanel { Children = { _follow.Docked(Dock.Right), _type.Docked(Dock.Right), _edited.Docked(Dock.Right), _name } }.Docked(Dock.Top));
            Children.Add(_value);
            AttachedToVisualTree += (_, _) => Show();
        }

        private void Follow()
        {
            if (_panel._shown is not { } read) return;
            _panel._grid.View.Select(read.Asked.Row, _index);
            _panel._grid.View.LinkPressed?.Invoke(_index);
        }

        public void Show()
        {
            var index = _index;
            if (_panel._shown is not { Problem.Length: 0 } read || index >= read.Asked.Store.Columns.Count) return;
            var column = read.Asked.Store.Columns[index];
            string? edited = null;
            var isEdited = _panel._grid.Edits is { } edits && edits.TryGet(read.Asked.Row, index, out edited);
            var (text, note, size) = isEdited ? Describe(edited, column) : read.Asked.IsNew ? ("", _panel._grid.View.DefaultOf(index), 0) : Describe(read.Row, index, column);
            (_name.Text, _type.Text, _edited.IsVisible) = (column.Name, size > 0 ? $"{column.TypeName} · {T.Measure(size)}" : column.TypeName, isEdited);
            _follow.IsVisible = _panel._grid.View is var view && view.Store == read.Asked.Store && view.CanFollow(read.Asked.Row, index);
            if (_follow.IsVisible && view.LinkOf(index) is { } link)
            {
                _follow.Named(link);
                ToolTip.SetTip(_follow, link);
            }
            // What is said of a value never looks like a value.
            _value.Text = note.Length > 0 ? note : text;
            _value.FontStyle = note.Length > 0 ? FontStyle.Italic : FontStyle.Normal;
            _value.Classes.Set("muted", note.Length > 0);
            _value.Classes.Set("mono", note.Length == 0 && (column.IsNumber || column.IsDate));
            if (this.FindAncestorOfType<ListBoxItem>() is { } container) AutomationProperties.SetName(container, $"{column.Name}: {_value.Text}{(isEdited ? $", {T.NotSavedYet}" : "")}");
        }

        private static (string Text, string Note, long Size) Describe(RowView row, int index, ResultColumn column)
        {
            var cells = row.Cells();
            for (var i = 0; i <= index; i++) cells.Next();
            if (cells.IsNull) return ("", Settings.Current.NullText, 0);
            if (cells.Value.IsEmpty) return ("", cells.IsBinary ? T.EmptyBinary : T.EmptyText, 0);
            var isCut = cells.Value.Length > MostOfField;
            return Describe(cells.Text(MostOfField), column, isCut ? cells.Value.Length : 0);
        }

        private static (string, string, long) Describe(string? edited, ResultColumn column) =>
            edited == null ? ("", Settings.Current.NullText, 0) : edited.Length == 0 ? ("", T.EmptyText, 0)
            : Describe(edited.Length > MostOfField ? edited[..MostOfField] + "…" : edited, column, edited.Length > MostOfField ? System.Text.Encoding.UTF8.GetByteCount(edited) : 0);

        private static (string, string, long) Describe(string text, ResultColumn column, long size)
        {
            if (string.IsNullOrWhiteSpace(text)) return ("", $"{T.OnlySpaces} · {T.Characters(text.Length)}", size);
            var line = ResultGrid.Cells.OneLine(text);
            return (column.IsNumber ? Numbers.Show(line, Settings.Current.Numbers) : line, "", size);
        }
    }
}
