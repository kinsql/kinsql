using Avalonia.Controls;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>The indexes, the keys and the rules of a table.</summary>
internal sealed class IndexesPart : DockPanel, IFindingPart
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly MainWindow _window;
    private readonly ContentControl _page = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch };

    private DataList<TableIndex>? _indexes;
    private DataList<TableConstraint>? _rules;

    public IndexesPart(TableTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var foot = new ChangeFoot(tab, new Panel());
        Children.Add(foot.Docked(Dock.Bottom));
        Children.Add(new Border { Child = _page }.Paint(Border.BackgroundProperty, "SurfaceSubtle"));
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TableTab.Details) or nameof(StructureTab.IsWorking)) Show();
            foot.IsVisible = tab.Message.Length > 0;
        };
        foot.IsVisible = tab.Message.Length > 0;
        tab.Follow(tab.Connection!, Show);
        Show();
    }

    /// <summary>A key and its index can have the same name.</summary>
    public bool GoTo(WantedItem wanted)
    {
        if (_tab.Details is not { } details) return false;
        if (wanted.Kind != Core.Connections.FoundKind.Index && details.Constraints.FirstOrDefault(constraint => constraint.Name == wanted.Name) is { } rule) _rules?.GoTo(rule);
        else if (details.Indexes.FirstOrDefault(index => index.Name == wanted.Name) is { } index) _indexes?.GoTo(index);
        else return false;
        return true;
    }

    private void Show()
    {
        if (_tab.Details is not { } details) return;
        var writer = _tab.Connection!.Provider.Tables;
        var canWrite = _tab.Connection.CanWrite;
        var canChange = canWrite && !_tab.IsWorking;
        var newIndex = Ui.Button(T.NewIndex, () => _ = IndexForm.AskAsync(_window, _tab), IconKind.Plus, name: "NewIndexButton");
        var newConstraint = Ui.Button(T.NewConstraint, () => _ = ConstraintForm.AskAsync(_window, _tab), IconKind.Plus, name: "NewConstraintButton");
        newIndex.IsEnabled = canChange;
        newConstraint.IsEnabled = canChange && writer.ChangesConstraints;
        ToolTip.SetTip(newIndex, canWrite ? null : T.ReadOnly);
        ToolTip.SetTip(newConstraint, !canWrite ? T.ReadOnly : writer.ChangesConstraints ? null : T.OnlyWhenCreated(_tab.Connection.Provider.Name));
        ToolTip.SetShowOnDisabled(newIndex, true);
        ToolTip.SetShowOnDisabled(newConstraint, true);

        var bytes = details.Indexes.Any(index => index.Bytes != null) ? details.Indexes.Sum(index => index.Bytes ?? 0) : (long?)null;
        var columns = new List<ListColumn<TableIndex>>
        {
            new(T.NameLabel, "220", index => Named(index.Name)),
            new(T.Columns, "*", index => Named(PartsOf(index))),
        };
        if (details.Indexes.Any(index => index.Method.Length > 0)) columns.Add(new(T.Method, "92", index => Ui.Line(index.Method, "mono")));
        if (bytes != null) columns.Add(new(T.SizeLabel, "92", index => Ui.Line(index.Bytes is { } size ? T.SizeOf(size) : "–", "mono"), true));
        var hasReads = details.Indexes.Any(index => index.Reads != null);
        if (hasReads) columns.Add(new(T.Reads, "92", index => Ui.Line(index.Reads is { } reads ? T.Count(reads) : "–", "mono"), true));
        columns.Add(new("", "140", BadgeOf));
        columns.Add(new("", "44", index => MenuOf(index.Name, index.IsOfConstraint || index.IsPrimary ? null : () => _ = DropIndexAsync(index), T.DropIndex)));
        var indexes = _indexes = new DataList<TableIndex>(T.Indexes, columns, "mid");
        indexes.List.Name = "IndexList";
        indexes.Show(details.Indexes);

        var rules = _rules = new DataList<TableConstraint>(T.Constraints,
        [
            new(T.NameLabel, "220", constraint => Named(constraint.Name.Length > 0 ? constraint.Name : "–")),
            new(T.Type, "130", constraint => Ui.Line(T.Name(constraint.Kind))),
            new(T.Definition, "*", constraint => Named(constraint.Definition)),
            new("", "110", constraint => constraint.IsValid ? new Panel() : Ui.Badge(T.NotValidated, "warn")),
            new("", "44", constraint => MenuOf(constraint.Name, !writer.ChangesConstraints ? null : () => _ = DropConstraintAsync(constraint), T.DropConstraint)),
        ], "mid");
        rules.List.Name = "ConstraintList";
        rules.Show(details.Constraints);

        var first = Ui.Column(0, Head(T.Indexes, bytes is { } all ? $"{T.IndexCount(details.Indexes.Count)} · {T.SizeOf(all)}" : T.IndexCount(details.Indexes.Count), newIndex));
        first.Children.Add(details.Indexes.Count > 0 ? indexes : Ui.Empty(T.NoIndexes));
        if (hasReads) first.Children.Add(new Border { Padding = new(14, 9), Child = Ui.Text(T.ReadsNote(DateTimeOffset.TryParse(details.CountedSince, System.Globalization.CultureInfo.InvariantCulture, out var since) ? T.Moment(since) : details.CountedSince), "small muted") });
        var valid = details.Constraints.Count(constraint => constraint.IsValid);
        var second = Ui.Column(0, Head(T.Constraints, valid == details.Constraints.Count ? T.ConstraintCount(valid) : T.ConstraintsNotValid(details.Constraints.Count, details.Constraints.Count - valid), newConstraint));
        second.Children.Add(details.Constraints.Count > 0 ? rules : Ui.Empty(T.NoConstraints));
        var page = Ui.Column(14, Ui.Card(first), Ui.Card(second));
        page.Margin = new(20, 16);
        _page.Content = Ui.Scroll(page);
    }

    private static Border Head(string title, string text, Button action) => new() { Padding = new(14, 12), Child = Ui.Spread(Ui.Column(0, Ui.Line(title, "section"), Ui.Line(text, "ink2")), action) };

    private static TextBlock Named(string text)
    {
        var line = Ui.Line(text, "mono");
        ToolTip.SetTip(line, text);
        return line;
    }

    private static string PartsOf(TableIndex index)
    {
        var parts = string.Join(", ", index.Parts.Select(part => part.IsDescending ? $"{part.Text} DESC" : part.Text));
        return index.Condition.Length > 0 ? $"{parts}  WHERE {index.Condition}" : parts;
    }

    private static Control BadgeOf(TableIndex index) =>
        !index.IsValid ? Ui.Badge(T.InvalidIndex, "bad")
        : index.IsPrimary ? Ui.Badge(T.Name(ConstraintKind.Primary), "info")
        : index.Reads == 0 ? Ui.Badge(T.NoReads, "warn")
        : index.IsUnique ? Ui.Badge(T.Name(ConstraintKind.Unique))
        : new Panel();

    /// <param name="drop">Null if it cannot be dropped on its own.</param>
    private Button MenuOf(string name, Action? drop, string dropText)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        menu.Items.Add(Ui.Item(T.CopyName, IconKind.Copy, () => _ = TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, name) : Task.CompletedTask));
        var canWrite = _tab.Connection is { CanWrite: true };
        menu.Items.Add(Ui.Item(dropText, IconKind.Trash2, () => drop?.Invoke(), drop != null && canWrite && !_tab.IsWorking, canWrite ? "" : T.ReadOnly, isDanger: true));
        return new Button { Content = Ui.Icon(IconKind.EllipsisVertical), Flyout = menu, Margin = new(-6, 0) }.With("ghost small").Named(T.MoreAbout(name));
    }

    private Task DropIndexAsync(TableIndex index) =>
        _tab.ChangeAsync(T.DropIndexTitle(index.Name), T.DropIndexAction, [_tab.Connection!.Provider.Tables.DropIndex(_tab.Item.Schema, _tab.Item.Name, index.Name)], isDanger: true);

    private Task DropConstraintAsync(TableConstraint constraint) =>
        _tab.ChangeAsync(T.DropConstraintTitle(constraint.Name), T.DropConstraintAction, [_tab.Connection!.Provider.Tables.DropConstraint(_tab.Item.Schema, _tab.Item.Name, constraint)], isDanger: true);
}
