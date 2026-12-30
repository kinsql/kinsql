using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Tables;

/// <summary>Chooses columns in an order. Each one can go down or, in a foreign key, to a column of another table.</summary>
internal sealed class ColumnsBox : StackPanel
{
    private static readonly Texts T = Texts.Current;

    private sealed class Line
    {
        public required ComboBox Column { get; init; }
        public ComboBox? Target { get; init; }
        public CheckBox? Down { get; init; }
        public required Grid Row { get; init; }
    }

    private readonly IReadOnlyList<string> _columns;
    private readonly Action _changed;
    private readonly bool _hasOrder, _hasTargets;
    private readonly List<Line> _lines = [];
    private readonly StackPanel _rows = Ui.Column(6);
    private readonly Button _add;
    private IReadOnlyList<string> _targets = [];

    public ColumnsBox(IReadOnlyList<string> columns, Action changed, bool hasOrder = false, bool hasTargets = false)
    {
        (_columns, _changed, _hasOrder, _hasTargets) = (columns, changed, hasOrder, hasTargets);
        Spacing = 6;
        _add = Ui.Button(T.AddColumn, () => Add(_columns.FirstOrDefault(column => !Chosen.Any(chosen => chosen.Column == column))), IconKind.Plus, "ghost", "AddColumnToListButton");
        _add.HorizontalAlignment = HorizontalAlignment.Left;
        Children.AddRange([_rows, _add]);
        Add(null);
    }

    public IReadOnlyList<(string Column, string Target, bool IsDescending)> Chosen =>
        [.. _lines.Where(line => line.Column.SelectedIndex >= 0).Select(line => ((string)line.Column.SelectedItem!, line.Target?.SelectedItem as string ?? "", line.Down?.IsChecked == true))];

    /// <summary>The columns of the other table, and the one that is proposed.</summary>
    public void ShowTargets(IReadOnlyList<string> targets, string usual)
    {
        _targets = targets;
        foreach (var line in _lines)
        {
            line.Target!.ItemsSource = targets;
            line.Target.SelectedItem = targets.Contains(usual) ? usual : null;
        }
    }

    public void Choose(string column) => _lines[0].Column.SelectedItem = column;

    private void Add(string? column)
    {
        var chosen = Ui.Choice(_columns, column == null ? -1 : _columns.ToList().IndexOf(column), _ => _changed(), "mono").Named(T.ColumnLabel);
        chosen.Name = $"ListColumn{_lines.Count}";
        chosen.HorizontalAlignment = HorizontalAlignment.Stretch;
        var target = _hasTargets ? Ui.Choice(_targets, -1, _ => _changed(), "mono").Named(T.ReferencedColumn) : null;
        var down = _hasOrder ? Ui.Check(T.Descending, changed: _ => _changed()) : null;
        var row = new Grid { ColumnDefinitions = new(_hasTargets ? "*,Auto,*,Auto" : "*,Auto,Auto,Auto"), Children = { chosen } };
        if (target != null)
        {
            target.HorizontalAlignment = HorizontalAlignment.Stretch;
            var arrow = Ui.Line("→", "muted");
            arrow.Margin = new(8, 0);
            row.Children.AddRange([arrow.At(1), target.At(2)]);
        }
        if (down != null)
        {
            down.Margin = new(12, 0, 4, 0);
            row.Children.Add(down.At(1));
        }
        var line = new Line { Column = chosen, Target = target, Down = down, Row = row };
        var remove = Ui.Button(T.RemoveColumn, () => Remove(line), IconKind.X, "ghost small");
        remove.Margin = new(4, 0, 0, 0);
        row.Children.Add(remove.At(3));
        _lines.Add(line);
        _rows.Children.Add(row);
        ShowButtons();
        if (column != null) _changed();
    }

    private void Remove(Line line)
    {
        if (_lines.Count == 1) return;
        _lines.Remove(line);
        _rows.Children.Remove(line.Row);
        ShowButtons();
        _changed();
    }

    private void ShowButtons()
    {
        foreach (var line in _lines) line.Row.Children[^1].IsVisible = _lines.Count > 1;
        _add.IsEnabled = _lines.Count < _columns.Count;
    }
}
