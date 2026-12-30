using Avalonia.Controls;
using Avalonia.Input.Platform;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Transfer;

/// <summary>Asks how the file has to be, and shows how it starts. Its place is asked later.</summary>
internal sealed class ExportForm : StackPanel
{
    public const string Characters = ",;\t|";

    /// <summary>More would not be useful in the clipboard, and it would be whole in memory.</summary>
    private const int MaxCopied = 50_000;
    private const int Previewed = 3;

    private static readonly Texts T = Texts.Current;

    private readonly ExportRequest _request;
    private readonly ComboBox _separator = Ui.Choice([T.Comma, T.Semicolon, T.TabCharacter, "|"], Characters.IndexOf(Settings.Current.ExportSeparator));
    private readonly ComboBox _encoding = Ui.Choice(["UTF-8", T.WithMark], Settings.Current.ExportMark ? 1 : 0);
    private readonly ComboBox _point = Ui.Choice([T.PointDecimals, T.CommaDecimals], Settings.Current.ExportPoint == ',' ? 1 : 0);
    private readonly TextBox _nothing = new() { PlaceholderText = T.EmptyCell };
    private readonly CheckBox _header = Ui.Check(T.WithColumnNames, true);
    private readonly TextBox _table = new TextBox { Name = "TableBox" }.With("mono");
    private readonly SelectableTextBlock _preview = new SelectableTextBlock { TextWrapping = Avalonia.Media.TextWrapping.NoWrap }.With("mono small");
    private readonly StackPanel _shown;
    private readonly Button _copy;
    private bool _onlyLoaded;

    public ExportForm(ExportRequest request)
    {
        _request = request;
        Spacing = 15;
        _table.Text = request.Table;
        _onlyLoaded = request.Loaded != null;
        Format = Settings.Current.ExportFormat;
        var csv = new Grid { ColumnDefinitions = new("*,12,*"), RowDefinitions = new("Auto,15,Auto") };
        csv.Children.AddRange([
            Ui.Field(T.Separator, _separator), Ui.Field(T.Encoding, _encoding).At(2), Ui.Field(T.Decimals, _point).At(0, 2), Ui.Field(T.NullValues, _nothing).At(2, 2)]);
        var excel = Ui.Text(T.ExcelHelp, "muted");
        var sql = Ui.Field(T.TargetTable, _table, T.TargetTableHelp);
        _shown = Ui.Column(6, Ui.Text(T.Preview, "bold"), new Border { Child = new ScrollViewer { Content = _preview, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } }.With("code"));
        _copy = Ui.Button(T.Copy, () => _ = CopyAsync(), IconKind.Copy, name: "CopyExportButton");
        var formats = Ui.Segmented(T.Format, ["CSV", "JSON", "Excel", "SQL INSERT"], (int)Format, chosen =>
        {
            Format = (ExportFormat)chosen;
            Refresh();
        });
        formats.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        Children.Add(Ui.Column(5, Ui.Text(T.Format, "bold"), formats));
        if (request.Loaded is { } rows)
        {
            var sources = new Grid { ColumnDefinitions = new("*,12,*") };
            sources.Children.Add(Ui.Option(T.LoadedRows, request.IsComplete ? T.LoadedRowsText(rows.RowCount) : T.LoadedPart(rows.RowCount), true, () => Choose(true)));
            var again = Ui.Option(T.RunAgain, request.CanRunAgain ? T.RunAgainText : T.CannotRunAgain, false, () => Choose(false)).At(2);
            again.IsEnabled = request.CanRunAgain;
            sources.Children.Add(again);
            Children.Add(sources);
            if (request.HasEdits) Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.ExportWithoutEdits));
        }
        Children.AddRange([csv, excel, sql, _header, _shown]);
        foreach (var box in (ComboBox[])[_separator, _encoding, _point]) box.SelectionChanged += (_, _) => Refresh();
        foreach (var box in (TextBox[])[_nothing, _table]) box.TextChanged += (_, _) => Refresh();
        _header.IsCheckedChanged += (_, _) => Refresh();
        Refresh();

        void Choose(bool onlyLoaded)
        {
            _onlyLoaded = onlyLoaded;
            Refresh();
        }

        void Refresh()
        {
            (csv.IsVisible, excel.IsVisible, sql.IsVisible) = (Format == ExportFormat.Csv, Format == ExportFormat.Xlsx, Format == ExportFormat.Sql);
            _header.IsVisible = Format is ExportFormat.Csv or ExportFormat.Xlsx;
            _shown.IsVisible = _request.Loaded is { RowCount: > 0 } && Format != ExportFormat.Xlsx;
            if (_shown.IsVisible) _preview.Text = Shorten(ToChoice("").Preview(_request.Loaded!, Previewed, _request.Dialect));
            _copy.IsVisible = Format != ExportFormat.Xlsx && _onlyLoaded && _request.Loaded is { RowCount: > 0 and <= MaxCopied };
            Changed?.Invoke();
        }
    }

    /// <summary>Something that the dialog shows is different.</summary>
    public Action? Changed { get; set; }

    public ExportFormat Format { get; private set; }
    public string Extension => Format.ToString().ToLowerInvariant();
    public string Subtitle => _request.Loaded is { } rows ? T.NameAndColumns(_request.Name, rows.Columns.Count) : _request.Name;
    public string Accept => _onlyLoaded ? T.ExportRows(_request.Loaded!.RowCount) : T.ExportAll;
    public IReadOnlyList<Control> Actions => [_copy];
    public string? Problem() => Format == ExportFormat.Sql && string.IsNullOrWhiteSpace(_table.Text) ? T.TableNeeded : null;

    public ExportChoice ToChoice(string path) => new(path, Format, Characters[_separator.SelectedIndex], _header.IsChecked == true, _encoding.SelectedIndex == 1, _table.Text?.Trim() ?? "",
        _point.SelectedIndex == 1 ? ',' : '.', _nothing.Text ?? "", _onlyLoaded);

    /// <summary>The next time it starts like this.</summary>
    public void Remember()
    {
        var settings = Settings.Current;
        settings.ExportFormat = Format;
        if (Format != ExportFormat.Csv) return;
        var choice = ToChoice("");
        (settings.ExportSeparator, settings.ExportPoint, settings.ExportMark) = (choice.Separator, choice.Point, choice.Mark);
    }

    private async Task CopyAsync()
    {
        if (Problem() != null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var choice = ToChoice("");
        var text = await Task.Run(() => choice.Preview(_request.Loaded!, MaxCopied, _request.Dialect));
        await clipboard.SetTextAsync(text);
        _copy.Content = Ui.Label(T.Copied, IconKind.Check);
    }

    private static string Shorten(string text)
    {
        var lines = text.TrimEnd().ReplaceLineEndings("\n").Split('\n');
        return string.Join('\n', lines.Take(6).Select(line => line.Length > 240 ? line[..240] + "…" : line));
    }
}
