using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>The columns of a table. The changes wait until they are reviewed.</summary>
internal sealed class StructurePart : DockPanel, IFindingPart
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly DataList<ColumnRow> _list;
    private readonly Border _aside = new Border().With("aside");
    private readonly TextBlock _count = Ui.Line("", "section"), _comment = Ui.Line(""), _pending = Ui.Line("");
    private readonly Button _add, _drop, _edit, _discard, _review;
    private readonly ChangeFoot _foot;
    private bool _isShowing;

    public StructurePart(TableTab tab, MainWindow window)
    {
        _tab = tab;
        _pending.Name = "PendingStructure";
        _add = Ui.Button(T.AddColumn, Add, IconKind.Plus, name: "AddColumnButton");
        _drop = Ui.Button(T.DropTable, () => _ = DropForm.AskAsync(window, tab.Connection!, tab.Item, tab), IconKind.Trash2, "quiet", "DropTableButton");
        _discard = Ui.Button(T.DiscardEdits, tab.DiscardDraft, IconKind.Undo2, "ghost", "DiscardStructureButton");
        _review = Ui.Button(T.ReviewChanges, () => _ = tab.SaveDraftAsync(), classes: "primary", name: "ReviewStructureButton");
        _list = new(T.Columns,
        [
            new("#", "42", row => Ui.Line(Number(row), "mono small muted")),
            new(T.NameLabel, "156", NameOf),
            new(T.Type, "118", row => Mark(row, Ui.Line(row.Now.Type, "mono"))),
            new(T.Nullable, "62", row => Mark(row, Ui.Line(row.Now.IsNullable ? T.Yes : T.No))),
            new(T.Default, "130", row => Mark(row, Ui.Line(DefaultOf(row), "mono"))),
            new(tab.Connection!.Provider.Tables.HasComments ? T.Comment : "", "*", row => Mark(row, Ui.Line(row.Now.Comment))),
        ], "mid")
        { Chosen = row => { if (!_isShowing) ShowAside(row); } };
        _list.List.Name = "ColumnList";

        _edit = new Button { Content = Ui.Icon(IconKind.Pencil), Name = "TableCommentButton" }.With("ghost small").Named(T.CommentOfTable);
        ToolTip.SetTip(_edit, T.CommentOfTable);
        var box = new TextBox { Width = 320, Name = "TableCommentBox" }.Named(T.CommentOfTable);
        box.TextChanged += (_, _) =>
        {
            if (tab.Draft is not { } draft || draft.Comment == (box.Text ?? "")) return;
            draft.Comment = box.Text ?? "";
            Changed();
        };
        var ask = new Flyout { Content = box, Placement = PlacementMode.TopEdgeAlignedLeft };
        ask.Opened += (_, _) => (box.Text, _) = (tab.Draft?.Comment ?? "", box.Focus());
        _edit.Flyout = ask;
        var comment = Ui.Row(7, Ui.Line(T.CommentOfTable + ":"), _comment.Paint(TextBlock.ForegroundProperty, "Ink"), _edit);
        _foot = new(tab, tab.Connection!.Provider.Tables.HasComments ? comment : new Panel(), _pending, _discard, _review);

        Children.Add(new Border { Child = Ui.Spread(_count, _add, _drop) }.With("bar").Docked(Dock.Top));
        Children.Add(_foot.Docked(Dock.Bottom));
        Children.Add(_aside.Docked(Dock.Right));
        Children.Add(_list);
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TableTab.Details) or nameof(TableTab.Draft)) Start();
            else if (e.PropertyName == nameof(StructureTab.IsWorking)) Show();
        };
        tab.Follow(tab.Connection, () => { Show(); ShowAside(_list.Selected); });
        Start();
    }

    public bool GoTo(WantedItem wanted)
    {
        if (_tab.Draft?.Columns.FirstOrDefault(column => column.Old?.Name == wanted.Name) is not { } row) return false;
        _list.GoTo(row);
        return true;
    }

    private bool CanChange => _tab.Connection is { CanWrite: true } && !_tab.IsWorking;

    private void Start()
    {
        var name = _list.Selected?.Now.Name;
        Show();
        _list.Selected = _tab.Draft?.Columns.FirstOrDefault(column => column.Now.Name == name) ?? _tab.Draft?.Columns.FirstOrDefault();
        ShowAside(_list.Selected);
    }

    private void Changed()
    {
        _tab.Message = "";
        _tab.DraftChanged();
        Show();
    }

    private void Show()
    {
        if (_tab.Draft is not { } draft) return;
        var selected = _list.Selected;
        _isShowing = true;
        _list.Show([.. draft.Columns]);
        _isShowing = false;
        if (selected != null && _list.Selected == null) ShowAside(null);
        _count.Text = T.ColumnCount(draft.Columns.Count(column => !column.IsDeleted));
        _comment.Text = draft.Comment.Length > 0 ? draft.Comment : "–";
        var count = draft.Count;
        _pending.Text = count == 0 ? T.NothingPending : T.PendingEdits(count);
        _pending.Classes.Set("bold", count > 0);
        _pending.Classes.Set("warn", count > 0);
        _discard.IsVisible = _review.IsVisible = count > 0;
        _discard.IsEnabled = !_tab.IsWorking;
        _foot.MinHeight = count > 0 ? 52 : 37;
        foreach (var button in new[] { _add, _drop, _edit, _review })
        {
            button.IsEnabled = CanChange;
            ToolTip.SetShowOnDisabled(button, true);
            if (button != _edit) ToolTip.SetTip(button, _tab.Connection is { CanWrite: true } ? null : T.ReadOnly);
        }
    }

    private string Number(ColumnRow row) => row.IsDeleted ? "−" : row.Old == null ? "+" : (_tab.Draft!.Columns.IndexOf(row) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string DefaultOf(ColumnRow row) => row.Now.IsAuto ? "identity" : row.Now.Default.Length > 0 ? row.Now.Default : "–";

    private Control NameOf(ColumnRow row)
    {
        var name = Mark(row, Ui.Line(row.Now.Name, "mono bold"));
        ToolTip.SetTip(name, row.Now.Name);
        var kinds = _tab.Details?.Constraints.Where(constraint => row.Old != null && constraint.Columns.Contains(row.Old.Name)).Select(constraint => constraint.Kind).ToHashSet() ?? [];
        var key = kinds.Contains(ConstraintKind.Primary) ? "PK" : kinds.Contains(ConstraintKind.Foreign) ? "FK" : "";
        return key.Length == 0 ? name : Ui.Spread(name, Ui.Badge(key, key == "PK" ? "info key" : "key"));
    }

    /// <summary>A change that is not saved is seen as such.</summary>
    private static T Mark<T>(ColumnRow row, T cell) where T : TextBlock
    {
        if (row.IsDeleted) cell.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
        cell.With(row.IsDeleted ? "bad" : row.Old == null ? "ok" : row.IsChanged ? "warn" : "");
        return cell;
    }

    private void Add()
    {
        if (_tab.Draft is not { } draft) return;
        var row = draft.Add(_tab.Connection!.Provider.Tables.Types[0]);
        Changed();
        _list.Selected = row;
        _list.List.ScrollIntoView(row);
        if (_name is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    private TextBox? _name;

    private void ShowAside(ColumnRow? row)
    {
        _name = null;
        if (row == null || _tab.Details is not { } details)
        {
            _aside.Child = null;
            return;
        }
        var writer = _tab.Connection!.Provider.Tables;
        var canChange = CanChange && !row.IsDeleted;
        // What the engine cannot change in a column that exists.
        var canAlter = canChange && (row.Old == null || writer.ChangesColumns);
        _name = new TextBox { Text = row.Now.Name, IsEnabled = canChange, Name = "ColumnName" }.With("mono");
        var type = new TypeBox(writer.Types, row.Now.Type, value => Set(row.Now with { Type = value })) { IsEnabled = canAlter };
        type.Box.Name = "ColumnType";
        var value = new TextBox { Text = row.Now.IsAuto ? "identity" : row.Now.Default, IsEnabled = canAlter && !row.Now.IsAuto && row.Old is not { IsGenerated: true }, Name = "ColumnDefault" }.With("mono");
        var nullable = Ui.Switch(row.Now.IsNullable, isOn => Set(row.Now with { IsNullable = isOn }), canAlter);
        nullable.Name = "ColumnNullable";
        nullable.Named(T.AllowsNull);
        _name.TextChanged += (_, _) => Set(row.Now with { Name = (_name?.Text ?? "").Trim() });
        value.TextChanged += (_, _) => { if (!row.Now.IsAuto) Set(row.Now with { Default = (value.Text ?? "").Trim() }); };
        var title = Ui.Line(row.Old == null ? T.NewColumn : T.ColumnTitle(row.Old.Name), "section");
        var form = Ui.Column(14, title, Ui.Field(T.NameLabel, _name), Ui.Field(T.Type, type), Ui.Field(T.DefaultLabel, value, row.Old is { IsGenerated: true } ? T.ColumnIsGenerated(row.Old.Name) : ""), Ui.Spread(Ui.Line(T.AllowsNull, "ink2"), nullable));
        if (writer.HasComments)
        {
            var comment = new TextBox { Text = row.Now.Comment, IsEnabled = canChange, Name = "ColumnComment" };
            comment.TextChanged += (_, _) => Set(row.Now with { Comment = comment.Text ?? "" });
            form.Children.Add(Ui.Field(T.Comment, comment));
        }
        if (!writer.ChangesColumns && row.Old != null) form.Children.Add(Ui.Text(T.OnlyRenames(_tab.Connection.Provider.Name), "small muted"));
        var delete = Ui.Button(row.IsDeleted ? T.KeepColumn : T.DropColumn, () =>
        {
            _tab.Draft?.Delete(row);
            Changed();
            ShowAside(_list.Selected);
        }, row.IsDeleted ? IconKind.Undo2 : IconKind.Trash2, row.IsDeleted ? "" : "quiet", "DropColumnButton");
        delete.IsEnabled = CanChange;
        delete.HorizontalAlignment = HorizontalAlignment.Left;
        form.Children.Add(delete);

        var parts = Ui.Column(0, new Border { Child = form }.With("sec"));
        if (row.Old is { } old && UsesOf(details, old.Name).ToList() is { Count: > 0 } uses)
        {
            var list = Ui.Column(8, Ui.Text(T.UsedByTitle, "bold"));
            foreach (var (icon, name) in uses) list.Children.Add(Ui.Row(8, Ui.Icon(icon, "ink2"), Ui.Line(name, "mono small")));
            parts.Children.Add(new Border { Child = list }.With("sec"));
        }
        _aside.Child = Ui.Scroll(parts);

        void Set(ColumnDraft now)
        {
            if (row.Now == now) return;
            row.Now = now;
            Changed();
        }
    }

    private IEnumerable<(IconKind Icon, string Name)> UsesOf(TableDetails details, string column)
    {
        var dialect = _tab.Connection!.Provider.Dialect;
        foreach (var index in details.Indexes)
        {
            if (index.Parts.Any(part => part.IsExpression ? SqlParts.Mentions(part.Text, column, dialect.Syntax) : part.Text == column)) yield return (index.IsPrimary ? IconKind.Key : IconKind.ListTree, index.Name);
        }
        foreach (var constraint in details.Constraints)
        {
            if (constraint.Kind is ConstraintKind.Primary or ConstraintKind.Unique) continue;
            if (constraint.Columns.Contains(column) || (constraint.Columns.Count == 0 && SqlParts.Mentions(constraint.Definition, column, dialect.Syntax))) yield return (constraint.Kind == ConstraintKind.Foreign ? IconKind.Link : IconKind.Check, constraint.Name.Length > 0 ? constraint.Name : constraint.Definition);
        }
    }
}

/// <summary>A type of a column: one of the usual ones, or any other that is written.</summary>
internal sealed class TypeBox : UserControl
{
    public TypeBox(IReadOnlyList<string> types, string type, Action<string> changed)
    {
        Box = new TextBox { Text = type }.With("mono").Named(Texts.Current.Type);
        Box.TextChanged += (_, _) => changed((Box.Text ?? "").Trim());
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var usual in types)
        {
            var item = new MenuItem { Header = Ui.Line(usual, "mono") }.Named(usual);
            item.Click += (_, _) => Box.Text = usual;
            menu.Items.Add(item);
        }
        Box.InnerRightContent = new Button { Content = Ui.Icon(IconKind.ChevronDown), Flyout = menu, Margin = new(0, 0, 3, 0) }.With("ghost small").Named(Texts.Current.UsualTypes);
        Content = Box;
    }

    public TextBox Box { get; }
}
