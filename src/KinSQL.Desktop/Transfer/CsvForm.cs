using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Transfer;

/// <summary>Asks how a CSV is read and where its values go, and reads it whole to say what the table does not admit.</summary>
internal sealed class CsvForm : StackPanel, IDisposable
{
    private const int Shown = 5;
    // The dates and the decimals are guessed with the first rows.
    private const int Guessed = 500;
    private static readonly Texts T = Texts.Current;

    private readonly CsvRequest _request;
    private readonly long _size;
    private readonly ComboBox _separator = Ui.Choice([T.Comma, T.Semicolon, T.TabCharacter, "|"], 0);
    private readonly ComboBox _encoding = Ui.Choice(["UTF-8", "Latin-1 (ISO 8859-1)"], 0);
    private readonly CheckBox _header = Ui.Check(T.FirstRowHasNames, true);
    private readonly CheckBox _emptyIsNull = Ui.Check(T.EmptyIsNull, true);
    private readonly ComboBox _dates = Ui.Choice([T.YearFirst, T.DayFirst, T.MonthFirst], 0);
    private readonly ComboBox _point = Ui.Choice([T.PointDecimals, T.CommaDecimals], 0);
    private readonly PolicyBox _policy;
    private readonly ContentControl _steps = new();
    private readonly ContentControl _page = new();
    private readonly StackPanel _notes = Ui.Column(8);
    private readonly StackPanel _file;
    private readonly Control _columns;
    private readonly StackPanel _rowsOfColumns = Ui.Column(0);
    private readonly SelectableTextBlock _sample = new SelectableTextBlock().With("mono small");
    private readonly List<(ComboBox Target, ContentControl Result)> _targets = [];

    private int _step;
    private List<string?[]> _rows = [];
    private string? _problem;
    private bool _isSure = true;
    private bool _isFilling;
    private CancellationTokenSource? _reading;
    private CsvReport? _report;
    private long _counted;

    public CsvForm(CsvRequest request)
    {
        _request = request;
        _size = new FileInfo(request.Path).Length;
        Spacing = 14;
        _policy = new PolicyBox(isScript: false, request.Table.CanUndo);
        _separator.SelectedIndex = ExportForm.Characters.IndexOf(GuessSeparator(request.Path));
        var formats = new Grid { ColumnDefinitions = new("*,12,*"), Children = { Ui.Field(T.Separator, _separator), Ui.Field(T.Encoding, _encoding).At(2) } };
        _file = Ui.Column(15, formats, _header, _emptyIsNull, Ui.Column(6, Ui.Text(T.Preview, "bold"), new Border { Child = new ScrollViewer { Content = _sample, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } }.With("code")));
        var header = Line(T.ColumnOfTheFile, T.Example, Ui.Line(T.ColumnOf(request.Name), "bold ink2"), Ui.Line(T.Result, "bold ink2"));
        header.Height = 32;
        foreach (var name in header.Children.OfType<Border>().Select(cell => cell.Child).OfType<TextBlock>()) name.Classes.Replace(["bold", "ink2"]);
        _columns = Ui.Column(14,
            Ui.Card(new DockPanel
            {
                Children =
                {
                    new Border { Child = header, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BackgroundProperty, "SurfaceApp").Paint(Border.BorderBrushProperty, "Line").Docked(Dock.Top),
                    new ScrollViewer { MaxHeight = 330, Content = _rowsOfColumns },
                },
            }), _notes);
        Back = Ui.Button(T.StepBack, () => GoTo(_step - 1), IconKind.ChevronLeft, "ghost", "StepBackButton");
        Children.AddRange([_steps, _page]);

        _separator.SelectionChanged += (_, _) => ReadStart();
        _encoding.SelectionChanged += (_, _) => ReadStart();
        _header.IsCheckedChanged += (_, _) => ReadStart();
        _emptyIsNull.IsCheckedChanged += (_, _) => Check();
        _dates.SelectionChanged += (_, _) => { _isSure = true; Check(); };
        _point.SelectionChanged += (_, _) => Check();
        ReadStart();
        GoTo(_problem == null ? 1 : 0);
    }

    /// <summary>Something that the dialog shows is different.</summary>
    public Action? Changed { get; set; }

