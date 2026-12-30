using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Tools;

/// <summary>Chooses some tables, or all of them. There can be hundreds.</summary>
internal sealed class TablesBox : Button
{
    private static readonly Texts T = Texts.Current;

    private readonly HashSet<SchemaObject> _chosen = [];
    private readonly TextBlock _text = Ui.Line("");
    private readonly ListBox _list;
    private readonly TextBox _search = Ui.Search(T.CopySearchTables, 300);
    private readonly Action _changed;
    private IReadOnlyList<SchemaObject> _tables = [];
    private bool _hasSchemas;

    protected override Type StyleKeyOverride => typeof(Button);

    public TablesBox(Action changed)
    {
        _changed = changed;
        Name = "TablesBox";
        this.Named(T.CopyTables);
        (HorizontalAlignment, HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
        Content = Ui.Spread(_text, Ui.Icon(IconKind.ChevronDown, "ink2"));
        _list = new ListBox
        {
            Name = "TablesList",
            MaxHeight = 320,
            ItemTemplate = Ui.Template<SchemaObject>(table => Ui.Check(NameOf(table), _chosen.Contains(table), isOn =>
            {
                if (isOn) _chosen.Add(table);
                else _chosen.Remove(table);
                Show();
                _changed();
            })),
        }.Named(T.CopyTables);
        _search.TextChanged += (_, _) => ShowList();
        var all = Ui.Button(T.ChooseAllTables, () => Choose([]), IconKind.Check, "ghost", "AllTablesButton");
        all.HorizontalAlignment = HorizontalAlignment.Left;
        var flyout = new Flyout { Content = Ui.Column(8, _search, all, _list), Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Opened += (_, _) => _search.Focus();
        Flyout = flyout;
        Show();
    }

    /// <summary>Empty for all of them.</summary>
    public IReadOnlyList<SchemaObject> Chosen => [.. _tables.Where(_chosen.Contains)];

    private string NameOf(SchemaObject table) => _hasSchemas ? $"{table.Schema}.{table.Name}" : table.Name;

    public void Show(IReadOnlyList<SchemaObject> tables)
    {
        _tables = tables;
        _hasSchemas = tables.Select(table => table.Schema).Distinct().Count() > 1;
        _chosen.IntersectWith(tables);
        ShowList();
        Show();
    }

    public void Choose(IEnumerable<SchemaObject> tables)
    {
        _chosen.Clear();
        _chosen.UnionWith(tables);
        ShowList();
        Show();
        _changed();
    }

    private void ShowList()
    {
        var written = (_search.Text ?? "").Trim();
        // They are made again, because the marks are not joined to anything.
        _list.ItemsSource = null;
        _list.ItemsSource = _tables.Where(table => NameOf(table).Contains(written, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void Show()
    {
        var chosen = Chosen;
        _text.Text = chosen.Count switch { 0 => T.AllTablesOf(_tables.Count), 1 => NameOf(chosen[0]), _ => T.SomeTables(chosen.Count, _tables.Count) };
    }
}
