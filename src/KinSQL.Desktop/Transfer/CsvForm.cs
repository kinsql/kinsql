using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Transfer;

/// <summary>Shows how a CSV is read, and asks where each value goes.</summary>
internal sealed class CsvForm : StackPanel
{
    private const int Shown = 5;
    private static readonly Texts T = Texts.Current;

    private readonly string _path;
    private readonly TableInfo _table;
    private readonly ComboBox _separator;
    private readonly ComboBox _encoding = new() { ItemsSource = new[] { "UTF-8", "Latin-1 (ISO 8859-1)" }, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly CheckBox _header = new() { Content = T.FirstRowHasNames, IsChecked = true };
    private readonly CheckBox _emptyIsNull = new() { Content = T.EmptyIsNull, IsChecked = true };
    private readonly PolicyBox _policy;
    private readonly StackPanel _columns = new() { Spacing = 4 };
    private readonly List<ComboBox> _targets = [];
    private List<string?[]> _rows = [];
    private string? _problem;

    public CsvForm(string question, string path, TableInfo table)
    {
        (_path, _table) = (path, table);
        Spacing = 8;
        _separator = ExportForm.Separators(GuessSeparator(path));
        _policy = new PolicyBox(isScript: false, table.CanUndo);
        AutomationProperties.SetName(_separator, T.Separator);
        AutomationProperties.SetName(_encoding, T.Encoding);
        Children.AddRange([
            Dialog.Text(question), Dialog.Text(T.Separator), _separator, Dialog.Text(T.Encoding), _encoding, _header, _emptyIsNull,
            Dialog.Text(T.WhereItGoes), _columns, _policy]);
        _separator.SelectionChanged += (_, _) => Read();
        _encoding.SelectionChanged += (_, _) => Read();
        _header.IsCheckedChanged += (_, _) => Read();
        Read();
    }

    private char Separator => ExportForm.Characters[_separator.SelectedIndex];
    private bool IsLatin => _encoding.SelectedIndex == 1;
    private bool HasHeader => _header.IsChecked == true;

    private static char GuessSeparator(string path)
    {
        // Only to look for the separator, so the letters do not matter.
        using var reader = CsvReader.Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), isLatin: true);
        var start = new char[16 * 1024];
        return CsvReader.Guess(new string(start, 0, reader.ReadBlock(start)));
    }

    private void Read()
    {
        (_rows, _problem) = ([], null);
        try
        {
            using var file = CsvReader.Open(new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), IsLatin);
            var reader = new CsvReader(file, Separator);
            var values = new List<string?>();
            while (_rows.Count <= Shown && reader.Read(values)) _rows.Add([.. values]);
            if (_rows.Count == 0) _problem = T.FileIsEmpty;
        }
        catch (Exception error)
        {
            _problem = Errors.Describe(error);
        }
        ShowColumns();
    }

    private void ShowColumns()
    {
        _columns.Children.Clear();
        _targets.Clear();
        if (_problem != null)
        {
            _columns.Children.Add(Dialog.Text(_problem));
            return;
        }
        var names = new List<string> { T.LeftOut };
        names.AddRange(_table.Columns.Select(column => $"{column.Name}  ·  {column.Type}"));
        for (var i = 0; i < _rows[0].Length; i++)
        {
            var header = HasHeader ? _rows[0][i] ?? "" : T.ColumnNumber(i + 1);
            var examples = string.Join(" | ", _rows.Skip(HasHeader ? 1 : 0).Take(Shown).Select(row => i < row.Length ? row[i] ?? "NULL" : ""));
            // By its name, or by its place if it has none.
            var target = HasHeader ? _table.Columns.ToList().FindIndex(column => column.Name.Equals(header.Trim(), StringComparison.OrdinalIgnoreCase)) : i;
            if (target >= _table.Columns.Count || (target >= 0 && _table.Columns[target].IsGenerated)) target = -1;
            var box = new ComboBox { ItemsSource = names, SelectedIndex = target + 1, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            AutomationProperties.SetName(box, header);
            _targets.Add(box);
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,8,*"),
                Children =
                {
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = header, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = OneLine(examples), Opacity = 0.65, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                    box,
                },
            };
            Grid.SetColumn(box, 2);
            _columns.Children.Add(row);
        }
    }

    private static string OneLine(string text) => text[..Math.Min(text.Length, 200)].ReplaceLineEndings(" ");

    private IEnumerable<int> Chosen => _targets.Select(box => box.SelectedIndex - 1);

    public string? Problem()
    {
        if (_problem != null) return _problem;
        var chosen = Chosen.Where(i => i >= 0).ToList();
        if (chosen.Count == 0) return T.NoColumns;
        if (chosen.GroupBy(i => i).FirstOrDefault(group => group.Count() > 1) is { } twice) return T.ColumnTwice(_table.Columns[twice.Key].Name);
        return chosen.FirstOrDefault(i => _table.Columns[i].IsGenerated, -1) is >= 0 and var generated ? T.ColumnIsGenerated(_table.Columns[generated].Name) : null;
    }

    public CsvChoice ToChoice() => new(Separator, IsLatin, HasHeader, _emptyIsNull.IsChecked == true, [.. Chosen.Select(i => i < 0 ? null : _table.Columns[i])], _policy.Policy);
}

/// <summary>What to do with an error.</summary>
internal sealed class PolicyBox : StackPanel
{
    private readonly RadioButton _all;

    /// <param name="canUndo">If not, only what goes well can be kept.</param>
    public PolicyBox(bool isScript, bool canUndo)
    {
        var t = Texts.Current;
        Spacing = 4;
        _all = new RadioButton { Name = "AllBox", Content = t.AllOrNothing, IsChecked = canUndo, IsEnabled = canUndo };
        var good = new RadioButton { Name = "GoodBox", Content = isScript ? t.StopAtError : t.LeaveWrongRows, IsChecked = !canUndo };
        Children.AddRange([_all, good]);
        if (!canUndo) Children.Add(Dialog.Text(isScript ? t.ScriptCannotUndo : t.TableCannotUndo));
        Margin = new Thickness(0, 6, 0, 0);
    }

    public ImportPolicy Policy => _all.IsChecked == true ? ImportPolicy.AllOrNothing : ImportPolicy.KeepGood;
}