    public Button Back { get; }
    public bool IsLast => _step == 2;
    private long Good => _report is { } report ? report.Rows - report.Wrong : 0;
    public bool CanAccept => _step == 0 || (_report != null && Good > 0);
    public string Accept => _step == 0 || _report == null ? T.Continue : IsLast ? T.ImportRows(Good) : T.ReviewRows(Good);
    public string Subtitle => $"{Path.GetFileName(_request.Path)} · {(_report is { } report ? T.Rows(report.Rows) : _counted > 0 ? T.CheckingRows(_counted) : T.Checking)} · {T.SizeOf(_size)}";

    private char Separator => ExportForm.Characters[_separator.SelectedIndex];
    private bool IsLatin => _encoding.SelectedIndex == 1;
    private bool HasHeader => _header.IsChecked == true;
    private bool EmptyIsNull => _emptyIsNull.IsChecked == true;
    private ValueStyle Style => new((DateOrder)_dates.SelectedIndex, _point.SelectedIndex == 1 ? ',' : '.');
    private TableColumn?[] Targets => [.. _targets.Select(target => target.Target.SelectedIndex > 0 ? _request.Table.Columns[target.Target.SelectedIndex - 1] : null)];

    /// <summary>What the dialog does when it is accepted: null closes it, a text is a problem, and an empty one stays.</summary>
    public string? Next()
    {
        if (_problem != null) return _problem;
        if (_step == 1 && ProblemOfColumns() is { } problem) return problem;
        if (IsLast) return null;
        GoTo(_step + 1);
        return "";
    }

    public CsvChoice ToChoice() => new(Separator, IsLatin, HasHeader, EmptyIsNull, Targets, _policy.Policy, Style, SkipsWrong: true);

    public void Dispose() => _reading?.Cancel();

    private string? ProblemOfColumns()
    {
        var chosen = Targets.OfType<TableColumn>().ToList();
        if (chosen.Count == 0) return T.NoColumns;
        if (chosen.GroupBy(column => column.Name).FirstOrDefault(group => group.Count() > 1) is { } twice) return T.ColumnTwice(twice.Key);
        return chosen.FirstOrDefault(column => column.IsGenerated) is { } generated ? T.ColumnIsGenerated(generated.Name) : null;
    }

