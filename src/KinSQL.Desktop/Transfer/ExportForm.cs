using Avalonia.Automation;
using Avalonia.Controls;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Transfer;

/// <summary>Asks how the file has to be. Its place is asked later.</summary>
internal sealed class ExportForm : StackPanel
{
    private static readonly Texts T = Texts.Current;

    private readonly ComboBox _format = new() { Name = "FormatBox", ItemsSource = new[] { "CSV", "JSON", "SQL (INSERT)" }, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly ComboBox _separator = Separators(',');
    private readonly CheckBox _header = new() { Content = T.WithHeader, IsChecked = true };
    private readonly CheckBox _mark = new() { Content = T.ForExcel };
    private readonly TextBox _table = new() { Name = "TableBox" };

    public ExportForm(string table)
    {
        Spacing = 8;
        _table.Text = table;
        var csv = new StackPanel { Spacing = 8, Children = { Dialog.Text(T.Separator), _separator, _header, _mark } };
        var sql = new StackPanel { Spacing = 8, Children = { Dialog.Text(T.TargetTable), _table }, IsVisible = false };
        AutomationProperties.SetName(_format, T.Format);
        AutomationProperties.SetName(_separator, T.Separator);
        AutomationProperties.SetName(_table, T.TargetTable);
        _format.SelectionChanged += (_, _) => (csv.IsVisible, sql.IsVisible) = (Format == ExportFormat.Csv, Format == ExportFormat.Sql);
        Children.AddRange([Dialog.Text(T.Format), _format, csv, sql]);
    }

    public static ComboBox Separators(char selected) =>
        new() { ItemsSource = new[] { T.Comma, T.Semicolon, T.TabCharacter, "|" }, SelectedIndex = Characters.IndexOf(selected), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };

    public const string Characters = ",;\t|";

    public ExportFormat Format => (ExportFormat)_format.SelectedIndex;
    public string Extension => Format.ToString().ToLowerInvariant();
    public string? Problem() => Format == ExportFormat.Sql && string.IsNullOrWhiteSpace(_table.Text) ? T.TableNeeded : null;

    public ExportChoice ToChoice(string path) =>
        new(path, Format, Characters[_separator.SelectedIndex], _header.IsChecked == true, _mark.IsChecked == true, _table.Text?.Trim() ?? "");
}
