using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Transfer;

/// <summary>The columns of what is read, where each one goes, and what comes of it.</summary>
internal sealed class ColumnMap : UserControl
{
    private const int RowHeight = 47;
    private static readonly Texts T = Texts.Current;

    private readonly StackPanel _rows = Ui.Column(0);
    private readonly List<(ComboBox Target, ContentControl Result)> _columns = [];
    private readonly string _widths;

    /// <param name="about">What is said of each column of the source.</param>
    public ColumnMap(string source, string about, string target, string widths = "150,150,200,*")
    {
        _widths = widths;
        var header = Line(source, about, Ui.Line(target, "bold ink2"), Ui.Line(T.Result, "bold ink2"));
        header.Height = 32;
        foreach (var name in header.Children.OfType<Border>().Select(cell => cell.Child).OfType<TextBlock>()) name.Classes.Replace(["bold", "ink2"]);
        Content = Ui.Card(new DockPanel
        {
            Children =
            {
                new Border { Child = header, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BackgroundProperty, "SurfaceApp").Paint(Border.BorderBrushProperty, "Line").Docked(Dock.Top),
                new ScrollViewer { MaxHeight = 330, Content = _rows },
            },
        });
    }

    public int Count => _columns.Count;

    /// <summary>Which of the targets was chosen for a column, or -1 if it is left out.</summary>
    public int TargetOf(int column) => _columns[column].Target.SelectedIndex - 1;

    public void Clear()
    {
        _rows.Children.Clear();
        _columns.Clear();
    }

    /// <param name="leftOut">What is chosen so that it goes nowhere.</param>
    /// <param name="target">-1 if it is left out.</param>
    public void Add(string name, string about, string leftOut, IReadOnlyList<string> targets, int target, Action changed)
    {
        var box = Ui.Choice([leftOut, .. targets], target + 1, _ => changed()).With("mono").Named(name);
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        var result = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        _columns.Add((box, result));
        Add(Line(name, about, box, result));
    }

    public void Show(int column, Control result) => _columns[column].Result.Content = result;

    /// <summary>The columns of the table that get nothing from the source.</summary>
    public void ShowOthers(IEnumerable<TableColumn> others)
    {
        while (_rows.Children.Count > _columns.Count) _rows.Children.RemoveAt(_rows.Children.Count - 1);
        foreach (var column in others)
        {
            var isNeeded = TransferTarget.IsMissed(column);
            Add(Line("—", "", Ui.Line(column.Name, "mono"), Ui.Line(
                column.IsAuto || column.IsGenerated ? T.GivenByTheDatabase : column.Default is { } usual ? T.UsesDefault(usual) : isNeeded ? T.NeedsAValue : T.StaysNull, isNeeded ? "bad" : "ink2")));
        }
    }

    private void Add(Grid row)
    {
        row.MinHeight = RowHeight;
        var line = new Border { Child = row, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, "LineSoft");
        if (_rows.Children.Count % 2 == 1) line.Paint(Border.BackgroundProperty, "SurfaceSubtle");
        _rows.Children.Add(line);
    }

    private Grid Line(string name, string about, Control target, Control result)
    {
        var row = new Grid { ColumnDefinitions = new(_widths) };
        Control[] cells = [Ui.Line(name, "mono"), Ui.Line(about, "mono ink2"), target, result];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(new Border { Child = cells[i], Padding = new Thickness(12, 0, i == 2 ? 12 : 0, 0), ClipToBounds = true }.At(i));
        }
        return row;
    }
}

/// <summary>The steps of a form, and in which one it is.</summary>
internal static class StepBar
{
    public static StackPanel Make(IReadOnlyList<string> names, int step)
    {
        var steps = Ui.Row(10);
        for (var i = 0; i < names.Count; i++)
        {
            if (i > 0) steps.Children.Add(new Border { Width = 34, Height = 1, VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BackgroundProperty, "Line"));
            steps.Children.Add(StepOf(i + 1, names[i], i.CompareTo(step)));
        }
        return steps;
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
}