    private void GoTo(int step)
    {
        _step = step;
        Back.IsVisible = step > 0;
        var steps = Ui.Row(10);
        string[] names = [T.File, T.Columns, T.Review];
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0) steps.Children.Add(new Border { Width = 34, Height = 1, VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BackgroundProperty, "Line"));
            steps.Children.Add(StepOf(i + 1, names[i], i.CompareTo(step)));
        }
        foreach (var box in (ComboBox[])[_dates, _point]) (box.Parent as Panel)?.Children.Remove(box);
        var styles = Ui.Row(8, Ui.Line(T.Dates, "ink2"), _dates.Named(T.Dates), Ui.Line(T.Decimals, "ink2"), _point.Named(T.Decimals));
        styles.IsVisible = step == 1;
        _steps.Content = new Border { MinHeight = 33, Child = Ui.Spread(steps, styles) };
        _page.Content = step switch { 0 => _file, 1 => _columns, _ => Summary() };
        Changed?.Invoke();
    }

    private static StackPanel StepOf(int number, string name, int place)
    {
        var tone = place < 0 ? "ok" : place == 0 ? "accent bold" : "ink2";
        Control mark = place < 0 ? Ui.Icon(IconKind.Check, "ok", 10) : new TextBlock { Text = $"{number}", FontSize = 10.5 }.With("mono");
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var circle = new Border { Width = 19, Height = 19, CornerRadius = new(10), BorderThickness = new(1.25), Child = mark }.Paint(Border.BorderBrushProperty, place < 0 ? "PositiveInk" : place == 0 ? "Accent" : "Ink2");
        if (place == 0)
        {
            circle.Paint(Border.BackgroundProperty, "Accent");
            mark.Paint(TextBlock.ForegroundProperty, "OnAccent");
        }
        return Ui.Row(7, circle, Ui.Line(name, tone));
    }

    private static char GuessSeparator(string path)
    {
        // Only to look for the separator, so the letters do not matter.
        using var reader = CsvReader.Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), isLatin: true);
        var start = new char[16 * 1024];
        return CsvReader.Guess(new string(start, 0, reader.ReadBlock(start)));
    }

    private void ReadStart()
    {
        (_rows, _problem) = ([], null);
        try
        {
            using var file = CsvReader.Open(new FileStream(_request.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), IsLatin);
            var reader = new CsvReader(file, Separator);
            var values = new List<string?>();
            while (_rows.Count <= Guessed && reader.Read(values)) _rows.Add([.. values]);
            if (_rows.Count == 0) _problem = T.FileIsEmpty;
        }
        catch (Exception error)
        {
            _problem = Errors.Describe(error);
        }
        _sample.Text = _problem ?? string.Join('\n', _rows.Take(Shown).Select(row => string.Join("  |  ", row.Select(value => OneLine(value ?? "NULL", 60)))));
        if (_problem == null) FillColumns();
        Check();
    }

    private void FillColumns()
    {
        _isFilling = true;
        _rowsOfColumns.Children.Clear();
        _targets.Clear();
        var table = _request.Table.Columns;
        string[] names = [T.DoNotImport, .. table.Select(column => column.Name)];
        for (var i = 0; i < _rows[0].Length; i++)
        {
            var header = HasHeader ? _rows[0][i] ?? "" : T.ColumnNumber(i + 1);
            var example = _rows.Skip(HasHeader ? 1 : 0).Select(row => i < row.Length ? row[i] : null).FirstOrDefault(value => value != null) ?? "NULL";
            // By its name, or by its place if it has none.
            var target = HasHeader ? table.ToList().FindIndex(column => column.Name.Equals(header.Trim(), StringComparison.OrdinalIgnoreCase)) : i;
            if (target >= table.Count || (target >= 0 && table[target].IsGenerated)) target = -1;
            var box = Ui.Choice(names, target + 1, _ => Check()).With("mono").Named(header);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            var result = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
            _targets.Add((box, result));
            Add(Line(header, OneLine(example, 60), box, result));
        }
        var rows = _rows.Skip(HasHeader ? 1 : 0).Where(row => row.Length == _targets.Count).ToList();
        var targets = Targets;
        var (style, isSure) = CsvValues.Guess(rows.SelectMany(row => row.Zip(targets).Where(pair => pair.Second != null).Select(pair => (pair.First, pair.Second!))), T.UsualDates);
        (_dates.SelectedIndex, _point.SelectedIndex) = ((int)style.Dates, style.Point == ',' ? 1 : 0);
        _isSure = isSure;
        _isFilling = false;
    }

    private void Add(Grid row)
    {
        row.Height = 47;
        var line = new Border { Child = row, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, "LineSoft");
        if (_rowsOfColumns.Children.Count % 2 == 1) line.Paint(Border.BackgroundProperty, "SurfaceSubtle");
        _rowsOfColumns.Children.Add(line);
    }

    private static Grid Line(string name, string example, Control target, Control result)
    {
        var row = new Grid { ColumnDefinitions = new("150,150,200,*") };
        Control[] cells = [Ui.Line(name, "mono"), Ui.Line(example, "mono ink2"), target, result];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(new Border { Child = cells[i], Padding = new Thickness(12, 0, i == 2 ? 12 : 0, 0), ClipToBounds = true }.At(i));
        }
        return row;
    }

    /// <summary>Reads the whole file again with what is chosen now.</summary>
    private void Check()
    {
        if (_isFilling) return;
        _reading?.Cancel();
        (_report, _counted) = (null, 0);
        ShowResults();
        if (_problem != null) return;
        var reading = _reading = new CancellationTokenSource();
        _ = CheckAsync(reading.Token);
    }

    private async Task CheckAsync(CancellationToken cancel)
    {
        var (path, isLatin, separator, hasHeader, style, emptyIsNull, targets) = (_request.Path, IsLatin, Separator, HasHeader, Style, EmptyIsNull, Targets);
        var last = Environment.TickCount64;
        CsvReport? report = null;
        string? problem = null;
        try
        {
            report = await Task.Run(() =>
            {
                using var file = CsvReader.Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), isLatin);
                return CsvReport.Read(new CsvReader(file, separator), targets, hasHeader, style, emptyIsNull, Count, cancel);
            }, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            problem = Errors.Describe(error);
        }
        if (cancel.IsCancellationRequested) return;
        (_report, _problem) = (report, problem);
        ShowResults();

        void Count(long rows)
        {
            if (Environment.TickCount64 - last < 200) return;
            last = Environment.TickCount64;
            Dispatcher.UIThread.Post(() =>
            {
                if (cancel.IsCancellationRequested) return;
                _counted = rows;
                Changed?.Invoke();
            });
        }
    }

    private void ShowResults()
    {
        var targets = Targets;
        for (var i = 0; i < _targets.Count; i++)
        {
            var found = _report?.Columns[i];
            _targets[i].Result.Content = targets[i] == null ? Ui.Line(T.IsLeftOut, "muted")
                : found == null ? Ui.Line("…", "muted")
                : found.Wrong > 0 ? Ui.Line(T.WrongRows(found.Wrong), "bad")
                : Ui.Line(T.RightRows(found.Right), "ok");
        }
        // The columns of the table that the file does not have.
        while (_rowsOfColumns.Children.Count > _targets.Count) _rowsOfColumns.Children.RemoveAt(_rowsOfColumns.Children.Count - 1);
        var missing = _request.Table.Columns.Where(column => !targets.Contains(column)).ToList();
        foreach (var column in missing)
        {
            var isNeeded = column is { IsNullable: false, IsAuto: false, IsGenerated: false, Default: null };
            Add(Line("—", "", Ui.Line(column.Name, "mono"), Ui.Line(
                column.IsAuto || column.IsGenerated ? T.GivenByTheDatabase : column.Default is { } usual ? T.UsesDefault(usual) : isNeeded ? T.NeedsAValue : T.StaysNull, isNeeded ? "bad" : "ink2")));
        }

        _notes.Children.Clear();
        if (_problem != null) _notes.Children.Add(Ui.Note("bad", IconKind.CircleAlert, T.FileNotUnderstood, _problem));
        if (_report is { } report)
        {
            if (report.OtherCount > 0) _notes.Children.Add(Ui.Note("bad", IconKind.CircleAlert, T.RowsOfOtherLength(report.OtherCount, targets.Length), T.AreLeftOut));
            // One is enough to know what to look at. The other ones are next to their columns.
            if (report.Columns.Index().Where(found => found.Item.Wrong > 0).OrderByDescending(found => found.Item.Wrong).FirstOrDefault() is { Item: { } worst } first)
                _notes.Children.Add(Ui.Note("bad", IconKind.CircleAlert, T.RowsWithProblem(worst.Wrong, targets[first.Index]!.Name, worst.Problem), $"{T.LinesAndExample(worst.Lines, OneLine(worst.Example, 60))} {T.AreLeftOut}"));
        }
        if (!_isSure) _notes.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.DatesNotSure, T.DatesNotSureText));
        AutomationProperties.SetLiveSetting(_notes, AutomationLiveSetting.Polite);
        Changed?.Invoke();
    }

    private StackPanel Summary()
    {
        (_policy.Parent as Panel)?.Children.Remove(_policy);
        var facts = new Grid { ColumnDefinitions = new("*,12,*,12,2*") };
        facts.Children.AddRange([
            Ui.Card(Ui.Column(2, Ui.Text(T.RowsToInsert, "small muted"), Ui.Line(T.Count(Good), "metric")), 12),
            Ui.Card(Ui.Column(2, Ui.Text(T.RowsLeftOut, "small muted"), Ui.Line(T.Count(_report!.Wrong), "metric")), 12).At(2),
            Ui.Card(Ui.Column(2, Ui.Text(T.Destination, "small muted"), Ui.Line(_request.Target, "section mono"), Ui.Line(_request.Connection, "small muted")), 12).At(4)]);
        var inserter = new RowInserter(_request.Dialect, _request.Schema, _request.Name, Targets, _request.Table.CanUndo, EmptyIsNull, Style);
        var sql = inserter.Preview(_rows.Skip(HasHeader ? 1 : 0).Take(2));
        var code = new SelectableTextBlock { Text = sql.Length > 1500 ? sql[..1500] + "…" : sql, TextWrapping = Avalonia.Media.TextWrapping.Wrap }.With("mono small");
        var page = Ui.Column(15, facts, Ui.Column(6, Ui.Text(T.HowItIsWritten, "bold"), new Border { MaxHeight = 170, Child = Ui.Scroll(code) }.With("code")));
        if (_report.Wrong > 0) page.Children.Add(Ui.Note("info", IconKind.Info, T.LeftOutInAFile));
        if (_request.IsProduction) page.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.IsProduction, T.IsProductionImport(_request.Connection)));
        page.Children.Add(_policy);
        return page;
    }

    private static string OneLine(string text, int length) => (text.Length > length ? text[..length] + "…" : text).ReplaceLineEndings(" ");
}
